using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;

/// <summary>
/// Corrupted-block visual controller.
/// Applies a continuous tiny anchor shake and a purple ghosting pulse so
/// violet pieces feel unstable and glitched inside the system.
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class CorruptedGlitch : MonoBehaviour
{
    [Header("Shake")]
    [Tooltip("Duration of each tiny anchor shake burst.")]
    [SerializeField] private float shakeDuration = 0.1f;

    [Tooltip("Strength of shake in anchored units.")]
    [SerializeField] private float shakeStrength = 5f;

    [Tooltip("Vibrato count of the shake.")]
    [SerializeField] private int shakeVibrato = 90;

    [Header("Ghosting")]
    [Tooltip("How fast the color shifts between deep violet and neon purple.")]
    [SerializeField] private float colorPulseDuration = 0.2f;

    [SerializeField] private Color deepViolet = new Color(0.35f, 0.00f, 0.55f, 1f);
    [SerializeField] private Color neonPurple = new Color(0.90f, 0.20f, 1.00f, 1f);

    // Own components — set up once in Awake.
    private RectTransform selfRect;
    private Image selfImage;

    private Tween shakeTween;
    private Tween colorTween;

    private void Awake()
    {
        selfRect  = GetComponent<RectTransform>();
        selfImage = GetComponent<Image>();
    }

    private void OnEnable()
    {
        StartGlitchTweens();
    }

    private void OnDisable()
    {
        StopGlitchTweens();
    }

    // ------------------------------------------------------------------ //
    //  Public API
    // ------------------------------------------------------------------ //

    /// <summary>
    /// Called by GridManager after the piece is reparented into a cell.
    /// Re-starts the glitch tweens so the shake origin is the now-locked
    /// anchored position inside the grid cell.
    /// </summary>
    public void OnPlacedOnGrid()
    {
        StartGlitchTweens();
    }

    private void StartGlitchTweens()
    {
        StopGlitchTweens();

        if (selfRect != null)
        {
            shakeTween = selfRect
                .DOShakeAnchorPos(shakeDuration, shakeStrength, shakeVibrato)
                .SetLoops(-1, LoopType.Restart);
        }

        if (selfImage != null)
        {
            float alpha = selfImage.color.a;
            Color fromColor = deepViolet;
            Color toColor = neonPurple;
            fromColor.a = alpha;
            toColor.a = alpha;

            selfImage.color = fromColor;
            colorTween = selfImage
                .DOColor(toColor, colorPulseDuration)
                .SetLoops(-1, LoopType.Yoyo)
                .SetEase(Ease.Linear);
        }
    }

    private void StopGlitchTweens()
    {
        if (shakeTween != null && shakeTween.IsActive())
            shakeTween.Kill();

        if (colorTween != null && colorTween.IsActive())
            colorTween.Kill();

        shakeTween = null;
        colorTween = null;
    }
}
