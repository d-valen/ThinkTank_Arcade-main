using UnityEngine;

// ─────────────────────────────────────────────────────────────────────────────
// EnemyActionType
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// The behaviour the enemy chooses on its attack turn.
/// BattleManager reads this from the active EnemyProfile and dispatches
/// the matching action.
/// </summary>
public enum EnemyActionType
{
    /// <summary>
    /// Default attack — deals <see cref="EnemyProfile.attackPower"/> direct
    /// damage to the Hero.
    /// </summary>
    DirectDamage,

    /// <summary>
    /// Rolls against <see cref="EnemyProfile.curseChance"/>.
    /// On success, fires <see cref="GameEvents.OnEnemyCurseSpawn"/> so
    /// BlockSpawner can mark the next piece as <see cref="BlockState.Cursed"/>.
    /// On failure, falls back to DirectDamage.
    /// </summary>
    CurseSpawnArea,

    /// <summary>
    /// Fires <see cref="GameEvents.OnEnemyLockCell"/> so GridManager can
    /// temporarily lock a random board cell, then also deals reduced direct
    /// damage (<see cref="EnemyProfile.attackPower"/> × 0.5).
    /// </summary>
    LockGridCell,

    /// <summary>
    /// The boss targets a staged block and locks its UI blocksRaycasts to false 
    /// so it cannot be moved until a neighboring line is cleared.
    /// </summary>
    FreezeTile,

    /// <summary>
    /// The boss sets a flag so the next block spawned is a Dud block.
    /// </summary>
    InfectSpawn,
}

// ─────────────────────────────────────────────────────────────────────────────
// EnemyProfile  (ScriptableObject)
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Data-driven enemy configuration. Create via
/// <b>Assets ▸ Create ▸ ThinkTankArcade ▸ Enemy Profile</b>.
///
/// Example presets:
/// <list type="table">
///   <item><term>Slime</term>
///     <description>maxHP=80  attackPower=6  curseChance=0.05  action=DirectDamage</description></item>
///   <item><term>Wraith</term>
///     <description>maxHP=120 attackPower=12 curseChance=0.40  action=CurseSpawnArea</description></item>
///   <item><term>Stone Golem</term>
///     <description>maxHP=300 attackPower=18 curseChance=0.10  action=LockGridCell</description></item>
/// </list>
/// </summary>
[CreateAssetMenu(menuName = "ThinkTankArcade/Enemy Profile", fileName = "EnemyProfile_New")]
public class EnemyProfile : ScriptableObject
{
    [Header("Visual")]
    [Tooltip("Prefab instantiated under Enemy_Avatar when this profile is loaded.")]
    public GameObject enemyPrefab;

    [Header("Core Stats")]
    [Tooltip("Maximum (and starting) HP for this enemy. Initialises the Enemy_HP_Bar slider.")]
    public int maxHP = 100;

    [Tooltip("Base damage this enemy deals on a DirectDamage turn, or the damage component of other actions.")]
    public int attackPower = 10;

    [Header("Curse")]
    [Tooltip(
        "Probability (0–1) that a CurseSpawnArea action succeeds and marks the next " +
        "dock block as Cursed. Has no effect for other action types.\n" +
        "Example: Wraith = 0.40, Slime = 0.05.")]
    [Range(0f, 1f)]
    public float curseChance = 0.10f;

    [Header("Action Preference")]
    [Tooltip("Which action this enemy performs when it is its turn to attack.")]
    public EnemyActionType actionType = EnemyActionType.DirectDamage;

    [Header("Flavour")]
    [Tooltip("Display name shown in the HUD (optional).")]
    public string enemyName = "Unknown Enemy";

    [Tooltip("Short description shown in a battle intro card (optional).")]
    [TextArea(2, 4)]
    public string description;
}
