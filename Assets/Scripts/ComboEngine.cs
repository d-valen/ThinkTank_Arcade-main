using UnityEngine;

/// <summary>
/// Combo state machine for score multipliers.
/// Listens to line-clear events and broadcasts combo updates for UI.
/// </summary>
public class ComboEngine : MonoBehaviour
{
    public int currentMultiplier = 1;
    public int maxCombo = 1;
    public float comboTimer;
    public float maxComboTime = 3.0f;

    [Tooltip("Hard cap on how high the multiplier can climb. Prevents runaway scoring.")]
    [SerializeField] private int maxMultiplierCap = 8;

    [Tooltip("Score per lines-cleared count. Index 0 unused. Index 1=single, 2=double, 3=triple, 4=quad.")]
    [SerializeField] private int[] lineScoreTable = { 0, 100, 300, 500, 800 };

    private void OnEnable()
    {
        GameEvents.OnLinesCleared += RegisterLineClear;
    }

    private void OnDisable()
    {
        GameEvents.OnLinesCleared -= RegisterLineClear;
    }

    private void Update()
    {
        Tick(Time.deltaTime);
    }

    /// <summary>
    /// Advances combo timing. If the timer expires, multiplier resets.
    /// </summary>
    public void Tick(float deltaTime)
    {
        if (currentMultiplier <= 1)
            return;

        comboTimer -= deltaTime;
        if (comboTimer <= 0f)
        {
            comboTimer = 0f;
            currentMultiplier = 1;
            GameEvents.OnComboReset?.Invoke();
        }
    }

    /// <summary>
    /// Registers a line-clear event and updates combo state.
    /// </summary>
    public void RegisterLineClear(int linesCleared)
    {
        if (linesCleared <= 0)
            return;

        comboTimer = maxComboTime;
        currentMultiplier = Mathf.Min(currentMultiplier + 1, maxMultiplierCap);

        if (currentMultiplier > maxCombo)
            maxCombo = currentMultiplier;

        GameEvents.OnComboUpdated?.Invoke(linesCleared, currentMultiplier);
    }

    /// <summary>
    /// Resets the highest combo counter (call this at the start of a combat encounter).
    /// </summary>
    public void ResetMaxCombo()
    {
        maxCombo = 1;
    }

    /// <summary>
    /// Calculates final score for a clear using current multiplier.
    /// Outputs the multiplier so UI can display it.
    /// </summary>
    public int CalculateScore(int linesCleared, out int multiplier)
    {
        multiplier = currentMultiplier;
        return GetBasePoints(linesCleared) * currentMultiplier;
    }

    private int GetBasePoints(int linesCleared)
    {
        if (lineScoreTable != null && linesCleared >= 0 && linesCleared < lineScoreTable.Length)
            return lineScoreTable[linesCleared];
        return 0;
    }
}
