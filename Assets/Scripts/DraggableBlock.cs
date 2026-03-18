using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Describes the special state a block can be in before it is placed.
/// </summary>
public enum BlockState
{
    /// <summary>Standard block — no modification.</summary>
    Normal,
    /// <summary>Granted after a Mega Clear (3+ lines). Block glows gold and scores bonus points.</summary>
    Empowered,
    /// <summary>Reserved for future use (e.g., negative effects).</summary>
    Cursed
}

/// <summary>
/// The type of powerup assigned to the block via Mega Clears.
/// </summary>
public enum PowerupState
{
    None,
    Heal,
    Purify,
    Pierce
}

/// <summary>
/// Makes a UI block draggable within a Canvas.
/// Attach this to your block prefab (UI element).
/// </summary>
[RequireComponent(typeof(RectTransform))]
[RequireComponent(typeof(CanvasGroup))]
public class DraggableBlock : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
{
	private const float GridCellStep = 130f;
	private const float WeaponSnapDistance = 80f;

	[Header("Drag Setup")]
	[Tooltip("Canvas that this block is being dragged on. If left empty, the first parent Canvas will be used.")]
	[SerializeField] private Canvas parentCanvas;

	[Tooltip("GridManager that owns the board this block snaps to. If left empty, the first GridManager in the scene will be used.")]
	[SerializeField] private GridManager gridManager;

	[Header("Visuals")]
	[Tooltip("Alpha while dragging (0 = invisible, 1 = fully opaque).")]
	[Range(0.2f, 1f)]
	[SerializeField] private float draggingAlpha = 0.8f;
	[SerializeField] private Vector3 trayRestingScale = new Vector3(0.6f, 0.6f, 1f);

	[Tooltip("Color used when this block is placed on the grid. If left at default, the color of the first child Image will be used.")]
	[SerializeField] private Color blockColor = Color.cyan;

	[Header("Shape Data")]
	[Tooltip("Grid-relative coordinates (in cells) that define this block's shape, with (0,0) as its anchor.")]
	[SerializeField] private List<Vector2Int> shapeCells = new List<Vector2Int>();

	/// <summary>
	/// When true this block acts as a Format Drive power-up: instead of
	/// being placed normally it detonates, clearing a 3x3 area on the grid
	/// and resetting the RAM bar.
	/// </summary>
	[SerializeField] public bool isFormatDrive = false;

	/// <summary>
	/// When true this block acts as a DDoS Attack power-up: instead of
	/// being placed normally it freezes the AI director for several
	/// spawn cycles and then disappears.
	/// </summary>
	[SerializeField] public bool isDdosAttack = false;

	/// <summary>
	/// When true this block acts as a Quarantine (Color Purge) power-up:
	/// when dropped on an existing block, it samples that block's color
	/// and purges all matching blocks from the board.
	/// </summary>
	[SerializeField] public bool isQuarantine = false;

	private RectTransform rectTransform;
	private CanvasGroup canvasGroup;
	private readonly List<RectTransform> pieceRects = new List<RectTransform>();
	private readonly List<Vector2Int> cachedShapeOffsets = new List<Vector2Int>();
	private List<Vector2Int> currentPreviewCoords;

	// Original position before dragging started (anchoredPosition in parent RectTransform space)
	private Vector2 originalAnchoredPosition;
	private Transform originalParent;

	// Pointer offset so the block does not snap its pivot directly under the cursor
	private Vector2 pointerOffset;

	/// <summary>
	/// True while this block is playing its snap-back return tween to the tray.
	/// Used by BlockSpawner to defer dock refills until the motion has finished.
	/// </summary>
	public bool isReturning { get; private set; }

	/// <summary>
	/// True while the user is actively dragging this block.
	/// </summary>
	public bool isDragging { get; private set; }

	// ── Manual-mode placed state ──────────────────────────────────────────────

	/// <summary>
	/// True when this block has been placed in Manual Attack mode.
	/// The container stays alive but invisible; pieces live in the grid.
	/// </summary>
	public bool isManualPlaced { get; private set; }

	/// <summary>
	/// The active powerup state (if any) of this block.
	/// </summary>
	public PowerupState powerupState { get; private set; } = PowerupState.None;

	/// <summary>
	/// True when targeted by the boss FreezeTile hazard.
	/// Cannot be clicked/undone until a neighboring line clears.
	/// </summary>
	public bool isFrozen { get; private set; }

	/// <summary>
	/// True when targeted by the boss InfectSpawn hazard.
	/// This block deals half damage on manual clear.
	/// </summary>
	public bool isDud { get; private set; }

	/// <summary>Grid cells this block occupies while placed.</summary>
	public List<Vector2Int> placedCells = new List<Vector2Int>();

