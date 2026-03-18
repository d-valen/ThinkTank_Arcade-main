using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using DG.Tweening;
/// <summary>
/// Manages a 2D UI grid for the Malicious Block mini‑game.
/// Attach this to an empty GameObject and assign the GameBoard
/// (the parent with the GridLayoutGroup and 100 Image children).
/// </summary>
public class GridManager : MonoBehaviour
{
	[Header("Grid Setup")]
	[Tooltip("Parent transform that holds the 10x10 Image cells (GameBoard panel).")]
	[SerializeField] private Transform gameBoardParent;

	[Tooltip("Number of columns in the grid (X size).")]
	[SerializeField] private int gridWidth = 10;

	[Tooltip("Number of rows in the grid (Y size).")]
	[SerializeField] private int gridHeight = 10;

	[Header("Visuals")]
	[Tooltip("Color used for empty cells.")]
	[SerializeField] private Color emptyCellColor = new Color32(0x0A, 0x11, 0x28, 0xFF); // #0A1128

	[Header("Format Drive Preview")]
	[Tooltip("A 3x3-sized RectTransform overlaid on the grid to highlight the Format Drive blast area. "
		   + "Parent it to the same canvas layer as the grid and disable it by default.")]
	public RectTransform dangerReticle;

	[Header("Power-Up VFX")]
	[Tooltip("Explosion prefab spawned at the center cell when Format Drive detonates.")]
	public GameObject explosionPrefab;
	[Tooltip("Lightning/zap prefab spawned on each matched cell during Quantum Purge.")]
	public GameObject quantumLightningPrefab;

	[Header("Placement VFX")]
	[Tooltip("Overlay prefab (requires CanvasGroup) that flashes and fades on each cell when a block is locked in.")]
	public GameObject gridFlashPrefab;

	[Tooltip("Color used to highlight pending full lines in Manual Attack mode. Default: gold.")]
	[SerializeField] private Color readyGlowColor        = new Color(1f, 0.84f, 0f, 1f);

	// Backing storage for the grid
	private Image[,] cellImages;
	private bool[,] cellFilled;

	/// <summary>
	/// True while any DOTween clear animation is still running.
	/// GameManager waits on this before evaluating game-over conditions.
	/// </summary>
	public bool isAnimating;

	// Reference counter: incremented each time a DOTween tween is spawned,
	// decremented in its OnComplete. isAnimating goes false when it hits 0.
	private int _activeTweenCount;

	// Tracks which cells are currently being used as a "ghost" preview.
	private readonly List<Vector2Int> previewCells = new List<Vector2Int>();

	// ── Manual Attack Mode ───────────────────────────────────────────────────
	// When GameManager.isManualMode is true, full rows/columns are stored here
	// instead of being cleared immediately. ExecuteManualAttack() drains them.

	/// <summary>Blocks currently soft-placed on the board waiting to be committed or picked up.</summary>
	public readonly List<DraggableBlock> pendingManualBlocks = new List<DraggableBlock>();

	/// <summary>Full row indices that are pending execution in Manual Attack mode.</summary>
	public readonly List<int> pendingRows = new List<int>();

	/// <summary>Full column indices that are pending execution in Manual Attack mode.</summary>
	public readonly List<int> pendingCols = new List<int>();

	/// <summary>True when there are pending full lines waiting for ExecuteManualAttack().</summary>
	public bool HasPendingLines => pendingRows.Count > 0 || pendingCols.Count > 0;

	/// <summary>Total number of pending lines (rows + columns) awaiting execution.</summary>
	public int PendingLineCount => pendingRows.Count + pendingCols.Count;

	/// <summary>
	/// Public read-only access to grid dimensions.
	/// </summary>
	public int Width => gridWidth;
	public int Height => gridHeight;

	private void Awake()
	{
		// Allow using the script without manually wiring the GameBoard
		if (gameBoardParent == null)
		{
			// Try to find a suitable GameBoard by name in the scene
			var candidate = GameObject.Find("GameBoard");
			if (candidate != null)
			{
				gameBoardParent = candidate.transform;
			}
		}
	}

	private void Start()
	{
		InitializeGrid();
		ResetAllCells();
	}

	private void OnEnable()
	{
		GameEvents.OnEnemyFreezeTile += HandleEnemyFreezeTile;
	}

	private void OnDisable()
	{
		GameEvents.OnEnemyFreezeTile -= HandleEnemyFreezeTile;
	}

	private void HandleEnemyFreezeTile()
	{
		if (pendingManualBlocks.Count > 0)
		{
			// Pick a random block that is not already frozen
			var unlockeds = pendingManualBlocks.FindAll(b => !b.isFrozen);
			if (unlockeds.Count > 0)
			{
				var target = unlockeds[Random.Range(0, unlockeds.Count)];
				target.SetFrozen(true);
				Debug.Log("[GridManager] Boss applied Freeze Tile to a staged block!");
				
				if (CameraShake.Instance != null)
				{
					CameraShake.Instance.Shake(0.2f, 15f);
				}
			}
		}
	}

    /// <summary>
    /// Purifies the board by removing all Frozen and Dud hazard states.
    /// Called when a Purify powerup block is cleared.
    /// </summary>
    public void ClearAllHazards()
    {
        bool curedAny = false;
        foreach (var block in pendingManualBlocks)
        {
            if (block.isFrozen)
            {
                block.SetFrozen(false);
                curedAny = true;
            }
            if (block.isDud)
            {
                block.SetDud(false);
                curedAny = true;
            }
        }
        if (curedAny)
        {
            Debug.Log("[GridManager] Purify Powerup Triggered! All hazards cleared.");
        }
    }

	/// <summary>
	/// Grabs all Image children under the GameBoard parent and maps
	/// them into a 2D array based on hierarchy order.
	/// The GameBoard's own Image (background) is excluded so only
	/// the actual cell Images are stored.
	/// </summary>
	private void InitializeGrid()
	{
		if (gameBoardParent == null)
		{
			Debug.LogError("[GridManager] GameBoard parent is not assigned.");
			return;
		}

		int expectedCount = gridWidth * gridHeight;
		var allImages = gameBoardParent.GetComponentsInChildren<Image>(includeInactive: true);
		var cellImageList = new List<Image>(allImages.Length);
		for (int i = 0; i < allImages.Length; i++)
		{
			// Skip the GameBoard's own Image component (background)
			if (allImages[i].transform == gameBoardParent)
				continue;

			cellImageList.Add(allImages[i]);
		}

		if (cellImageList.Count < expectedCount)
		{
			Debug.LogError($"[GridManager] Expected at least {expectedCount} cell Images, but found {cellImageList.Count} under {gameBoardParent.name} (excluding the GameBoard background Image).");
			return;
		}

		cellImages = new Image[gridWidth, gridHeight];
		cellFilled = new bool[gridWidth, gridHeight];

		// Map 1D list to 2D grid: left-to-right, then top-to-bottom
		// Assumes the GameBoard's GridLayoutGroup is configured that way.
		for (int index = 0; index < expectedCount; index++)
		{
			int x = index % gridWidth;        // column
			int y = index / gridWidth;        // row

			cellImages[x, y] = cellImageList[index];
			cellFilled[x, y] = false;
		}
	}

	/// <summary>
	/// Resets all cells to empty state and applies the empty color.
	/// Safe to call at any time after Start.
	/// </summary>
	public void ResetAllCells()
	{
		if (cellImages == null || cellFilled == null)
			return;

		for (int x = 0; x < gridWidth; x++)
		{
			for (int y = 0; y < gridHeight; y++)
			{
				cellFilled[x, y] = false;
				if (cellImages[x, y] != null)
				{
					Image img = cellImages[x, y];
					// Kill any in-flight shatter/glow tweens before resetting visuals.
					img.DOKill();
					img.transform.DOKill();
					// Restore color (including alpha) and transform to resting state.
					img.color = emptyCellColor;
					img.transform.localScale    = Vector3.one;
					img.transform.localRotation = Quaternion.identity;
				}
			}
		}

	}

