using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// UI listener for combo events. Owns floating combo text and mega-clear glitch punch.
/// </summary>
public class ComboUIEffects : MonoBehaviour
{
    [Header("Floating Text")]
    [SerializeField] private GameObject floatingTextPrefab;
    [SerializeField] private RectTransform comboSpawnAnchor;

    [Header("Mega Clear Glitch")]
    [SerializeField] private Volume glitchVolume;

    // Cached once in Awake to avoid per-event scene graph traversal
    private Canvas        _rootCanvas;
    private RectTransform _canvasRT;

    private void Awake()
    {
        GameObject canvasGO = GameObject.Find("Canvas");
        if (canvasGO != null)
        {
            _rootCanvas = canvasGO.GetComponent<Canvas>();
            _canvasRT   = canvasGO.GetComponent<RectTransform>();
        }
    }

    private void OnEnable()
    {
        GameEvents.OnComboUpdated += HandleComboUpdated;
        GameEvents.OnComboReset   += HandleComboReset;
    }

    private void OnDisable()
    {
        GameEvents.OnComboUpdated -= HandleComboUpdated;
        GameEvents.OnComboReset   -= HandleComboReset;
    }

    private void HandleComboUpdated(int linesCleared, int currentMultiplier)
    {
        SpawnFloatingText(linesCleared, currentMultiplier);

        if (linesCleared >= 3)
        {
            TriggerMegaClearGlitch();
        }
    }

    private void HandleComboReset()
    {
        DOTween.Kill("combo_float");
    }

    private void SpawnFloatingText(int linesCleared, int currentMultiplier)
    {
        if (floatingTextPrefab == null || _canvasRT == null)
            return;

        GameObject spawnedText = Instantiate(floatingTextPrefab);
        spawnedText.transform.SetParent(_canvasRT.transform, false);
        spawnedText.transform.SetAsLastSibling();

        RectTransform textRT = spawnedText.GetComponent<RectTransform>();
        if (textRT == null)
            return;

        Vector3 worldSpawnPos = comboSpawnAnchor != null ? comboSpawnAnchor.position : _canvasRT.position;
        Camera uiCamera = null;
        if (_rootCanvas != null && _rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
        {
            uiCamera = _rootCanvas.worldCamera != null ? _rootCanvas.worldCamera : Camera.main;
        }

        Vector2 screenPoint = RectTransformUtility.WorldToScreenPoint(uiCamera, worldSpawnPos);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRT, screenPoint, uiCamera, out Vector2 localPoint);
        textRT.anchoredPosition = localPoint;

        Color textColor;
        string resolvedMessage;

        switch (linesCleared)
        {
            case 1:
                resolvedMessage = "GOOD!";
                textColor = Color.cyan;
                break;

            case 2:
                resolvedMessage = "GREAT!!";
                textColor = Color.yellow;
                break;

            case 3:
                resolvedMessage = "AMAZING!!!";
                textColor = new Color(1f, 0.5f, 0f, 1f);
                break;

            default:
                resolvedMessage = "UNSTOPPABLE!!!!";
                textColor = Color.magenta;
                break;
        }

        TextMeshProUGUI tmp = spawnedText.GetComponentInChildren<TextMeshProUGUI>(true);
        if (tmp != null)
        {
            tmp.text = $"{resolvedMessage} x{currentMultiplier}";
            tmp.color = textColor;
        }

        CanvasGroup canvasGroup = spawnedText.GetComponent<CanvasGroup>();
        if (canvasGroup == null)
            canvasGroup = spawnedText.AddComponent<CanvasGroup>();

        // Kick off with scale at zero so the pop is visible.
        textRT.localScale = Vector3.zero;
        canvasGroup.alpha  = 1f;

        Sequence popSeq = DOTween.Sequence();

        // 1. Pop the text up to full scale — OutBack gives a satisfying overshoot.
        popSeq.Append(textRT.DOScale(1.5f, 0.2f).SetEase(Ease.OutBack));

        // 2. Simultaneously drift the text upward — OutQuint eases off smoothly.
        popSeq.Join(textRT.DOAnchorPosY(textRT.anchoredPosition.y + 50f, 1f).SetEase(Ease.OutQuint));

        // 3. At 0.5 s begin fading out so it dissolves mid-drift.
        popSeq.Insert(0.5f, canvasGroup.DOFade(0f, 0.5f));

        // 4. Remove the object once the whole sequence has finished.
        popSeq.OnComplete(() => Destroy(spawnedText));
    }

    public void TriggerMegaClearGlitch()
    {
        if (glitchVolume == null)
            return;

        DOTween.Kill(glitchVolume);
        glitchVolume.weight = 0f;

        DOTween.To(() => glitchVolume.weight, x => glitchVolume.weight = x, 1f, 0.1f)
            .SetEase(Ease.OutExpo)
            .SetTarget(glitchVolume)
            .OnComplete(() =>
            {
                DOTween.To(() => glitchVolume.weight, x => glitchVolume.weight = x, 0f, 0.5f)
                    .SetEase(Ease.InOutSine)
                    .SetTarget(glitchVolume);
            });
    }
}