	/// <summary>
	/// Piece GameObjects reparented into cellImages during placement.
	/// Stored so MarkUnplaced can pull them back out for the undo action.
	/// </summary>
	public List<GameObject> placedCubes = new List<GameObject>();

	/// <summary>
	/// True until this block has been placed on the grid for the first time.
	/// Prevents the undo-exploit: picking up and re-dropping the same block
	/// does NOT tick the enemy-turn counter a second time.
	/// </summary>
	private bool _isFirstPlacement = true;

	/// <summary>
	/// Called by GridManager after pieces have been reparented into their
	/// target cellImages (identical to normal mode). The container becomes an
	/// invisible click-target so the player can undo the placement.
	/// </summary>
	public void MarkManualPlaced(List<Vector2Int> cells, List<GameObject> cubes)
	{
		placedCells.Clear();
		placedCells.AddRange(cells);
		placedCubes.Clear();
		placedCubes.AddRange(cubes);
		isManualPlaced = true;

		// Pieces are in the grid — hide the container but keep it raycastable
		// and ensure it is on top of all cell Images in sibling order so the
		// pointer event reaches it before hitting any overlapping grid element.
		if (canvasGroup != null)
		{
			canvasGroup.alpha = 0f;
			canvasGroup.blocksRaycasts = true;
		}
		transform.SetAsLastSibling();
	}

	/// <summary>
	/// Called by GridManager.PickupBlock. Reparents pieces from their cell
	/// images back to this container, restores visuals, and clears state.
	/// </summary>
	public void MarkUnplaced()
	{
		foreach (var cube in placedCubes)
		{
			if (cube == null) continue;

			// Kill any holographic / placement tweens on the cube.
			DOTween.Kill(cube.transform, complete: false);
			var img = cube.GetComponent<Image>();
			if (img != null)
			{
				DOTween.Kill(img, complete: false);
				img.color = blockColor;
			}

			// worldPositionStays:true so pieces re-assemble at their grid world positions.
			cube.transform.SetParent(transform, worldPositionStays: true);
			cube.transform.localScale = Vector3.one;
		}

		placedCubes.Clear();
		placedCells.Clear();
		isManualPlaced = false;

		if (canvasGroup != null)
		{
			canvasGroup.alpha = draggingAlpha;
			canvasGroup.blocksRaycasts = false;
		}
	}

	/// <summary>
	/// Applies or removes the Bookworm frozen block state.
	/// </summary>
	public void SetFrozen(bool frozen)
	{
		isFrozen = frozen;
		if (canvasGroup != null)
		{
			// When frozen, blocksRaycasts becomes false (cannot click to undo)
			canvasGroup.blocksRaycasts = !frozen;
		}

		// Apply visual freeze effect
		foreach (var cube in placedCubes)
		{
			if (cube == null) continue;
			var img = cube.GetComponent<Image>();
			if (img != null)
			{
				img.DOKill(complete: false);
				cube.transform.DOKill(complete: false); // Kill previous punch/shakes to prevent stacking weirdness
				
				if (frozen)
				{
					img.DOColor(new Color(0.5f, 0.8f, 1f), 0.3f); // Light blue
					// Impact pop signal when frozen
					cube.transform.DOPunchScale(Vector3.one * 1.2f, 0.3f);
					// Constant shivering
					cube.transform.DOShakePosition(1f, 0.05f, 20).SetLoops(-1);
				}
				else
				{
					img.DOColor(blockColor, 0.3f);
					cube.transform.localScale = Vector3.one;
					cube.transform.localPosition = Vector3.zero;
					// Thaw pop visual
					cube.transform.DOPunchScale(Vector3.one * 1.2f, 0.3f);
				}
			}
		}
	}

	/// <summary>
	/// Marks the block as a Dud block.
	/// </summary>
	public void SetDud(bool dud)
	{
		isDud = dud;

		// Apply visual stone gray effect
        var imagesToTint = new List<Image>();

        if (isManualPlaced)
        {
            foreach (var cube in placedCubes)
            {
                if (cube != null)
                {
                    var img = cube.GetComponent<Image>();
                    if (img != null) imagesToTint.Add(img);
                }
            }
        }
        else
        {
            var images = GetComponentsInChildren<Image>(includeInactive: true);
            foreach (var img in images)
            {
                if (img.gameObject != gameObject) imagesToTint.Add(img);
            }
        }

        foreach(var img in imagesToTint)
        {
            img.DOKill(complete: false);
            if (dud) img.DOColor(Color.gray, 0.3f);
            else img.DOColor(blockColor, 0.3f);
        }

        // Apply breathing pulse to the entire block container shape
        transform.DOKill(complete: false);
        if (dud) 
        {
            // Reset scale first
            transform.localScale = Vector3.one;
            // Impact pop signal
            transform.DOPunchScale(Vector3.one * 1.2f, 0.3f).OnComplete(() => {
                // Breathing effect
                transform.DOScale(0.9f, 1.5f).SetLoops(-1, LoopType.Yoyo);
            });
        } 
        else 
        {
            transform.localScale = Vector3.one;
        }
	}