	/// <summary>
	/// Fills a specific cell with the provided color and marks it as occupied.
	/// Coordinates are zero-based: (0,0) is the top-left cell if your GridLayout is setup that way.
	/// </summary>
	public void FillCell(int x, int y, Color blockColor)
	{
		if (!IsInBounds(x, y))
		{
			Debug.LogWarning($"[GridManager] FillCell out of bounds: ({x},{y}).");
			return;
		}

		var img = cellImages?[x, y];
		if (img == null)
		{
			Debug.LogWarning($"[GridManager] No Image found at ({x},{y}).");
			return;
		}

		cellFilled[x, y] = true;
		img.color = blockColor;
	}

	/// <summary>
	/// Clears a specific cell: destroys any child piece GameObjects inside
	/// the cell, marks it as empty, and restores its background color.
	/// </summary>
	public void ClearCell(int x, int y)
	{
		if (!IsInBounds(x, y))
			return;

		cellFilled[x, y] = false;
		var img = cellImages?[x, y];
		if (img != null)
		{
			// Remove any visual piece parented into this cell
			Transform cellTransform = img.transform;
			for (int i = cellTransform.childCount - 1; i >= 0; i--)
			{
				Transform child = cellTransform.GetChild(i);
				TryAwardCoinFromPiece(child);
				Destroy(child.gameObject);
			}

			// Restore cell background visual
			img.color = emptyCellColor;
		}
	}

	/// <summary>
	/// Returns true if the given cell is currently filled.
	/// </summary>
	public bool IsCellFilled(int x, int y)
	{
		if (!IsInBounds(x, y) || cellFilled == null)
			return false;

		return cellFilled[x, y];
	}

	/// <summary>
	/// Shows a semi-transparent preview ("ghost") of a block placement.
	/// Expects coordinates that are in-bounds and on currently empty cells.
	/// </summary>
	public void ShowPreview(List<Vector2Int> gridCoords, Color blockColor)
	{
		if (cellImages == null || cellFilled == null || gridCoords == null)
			return;

		// Clear any existing preview first
		ClearPreview();

		Color ghostColor = new Color(blockColor.r, blockColor.g, blockColor.b, 0.4f);

		foreach (var coord in gridCoords)
		{
			if (!IsInBounds(coord.x, coord.y))
				continue;

			// Only preview on empty cells so we don't hide occupied ones
			if (cellFilled[coord.x, coord.y])
				continue;

			var img = cellImages[coord.x, coord.y];
			if (img != null)
			{
				img.color = ghostColor;
				previewCells.Add(coord);
			}
		}
	}

	/// <summary>
	/// Clears any current ghost preview cells and restores them to the empty color.
	/// </summary>
	public void ClearPreview()
	{
		if (cellImages == null || cellFilled == null)
		{
			previewCells.Clear();
			return;
		}

		for (int i = 0; i < previewCells.Count; i++)
		{
			Vector2Int coord = previewCells[i];
			if (!IsInBounds(coord.x, coord.y))
				continue;

			// Only reset visuals for cells that are still empty
			if (!cellFilled[coord.x, coord.y])
			{
				var img = cellImages[coord.x, coord.y];
				if (img != null)
				{
					img.DOKill();
					img.color = emptyCellColor;
				}
			}
		}

		previewCells.Clear();
	}

	/// <summary>
	/// Animated hover preview. Smoothly tints every valid empty cell that the
	/// dragged shape covers to a semi-transparent version of <paramref name="pieceColor"/>.
	/// Shares the <see cref="previewCells"/> list with <see cref="ShowPreview"/> so
	/// that the normal <see cref="ClearPreview"/> path also cleans these cells up.
	/// </summary>
	/// <param name="gridOrigin">Anchor grid coordinate — the cell that maps to offset (0,0).</param>
	/// <param name="shapeOffsets">Per-cell offsets relative to the anchor.</param>
	/// <param name="pieceColor">Base color of the dragged piece.</param>
	public void UpdateHoverPreview(Vector2Int gridOrigin, List<Vector2Int> shapeOffsets, Color pieceColor)
	{
		if (cellImages == null || cellFilled == null || shapeOffsets == null)
			return;

		// Fade out any previous hover or ghost cells before applying the new set.
		ClearHoverPreview();

		Color ghostColor = new Color(pieceColor.r, pieceColor.g, pieceColor.b, 0.4f);

		for (int i = 0; i < shapeOffsets.Count; i++)
		{
			Vector2Int coord = gridOrigin + shapeOffsets[i];
			if (!IsInBounds(coord.x, coord.y))
				continue;
			if (cellFilled[coord.x, coord.y])
				continue;

			var img = cellImages[coord.x, coord.y];
			if (img != null)
			{
				img.DOKill();
				img.DOColor(ghostColor, 0.1f);
				previewCells.Add(coord);
			}
		}
	}

	/// <summary>
	/// Fades all currently-highlighted hover cells back to <see cref="emptyCellColor"/>
	/// and flushes the tracking list. Use this instead of <see cref="ClearPreview"/>
	/// when you want an animated dissolve rather than an instant reset.
	/// </summary>
	public void ClearHoverPreview()
	{
		if (cellImages == null)
		{
			previewCells.Clear();
			return;
		}

		for (int i = 0; i < previewCells.Count; i++)
		{
			Vector2Int coord = previewCells[i];
			if (!IsInBounds(coord.x, coord.y))
				continue;
			if (cellFilled[coord.x, coord.y])
				continue;

			var img = cellImages[coord.x, coord.y];
			if (img != null)
			{
				img.DOKill();
				img.DOColor(emptyCellColor, 0.1f);
			}
		}

		previewCells.Clear();
	}

	/// <summary>
	/// Returns true if all proposed coordinates are within bounds and currently empty.
	/// </summary>
	public bool IsPlacementValid(List<Vector2Int> gridCoords)
	{
		if (cellFilled == null || gridCoords == null || gridCoords.Count == 0)
			return false;

		for (int i = 0; i < gridCoords.Count; i++)
		{
			Vector2Int coord = gridCoords[i];
			if (!IsInBounds(coord.x, coord.y))
				return false;

			if (cellFilled[coord.x, coord.y])
				return false;
		}

		return true;
	}

	/// <summary>
	/// Computes how full the board is as a fraction from 0.0 to 1.0,
	/// based on how many cells in the 10x10 grid are currently marked
	/// as filled.
	/// </summary>
	public float GetBoardFullnessPercentage()
	{
		if (cellFilled == null)
			return 0f;

		int width = gridWidth;
		int height = gridHeight;
		if (width <= 0 || height <= 0)
			return 0f;

		int filled = 0;
		int total = width * height;

		for (int x = 0; x < width; x++)
		{
			for (int y = 0; y < height; y++)
			{
				if (cellFilled[x, y])
				{
					filled++;
				}
			}
		}

		return total > 0 ? (float)filled / total : 0f;
	}

	/// <summary>
	/// Returns true when every cell in the grid is empty — used to detect a
	/// Perfect Clear (System Reboot) immediately after line clears resolve.
	/// </summary>
	public bool IsBoardEmpty()
	{
		if (cellFilled == null)
			return false;

		for (int x = 0; x < gridWidth; x++)
			for (int y = 0; y < gridHeight; y++)
				if (cellFilled[x, y])
					return false;

		return true;
	}

