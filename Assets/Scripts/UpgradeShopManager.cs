using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UpgradeShopManager : MonoBehaviour
{
	[Header("HP Capacity UI")]
	[SerializeField] private TextMeshProUGUI coinText;
	[SerializeField] private TextMeshProUGUI capacityLevelText;
	[SerializeField] private TextMeshProUGUI capacityCostText;
	[SerializeField] private Button capacityBuyButton;

	[Header("Attack Power UI")]
	[SerializeField] private TextMeshProUGUI attackLevelText;
	[SerializeField] private TextMeshProUGUI attackCostText;
	[SerializeField] private Button btnUpgradeAttack;

	private const string PREF_HP_BONUS = "HeroMaxHP_Bonus";
	private const string PREF_CAPACITY_COST = "MetaShop_CapacityCost";
	private const string PREF_CAPACITY_LEVEL = "MetaShop_CapacityLevel";

	private const string PREF_ATK_BONUS = "Hero_ATK_Bonus";
	private const string PREF_ATK_COST = "MetaShop_AttackCost";
	private const string PREF_ATK_LEVEL = "MetaShop_AttackLevel";

	[Header("HP Capacity Upgrade Balancing")]
	[Tooltip("Gold cost for the very first HP capacity upgrade. Subsequent costs are scaled up automatically.")]
	[SerializeField] private int hpUpgradeStartingCost = 100;
	[Tooltip("Flat HP bonus added to the hero each time a capacity upgrade is purchased.")]
	[SerializeField] private int hpBonusPerUpgrade = 10;
	[Tooltip("Each HP upgrade costs this much more than the last. 1.5 = 50% more expensive each time.")]
	[SerializeField] private float hpCostScaleMultiplier = 1.5f;

	[Header("Attack Power Upgrade Balancing")]
	[Tooltip("Gold cost for the very first Attack Power upgrade. Subsequent costs are scaled up automatically.")]
	[SerializeField] private int atkUpgradeStartingCost = 100;
	[Tooltip("Flat ATK bonus added to the hero each time an attack upgrade is purchased.")]
	[SerializeField] private int atkBonusPerUpgrade = 2;
	[Tooltip("Each ATK upgrade costs this much more than the last. 2.0 = doubles in price each time.")]
	[SerializeField] private float atkCostScaleMultiplier = 2.0f;

	private Color defaultCostColor = Color.white;
	private Color defaultCoinColor = Color.white;

	private void Awake()
	{
		if (capacityCostText != null)
			defaultCostColor = capacityCostText.color;
		else if (attackCostText != null)
			defaultCostColor = attackCostText.color;
		if (coinText != null)
			defaultCoinColor = coinText.color;
	}

	private void OnEnable()
	{
		RefreshShopUI();
	}

	private void Start()
	{
		RefreshShopUI();
	}

	public void RefreshShopUI()
	{
		if (CampaignManager.Instance == null)
			return;

		int currentGold = CampaignManager.Instance.totalGold;
		if (coinText != null)
		{
			coinText.text = "COINS: " + currentGold.ToString("0000");
		}

		// --- Capacity UI ---
		int currentCost = PlayerPrefs.GetInt(PREF_CAPACITY_COST, hpUpgradeStartingCost);
		int currentLevel = PlayerPrefs.GetInt(PREF_CAPACITY_LEVEL, 1);

		if (capacityLevelText != null)
			capacityLevelText.text = $"LVL {currentLevel}";

		if (capacityCostText != null)
		{
			capacityCostText.text = currentCost.ToString();
			capacityCostText.color = currentGold < currentCost ? Color.red : defaultCostColor;
		}

		if (capacityBuyButton != null)
			capacityBuyButton.interactable = true;

		// --- Attack Power UI ---
		int atkCost = PlayerPrefs.GetInt(PREF_ATK_COST, atkUpgradeStartingCost);
		int atkLevel = PlayerPrefs.GetInt(PREF_ATK_LEVEL, 1);

		if (attackLevelText != null)
			attackLevelText.text = $"LVL {atkLevel}";

		if (attackCostText != null)
		{
			attackCostText.text = atkCost.ToString();
			attackCostText.color = currentGold < atkCost ? Color.red : defaultCostColor;
		}

		if (btnUpgradeAttack != null)
			btnUpgradeAttack.interactable = true;
	}

	public void UpgradeCapacity()
	{
		if (CampaignManager.Instance == null)
			return;

		int currentGold = CampaignManager.Instance.totalGold;
		int currentCost = PlayerPrefs.GetInt(PREF_CAPACITY_COST, hpUpgradeStartingCost);

		if (currentGold < currentCost)
		{
			PulseCoinText();
			return;
		}

		// Subtract Gold
		CampaignManager.Instance.totalGold -= currentCost;
		CampaignManager.Instance.SaveProgress();

		// Apply HP Bonus
		int currentBonus = PlayerPrefs.GetInt(PREF_HP_BONUS, 0);
		PlayerPrefs.SetInt(PREF_HP_BONUS, currentBonus + hpBonusPerUpgrade);

		// Multiply next cost
		int nextCost = Mathf.RoundToInt(currentCost * hpCostScaleMultiplier);
		PlayerPrefs.SetInt(PREF_CAPACITY_COST, nextCost);

		// Increment Level
		int currentLevel = PlayerPrefs.GetInt(PREF_CAPACITY_LEVEL, 1);
		PlayerPrefs.SetInt(PREF_CAPACITY_LEVEL, currentLevel + 1);

		PlayerPrefs.Save();

		// Success Pulse
		if (capacityBuyButton != null)
		{
			Transform buttonTransform = capacityBuyButton.transform;
			buttonTransform.DOKill();
			buttonTransform.DOPunchScale(new Vector3(0.12f, 0.12f, 0f), 0.2f, 8, 0.8f);
		}

		// Request Level Text Pulse
		if (capacityLevelText != null)
		{
			capacityLevelText.transform.DOKill();
			capacityLevelText.transform.DOPunchScale(new Vector3(0.2f, 0.2f, 0f), 0.3f, 10, 1f);
		}

		RefreshShopUI();
	}

	public void UpgradeAttack()
	{
		if (CampaignManager.Instance == null)
			return;

		int currentGold = CampaignManager.Instance.totalGold;
		int currentCost = PlayerPrefs.GetInt(PREF_ATK_COST, atkUpgradeStartingCost);

		if (currentGold < currentCost)
		{
			PulseCoinText();
			return;
		}

		// Subtract Gold
		CampaignManager.Instance.totalGold -= currentCost;
		CampaignManager.Instance.SaveProgress();

		// Apply ATK Bonus
		int currentBonus = PlayerPrefs.GetInt(PREF_ATK_BONUS, 0);
		PlayerPrefs.SetInt(PREF_ATK_BONUS, currentBonus + atkBonusPerUpgrade);

		// Multiply next cost
		int nextCost = Mathf.RoundToInt(currentCost * atkCostScaleMultiplier);
		PlayerPrefs.SetInt(PREF_ATK_COST, nextCost);

		// Increment Level
		int currentLevel = PlayerPrefs.GetInt(PREF_ATK_LEVEL, 1);
		PlayerPrefs.SetInt(PREF_ATK_LEVEL, currentLevel + 1);

		PlayerPrefs.Save();

		// Success Pulse
		if (btnUpgradeAttack != null)
		{
			Transform buttonTransform = btnUpgradeAttack.transform;
			buttonTransform.DOKill();
			buttonTransform.DOPunchScale(new Vector3(0.12f, 0.12f, 0f), 0.2f, 8, 0.8f);
		}

		// Request Level Text Pulse
		if (attackLevelText != null)
		{
			attackLevelText.transform.DOKill();
			attackLevelText.transform.DOPunchScale(new Vector3(0.2f, 0.2f, 0f), 0.3f, 10, 1f);
		}

		RefreshShopUI();
	}

	private void PulseCoinText()
	{
		if (coinText != null)
		{
			coinText.transform.DOKill();
			coinText.transform.DOPunchScale(new Vector3(0.2f, 0.2f, 0f), 0.3f, 10, 1f);
			coinText.DOKill();
			coinText.DOColor(Color.red, 0.15f).OnComplete(() => coinText.DOColor(defaultCoinColor, 0.15f));
		}
	}
}
