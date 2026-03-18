using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Manages payload inventory slots in the UI dock and spawns new payloads
/// whenever the RAM system generates them.
/// </summary>
public class PayloadDockManager : MonoBehaviour
{
	[Header("Dock Slots")]
	[SerializeField] private List<RectTransform> dockSlots = new List<RectTransform>();

	[Header("Payload Prefabs")]
	[SerializeField] private GameObject nukePayloadPrefab;
	[SerializeField] private GameObject ddosPayloadPrefab;
	[SerializeField] private GameObject quantumPayloadPrefab;

	private readonly List<GameObject> payloadsInSlots = new List<GameObject>();

	private void Awake()
	{
		EnsureSlotTrackingSize();
	}

	private void OnEnable()
	{
		GameEvents.OnPayloadGenerated += HandlePayloadGenerated;
	}

	private void OnDisable()
	{
		GameEvents.OnPayloadGenerated -= HandlePayloadGenerated;
	}

	private void Start()
	{
		ConfigureSlotsFromUpgradeLevel();
	}

	public void OnPayloadUsed(GameObject payloadObj)
	{
		if (payloadObj == null)
			return;

		for (int i = 0; i < payloadsInSlots.Count; i++)
		{
			if (payloadsInSlots[i] == payloadObj)
			{
				payloadsInSlots[i] = null;
				break;
			}
		}

		Destroy(payloadObj);

		if (GameManager.Instance != null)
		{
			GameManager.Instance.ReduceRam(100f);
		}
	}

	private void HandlePayloadGenerated()
	{
		EnsureSlotTrackingSize();

		int slotIndex = GetNextAvailableActiveSlotIndex();
		if (slotIndex < 0)
			return;

		GameObject prefab = GetRandomPayloadPrefab();
		if (prefab == null)
			return;

		RectTransform slot = dockSlots[slotIndex];
		if (slot == null)
			return;

		GameObject payloadInstance = Instantiate(prefab, slot, false);
		payloadsInSlots[slotIndex] = payloadInstance;

		RectTransform payloadRect = payloadInstance.GetComponent<RectTransform>();
		if (payloadRect != null)
		{
			payloadRect.anchorMin = new Vector2(0.5f, 0.5f);
			payloadRect.anchorMax = new Vector2(0.5f, 0.5f);
			payloadRect.pivot = new Vector2(0.5f, 0.5f);
			payloadRect.anchoredPosition = Vector2.zero;
			payloadRect.localScale = Vector3.one;
		}
	}

	private void ConfigureSlotsFromUpgradeLevel()
	{
		EnsureSlotTrackingSize();

		int level = CurrencyManager.Instance != null
			? Mathf.Clamp(CurrencyManager.Instance.payloadUpgradeLevel, 1, 3)
			: 1;

		for (int i = 0; i < dockSlots.Count; i++)
		{
			RectTransform slot = dockSlots[i];
			if (slot == null)
				continue;

			bool shouldBeActive = i < level;
			slot.gameObject.SetActive(shouldBeActive);

			if (!shouldBeActive)
			{
				if (payloadsInSlots[i] != null)
				{
					Destroy(payloadsInSlots[i]);
					payloadsInSlots[i] = null;
				}
				else if (slot.childCount > 0)
				{
					for (int c = slot.childCount - 1; c >= 0; c--)
					{
						Destroy(slot.GetChild(c).gameObject);
					}
				}
			}
		}
	}

	private void EnsureSlotTrackingSize()
	{
		while (payloadsInSlots.Count < dockSlots.Count)
			payloadsInSlots.Add(null);

		while (payloadsInSlots.Count > dockSlots.Count)
			payloadsInSlots.RemoveAt(payloadsInSlots.Count - 1);
	}

	private int GetNextAvailableActiveSlotIndex()
	{
		for (int i = 0; i < dockSlots.Count; i++)
		{
			RectTransform slot = dockSlots[i];
			if (slot == null || !slot.gameObject.activeInHierarchy)
				continue;

			bool isEmptyByTracking = payloadsInSlots[i] == null;
			bool isEmptyByChildren = slot.childCount == 0;
			if (isEmptyByTracking && isEmptyByChildren)
				return i;
		}

		return -1;
	}

	private GameObject GetRandomPayloadPrefab()
	{
		var options = new List<GameObject>(3);
		if (nukePayloadPrefab != null)
			options.Add(nukePayloadPrefab);
		if (ddosPayloadPrefab != null)
			options.Add(ddosPayloadPrefab);
		if (quantumPayloadPrefab != null)
			options.Add(quantumPayloadPrefab);

		if (options.Count == 0)
			return null;

		int idx = Random.Range(0, options.Count);
		return options[idx];
	}
}