	/// <summary> by reparenting its visual pieces
	/// into target grid cells based on their local offsets. Each piece's
	/// RectTransform.localPosition is converted into cell offsets using a fixed
	/// 130px spacing with an inverted Y axis, so the placement math matches
	/// game-over checks. Pieces are then reparented, snapped, and juiced.
	/// </summary>
	public int PlaceBlock(DraggableBlock block, List<Vector2Int> gridCoords)
	{
		if (block == null)
		{
			Debug.LogWarning("[GridManager] PlaceBlock called with a null DraggableBlock.");
			return 0;
		}

		// ── Format Drive: bypass normal placement, clear a 3×3 blast area ──
		if (block.isFormatDrive)
		{
			ClearPreview();

			if (gridCoords != null && gridCoords.Count > 0)
			{
				int cx = gridCoords[0].x;
				int cy = gridCoords[0].y;

				if (IsInBounds(cx, cy) && explosionPrefab != null)
				{
					var centerCellImage = cellImages?[cx, cy];
					if (centerCellImage != null)
					{
						GameObject explosionInstance = Instantiate(explosionPrefab, centerCellImage.transform.position, Quaternion.identity);
						Destroy(explosionInstance, 2f);
					}
				}

				int blocksDestroyed = 0;
				var formatClearList = new List<(Image img, int bx)>();

				for (int bx = cx - 1; bx <= cx + 1; bx++)
				{
					for (int by = cy - 1; by <= cy + 1; by++)
					{
						if (!IsInBounds(bx, by))
							continue;

						// Only animate and score for cells that were actually filled.
						if (cellFilled[bx, by])
						{
							blocksDestroyed++;
							var imgToClear = cellImages?[bx, by];
							if (imgToClear != null)
								formatClearList.Add((imgToClear, bx));
						}
					}
				}

				formatClearList.Sort((a, b) => a.bx.CompareTo(b.bx));
				for (int fi = 0; fi < formatClearList.Count; fi++)
					ClearCellWithDOTween(formatClearList[fi].img, fi);

				// 50 points per block nuked.
				int nukeScore = blocksDestroyed * 50;
				if (nukeScore > 0 && GameManager.Instance != null)
				{
					GameManager.Instance.AddScore(nukeScore);
					Debug.Log($"[GridManager] Format Drive destroyed {blocksDestroyed} blocks for {nukeScore} points!");
				}
			}

			if (AudioManager.Instance != null && AudioManager.Instance.nukeSound != null)
			{
				AudioManager.Instance.PlaySFX(AudioManager.Instance.nukeSound);
			}

			if (CameraShake.Instance != null)
				CameraShake.Instance.Shake(0.4f, 50f);

			if (GameManager.Instance != null)
				GameManager.Instance.ResetRAM();

			Destroy(block.gameObject);
			return 0;
		}
		// ── DDoS Attack: freeze the AI director for several turns ────────
		else if (block.isDdosAttack)
		{
			ClearPreview();

			if (BlockSpawner.Instance != null)
			{
				// Brief UI warning pulse using existing DDoS banner channel.
				BlockSpawner.Instance.frozenTurns = 1;
				if (GameManager.Instance != null)
				{
					GameManager.Instance.UpdateDdosUI(BlockSpawner.Instance.frozenTurns);
				}
			}

			if (CameraShake.Instance != null)
			{
				CameraShake.Instance.Shake(0.2f, 30f);
			}

			if (AudioManager.Instance != null && AudioManager.Instance.ddosSound != null)
			{
				AudioManager.Instance.PlaySFX(AudioManager.Instance.ddosSound);
			}

			if (GameManager.Instance != null)
			{
				GameManager.Instance.ResetRAM();
			}

			Destroy(block.gameObject);
			return 0;
		}
		// ── Quarantine (Color Purge): remove all blocks of a sampled color ─
		else if (block.isQuarantine)
		{
			ClearPreview();

			// Determine which cell the weapon was dropped on.
			if (gridCoords == null || gridCoords.Count == 0)
			{
				return 0;
			}

			int originX = gridCoords[0].x;
			int originY = gridCoords[0].y;
			if (!IsInBounds(originX, originY))
			{
				return 0;
			}

			// Quarantine must land on an existing piece to sample its color.
			if (!cellFilled[originX, originY])
			{
				return 0;
			}

			var originCellImage = cellImages?[originX, originY];
			if (originCellImage == null)
			{
				return 0;
			}

			// Grab the color of the piece sitting in the origin cell.
			Color targetColor = Color.clear;
			Transform originTransform = originCellImage.transform;
			for (int i = 0; i < originTransform.childCount; i++)
			{
				var pieceImg = originTransform.GetChild(i).GetComponent<Image>();
				if (pieceImg != null)
				{
					targetColor = pieceImg.color;
					break;
				}
			}

			StartCoroutine(ExecuteQuantumPurge(originX, originY, targetColor));

			if (CameraShake.Instance != null)
			{
				CameraShake.Instance.Shake(0.3f, 40f);
			}

			if (GameManager.Instance != null)
			{
				GameManager.Instance.ResetRAM();
			}

			Destroy(block.gameObject);
			return 0;
		}

		if (!IsPlacementValid(gridCoords))
		{
			Debug.LogWarning("[GridManager] Tried to place a block on invalid or occupied cells.");
			return 0;
		}

		// Ensure any existing preview is removed before committing the placement
		ClearPreview();

		// Cache the direct child pieces of the block (do not walk the
		// full hierarchy so decorative grandchildren are ignored). We must
		// copy them into a temporary list because SetParent will modify the
		// transform's children collection during placement.
		var pieceRects = new List<RectTransform>();
		for (int i = 0; i < block.transform.childCount; i++)
		{
			var child = block.transform.GetChild(i) as RectTransform;
			if (child != null)
			{
				pieceRects.Add(child);
			}
		}

		if (pieceRects.Count == 0)
		{
			Debug.LogWarning("[GridManager] DraggableBlock has no direct child pieces to place.");
			return 0;
		}

		// Precompute per-piece grid offsets from localPosition using the
		// same 130px spacing and inverted Y we use in game-over math.
		const float cellSize = 130f;
		int pieceCount = pieceRects.Count;
		int[] offsetXs = new int[pieceCount];
		int[] offsetYs = new int[pieceCount];
		int minOffsetX = int.MaxValue;
		int minOffsetY = int.MaxValue;

		for (int i = 0; i < pieceCount; i++)
		{
			var pieceRect = pieceRects[i];
			if (pieceRect == null)
				continue;

			Vector3 localPos = pieceRect.localPosition;
			int offsetX = Mathf.RoundToInt(localPos.x / cellSize);
			int offsetY = Mathf.RoundToInt(-localPos.y / cellSize); // Crucial: invert Y

			offsetXs[i] = offsetX;
			offsetYs[i] = offsetY;

			if (offsetX < minOffsetX) minOffsetX = offsetX;
			if (offsetY < minOffsetY) minOffsetY = offsetY;
		}

		// Find the minimum grid coordinates among the hovered cells; together
		// with the minimum offsets this defines the placement origin (startX/Y).
		int minCellX = int.MaxValue;
		int minCellY = int.MaxValue;
		for (int i = 0; i < gridCoords.Count; i++)
		{
			Vector2Int c = gridCoords[i];
			if (c.x < minCellX) minCellX = c.x;
			if (c.y < minCellY) minCellY = c.y;
		}

		int startX = minCellX - minOffsetX;
		int startY = minCellY - minOffsetY;

		// Now, for each piece, compute its exact target cell from the origin
		// plus offsets and reparent it there.
		var placedTiles = new List<Vector2Int>();
		for (int i = 0; i < pieceCount; i++)
		{
			var pieceRect = pieceRects[i];
			if (pieceRect == null)
				continue;

			int targetX = startX + offsetXs[i];
			int targetY = startY + offsetYs[i];

			if (!IsInBounds(targetX, targetY))
				continue;

			var cellImage = cellImages?[targetX, targetY];
			if (cellImage == null)
				continue;

			// Mark the logical grid state as filled
			cellFilled[targetX, targetY] = true;
			placedTiles.Add(new Vector2Int(targetX, targetY));

			Image pieceImgForColor = pieceRect.GetComponent<Image>();

			// Spawn a brief white-flash overlay at this cell's world position.
			if (gridFlashPrefab != null)
			{
				GameObject flashObj = Instantiate(gridFlashPrefab, cellImage.transform.position, Quaternion.identity, gameBoardParent);
				flashObj.transform.localScale = new Vector3(0.2f, 0.2f, 0.2f);

				Image flashImage = flashObj.GetComponent<Image>();
				if (flashImage != null && pieceImgForColor != null)
				{
					Color flashColor = pieceImgForColor.color;
					flashColor.a = 1f;
					flashImage.color = flashColor;
				}

				CanvasGroup flashCG = flashObj.GetComponent<CanvasGroup>();
				if (flashCG != null)
				{
					flashCG.alpha = 1f;
					flashCG.DOFade(0f, 0.3f).SetEase(Ease.OutExpo);
					flashObj.transform.DOScale(new Vector3(1.8f, 1.8f, 1.8f), 0.3f).SetEase(Ease.OutExpo)
						.OnComplete(() => Destroy(flashObj));
					flashObj.transform.DORotate(new Vector3(0f, 0f, 90f), 0.3f, RotateMode.FastBeyond360).SetEase(Ease.OutExpo);
				}
				else
				{
					Destroy(flashObj, 0.4f);
				}
			}

			// Tiny "pop" animation whenever a piece successfully lands.
			StartCoroutine(AnimatePlacement(cellImage.transform));

			bool manualMode = GameManager.Instance != null && GameManager.Instance.isManualMode;

			// Reparent the piece into its cell image — ALWAYS, regardless of mode.
			// In manual mode we still lock the piece here so the visual matches the grid
			// exactly; the DraggableBlock container is kept alive as an invisible undo-token.
			pieceRect.SetParent(cellImage.transform, worldPositionStays: false);
			pieceRect.anchoredPosition = Vector2.zero;
			pieceRect.localScale = Vector3.one;
			pieceRect.localRotation = Quaternion.identity;

			pieceRect.DOPunchScale(new Vector3(-0.15f, -0.15f, 0f), 0.15f, 1, 0f);

			if (pieceImgForColor != null)
			{
				SpawnPlacementShockwave(pieceRect, pieceImgForColor.color);
			}

			cellImage.DOKill();
			cellImage.DOColor(pieceImgForColor != null ? pieceImgForColor.color : cellImage.color, 0f);
			cellImage.DOColor(emptyCellColor, 0.4f).SetEase(Ease.InSine);

			// Holographic Pulse: animate the placed puzzle piece itself.
			if (pieceImgForColor != null)
			{
				Color baseColor = pieceImgForColor.color;
				Color pulseColor = Color.Lerp(baseColor, Color.white, 0.25f);
				pulseColor.a = 0.6f;
				pieceImgForColor.DOKill();
				pieceImgForColor.DOColor(pulseColor, 0.8f)
					.SetLoops(-1, LoopType.Yoyo)
					.SetEase(Ease.InOutSine);
			}

			// Trigger any attached BlockJuicer: first lock it in place so
			// idle pulsing stops and scale is guaranteed at 100%, then flash.
			var juicer = pieceRect.GetComponent<BlockJuicer>();
			if (juicer != null)
			{
				juicer.LockInPlace();
				juicer.FlashWhite();
			}

			// Tell any CorruptedGlitch that the piece has been placed so it
			// locks its home to (0,0) and stops drifting out of the cell.
			var glitch = pieceRect.GetComponent<CorruptedGlitch>();
			if (glitch != null)
			{
				glitch.OnPlacedOnGrid();
			}
		}

		if (AudioManager.Instance != null && AudioManager.Instance.blockPlaceSound != null)
		{
			AudioManager.Instance.PlaySFX(AudioManager.Instance.blockPlaceSound);
		}

		bool isManualMode = GameManager.Instance != null && GameManager.Instance.isManualMode;

		if (!isManualMode)
		{
			// Normal mode: destroy the (now empty) container.
			Destroy(block.gameObject);
		}
		else
		{
			// Manual mode: collect the reparented cube GameObjects so the block
			// can pull them back out on undo. The container becomes an invisible
			// click-target sitting over the placed area.
			var placedCubeGos = new List<GameObject>(placedTiles.Count);
			foreach (var coord in placedTiles)
			{
				if (!IsInBounds(coord.x, coord.y)) continue;
				var cellImg = cellImages?[coord.x, coord.y];
				if (cellImg == null) continue;
				// The piece is the first/only child of the cell image at this point.
				if (cellImg.transform.childCount > 0)
					placedCubeGos.Add(cellImg.transform.GetChild(0).gameObject);
			}
			block.MarkManualPlaced(placedTiles, placedCubeGos);
			pendingManualBlocks.Add(block);
		}

		// Tiny impact when a block successfully locks into the grid.
		if (CameraShake.Instance != null)
		{
			CameraShake.Instance.Shake(0.1f, 10f);
		}

		GameEvents.OnPieceSnapped?.Invoke();

		// Small grid, so a full scan is cheap and simple
		return CheckAndClearFullLines();
	}

