using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Simulates all valid placements for a falling block and selects the move
/// with the lowest board danger score.
/// </summary>
public class AI_Copilot : MonoBehaviour
{
    [SerializeField] private BoardEvaluator boardEvaluator;

    private const float GridCellStep = 130f;

    public struct OptimalMoveResult
    {
        public bool found;
        public int x;
        public int rotation;
        public float dangerScore;
    }

    /// <summary>
    /// Finds the best X and rotation for the current falling piece by
    /// simulating drops against a cloned grid and minimizing danger score.
    /// </summary>
    public OptimalMoveResult FindOptimalMove(GameObject currentFallingBlockPrefab, Transform[,] currentGrid)
    {
        OptimalMoveResult best = new OptimalMoveResult
        {
            found = false,
            x = 0,
            rotation = 0,
            dangerScore = float.PositiveInfinity
        };

        if (currentGrid == null)
            return best;

        int gridWidth = currentGrid.GetLength(0);
        int gridHeight = currentGrid.GetLength(1);
        if (gridWidth <= 0 || gridHeight <= 0)
            return best;

        if (boardEvaluator == null)
            boardEvaluator = FindFirstObjectByType<BoardEvaluator>();
        if (boardEvaluator == null)
            return best;

        List<Vector2Int> baseOffsets = ExtractBlockOffsets(currentFallingBlockPrefab);
        if (baseOffsets.Count == 0)
            return best;

        Transform marker = currentFallingBlockPrefab != null ? currentFallingBlockPrefab.transform : transform;

        for (int x = 0; x < gridWidth; x++)
        {
            for (int rotationIndex = 0; rotationIndex < 4; rotationIndex++)
            {
                int rotation = rotationIndex * 90;
                List<Vector2Int> rotatedOffsets = RotateOffsets(baseOffsets, rotation);

                int landingY = FindLandingY(currentGrid, gridWidth, gridHeight, rotatedOffsets, x);
                if (landingY < 0)
                    continue;

                Transform[,] tempGrid = CloneGrid(currentGrid);
                PlacePiece(tempGrid, rotatedOffsets, x, landingY, marker);

                float score = boardEvaluator.CalculateDangerScore(tempGrid);
                if (!best.found || score < best.dangerScore)
                {
                    best.found = true;
                    best.x = x;
                    best.rotation = rotation;
                    best.dangerScore = score;
                }
            }
        }

        return best;
    }

    private static Transform[,] CloneGrid(Transform[,] source)
    {
        int width = source.GetLength(0);
        int height = source.GetLength(1);
        Transform[,] clone = new Transform[width, height];

        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                clone[x, y] = source[x, y];
            }
        }

        return clone;
    }

    private static int FindLandingY(Transform[,] grid, int width, int height, List<Vector2Int> offsets, int originX)
    {
        int originY = 0;

        if (!CanPlace(grid, width, height, offsets, originX, originY))
            return -1;

        while (CanPlace(grid, width, height, offsets, originX, originY + 1))
        {
            originY++;
        }

        return originY;
    }

    private static bool CanPlace(Transform[,] grid, int width, int height, List<Vector2Int> offsets, int originX, int originY)
    {
        for (int i = 0; i < offsets.Count; i++)
        {
            int x = originX + offsets[i].x;
            int y = originY + offsets[i].y;

            if (x < 0 || x >= width || y < 0 || y >= height)
                return false;

            if (grid[x, y] != null)
                return false;
        }

        return true;
    }

    private static void PlacePiece(Transform[,] grid, List<Vector2Int> offsets, int originX, int originY, Transform marker)
    {
        for (int i = 0; i < offsets.Count; i++)
        {
            int x = originX + offsets[i].x;
            int y = originY + offsets[i].y;
            grid[x, y] = marker;
        }
    }

    private List<Vector2Int> ExtractBlockOffsets(GameObject block)
    {
        List<Vector2Int> offsets = new List<Vector2Int>();

        if (block == null)
            return offsets;

        DraggableBlock draggable = block.GetComponent<DraggableBlock>();
        if (draggable != null)
        {
            IReadOnlyList<Vector2Int> cached = draggable.CachedShapeOffsets;
            if (cached != null && cached.Count > 0)
            {
                for (int i = 0; i < cached.Count; i++)
                {
                    if (!offsets.Contains(cached[i]))
                        offsets.Add(cached[i]);
                }
                return offsets;
            }

            IReadOnlyList<Vector2Int> shape = draggable.ShapeCells;
            if (shape != null && shape.Count > 0)
            {
                for (int i = 0; i < shape.Count; i++)
                {
                    if (!offsets.Contains(shape[i]))
                        offsets.Add(shape[i]);
                }
                return offsets;
            }
        }

        for (int i = 0; i < block.transform.childCount; i++)
        {
            RectTransform child = block.transform.GetChild(i) as RectTransform;
            if (child == null)
                continue;

            Vector3 localPos = child.localPosition;
            int ox = Mathf.RoundToInt(localPos.x / GridCellStep);
            int oy = Mathf.RoundToInt(-localPos.y / GridCellStep);
            Vector2Int offset = new Vector2Int(ox, oy);

            if (!offsets.Contains(offset))
                offsets.Add(offset);
        }

        if (offsets.Count == 0)
            offsets.Add(Vector2Int.zero);

        return offsets;
    }

    private static List<Vector2Int> RotateOffsets(List<Vector2Int> offsets, int rotation)
    {
        List<Vector2Int> rotated = new List<Vector2Int>(offsets.Count);

        for (int i = 0; i < offsets.Count; i++)
        {
            Vector2Int p = offsets[i];
            Vector2Int r;

            switch (rotation)
            {
                case 90:
                    r = new Vector2Int(p.y, -p.x);
                    break;
                case 180:
                    r = new Vector2Int(-p.x, -p.y);
                    break;
                case 270:
                    r = new Vector2Int(-p.y, p.x);
                    break;
                default:
                    r = p;
                    break;
            }

            if (!rotated.Contains(r))
                rotated.Add(r);
        }

        return rotated;
    }
}
