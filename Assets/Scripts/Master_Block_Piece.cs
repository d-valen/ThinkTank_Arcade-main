using UnityEngine;

public class Master_Block_Piece : MonoBehaviour
{
	[SerializeField] private GameObject coinVisual;

	public bool hasCoin { get; private set; }

	private void Awake()
	{
		if (coinVisual != null)
			coinVisual.SetActive(hasCoin);
	}

	public void SetCoin(bool active)
	{
		hasCoin = active;
		if (coinVisual != null)
			coinVisual.SetActive(active);
	}
}