	/// <summary>
	/// Cinematic quarantine purge: spawns lightning/zap effects on every
	/// matching-color cell, pauses for a short charge-up, then vaporises them.
	/// </summary>
	private IEnumerator ExecuteQuantumPurge(int startX, int startY, Color targetColor)
	{
		// Signal that board destruction is in progress. GameManager's deferred
		// game-over check will wait until isAnimating is false again.
		isAnimating = true;

		if (!IsInBounds(startX, startY) || cellImages == null || cellFilled == null)
		{
			isAnimating = false;
			yield break;
		}

		var matchedCoords = new List<Vector2Int>();

		// Collect all matching cells first.
		for (int x = 0; x < gridWidth; x++)
		{
			for (int y = 0; y < gridHeight; y++)
			{
				if (!cellFilled[x, y])
					continue;

				if (IsCellColorMatch(x, y, targetColor))
				{
					matchedCoords.Add(new Vector2Int(x, y));
				}
			}
		}

		if (matchedCoords.Count == 0)
		{
			isAnimating = false;
			yield break;
		}

		for (int i = 0; i < matchedCoords.Count; i++)
		{
			Vector2Int coord = matchedCoords[i];
			Image matchedCell = cellImages[coord.x, coord.y];
			if (matchedCell == null)
				continue;

			if (quantumLightningPrefab != null)
			{
				GameObject zap = Instantiate(quantumLightningPrefab, matchedCell.transform.position, Quaternion.identity);
				zap.transform.localScale = new Vector3(0.3f, 0.3f, 0.3f);
				Destroy(zap, 0.6f);
			}
		}

		// Heavy electrical charge-up cue.
		if (AudioManager.Instance != null)
		{
			if (AudioManager.Instance.quarantineSound != null)
			{
				AudioManager.Instance.PlaySFX(AudioManager.Instance.quarantineSound);
			}
			else if (AudioManager.Instance.ddosSound != null)
			{
				AudioManager.Instance.PlaySFX(AudioManager.Instance.ddosSound);
			}
		}

		yield return new WaitForSeconds(0.5f);

		int blocksDestroyed = 0;
		for (int i = 0; i < matchedCoords.Count; i++)
		{
			Vector2Int coord = matchedCoords[i];
			if (!IsInBounds(coord.x, coord.y))
				continue;

			Image cellImg = cellImages[coord.x, coord.y];
			if (cellImg == null)
				continue;

			// ClearCellWithDOTween marks cellFilled false internally.
			ClearCellWithDOTween(cellImg, i);
			blocksDestroyed++;
		}

		if (GameManager.Instance != null && blocksDestroyed > 0)
		{
			GameManager.Instance.AddScore(blocksDestroyed * 50);
			GameManager.Instance.AddRAM(blocksDestroyed);
		}

		// Safety fallback: if no tweens were spawned (e.g. all cells had null
		// images), clear the flag here so the game-over check is never stuck.
		if (blocksDestroyed == 0)
			isAnimating = false;
		// Otherwise isAnimating is cleared by the last ClearCellWithDOTween
		// OnComplete callback once all staggered tweens have finished.
	}

