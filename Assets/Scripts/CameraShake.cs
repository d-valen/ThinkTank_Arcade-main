using System.Collections;
using UnityEngine;

/// <summary>
/// Simple screen shake utility. Attach this to the camera you want
/// to shake and call CameraShake.Instance.Shake(duration, magnitude).
/// </summary>
public class CameraShake : MonoBehaviour
{
	public static CameraShake Instance { get; private set; }

	[Header("UI Target")]
	[Tooltip("UI RectTransform to shake (e.g., the root Canvas or a top-level panel).")]
	public RectTransform uiToShake;

	private Coroutine currentShake;
	private Vector3 originalPosition;

	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}

		Instance = this;

		// Cache the starting position once so repeated shakes never
		// accumulate drift away from the original camera/UI location.
		originalPosition = transform.localPosition;
	}

	/// <summary>
	/// Starts a shake for the given duration and magnitude. If a shake
	/// is already running it will be replaced by the new one.
	/// </summary>
	public Coroutine Shake(float duration, float magnitude)
	{
		if (!isActiveAndEnabled || duration <= 0f || magnitude <= 0f)
			return null;

		if (uiToShake == null)
			return null;

		if (currentShake != null)
		{
			StopCoroutine(currentShake);
		}

		currentShake = StartCoroutine(ShakeRoutine(duration, magnitude));
		return currentShake;
	}

	private IEnumerator ShakeRoutine(float duration, float magnitude)
	{
		// Always start from the true original position so that even if a
		// previous shake was interrupted, we never accumulate offset.
		transform.localPosition = originalPosition;
		Vector2 basePos = uiToShake != null ? uiToShake.anchoredPosition : Vector2.zero;
		float elapsed = 0f;

		while (elapsed < duration)
		{
			// Random.insideUnitCircle gives a small 2D jitter around the
			// original anchored position for a chunky, impactful UI shake.
			Vector2 offset = Random.insideUnitCircle * magnitude;
			if (uiToShake != null)
			{
				uiToShake.anchoredPosition = basePos + offset;
			}

			elapsed += Time.deltaTime;
			yield return null;
		}

		// Explicitly snap both the camera transform and the shaken UI back
		// to their original, cached positions to prevent long-term drift.
		transform.localPosition = originalPosition;
		if (uiToShake != null)
		{
			uiToShake.anchoredPosition = basePos;
		}
		currentShake = null;
	}
}
