using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Spawns draggable block prefabs into UI spawn spots for the
/// Malicious Block mini‑game. Attach this to a GameManager object.
/// </summary>
public class BlockSpawner : MonoBehaviour
{
	public static BlockSpawner Instance { get; private set; }

	[Header("Block Prefabs")]
	[Tooltip("List of block prefabs that can be spawned into the spawn spots.")]
	[SerializeField] private List<GameObject> blockPrefabs = new List<GameObject>();

	[Header("Spawn Spots")]
	[Tooltip("UI panels (RectTransforms) that act as spawn locations for new blocks.")]
	[SerializeField] private List<Transform> spawnSpots = new List<Transform>();

	[Header("Spawn Visuals")]
	[Tooltip("Local scale applied to blocks while resting in the spawn dock.")]
	[SerializeField] private float spawnScale = 0.5f;

	[Header("AI Director")]
	[Tooltip("How evil the spawner is. 0 = random, 1 = always picks the worst, chunkiest blocks.")]
	[Range(0f, 1f)]
	public float maliceLevel = 0f;

	[Tooltip("While greater than zero, forces the spawner to only emit easy shapes and ignore threat level.")]
	public int frozenTurns = 0;

	[Header("References")]
	[Tooltip("Optional explicit reference to the GameManager. If left empty, it will be auto-located at runtime.")]
	[SerializeField] private GameManager gameManager;
	[Tooltip("Optional explicit reference to the GridManager for board evaluation.")]
	[SerializeField] private GridManager gridManager;

	/// <summary>
	/// Public read-only access to the configured spawn spots so that
	/// other systems (like GameManager) can inspect remaining blocks.
	/// </summary>
	public IReadOnlyList<Transform> SpawnSpots => spawnSpots;

	// Set to true when a Mega Clear (3+ lines) fires; consumed by the next spawn.
	private bool _pendingPowerup;

	// Set to true when the enemy uses CurseSpawnArea; consumed by the next spawn.
	private bool _pendingCurse;

	// Set to true when the enemy uses InfectSpawn; consumed by the next spawn.
	private bool _pendingInfect;