	private bool IsCellColorMatch(int x, int y, Color targetColor)
	{
		if (!IsInBounds(x, y))
			return false;

		Image cellImg = cellImages?[x, y];
		if (cellImg == null)
			return false;

		// Primary source: actual piece color (child image).
		Transform cellTransform = cellImg.transform;
		for (int i = 0; i < cellTransform.childCount; i++)
		{
			Image pieceImg = cellTransform.GetChild(i).GetComponent<Image>();
			if (pieceImg != null)
				return pieceImg.color == targetColor;
		}

		// Fallback: if no child piece image exists, compare cell image color.
		return cellImg.color == targetColor;
	}

	/// <summary>
	/// Returns the display color of a filled cell. Checks the child piece
	/// Image first, then falls back to the cell Image itself.
	/// Returns Color.clear if the cell has no usable color data.
	/// </summary>
	public Color GetCellColor(int x, int y)
	{
		if (!IsInBounds(x, y))
			return Color.clear;

		Image cellImg = cellImages?[x, y];
		if (cellImg == null)
			return Color.clear;

		Transform cellTransform = cellImg.transform;
		for (int i = 0; i < cellTransform.childCount; i++)
		{
			Image pieceImg = cellTransform.GetChild(i).GetComponent<Image>();
			if (pieceImg != null)
				return pieceImg.color;
		}

		return cellImg.color;
	}

	/// <summary>
	/// Simple "pop" animation for a newly placed cell. Briefly scales the
	/// cell up, then eases it back to 100% over a short duration.
	/// </summary>
	private IEnumerator AnimatePlacement(Transform cellTransform)
	{
		if (cellTransform == null)
			yield break;

		Vector3 startScale = new Vector3(1.2f, 1.2f, 1f);
		Vector3 endScale = Vector3.one;
		float duration = 0.15f;
		float elapsed = 0f;

		cellTransform.localScale = startScale;

		while (elapsed < duration)
		{
			float t = elapsed / duration;
			cellTransform.localScale = Vector3.Lerp(startScale, endScale, t);
			elapsed += Time.deltaTime;
			yield return null;
		}

		cellTransform.localScale = endScale;
	}

	/// <summary>
	/// DOTween-based cell clear: immediately flashes white and marks the logical
	/// cell empty, then shrinks to zero with a stagger delay based on sort order.
	/// Destroys child pieces and resets the visual state in the OnComplete callback.
	/// </summary>
	private void ClearCellWithDOTween(Image cellImage, int sortIndex)
	{
		if (cellImage == null)
			return;

		// Resolve this Image back to its grid coordinates.
		int gx = -1;
		int gy = -1;
		if (cellImages != null)
		{
			for (int x = 0; x < gridWidth; x++)
			{
				for (int y = 0; y < gridHeight; y++)
				{
					if (cellImages[x, y] == cellImage)
					{
						gx = x;
						gy = y;
						break;
					}
				}
				if (gx >= 0)
					break;
			}
		}

		// Mark logical occupancy empty immediately so game-over / placement
		// checks see the latest board state while the clear animation plays.
		if (gx >= 0 && gy >= 0 && cellFilled != null)
			cellFilled[gx, gy] = false;

		// Track this tween so isAnimating stays true until the last one finishes.
		cellImage.color = Color.white;

		// Track this tween so isAnimating stays true until the last one finishes.
		isAnimating = true;
		_activeTweenCount++;

		Transform cellTransform = cellImage.transform;
		cellTransform.DOKill();
		cellImage.DOKill();

		Sequence shatterSeq = DOTween.Sequence();
		shatterSeq.SetDelay(sortIndex * 0.05f);

		// Brief punch-in so the cell "pops" before shattering.
		shatterSeq.Append(cellTransform.DOScale(new Vector3(1.2f, 1.2f, 1.2f), 0.05f));

		// Simultaneously: spin aggressively, snap-shrink to zero, and dissolve.
		shatterSeq.Append(
			cellTransform.DOScale(Vector3.zero, 0.25f).SetEase(Ease.InBack));
		shatterSeq.Join(
			cellTransform.DORotate(
				new Vector3(0f, 0f, Random.Range(-180f, 180f)),
				0.25f,
				RotateMode.FastBeyond360));
		shatterSeq.Join(
			cellImage.DOFade(0f, 0.2f));

		shatterSeq.OnComplete(() =>
		{
			if (cellTransform != null)
			{
				// Destroy any pieces still parented under this cell.
				for (int i = cellTransform.childCount - 1; i >= 0; i--)
				{
					Transform child = cellTransform.GetChild(i);
					TryAwardCoinFromPiece(child);
					Image childImage = child.GetComponent<Image>();
					if (childImage != null)
						childImage.DOKill();
					Destroy(child.gameObject);
				}

				// Fully restore the cell transform for reuse.
				cellTransform.localScale    = Vector3.one;
				cellTransform.localRotation = Quaternion.identity;
			}

			if (cellImage != null)
			{
				// Reset color (restores alpha to emptyCellColor.a as well).
				cellImage.color = emptyCellColor;
			}

			// Decrement the in-flight counter; clear the flag only when
			// every staggered tween in the batch has completed.
			_activeTweenCount--;
			if (_activeTweenCount <= 0)
			{
				_activeTweenCount = 0;
				isAnimating = false;
			}
		});
	}

	private void TryAwardCoinFromPiece(Transform pieceTransform)
	{
		if (pieceTransform == null)
			return;

		Master_Block_Piece block = pieceTransform.GetComponent<Master_Block_Piece>();
		if (block == null || !block.hasCoin)
			return;

		if (CurrencyManager.Instance != null)
		{
			CurrencyManager.Instance.AddCoins(1);
		}
	}

	private void SpawnPlacementShockwave(RectTransform pieceRT, Color neonColor)
	{
		if (pieceRT == null)
			return;

		Image pieceImage = pieceRT.GetComponent<Image>();
		if (pieceImage == null)
			return;

		GameObject shockwaveObject = new GameObject("PlacementShockwave", typeof(RectTransform), typeof(Image));
		RectTransform shockwaveRT = shockwaveObject.GetComponent<RectTransform>();
		Image shockwaveImage = shockwaveObject.GetComponent<Image>();

		shockwaveImage.sprite = pieceImage.sprite;
		shockwaveImage.type = pieceImage.type;
		shockwaveImage.preserveAspect = pieceImage.preserveAspect;

		Color brightColor = Color.Lerp(neonColor, Color.white, 0.5f);
		brightColor.a = neonColor.a;
		shockwaveImage.color = brightColor;

		shockwaveRT.SetParent(pieceRT.parent, worldPositionStays: false);
		shockwaveRT.anchorMin = pieceRT.anchorMin;
		shockwaveRT.anchorMax = pieceRT.anchorMax;
		shockwaveRT.pivot = pieceRT.pivot;
		shockwaveRT.sizeDelta = pieceRT.sizeDelta;
		shockwaveRT.anchoredPosition = pieceRT.anchoredPosition;
		shockwaveRT.localScale = Vector3.one;
		shockwaveRT.SetSiblingIndex(pieceRT.GetSiblingIndex());

		shockwaveRT.DOScale(1.2f, 0.35f).SetEase(Ease.OutQuad);
		shockwaveImage
			.DOFade(0f, 0.35f)
			.SetEase(Ease.OutQuad)
			.OnComplete(() => Destroy(shockwaveObject));
	}


