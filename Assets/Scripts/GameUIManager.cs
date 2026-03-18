using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Owns all UI rendering for the Malicious Block mini-game.
///
/// Follows the Module 15 event-driven pattern:
///   • Subscribes to static GameEvents in OnEnable.
///   • Unsubscribes in OnDisable so the object can be safely disabled/re-enabled.
///   • Reads initial state from GameManager.Instance in Start so the UI is
///     always correct even when the scene first loads.
///
/// GameManager never touches UI directly; it only broadcasts data events.
/// </summary>
public class GameUIManager : MonoBehaviour
{
    // =========================================================
    // Inspector fields
    // =========================================================

    [Header("Score UI")]
    [SerializeField] private TMP_Text scoreText;
    [SerializeField] private TMP_Text highScoreText;

    [Header("Warning UI")]
    [SerializeField] private TMP_Text ddosWarningText;

    [Header("Panels")]
    [SerializeField] private GameObject gameOverPanel;

    [Header("Bars")]
    [Tooltip("Parent RectTransform of the threat bar — shaken during critical panic.")]
    [SerializeField] private RectTransform threatBarContainer;

    // =========================================================
    // Private state
    // =========================================================

    // DDoS warning widget
    private CanvasGroup _ddosWarningCanvasGroup;
    private Vector3     _ddosWarningBaseLocalPos;

    // DOTween handles – kept so running tweens can be killed before starting new ones
    private Tween _ddosShakeTween;
    private Tween _ddosFadeTween;
    private Tween _threatBarShakeTween;  // container shake during critical panic

    // Rest position of threatBarContainer — used to snap it back after shake
    private Vector2 _threatBarContainerRestPos;

    // Local mirrors of GameManager state needed for interaction logic
    private bool _isThreatCriticalPanicActive;
    private int  _currentDdosTurns;

    // =========================================================
    // Unity lifecycle
    // =========================================================

    private void OnEnable()
    {
        GameEvents.OnScoreUpdated      += HandleScoreUpdated;
        GameEvents.OnHighScoreUpdated  += HandleHighScoreUpdated;
        GameEvents.OnThreatUpdated     += HandleThreatUpdated;
        GameEvents.OnThreatCritical    += HandleThreatCritical;
        GameEvents.OnDdosStateChanged  += HandleDdosStateChanged;
        GameEvents.OnMagicUpdated      += HandleMagicUpdated;
        GameEvents.OnGameOver          += HandleGameOver;
    }

    private void OnDisable()
    {
        GameEvents.OnScoreUpdated      -= HandleScoreUpdated;
        GameEvents.OnHighScoreUpdated  -= HandleHighScoreUpdated;
        GameEvents.OnThreatUpdated     -= HandleThreatUpdated;
        GameEvents.OnThreatCritical    -= HandleThreatCritical;
        GameEvents.OnDdosStateChanged  -= HandleDdosStateChanged;
        GameEvents.OnMagicUpdated      -= HandleMagicUpdated;
        GameEvents.OnGameOver          -= HandleGameOver;

        // Kill threat-bar tweens to prevent stale callbacks after disable.
        _threatBarShakeTween?.Kill();
    }

    private void Start()
    {
        // ----- initial panel state -----
        if (gameOverPanel != null)
            gameOverPanel.SetActive(false);

        // ----- cache threat bar container rest position -----
        if (threatBarContainer != null)
            _threatBarContainerRestPos = threatBarContainer.anchoredPosition;

        // ----- DDoS warning text: cache CanvasGroup + rest position -----
        if (ddosWarningText != null)
        {
            _ddosWarningCanvasGroup = ddosWarningText.GetComponent<CanvasGroup>();
            if (_ddosWarningCanvasGroup == null)
                _ddosWarningCanvasGroup = ddosWarningText.gameObject.AddComponent<CanvasGroup>();

            _ddosWarningBaseLocalPos        = ddosWarningText.transform.localPosition;
            _ddosWarningCanvasGroup.alpha   = 1f;
            ddosWarningText.gameObject.SetActive(false);
        }

        // ----- sync initial values from GameManager so the UI is never blank -----
        if (GameManager.Instance != null)
        {
            HandleScoreUpdated(GameManager.Instance.Score);
            HandleHighScoreUpdated(GameManager.Instance.HighScore);
            int initialMagic = Mathf.RoundToInt(
                Mathf.Clamp01(GameManager.Instance.currentRAM / Mathf.Max(1f, GameManager.Instance.maxRAM)) * 100f);
            HandleMagicUpdated(initialMagic);
        }
    }

    // =========================================================
    // Event handlers
    // =========================================================

    /// <summary>Updates the score label.</summary>
    private void HandleScoreUpdated(int newScore)
    {
        if (scoreText != null)
            scoreText.text = newScore.ToString();
    }

    /// <summary>Updates the high score label.</summary>
    private void HandleHighScoreUpdated(int newHighScore)
    {
        if (highScoreText != null)
            highScoreText.text = $"BEST: {newHighScore}";
    }

    /// <summary>
    /// Receives integer magic/RAM value (0–100). Wire to new UI as needed.
    /// </summary>
    private void HandleMagicUpdated(int magicValue)
    {
        // Bars removed — broadcast value is available here for any new UI components.
    }

