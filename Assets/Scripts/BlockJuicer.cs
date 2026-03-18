using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Adds subtle idle animation and a flash effect to a block.
/// Attach this to the root GameObject of a block prefab.
/// </summary>
public class BlockJuicer : MonoBehaviour
{
    [Header("Pulse Settings")]
    [Tooltip("Speed multiplier for the idle pulse animation.")]
    [SerializeField] private float pulseSpeed = 2f;

    [Tooltip("Maximum scale variation below the base scale (e.g., 0.05 = 95% to 100%).")] 
    [Range(0f, 0.5f)]
    [SerializeField] private float pulseAmount = 0.05f;

    [Header("Flash Settings")]
    [Tooltip("Duration of the flash back to the original color.")]
    [SerializeField] private float flashDuration = 0.2f;

    private Vector3 baseScale;
    private Coroutine flashCoroutine;
    private bool pulseEnabled = true;

    private void Awake()
    {
        baseScale = transform.localScale;
    }

    /// <summary>
    /// Re-captures the current transform scale as the pulse baseline.
    /// Use this after runtime builders (like procedural God Pieces) set
    /// a final local scale post-instantiation.
    /// </summary>
    public void CaptureCurrentScaleAsBase()
    {
        baseScale = transform.localScale;
    }

    private void Update()
    {
        if (!pulseEnabled)
            return;

        // Gently pulse between (1 - pulseAmount) and 1.0 using a sine wave
        if (pulseAmount > 0f && pulseSpeed > 0f)
        {
            float t = Mathf.Sin(Time.time * pulseSpeed);
            float normalized = (t + 1f) * 0.5f; // 0..1
            float scaleFactor = Mathf.Lerp(1f - pulseAmount, 1f, normalized);
            transform.localScale = baseScale * scaleFactor;
        }
        else
        {
            transform.localScale = baseScale;
        }
    }

    /// <summary>
    /// Locks this block in place by disabling the idle pulse and forcing
    /// its local scale to 100% (Vector3.one). Call this when a piece is
    /// permanently placed on the grid so it no longer animates its scale.
    /// </summary>
    public void LockInPlace()
    {
        pulseEnabled = false;
        transform.localScale = Vector3.one;
        enabled = false; // Disable Update() entirely — no sine math for a placed block
    }

    /// <summary>
    /// Temporarily flashes all child Image colors to white, then smoothly
    /// fades them back to their original colors over the configured duration.
    /// </summary>
    public void FlashWhite()
    {
        if (!isActiveAndEnabled)
            return;

        if (flashCoroutine != null)
        {
            StopCoroutine(flashCoroutine);
        }
        flashCoroutine = StartCoroutine(FlashRoutine());
    }

    private IEnumerator FlashRoutine()
    {
        Image[] images = GetComponentsInChildren<Image>(includeInactive: true);
        if (images == null || images.Length == 0)
            yield break;

        // Capture original colors
        Color[] originalColors = new Color[images.Length];
        for (int i = 0; i < images.Length; i++)
        {
            originalColors[i] = images[i].color;
            images[i].color = Color.white;
        }

        float elapsed = 0f;
        while (elapsed < flashDuration)
        {
            float t = elapsed / flashDuration;
            for (int i = 0; i < images.Length; i++)
            {
                if (images[i] != null)
                {
                    images[i].color = Color.Lerp(Color.white, originalColors[i], t);
                }
            }

            elapsed += Time.deltaTime;
            yield return null;
        }

        // Ensure final colors are exactly restored
        for (int i = 0; i < images.Length; i++)
        {
            if (images[i] != null)
            {
                images[i].color = originalColors[i];
            }
        }

        flashCoroutine = null;
    }
}