	/// <summary>
	/// Checks all rows and columns for full lines.
	/// <list type="bullet">
	///   <item><b>Normal mode</b>: clears immediately and fires OnLinesCleared per line.</item>
	///   <item><b>Manual mode</b>: stores row/col indices in <see cref="pendingRows"/> /
	///   <see cref="pendingCols"/>, highlights them gold, fires <see cref="GameEvents.OnPendingLinesReady"/>,
	///   and returns 0 — actual clearing is deferred until <see cref="ExecuteManualAttack"/> is called.</item>
	/// </list>
	/// </summary>
	public int CheckAndClearFullLines()
	{
		if (cellFilled == null)
			return 0;

		// ── Detect full rows / cols ──────────────────────────────────────
		bool[] fullRows = new bool[gridHeight];
		bool[] fullCols = new bool[gridWidth];

		for (int y = 0; y < gridHeight; y++)
		{
			bool rowFull = true;
			for (int x = 0; x < gridWidth; x++)
				if (!cellFilled[x, y]) { rowFull = false; break; }
			fullRows[y] = rowFull;
		}
		for (int x = 0; x < gridWidth; x++)
		{
			bool colFull = true;
			for (int y = 0; y < gridHeight; y++)
				if (!cellFilled[x, y]) { colFull = false; break; }
			fullCols[x] = colFull;
		}

		// ── MANUAL MODE: highlight and defer ───────────────────────────
		bool manualMode = GameManager.Instance != null && GameManager.Instance.isManualMode;
		if (manualMode)
		{
			bool anyNew = false;

			for (int y = 0; y < gridHeight; y++)
			{
				if (fullRows[y] && !pendingRows.Contains(y))
				{
					pendingRows.Add(y);
					ApplyReadyHighlightToRow(y);
					anyNew = true;
				}
			}
			for (int x = 0; x < gridWidth; x++)
			{
				if (fullCols[x] && !pendingCols.Contains(x))
				{
					pendingCols.Add(x);
					ApplyReadyHighlightToCol(x);
					anyNew = true;
				}
			}

			int total = pendingRows.Count + pendingCols.Count;
			if (anyNew && total > 0)
			{
				Debug.Log($"[GridManager] Manual mode: {pendingRows.Count} row(s) + {pendingCols.Count} col(s) ready. Waiting for ExecuteManualAttack().");
				GameEvents.OnPendingLinesReady?.Invoke(total);
			}

			return 0; // no lines cleared yet
		}

		// ── NORMAL MODE: clear immediately (original behaviour) ───────────
		return ExecuteLineClear(fullRows, fullCols);
	}

	/// <summary>
	/// Allows a soft-placed block to be picked back up. Restores the grid occupancy,
	/// clears highlights, and re-evaluates the pending lines.
	/// </summary>
	public void PickupBlock(DraggableBlock block)
	{
		if (block == null || !pendingManualBlocks.Contains(block))
			return;

		pendingManualBlocks.Remove(block);

		// Vacate the logical cells AND reset their visuals.
		if (cellFilled != null)
		{
			foreach (var coord in block.placedCells)
			{
				if (!IsInBounds(coord.x, coord.y)) continue;

				cellFilled[coord.x, coord.y] = false;

				// Restore the cell background to the empty colour.
				Image cellImg = cellImages?[coord.x, coord.y];
				if (cellImg != null)
				{
					cellImg.DOKill();
					cellImg.DOColor(emptyCellColor, 0.15f);
				}
			}
		}

		// MarkUnplaced reparents cubes from cellImages back to the block container.
		block.MarkUnplaced();

		// Re-evaluate pending lines; a block removal may break a previously full row/column.
		ClearPendingHighlights();
		CheckAndClearFullLines();

		if (!HasPendingLines)
			GameEvents.OnPendingLinesReady?.Invoke(0);
	}

	/// <summary>
	/// Access a cell's raw Image component (used by DraggableBlock for reparenting).
	/// </summary>
	public Image GetCellImage(int x, int y)
	{
		if (!IsInBounds(x, y)) return null;
		return cellImages[x, y];
	}

	/// <summary>
	/// <b>Manual Attack entry point.</b> Call this from a UI button or from
	/// <see cref="BattleManager"/> to commit all pending full lines.
	/// <para>Clears every row/column stored in <see cref="pendingRows"/> /
	/// <see cref="pendingCols"/>, fires <see cref="GameEvents.OnLinesCleared"/>
	/// per line, and resets the pending lists.</para>
	/// Does nothing if no lines are pending or if the game is over.
	/// </summary>
	public void ExecuteManualAttack()
	{
		if (!HasPendingLines)
		{
			Debug.Log("[GridManager] ExecuteManualAttack: no pending lines.");
			return;
		}

		if (GameManager.Instance != null && GameManager.Instance.isGameOver)
			return;

		// ── STEP 1: Cache the lines to clear FIRST ───────────────────────────
		// This MUST happen before ClearPendingHighlights() or any list.Clear()
		// call, because those wipe pendingRows/pendingCols and would leave us
		// with empty bool arrays, causing ExecuteLineClear to shatter nothing.
		bool[] rowsToClear = new bool[gridHeight];
		bool[] colsToClear = new bool[gridWidth];

		foreach (int r in pendingRows) rowsToClear[r] = true;
		foreach (int c in pendingCols) colsToClear[c] = true;

		// ── STEP 2: Thaw and Destroy the invisible undo-token containers ───
		// Determine which blocks should thaw due to adjacent line clears.
		foreach (var block in pendingManualBlocks)
		{
			if (block.isFrozen)
			{
				bool isNeighboring = false;
				foreach (var cell in block.placedCells)
				{
					// Check rows
					if (rowsToClear[cell.y]) { isNeighboring = true; break; }
					if (cell.y > 0 && rowsToClear[cell.y - 1]) { isNeighboring = true; break; }
					if (cell.y < gridHeight - 1 && rowsToClear[cell.y + 1]) { isNeighboring = true; break; }
					
					// Check cols
					if (colsToClear[cell.x]) { isNeighboring = true; break; }
					if (cell.x > 0 && colsToClear[cell.x - 1]) { isNeighboring = true; break; }
					if (cell.x < gridWidth - 1 && colsToClear[cell.x + 1]) { isNeighboring = true; break; }
				}

				if (isNeighboring)
				{
					block.SetFrozen(false);
					Debug.Log("[GridManager] Frozen block thawed because a neighboring line cleared!");
				}
			}
		}

		// Now destroy the undo-tokens for all normal/thawed blocks.
		// Frozen blocks survive as permanent hazards until thawed.
		var remainingBlocks = new List<DraggableBlock>();
		foreach (var block in pendingManualBlocks)
		{
			if (block.isFrozen)
			{
				remainingBlocks.Add(block);
				continue;
			}

			try
			{
				if (block != null && block.gameObject != null)
					Destroy(block.gameObject);
			}
			catch (System.Exception ex)
			{
				Debug.LogWarning($"[GridManager] ExecuteManualAttack: failed to destroy undo token — {ex.Message}");
			}
		}
		pendingManualBlocks.Clear();
		pendingManualBlocks.AddRange(remainingBlocks);

		// ── STEP 3: Kill the ready-glow tweens and reset pending lists ───────
		// Safe to call now — we already have our cached bool arrays above.
		ClearPendingHighlights();
		pendingRows.Clear();
		pendingCols.Clear();

		// Reset the attack button via event.
		GameEvents.OnPendingLinesReady?.Invoke(0);

		// ── STEP 4: Shatter and clear the cached lines ────────────────────────
		// Uses the same DOTween sequence as normal-mode clears.
		int linesCleared = ExecuteLineClear(rowsToClear, colsToClear);

		// ── STEP 5: Award combo score for the cleared lines ──────────────────
		// Enemy-turn ticking and base placement score are already handled
		// inside DraggableBlock.OnEndDrag on the FIRST placement of each block,
		// so we must NOT call OnBlockPlaced() here again (it would double-tick).
		if (linesCleared > 0 && GameManager.Instance != null)
		{
			GameManager.Instance.AddComboScore(linesCleared);
		}
		Debug.Log($"[GridManager] ExecuteManualAttack committed {linesCleared} line(s).");
	}

