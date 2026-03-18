using TMPro;
using UnityEngine;

[RequireComponent(typeof(TextMeshProUGUI))]
public class NeonPulse : MonoBehaviour
{
	public float pulseSpeed = 2f;
	public float minAlpha = 0.2f;

	private TextMeshProUGUI textMesh;
	private Color baseColor;

	private void Awake()
	{
		textMesh = GetComponent<TextMeshProUGUI>();
		baseColor = textMesh.color;
	}

	private void Update()
	{
		if (textMesh == null)
			return;

		float clampedMinAlpha = Mathf.Clamp01(minAlpha);
		float alpha = Mathf.PingPong(Time.unscaledTime * pulseSpeed, 1f - clampedMinAlpha) + clampedMinAlpha;

		Color nextColor = baseColor;
		nextColor.a = alpha;
		textMesh.color = nextColor;
	}
}
