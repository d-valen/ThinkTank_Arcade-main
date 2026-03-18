using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Heuristic auto-placement solver for Malicious Block.
/// Evaluates legal placements in a virtual sandbox and executes the best move.
/// </summary>
public class HeuristicSolver : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private GridManager gridManager;
    [SerializeField] private BlockSpawner blockSpawner;
    [SerializeField] private GameManager gameManager;

    [Header("Heuristic Weights")]
    [SerializeField] private int lineClearScore = 1000;
    [SerializeField] private int holePenalty = 500;
    [SerializeField] private int adjacencyBonus = 10;
    [SerializeField] private int lowAltitudeBonus = 5;

    [Header("Async Evaluation")]
    [Tooltip("Number of board cells evaluated per frame slice before yielding. " +
             "Lower values spread the work across more frames (smoother), " +
             "higher values converge faster. 8 = one grid-row per frame on an 8x8 board.")]
    [SerializeField] private int evalSliceSize = 8;

    private void Awake()
    {
        if (gridManager == null)
            gridManager = FindFirstObjectByType<GridManager>();

        if (blockSpawner == null)
            blockSpawner = FindFirstObjectByType<BlockSpawner>();

        if (gameManager == null)
            gameManager = GameManager.Instance != null ? GameManager.Instance : FindFirstObjectByType<GameManager>();
    }

    public bool SolveAndPlaceBestAvailableBlock()
    {
        if (gridManager == null || blockSpawner == null || gameManager == null || gameManager.isGameOver)
            return false;

        List<DraggableBlock> candidates = blockSpawner.GetActiveBlocks();
        if (candidates == null || candidates.Count == 0)
            return false;

        MoveEvaluation bestOverall = default;
        bool foundAny = false;

        for (int i = 0; i < candidates.Count; i++)
        {
            DraggableBlock block = candidates[i];
            if (block == null)
                continue;

            MoveEvaluation eval = FindBestMoveForBlock(block);
            if (!eval.found)
                continue;

            if (!foundAny || eval.score > bestOverall.score)
            {
                bestOverall = eval;
                foundAny = true;
            }
        }

        if (!foundAny || bestOverall.block == null)
            return false;

        return ExecuteMove(bestOverall.block, bestOverall.coords);
    }

    public MoveEvaluation FindBestMoveForBlock(DraggableBlock block)
    {
        if (gridManager == null || block == null)
            return default;

        // Route weapon types to dedicated evaluators.
        if (block.isFormatDrive)
            return FindFormatDriveMove(block);

        if (block.isQuarantine)
            return FindQuarantineMove(block);

        MoveEvaluation best = default;

        // DDoS uses the existing heuristic math but as a 1x1 footprint.
        List<Vector2Int> offsets = block.isDdosAttack
            ? new List<Vector2Int> { Vector2Int.zero }
            : GetOffsets(block);

        if (offsets.Count == 0)
            return best;

        int width = gridManager.Width;
        int height = gridManager.Height;

        int[,] sandbox = BuildSandbox(width, height);

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (!CanPlace(sandbox, width, height, offsets, x, y))
                    continue;

                int[,] sim = (int[,])sandbox.Clone();
                List<Vector2Int> placedTiles = new List<Vector2Int>(offsets.Count);
                for (int i = 0; i < offsets.Count; i++)
                {
                    int tx = x + offsets[i].x;
                    int ty = y + offsets[i].y;
                    sim[tx, ty] = 1;
                    placedTiles.Add(new Vector2Int(tx, ty));
                }

                int score = 0;
                score += CountCompletedLines(sim, width, height) * lineClearScore;
                score += CalculateAdjacencyBonus(sandbox, width, height, placedTiles);
                score += CalculateLowAltitudeBonus(placedTiles);
                score -= CountCreatedHoles(sim, width, height, placedTiles) * holePenalty;

                if (!best.found || score > best.score)
                {
                    best.found = true;
                    best.score = score;
                    best.origin = new Vector2Int(x, y);
                    best.block = block;
                    best.coords = placedTiles;
                }
            }
        }

        return best;
    }

    public MoveEvaluation FindBestMove(IReadOnlyList<Vector2Int> cachedShapeOffsets, DraggableBlock sourceBlock)
    {
        if (gridManager == null || sourceBlock == null)
            return default;

        // Weapon blocks bypass the standard shape scan entirely.
        if (sourceBlock.isFormatDrive)
            return FindFormatDriveMove(sourceBlock);

        if (sourceBlock.isQuarantine)
            return FindQuarantineMove(sourceBlock);

        MoveEvaluation best = default;

        // DDoS is a 1x1 drop; otherwise build offset list from cached shape.
        List<Vector2Int> offsets;
        if (sourceBlock.isDdosAttack)
        {
            offsets = new List<Vector2Int> { Vector2Int.zero };
        }
        else
        {
            if (cachedShapeOffsets == null || cachedShapeOffsets.Count == 0)
                return best;

            offsets = new List<Vector2Int>();
            for (int i = 0; i < cachedShapeOffsets.Count; i++)
            {
                if (!offsets.Contains(cachedShapeOffsets[i]))
                    offsets.Add(cachedShapeOffsets[i]);
            }
        }

        if (offsets.Count == 0)
            return best;

        int width = gridManager.Width;
        int height = gridManager.Height;
        int[,] sandbox = BuildSandbox(width, height);

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (!CanPlace(sandbox, width, height, offsets, x, y))
                    continue;

                int[,] sim = (int[,])sandbox.Clone();
                List<Vector2Int> placedTiles = new List<Vector2Int>(offsets.Count);
                for (int i = 0; i < offsets.Count; i++)
                {
                    int tx = x + offsets[i].x;
                    int ty = y + offsets[i].y;
                    sim[tx, ty] = 1;
                    placedTiles.Add(new Vector2Int(tx, ty));
                }

                int score = 0;
                score += CountCompletedLines(sim, width, height) * lineClearScore;
                score += CalculateAdjacencyBonus(sandbox, width, height, placedTiles);
                score += CalculateLowAltitudeBonus(placedTiles);
                score -= CountCreatedHoles(sim, width, height, placedTiles) * holePenalty;

                if (!best.found || score > best.score)
                {
                    best.found = true;
                    best.score = score;
                    best.origin = new Vector2Int(x, y);
                    best.block = sourceBlock;
                    best.coords = placedTiles;
                }
            }
        }

        return best;
    }

    // -------------------------------------------------------------------------
    // Async evaluation API
    // -------------------------------------------------------------------------

    /// <summary>
    /// Async version of <see cref="SolveAndPlaceBestAvailableBlock"/>.
    /// Spreads the board scan across multiple frames so DOTween animations
    /// and the main thread are never stalled.
    ///
    /// Usage (from any MonoBehaviour):
    ///   StartCoroutine(heuristicSolver.SolveAndPlaceBestAvailableBlockAsync());
    ///
    /// Optional callback receives <c>true</c> when a move was successfully placed.
    /// </summary>
    public IEnumerator SolveAndPlaceBestAvailableBlockAsync(System.Action<bool> onComplete = null)
    {
        if (gridManager == null || blockSpawner == null || gameManager == null || gameManager.isGameOver)
        {
            onComplete?.Invoke(false);
            yield break;
        }

        List<DraggableBlock> candidates = blockSpawner.GetActiveBlocks();
        if (candidates == null || candidates.Count == 0)
        {
            onComplete?.Invoke(false);
            yield break;
        }

        MoveEvaluation bestOverall = default;

        for (int i = 0; i < candidates.Count; i++)
        {
            DraggableBlock block = candidates[i];
            if (block == null)
                continue;

            // Weapon blocks are O(n) scans — evaluate synchronously, no yield needed.
            if (block.isFormatDrive)
            {
                MoveEvaluation we = FindFormatDriveMove(block);
                if (we.found && (!bestOverall.found || we.score > bestOverall.score))
                    bestOverall = we;
                continue;
            }

            if (block.isQuarantine)
            {
                MoveEvaluation we = FindQuarantineMove(block);
                if (we.found && (!bestOverall.found || we.score > bestOverall.score))
                    bestOverall = we;
                continue;
            }

            // Standard / DDoS pieces — run the spread evaluation.
            List<Vector2Int> offsets = block.isDdosAttack
                ? new List<Vector2Int> { Vector2Int.zero }
                : GetOffsets(block);

            if (offsets.Count == 0)
                continue;

            int   width   = gridManager.Width;
            int   height  = gridManager.Height;
            int[,] sandbox = BuildSandbox(width, height);

            MoveEvaluation blockBest = default;
            yield return StartCoroutine(
                EvaluatePlacementsAsync(offsets, block, sandbox, width, height,
                    result => blockBest = result));

            if (blockBest.found && (!bestOverall.found || blockBest.score > bestOverall.score))
                bestOverall = blockBest;
        }

        if (!bestOverall.found || bestOverall.block == null)
        {
            onComplete?.Invoke(false);
            yield break;
        }

        bool placed = ExecuteMove(bestOverall.block, bestOverall.coords);
        onComplete?.Invoke(placed);
    }

    /// <summary>
    /// Scans every legal origin on the grid for <paramref name="block"/> and
    /// returns the highest-scoring placement via <paramref name="onComplete"/>.
    ///
    /// The scan yields execution back to Unity after every
    /// <see cref="evalSliceSize"/> cells so animations and physics keep running.
    /// Each yield happens at the end of a completed column (x-iteration), keeping
    /// the logic simple and the slice boundary predictable.
    /// </summary>
    private IEnumerator EvaluatePlacementsAsync(
        List<Vector2Int>         offsets,
        DraggableBlock           block,
        int[,]                   sandbox,
        int                      width,
        int                      height,
        System.Action<MoveEvaluation> onComplete)
    {
        MoveEvaluation best      = default;
        int cellsThisSlice       = 0;

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (!CanPlace(sandbox, width, height, offsets, x, y))
                    continue;

                // Simulate the placement in a cloned sandbox.
                int[,] sim = (int[,])sandbox.Clone();
                List<Vector2Int> placedTiles = new List<Vector2Int>(offsets.Count);
                for (int i = 0; i < offsets.Count; i++)
                {
                    int tx = x + offsets[i].x;
                    int ty = y + offsets[i].y;
                    sim[tx, ty] = 1;
                    placedTiles.Add(new Vector2Int(tx, ty));
                }

                // Score this candidate placement.
                int score = 0;
                score += CountCompletedLines(sim, width, height)           * lineClearScore;
                score += CalculateAdjacencyBonus(sandbox, width, height, placedTiles);
                score += CalculateLowAltitudeBonus(placedTiles);
                score -= CountCreatedHoles(sim, width, height, placedTiles) * holePenalty;

                if (!best.found || score > best.score)
                {
                    best.found  = true;
                    best.score  = score;
                    best.origin = new Vector2Int(x, y);
                    best.block  = block;
                    best.coords = placedTiles;
                }

                cellsThisSlice++;
            }

            // After each completed column, check if we've consumed our frame budget.
            // Yielding here (rather than mid-row) keeps the inner state consistent
            // and avoids partial-row artifacts in the best-move tally.
            if (cellsThisSlice >= evalSliceSize)
            {
                cellsThisSlice = 0;
                yield return null; // Hand control back to Unity for one frame.
            }
        }

        onComplete?.Invoke(best);
    }

    public bool ExecuteMove(DraggableBlock block, List<Vector2Int> targetCoords)
    {
        if (gridManager == null || gameManager == null || block == null || targetCoords == null || targetCoords.Count == 0)
            return false;

        if (gameManager.isGameOver)
            return false;

        bool isWeapon = block.isFormatDrive || block.isDdosAttack || block.isQuarantine;
        bool canPlace = isWeapon || gridManager.IsPlacementValid(targetCoords);
        if (!canPlace)
            return false;

        int linesCleared = gridManager.PlaceBlock(block, targetCoords);
        gridManager.ClearPreview();
        gameManager.OnBlockPlaced(linesCleared);
        return true;
    }

    /// <summary>
    /// Finds the empty cell whose 3x3 neighborhood contains the most filled
    /// cells, maximising Format Drive explosion damage.
    /// </summary>
    private MoveEvaluation FindFormatDriveMove(DraggableBlock block)
    {
        MoveEvaluation best = default;
        int width  = gridManager.Width;
        int height = gridManager.Height;
        int[,] sandbox = BuildSandbox(width, height);

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                // Only anchor on empty cells so the explosion lands cleanly.
                if (sandbox[x, y] != 0)
                    continue;

                int filledNeighbors = 0;
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int nx = x + dx;
                        int ny = y + dy;
                        if (nx < 0 || nx >= width || ny < 0 || ny >= height)
                            continue;
                        if (sandbox[nx, ny] == 1)
                            filledNeighbors++;
                    }
                }

                if (!best.found || filledNeighbors > best.score)
                {
                    best.found  = true;
                    best.score  = filledNeighbors;
                    best.origin = new Vector2Int(x, y);
                    best.block  = block;
                    best.coords = new List<Vector2Int> { new Vector2Int(x, y) };
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Tallies cell colors across the entire board and returns a filled cell
    /// whose color is the most abundant, maximising the Quarantine board clear.
    /// </summary>
    private MoveEvaluation FindQuarantineMove(DraggableBlock block)
    {
        MoveEvaluation best = default;
        int width  = gridManager.Width;
        int height = gridManager.Height;
        int[,] sandbox = BuildSandbox(width, height);

        // Tally how many times each color appears among filled cells.
        Dictionary<Color, int> colorTally = new Dictionary<Color, int>();

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (sandbox[x, y] != 1)
                    continue;

                Color c = gridManager.GetCellColor(x, y);
                if (c == Color.clear)
                    continue;

                if (!colorTally.ContainsKey(c))
                    colorTally[c] = 0;
                colorTally[c]++;
            }
        }

        if (colorTally.Count == 0)
            return best;

        // Identify the dominant color.
        Color dominantColor = Color.clear;
        int maxCount = 0;
        foreach (KeyValuePair<Color, int> kvp in colorTally)
        {
            if (kvp.Value > maxCount)
            {
                maxCount       = kvp.Value;
                dominantColor  = kvp.Key;
            }
        }

        // Return the first filled cell that carries the dominant color.
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (sandbox[x, y] != 1)
                    continue;

                if (gridManager.GetCellColor(x, y) == dominantColor)
                {
                    best.found  = true;
                    best.score  = maxCount;
                    best.origin = new Vector2Int(x, y);
                    best.block  = block;
                    best.coords = new List<Vector2Int> { new Vector2Int(x, y) };
                    return best;
                }
            }
        }

        return best;
    }

    private List<Vector2Int> GetOffsets(DraggableBlock block)
    {
        List<Vector2Int> offsets = new List<Vector2Int>();

        IReadOnlyList<Vector2Int> cached = block.CachedShapeOffsets;
        if (cached != null && cached.Count > 0)
        {
            for (int i = 0; i < cached.Count; i++)
            {
                if (!offsets.Contains(cached[i]))
                    offsets.Add(cached[i]);
            }

            return offsets;
        }

        IReadOnlyList<Vector2Int> shape = block.ShapeCells;
        if (shape != null && shape.Count > 0)
        {
            for (int i = 0; i < shape.Count; i++)
            {
                if (!offsets.Contains(shape[i]))
                    offsets.Add(shape[i]);
            }
        }

        return offsets;
    }

    private int[,] BuildSandbox(int width, int height)
    {
        int[,] sandbox = new int[width, height];

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                sandbox[x, y] = gridManager.IsCellFilled(x, y) ? 1 : 0;
            }
        }

        return sandbox;
    }

    private bool CanPlace(int[,] sandbox, int width, int height, List<Vector2Int> offsets, int originX, int originY)
    {
        for (int i = 0; i < offsets.Count; i++)
        {
            int x = originX + offsets[i].x;
            int y = originY + offsets[i].y;

            if (x < 0 || x >= width || y < 0 || y >= height)
                return false;

            if (sandbox[x, y] == 1)
                return false;
        }

        return true;
    }

    private int CountCompletedLines(int[,] sim, int width, int height)
    {
        int lines = 0;

        for (int y = 0; y < height; y++)
        {
            bool full = true;
            for (int x = 0; x < width; x++)
            {
                if (sim[x, y] == 0)
                {
                    full = false;
                    break;
                }
            }

            if (full)
                lines++;
        }

        for (int x = 0; x < width; x++)
        {
            bool full = true;
            for (int y = 0; y < height; y++)
            {
                if (sim[x, y] == 0)
                {
                    full = false;
                    break;
                }
            }

            if (full)
                lines++;
        }

        return lines;
    }

    private int CalculateAdjacencyBonus(int[,] sandbox, int width, int height, List<Vector2Int> placedTiles)
    {
        int bonus = 0;

        for (int i = 0; i < placedTiles.Count; i++)
        {
            Vector2Int tile = placedTiles[i];
            bool touches = false;

            if (tile.x == 0 || tile.x == width - 1 || tile.y == 0 || tile.y == height - 1)
                touches = true;

            if (!touches)
            {
                if (HasExistingNeighbor(sandbox, width, height, tile.x - 1, tile.y) ||
                    HasExistingNeighbor(sandbox, width, height, tile.x + 1, tile.y) ||
                    HasExistingNeighbor(sandbox, width, height, tile.x, tile.y - 1) ||
                    HasExistingNeighbor(sandbox, width, height, tile.x, tile.y + 1))
                {
                    touches = true;
                }
            }

            if (touches)
                bonus += adjacencyBonus;
        }

        return bonus;
    }

    private bool HasExistingNeighbor(int[,] sandbox, int width, int height, int x, int y)
    {
        if (x < 0 || x >= width || y < 0 || y >= height)
            return false;

        return sandbox[x, y] == 1;
    }

    private int CalculateLowAltitudeBonus(List<Vector2Int> placedTiles)
    {
        int bonus = 0;

        for (int i = 0; i < placedTiles.Count; i++)
        {
            bonus += placedTiles[i].y * lowAltitudeBonus;
        }

        return bonus;
    }

    private int CountCreatedHoles(int[,] sim, int width, int height, List<Vector2Int> placedTiles)
    {
        HashSet<Vector2Int> candidates = new HashSet<Vector2Int>();
        Vector2Int[] dirs = new[]
        {
            new Vector2Int(1, 0),
            new Vector2Int(-1, 0),
            new Vector2Int(0, 1),
            new Vector2Int(0, -1)
        };

        for (int i = 0; i < placedTiles.Count; i++)
        {
            Vector2Int tile = placedTiles[i];
            for (int d = 0; d < dirs.Length; d++)
            {
                Vector2Int n = tile + dirs[d];
                if (n.x < 0 || n.x >= width || n.y < 0 || n.y >= height)
                    continue;

                if (sim[n.x, n.y] == 0)
                    candidates.Add(n);
            }
        }

        int holes = 0;
        foreach (Vector2Int c in candidates)
        {
            bool blockedLeft = IsBlocked(sim, width, height, c.x - 1, c.y);
            bool blockedRight = IsBlocked(sim, width, height, c.x + 1, c.y);
            bool blockedDown = IsBlocked(sim, width, height, c.x, c.y + 1);
            bool blockedUp = IsBlocked(sim, width, height, c.x, c.y - 1);

            if (blockedLeft && blockedRight && blockedDown && blockedUp)
                holes++;
        }

        return holes;
    }

    private bool IsBlocked(int[,] sim, int width, int height, int x, int y)
    {
        if (x < 0 || x >= width || y < 0 || y >= height)
            return true;

        return sim[x, y] == 1;
    }

    // =========================================================================
    // God Piece / Payload Injector
    // =========================================================================

    /// <summary>
    /// Builds a compact "God Piece" footprint using Keyhole + Flood Fill.
    ///
    /// 1) Find the row/column closest to full and choose one empty cell there
    ///    as the keyhole.
    /// 2) Grow from that keyhole into adjacent empty cells (4-neighbor flood
    ///    growth), picking random neighbors each step.
    /// 3) Strictly cap the piece size to 5 cells.
    /// 4) Return both absolute board coords and normalized shape offsets.
    /// </summary>
    public GodPieceData BuildGodPieceFootprint(int nearFullThreshold = 2)
    {
        const int maxPieceSize = 5;

        GodPieceData result = new GodPieceData
        {
            found          = false,
            absoluteCoords = new List<Vector2Int>(),
            shapeOffsets   = new List<Vector2Int>(),
            pieceColor     = new Color(0f, 1f, 1f)
        };

        if (gridManager == null)
            return result;

        int width = gridManager.Width;
        int height = gridManager.Height;
        int[,] gridArray = BuildSandbox(width, height);

        // -----------------------------------------------------------------
        // Phase 1: Find the keyhole on the closest-to-full line.
        // -----------------------------------------------------------------
        bool bestIsRow = true;
        int bestIndex = -1;
        int bestFilled = -1;
        int bestEmptyCount = int.MaxValue;

        // Rows
        for (int y = 0; y < height; y++)
        {
            int filled = 0;
            int empty = 0;
            for (int x = 0; x < width; x++)
            {
                if (gridArray[x, y] == 1) filled++;
                else empty++;
            }

            // Skip already-full lines (no placement needed).
            if (empty == 0)
                continue;

            bool isBetter = filled > bestFilled || (filled == bestFilled && empty < bestEmptyCount);
            if (isBetter)
            {
                bestIsRow = true;
                bestIndex = y;
                bestFilled = filled;
                bestEmptyCount = empty;
            }
        }

        // Columns
        for (int x = 0; x < width; x++)
        {
            int filled = 0;
            int empty = 0;
            for (int y = 0; y < height; y++)
            {
                if (gridArray[x, y] == 1) filled++;
                else empty++;
            }

            if (empty == 0)
                continue;

            bool isBetter = filled > bestFilled || (filled == bestFilled && empty < bestEmptyCount);
            if (isBetter)
            {
                bestIsRow = false;
                bestIndex = x;
                bestFilled = filled;
                bestEmptyCount = empty;
            }
        }

        var allEmptyCells = new List<Vector2Int>();
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                if (gridArray[x, y] == 0)
                    allEmptyCells.Add(new Vector2Int(x, y));
            }
        }

        // If absolutely no empties exist, a legal shape cannot be built.
        if (allEmptyCells.Count == 0)
            return result;

        var keyholeCandidates = new List<Vector2Int>();
        bool usedNearFullLine = false;

        if (bestIndex >= 0 && bestFilled >= nearFullThreshold)
        {
            if (bestIsRow)
            {
                int y = bestIndex;
                for (int x = 0; x < width; x++)
                    if (gridArray[x, y] == 0)
                        keyholeCandidates.Add(new Vector2Int(x, y));
            }
            else
            {
                int x = bestIndex;
                for (int y = 0; y < height; y++)
                    if (gridArray[x, y] == 0)
                        keyholeCandidates.Add(new Vector2Int(x, y));
            }

            if (keyholeCandidates.Count > 0)
                usedNearFullLine = true;
        }

        // Best-effort fallback: sparse board => pick any random empty keyhole.
        if (keyholeCandidates.Count == 0)
        {
            keyholeCandidates.Add(allEmptyCells[Random.Range(0, allEmptyCells.Count)]);
        }

        Vector2Int keyhole = keyholeCandidates[Random.Range(0, keyholeCandidates.Count)];

        // -----------------------------------------------------------------
        // Phase 2: Random flood-fill growth from keyhole (strict max 5 cells).
        // -----------------------------------------------------------------
        var pieceSet = new HashSet<Vector2Int> { keyhole };
        var piece = new List<Vector2Int> { keyhole };

        Vector2Int[] dirs =
        {
            new Vector2Int(1, 0),
            new Vector2Int(-1, 0),
            new Vector2Int(0, 1),
            new Vector2Int(0, -1)
        };

        while (piece.Count < maxPieceSize)
        {
            var frontier = new List<Vector2Int>();

            for (int i = 0; i < piece.Count; i++)
            {
                Vector2Int seed = piece[i];
                for (int d = 0; d < dirs.Length; d++)
                {
                    Vector2Int nb = seed + dirs[d];
                    if (nb.x < 0 || nb.x >= width || nb.y < 0 || nb.y >= height)
                        continue;
                    if (gridArray[nb.x, nb.y] == 1)
                        continue; // cannot occupy filled board cells
                    if (pieceSet.Contains(nb))
                        continue;

                    frontier.Add(nb);
                }
            }

            if (frontier.Count == 0)
                break;

            Vector2Int chosen = frontier[Random.Range(0, frontier.Count)];
            if (pieceSet.Add(chosen))
                piece.Add(chosen);
        }

        // -----------------------------------------------------------------
        // Phase 3: Normalize offsets so minX=minY=0 and return.
        // -----------------------------------------------------------------
        int minX = int.MaxValue;
        int minY = int.MaxValue;
        for (int i = 0; i < piece.Count; i++)
        {
            if (piece[i].x < minX) minX = piece[i].x;
            if (piece[i].y < minY) minY = piece[i].y;
        }

        for (int i = 0; i < piece.Count; i++)
        {
            result.absoluteCoords.Add(piece[i]);
            result.shapeOffsets.Add(new Vector2Int(piece[i].x - minX, piece[i].y - minY));
        }

        result.found = result.absoluteCoords.Count > 0;

        if (result.found)
        {
            if (usedNearFullLine)
            {
                string lineType = bestIsRow ? "row" : "column";
                Debug.Log($"[HeuristicSolver] God Piece built via keyhole on {lineType} {bestIndex} " +
                          $"(filled={bestFilled}/8), size={result.absoluteCoords.Count}.");
            }
            else
            {
                Debug.Log($"[HeuristicSolver] God Piece fallback mode (random empty keyhole), " +
                          $"size={result.absoluteCoords.Count}.");
            }
        }

        return result;
    }

    public struct MoveEvaluation
    {
        public bool found;
        public int score;
        public Vector2Int origin;
        public DraggableBlock block;
        public List<Vector2Int> coords;
    }
}

// =============================================================================
/// <summary>
/// Result payload from <see cref="HeuristicSolver.BuildGodPieceFootprint"/>.
/// Carries the board analysis needed to procedurally build a God Piece in the dock.
/// </summary>
public struct GodPieceData
{
    /// <summary>True when a viable footprint was found.</summary>
    public bool found;

    /// <summary>Absolute grid (x, y) coordinates that the piece occupies.</summary>
    public List<Vector2Int> absoluteCoords;

    /// <summary>
    /// Shape offsets normalised so min-x and min-y are both 0.
    /// Map to child UI positions via: anchoredPosition = (offset.x * 130, -offset.y * 130).
    /// </summary>
    public List<Vector2Int> shapeOffsets;

    /// <summary>Suggested tint color for this piece (neon green by default).</summary>
    public Color pieceColor;
}
