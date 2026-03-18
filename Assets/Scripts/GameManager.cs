using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI; // required for Image in CopilotFlightCoroutine (block tinting)

/// <summary>
/// All possible operational states the game loop can be in.
/// </summary>
public enum GameState
{
    /// <summary>Normal play — player can drag and place blocks.</summary>
    Playing,

    /// <summary>AI Copilot flight is in progress — board input is locked until placement commits.</summary>
    Hacking,

    /// <summary>A power-up animation (e.g. Format Drive nuke) is running — board input is locked.</summary>
    SystemCorrupted,

    /// <summary>Terminal state — no further interaction is permitted.</summary>
    GameOver
}

/// <summary>
/// Central game controller for the Malicious Block mini-game.
/// Handles score, listens for block placements, and checks for game over.
/// Attach this to a GameManager object in the scene.
/// </summary>
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    // Single source of truth for the high score save key
    private const string PrefKeyHighScore = "HighScore";

    [Header("References")]
    [SerializeField] private GridManager gridManager;
    [SerializeField] private BlockSpawner blockSpawner;
    [SerializeField] private HeuristicSolver heuristicSolver;
    [SerializeField] private ComboEngine comboEngine;
    [Tooltip("Shared balancing data. Create via Assets ▸ Create ▸ MaliciousBlock ▸ Game Config.")]
    [SerializeField] private GameConfig config;

    [Header("RAM Economy")]
    [Tooltip("Current RAM accumulated from line clears.")]
    public float currentRAM = 0f;
    [Tooltip("Runtime RAM cap derived from payload upgrade tiers. Kept for compatibility with existing UI references.")]
    public float maxRAM = 100f;

    [Header("RAM Tier Settings")]
    [Tooltip("RAM required to fill one meter tier.")]
    [SerializeField] private float ramPerTier = 100f;
    [Tooltip("Optional VFX spawner that shoots RAM particles into the bar.")]
    [SerializeField] private DataSiphonVFX dataSiphonVFX;

    [Header("Manual Attack Mode")]
    [Tooltip(
        "When enabled, full lines detected after a block placement are NOT cleared immediately.\n" +
        "Instead they glow gold and wait until ExecuteManualAttack() is called via the Attack button.\n" +
        "OnLinesCleared (and BattleManager damage) only fires on manual execution.")]
    public bool isManualMode = false;

    private int score;
    private int highScore;
    private Coroutine pendingGameOverCheck;

    // -------------------------------------------------------------------------
    // State machine
    // -------------------------------------------------------------------------

    private GameState _currentState;

    /// <summary>The current operational state of the game loop.</summary>
    public GameState CurrentState => _currentState;

    /// <summary>
    /// Backward-compatibility shim — external scripts that read
    /// <c>isGameOver</c> continue to work without modification.
    /// </summary>
    public bool isGameOver => _currentState == GameState.GameOver;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        // Auto-wire references if not assigned
        if (gridManager == null)
        {
            gridManager = FindFirstObjectByType<GridManager>();
        }

        if (blockSpawner == null)
        {
            blockSpawner = FindFirstObjectByType<BlockSpawner>();
        }

        if (heuristicSolver == null)
        {
            heuristicSolver = FindFirstObjectByType<HeuristicSolver>();
        }

        if (comboEngine == null)
        {
            comboEngine = FindFirstObjectByType<ComboEngine>();
            if (comboEngine == null)
            {
                comboEngine = gameObject.AddComponent<ComboEngine>();
            }
        }

        if (dataSiphonVFX == null)
        {
            dataSiphonVFX = FindFirstObjectByType<DataSiphonVFX>();
        }
    }

    private void OnEnable()
    {
        GameEvents.OnSystemReboot += HandleSystemReboot;
    }

    private void OnDisable()
    {
        GameEvents.OnSystemReboot -= HandleSystemReboot;
    }

    private void Start()
    {
        // Load persisted high score then broadcast initial state to all UI subscribers
        highScore = PlayerPrefs.GetInt(PrefKeyHighScore, 0);
        UpdateHighScoreUI();

        // Broadcast initial score, threat level, and DDoS state
        UpdateScoreUI();
        UpdateThreatUI();

        int initialFrozenTurns = blockSpawner != null ? blockSpawner.frozenTurns : 0;
        UpdateDdosUI(initialFrozenTurns);
        RefreshRamUI();

        ChangeState(GameState.Playing);
    }

    private void Update()
    {
        if (_currentState == GameState.GameOver)
            return;
    }

    // -------------------------------------------------------------------------
    // State machine API
    // -------------------------------------------------------------------------

    /// <summary>
    /// Transitions to <paramref name="newState"/>, broadcasts
    /// <see cref="GameEvents.OnStateChanged"/>, and logs the transition.
    /// Calling with the current state is a no-op.
    /// </summary>
    public void ChangeState(GameState newState)
    {
        if (_currentState == newState)
            return;

        GameState previous = _currentState;
        _currentState = newState;

        Debug.Log($"[GameManager] State: {previous} → {newState}");
        GameEvents.OnStateChanged?.Invoke(newState);
    }

    /// <summary>
    /// Returns <c>true</c> when the current state permits block placement
    /// and score changes (<see cref="GameState.Playing"/> or
    /// <see cref="GameState.Hacking"/>).
    /// </summary>
    private bool IsInteractionAllowed() =>
        _currentState == GameState.Playing || _currentState == GameState.Hacking;

    // -------------------------------------------------------------------------

    /// <summary>
    /// Broadcasts the current DDoS freeze state to subscribed UI listeners.
    /// Called by BlockSpawner whenever frozenTurns changes.
    /// </summary>
    public void UpdateDdosUI(int turnsRemaining)
    {
        GameEvents.OnDdosStateChanged?.Invoke(turnsRemaining);
    }

    /// <summary>
    /// Broadcasts the current magic/RAM value (0–100) to subscribed UI listeners.
    /// </summary>
    public void UpdateRamBar(float targetFillPercentage)
    {
        int intValue = Mathf.RoundToInt(Mathf.Clamp01(targetFillPercentage) * 100f);
        GameEvents.OnMagicUpdated?.Invoke(intValue);
    }

    /// <summary>Current score accessor for external systems (e.g. AI director, BlockSpawner).</summary>
    public int Score => score;

    /// <summary>High score accessor used by GameUIManager to initialise the UI on Start.</summary>
    public int HighScore => highScore;

    /// <summary>
    /// Called when a block is successfully placed on the grid.
    /// linesCleared: number of full lines removed by this placement.
    /// Awards base points for the placement and bonus for lines cleared.
    /// The actual game-over check is triggered by the BlockSpawner once
    /// it has finished refilling the dock.
    /// </summary>
    public void OnBlockPlaced(int linesCleared)
    {
        // Placement is only meaningful during normal play or an AI Copilot move.
        if (!IsInteractionAllowed())
            return;

        // Notify haptics / analytics listeners that a block just landed.
        GameEvents.OnBlockPlaced?.Invoke();
        int points = 10;

        // Combo-scaled line clear score from ComboEngine.
        if (linesCleared > 0)
        {
            if (comboEngine != null)
            {
                int currentMultiplier;
                points += comboEngine.CalculateScore(linesCleared, out currentMultiplier);
            }
            else
            {
                points += 100 * linesCleared;
            }
        }

        score += points;
        UpdateScoreUI();
        UpdateHighScoreIfNeeded();
        UpdateThreatUI();

		// Re-check immediately after each successful placement so we can
		// detect "no moves left" soft-locks even when spawn spots are not empty.
		StartGameOverCheck();
	}

	/// <summary>
	/// Called by Manual Attack execution to award score for deferred lines.
	/// Normal mode handles this inside OnBlockPlaced directly.
	/// </summary>
	public void AddComboScore(int linesCleared)
	{
		if (linesCleared <= 0 || !IsInteractionAllowed()) return;
		
		int points = 0;
		if (comboEngine != null)
		{
			int currentMultiplier;
			points += comboEngine.CalculateScore(linesCleared, out currentMultiplier);
		}
		else
		{
			points += 100 * linesCleared;
		}

		score += points;
		UpdateScoreUI();
		UpdateHighScoreIfNeeded();
		UpdateThreatUI();
	}

	/// <summary>
    /// Adds a raw point value to the score without going through the
    /// normal per-placement flow. Used by special events like the
    /// Format Drive nuke to inject points directly.
    /// </summary>
    public void AddScore(int amount)
    {
        if (_currentState == GameState.GameOver || amount <= 0)
            return;

        score += amount;
        UpdateScoreUI();
        UpdateHighScoreIfNeeded();
    }

    /// <summary>
    /// Entry point invoked by the BlockSpawner after it has (re)filled
    /// the spawn dock. Uses the spawner's GetActiveBlocks handshake to
    /// determine which blocks still need to be evaluated for moves.
    /// </summary>
    public void StartGameOverCheck()
    {
        // Don't schedule a check while a power-up animation holds the board,
        // and obviously not if the game has already ended.
        if (!IsInteractionAllowed())
            return;

        if (gridManager == null || blockSpawner == null)
        {
            Debug.LogWarning("[GameManager] StartGameOverCheck aborted: missing GridManager or BlockSpawner reference.");
            return;
        }

        // Coalesce multiple requests in the same frame and defer the actual
        // scan until end-of-frame so Destroy()'d blocks are gone from spawn spots.
        if (pendingGameOverCheck == null)
        {
            pendingGameOverCheck = StartCoroutine(DeferredGameOverCheck());
        }
    }

    private IEnumerator DeferredGameOverCheck()
    {
        yield return new WaitForEndOfFrame();
        pendingGameOverCheck = null;

        if (_currentState == GameState.GameOver || gridManager == null || blockSpawner == null)
            yield break;

        // Wait for all DOTween clear animations to finish before evaluating
        // the board. This prevents a race condition where a line is still
        // visually clearing when the game-over scan runs.
        if (gridManager.isAnimating)
            yield return new WaitUntil(() => !gridManager.isAnimating);

        List<DraggableBlock> remainingBlocks = blockSpawner.GetActiveBlocks();
        if (remainingBlocks == null || remainingBlocks.Count == 0)
        {
            Debug.Log("[GameManager] StartGameOverCheck: no active blocks in spawn area; skipping.");
            yield break;
        }

        CheckGameOver(remainingBlocks);
    }

    /// <summary>
    /// Evaluates whether any of the remaining blocks in the spawn dock
    /// can legally fit anywhere on the current grid. If not, triggers game over.
    /// This method is invoked from a coroutine that waits for the end of
    /// the frame so the board and spawn area are fully up to date.
    /// </summary>
    public void CheckGameOver(List<DraggableBlock> remainingBlocks)
    {
        if (_currentState == GameState.GameOver)
            return;

        Debug.Log($"[GameManager] Checking moves for {remainingBlocks?.Count ?? 0} blocks in spawn area...");

        if (remainingBlocks == null || remainingBlocks.Count == 0)
            return;

        bool possibleMoveFound = false;
        int evaluableBlocks = 0;

        // For each remaining block in the dock, see if it has at least
        // one valid placement on the grid by scanning all 100 cells using
        // the block's actual footprint (child piece positions).
        for (int i = 0; i < remainingBlocks.Count; i++)
        {
            DraggableBlock block = remainingBlocks[i];
            if (block == null)
                continue;

            // Skip transient empty containers (e.g., a block just placed this
            // frame whose child pieces were reparented into the grid).
            if (block.transform.childCount == 0)
                continue;

            evaluableBlocks++;

            string blockName = block.name;

            bool hasValidPlacement = HasAnyValidPlacement(block, blockName);
            Debug.Log($"[GameOverCheck] Block '{blockName}' validPlacement={hasValidPlacement}");

            if (hasValidPlacement)
            {
                possibleMoveFound = true;
                break;
            }
        }

        // If everything was transient/empty this frame, don't force game over.
        // A subsequent deferred check will evaluate the stable spawned set.
        if (evaluableBlocks == 0)
        {
            Debug.Log("[GameOverCheck] No evaluable blocks this frame; deferring decision.");
            return;
        }

        // If we reached here with no possible moves, trigger Grid Saturated.
        if (!possibleMoveFound)
        {
            Debug.Log("[GameManager] GRID SATURATED! Firing event.");
            GameEvents.OnGridSaturated?.Invoke();
        }
    }

    /// <summary>
    /// Returns true if the given block has at least one valid placement
    /// on the current grid. The footprint is derived from the
    /// block's child piece positions, taking into account the inverted
    /// UI Y-axis.
    /// </summary>
    private bool HasAnyValidPlacement(DraggableBlock block, string blockName)
    {
        if (gridManager == null || block == null)
            return false;

        // Special weapon rules mirror DraggableBlock.OnEndDrag behaviour.
        if (block.isFormatDrive || block.isDdosAttack)
        {
            return gridManager.Width > 0 && gridManager.Height > 0;
        }

        if (block.isQuarantine)
        {
            for (int x = 0; x < gridManager.Width; x++)
            {
                for (int y = 0; y < gridManager.Height; y++)
                {
                    if (gridManager.IsCellFilled(x, y))
                        return true;
                }
            }

            return false;
        }

        // Prefer explicit shape data when available.
        IReadOnlyList<Vector2Int> shape = block.ShapeCells;

        // Fallback: derive shape from actual piece transforms for prefabs
        // that don't have ShapeCells configured in the inspector.
        if (shape == null || shape.Count == 0)
        {
            IReadOnlyList<Vector2Int> cached = block.CachedShapeOffsets;
            if (cached != null && cached.Count > 0)
            {
                shape = cached;
                Debug.Log($"[GameManager] HasAnyValidPlacement: block {blockName} missing ShapeCells, using cached offsets ({cached.Count} cells).");
            }
            else if (!TryBuildShapeOffsetsFromPieceRects(block, out List<Vector2Int> derivedShape) || derivedShape.Count == 0)
            {
                Debug.LogWarning($"[GameManager] HasAnyValidPlacement: block {blockName} has neither ShapeCells nor derivable piece offsets.");
                return false;
            }
            else
            {
                shape = derivedShape;
                Debug.Log($"[GameManager] HasAnyValidPlacement: block {blockName} missing ShapeCells, using derived offsets ({derivedShape.Count} cells).");
            }
        }

        int gridWidth = gridManager.Width;
        int gridHeight = gridManager.Height;

        // Brute force over every origin on the active grid size
        for (int x = 0; x < gridWidth; x++)
        {
            for (int y = 0; y < gridHeight; y++)
            {
                if (CanPlaceShapeAt(shape, x, y))
                {
                    Debug.Log($"Valid spot found at: {x},{y} for block {blockName}");
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true if all cells of the shape, when translated so that
    /// its origin (0,0) lies on (originX, originY), are in-bounds and empty.
    /// </summary>
    private bool CanPlaceShapeAt(IReadOnlyList<Vector2Int> shape, int originX, int originY)
    {
        for (int i = 0; i < shape.Count; i++)
        {
            Vector2Int offset = shape[i];
            int x = originX + offset.x;
            int y = originY + offset.y;

            if (x < 0 || x >= gridManager.Width || y < 0 || y >= gridManager.Height)
                return false;

            if (gridManager.IsCellFilled(x, y))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Builds normalized cell offsets from a block's direct piece rects.
    /// The cell step is inferred from the piece layout itself, so this works
    /// even if the prefab's local spacing differs from the board step.
    /// </summary>
    private bool TryBuildShapeOffsetsFromPieceRects(DraggableBlock block, out List<Vector2Int> offsets)
    {
        offsets = new List<Vector2Int>();
        if (block == null)
            return false;

        IReadOnlyList<RectTransform> pieceRects = block.PieceRects;
        if (pieceRects == null || pieceRects.Count == 0)
            return false;

        List<Vector2> localPoints = new List<Vector2>(pieceRects.Count);
        float minX = float.MaxValue;
        float maxY = float.MinValue;

        for (int i = 0; i < pieceRects.Count; i++)
        {
            RectTransform piece = pieceRects[i];
            if (piece == null)
                continue;

            Vector2 point = piece.localPosition;
            localPoints.Add(point);

            if (point.x < minX) minX = point.x;
            if (point.y > maxY) maxY = point.y;
        }

        if (localPoints.Count == 0)
            return false;

        float inferredStep = InferPieceStep(localPoints);
        if (inferredStep <= 0f)
            inferredStep = 130f;

        HashSet<Vector2Int> used = new HashSet<Vector2Int>();
        for (int i = 0; i < localPoints.Count; i++)
        {
            Vector2 p = localPoints[i];
            int offsetX = Mathf.RoundToInt((p.x - minX) / inferredStep);
            int offsetY = Mathf.RoundToInt((maxY - p.y) / inferredStep); // invert Y
            Vector2Int cellOffset = new Vector2Int(offsetX, offsetY);

            if (used.Add(cellOffset))
            {
                offsets.Add(cellOffset);
            }
        }

        return offsets.Count > 0;
    }

    /// <summary>
    /// Infers the base spacing between block pieces from their local points.
    /// Uses the smallest non-zero delta on either axis.
    /// </summary>
    private float InferPieceStep(List<Vector2> points)
    {
        float minDelta = float.MaxValue;

        for (int i = 0; i < points.Count; i++)
        {
            for (int j = i + 1; j < points.Count; j++)
            {
                float dx = Mathf.Abs(points[i].x - points[j].x);
                float dy = Mathf.Abs(points[i].y - points[j].y);

                if (dx > 0.01f && dx < minDelta)
                    minDelta = dx;

                if (dy > 0.01f && dy < minDelta)
                    minDelta = dy;
            }
        }

        return minDelta == float.MaxValue ? 0f : minDelta;
    }

    /// <summary>
    /// Activates the game over state, shows the game over UI, and plays
    /// a failure sound. Safe to call multiple times; subsequent calls
    /// are ignored once the game is over.
    /// </summary>
    public void TriggerGameOver()
    {
        if (_currentState == GameState.GameOver)
            return;

        ChangeState(GameState.GameOver);

        // Debug hook so we can see exactly when game over fires
        Debug.Log("Game Over Triggered!");

        // Notify all UI listeners — GameUIManager will show the game over panel
        GameEvents.OnGameOver?.Invoke();

        // Play a failure/error sound to punctuate the loss.
        if (AudioManager.Instance != null && AudioManager.Instance.errorSound != null)
        {
            AudioManager.Instance.PlaySFX(AudioManager.Instance.errorSound);
        }

        // Hard stop any remaining block interactions.
        var blocks = FindObjectsByType<DraggableBlock>(FindObjectsSortMode.None);
        for (int i = 0; i < blocks.Length; i++)
        {
            DraggableBlock block = blocks[i];
            if (block == null)
                continue;

            var cg = block.GetComponent<CanvasGroup>();
            if (cg != null)
                cg.blocksRaycasts = false;

            block.enabled = false;
        }
    }

    /// <summary>Broadcasts the current score to all subscribed UI listeners.</summary>
    private void UpdateScoreUI()
    {
        GameEvents.OnScoreUpdated?.Invoke(score);
    }

    /// <summary>Broadcasts the current high score to all subscribed UI listeners.</summary>
    private void UpdateHighScoreUI()
    {
        GameEvents.OnHighScoreUpdated?.Invoke(highScore);
    }

    /// <summary>
    /// Checks whether the current score beats the saved high score and
    /// persists/updates the UI immediately if so.
    /// </summary>
    private void UpdateHighScoreIfNeeded()
    {
        if (score > highScore)
        {
            highScore = score;
            PlayerPrefs.SetInt(PrefKeyHighScore, highScore);
            PlayerPrefs.Save();
            UpdateHighScoreUI();
        }
    }

    /// <summary>
    /// Increases currentRAM by amount, clamps it to the current upgrade-tier
    /// capacity, and updates the RAM UI using per-tier fill progress.
    /// </summary>
    public void AddRAM(float amount)
    {
        float perTier = Mathf.Max(1f, ramPerTier);
        float absoluteMaxRam = GetAbsoluteMaxRam();
        maxRAM = absoluteMaxRam;

        float previousRam = currentRAM;
        currentRAM = Mathf.Clamp(currentRAM + amount, 0f, absoluteMaxRam);

        int previousTierThresholdCount = Mathf.FloorToInt(previousRam / perTier);
        int currentTierThresholdCount = Mathf.FloorToInt(currentRAM / perTier);

        if (amount > 0f && currentTierThresholdCount > previousTierThresholdCount)
        {
            for (int crossed = previousTierThresholdCount + 1; crossed <= currentTierThresholdCount; crossed++)
            {
                GameEvents.OnPayloadGenerated?.Invoke();
            }
        }

        RefreshRamUI();

        if (amount > 0f && dataSiphonVFX != null)
        {
            Vector2 startScreenPos = GetDefaultRamSiphonStartScreenPos();
            dataSiphonVFX.SpawnDataParticles(startScreenPos);
        }

        if (amount > 0f && previousRam < absoluteMaxRam && currentRAM >= absoluteMaxRam)
        {
            Debug.Log("RAM FULL! Power-Up Ready!");
            if (AudioManager.Instance != null && AudioManager.Instance.ramFullSound != null)
            {
                AudioManager.Instance.PlaySFX(AudioManager.Instance.ramFullSound);
            }
        }
    }

    private Vector2 GetDefaultRamSiphonStartScreenPos()
    {
        if (gridManager != null)
        {
            int centerX = Mathf.Clamp(gridManager.Width / 2, 0, gridManager.Width - 1);
            int centerY = Mathf.Clamp(gridManager.Height / 2, 0, gridManager.Height - 1);
            if (gridManager.TryGetCellWorldPosition(centerX, centerY, out Vector3 worldPos))
            {
                return RectTransformUtility.WorldToScreenPoint(null, worldPos);
            }
        }

        return new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
    }

    /// <summary>
    /// Empties the RAM bar. Called by GridManager when a Format Drive
    /// power-up is used.
    /// </summary>
    public void ResetRAM()
    {
        currentRAM = 0f;
        RefreshRamUI();
    }

    /// <summary>
    /// Reduces current RAM by a fixed amount and refreshes tier-based UI.
    /// Intended for payload consumption from inventory slots.
    /// </summary>
    public void ReduceRam(float amount)
    {
        if (amount <= 0f)
            return;

        AddRAM(-amount);
    }

    // -------------------------------------------------------------------------
    // System Reboot (Perfect Clear)
    // -------------------------------------------------------------------------

    private const int SystemRebootScoreBonus = 5000;

    /// <summary>
    /// Triggered by <see cref="GameEvents.OnSystemReboot"/> when GridManager
    /// confirms a Perfect Clear. Awards a large score bonus and instantly
    /// fills the RAM bar to maximum capacity.
    /// </summary>
    private void HandleSystemReboot()
    {
        if (!IsInteractionAllowed())
            return;

        Debug.Log("[GameManager] SYSTEM REBOOT — awarding bonus and filling RAM.");

        // Massive score bonus
        score += SystemRebootScoreBonus;
        UpdateScoreUI();
        UpdateHighScoreIfNeeded();

        // Instantly fill RAM to current absolute capacity and broadcast the update.
        currentRAM = GetAbsoluteMaxRam();
        RefreshRamUI();

        // Broadcast the reboot for UI effects (flash, fanfare, etc.)
        // GameUIManager can subscribe to OnSystemReboot independently.
    }

    /// <summary>
    /// Returns true when the RAM bar has reached maximum capacity,
    /// signalling that a Format Drive power-up should be spawned.
    /// </summary>
    public bool IsRamFull()
    {
        return currentRAM >= GetAbsoluteMaxRam();
    }

    /// <summary>
    /// Consumes full RAM to let the heuristic Copilot choose and place the best move.
    /// Hook this to a UI button or event trigger.
    /// </summary>
    public void ActivateCopilot()
    {
        // Copilot can only be activated from normal play — not during an
        // in-flight animation, a power-up, or after game over.
        if (_currentState != GameState.Playing)
            return;

        if (currentRAM < GetAbsoluteMaxRam())
        {
            if (AudioManager.Instance != null && AudioManager.Instance.errorSound != null)
            {
                AudioManager.Instance.PlaySFX(AudioManager.Instance.errorSound);
            }
            return;
        }

        // RAM cost
        currentRAM = 0f;
        RefreshRamUI();

        if (heuristicSolver == null)
        {
            heuristicSolver = FindFirstObjectByType<HeuristicSolver>();
        }

        if (heuristicSolver == null || blockSpawner == null || gridManager == null)
            return;

        List<DraggableBlock> activeBlocks = blockSpawner.GetActiveBlocks();
        if (activeBlocks == null || activeBlocks.Count == 0)
            return;

        HeuristicSolver.MoveEvaluation best = default;
        bool found = false;

        for (int i = 0; i < activeBlocks.Count; i++)
        {
            DraggableBlock currentBlock = activeBlocks[i];
            if (currentBlock == null || currentBlock.transform.childCount == 0)
                continue;

            HeuristicSolver.MoveEvaluation eval = heuristicSolver.FindBestMove(currentBlock.CachedShapeOffsets, currentBlock);
            if (!eval.found)
            {
                eval = heuristicSolver.FindBestMoveForBlock(currentBlock);
            }

            if (!eval.found)
                continue;

            if (!found || eval.score > best.score)
            {
                best = eval;
                found = true;
            }
        }

        if (!found || best.block == null || best.coords == null || best.coords.Count == 0)
        {
            if (AudioManager.Instance != null && AudioManager.Instance.errorSound != null)
            {
                AudioManager.Instance.PlaySFX(AudioManager.Instance.errorSound);
            }
            return;
        }

        Debug.Log($"[Copilot] Selected '{best.block.name}' score={best.score} origin=({best.origin.x},{best.origin.y})");

        // Lock input for the duration of the flight coroutine.
        ChangeState(GameState.Hacking);
        StartCoroutine(CopilotFlightCoroutine(best));
    }

    /// <summary>
    /// Tints the selected block cyan, smoothly flies it to the target grid cell
    /// over 0.15 seconds, then commits placement with camera shake and SFX.
    /// </summary>
    private IEnumerator CopilotFlightCoroutine(HeuristicSolver.MoveEvaluation best)
    {
        const float flightDuration = 0.15f;

        // Capture the original piece color before tinting.
        Color originalBlockColor = Color.white;
        Image[] blockImages = best.block.GetComponentsInChildren<Image>(false);
        foreach (Image img in blockImages)
        {
            if (img.gameObject != best.block.gameObject)
            {
                originalBlockColor = img.color;
                break;
            }
        }

        // Tint the block cyan so the player can see it "activating".
        best.block.SetBlockColor(Color.cyan);

        // Fly the block's RectTransform from its dock position to the target cell.
        RectTransform rect = best.block.GetComponent<RectTransform>();
        if (rect != null && gridManager.TryGetCellWorldPosition(best.origin.x, best.origin.y, out Vector3 targetWorldPos))
        {
            Vector3 startPos = rect.position;
            float elapsed = 0f;

            while (elapsed < flightDuration)
            {
                elapsed += Time.deltaTime;
                rect.position = Vector3.Lerp(startPos, targetWorldPos, elapsed / flightDuration);
                yield return null;
            }

            // Guarantee exact landing position.
            rect.position = targetWorldPos;
        }

        // Restore original color now that the block has landed.
        best.block.SetBlockColor(originalBlockColor);

        // Heavy impact feedback — fires only AFTER flight completes.
        if (CameraShake.Instance != null)
        {
            CameraShake.Instance.Shake(0.25f, 55f);
        }

        // Distinct high-pitch SFX for AI move.
        if (AudioManager.Instance != null && AudioManager.Instance.sfxSource != null)
        {
            AudioClip aiClip = AudioManager.Instance.ddosSound != null
                ? AudioManager.Instance.ddosSound
                : AudioManager.Instance.blockPlaceSound;

            if (aiClip != null)
            {
                float originalPitch = AudioManager.Instance.sfxSource.pitch;
                AudioManager.Instance.sfxSource.pitch = 1.35f;
                AudioManager.Instance.sfxSource.PlayOneShot(aiClip);
                AudioManager.Instance.sfxSource.pitch = originalPitch;
            }
        }

        // Commit via existing placement pipeline.
        int linesCleared = gridManager.PlaceBlock(best.block, best.coords);
        gridManager.ClearPreview();

        // Restore normal play before calling OnBlockPlaced so that method's
        // IsInteractionAllowed() check passes (Hacking is also allowed, but
        // restoring here keeps state transitions explicit and symmetric).
        ChangeState(GameState.Playing);
        OnBlockPlaced(linesCleared);
    }

    private float GetAbsoluteMaxRam()
    {
        float perTier = Mathf.Max(1f, ramPerTier);
        int payloadTierCount = 1;
        if (CurrencyManager.Instance != null)
        {
            payloadTierCount = Mathf.Clamp(CurrencyManager.Instance.payloadUpgradeLevel, 1, 3);
        }

        return perTier * payloadTierCount;
    }

    private float GetCurrentTierFillAmount()
    {
        float perTier = Mathf.Max(1f, ramPerTier);
        float absoluteMaxRam = GetAbsoluteMaxRam();
        if (absoluteMaxRam <= 0f)
            return 0f;

        if (currentRAM >= absoluteMaxRam)
            return 1f;

        float ramWithinTier = currentRAM % perTier;
        return Mathf.Clamp01(ramWithinTier / perTier);
    }

    private int GetCurrentRamTier()
    {
        float perTier = Mathf.Max(1f, ramPerTier);

        int tier = Mathf.FloorToInt(Mathf.Max(currentRAM - 0.0001f, 0f) / perTier) + 1;
        return Mathf.Clamp(tier, 1, 3);
    }

    private void RefreshRamUI()
    {
        maxRAM = GetAbsoluteMaxRam();
        UpdateRamBar(GetCurrentTierFillAmount());
    }

    /// <summary>
    /// Broadcasts the current board threat level and panic state to all
    /// subscribed UI listeners. GameUIManager is responsible for all
    /// visual updates (bar animation, color, warning text).
    /// </summary>
    public void UpdateThreatUI()
    {
        if (gridManager == null)
            return;

        float fullness   = Mathf.Clamp01(gridManager.GetBoardFullnessPercentage());
        bool  ddosActive  = blockSpawner != null && blockSpawner.frozenTurns > 0;
        float threshold   = config != null ? config.criticalThreatThreshold : 0.8f;
        bool  isCritical  = !ddosActive && fullness >= threshold;

        int threatInt = Mathf.RoundToInt(fullness * 100f);
        GameEvents.OnThreatUpdated?.Invoke(threatInt);
        GameEvents.OnThreatCritical?.Invoke(isCritical);

        // If the board is completely full, the evil AI has won.
        if (_currentState != GameState.GameOver && fullness >= 1f)
        {
            TriggerGameOver();
        }
    }

    /// <summary>
    /// Reloads the current scene. Hook this to a UI button on the
    /// game over panel to allow restarting the game.
    /// </summary>
    public void RestartGame()
    {
        var currentScene = SceneManager.GetActiveScene();
        SceneManager.LoadScene(currentScene.buildIndex);
    }
}
