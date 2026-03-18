using DG.Tweening;
using UnityEngine;

/// <summary>
/// Animator-driven enemy controller with DOTween hit/skill juice.
///
/// Wiring (Inspector):
///   • Assign Rig Root (optional; defaults to this transform).
///   • Assign Enemy Animator (Animator with AttackTrigger).
///   • SpriteRenderers are auto-collected from children during hit reactions.
///
/// Animations:
///   Idle     — Driven by Animator state machine.
///   Attack   — Animator trigger: AttackTrigger.
///   Attacked — High-frequency DOShakePosition + red DOColor flash on all sprites.
///   Skill    — DOPunchScale on the entire rig root to signal a Freeze/Infect cast.
///
/// GameEvents subscribed automatically:
///   OnEnemyFreezeTile  → PlaySkill()
///   OnEnemyInfectSpawn → PlaySkill()
///   OnEnemyLockCell    → PlayAttack()
///   OnEnemyCurseSpawn  → PlayAttack()
///
/// BattleManager integration:
///   Call PlayHit() from BattleManager.ManualAttackCoroutine after damage lands.
///   Call RestartIdle() from BattleManager.LoadProfile() after an enemy swap.
/// </summary>
public class ProceduralEnemyAnimator : MonoBehaviour
{
    private static readonly Vector3 ForcedVisibleScale = new Vector3(70f, 70f, 70f);

    // -------------------------------------------------------------------------
    // Inspector — Rig Parts
    // -------------------------------------------------------------------------

    [Header("Rig Parts")]
    [Tooltip("Root Transform of the entire rig. Used for lunge, hit shake, and skill punch.")]
    [SerializeField] private Transform rigRoot;

    [Tooltip("Animator on the enemy prefab. Must expose AttackTrigger.")]
    [SerializeField] private Animator enemyAnimator;

    [Tooltip("Spawned enemy child transform whose scale/position is kept visible and centered.")]
    [SerializeField] private Transform enemyVisualRoot;

    [Header("Attack — DOTween Strike")]
    [Tooltip("Local X offset applied during the strike. Negative values lunge left.")]
    [SerializeField] private float strikeLungeX = -200f;

    [Tooltip("How quickly the lunge reaches its peak.")]
    [SerializeField] private float strikeLungeDuration = 0.08f;

    [Tooltip("Delay before snapping back to the rest position.")]
    [SerializeField] private float strikeReturnDelay = 0.06f;

    [Tooltip("How quickly the rig returns to its rest position.")]
    [SerializeField] private float strikeReturnDuration = 0.12f;

    // -------------------------------------------------------------------------
    // Inspector — Attacked: Hit Reaction
    // -------------------------------------------------------------------------

    [Header("Attacked — Hit Reaction")]
    [Tooltip("Duration of the shake (seconds).")]
    [SerializeField] private float hitShakeDuration = 0.4f;

    [Tooltip("Strength of the shake displacement (world units). Vertical strength is halved automatically.")]
    [SerializeField] private float hitShakeStrength = 0.2f;

    [Tooltip("Vibrato — number of shakes per second. Higher = more rapid trembling.")]
    [SerializeField] private int hitShakeVibrato = 30;

    [Tooltip("Duration of the initial red flash (seconds).")]
    [SerializeField] private float hitFlashInDuration = 0.06f;

    [Tooltip("Duration of the fade back to the original sprite color (seconds).")]
    [SerializeField] private float hitFlashOutDuration = 0.3f;

    // -------------------------------------------------------------------------
    // Inspector — Skill: Casting Punch
    // -------------------------------------------------------------------------

    [Header("Skill — Casting Punch")]
    [Tooltip("Punch scale added to all three axes of the rig root (1.0 = full extra size).")]
    [SerializeField] private float skillPunchStrength = 0.25f;

    [Tooltip("Total duration of the punch scale animation (seconds).")]
    [SerializeField] private float skillPunchDuration = 0.5f;

    [Tooltip("Number of bounces during the punch.")]
    [SerializeField] private int skillPunchVibrato = 8;

    [Tooltip("Elasticity of the punch (0 = instant snap, 1 = full rubbery bounce).")]
    [SerializeField, Range(0f, 1f)] private float skillPunchElasticity = 0.5f;

    // -------------------------------------------------------------------------
    // Runtime state
    // -------------------------------------------------------------------------

    /// <summary>The resting anchored X position of Enemy_Avatar for attack lunge return.</summary>
    private float _rigOriginAnchorX;

    private RectTransform _avatarRect;

    // -------------------------------------------------------------------------
    // Unity lifecycle
    // -------------------------------------------------------------------------

    private void Awake()
    {
        if (rigRoot == null)
            rigRoot = transform;

        _avatarRect = GetComponent<RectTransform>();
    }

    private void Start()
    {
        CacheRigOrigin();
    }

    private void OnEnable()
    {
        GameEvents.OnEnemyFreezeTile  += PlaySkill;
        GameEvents.OnEnemyInfectSpawn += PlaySkill;
        GameEvents.OnEnemyLockCell    += PlayAttack;
        GameEvents.OnEnemyCurseSpawn  += PlayAttack;
    }

    private void OnDisable()
    {
        GameEvents.OnEnemyFreezeTile  -= PlaySkill;
        GameEvents.OnEnemyInfectSpawn -= PlaySkill;
        GameEvents.OnEnemyLockCell    -= PlayAttack;
        GameEvents.OnEnemyCurseSpawn  -= PlayAttack;
    }

