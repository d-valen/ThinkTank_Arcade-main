using System.Collections;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

/// <summary>
/// Manages the hero vs. enemy HP system for the battle layer.
///
/// Wiring:
///   • Assign Hero_HP_Bar and Enemy_HP_Bar Sliders in the Inspector.
///   • Assign an EnemyProfile ScriptableObject to drive enemy behaviour.
///   • Attach to any persistent GameObject — GameManager is a good host.
///
/// Damage flow:
///   • OnLinesCleared        → Enemy takes (lines × damagePerLine) damage.
///                             Doubled if the placing block was Empowered.
///   • OnBlockPlaced         → Increments turn counter.
///                             Every <see cref="enemyAttackInterval"/> placements
///                             the enemy executes its profile action.
/// </summary>
public class BattleManager : MonoBehaviour
{
    public static BattleManager Instance { get; private set; }

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("HP Bars")]
    [Tooltip("Slider representing the Hero's remaining HP.")]
    [SerializeField] private Slider heroHpBar;
    [Tooltip("Slider representing the Enemy's remaining HP.")]
    [SerializeField] private Slider enemyHpBar;

    [Header("Damage Preview (Manual Mode)")]
    [Tooltip("Optional slider that shows the enemy's predicted HP after an attack.")]
    [SerializeField] private Slider enemyHpPreviewBar;
    [Tooltip("Optional TextMeshPro element showing the predicted damage amount (e.g., '-30').")]
    [SerializeField] private TextMeshProUGUI damagePreviewText;
    [Tooltip("The manual attack button. Automatically enabled when lines are ready.")]
    [SerializeField] private Button attackButton;
    [Tooltip("Image of attackButton used for color tweens. Auto-resolved from attackButton if left empty.")]
    [SerializeField] private Image attackButtonImage;
    [Tooltip("Prefab for floating damage text (requires TextMeshProUGUI).")]
    [SerializeField] private GameObject damageTextPrefab;

    [Header("End Game UI")]
    [Tooltip("Panel shown when the enemy is defeated. Make sure it has a CanvasGroup component.")]
    [SerializeField] private GameObject victoryPanel;
    [Tooltip("Panel shown when the hero is defeated. Make sure it has a CanvasGroup component.")]
    [SerializeField] private GameObject defeatPanel;

    [Header("Cinematic Avatars")]
    [Tooltip("RectTransform of the hero avatar sprite. Used for the punch-right animation.")]
    [SerializeField] private RectTransform heroAvatar;
    [Tooltip("Image of the enemy avatar sprite. Used for the red-flash hit reaction.")]
    [SerializeField] private Image enemyAvatar;
    [Tooltip("Text label on the Victory Panel that displays the accumulated total gold.")]
    [SerializeField] private TextMeshProUGUI totalGoldText;

    [Header("Hero Settings")]
    [Tooltip("Starting / maximum HP for the Hero.")]
    [SerializeField] private float heroMaxHP = 100f;

    [Header("Enemy Profile")]
    [Tooltip("ScriptableObject that defines this enemy's stats and action type. " +
             "When assigned, maxHP and attackPower override the plain 'Enemy Settings' below.")]
    [SerializeField] private EnemyProfile enemyProfile;

    [Header("Fallback Enemy Settings (used when no EnemyProfile is assigned or if CampaignManager fails)")]
    [Tooltip("Starting / maximum HP for the Enemy.")]
    [SerializeField] private float enemyMaxHP = 200f;
    [Tooltip("Base attack damage when no profile is assigned.")]
    [SerializeField] private float fallbackAttackMin = 5f;
    [SerializeField] private float fallbackAttackMax = 20f;

    [Header("Player Damage")]
    [Tooltip("Damage dealt to the enemy per line cleared (before Empowered multiplier).")]
    [SerializeField] private float damagePerLine = 10f;
    [Tooltip("Multiplier applied when the placing block was Empowered.")]
    [SerializeField] private float empoweredMultiplier = 2f;

    [Header("Timing")]
    [Tooltip("Number of block placements between each enemy attack turn.")]
    [SerializeField] private int enemyAttackInterval = 3;

    // -------------------------------------------------------------------------
    // Runtime state
    // -------------------------------------------------------------------------

    private float _currentHeroHP;
    private float _currentEnemyHP;
    private int _heroAtkBonus;

    // Used to avoid restarting an animation when the tier hasn't changed (e.g., going from 2 → 2 lines)
    private int _lastButtonTier = -1;

    // -------------------------------------------------------------------------
    // PlayerPrefs keys — single source of truth; change here, works everywhere
    // -------------------------------------------------------------------------
    private const string PrefKeyHeroHpBonus  = "HeroMaxHP_Bonus";
    private const string PrefKeyHeroAtkBonus = "Hero_ATK_Bonus";

    // Cached scene references — resolved once in Awake, never searched again at runtime
    private ComboEngine             _comboEngine;
    private ProceduralEnemyAnimator _rigAnim;
    private GridManager             _gridManager;

    // Cached to avoid GetComponent overhead every frame
    private Image _attackBtnImage;

    // When true, the cinematic coroutine is handling damage manually and the
    // automatic HandleLinesCleared subscriber is suppressed to prevent double-application.
    private bool _suppressLinesCleared;
    private bool _attackCoroutineRunning;

    /// <summary>
    /// Set by OnEmpoweredBlockPlaced; consumed by the very next OnLinesCleared call
    /// so that only the lines from that one placement receive the bonus.
    /// </summary>
    private bool _nextClearIsEmpowered;

    /// <summary>Counts block placements; resets to 0 after every enemyAttackInterval.</summary>
    private int _blockPlacedCounter;

    // -------------------------------------------------------------------------
    // Public read-only accessors
    // -------------------------------------------------------------------------

    public float HeroHP     => _currentHeroHP;
    public float EnemyHP    => _currentEnemyHP;
    public float HeroMaxHP  => heroMaxHP;
    public float EnemyMaxHP => _currentEnemyHP;   // slider was initialised to profile max

    // -------------------------------------------------------------------------
    // Unity lifecycle
    // -------------------------------------------------------------------------

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        // Priority 1: Fetch from CampaignManager if available.
        // Priority 2: Use hardcoded Inspector reference 'enemyProfile'.
        if (CampaignManager.Instance != null)
        {
            EnemyProfile campaignProfile = CampaignManager.Instance.GetCurrentEnemy();
            if (campaignProfile != null)
            {
                enemyProfile = campaignProfile;
            }
        }

        // Resolve effective enemy max HP from the profile if one is assigned.
        float resolvedEnemyMax = enemyProfile != null ? enemyProfile.maxHP : enemyMaxHP;

        // Apply Meta-Shop HP Bonus
        int hpBonus = PlayerPrefs.GetInt(PrefKeyHeroHpBonus, 0);
        float effectiveHeroMaxHP = heroMaxHP + hpBonus;

        // Apply Meta-Shop ATK Bonus
        _heroAtkBonus = PlayerPrefs.GetInt(PrefKeyHeroAtkBonus, 0);

        _currentHeroHP  = effectiveHeroMaxHP;

        // Dark Forest difficulty: restore HP carried over from the previous level.
        // savedHeroHP == 0 means a fresh run — keep full max HP.
        if (CampaignManager.Instance != null && CampaignManager.Instance.savedHeroHP > 0f)
            _currentHeroHP = Mathf.Min(CampaignManager.Instance.savedHeroHP, effectiveHeroMaxHP);

        _currentEnemyHP = resolvedEnemyMax;

        InitSlider(heroHpBar,         effectiveHeroMaxHP, _currentHeroHP);
        InitSlider(enemyHpBar,        resolvedEnemyMax,  _currentEnemyHP);
        InitSlider(enemyHpPreviewBar, resolvedEnemyMax,  _currentEnemyHP);

        // Cache scene references once so coroutines never scan the scene at runtime
        _comboEngine = FindFirstObjectByType<ComboEngine>();
        _rigAnim     = FindFirstObjectByType<ProceduralEnemyAnimator>();
        _gridManager = FindFirstObjectByType<GridManager>();

        // Reset the max combo tracker for a new combat encounter
        if (_comboEngine != null)
            _comboEngine.ResetMaxCombo();

        // Resolve attack button image for color tweens
        if (attackButtonImage != null)
            _attackBtnImage = attackButtonImage;
        else if (attackButton != null)
            _attackBtnImage = attackButton.GetComponent<Image>();

        if (attackButton != null)
            attackButton.interactable = false;

        // Hide preview text initially
        if (damagePreviewText != null)
            damagePreviewText.text = "";

        Debug.Log("Current Enemy Profile: " + (enemyProfile != null ? enemyProfile.name : "null"));
        Debug.Log("Is Prefab assigned? " + (enemyProfile != null && enemyProfile.enemyPrefab != null));
        Debug.Log("Enemy Avatar Container: " + (enemyAvatar != null ? enemyAvatar.name : "null"));

        // Ensure enemy visuals are spawned on initial load.
        LoadProfile(enemyProfile);

        if (enemyProfile != null)
            Debug.Log($"[BattleManager] Loaded enemy profile: {enemyProfile.enemyName} " +
                      $"(HP={enemyProfile.maxHP}, ATK={enemyProfile.attackPower}, " +
                      $"Action={enemyProfile.actionType}, Curse={enemyProfile.curseChance:P0})");
    }

    private void OnEnable()
    {
        GameEvents.OnLinesCleared         += HandleLinesCleared;
        GameEvents.OnPendingLinesReady    += HandlePendingLinesReady;
        GameEvents.OnBlockPlaced          += HandleBlockPlaced;
        GameEvents.OnEmpoweredBlockPlaced += HandleEmpoweredBlockPlaced;
        GameEvents.OnGameOver             += HandleGameOver;
        GameEvents.OnGridSaturated        += HandleGridSaturated;
        GameEvents.OnCursedBlockCleared   += HandleCursedBlockCleared;
    }

    private void OnDisable()
    {
        GameEvents.OnLinesCleared         -= HandleLinesCleared;
        GameEvents.OnPendingLinesReady    -= HandlePendingLinesReady;
        GameEvents.OnBlockPlaced          -= HandleBlockPlaced;
        GameEvents.OnEmpoweredBlockPlaced -= HandleEmpoweredBlockPlaced;
        GameEvents.OnGameOver             -= HandleGameOver;
        GameEvents.OnGridSaturated        -= HandleGridSaturated;
        GameEvents.OnCursedBlockCleared   -= HandleCursedBlockCleared;
    }

    // -------------------------------------------------------------------------
    // Public profile swap API
    // -------------------------------------------------------------------------

    /// <summary>
    /// Swaps the active enemy profile at runtime (e.g., when entering a new
    /// battle encounter), reinitialises the enemy HP bar, and resets counters.
    /// </summary>
    public void LoadProfile(EnemyProfile profile)
    {
        enemyProfile    = profile;
        _blockPlacedCounter   = 0;
        _nextClearIsEmpowered = false;

        Debug.Log("Current Enemy Profile: " + (enemyProfile != null ? enemyProfile.name : "null"));
        Debug.Log("Is Prefab assigned? " + (enemyProfile != null && enemyProfile.enemyPrefab != null));
        Debug.Log("Enemy Avatar Container: " + (enemyAvatar != null ? enemyAvatar.name : "null"));

        Debug.Log($"[BattleManager] LoadProfile called. Enemy_Avatar assigned: {(enemyAvatar != null)}");
        Debug.Log($"[BattleManager] LoadProfile profile prefab detected: {(profile != null && profile.enemyPrefab != null)}");

        if (enemyAvatar != null)
        {
            Transform avatarRoot = enemyAvatar.transform;
            Debug.Log($"[BattleManager] Enemy_Avatar found: {avatarRoot.name}");

            // Remove any previously spawned enemy model under Enemy_Avatar.
            for (int i = avatarRoot.childCount - 1; i >= 0; i--)
                Destroy(avatarRoot.GetChild(i).gameObject);

            if (profile != null && profile.enemyPrefab != null)
            {
                Debug.Log($"[BattleManager] Spawning enemy prefab: {profile.enemyPrefab.name}");
                GameObject newEnemy = Instantiate(profile.enemyPrefab);
                newEnemy.transform.SetParent(enemyAvatar.transform, false);
                Transform newEnemyTransform = newEnemy.transform;

                // Clean slate reset so prefab-internal offsets don't push the enemy to the ceiling.
                newEnemyTransform.localPosition = Vector3.zero;
                newEnemyTransform.localScale = new Vector3(70f, 70f, 70f);
                newEnemyTransform.localRotation = Quaternion.identity;

                ProceduralEnemyAnimator rig = newEnemy.GetComponentInParent<ProceduralEnemyAnimator>();
                if (rig != null)
                {
                    rig.BindEnemyRig(newEnemyTransform, newEnemy.GetComponent<Animator>());
                    rig.RestartIdle();
                    _rigAnim = rig;
                }
                else
                {
                    Debug.LogWarning("[BattleManager] Could not find ProceduralEnemyAnimator via GetComponentInParent on spawned enemy.");
                }
            }
            else if (profile != null)
            {
                Debug.LogWarning($"[BattleManager] Enemy profile '{profile.enemyName}' has no enemyPrefab assigned.");
            }
        }
        else
        {
            Debug.LogWarning("[BattleManager] Enemy_Avatar image reference is missing; cannot swap enemy prefab.");
        }

        if (enemyAvatar != null)
        {
            Image enemyAvatarImage = enemyAvatar.GetComponent<Image>();
            if (enemyAvatarImage != null)
                enemyAvatarImage.enabled = false;
        }

        float resolvedMax = profile != null ? profile.maxHP : enemyMaxHP;
        _currentEnemyHP = resolvedMax;
        
        InitSlider(enemyHpBar,        resolvedMax, _currentEnemyHP);
        InitSlider(enemyHpPreviewBar, resolvedMax, _currentEnemyHP);

        if (damagePreviewText != null)
            damagePreviewText.text = "";

        Debug.Log($"[BattleManager] Loaded new enemy profile: " +
                  $"{(profile != null ? profile.enemyName : "none")}");
    }

    /// <summary>
    /// Entry point called from a UI button. Guards are checked here;
    /// the real work runs inside <see cref="ManualAttackCoroutine"/>.
    /// </summary>
    public void ExecuteManualAttack()
    {
        if (GameManager.Instance == null || !GameManager.Instance.isManualMode)
        {
            Debug.LogWarning("[BattleManager] ExecuteManualAttack called but isManualMode is false.");
            return;
        }

        if (_attackCoroutineRunning)
        {
            Debug.LogWarning("[BattleManager] Attack already in progress — ignoring.");
            return;
        }

        if (_gridManager == null)
        {
            Debug.LogWarning("[BattleManager] ExecuteManualAttack: no GridManager found.");
            return;
        }

        if (!_gridManager.HasPendingLines)
        {
            Debug.Log("[BattleManager] ExecuteManualAttack: no pending lines to commit.");
            return;
        }

        StartCoroutine(ManualAttackCoroutine(_gridManager));
    }

    /// <summary>
    /// Runs the full cinematic attack sequence.
    /// Steps:
    ///   1. Lock the button.
    ///   2. Hero avatar punches toward the enemy.
    ///   3. 0.2 s delay, then enemy flashes red and shakes.
    ///   4. Enemy HP bar animated down to the new value.
    ///   5. GridManager executes the block-clearing VFX.
    ///   6. Enemy counter-attack fires if they survived.
    /// </summary>
    private IEnumerator ManualAttackCoroutine(GridManager gridManager)
    {
        _attackCoroutineRunning = true;

        // ── 1. Lock the button ────────────────────────────────────────────────
        _lastButtonTier = -1; // reset so the next staging cycle starts fresh
        if (attackButton != null)
        {
            DOTween.Kill(attackButton.transform);
            if (_attackBtnImage != null) DOTween.Kill(_attackBtnImage);
            attackButton.transform.localScale = Vector3.one;
            if (_attackBtnImage != null) _attackBtnImage.color = Color.white;
            attackButton.interactable = false;
        }

        // ── 2. Pre-calculate damage BEFORE gridManager erases pending state ───
        int   pendingLines    = gridManager.PendingLineCount;
        int normalLines = 0;
        int dudLines = 0;
        
        bool hasPierce = false;
        bool hasHeal = false;
        bool hasPurify = false;
        
        foreach (int r in gridManager.pendingRows)
        {
            if (LineContainsDud(gridManager, false, r)) dudLines++;
            else normalLines++;
            
            if (LineContainsPowerup(gridManager, false, r, PowerupState.Pierce)) hasPierce = true;
            if (LineContainsPowerup(gridManager, false, r, PowerupState.Heal)) hasHeal = true;
            if (LineContainsPowerup(gridManager, false, r, PowerupState.Purify)) hasPurify = true;
        }
        foreach (int c in gridManager.pendingCols)
        {
            if (LineContainsDud(gridManager, true, c)) dudLines++;
            else normalLines++;
            
            if (LineContainsPowerup(gridManager, true, c, PowerupState.Pierce)) hasPierce = true;
            if (LineContainsPowerup(gridManager, true, c, PowerupState.Heal)) hasHeal = true;
            if (LineContainsPowerup(gridManager, true, c, PowerupState.Purify)) hasPurify = true;
        }

        float baseDamage = (normalLines * damagePerLine) + (dudLines * damagePerLine * 0.5f);
        float totalDamage = hasPierce ? baseDamage * 1.5f : baseDamage;
        if (pendingLines > 0) totalDamage += _heroAtkBonus;
        float newEnemyHP      = Mathf.Max(0f, _currentEnemyHP - totalDamage);

        Debug.Log($"[BattleManager] Cinematic attack: {pendingLines} lines (Normal: {normalLines}, Dud: {dudLines}), " +
                  $"{totalDamage} dmg{(hasPierce ? " (PIERCE 1.5x)" : "")}. " +
                  $"Enemy HP: {_currentEnemyHP} → {newEnemyHP}");

        // ── 3. Hero avatar punch ──────────────────────────────────────────────
        if (heroAvatar != null)
            heroAvatar.DOPunchPosition(new Vector3(80f, 0f, 0f), 0.35f, 6, 0.5f);

        yield return new WaitForSeconds(0.2f);

        // ── 4. Enemy avatar hit reaction ──────────────────────────────────────
        if (enemyAvatar != null)
        {
            Color originalColor = enemyAvatar.color;
            enemyAvatar.DOColor(Color.red, 0.06f)
                .OnComplete(() => enemyAvatar.DOColor(originalColor, 0.35f));
            enemyAvatar.rectTransform.DOShakePosition(0.45f, new Vector2(18f, 10f), 22, 90f);
            
            SpawnDamageText(enemyAvatar.transform, (int)totalDamage, Color.yellow);
        }

        // Drive the Paper Doll rig hit reaction (shake + red flash on all SpriteRenderers).
        if (_rigAnim != null) _rigAnim.PlayHit();

        // Wait for the hit reaction to settle
        yield return new WaitForSeconds(0.5f);

        // ── 5. Drop the enemy HP bar ──────────────────────────────────────────
        if (enemyHpBar != null)
            DOTween.To(() => enemyHpBar.value,
                       x => enemyHpBar.value = x,
                       newEnemyHP, 0.4f)
                   .SetEase(Ease.OutCubic);

        yield return new WaitForSeconds(0.45f);

        // ── 6. Block-clearing VFX ─────────────────────────────────────────────
        // Suppress HandleLinesCleared so the event bus doesn't double-apply damage.
        _suppressLinesCleared = true;
        _nextClearIsEmpowered = false; // consumed
        gridManager.ExecuteManualAttack();
        _suppressLinesCleared = false;

        if (hasHeal)
        {
            float amountToHeal = HeroMaxHP * 0.15f;
            _currentHeroHP = Mathf.Min(HeroMaxHP, _currentHeroHP + amountToHeal);
            UpdateSlider(heroHpBar, _currentHeroHP);
            Debug.Log($"[BattleManager] Heal Powerup Triggered! Restored {amountToHeal} HP to Hero.");
            
            // Visual text for healing
            if (heroAvatar != null) SpawnDamageText(heroAvatar.transform, (int)amountToHeal, Color.green);
        }
        if (hasPurify)
        {
            gridManager.ClearAllHazards();
        }
        
        if (hasHeal || hasPurify || hasPierce)
        {
            if (AudioManager.Instance != null && AudioManager.Instance.powerupClearSound != null)
                AudioManager.Instance.PlaySFX(AudioManager.Instance.powerupClearSound);
        }

        // Commit damage to internal state and sync sliders.
        _currentEnemyHP = newEnemyHP;
        UpdateSlider(enemyHpBar,        _currentEnemyHP);
        UpdateSlider(enemyHpPreviewBar, _currentEnemyHP);
        if (damagePreviewText != null) damagePreviewText.text = "";

        // ── 7. Enemy defeated / counter-attack ────────────────────────────────
        if (_currentEnemyHP <= 0f)
        {
            Debug.Log("[BattleManager] Enemy defeated!");
            GameEvents.OnEnemyDefeated?.Invoke();
            _attackCoroutineRunning = false;
            StartCoroutine(WinSequence());
            yield break;
        }

        // Brief pause, then the enemy counter-attacks.
        yield return new WaitForSeconds(0.6f);
        Debug.Log("[BattleManager] Enemy counter-attacks after manual attack.");
        ExecuteEnemyTurn();

        _attackCoroutineRunning = false;
    }

    // -------------------------------------------------------------------------
    // Event handlers
    // -------------------------------------------------------------------------

    private void HandlePendingLinesReady(int pendingLines)
    {
        bool hasLines = pendingLines > 0;
        bool isMega   = pendingLines >= 3;
        int  tier     = hasLines ? (isMega ? 2 : 1) : 0;

        if (attackButton != null)
            attackButton.interactable = hasLines;

        // Only restart visuals when the tier actually changes to avoid flicker
        if (tier != _lastButtonTier)
        {
            _lastButtonTier = tier;
            ApplyButtonTier(tier);
        }

        // --- Damage preview ---
        if (enemyHpPreviewBar == null && damagePreviewText == null) return;

        if (!hasLines)
        {
            UpdateSlider(enemyHpPreviewBar, _currentEnemyHP);
            if (damagePreviewText != null) damagePreviewText.text = "";
            return;
        }

        int normalLines = 0;
        int dudLines = 0;
        
        bool hasPierce = false;
        
        if (_gridManager != null)
        {
            foreach (int r in _gridManager.pendingRows)
            {
                if (LineContainsDud(_gridManager, false, r)) dudLines++;
                else normalLines++;
                if (LineContainsPowerup(_gridManager, false, r, PowerupState.Pierce)) hasPierce = true;
            }
            foreach (int c in _gridManager.pendingCols)
            {
                if (LineContainsDud(_gridManager, true, c)) dudLines++;
                else normalLines++;
                if (LineContainsPowerup(_gridManager, true, c, PowerupState.Pierce)) hasPierce = true;
            }
        }
        else
        {
            normalLines = pendingLines;
        }

        float baseDamage = (normalLines * damagePerLine) + (dudLines * damagePerLine * 0.5f);
        float predictedDamage = hasPierce ? baseDamage * 1.5f : baseDamage;
        predictedDamage += _heroAtkBonus;
        float predictedHP     = Mathf.Max(0f, _currentEnemyHP - predictedDamage);

        UpdateSlider(enemyHpPreviewBar, predictedHP);

        if (damagePreviewText != null)
        {
            damagePreviewText.text  = $"-{predictedDamage}";
            damagePreviewText.color = hasPierce ? new Color(0.75f, 0.75f, 0.75f) : Color.white;
        }
    }

    /// <summary>
    /// Applies one of three visual states to the attack button based on staged line count.
    ///   Tier 0 → reset to default.
    ///   Tier 1 → gentle breathing pulse (1–2 lines ready).
    ///   Tier 2 → golden glow + rotation shake (Mega Clear / 3+ lines).
    /// </summary>
    private void ApplyButtonTier(int tier)
    {
        if (attackButton == null) return;

        var t = attackButton.transform;

        // Kill any running tweens on the button
        DOTween.Kill(t);
        if (_attackBtnImage != null) DOTween.Kill(_attackBtnImage);

        switch (tier)
        {
            case 0: // No lines — reset everything
                t.localScale = Vector3.one;
                if (_attackBtnImage != null)
                    _attackBtnImage.DOColor(Color.white, 0.25f);
                break;

            case 1: // 1-2 lines — gentle breathing scale pulse
                if (_attackBtnImage != null)
                    _attackBtnImage.DOColor(Color.white, 0.2f);

                t.DOScale(1.08f, 0.5f)
                 .SetEase(Ease.InOutSine)
                 .SetLoops(-1, LoopType.Yoyo);
                break;

            case 2: // Mega Clear (3+ lines) — golden glow + rotation shake
                if (_attackBtnImage != null)
                {
                    _attackBtnImage
                        .DOColor(new Color(1f, 0.82f, 0.13f), 0.25f) // gold
                        .OnComplete(() =>
                        {
                            // Pulse the gold brightness after the initial tween
                            _attackBtnImage
                                .DOColor(new Color(1f, 0.95f, 0.5f), 0.4f)
                                .SetLoops(-1, LoopType.Yoyo)
                                .SetEase(Ease.InOutSine);
                        });
                }

                t.localScale = Vector3.one;
                // Scale pulse is slightly more aggressive
                t.DOScale(1.12f, 0.4f)
                 .SetEase(Ease.InOutSine)
                 .SetLoops(-1, LoopType.Yoyo);

                // Periodic shake rotation
                DOTween.Sequence()
                    .AppendInterval(0.4f)
                    .AppendCallback(() =>
                    {
                        if (attackButton != null)
                            t.DOShakeRotation(0.4f, new Vector3(0f, 0f, 12f), 12, 90f)
                             .SetId("btn_shake");
                    })
                    .SetLoops(-1)
                    .SetId(t);
                break;
        }
    }

    private void HandleEmpoweredBlockPlaced()
    {
        _nextClearIsEmpowered = true;
    }

    /// <summary>
    /// Triggered when the grid is completely full and no dock blocks can fit.
    /// In Manual Mode, this forces an attack if there are pending lines.
    /// If there are NO pending lines (total soft-lock), the enemy gets a free hit
    /// and the bottom 2 rows are destroyed to give the player a second chance.
    /// </summary>
    private void HandleGridSaturated()
    {
        if (_gridManager != null && _gridManager.HasPendingLines)
        {
            Debug.Log("[BattleManager] Grid Saturated! Forcing staged attack.");
            ExecuteManualAttack();
        }
        else
        {
            Debug.Log("[BattleManager] Grid Saturated with NO pending lines! Penalty Strike incoming.");
            
            // 1. Direct penalty damage (e.g. 1.5x a single line's worth of damage)
            if (heroAvatar != null)
            {
                heroAvatar.DOShakePosition(0.5f, new Vector3(20f, 0f, 0f), 20, 90f);
            }
            // Trigger UI damage flash/sound here if you have a Hero HP manager
            // For now, we simulate the enemy getting a free turn:
            ExecuteEnemyTurn();

            // 2. Clear bottom 2 rows to un-brick the board
            if (_gridManager != null)
            {
                Debug.Log("[BattleManager] Clearing bottom 2 rows to un-brick the board.");
                bool[] rowsToClear = new bool[_gridManager.Height];
                bool[] colsToClear = new bool[_gridManager.Width];

                // Since Y=0 is top in some Canvas setups, verify your grid coordinate system.
                // Assuming Y=Height-1 is the bottom of the board visually:
                int bottomY = _gridManager.Height - 1;
                rowsToClear[bottomY] = true;
                if (bottomY - 1 >= 0)
                    rowsToClear[bottomY - 1] = true;

                // We suppress normal damage events so this doesn't accidentally hurt the enemy
                _suppressLinesCleared = true;
                
                // Clear the rows directly (this handles both logic and VFX)
                _gridManager.ExecuteLineClear(rowsToClear, colsToClear);

                _suppressLinesCleared = false;
            }
        }
    }

    private void HandleLinesCleared(int linesCleared)
    {
        // The cinematic coroutine handles damage manually; skip automatic application.
        if (_suppressLinesCleared) return;

        if (linesCleared <= 0)
            return;

        float baseDamage  = linesCleared * damagePerLine;
        float totalDamage = _nextClearIsEmpowered ? baseDamage * empoweredMultiplier : baseDamage;

        bool wasEmpowered     = _nextClearIsEmpowered;
        _nextClearIsEmpowered = false;

        DamageEnemy(totalDamage);

        Debug.Log($"[BattleManager] Enemy took {totalDamage} dmg " +
                  $"({linesCleared} lines{(wasEmpowered ? $", EMPOWERED ×{empoweredMultiplier}" : "")})." +
                  $" Enemy HP: {_currentEnemyHP}");
    }

    private void HandleBlockPlaced()
    {
        _blockPlacedCounter++;
        if (_blockPlacedCounter >= enemyAttackInterval)
        {
            _blockPlacedCounter = 0;
            ExecuteEnemyTurn();
        }
    }

    private void HandleGameOver()
    {
        _blockPlacedCounter   = 0;
        _nextClearIsEmpowered = false;
    }

    private void HandleCursedBlockCleared(int count)
    {
        float damage = count * 5f;
        Debug.Log($"[BattleManager] Feedback damage! {count} cursed blocks cleared → Hero takes {damage} dmg.");

        DamageHero(damage);

        // Visual feedback: brief camera shake
        if (Camera.main != null)
        {
            Camera.main.transform.DOShakePosition(0.3f, new Vector3(15f, 15f, 0f), 20, 90f);
        }

        // Flash hero red
        if (heroAvatar != null)
        {
            var img = heroAvatar.GetComponent<Image>();
            if (img != null)
            {
                Color originalColor = img.color;
                img.DOColor(Color.red, 0.1f)
                   .OnComplete(() => img.DOColor(originalColor, 0.2f));
            }
            SpawnDamageText(heroAvatar.transform, (int)damage, Color.red);
        }
    }

    // -------------------------------------------------------------------------
    // Enemy turn dispatcher — reads from EnemyProfile
    // -------------------------------------------------------------------------

    /// <summary>
    /// Reads the current <see cref="enemyProfile"/> and dispatches the
    /// appropriate action. Falls back to random direct damage when no profile
    /// is assigned, preserving the original behaviour.
    /// </summary>
    private void ExecuteEnemyTurn()
    {
        // ── No profile: legacy random direct damage ──────────────────────────
        if (enemyProfile == null)
        {
            float legacyDmg = Random.Range(fallbackAttackMin, fallbackAttackMax);
            if (_rigAnim != null)
                _rigAnim.PlayAttack();
            else
                Debug.LogWarning("[BattleManager] Enemy attack animation skipped: no ProceduralEnemyAnimator found.");
            Debug.Log($"[BattleManager] (No profile) Enemy attacks for {legacyDmg:F1}!");
            DamageHero(legacyDmg);
            return;
        }

        Debug.Log($"[BattleManager] Enemy turn — {enemyProfile.enemyName} " +
                  $"uses {enemyProfile.actionType}.");

        switch (enemyProfile.actionType)
        {
            case EnemyActionType.DirectDamage:
                ExecuteDirectDamage();
                break;

            case EnemyActionType.CurseSpawnArea:
                ExecuteCurseSpawnArea();
                break;

            case EnemyActionType.LockGridCell:
                ExecuteLockGridCell();
                break;

            case EnemyActionType.FreezeTile:
                ExecuteFreezeTile();
                break;

            case EnemyActionType.InfectSpawn:
                ExecuteInfectSpawn();
                break;

            default:
                ExecuteDirectDamage();
                break;
        }
    }

    // ── Action implementations ────────────────────────────────────────────────

    /// <summary>
    /// Deals <see cref="EnemyProfile.attackPower"/> direct damage to the Hero.
    /// </summary>
    private void ExecuteDirectDamage()
    {
        if (_rigAnim != null)
            _rigAnim.PlayAttack();
        else
            Debug.LogWarning("[BattleManager] DirectDamage animation skipped: no ProceduralEnemyAnimator found.");

        float dmg = enemyProfile.attackPower;
        Debug.Log($"[BattleManager] DirectDamage: Hero takes {dmg} damage.");
        DamageHero(dmg);
    }

    /// <summary>
    /// Rolls against <see cref="EnemyProfile.curseChance"/>.
    /// On success → fires <see cref="GameEvents.OnEnemyCurseSpawn"/> and deals
    /// half damage. On failure → falls back to full DirectDamage.
    /// </summary>
    private void ExecuteCurseSpawnArea()
    {
        if (Random.value < enemyProfile.curseChance)
        {
            Debug.Log($"[BattleManager] CurseSpawnArea SUCCESS " +
                      $"(rolled < {enemyProfile.curseChance:P0})! " +
                      $"Next dock block will be Cursed.");
            GameEvents.OnEnemyCurseSpawn?.Invoke();

            // Half damage alongside the curse
            float halfDmg = enemyProfile.attackPower * 0.5f;
            DamageHero(halfDmg);
        }
        else
        {
            Debug.Log($"[BattleManager] CurseSpawnArea FAILED — falling back to DirectDamage.");
            ExecuteDirectDamage();
        }
    }

    /// <summary>
    /// Fires <see cref="GameEvents.OnEnemyLockCell"/> so GridManager can lock
    /// a random cell, and deals reduced damage (50% of attackPower).
    /// </summary>
    private void ExecuteLockGridCell()
    {
        Debug.Log("[BattleManager] LockGridCell: signalling GridManager.");
        GameEvents.OnEnemyLockCell?.Invoke();

        float reducedDmg = enemyProfile.attackPower * 0.5f;
        Debug.Log($"[BattleManager] LockGridCell also deals {reducedDmg} reduced damage.");
        DamageHero(reducedDmg);
    }

    /// <summary>
    /// Fires <see cref="GameEvents.OnEnemyFreezeTile"/> so GridManager can lock a staged block.
    /// Also deals reduced damage (50% of attackPower).
    /// </summary>
    private void ExecuteFreezeTile()
    {
        Debug.Log("[BattleManager] FreezeTile: signalling GridManager (Bookworm Hazard).");
        GameEvents.OnEnemyFreezeTile?.Invoke();

        float reducedDmg = enemyProfile.attackPower * 0.5f;
        Debug.Log($"[BattleManager] FreezeTile also deals {reducedDmg} reduced damage.");
        DamageHero(reducedDmg);
    }

    /// <summary>
    /// Fires <see cref="GameEvents.OnEnemyInfectSpawn"/> so BlockSpawner makes the next block a Dud.
    /// </summary>
    private void ExecuteInfectSpawn()
    {
        Debug.Log("[BattleManager] InfectSpawn: signalling BlockSpawner (Bookworm Hazard).");
        GameEvents.OnEnemyInfectSpawn?.Invoke();

        float reducedDmg = enemyProfile.attackPower * 0.5f;
        DamageHero(reducedDmg);
    }

    private bool LineContainsDud(GridManager gm, bool isCol, int index)
    {
        foreach (var block in gm.pendingManualBlocks)
        {
            if (block.isDud)
            {
                foreach (var cell in block.placedCells)
                {
                    if (isCol && cell.x == index) return true;
                    if (!isCol && cell.y == index) return true;
                }
            }
        }
        return false;
    }

    private bool LineContainsPowerup(GridManager gm, bool isCol, int index, PowerupState state)
    {
        foreach (var block in gm.pendingManualBlocks)
        {
            if (block.powerupState == state)
            {
                foreach (var cell in block.placedCells)
                {
                    if (isCol && cell.x == index) return true;
                    if (!isCol && cell.y == index) return true;
                }
            }
        }
        return false;
    }

    // -------------------------------------------------------------------------
    // Damage helpers
    // -------------------------------------------------------------------------

    private void DamageEnemy(float amount)
    {
        _currentEnemyHP = Mathf.Max(0f, _currentEnemyHP - amount);
        
        UpdateSlider(enemyHpBar,        _currentEnemyHP);
        UpdateSlider(enemyHpPreviewBar, _currentEnemyHP);

        if (damagePreviewText != null)
            damagePreviewText.text = "";

        if (_currentEnemyHP <= 0f)
        {
            Debug.Log("[BattleManager] Enemy defeated!");
            GameEvents.OnEnemyDefeated?.Invoke();
        }
    }

    private void DamageHero(float amount)
    {
        if (_currentHeroHP <= 0f) return;

        _currentHeroHP = Mathf.Max(0f, _currentHeroHP - amount);
        UpdateSlider(heroHpBar, _currentHeroHP);

        Debug.Log($"[BattleManager] Hero HP: {_currentHeroHP}/{heroMaxHP}");

        if (_currentHeroHP <= 0f)
        {
            Debug.Log("[BattleManager] Hero defeated — triggering game over.");
            GameManager.Instance?.TriggerGameOver();
            StartCoroutine(LossSequence());
        }
    }

    // -------------------------------------------------------------------------
    // Slider utilities
    // -------------------------------------------------------------------------

    private static void InitSlider(Slider slider, float maxValue, float currentValue)
    {
        if (slider == null)
        {
            Debug.LogWarning("[BattleManager] A HP Slider reference is not assigned in the Inspector.");
            return;
        }
        slider.minValue = 0f;
        slider.maxValue = maxValue;
        slider.value    = currentValue;
    }

    private static void UpdateSlider(Slider slider, float currentValue)
    {
        if (slider != null)
            slider.value = currentValue;
    }

    // -------------------------------------------------------------------------
    // Win / Loss Sequences & Scene Management
    // -------------------------------------------------------------------------

    private IEnumerator WinSequence()
    {
        // 1. Disable gameplay input
        if (GameManager.Instance != null && GameManager.Instance.CurrentState != GameState.GameOver)
            GameManager.Instance.ChangeState(GameState.GameOver);

        // 2. Trigger death animation then shake and fade
        if (enemyAvatar != null)
        {
            Animator anim = enemyAvatar.GetComponentInChildren<Animator>();
            if (anim != null)
            {
                anim.SetTrigger("DeathTrigger");
                Debug.Log("[BattleManager] Playing Enemy Death Animation...");
            }

            // Violent shake to emphasize the killing blow
            enemyAvatar.rectTransform.DOShakePosition(1f, new Vector3(30f, 30f, 0f), 30, 90f);

            // Wait for the animation to play
            yield return new WaitForSeconds(1.5f);

            enemyAvatar.DOFade(0f, 0.5f);
            yield return new WaitForSeconds(0.5f);
        }

        // 3. Proceed to next level or show victory
        if (CampaignManager.Instance != null)
        {
            CampaignManager.Instance.UpdateGoldHUD();

            if (CampaignManager.Instance.HasNextLevel())
            {
                Debug.Log("[BattleManager] Proceeding to the next level...");
                CampaignManager.Instance.LoadNextLevel(_currentHeroHP);
            }
            else
            {
                // Final boss defeated — display loot summary and show Victory Panel
                int maxCombo = _comboEngine != null ? _comboEngine.maxCombo : 1;
                int loot = CampaignManager.Instance.CalculateLoot((int)_currentHeroHP, maxCombo);

                if (totalGoldText != null)
                    totalGoldText.text = $"Loot: +{loot}G  |  Total Gold: {CampaignManager.Instance.totalGold}G";

                ShowVictoryPanel();
            }
        }
    }

    public void StartNextWave()
    {
        StartCoroutine(NextWaveSequence());
    }

    private IEnumerator NextWaveSequence()
    {
        // Give player visual feedback
        if (enemyAvatar != null)
        {
            SpawnDamageText(enemyAvatar.transform, 0, Color.green, "Next Wave!");
        }

        yield return new WaitForSeconds(1.5f);

        // Load the new enemy profile (currentLevelIndex is already advanced)
        EnemyProfile nextProfile = CampaignManager.Instance.GetCurrentEnemy();
        LoadProfile(nextProfile);

        // Fade enemy avatar back in
        if (enemyAvatar != null)
        {
            enemyAvatar.DOFade(1f, 0.5f);
        }

        // Reset tracking for the new wave
        if (_comboEngine != null) _comboEngine.ResetMaxCombo();

        yield return new WaitForSeconds(0.5f);

        // Return to normal Play state
        if (GameManager.Instance != null && GameManager.Instance.CurrentState == GameState.GameOver)
        {
            GameManager.Instance.ChangeState(GameState.Playing);
        }
    }

    public void ShowVictoryPanel()
    {
        // --- Campaign Final End: Fade in victoryPanel ---
        if (victoryPanel != null)
        {
            victoryPanel.SetActive(true);
            CanvasGroup cg = victoryPanel.GetComponent<CanvasGroup>();
            if (cg != null)
            {
                cg.alpha = 0f;
                cg.DOFade(1f, 1f).SetEase(Ease.OutQuad);
            }
        }
    }

    private IEnumerator LossSequence()
    {
        // GameManager.Instance.TriggerGameOver() already handles gameplay input lock,
        // but we add a camera shake to emphasize the hit.
        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            mainCam.transform.DOShakePosition(1f, new Vector3(20f, 20f, 0f), 20, 90f);
        }

        yield return new WaitForSeconds(1f);

        // Fade in defeatPanel with a red tint / glitch simulation
        if (defeatPanel != null)
        {
            defeatPanel.SetActive(true);
            CanvasGroup cg = defeatPanel.GetComponent<CanvasGroup>();
            if (cg != null)
            {
                cg.alpha = 0f;
                cg.DOFade(1f, 1f).SetEase(Ease.OutQuad);
            }

            // Quick red flash on the panel's background to simulate a glitch
            Image img = defeatPanel.GetComponent<Image>();
            if (img != null)
            {
                Color orig = img.color;
                img.color = Color.red;
                img.DOColor(orig, 1f);
            }
        }
    }

    public void ReturnToMenu()
    {
        SceneManager.LoadScene(0);
    }

    public void RetryGame()
    {
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    // -------------------------------------------------------------------------
    // Visual FX Helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Spawns a floating damage number on the UI that pops up, floats, and fades out.
    /// Can also be used for custom text popups if 'customText' is provided.
    /// </summary>
    private void SpawnDamageText(Transform target, int amount, Color color, string customText = null)
    {
        if (damageTextPrefab == null || target == null) return;
        if (string.IsNullOrEmpty(customText) && amount <= 0) return;

        // Instantiate as a child of the target's parent (so it overlays correctly on the canvas)
        GameObject txtObj = Instantiate(damageTextPrefab, target.parent);
        txtObj.transform.position = target.position; // Start at the avatar's position

        TextMeshProUGUI tmp = txtObj.GetComponent<TextMeshProUGUI>();
        if (tmp != null)
        {
            tmp.text = !string.IsNullOrEmpty(customText) ? customText : $"-{amount}";
            tmp.color = color;

            RectTransform rt = txtObj.GetComponent<RectTransform>();
            if (rt != null)
            {
                // Sequence: Pop up -> Float up while fading out
                Sequence seq = DOTween.Sequence();
                seq.Append(rt.DOPunchAnchorPos(new Vector2(0f, 30f), 0.3f, 10, 1f));
                seq.Append(rt.DOAnchorPosY(rt.anchoredPosition.y + 100f, 0.7f).SetEase(Ease.OutSine));
                seq.Join(tmp.DOFade(0f, 0.7f).SetEase(Ease.InExpo));
                seq.OnComplete(() => Destroy(txtObj));
            }
            else
            {
                Destroy(txtObj, 1f);
            }
        }
        else
        {
            Destroy(txtObj);
        }
    }
}