	/// <summary>
	/// Cancels all pending-line highlights and clears the pending lists.
	/// Call this when the player manually cancels, when isManualMode is toggled
	/// off at runtime, or when the game resets.
	/// </summary>
	public void ClearPendingHighlights()
	{
		if (cellImages == null)
		{
			pendingRows.Clear();
			pendingCols.Clear();
			return;
		}

		var killed = new HashSet<Vector2Int>();

		for (int i = 0; i < pendingRows.Count; i++)
		{
			int y = pendingRows[i];
			for (int x = 0; x < gridWidth; x++)
			{
				var pos = new Vector2Int(x, y);
				if (killed.Add(pos))
				{
					Image img = cellImages[x, y];
					if (img != null) img.DOKill();
				}
			}
		}
		for (int i = 0; i < pendingCols.Count; i++)
		{
			int x = pendingCols[i];
			for (int y = 0; y < gridHeight; y++)
			{
				var pos = new Vector2Int(x, y);
				if (killed.Add(pos))
				{
					Image img = cellImages[x, y];
					if (img != null) img.DOKill();
				}
			}
		}

		pendingRows.Clear();
		pendingCols.Clear();
	}

	/// <summary>
	/// Applies the neon gold ping-pong glow to every cell in a pending full row.
	/// </summary>
	private void ApplyReadyHighlightToRow(int y)
	{
		if (cellImages == null || !IsInBounds(0, y))
			return;
		for (int x = 0; x < gridWidth; x++)
		{
			Image img = cellImages[x, y];
			if (img == null) continue;
			img.DOKill();
			img.raycastTarget = false;
			img.DOColor(readyGlowColor, 0.25f)
			   .SetLoops(-1, LoopType.Yoyo)
			   .SetEase(Ease.InOutSine);
		}
	}

	/// <summary>
	/// Applies the neon gold ping-pong glow to every cell in a pending full column.
	/// </summary>
	private void ApplyReadyHighlightToCol(int x)
	{
		if (cellImages == null || !IsInBounds(x, 0))
			return;
		for (int y = 0; y < gridHeight; y++)
		{
			Image img = cellImages[x, y];
			if (img == null) continue;
			img.DOKill();
			img.raycastTarget = false;
			img.DOColor(readyGlowColor, 0.25f)
			   .SetLoops(-1, LoopType.Yoyo)
			   .SetEase(Ease.InOutSine);
		}
	}

	/// <summary>
	/// Internal shared path that actually clears lines and fires events.
	/// Called by both normal mode (immediately) and manual mode (on demand).
	/// </summary>
	public int ExecuteLineClear(bool[] fullRows, bool[] fullCols)
	{
		int clearedLines = 0;
		int clearedCursedCount = 0;
		var justClearedCoords = new List<Vector2Int>();

		for (int y = 0; y < gridHeight; y++)
		{
			if (!fullRows[y])
				continue;

			for (int jx = 0; jx < gridWidth; jx++)
				justClearedCoords.Add(new Vector2Int(jx, y));

			bool clearedCorrupted = false;
			ColorUtility.TryParseHtmlString("#7B2CBF", out Color poisonPurple);
			
			var rowClearList = new List<(Image img, int x)>();
			for (int x = 0; x < gridWidth; x++)
			{
				var cellImg = cellImages?[x, y];
				if (cellImg != null)
				{
					for (int c = 0; c < cellImg.transform.childCount; c++)
					{
						var pieceImg = cellImg.transform.GetChild(c).GetComponent<Image>();
						if (pieceImg != null)
						{
							if (pieceImg.color == Color.magenta)
								clearedCorrupted = true;
							if (pieceImg.color == poisonPurple)
								clearedCursedCount++;
						}
					}
				}
				
				var imgToClear = cellImages?[x, y];
				if (imgToClear != null)
					rowClearList.Add((imgToClear, x));
			}
			rowClearList.Sort((a, b) => a.x.CompareTo(b.x));
			for (int i = 0; i < rowClearList.Count; i++)
				ClearCellWithDOTween(rowClearList[i].img, i);

			GameEvents.OnLinesCleared?.Invoke(clearedLines + 1);
			clearedLines++;
			if (GameManager.Instance != null)
				GameManager.Instance.AddRAM(clearedCorrupted ? 40f : 10f);
			if (CameraShake.Instance != null)
				CameraShake.Instance.Shake(0.3f, 40f);
			if (AudioManager.Instance != null && AudioManager.Instance.lineClearSound != null)
				AudioManager.Instance.PlaySFX(AudioManager.Instance.lineClearSound);
		}

		for (int x = 0; x < gridWidth; x++)
		{
			if (!fullCols[x])
				continue;

			for (int jy = 0; jy < gridHeight; jy++)
				justClearedCoords.Add(new Vector2Int(x, jy));

			bool clearedCorrupted = false;
			ColorUtility.TryParseHtmlString("#7B2CBF", out Color poisonPurple);
			
			var colClearList = new List<(Image img, int y)>();
			for (int y = 0; y < gridHeight; y++)
			{
				var cellImg = cellImages?[x, y];
				if (cellImg != null)
				{
					for (int c = 0; c < cellImg.transform.childCount; c++)
					{
						var pieceImg = cellImg.transform.GetChild(c).GetComponent<Image>();
						if (pieceImg != null)
						{
							if (pieceImg.color == Color.magenta)
								clearedCorrupted = true;
							if (pieceImg.color == poisonPurple)
								clearedCursedCount++;
						}
					}
				}
				
				var imgToClear = cellImages?[x, y];
				if (imgToClear != null)
					colClearList.Add((imgToClear, y));
			}
			colClearList.Sort((a, b) => a.y.CompareTo(b.y));
			for (int i = 0; i < colClearList.Count; i++)
				ClearCellWithDOTween(colClearList[i].img, i);

			GameEvents.OnLinesCleared?.Invoke(clearedLines + 1);
			clearedLines++;
			if (GameManager.Instance != null)
				GameManager.Instance.AddRAM(clearedCorrupted ? 40f : 10f);
			if (CameraShake.Instance != null)
				CameraShake.Instance.Shake(0.3f, 40f);
			if (AudioManager.Instance != null && AudioManager.Instance.lineClearSound != null)
				AudioManager.Instance.PlaySFX(AudioManager.Instance.lineClearSound);
		}

		// Perfect Clear check (unchanged)

		// Perfect Clear check (unchanged)
		if (clearedLines > 0 && IsBoardEmpty())
		{
			Debug.Log("[GridManager] SYSTEM REBOOT — Perfect Clear detected!");
			GameEvents.OnSystemReboot?.Invoke();
		}

		if (clearedCursedCount > 0)
		{
			GameEvents.OnCursedBlockCleared?.Invoke(clearedCursedCount);
		}

		return clearedLines;
	}