    /// <summary>
    /// Applies the visuals for a specific PowerupState.
    /// </summary>
    public void SetPowerup(PowerupState type)
    {
        powerupState = type;

        var imagesToTint = new List<Image>();
        if (isManualPlaced)
        {
            foreach (var cube in placedCubes)
            {
                if (cube != null)
                {
                    var img = cube.GetComponent<Image>();
                    if (img != null) imagesToTint.Add(img);
                }
            }
        }
        else
        {
            var images = GetComponentsInChildren<Image>(includeInactive: true);
            foreach (var img in images)
            {
                if (img.gameObject != gameObject) imagesToTint.Add(img);
            }
        }

        foreach (var img in imagesToTint)
        {
            img.DOKill(complete: false);
        }
        transform.DOKill(complete: false);

        if (type == PowerupState.Heal)
        {
            foreach (var img in imagesToTint) img.DOColor(Color.green, 0.3f);
            // Subtle breathing effect instead of large zoom
            transform.DOScale(1.03f, 0.8f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine);
        }
        else if (type == PowerupState.Purify)
        {
            foreach (var img in imagesToTint) img.DOColor(Color.white, 0.3f);
            
            // Add a looping DOFade on a secondary glow sprite logic
            for (int i = 0; i < transform.childCount; i++)
            {
                var piece = transform.GetChild(i);
                var glowObj = new GameObject("GlowRenderer", typeof(RectTransform), typeof(Image));
                glowObj.transform.SetParent(piece, false);
                glowObj.transform.SetAsFirstSibling(); // behind the main piece
                var rect = glowObj.GetComponent<RectTransform>();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                rect.localScale = Vector3.one * 1.05f; // subtle aura, not huge
                
                var gImg = glowObj.GetComponent<Image>();
                var pieceImg = piece.GetComponent<Image>();
                if (pieceImg != null) gImg.sprite = pieceImg.sprite;
                gImg.color = new Color(1f, 1f, 1f, 0.6f);
                gImg.DOFade(0.1f, 0.8f).SetLoops(-1, LoopType.Yoyo);
            }
        }
        else if (type == PowerupState.Pierce)
        {
            foreach (var img in imagesToTint) img.DOColor(new Color(0.75f, 0.75f, 0.75f), 0.3f);
            for (int i = 0; i < transform.childCount; i++)
            {
                var piece = transform.GetChild(i);
                // Subtle glint/shake rather than violent shaking
                piece.DOShakeRotation(1f, new Vector3(0, 0, 4f), 10, 90f).SetLoops(-1);
            }
        }
    }

	// ── Block State ──────────────────────────────────────────────────────────

	private BlockState _blockState = BlockState.Normal;
	private System.Collections.IEnumerator _pulseRoutine;

	/// <summary>The current state of this block (Normal / Empowered / Cursed).</summary>
	public BlockState State => _blockState;

	/// <summary>
	/// Transitions the block into the given state, applying the matching
	/// visual effect. Empowered: continuous gold neon-pulse (alpha ping-pong).
	/// Normal / Cursed: stops the pulse and restores full opacity.
	/// </summary>
	public void SetState(BlockState newState)
	{
		if (_blockState == newState)
			return;

		_blockState = newState;

		// Stop any running pulse first.
		if (_pulseRoutine != null)
		{
			StopCoroutine(_pulseRoutine);
			_pulseRoutine = null;
		}

		if (newState == BlockState.Empowered)
		{
			// Gold color + neon pulse effect mirroring NeonPulse.cs
			Color gold = new Color(1f, 0.84f, 0f, 1f);
			SetBlockColor(gold);
			_pulseRoutine = EmpoweredPulseRoutine();
			StartCoroutine(_pulseRoutine);
		}
		else if (newState == BlockState.Cursed)
		{
			// Dark sickly Poison Purple
			Color poisonPurple;
			ColorUtility.TryParseHtmlString("#7B2CBF", out poisonPurple);
			SetBlockColor(poisonPurple);
			_pulseRoutine = CursedPulseRoutine();
			StartCoroutine(_pulseRoutine);
		}
		else
		{
			// Restore full opacity on any non-Empowered/non-Cursed transition.
			if (canvasGroup != null)
				canvasGroup.alpha = 1f;
		}
	}

