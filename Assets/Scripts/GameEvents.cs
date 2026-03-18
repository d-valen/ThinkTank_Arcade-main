using System;
using UnityEngine;

/// <summary>
/// Centralized static event bus for core game-loop events.
/// </summary>
public static class GameEvents
{
    // --- existing events ---
    public static Action<int>   OnLinesCleared;
    public static Action<int>   OnThreatUpdated;
    public static Action<string> OnHackerSkillUsed;
    public static Action        OnGameOver;
    public static Action<int, int> OnComboUpdated;

    /// <summary>Fired when the combo timer expires and the multiplier resets to x1.</summary>
    public static Action           OnComboReset;

    public static Action        OnPieceSnapped;

    // --- UI decoupling events (Module 15 event-driven pattern) ---

    /// <summary>Fired whenever the player's score changes. Payload: new score value.</summary>
    public static Action<int>   OnScoreUpdated;

    /// <summary>Fired whenever the high score changes. Payload: new high score value.</summary>
    public static Action<int>   OnHighScoreUpdated;

    /// <summary>
    /// Fired when the threat/panic state crosses the 80 % threshold.
    /// Payload: true = critical panic started, false = panic resolved.
    /// </summary>
    public static Action<bool>  OnThreatCritical;

    /// <summary>
    /// Fired when the DDoS freeze state changes.
    /// Payload: turns remaining (0 = freeze expired / not active).
    /// </summary>
    public static Action<int>   OnDdosStateChanged;

    /// <summary>Fired whenever magic/RAM changes. Payload: integer 0–100.</summary>
    public static Action<int>   OnMagicUpdated;

    /// <summary>
    /// Fired when the RAM bar fills a tier and a new Power-Up (payload) block is generated.
    /// </summary>
    public static Action OnPayloadGenerated;

    /// <summary>
    /// Fired when the player successfully purchases a payload tier upgrade.
    /// </summary>
    public static Action OnUpgradePurchased;

    /// <summary>Fired whenever the game state changes. Payload: the new GameState.</summary>
    public static Action<GameState> OnStateChanged;

    /// <summary>
    /// Fired the moment a block is successfully committed to the grid.
    /// Invoked by GameManager.OnBlockPlaced after all guard checks pass,
    /// before scoring or game-over evaluation. No payload — listeners that
    /// need the line-clear count should subscribe to OnLinesCleared instead.
    /// </summary>
    public static Action OnBlockPlaced;

    /// <summary>
    /// Fired (alongside OnBlockPlaced) when the block being placed is in the
    /// <see cref="BlockState.Empowered"/> state. BattleManager listens to this
    /// to apply double damage on the next OnLinesCleared call.
    /// </summary>
    public static Action OnEmpoweredBlockPlaced;

    /// <summary>
    /// Fired when a block placement hits a charged cell and triggers a
    /// chain-reaction 3×3 explosion. Payload: grid coordinate of the detonated cell.
    /// </summary>
    public static Action<Vector2Int> OnChargedCellTriggered;

    /// <summary>
    /// Fired when the entire grid is completely empty after a line clear
    /// ("Perfect Clear" / System Reboot). Triggers a large score bonus
    /// and instantly fills the RAM bar.
    /// </summary>
    public static Action OnSystemReboot;

    // --- Manual Attack mode ---

    /// <summary>
    /// Fired when GridManager detects full lines but defers clearing them
    /// because <see cref="GameManager.isManualMode"/> is true.
    /// Payload: total number of pending lines ready to execute.
    /// Subscribe in UI to enable/disable an "Attack!" button.
    /// </summary>
    public static Action<int> OnPendingLinesReady;

    /// <summary>
    /// Fired when no spawn area blocks can fit on the grid.
    /// In Manual Attack mode this triggers a forced attack or penalty strike.
    /// </summary>
    public static Action OnGridSaturated;

    // --- Enemy action signals ---

    /// <summary>
    /// Fired by BattleManager when the enemy uses CurseSpawnArea and the
    /// curse roll succeeds. BlockSpawner listens and marks the next dock
    /// block as <see cref="BlockState.Cursed"/>.
    /// </summary>
    public static Action OnEnemyCurseSpawn;

    /// <summary>
    /// Fired by BattleManager when the enemy uses LockGridCell.
    /// GridManager listens and temporarily locks a random board cell.
    /// </summary>
    public static Action OnEnemyLockCell;

    /// <summary>
    /// Fired by BattleManager for the Bookworm Freeze Tile hazard.
    /// Targets a staged block and locks it until a line clears.
    /// </summary>
    public static Action OnEnemyFreezeTile;

    /// <summary>
    /// Fired by BattleManager for the Bookworm Infect Spawn hazard.
    /// Next block will be a Dud.
    /// </summary>
    public static Action OnEnemyInfectSpawn;

    /// <summary>
    /// Fired when cursed block pieces are destroyed during a line clear.
    /// Payload: the number of cursed pieces destroyed.
    /// </summary>
    public static Action<int> OnCursedBlockCleared;

    // --- Boss progression ---

    /// <summary>
    /// Fired by BattleManager when an enemy's HP reaches 0.
    /// </summary>
    public static Action OnEnemyDefeated;

    /// <summary>
    /// Fired by BossEncounterManager when all bosses in a chapter are defeated.
    /// </summary>
    public static Action OnChapterCleared;
}
