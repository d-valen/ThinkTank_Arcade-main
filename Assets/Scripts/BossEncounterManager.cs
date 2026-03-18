using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;

/// <summary>
/// Manages a series of bosses (EnemyProfiles) in a sequential chapter.
/// Listens to GameEvents.OnEnemyDefeated to trigger victory animations and
/// load the next boss, finally triggering a chapter clear state.
/// </summary>
public class BossEncounterManager : MonoBehaviour
{
    [Header("Boss Sequence")]
    [Tooltip("List of enemy profiles to load sequentially.")]
    [SerializeField] private List<EnemyProfile> bossProfiles;

    [Header("References")]
    [Tooltip("Reference to the active BattleManager.")]
    [SerializeField] private BattleManager battleManager;

    [Header("UI Feedback")]
    [Tooltip("CanvasGroup for 'Boss Defeated' or 'Victory' graphic that pops up between bosses.")]
    [SerializeField] private CanvasGroup victoryTextGroup;
    [Tooltip("CanvasGroup for 'Chapter Clear' graphic that appears after the final boss.")]
    [SerializeField] private CanvasGroup chapterClearTextGroup;

    private int _currentBossIndex = 0;
    private bool _isTransitioning = false;

    private void Awake()
    {
        if (battleManager == null)
            battleManager = FindFirstObjectByType<BattleManager>();
        
        if (victoryTextGroup != null)
        {
            victoryTextGroup.alpha = 0f;
            victoryTextGroup.gameObject.SetActive(false);
        }

        if (chapterClearTextGroup != null)
        {
            chapterClearTextGroup.alpha = 0f;
            chapterClearTextGroup.gameObject.SetActive(false);
        }
    }

    private void Start()
    {
        // Load the very first profile initially
        if (bossProfiles != null && bossProfiles.Count > 0 && battleManager != null)
        {
            _currentBossIndex = 0;
            battleManager.LoadProfile(bossProfiles[0]);
        }
        else
        {
            Debug.LogWarning("[BossEncounterManager] Missing Boss Profiles or BattleManager reference on start.");
        }
    }

    private void OnEnable()
    {
        GameEvents.OnEnemyDefeated += HandleEnemyDefeated;
    }

    private void OnDisable()
    {
        GameEvents.OnEnemyDefeated -= HandleEnemyDefeated;
    }

    private void HandleEnemyDefeated()
    {
        if (_isTransitioning) return;
        
        _isTransitioning = true;
        
        // This is safe because _currentBossIndex tracks the boss just defeated
        _currentBossIndex++;
        bool isChapterClear = _currentBossIndex >= bossProfiles.Count;

        Sequence s = DOTween.Sequence();
        
        // Brief dramatic pause immediately after hit
        s.AppendInterval(0.5f);

        if (isChapterClear)
        {
            // Final boss defeated -> Chapter Clear
            s.AppendCallback(() => 
            {
                if (chapterClearTextGroup != null)
                {
                    chapterClearTextGroup.gameObject.SetActive(true);
                    chapterClearTextGroup.DOFade(1f, 0.8f).SetEase(Ease.OutQuad);
                }
                Debug.Log("[BossEncounterManager] Final boss defeated! Firing OnChapterCleared.");
                GameEvents.OnChapterCleared?.Invoke();
            });
        }
        else
        {
            // Intermediate boss defeated -> Victory Animation -> Next Boss
            if (victoryTextGroup != null)
            {
                s.AppendCallback(() => victoryTextGroup.gameObject.SetActive(true));
                s.Append(victoryTextGroup.DOFade(1f, 0.4f).SetEase(Ease.OutQuad));
                
                // Hold victory text on screen
                s.AppendInterval(1.5f);
                
                // Fade out text
                s.Append(victoryTextGroup.DOFade(0f, 0.4f).SetEase(Ease.InQuad));
                s.AppendCallback(() => victoryTextGroup.gameObject.SetActive(false));
            }
            else
            {
                // Fallback interval if no UI assigned
                s.AppendInterval(2.3f); 
            }

            s.OnComplete(() =>
            {
                // Load the next profile upon sequence completion
                if (battleManager != null)
                {
                    Debug.Log($"[BossEncounterManager] Loading Boss {_currentBossIndex + 1}/{bossProfiles.Count}");
                    battleManager.LoadProfile(bossProfiles[_currentBossIndex]);
                }
                
                // Allow the new boss's defeat event to be triggered eventually
                _isTransitioning = false;
            });
        }
    }
}