	/// <summary>
	/// Continuously ping-pongs the CanvasGroup alpha between 1 and 0.35,
	/// matching the NeonPulse.cs approach but on the whole block.
	/// Speed and min-alpha mirror the NeonPulse defaults (pulseSpeed=2, minAlpha=0.35).
	/// </summary>
	private System.Collections.IEnumerator EmpoweredPulseRoutine()
	{
		const float pulseSpeed = 2f;
		const float minAlpha  = 0.35f;

		while (true)
		{
			float alpha = Mathf.PingPong(Time.unscaledTime * pulseSpeed, 1f - minAlpha) + minAlpha;
			if (canvasGroup != null && !isDragging)
				canvasGroup.alpha = alpha;
			yield return null;
		}
	}

	/// <summary>
	/// Generates a fast, jittery alpha pulse alongside a constant positional
	/// shake to visually represent 'vibrating with dark energy'.
	/// </summary>
	private System.Collections.IEnumerator CursedPulseRoutine()
	{
		const float pulseSpeed = 15f; // Much faster than Empowered (2f)
		const float minAlpha   = 0.5f;

		while (true)
		{
			float alpha = Mathf.PingPong(Time.unscaledTime * pulseSpeed, 1f - minAlpha) + minAlpha;
			
			if (canvasGroup != null && !isDragging && !isReturning && !isManualPlaced)
			{
				canvasGroup.alpha = alpha;
			}

			// Vibrate using DOTween, locking the anchor before each shake
			// to guarantee we never accumulate floating-point drift if a
			// drag abruptly cancels the shake mid-tween.
			if (!isDragging && !isReturning && !isManualPlaced && !DOTween.IsTweening(transform))
			{
				rectTransform.anchoredPosition = Vector2.zero;
				transform.DOShakePosition(0.2f, new Vector3(4f, 4f, 0f), 30, 90f, fadeOut: false);
			}

			yield return null;
		}
	}

	/// <summary>
	/// Optional delegate invoked when the drag ends.
	/// Return true if the drop is valid; false to snap the block back.
	/// </summary>
	public System.Func<DraggableBlock, bool> ValidateDrop;

	/// <summary>
	/// Shape definition for game-over checks. Configure this list on the
	/// prefab so that each entry represents one occupied cell of the block
	/// relative to its anchor (0,0).
	/// </summary>
	public IReadOnlyList<Vector2Int> ShapeCells => shapeCells;

	/// <summary>
	/// Read-only access to the RectTransforms of all visual pieces that
	/// make up this block. Used by GridManager when reparenting pieces
	/// into grid cells on placement.
	/// </summary>
	public IReadOnlyList<RectTransform> PieceRects => pieceRects;

	/// <summary>
	/// Stable shape offsets captured at initialization time, before runtime
	/// visual effects can perturb piece transforms.
	/// </summary>
	public IReadOnlyList<Vector2Int> CachedShapeOffsets => cachedShapeOffsets;

	private void Awake()
	{
		rectTransform = GetComponent<RectTransform>();
		canvasGroup = GetComponent<CanvasGroup>();

		if (parentCanvas == null)
		{
			parentCanvas = GetComponentInParent<Canvas>();
		}

		if (gridManager == null)
		{
			gridManager = FindFirstObjectByType<GridManager>();
		}

		RebuildPieceRects();

		var childImages = GetComponentsInChildren<Image>(includeInactive: false);

		// If no explicit block color is set, try to grab it from the first child image
		if (childImages.Length > 1 && blockColor == Color.cyan)
		{
			blockColor = childImages[1].color;
		}

		// Ensure all child pieces use the configured blockColor at runtime
		ApplyBlockColorToPieces();
	}

	private void Start()
	{
	}

	private void OnValidate()
	{
		// In the editor, keep child piece colors in sync with blockColor
		ApplyBlockColorToPieces();
	}

	/// <summary>
	/// Re-scans direct child <see cref="RectTransform"/>s and rebuilds
	/// <see cref="pieceRects"/> and <see cref="cachedShapeOffsets"/>.
	/// Call this after programmatically adding or replacing piece children
	/// at runtime (e.g., when <see cref="BlockSpawner"/> builds a God Piece).
	/// </summary>
	public void RebuildPieceRects()
	{
		pieceRects.Clear();
		cachedShapeOffsets.Clear();

		for (int i = 0; i < transform.childCount; i++)
		{
			RectTransform childRect = transform.GetChild(i) as RectTransform;
			if (childRect != null)
				pieceRects.Add(childRect);
		}

		for (int i = 0; i < pieceRects.Count; i++)
		{
			RectTransform piece = pieceRects[i];
			if (piece == null)
				continue;

			// Use anchoredPosition for UI consistency across runtime-generated objects.
			Vector2 anchoredPos = piece.anchoredPosition;
			int offsetX = Mathf.RoundToInt(anchoredPos.x / GridCellStep);
			int offsetY = Mathf.RoundToInt(-anchoredPos.y / GridCellStep);
			Vector2Int offset = new Vector2Int(offsetX, offsetY);

			if (!cachedShapeOffsets.Contains(offset))
				cachedShapeOffsets.Add(offset);
		}
	}