	/// <summary>Threshold line count for a Mega Clear.</summary>
	private const int MegaClearThreshold = 3;

	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}
		Instance = this;

		if (gameManager == null)
		{
			gameManager = GameManager.Instance != null
				? GameManager.Instance
				: FindFirstObjectByType<GameManager>();
		}

		if (gridManager == null)
		{
			gridManager = FindFirstObjectByType<GridManager>();
		}
	}

	private void OnEnable()
	{
		GameEvents.OnLinesCleared    += HandleLinesCleared;
		GameEvents.OnEnemyCurseSpawn += HandleEnemyCurseSpawn;
		GameEvents.OnEnemyInfectSpawn += HandleEnemyInfectSpawn;
	}

	private void OnDisable()
	{
		GameEvents.OnLinesCleared    -= HandleLinesCleared;
		GameEvents.OnEnemyCurseSpawn -= HandleEnemyCurseSpawn;
		GameEvents.OnEnemyInfectSpawn -= HandleEnemyInfectSpawn;
	}

	/// <summary>
	/// Triggered by the event bus whenever lines are cleared.
	/// If 3 or more lines were cleared simultaneously (a Mega Clear),
	/// flags the spawner to assign a random Powerup to the next block it produces.
	/// </summary>
	private void HandleLinesCleared(int linesCleared)
	{
		if (linesCleared >= MegaClearThreshold)
		{
			_pendingPowerup = true;
			Debug.Log($"[BlockSpawner] MEGA CLEAR ({linesCleared} lines)! Next block will be a Powerup.");
		}
	}

	/// <summary>
	/// Called when the enemy uses CurseSpawnArea. Marks the next block
	/// spawned into the dock as <see cref="BlockState.Cursed"/>.
	/// </summary>
	private void HandleEnemyCurseSpawn()
	{
		_pendingCurse = true;
		Debug.Log("[BlockSpawner] Enemy curse incoming — next dock block will be Cursed.");
	}

	/// <summary>
	/// Called when the enemy uses InfectSpawn. Marks the next block
	/// spawned into the dock as a Dud block.
	/// </summary>
	private void HandleEnemyInfectSpawn()
	{
		_pendingInfect = true;
		Debug.Log("[BlockSpawner] Enemy infect incoming — next dock block will be a Dud.");
	}

	private void Start()
	{
		// Initial fill when the scene starts
		SpawnBlocksIntoSpots();
	}

	private void Update()
	{
		// Refill only when the dock is empty AND no block is currently being dragged
		// AND no block is still flying back to its tray position. This prevents
		// overlap spawns during active interactions.
		if (AllSpotsEmpty() && !IsABlockBeingDragged() && !AnyBlockReturning())
		{
			SpawnBlocksIntoSpots();
		}
	}

	/// <summary>
	/// Spawns a random block prefab into each spawn spot that is currently empty.
	/// Ensures the block's RectTransform is centered (anchoredPosition = Vector2.zero).
	/// </summary>
	public void SpawnBlocksIntoSpots()
	{
		if (blockPrefabs == null || blockPrefabs.Count == 0)
		{
			Debug.LogWarning("[BlockSpawner] No block prefabs assigned.");
			return;
		}

		if (spawnSpots == null || spawnSpots.Count == 0)
		{
			Debug.LogWarning("[BlockSpawner] No spawn spots assigned.");
			return;
		}

		for (int i = 0; i < spawnSpots.Count; i++)
		{
			Transform spot = spawnSpots[i];
			if (spot == null)
				continue;

			// Only spawn if this spot is empty (no active blocks)
			if (spot.childCount > 0)
				continue;

			GameObject prefab = GetRandomPrefab();
			if (prefab == null)
				continue;

			// Instantiate as a child of the spawn spot, preserving local UI coordinates
			GameObject instance = Instantiate(prefab, spot);

			// Make sure the UI block is centered in the spawn panel
			RectTransform rect = instance.GetComponent<RectTransform>();
			if (rect != null)
			{
				rect.anchoredPosition = Vector2.zero;
				rect.localScale = Vector3.zero;
				rect.localRotation = Quaternion.identity;
			}

			var draggable = instance.GetComponent<DraggableBlock>();

			for (int p = 0; p < instance.transform.childCount; p++)
			{
				Transform piece = instance.transform.GetChild(p);
				if (piece == null)
					continue;

				Master_Block_Piece childBlock = piece.GetComponent<Master_Block_Piece>();
				if (childBlock == null)
					childBlock = piece.gameObject.AddComponent<Master_Block_Piece>();

				if (Random.value < 0.05f)
					childBlock.SetCoin(true);
				else
					childBlock.SetCoin(false);
			}

			// ── Powerup override (Mega Clear reward) ──────────────────────────
			// Consumes the pending flag for the FIRST block spawned this round.
			if (_pendingPowerup && draggable != null)
			{
				_pendingPowerup = false;
                PowerupState[] choices = { PowerupState.Heal, PowerupState.Purify, PowerupState.Pierce };
                PowerupState chosenPowerup = choices[Random.Range(0, choices.Length)];
				draggable.SetPowerup(chosenPowerup);
				Debug.Log($"[BlockSpawner] Block '{instance.name}' is now a {chosenPowerup} POWERUP!");
                
                if (AudioManager.Instance != null && AudioManager.Instance.powerupSpawnSound != null)
                {
                    AudioManager.Instance.PlaySFX(AudioManager.Instance.powerupSpawnSound);
                }
			}
			// ── Normal 15% corrupted roll ──────────────────────────────────────
			else if (Random.value < 0.15f && draggable != null)
			{
				draggable.SetBlockColor(Color.magenta);

				// Attach CorruptedGlitch to every direct child piece square.
				// Each piece carries its own coroutine and survives reparenting
				// into a grid cell, permanently infecting the board.
				for (int p = 0; p < draggable.transform.childCount; p++)
				{
					Transform piece = draggable.transform.GetChild(p);
					if (piece != null)
					{
						piece.gameObject.AddComponent<CorruptedGlitch>();
					}
				}

				Debug.Log("[BlockSpawner] Spawned a CORRUPTED DATA block!");
			}
			// ── Cursed override (enemy CurseSpawnArea action) ──────────────────
			else if (_pendingCurse && draggable != null)
			{
				_pendingCurse = false;
				draggable.SetState(BlockState.Cursed);
				Debug.Log($"[BlockSpawner] Block '{instance.name}' is CURSED by the enemy!");
			}
			// ── Dud override (enemy InfectSpawn action) ────────────────────────
			else if (_pendingInfect && draggable != null)
			{
				_pendingInfect = false;
				draggable.SetDud(true);
				Debug.Log($"[BlockSpawner] Block '{instance.name}' is INFECTED as a Dud by the enemy!");
			}

			Transform pieceTransform = instance.transform;
			Vector3 targetScale = new Vector3(spawnScale, spawnScale, 1f);
			pieceTransform
				.DOScale(targetScale, 0.4f)
				.SetEase(Ease.OutBack)
				.SetDelay(i * 0.1f);

			Image pieceImage = instance.GetComponent<Image>();
			if (pieceImage != null)
			{
				pieceImage
					.DOColor(Color.white, 0.1f)
					.SetLoops(2, LoopType.Yoyo)
					.SetDelay(i * 0.1f);
			}
		}

		// Once all necessary blocks have been spawned and positioned in
		// the dock, ask the GameManager to evaluate whether any moves
		// remain for these active blocks.
		if (gameManager == null)
		{
			gameManager = GameManager.Instance != null
				? GameManager.Instance
				: FindFirstObjectByType<GameManager>();
		}

		if (gameManager != null)
		{
			gameManager.StartGameOverCheck();
		}

		// A full dock refill counts as one "turn" for the DDoS freeze.
		if (frozenTurns > 0)
		{
			frozenTurns--;
			if (gameManager != null)
			{
				gameManager.UpdateDdosUI(frozenTurns);
			}
		}
	}

	/// <summary>
	/// Returns a list of all active DraggableBlock components currently
	/// present in the spawn spots. Uses GetComponentsInChildren(true) so
	/// that recently spawned blocks are always detected.
	/// </summary>
	public List<DraggableBlock> GetActiveBlocks()
	{
		var result = new List<DraggableBlock>();

		if (spawnSpots == null)
			return result;

		for (int i = 0; i < spawnSpots.Count; i++)
		{
			Transform spot = spawnSpots[i];
			if (spot == null)
				continue;

			var blocks = spot.GetComponentsInChildren<DraggableBlock>(true);
			if (blocks != null && blocks.Length > 0)
			{
				result.AddRange(blocks);
			}
		}

		return result;
	}

	/// <summary>
	/// Returns true if every configured spawn spot has zero children.
	/// </summary>
	private bool AllSpotsEmpty()
	{
		if (spawnSpots == null || spawnSpots.Count == 0)
			return false;

		for (int i = 0; i < spawnSpots.Count; i++)
		{
			Transform spot = spawnSpots[i];
			if (spot == null)
				continue;

			if (spot.childCount > 0)
			{
				return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Returns true while any live DraggableBlock is playing its tray return tween.
	/// </summary>
	private bool AnyBlockReturning()
	{
		var blocks = FindObjectsByType<DraggableBlock>(FindObjectsSortMode.None);
		for (int i = 0; i < blocks.Length; i++)
		{
			if (blocks[i] != null && blocks[i].isReturning)
				return true;
		}

		return false;
	}

	/// <summary>
	/// Returns true while any live DraggableBlock is actively being dragged.
	/// Dragged blocks are temporarily reparented under the main canvas, so this
	/// guard prevents premature dock refill while one is still in hand.
	/// </summary>
	private bool IsABlockBeingDragged()
	{
		var blocks = FindObjectsByType<DraggableBlock>(FindObjectsSortMode.None);
		for (int i = 0; i < blocks.Length; i++)
		{
			if (blocks[i] != null && blocks[i].isDragging)
				return true;
		}

		return false;
	}

	/// <summary>
	/// Picks a prefab for the next spawn, dynamically adjusting difficulty
	/// based on how full the board is. When the board is relatively empty
	/// we lean toward easier shapes; when it is crowded, we heavily bias
	/// toward hard shapes to increase pressure.
	/// </summary>
	private GameObject GetRandomPrefab()
	{
		if (blockPrefabs == null || blockPrefabs.Count == 0)
			return null;

		// While frozen by a DDoS Attack, ignore threat level and always
		// emit the easiest available shape (fewest child pieces).
		if (frozenTurns > 0)
		{
			GameObject easiest = null;
			int bestChildCount = int.MaxValue;

			for (int i = 0; i < blockPrefabs.Count; i++)
			{
				GameObject prefab = blockPrefabs[i];
				if (prefab == null)
					continue;

				var draggableProbe = prefab.GetComponentInChildren<DraggableBlock>(true);
				if (draggableProbe == null)
					continue;

				int directChildCount = draggableProbe.transform.childCount;
				if (directChildCount < bestChildCount)
				{
					bestChildCount = directChildCount;
					easiest = prefab;
				}
			}

			if (easiest != null)
			{
				Debug.Log("[BlockSpawner] DDoS active: forcing easiest shape spawn.");
				return easiest;
			}
		}

		if (gridManager == null)
		{
			gridManager = FindFirstObjectByType<GridManager>();
		}

		float fullness = gridManager != null ? gridManager.GetBoardFullnessPercentage() : 0f;
		fullness = Mathf.Clamp01(fullness);

		// Classify shapes by difficulty using their direct child count.
		var easyIndices = new List<int>();
		var hardIndices = new List<int>();

		for (int i = 0; i < blockPrefabs.Count; i++)
		{
			GameObject prefab = blockPrefabs[i];
			if (prefab == null)
				continue;

			var draggable = prefab.GetComponentInChildren<DraggableBlock>(true);
			int directChildCount = 0;
			if (draggable != null)
			{
				directChildCount = draggable.transform.childCount;
			}

			if (directChildCount >= 1 && directChildCount <= 3)
			{
				easyIndices.Add(i);
			}
			else if (directChildCount >= 4)
			{
				hardIndices.Add(i);
			}
			else
			{
				// If we can't classify, treat as easy by default.
				easyIndices.Add(i);
			}
		}

		// Safety fallback: if classification failed, just return a random prefab.
		if (easyIndices.Count == 0 && hardIndices.Count == 0)
		{
			int anyIndex = Random.Range(0, blockPrefabs.Count);
			return blockPrefabs[anyIndex];
		}

		// Decide which bucket to draw from based on board fullness.
		if (fullness < 0.4f)
		{
			// Early game or after big clears: lean toward easier shapes
			// so the player can build satisfying combos.
			if (easyIndices.Count > 0 && (hardIndices.Count == 0 || Random.value < 0.7f))
			{
				int idx = easyIndices[Random.Range(0, easyIndices.Count)];
				Debug.Log($"[BlockSpawner] Board is {fullness:P0} full. AI is being merciful with an EASY shape.");
				return blockPrefabs[idx];
			}
			else
			{
				int idx = hardIndices[Random.Range(0, hardIndices.Count)];
				Debug.Log($"[BlockSpawner] Board is {fullness:P0} full. AI still tosses a HARD shape.");
				return blockPrefabs[idx];
			}
		}
		else if (fullness > 0.6f)
		{
			// Danger zone: the board is getting crowded. Strongly prefer
			// hard shapes to deny the small rescue pieces.
			bool spawnHard = hardIndices.Count > 0 && (easyIndices.Count == 0 || Random.value < 0.8f);
			if (spawnHard)
			{
				int idx = hardIndices[Random.Range(0, hardIndices.Count)];
				Debug.Log($"[BlockSpawner] Board is {fullness:P0} full. AI is increasing threat level with a HARD shape!");
				return blockPrefabs[idx];
			}
			else
			{
				int idx = easyIndices[Random.Range(0, easyIndices.Count)];
				Debug.Log($"[BlockSpawner] Board is {fullness:P0} full. AI reluctantly spawns an EASY lifeline.");
				return blockPrefabs[idx];
			}
		}
		else
		{
			// Mid-range fullness: mix of easy and hard with slight bias to
			// medium difficulty; here we just draw uniformly from all classified.
			var allIndices = new List<int>();
			allIndices.AddRange(easyIndices);
			allIndices.AddRange(hardIndices);
			int idx = allIndices[Random.Range(0, allIndices.Count)];
			Debug.Log($"[BlockSpawner] Board is {fullness:P0} full. AI selects a mixed-difficulty shape.");
			return blockPrefabs[idx];
		}
	}
}