    private void OnDestroy()
    {
        KillAllTweens();
    }

    private void LateUpdate()
    {
        if (enemyVisualRoot == null) return;

        // Keep spawned child visible while allowing attack motion on X/Y.
        enemyVisualRoot.localScale = ForcedVisibleScale;

        Vector3 p = enemyVisualRoot.localPosition;
        if (!Mathf.Approximately(p.z, 0f))
        {
            p.z = 0f;
            enemyVisualRoot.localPosition = p;
        }
    }

    // -------------------------------------------------------------------------
    // Public API
    // -------------------------------------------------------------------------

    /// <summary>
    /// Animator owns idle state; kept for API compatibility.
    /// </summary>
    public void PlayIdle()
    {
    }

    /// <summary>
    /// Kills and restarts idle. Call this after a profile swap (new wave)
    /// so parts reset to their rest transform before looping again.
    /// </summary>
    public void RestartIdle()
    {
        PlayIdle();
    }

    /// <summary>
    /// Rebinds this animator to a newly spawned enemy rig and Animator.
    /// </summary>
    public void BindEnemyRig(Transform newRigRoot, Animator newAnimator)
    {
        enemyVisualRoot = newRigRoot;
        enemyAnimator = newAnimator;

        if (enemyAnimator == null && enemyVisualRoot != null)
            enemyAnimator = enemyVisualRoot.GetComponentInChildren<Animator>(true);

        CacheRigOrigin();
    }

    /// <summary>
    /// Triggers the Animator attack.
    /// </summary>
    public void PlayAttack()
    {
        if (_avatarRect == null)
        {
            Debug.LogWarning("[ProceduralEnemyAnimator] PlayAttack skipped: Enemy_Avatar RectTransform is missing.");
            return;
        }

        DOTween.Kill(_avatarRect, complete: false);

        if (enemyAnimator != null)
            enemyAnimator.SetTrigger("AttackTrigger");

        _avatarRect.anchoredPosition3D = new Vector3(_rigOriginAnchorX, _avatarRect.anchoredPosition3D.y, 0f);

        DOTween.Sequence()
            .Append(_avatarRect.DOAnchorPosX(_rigOriginAnchorX + strikeLungeX, strikeLungeDuration)
                            .SetEase(Ease.OutQuad))
            .AppendInterval(strikeReturnDelay)
            .Append(_avatarRect.DOAnchorPosX(_rigOriginAnchorX, strikeReturnDuration)
                            .SetEase(Ease.OutCubic))
            .SetId(_avatarRect);
    }

    /// <summary>
    /// High-frequency shake of the rig root + red flash on every sprite.
    /// Call this from BattleManager after enemy damage is applied.
    /// </summary>
    public void PlayHit()
    {
        if (rigRoot == null) return;

        // ── Shake ────────────────────────────────────────────────────────────
        DOTween.Kill(rigRoot, complete: false);
        rigRoot.DOShakePosition(
                    hitShakeDuration,
                    new Vector3(hitShakeStrength, hitShakeStrength * 0.5f, 0f),
                    hitShakeVibrato,
                    90f)
               .SetId(rigRoot)
               .OnComplete(() =>
               {
                   if (_avatarRect != null)
                       _avatarRect.anchoredPosition3D = new Vector3(_rigOriginAnchorX, _avatarRect.anchoredPosition3D.y, 0f);
               });

        // ── Red flash on all child SpriteRenderers ───────────────────────────
        Transform flashRoot = enemyVisualRoot != null ? enemyVisualRoot : rigRoot;
        SpriteRenderer[] sprites = flashRoot.GetComponentsInChildren<SpriteRenderer>(true);
        foreach (SpriteRenderer sr in sprites)
        {
            if (sr == null) continue;

            Color originalColor = sr.color;
            DOTween.Kill(sr);

            sr.DOColor(Color.red, hitFlashInDuration)
              .SetId(sr)
              .OnComplete(() =>
                  sr.DOColor(originalColor, hitFlashOutDuration)
                    .SetId(sr));
        }
    }

    /// <summary>
    /// Punch-scale the rig root to telegraph a hazard being cast
    /// (Freeze Tile, Infect Spawn, etc.).
    /// </summary>
    public void PlaySkill()
    {
        if (rigRoot == null) return;

        DOTween.Kill(rigRoot, complete: false);

        rigRoot.DOPunchScale(
                    Vector3.one * skillPunchStrength,
                    skillPunchDuration,
                    skillPunchVibrato,
                    skillPunchElasticity)
               .SetId(rigRoot)
               .OnComplete(() => rigRoot.localScale = Vector3.one);
    }

    private void KillAllTweens()
    {
        if (rigRoot != null) DOTween.Kill(rigRoot);
        if (_avatarRect != null) DOTween.Kill(_avatarRect);

        Transform spriteRoot = enemyVisualRoot != null ? enemyVisualRoot : rigRoot;
        SpriteRenderer[] sprites = spriteRoot != null
            ? spriteRoot.GetComponentsInChildren<SpriteRenderer>(true)
            : GetComponentsInChildren<SpriteRenderer>(true);
        foreach (SpriteRenderer sr in sprites)
            if (sr != null) DOTween.Kill(sr);
    }

    private void CacheRigOrigin()
    {
        _avatarRect = GetComponent<RectTransform>();
        if (_avatarRect != null)
            _rigOriginAnchorX = _avatarRect.anchoredPosition.x;
    }
}
