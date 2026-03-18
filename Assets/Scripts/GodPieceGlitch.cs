using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Volatile Matrix-style glitch effect for procedural God Pieces.
/// Attach to the God Piece parent (RectTransform containing child UI Images).
/// </summary>
[RequireComponent(typeof(RectTransform))]
public class GodPieceGlitch : MonoBehaviour
{
    [Header("Color Cycle")]
    [SerializeField] private float colorFlashDuration = 0.08f;

    [Header("Alpha Flicker")]
    [SerializeField] private float flickerDipAlpha = 0.4f;
    [SerializeField] private float flickerDuration = 0.04f;
    [SerializeField, Range(0f, 1f)] private float flickerChancePerStep = 0.65f;

    [Header("Parent Jitter")]
    [SerializeField] private Vector2 jitterStrength = new Vector2(1.5f, 1.5f);
    [SerializeField] private float jitterSegmentDuration = 0.25f;
    [SerializeField] private int jitterVibrato = 16;

    private readonly List<Image> _childImages = new List<Image>();
    private readonly List<Color> _originalColors = new List<Color>();
    private readonly List<Tween> _trackedTweens = new List<Tween>();

    private RectTransform _rectTransform;
    private Vector2 _baseAnchoredPos;
    private bool _started;

    private static readonly Color NeonGreen = new Color(0f, 1f, 0f, 1f);   // #00FF00
    private static readonly Color BrightCyan = new Color(0f, 1f, 1f, 1f);   // #00FFFF

    private void Start()
    {
        _rectTransform = GetComponent<RectTransform>();
        _baseAnchoredPos = _rectTransform.anchoredPosition;

        GatherChildImages();
        StartGlitchLoop();
        _started = true;
    }

    private void OnEnable()
    {
        if (!_started)
            return;

        GatherChildImages();
        StartGlitchLoop();
    }

    private void OnDisable()
    {
        KillAllTweens(resetVisuals: true);
    }

    private void OnDestroy()
    {
        KillAllTweens(resetVisuals: true);
    }

    private void GatherChildImages()
    {
        _childImages.Clear();
        _originalColors.Clear();

        Image[] images = GetComponentsInChildren<Image>(includeInactive: true);
        if (images == null || images.Length == 0)
            return;

        for (int i = 0; i < images.Length; i++)
        {
            Image img = images[i];
            if (img == null)
                continue;

            // Child images only (skip root image if present).
            if (img.transform == transform)
                continue;

            _childImages.Add(img);
            _originalColors.Add(img.color);
        }
    }

    private void StartGlitchLoop()
    {
        KillAllTweens(resetVisuals: false);

        for (int i = 0; i < _childImages.Count; i++)
        {
            Image img = _childImages[i];
            if (img == null)
                continue;

            img.DOKill();

            Sequence colorCycle = DOTween.Sequence();
            colorCycle.Append(img.DOColor(NeonGreen, colorFlashDuration));
            colorCycle.Append(img.DOColor(BrightCyan, colorFlashDuration));
            colorCycle.SetLoops(-1, LoopType.Yoyo);
            colorCycle.SetTarget(this);
            colorCycle.OnStepComplete(() =>
            {
                if (img == null)
                    return;

                if (Random.value <= flickerChancePerStep)
                {
                    Tween flicker = img
                        .DOFade(flickerDipAlpha, flickerDuration)
                        .SetLoops(2, LoopType.Yoyo)
                        .SetEase(Ease.Linear)
                        .SetTarget(this);

                    _trackedTweens.Add(flicker);
                }
            });

            _trackedTweens.Add(colorCycle);
        }

        _rectTransform.DOKill();
        Tween jitter = _rectTransform
            .DOShakeAnchorPos(jitterSegmentDuration, jitterStrength, jitterVibrato, 90f, false, true)
            .SetLoops(-1, LoopType.Restart)
            .SetEase(Ease.Linear)
            .SetTarget(this);

        _trackedTweens.Add(jitter);
    }

    private void KillAllTweens(bool resetVisuals)
    {
        for (int i = 0; i < _trackedTweens.Count; i++)
        {
            Tween t = _trackedTweens[i];
            if (t != null && t.IsActive())
                t.Kill();
        }
        _trackedTweens.Clear();

        if (_rectTransform != null)
            _rectTransform.DOKill();

        for (int i = 0; i < _childImages.Count; i++)
        {
            Image img = _childImages[i];
            if (img == null)
                continue;

            img.DOKill();

            if (resetVisuals)
            {
                if (i < _originalColors.Count)
                    img.color = _originalColors[i];
                else
                    img.color = Color.white;
            }
        }

        if (resetVisuals && _rectTransform != null)
            _rectTransform.anchoredPosition = _baseAnchoredPos;
    }
}