	/// <summary>
	/// Called when the user begins dragging this block.
	/// Stores the original position and prepares visuals/raycast state.
	/// </summary>
	public void OnBeginDrag(PointerEventData eventData)
	{
		// Do not allow interaction once the game is over.
		if (GameManager.Instance != null && GameManager.Instance.isGameOver)
			return;

		// ── Manual-mode pickup: if the block was soft-placed, undo placement ──
		if (isManualPlaced && gridManager != null)
		{
			// This tells GridManager to clear the cellFilled array and un-highlight
			// any broken lines before we start moving it around.
			gridManager.PickupBlock(this);
		}

		if (parentCanvas == null)
		{
			parentCanvas = GetComponentInParent<Canvas>();
			if (parentCanvas == null)
				parentCanvas = FindFirstObjectByType<Canvas>();
		}

		// Runtime-generated pieces can mutate shape children after Awake; recache
		// here to guarantee drag hit-testing uses current offsets.
		RebuildPieceRects();

		// Any fresh drag cancels the "returning" state.
		isReturning = false;
		isDragging = true;

		// GodPieceGlitch jitters anchored position; pause it while dragging so
		// pointer-driven movement remains deterministic.
		GodPieceGlitch glitch = GetComponent<GodPieceGlitch>();
		if (glitch != null)
			glitch.enabled = false;

		// Clear any lingering preview from a previous drag
		if (gridManager != null)
		{
			gridManager.ClearPreview();
			currentPreviewCoords = null;
		}

		originalParent = rectTransform.parent;
		originalAnchoredPosition = rectTransform.anchoredPosition;

		// Drag protocol: move to root canvas and ensure top draw order so
		// procedurally generated runtime blocks don't vanish behind UI layers.
		if (parentCanvas != null)
		{
			rectTransform.SetParent(parentCanvas.transform, worldPositionStays: true);
			rectTransform.SetAsLastSibling();

			Vector3 localPos = rectTransform.localPosition;
			localPos.z = 0f;
			rectTransform.localPosition = localPos;
		}

		// Kill any active scale / rotation tweens before starting new ones
		// so they don't fight each other mid-animation.
		transform.DOKill(complete: false);

		// Physically "lift" the block: scale pop + continuous gentle wobble while held.
		transform.DOScale(trayRestingScale * 1.2f, 0.15f).SetEase(Ease.OutBack);
		transform.DORotate(new Vector3(0f, 0f, 3f), 0.3f)
			.SetLoops(-1, LoopType.Yoyo)
			.SetEase(Ease.InOutSine);

		// Calculate pointer offset so the block doesn't jump when you start dragging
		RectTransform parentRect = rectTransform.parent as RectTransform;
		Camera eventCamera = ResolveEventCamera(eventData);
		if (parentRect != null)
		{
			if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
					parentRect,
					eventData.position,
					eventCamera,
					out Vector2 localPointerPos))
			{
				pointerOffset = rectTransform.anchoredPosition - localPointerPos;
			}
		}

		// Let raycasts pass through this block so the grid beneath can be detected
		canvasGroup.blocksRaycasts = false;

		// Slight transparency while dragging for better grid visibility
		canvasGroup.alpha = draggingAlpha;
	}

	/// <summary>
	/// Called continuously while dragging. Moves the block with the pointer.
	/// </summary>
	public void OnDrag(PointerEventData eventData)
	{
		if (GameManager.Instance != null && GameManager.Instance.isGameOver)
			return;

		if (parentCanvas == null)
			return;

		// Translate screen pointer to canvas-local coordinates and apply the
		// stored offset so the block follows the finger naturally.
		RectTransform canvasRect = parentCanvas.transform as RectTransform;
		if (canvasRect == null)
			return;
		Camera eventCamera = ResolveEventCamera(eventData);

		if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
				canvasRect,
				eventData.position,
				eventCamera,
				out Vector2 localPointerPos))
		{
			rectTransform.anchoredPosition = localPointerPos + pointerOffset;

			Vector3 localPos = rectTransform.localPosition;
			localPos.z = 0f;
			rectTransform.localPosition = localPos;
		}

		bool isWeapon = isFormatDrive || isDdosAttack || isQuarantine;

		// Weapons use a dedicated, forgiving 1x1 cell snap path.
		if (isWeapon)
		{
			if (TryGetWeaponDropCoords(out var coords) && coords.Count > 0)
			{
				currentPreviewCoords = coords;
				if (isFormatDrive && gridManager != null)
					gridManager.ShowDangerReticleAtCell(coords[0].x, coords[0].y);
			}
			else
			{
				currentPreviewCoords = null;
				if (isFormatDrive && gridManager != null)
					gridManager.HideDangerReticle();
			}
			return;
		}

		// After moving, update the ghost preview over the grid
		UpdateGhostPreview(eventData);
	}

	/// <summary>
	/// Called when the user releases the drag.
	/// Restores visuals and either keeps the new position or snaps back
	/// depending on the drop validation.
	/// </summary>
	public void OnEndDrag(PointerEventData eventData)
	{
		isDragging = false;

		if (GameManager.Instance != null && GameManager.Instance.isGameOver)
		{
			if (!isManualPlaced)
			{
				canvasGroup.blocksRaycasts = true;
				canvasGroup.alpha = 1f;
			}
			if (gridManager != null)
			{
				gridManager.ClearPreview();
				gridManager.HideDangerReticle();
			}
			currentPreviewCoords = null;
			SnapBackToOriginalPosition();
			return;
		}

		// Restore raycasts and full opacity ONLY if we aren't soft-placed
		// (soft-placed blocks handle their own opacity in MarkManualPlaced).
		if (!isManualPlaced)
		{
			canvasGroup.blocksRaycasts = true;
			canvasGroup.alpha = 1f;
		}

		// Always hide the danger reticle, whether or not the drop succeeds.
		if (gridManager != null)
			gridManager.HideDangerReticle();

		bool placed = false;
		if (gridManager != null)
		{
			// If we somehow don't have cached preview coords, recompute once
			if (currentPreviewCoords == null)
			{
				if (isFormatDrive || isDdosAttack || isQuarantine)
				{
					TryGetWeaponDropCoords(out currentPreviewCoords);
				}
				else
				{
					TryGetHoveredGridCoords(eventData, out currentPreviewCoords);
				}
			}

			// Format Drive can detonate on any cell (filled or empty); all other
			// blocks require the target cells to be empty and in-bounds.
			// Quarantine must be dropped on top of an existing filled cell
			// so it can sample that block's color.
			bool canPlace = false;
			if (currentPreviewCoords != null)
			{
				if (isFormatDrive || isDdosAttack)
				{
					canPlace = true;
				}
				else if (isQuarantine)
				{
					var origin = currentPreviewCoords[0];
					canPlace = gridManager.IsCellFilled(origin.x, origin.y);
				}
				else
				{
					canPlace = gridManager.IsPlacementValid(currentPreviewCoords);
				}
			}

			if (canPlace)
			{
				// Optional extra validation hook
				bool extraValid = true;
				if (ValidateDrop != null)
				{
					try
					{
						extraValid = ValidateDrop.Invoke(this);
					}
					catch (System.Exception ex)
					{
						Debug.LogError($"[DraggableBlock] ValidateDrop threw an exception: {ex.Message}");
						extraValid = false;
					}
				}

				if (extraValid)
				{
						// Signal BattleManager if this is an Empowered block before
						// GridManager fires OnLinesCleared during PlaceBlock.
						if (_blockState == BlockState.Empowered)
							GameEvents.OnEmpoweredBlockPlaced?.Invoke();

						// Commit the block to the grid using reparenting; GridManager
						// will move the individual pieces into their target cells and
						// then destroy this container object.
						int linesCleared = gridManager.PlaceBlock(this, currentPreviewCoords);
					gridManager.ClearPreview();
					placed = true;

					// In manual mode, PlaceBlock leaves this container alive.
					// Force a pixel-perfect snap now that placedCells is populated.
					if (isManualPlaced)
						SnapToGrid();

					// Tick the enemy-turn counter and scoring on the FIRST time this
					// block touches the grid. If the player picks it up and re-drops
					// it (undo-exploit), _isFirstPlacement is already false so the
					// counter does not advance a second time.
					if (_isFirstPlacement)
					{
						_isFirstPlacement = false;
						GameManager gm = GameManager.Instance;
						if (gm == null) gm = FindFirstObjectByType<GameManager>();
						if (gm != null) gm.OnBlockPlaced(linesCleared);
					}
				}
			}
		}

		if (!placed)
		{
			// No valid placement; clear any ghost and snap back
			if (gridManager != null)
			{
				gridManager.ClearPreview();
			}
			currentPreviewCoords = null;
			if (AudioManager.Instance != null && AudioManager.Instance.errorSound != null)
			{
				AudioManager.Instance.PlaySFX(AudioManager.Instance.errorSound);
			}
			SnapBackToOriginalPosition();
		}
	}

	/// <summary>
	/// Public method to snap the block back to where the drag started.
	/// Can be called by external systems if needed.
	/// </summary>
	public void SnapBackToOriginalPosition()
	{
		Vector3 cachedWorldPos = transform.position;

		if (originalParent != null)
		{
			// Restore the original hierarchy before applying anchored position
			transform.SetParent(originalParent, worldPositionStays: false);
			transform.position = cachedWorldPos;
		}

		// Kill all tweens on this transform (scale, rotation, anchored position).
		transform.DOKill();
		isReturning = true;
		rectTransform
			.DOAnchorPos(originalAnchoredPosition, 0.3f)
			.SetEase(Ease.OutBack)
			.OnComplete(() =>
			{
				isReturning = false;
			});

		rectTransform
			.DOScale(trayRestingScale, 0.3f)
			.SetEase(Ease.OutBack);

		// Smoothly level the tilt back to zero so the block sits flat in the tray.
		transform.DORotate(Vector3.zero, 0.15f).SetEase(Ease.OutQuad);

		if (canvasGroup != null)
		{
			canvasGroup.blocksRaycasts = true;
			canvasGroup.alpha = 1f;
		}

		// Restore glitch when the block returns to dock.
		GodPieceGlitch glitch = GetComponent<GodPieceGlitch>();
		if (glitch != null)
			glitch.enabled = true;
	}

	private void OnDisable()
	{
		isReturning = false;
		isDragging = false;
	}

	/// <summary>
	/// Recomputes which grid cells this block's pieces are hovering over
	/// and updates the ghost preview accordingly.
	/// </summary>
	private void UpdateGhostPreview(PointerEventData eventData)
	{
		// Format Drive uses the danger reticle instead of the normal ghost
		// highlight. DDoS Attack also behaves like a weapon and should not
		// show the standard green placement preview. Bail out so the ghost
		// highlight never fires while the player is holding a weapon.
		if (isFormatDrive || isDdosAttack || isQuarantine)
			return;

		if (gridManager == null || pieceRects.Count == 0)
			return;

		if (!TryGetHoveredGridCoords(eventData, out var hoveredCoords))
		{
			gridManager.ClearHoverPreview();
			currentPreviewCoords = null;
			return;
		}

		if (gridManager.IsPlacementValid(hoveredCoords))
		{
			currentPreviewCoords = hoveredCoords;

			// Derive anchor: hoveredCoords[i] == origin + cachedShapeOffsets[i]
			Vector2Int origin = (cachedShapeOffsets.Count > 0)
				? hoveredCoords[0] - cachedShapeOffsets[0]
				: hoveredCoords[0];
			gridManager.UpdateHoverPreview(origin, new List<Vector2Int>(cachedShapeOffsets), blockColor);
		}
		else
		{
			gridManager.ClearHoverPreview();
			currentPreviewCoords = null;
		}
	}

	/// <summary>
	/// Calculates which grid cells each child piece is currently over.
	/// Returns false if any piece is not over a valid cell.
	/// </summary>
	private bool TryGetHoveredGridCoords(PointerEventData eventData, out List<Vector2Int> gridCoords)
	{
		gridCoords = null;
		if (gridManager == null || pieceRects.Count == 0)
			return false;

		bool isWeapon = isFormatDrive || isDdosAttack || isQuarantine;

		// Build per-piece offsets from local positions using the effective
		// grid step (cell size 125 + spacing 5 = 130).
		var offsets = new List<Vector2Int>(pieceRects.Count);
		var hoveredCells = new List<Vector2Int>(pieceRects.Count);

		for (int i = 0; i < pieceRects.Count; i++)
		{
			RectTransform piece = pieceRects[i];
			if (piece == null)
				return false;

			Vector3 localPos = piece.localPosition;
			int offsetX = Mathf.RoundToInt(localPos.x / GridCellStep);
			int offsetY = Mathf.RoundToInt(-localPos.y / GridCellStep);
			offsets.Add(new Vector2Int(offsetX, offsetY));

			// Screen Space - Overlay: camera is null for all UI coordinate conversions
			Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(null, piece.position);
			if (!gridManager.TryGetCellFromScreenPosition(screenPos, null, out Vector2Int cell))
			{
				// For 1x1 weapon drops, allow a forgiving nearest-cell snap so
				// they still place cleanly with the 130px cell step.
				if (isWeapon && gridManager.TryGetNearestCellFromScreenPosition(screenPos, null, WeaponSnapDistance, out cell))
				{
					hoveredCells.Add(cell);
					continue;
				}

				// As soon as one piece is off the board, placement is invalid.
				return false;
			}

			hoveredCells.Add(cell);
		}

		if (offsets.Count == 0 || hoveredCells.Count == 0)
			return false;

		// Derive shape origin from the first piece, then reconstruct the
		// full piece matrix using the 130f-scaled offsets.
		Vector2Int origin = hoveredCells[0] - offsets[0];
		var coords = new List<Vector2Int>(offsets.Count);
		var used = new HashSet<Vector2Int>();

		for (int i = 0; i < offsets.Count; i++)
		{
			Vector2Int target = origin + offsets[i];

			if (target.x < 0 || target.x >= gridManager.Width || target.y < 0 || target.y >= gridManager.Height)
				return false;

			if (!used.Add(target))
				return false;

			coords.Add(target);
		}

		gridCoords = coords;
		return true;
	}

	/// <summary>
	/// Resolves a 1x1 weapon drop target from the block's center position.
	/// Uses direct cell hit test first, then nearest-cell snap fallback.
	/// </summary>
	private bool TryGetWeaponDropCoords(out List<Vector2Int> gridCoords)
	{
		gridCoords = null;
		if (gridManager == null)
			return false;

		Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(null, rectTransform.position);
		if (!gridManager.TryGetCellFromScreenPosition(screenPos, null, out Vector2Int cell))
		{
			if (!gridManager.TryGetNearestCellFromScreenPosition(screenPos, null, WeaponSnapDistance, out cell))
				return false;
		}

		gridCoords = new List<Vector2Int>(1) { cell };
		return true;
	}

	/// <summary>
	/// Resolves the appropriate camera for UI coordinate conversions based on
	/// the current canvas render mode and pointer event data.
	/// </summary>
	private Camera ResolveEventCamera(PointerEventData eventData)
	{
		if (parentCanvas == null)
			return eventData != null ? eventData.pressEventCamera : null;

		if (parentCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
			return null;

		if (eventData != null && eventData.pressEventCamera != null)
			return eventData.pressEventCamera;

		if (parentCanvas.worldCamera != null)
			return parentCanvas.worldCamera;

		return Camera.main;
	}

	/// <summary>
	/// Overrides the block's color and immediately re-applies it to all
	/// child piece Images. Call after instantiation to brand a block as a
	/// special type (e.g., Corrupted Data blocks are set to Color.magenta).
	/// </summary>
	public void SetBlockColor(Color color)
	{
		blockColor = color;
		ApplyBlockColorToPieces();
	}

	/// <summary>
	/// Snaps the block container's world position so that every child piece
	/// sits exactly over its target cell image.
	///
	/// How it works:
	///   1. Kills any in-flight DOTween position/scale tweens that could skew
	///      the measurement (e.g. DOPunchScale from BlockJuicer).
	///   2. Computes the world-space delta between each piece's current centre
	///      and the centre of its matching cell Image.
	///   3. Applies the AVERAGE of all those deltas to transform.position so
	///      the overall snap minimises total error across all pieces.
	/// </summary>
	private void SnapToGrid()
	{
		if (gridManager == null || placedCells.Count == 0) return;

		// Kill tweens on the container so we get a clean position reading.
		DOTween.Kill(transform, complete: false);

		// Snapshot direct children before any hierarchy changes.
		var pieces = new List<RectTransform>(transform.childCount);
		for (int ci = 0; ci < transform.childCount; ci++)
		{
			var child = transform.GetChild(ci) as RectTransform;
			if (child == null) continue;

			// Kill active punch/scale/position tweens on each piece so
			// their world position is authoritative at this moment.
			DOTween.Kill(child, complete: false);
			pieces.Add(child);
		}

		if (pieces.Count == 0) return;

		// Accumulate world-space deltas for all matched piece → cell pairs.
		Vector3 totalDelta = Vector3.zero;
		int		validPairs = 0;

		for (int pi = 0; pi < Mathf.Min(pieces.Count, placedCells.Count); pi++)
		{
			Image cellImg = gridManager.GetCellImage(placedCells[pi].x, placedCells[pi].y);
			if (cellImg == null) continue;

			totalDelta += cellImg.transform.position - pieces[pi].position;
			validPairs++;
		}

		// Apply the centroid correction: moves the container so the average
		// piece lands accurately, neutralising per-piece rounding drift.
		if (validPairs > 0)
			transform.position += totalDelta / validPairs;
	}

	/// <summary>
	/// Applies the current blockColor to all child Image pieces, skipping
	/// this GameObject's own Image (if present). Used both at runtime and
	/// in the editor (via OnValidate) so colors stay in sync.
	/// </summary>
	private void ApplyBlockColorToPieces()
	{
		// Get all Image components in children, including inactive ones so
		// prefab editing updates everything consistently.
		var images = GetComponentsInChildren<Image>(includeInactive: true);
		if (images == null || images.Length == 0)
			return;

		for (int i = 0; i < images.Length; i++)
		{
			if (images[i] == null)
				continue;

			// Skip the Image on this root object, only tint the pieces
			if (images[i].gameObject == gameObject)
				continue;

			images[i].color = blockColor;
		}
	}
}
