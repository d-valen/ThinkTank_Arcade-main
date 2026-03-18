using UnityEngine;
using TMPro;
using ThinkTank.Campaign;

/// <summary>
/// Singleton manager that handles the campaign progression through 8 levels
/// and awards looted Gold based on Battle performance.
/// </summary>
public class CampaignManager : MonoBehaviour
{
    public static CampaignManager Instance { get; private set; }

    [Header("Campaign Data")]
    [Tooltip("The ScriptableObject defining the ordered list of enemies.")]
    public CampaignData activeCampaign;

    [Header("Progression State")]
    public int currentLevelIndex;
    public int totalGold;

    [Header("Loot Formula")]
    [Tooltip("Flat gold awarded for clearing any level.")]
    [SerializeField] private int baseLoot = 50;
    [Tooltip("Divide remaining Hero HP by this to get the HP bonus. e.g. 100 HP / 10 = +10 gold.")]
    [SerializeField] private int hpLootDivisor = 10;
    [Tooltip("Gold awarded per point of max combo achieved.")]
    [SerializeField] private int comboLootBonus = 5;

    [Header("HUD")]
    [Tooltip("Text element in gameplay scene showing real-time total gold.")]
    public TextMeshProUGUI goldHUDText;

    private const string PREF_TOTAL_GOLD = "Campaign_TotalGold";
    private const string PREF_CURRENT_LEVEL = "Campaign_CurrentLevel";
    private const string PREF_HERO_HP = "Campaign_HeroHP";

    /// <summary>Hero HP saved between levels so it carries over (Dark Forest difficulty).</summary>
    [HideInInspector] public float savedHeroHP;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject); // Persist across scenes if needed
        LoadProgress();
    }

    private void Start()
    {
        UpdateGoldHUD();
    }

    /// <summary>
    /// Fetches the profile for the current level.
    /// Clamps to the final level if you exceed the max size.
    /// </summary>
    public EnemyProfile GetCurrentEnemy()
    {
        if (activeCampaign == null)
        {
            Debug.LogError("[CampaignManager] No activeCampaign set! Falling back to null.");
            return null;
        }

        return activeCampaign.GetProfileForLevel(currentLevelIndex);
    }

    /// <summary>
    /// Checks if there is another enemy in the campaign sequence after the current one.
    /// </summary>
    public bool HasNextLevel()
    {
        if (activeCampaign == null || activeCampaign.levels == null) return false;
        return currentLevelIndex + 1 < activeCampaign.levels.Count;
    }

    /// <summary>
    /// Advances the campaign to the next level or ends the gauntlet.
    /// </summary>
    public void AdvanceCampaign()
    {
        if (HasNextLevel())
        {
            currentLevelIndex++;
            SaveProgress();
            
            if (BattleManager.Instance != null)
            {
                BattleManager.Instance.StartNextWave();
            }
        }
        else
        {
            if (BattleManager.Instance != null)
            {
                BattleManager.Instance.ShowVictoryPanel();
            }
        }
    }

    /// <summary>
    /// Calculates loot awarded from defeating an enemy.
    /// Base: 50. Bonus: +1 per 10 remaining Hero HP. Bonus: +5 per Max Combo limit reached.
    /// </summary>
    public int CalculateLoot(int remainingHP, int maxCombo)
    {
        int bonusHP    = Mathf.Max(0, remainingHP / hpLootDivisor);
        int bonusCombo = Mathf.Max(0, maxCombo * comboLootBonus);

        int loot = baseLoot + bonusHP + bonusCombo;
        totalGold += loot;
        
        SaveProgress();
        Debug.Log($"[CampaignManager] Level {currentLevelIndex} Cleared! Loot: {loot} (Base: {baseLoot}, HP: {bonusHP}, Combo: {bonusCombo}). Total Gold: {totalGold}");
        
        return loot;
    }

    /// <summary>
    /// Saves the current Hero HP, advances the level index, and starts the next wave
    /// without reloading the scene so Hero HP is preserved in memory and in PlayerPrefs.
    /// </summary>
    public void LoadNextLevel(float currentHeroHP)
    {
        savedHeroHP = currentHeroHP;
        currentLevelIndex++;
        SaveProgress();

        if (BattleManager.Instance != null)
            BattleManager.Instance.StartNextWave();
    }

    /// <summary>
    /// Saves progression values to PlayerPrefs.
    /// </summary>
    public void SaveProgress()
    {
        PlayerPrefs.SetInt(PREF_TOTAL_GOLD, totalGold);
        PlayerPrefs.SetInt(PREF_CURRENT_LEVEL, currentLevelIndex);
        PlayerPrefs.SetFloat(PREF_HERO_HP, savedHeroHP);
        PlayerPrefs.Save();
    }

    /// <summary>
    /// Retrieves progression from PlayerPrefs.
    /// </summary>
    public void LoadProgress()
    {
        totalGold = PlayerPrefs.GetInt(PREF_TOTAL_GOLD, 0);
        currentLevelIndex = PlayerPrefs.GetInt(PREF_CURRENT_LEVEL, 0);
        savedHeroHP = PlayerPrefs.GetFloat(PREF_HERO_HP, 0f);
    }
    
    /// <summary>
    /// Completely resets campaign progress (e.g. for a New Run button).
    /// </summary>
    public void ResetCampaign()
    {
        totalGold = 0;
        currentLevelIndex = 0;
        savedHeroHP = 0f;
        SaveProgress();
        UpdateGoldHUD();
    }

    /// <summary>
    /// Updates the HUD text element to display the current total gold.
    /// </summary>
    public void UpdateGoldHUD()
    {
        if (goldHUDText != null)
        {
            goldHUDText.text = totalGold.ToString();
        }
    }
}