	/// <summary>
	/// Convenience method: after you place a piece that touches (x,y),
	/// you can call this to only check that row and column instead of
	/// scanning the entire grid. Returns cleared line count (0, 1, or 2).
	/// </summary>
	public int CheckAndClearLinesAt(int x, int y)
	{
		if (cellFilled == null || !IsInBounds(x, y))
			return 0;

		int clearedLines = 0;
		int clearedCursedCount = 0;

		// Check row y
		bool rowFull = true;
		for (int col = 0; col < gridWidth; col++)
		{
			if (!cellFilled[col, y])
			{
				rowFull = false;
				break;
			}
		}

		if (rowFull)
		{
			// Pre-scan for corrupted (magenta) pieces before ClearCell destroys them
			bool clearedCorrupted = false;
			ColorUtility.TryParseHtmlString("#7B2CBF", out Color poisonPurple);
			
			var rowClearList = new List<(Image img, int col)>();
			for (int col = 0; col < gridWidth; col++)
			{
				var cellImg = cellImages?[col, y];
				if (cellImg != null)
				{
					for (int c = 0; c < cellImg.transform.childCount; c++)
					{
						var pieceImg = cellImg.transform.GetChild(c).GetComponent<Image>();
						if (pieceImg != null)
						{
							if (pieceImg.color == Color.magenta)
								clearedCorrupted = true;
							if (pieceImg.color == poisonPurple)
								clearedCursedCount++;
						}
					}
				}
				
				var imgToClear = cellImages?[col, y];
				if (imgToClear != null)
					rowClearList.Add((imgToClear, col));
			}
			rowClearList.Sort((a, b) => a.col.CompareTo(b.col));
			for (int i = 0; i < rowClearList.Count; i++)
				ClearCellWithDOTween(rowClearList[i].img, i);

			GameEvents.OnLinesCleared?.Invoke(clearedLines + 1);

			clearedLines++;
			if (GameManager.Instance != null)
				GameManager.Instance.AddRAM(clearedCorrupted ? 40f : 10f);
			if (CameraShake.Instance != null)
				CameraShake.Instance.Shake(0.3f, 40f);
			if (AudioManager.Instance != null && AudioManager.Instance.lineClearSound != null)
			{
				AudioManager.Instance.PlaySFX(AudioManager.Instance.lineClearSound);
			}
		}

		// Check column x
		bool colFull = true;
		for (int row = 0; row < gridHeight; row++)
		{
			if (!cellFilled[x, row])
			{
				colFull = false;
				break;
			}
		}

		if (colFull)
		{
			// Pre-scan for corrupted (magenta) pieces before ClearCell destroys them
			bool clearedCorrupted = false;
			ColorUtility.TryParseHtmlString("#7B2CBF", out Color poisonPurple);
			
			var colClearList = new List<(Image img, int row)>();
			for (int row = 0; row < gridHeight; row++)
			{
				var cellImg = cellImages?[x, row];
				if (cellImg != null)
				{
					for (int c = 0; c < cellImg.transform.childCount; c++)
					{
						var pieceImg = cellImg.transform.GetChild(c).GetComponent<Image>();
						if (pieceImg != null)
						{
							if (pieceImg.color == Color.magenta)
								clearedCorrupted = true;
							if (pieceImg.color == poisonPurple)
								clearedCursedCount++;
						}
					}
				}
				var imgToClear = cellImages?[x, row];
				if (imgToClear != null)
					colClearList.Add((imgToClear, row));
			}
			colClearList.Sort((a, b) => a.row.CompareTo(b.row));
			for (int i = 0; i < colClearList.Count; i++)
				ClearCellWithDOTween(colClearList[i].img, i);

			GameEvents.OnLinesCleared?.Invoke(clearedLines + 1);

			clearedLines++;
			if (GameManager.Instance != null)
				GameManager.Instance.AddRAM(clearedCorrupted ? 40f : 10f);
			if (CameraShake.Instance != null)
				CameraShake.Instance.Shake(0.3f, 40f);
			if (AudioManager.Instance != null && AudioManager.Instance.lineClearSound != null)
			{
				AudioManager.Instance.PlaySFX(AudioManager.Instance.lineClearSound);
			}
		}

		// Perfect Clear check: mirror of the one in the full-board clear method.
		if (clearedLines > 0 && IsBoardEmpty())
		{
			Debug.Log("[GridManager] SYSTEM REBOOT — Perfect Clear detected (targeted clear)!");
			GameEvents.OnSystemReboot?.Invoke();
		}

		if (clearedCursedCount > 0)
		{
			GameEvents.OnCursedBlockCleared?.Invoke(clearedCursedCount);
		}

		return clearedLines;
	}

	/// <summary>
	/// Attempts to find which grid cell a given screen position is over.
	/// Returns true and outputs coordinates if the position lies within any cell's rect.
	/// For Screen Space - Overlay canvases, the camera is always null.
	/// </summary>
	public bool TryGetCellFromScreenPosition(Vector2 screenPosition, Camera uiCamera, out Vector2Int gridCoord)
	{
		gridCoord = default;

		if (cellImages == null)
			return false;

		for (int x = 0; x < gridWidth; x++)
		{
			for (int y = 0; y < gridHeight; y++)
			{
				var img = cellImages[x, y];
				if (img == null)
					continue;

				RectTransform rect = img.rectTransform;
				// Screen Space - Overlay: camera must be null for hit-testing
				if (RectTransformUtility.RectangleContainsScreenPoint(rect, screenPosition, null))
				{
					gridCoord = new Vector2Int(x, y);
					return true;
				}
			}
		}

		return false;
	}

	/// <summary>
	/// Finds the nearest grid cell center to a screen position, as long as it is
	/// within the provided pixel distance threshold.
	/// Useful for forgiving snap behavior on single-cell power-ups.
	/// </summary>
	public bool TryGetNearestCellFromScreenPosition(Vector2 screenPosition, Camera uiCamera, float maxDistancePixels, out Vector2Int gridCoord)
	{
		gridCoord = default;

		if (cellImages == null)
			return false;

		float bestSqrDistance = float.MaxValue;
		bool found = false;

		for (int x = 0; x < gridWidth; x++)
		{
			for (int y = 0; y < gridHeight; y++)
			{
				var img = cellImages[x, y];
				if (img == null)
					continue;

				Vector2 cellCenter = RectTransformUtility.WorldToScreenPoint(uiCamera, img.rectTransform.position);
				float sqrDistance = (cellCenter - screenPosition).sqrMagnitude;
				if (sqrDistance < bestSqrDistance)
				{
					bestSqrDistance = sqrDistance;
					gridCoord = new Vector2Int(x, y);
					found = true;
				}
			}
		}

		if (!found)
			return false;

		float maxSqrDistance = maxDistancePixels * maxDistancePixels;
		return bestSqrDistance <= maxSqrDistance;
	}

	/// <summary>
	/// Returns the world-space position of a grid cell if it exists.
	/// </summary>
	public bool TryGetCellWorldPosition(int x, int y, out Vector3 worldPosition)
	{
		worldPosition = default;

		if (!IsInBounds(x, y) || cellImages == null)
			return false;

		Image img = cellImages[x, y];
		if (img == null)
			return false;

		worldPosition = img.transform.position;
		return true;
	}

	/// <summary>
	/// Shows the danger reticle centred on the cell at (x, y).
	/// Call this every OnDrag frame while a Format Drive block is being dragged,
	/// passing in the cell indices already resolved by TryGetHoveredGridCoords.
	/// </summary>
	public void ShowDangerReticleAtCell(int x, int y)
	{
		if (dangerReticle == null)
			return;

		if (!IsInBounds(x, y))
		{
			dangerReticle.gameObject.SetActive(false);
			return;
		}

		dangerReticle.gameObject.SetActive(true);
		// World-position snap: immune to anchor / pivot / parent differences.
		dangerReticle.position = cellImages[x, y].transform.position;
	}

	/// <summary>
	/// Hides the danger reticle. Call this when a Format Drive drag ends or
	/// is cancelled.
	/// </summary>
	public void HideDangerReticle()
	{
		if (dangerReticle != null)
			dangerReticle.gameObject.SetActive(false);
	}

	/// <summary>
	/// Bounds check helper for grid coordinates.
	/// </summary>
	private bool IsInBounds(int x, int y)
	{
		return x >= 0 && x < gridWidth && y >= 0 && y < gridHeight;
	}
}
