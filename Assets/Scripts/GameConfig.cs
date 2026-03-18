using UnityEngine;

/// <summary>
/// ScriptableObject that centralises all tunable balancing constants for
/// the Malicious Block mini-game. Create an asset via:
///   Assets ▸ Create ▸ MaliciousBlock ▸ Game Config
/// then assign it to the GameManager in the Inspector.
/// </summary>
[CreateAssetMenu(fileName = "GameConfig", menuName = "MaliciousBlock/Game Config", order = 0)]
public class GameConfig : ScriptableObject
{
    [Header("Grid")]
    [Tooltip("Width (x) and height (y) of the play grid in cells.")]
    public Vector2Int gridSize = new Vector2Int(8, 8);

    [Header("Piece Spawning")]
    [Tooltip("0–1 probability that any spawned piece will be a corrupted variant.")]
    [Range(0f, 1f)]
    public float corruptedSpawnChance = 0.15f;

    [Header("Threat System")]
    [Tooltip("Board fullness ratio (0–1) at which the critical-threat panic effect activates.")]
    [Range(0f, 1f)]
    public float criticalThreatThreshold = 0.8f;

    [Header("DDoS Attack")]
    [Tooltip("Number of turns the board remains frozen after a DDoS attack lands.")]
    [Min(1)]
    public int ddosFreezeDuration = 3;
}