    /// <summary>
    /// Receives integer threat value (0–100). Wire to new UI as needed.
    /// </summary>
    private void HandleThreatUpdated(int threatValue)
    {
        // Bars removed — broadcast value is available here for any new UI components.
    }

    /// <summary>
    /// Starts or stops the threat critical panic effect on the warning banner and bar.
    /// GameManager guarantees this is only ever true when DDoS is also inactive.
    /// </summary>
    private void HandleThreatCritical(bool isCritical)
    {
        if (isCritical)
            StartThreatCriticalPanic();
        else
            StopThreatCriticalPanic();
    }

    /// <summary>
    /// Mirrors the DDoS freeze state. Shows / hides the SYSTEM OVERRIDE banner,
    /// tints the threat bar cyan while frozen, and suppresses the threat panic effect.
    /// </summary>
    private void HandleDdosStateChanged(int turnsRemaining)
    {
        _currentDdosTurns = turnsRemaining;
        bool isFrozen = turnsRemaining > 0;

        if (ddosWarningText != null)
        {
            // Keep the warning visible if either DDoS or threat panic is active
            ddosWarningText.gameObject.SetActive(isFrozen || _isThreatCriticalPanicActive);

            if (isFrozen)
            {
                ddosWarningText.text = $"SYSTEM OVERRIDE: {turnsRemaining} TURNS";

                // DDoS override takes visual precedence – kill panic effects.
                StopThreatCriticalPanic();
            }
        }
    }

    /// <summary>
    /// Shows the game over panel. Called once when the game ends.
    /// </summary>
    private void HandleGameOver()
    {
        if (gameOverPanel != null)
            gameOverPanel.SetActive(true);
        else
            Debug.LogError("[GameUIManager] gameOverPanel is not assigned. Did you forget to wire it in the Inspector?");
    }

    // =========================================================
    // Threat bar helpers
    // =========================================================

    // AnimateThreatBarFill removed — threatBarFill Image no longer exists.

    // =========================================================
    // Threat panic effect helpers
    // =========================================================

    private void StartThreatCriticalPanic()
    {
        _isThreatCriticalPanicActive = true;

        // Shake the bar's container RectTransform for a system-panic feel.
        if (threatBarContainer != null &&
            (_threatBarShakeTween == null || !_threatBarShakeTween.IsActive()))
        {
            _threatBarShakeTween = threatBarContainer
                .DOShakeAnchorPos(0.5f, strength: 6f, vibrato: 15, randomness: 45f)
                .SetLoops(-1, LoopType.Restart);
        }

        if (ddosWarningText != null)
        {
            ddosWarningText.gameObject.SetActive(true);

            // Don't overwrite a DDoS message that may already be showing
            if (string.IsNullOrEmpty(ddosWarningText.text))
                ddosWarningText.text = "THREAT OVERLOAD";

            // Ensure CanvasGroup is available
            if (_ddosWarningCanvasGroup == null)
            {
                _ddosWarningCanvasGroup = ddosWarningText.GetComponent<CanvasGroup>()
                    ?? ddosWarningText.gameObject.AddComponent<CanvasGroup>();
            }

            // Kill stale animation tweens before (re)starting
            if (_ddosShakeTween != null && _ddosShakeTween.IsActive()) _ddosShakeTween.Kill();
            if (_ddosFadeTween  != null && _ddosFadeTween.IsActive())  _ddosFadeTween.Kill();

            ddosWarningText.transform.localPosition = _ddosWarningBaseLocalPos;
            _ddosWarningCanvasGroup.alpha = 1f;

            _ddosShakeTween = ddosWarningText.transform
                .DOShakePosition(0.1f, 2f)
                .SetLoops(-1, LoopType.Restart);

            _ddosFadeTween = _ddosWarningCanvasGroup
                .DOFade(0.2f, 0.1f)
                .SetLoops(-1, LoopType.Yoyo);
        }
    }

    private void StopThreatCriticalPanic()
    {
        _isThreatCriticalPanicActive = false;

        // Kill the container shake and snap back to rest position.
        if (_threatBarShakeTween != null && _threatBarShakeTween.IsActive())
        {
            _threatBarShakeTween.Kill();
            _threatBarShakeTween = null;
        }
        if (threatBarContainer != null)
            threatBarContainer.anchoredPosition = _threatBarContainerRestPos;

        // Kill warning text animations
        if (_ddosShakeTween != null && _ddosShakeTween.IsActive()) _ddosShakeTween.Kill();
        if (_ddosFadeTween  != null && _ddosFadeTween.IsActive())  _ddosFadeTween.Kill();
        _ddosShakeTween = null;
        _ddosFadeTween  = null;

        if (ddosWarningText != null)
        {
            // Reset widget to its rest state
            ddosWarningText.transform.localPosition = _ddosWarningBaseLocalPos;
            if (_ddosWarningCanvasGroup != null)
                _ddosWarningCanvasGroup.alpha = 1f;

            // Only hide the banner when DDoS is also inactive
            if (_currentDdosTurns == 0)
                ddosWarningText.gameObject.SetActive(false);
        }
    }
}
