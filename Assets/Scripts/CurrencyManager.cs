using UnityEngine;

/// <summary>
/// Persistent currency/profile manager for coin rewards and payload upgrade progression.
/// </summary>
public class CurrencyManager : MonoBehaviour
{
	public static CurrencyManager Instance { get; private set; }

	private const string CoinsKey = "CurrentCoins";
	private const string PayloadLevelKey = "PayloadUpgradeLevel";
	private const int DefaultPayloadLevel = 1;
	private const int MaxPayloadLevel = 3;

	[Tooltip("Upgrade cost for each payload tier. Index matches payloadUpgradeLevel (index 0 unused). Extend array to add more tiers.")]
	[SerializeField] private int[] payloadUpgradeCosts = { 0, 50, 150 };

	public int currentCoins { get; private set; }
	public int payloadUpgradeLevel { get; private set; }

	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}

		Instance = this;
		DontDestroyOnLoad(gameObject);
		LoadData();
	}

	private void OnEnable()
	{
		GameEvents.OnLinesCleared += HandleLinesCleared;
	}

	private void OnDisable()
	{
		GameEvents.OnLinesCleared -= HandleLinesCleared;
	}

	public void AddCoins(int amount)
	{
		if (amount <= 0)
			return;

		currentCoins += amount;
		SaveData();
	}

	public bool SpendCoins(int amount)
	{
		if (amount <= 0)
			return false;

		if (currentCoins < amount)
			return false;

		currentCoins -= amount;
		SaveData();
		return true;
	}

	public int GetUpgradeCost()
	{
		if (payloadUpgradeCosts != null && payloadUpgradeLevel >= 0 && payloadUpgradeLevel < payloadUpgradeCosts.Length)
			return payloadUpgradeCosts[payloadUpgradeLevel];
		return 0; // maxed out or table exhausted
	}

	public void UpgradePayloadLevel()
	{
		if (payloadUpgradeLevel >= MaxPayloadLevel)
			return;

		payloadUpgradeLevel++;
		SaveData();
		GameEvents.OnUpgradePurchased?.Invoke();
	}

	private void HandleLinesCleared(int linesCleared)
	{
		if (linesCleared <= 0)
			return;

		AddCoins(linesCleared);
	}

	private void LoadData()
	{
		currentCoins = Mathf.Max(0, PlayerPrefs.GetInt(CoinsKey, 0));
		payloadUpgradeLevel = Mathf.Clamp(
			PlayerPrefs.GetInt(PayloadLevelKey, DefaultPayloadLevel),
			DefaultPayloadLevel,
			MaxPayloadLevel);
	}

	private void SaveData()
	{
		PlayerPrefs.SetInt(CoinsKey, currentCoins);
		PlayerPrefs.SetInt(PayloadLevelKey, payloadUpgradeLevel);
		PlayerPrefs.Save();
	}
}
