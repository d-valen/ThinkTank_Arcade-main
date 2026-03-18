using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Spawns RAM siphon particles that fly into the RAM bar.
/// </summary>
public class DataSiphonVFX : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Tiny neon UI square prefab used as the data particle.")]
    [SerializeField] private GameObject particlePrefab;

    [Tooltip("RectTransform of the RAM bar fill (RamBar_Fil).")]
    [SerializeField] private RectTransform ramBarFill;

    [Tooltip("Root Canvas that hosts UI particles.")]
    [SerializeField] private Canvas rootCanvas;

    /// <summary>
    /// Spawns a single data particle at a screen position and animates it into the RAM bar.
    /// </summary>
    public void SpawnDataParticles(Vector2 startScreenPos)
    {
        if (particlePrefab == null || ramBarFill == null)
            return;

        if (rootCanvas == null)
            rootCanvas = GetComponentInParent<Canvas>();

        if (rootCanvas == null)
            return;

        GameObject particle = Instantiate(particlePrefab, rootCanvas.transform, false);
        RectTransform particleRT = particle.GetComponent<RectTransform>();
        if (particleRT == null)
        {
            Destroy(particle);
            return;
        }

        Camera uiCamera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay
            ? null
            : rootCanvas.worldCamera;

        RectTransform canvasRT = rootCanvas.transform as RectTransform;
        if (canvasRT == null)
        {
            Destroy(particle);
            return;
        }

        // Place particle at start screen position on the canvas plane.
        if (RectTransformUtility.ScreenPointToWorldPointInRectangle(canvasRT, startScreenPos, uiCamera, out Vector3 startWorld))
        {
            particleRT.position = startWorld;
        }

        // Random upward drift and slight scale-up.
        float driftX = Random.Range(-20f, 20f);
        float driftY = Random.Range(40f, 80f);
        Vector3 driftTarget = particleRT.position + new Vector3(driftX, driftY, 0f);

        // Target the screen position of the RAM bar fill.
        Vector2 ramBarScreen = RectTransformUtility.WorldToScreenPoint(uiCamera, ramBarFill.position);
        RectTransformUtility.ScreenPointToWorldPointInRectangle(canvasRT, ramBarScreen, uiCamera, out Vector3 ramBarWorld);

        Sequence s = DOTween.Sequence();
        s.Append(particleRT.DOMove(driftTarget, 0.3f).SetEase(Ease.OutCubic));
        s.Join(particleRT.DOScale(particleRT.localScale * 1.2f, 0.3f).SetEase(Ease.OutCubic));
        s.AppendInterval(0.1f);
        s.Append(particleRT.DOMove(ramBarWorld, 0.4f).SetEase(Ease.InBack));
        s.OnComplete(() =>
        {
            Destroy(particle);
            ramBarFill.DOPunchScale(new Vector3(0.2f, 0.2f, 0f), 0.2f, 8, 1);
        });
    }
}
