using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
#endif

public class MainMenuController : MonoBehaviour
{
	[Header("Buttons")]
	[SerializeField] private Button playButton;
	[SerializeField] private Button upgradesButton;
	[SerializeField] private Button settingsButton;
	[SerializeField] private Button exitButton;

	[Header("Locked Feature Labels")]
	[SerializeField] private TextMeshProUGUI upgradesText;
	[SerializeField] private TextMeshProUGUI settingsText;
	[SerializeField] private GameObject settingsPanel;
	[SerializeField] private GameObject upgradeShopPanel;
	[SerializeField] private Slider musicSlider;
	[SerializeField] private Slider sfxSlider;

	[Header("UI Audio")]
	[SerializeField] private AudioClip uiClickSound;
	[SerializeField] private AudioClip panelOpenSound;
	[SerializeField] private AudioClip panelCloseSound;
	[SerializeField] private GameObject tutorialPanel;
	[SerializeField] private GameObject[] tutorialPages;

	[Header("Entrance Animation")]
	[SerializeField] private float entranceOffsetY = 40f;
	[SerializeField] private float entranceDuration = 0.35f;
	[SerializeField] private float entranceStagger = 0.08f;
	[SerializeField] private RectTransform layoutRoot;
	[SerializeField] private bool logUiRaycastHits;

	private Color settingsOriginalColor;
	private VerticalLayoutGroup verticalLayoutGroup;
	private ContentSizeFitter contentSizeFitter;
	private const string MusicVolumeKey = "MusicVolume";
	private const string SfxVolumeKey = "SFXVolume";
	private int currentPageIndex = 0;
	private bool hasLoggedUpgradePanelWiringWarning;
	private bool hasLoggedCanvasSetupWarning;
	private bool hasLoggedDuplicateEventSystemWarning;

	private void Awake()
	{
		AutoWireButtonReferences();

		if (playButton != null)
			playButton.onClick.AddListener(OnPlayClicked);
		if (upgradesButton != null)
			upgradesButton.onClick.AddListener(OnUpgradesClicked);
		if (settingsButton != null)
			settingsButton.onClick.AddListener(OnSettingsClicked);
		if (exitButton != null)
			exitButton.onClick.AddListener(OnExitClicked);

		if (settingsText != null)
			settingsOriginalColor = settingsText.color;

		if (layoutRoot == null)
		{
			RectTransform fallback = playButton != null
				? playButton.transform.parent as RectTransform
				: transform as RectTransform;
			layoutRoot = fallback;
		}

		if (layoutRoot != null)
		{
			verticalLayoutGroup = layoutRoot.GetComponent<VerticalLayoutGroup>();
			contentSizeFitter = layoutRoot.GetComponent<ContentSizeFitter>();
		}
	}

	private void AutoWireButtonReferences()
	{
		if (playButton == null)
			playButton = FindButtonByName("Btn_Play");
		if (upgradesButton == null)
			upgradesButton = FindButtonByName("Btn_Upgrades");
		if (settingsButton == null)
			settingsButton = FindButtonByName("Btn_Settings");
		if (exitButton == null)
			exitButton = FindButtonByName("Btn_Exit");
	}

	private Button FindButtonByName(string buttonName)
	{
		if (string.IsNullOrEmpty(buttonName))
			return null;

		Transform t = transform.root.Find(buttonName);
		if (t != null)
			return t.GetComponent<Button>();

		GameObject go = GameObject.Find(buttonName);
		if (go != null)
			return go.GetComponent<Button>();

		return null;
	}

	private void OnDestroy()
	{
		if (playButton != null)
			playButton.onClick.RemoveListener(OnPlayClicked);
		if (upgradesButton != null)
			upgradesButton.onClick.RemoveListener(OnUpgradesClicked);
		if (settingsButton != null)
			settingsButton.onClick.RemoveListener(OnSettingsClicked);
		if (exitButton != null)
			exitButton.onClick.RemoveListener(OnExitClicked);
		if (musicSlider != null)
			musicSlider.onValueChanged.RemoveListener(OnMusicVolumeChanged);
		if (sfxSlider != null)
			sfxSlider.onValueChanged.RemoveListener(OnSFXVolumeChanged);
	}

	private void Start()
	{
		WarnIfUpgradePanelWiringIsInvalid();
		EnsureUiEventSystemIsInteractive();

		if (settingsPanel != null)
			settingsPanel.SetActive(false);
		if (upgradeShopPanel != null)
			upgradeShopPanel.SetActive(false);
		if (tutorialPanel != null)
			tutorialPanel.SetActive(false);

		float savedMusicVolume = PlayerPrefs.GetFloat(MusicVolumeKey, 1f);
		float savedSfxVolume = PlayerPrefs.GetFloat(SfxVolumeKey, 1f);

		if (musicSlider != null)
		{
			musicSlider.SetValueWithoutNotify(savedMusicVolume);
			musicSlider.onValueChanged.AddListener(OnMusicVolumeChanged);
		}

		if (sfxSlider != null)
		{
			sfxSlider.SetValueWithoutNotify(savedSfxVolume);
			sfxSlider.onValueChanged.AddListener(OnSFXVolumeChanged);
		}

		OnMusicVolumeChanged(savedMusicVolume);
		OnSFXVolumeChanged(savedSfxVolume);

		ForceEnableMainMenuButtons();

		StartCoroutine(PlayEntranceAnimation());
	}

	private void Update()
	{
		if (!logUiRaycastHits)
			return;

		if (TryGetPointerClickPosition(out Vector2 pointerPosition))
		{
			LogUiRaycastTargetsAtPointer(pointerPosition);
		}
	}

	private void ForceEnableMainMenuButtons()
	{
		Button[] orderedButtons = { playButton, upgradesButton, settingsButton, exitButton };
		for (int i = 0; i < orderedButtons.Length; i++)
		{
			Button button = orderedButtons[i];
			if (button == null)
				continue;

			button.interactable = true;

			CanvasGroup cg = button.GetComponent<CanvasGroup>();
			if (cg != null)
			{
				cg.blocksRaycasts = true;
				cg.interactable = true;
			}
		}
	}

	private IEnumerator PlayEntranceAnimation()
	{
		// Let Unity layout groups settle before capturing button anchored positions.
		yield return null;
		Canvas.ForceUpdateCanvases();

		if (layoutRoot != null)
			LayoutRebuilder.ForceRebuildLayoutImmediate(layoutRoot);

		Button[] orderedButtons = { playButton, upgradesButton, settingsButton, exitButton };
		var rects = new RectTransform[orderedButtons.Length];
		var canvasGroups = new CanvasGroup[orderedButtons.Length];
		var targetPositions = new Vector2[orderedButtons.Length];

		for (int i = 0; i < orderedButtons.Length; i++)
		{
			Button button = orderedButtons[i];
			if (button == null)
				continue;

			RectTransform rt = button.GetComponent<RectTransform>();
			if (rt == null)
				continue;

			CanvasGroup canvasGroup = button.GetComponent<CanvasGroup>();
			if (canvasGroup == null)
				canvasGroup = button.gameObject.AddComponent<CanvasGroup>();

			rects[i] = rt;
			canvasGroups[i] = canvasGroup;
			targetPositions[i] = rt.anchoredPosition;
		}

		if (verticalLayoutGroup != null)
			verticalLayoutGroup.enabled = false;
		if (contentSizeFitter != null)
			contentSizeFitter.enabled = false;

		for (int i = 0; i < orderedButtons.Length; i++)
		{
			RectTransform rt = rects[i];
			CanvasGroup canvasGroup = canvasGroups[i];
			if (rt == null || canvasGroup == null)
				continue;

			Vector2 originalPos = targetPositions[i];
			rt.anchoredPosition = originalPos - new Vector2(0f, entranceOffsetY);
			canvasGroup.alpha = 0f;

			Sequence seq = DOTween.Sequence();
			seq.AppendInterval(i * entranceStagger);
			seq.Append(rt.DOAnchorPosY(originalPos.y, entranceDuration).SetEase(Ease.OutCubic));
			seq.Join(canvasGroup.DOFade(1f, entranceDuration).SetEase(Ease.OutCubic));

			if (i == orderedButtons.Length - 1)
			{
				seq.OnComplete(() =>
				{
					if (verticalLayoutGroup != null)
						verticalLayoutGroup.enabled = true;
					if (contentSizeFitter != null)
						contentSizeFitter.enabled = true;
					if (layoutRoot != null)
						LayoutRebuilder.ForceRebuildLayoutImmediate(layoutRoot);
				});
			}
		}
	}

	public void OnPlayClicked()
	{
		PlaySpecificUISound(uiClickSound);
		SceneManager.LoadScene("MaliciousBlock_Scene");
	}

	public void OnUpgradesClicked()
	{
		PlaySpecificUISound(uiClickSound);
		OpenPanelAnimated(upgradeShopPanel);
	}

	public void OnSettingsClicked()
	{
		PlaySpecificUISound(panelOpenSound);
		OpenPanelAnimated(settingsPanel);
	}

	public void OnCloseSettingsClicked()
	{
		PlaySpecificUISound(uiClickSound);
		PlaySpecificUISound(panelCloseSound);

		// Backward-compatible fallback: if upgrade close button is still wired
		// to this method in the inspector, close whichever panel is open.
		if (settingsPanel != null && settingsPanel.activeSelf)
		{
			ClosePanelAnimated(settingsPanel);
			return;
		}

		if (upgradeShopPanel != null && upgradeShopPanel.activeSelf)
		{
			ClosePanelAnimated(upgradeShopPanel);
		}
	}

	public void OnCloseUpgradeShopClicked()
	{
		PlaySpecificUISound(uiClickSound);
		PlaySpecificUISound(panelCloseSound);
		ClosePanelAnimated(upgradeShopPanel);
	}

	public void OnExitClicked()
	{
		PlaySpecificUISound(uiClickSound);
		Application.Quit();
	}

	public void OnOpenTutorial()
	{
		if (tutorialPanel == null)
			return;

		currentPageIndex = 0;
		UpdateTutorialPageVisibility();

		tutorialPanel.SetActive(true);
		Transform panelTransform = tutorialPanel.transform;
		panelTransform.DOKill();
		panelTransform.localScale = Vector3.zero;
		panelTransform.DOScale(Vector3.one, 0.3f).SetEase(Ease.OutBack);
	}

	public void OnNextPage()
	{
		if (tutorialPages == null || tutorialPages.Length == 0)
			return;
		if (currentPageIndex >= tutorialPages.Length - 1)
			return;

		currentPageIndex++;
		UpdateTutorialPageVisibility();
		PlayTutorialPageBump();
	}

	public void OnBackPage()
	{
		if (tutorialPages == null || tutorialPages.Length == 0)
			return;
		if (currentPageIndex <= 0)
			return;

		currentPageIndex--;
		UpdateTutorialPageVisibility();
	}

	public void OnCloseTutorial()
	{
		if (tutorialPanel == null)
			return;

		Transform panelTransform = tutorialPanel.transform;
		panelTransform.DOKill();
		panelTransform.DOScale(Vector3.zero, 0.3f)
			.SetEase(Ease.InBack)
			.OnComplete(() =>
			{
				if (tutorialPanel != null)
					tutorialPanel.SetActive(false);
			});
	}

	public void OnMusicVolumeChanged(float value)
	{
		if (AudioManager.Instance != null && AudioManager.Instance.musicSource != null)
		{
			AudioManager.Instance.musicSource.volume = value;
		}

		PlayerPrefs.SetFloat(MusicVolumeKey, value);
		PlayerPrefs.Save();
	}

	public void OnSFXVolumeChanged(float value)
	{
		if (AudioManager.Instance != null && AudioManager.Instance.sfxSource != null)
		{
			AudioManager.Instance.sfxSource.volume = value;
		}

		PlayerPrefs.SetFloat(SfxVolumeKey, value);
		PlayerPrefs.Save();
	}

	private void UpdateTutorialPageVisibility()
	{
		if (tutorialPages == null || tutorialPages.Length == 0)
			return;

		currentPageIndex = Mathf.Clamp(currentPageIndex, 0, tutorialPages.Length - 1);

		for (int i = 0; i < tutorialPages.Length; i++)
		{
			GameObject page = tutorialPages[i];
			if (page != null)
				page.SetActive(i == currentPageIndex);
		}
	}

	private void PlayTutorialPageBump()
	{
		if (tutorialPages == null || tutorialPages.Length == 0)
			return;

		GameObject currentPage = tutorialPages[currentPageIndex];
		if (currentPage == null)
			return;

		Transform pageTransform = currentPage.transform;
		pageTransform.DOKill();
		pageTransform.localScale = Vector3.one;
		pageTransform.DOPunchScale(new Vector3(0.08f, 0.08f, 0f), 0.2f, 8, 0.8f);
	}

	private void PlaySpecificUISound(AudioClip clip)
	{
		if (AudioManager.Instance == null || clip == null)
			return;

		AudioManager.Instance.PlaySFX(clip);
	}

	private void WarnIfUpgradePanelWiringIsInvalid()
	{
		if (hasLoggedUpgradePanelWiringWarning)
			return;
		if (upgradeShopPanel == null || layoutRoot == null)
			return;

		Transform mainButtonsContainer = layoutRoot.transform;
		if (mainButtonsContainer == null)
			return;

		if (mainButtonsContainer.IsChildOf(upgradeShopPanel.transform))
		{
			hasLoggedUpgradePanelWiringWarning = true;
			Debug.LogWarning("[MainMenuController] 'upgradeShopPanel' is the same object as, or a parent of, the main button container. Hiding the shop panel will also hide Play/Upgrades/Settings/Exit. Assign only the dedicated Upgrade_Shop_Panel object.");
		}
	}

	private void EnsureUiEventSystemIsInteractive()
	{
		EventSystem[] allEventSystems = FindObjectsByType<EventSystem>(FindObjectsSortMode.None);
		EventSystem eventSystem = EventSystem.current;

		if (eventSystem == null)
		{
			for (int i = 0; i < allEventSystems.Length; i++)
			{
				EventSystem es = allEventSystems[i];
				if (es != null && es.enabled && es.gameObject.activeInHierarchy)
				{
					eventSystem = es;
					break;
				}
			}

			if (eventSystem == null && allEventSystems.Length > 0)
				eventSystem = allEventSystems[0];
		}

		if (allEventSystems.Length > 1 && eventSystem != null)
		{
			for (int i = 0; i < allEventSystems.Length; i++)
			{
				EventSystem es = allEventSystems[i];
				if (es == null || es == eventSystem)
					continue;

				if (es.enabled)
					es.enabled = false;
			}

			if (!hasLoggedDuplicateEventSystemWarning)
			{
				hasLoggedDuplicateEventSystemWarning = true;
				Debug.LogWarning("[MainMenuController] Multiple EventSystems detected. Extra EventSystem components were disabled so only one remains active.");
			}
		}

		if (eventSystem == null)
		{
			GameObject go = new GameObject("EventSystem", typeof(EventSystem));
			eventSystem = go.GetComponent<EventSystem>();
		}

		bool hasModule = false;

#if ENABLE_INPUT_SYSTEM
		InputSystemUIInputModule inputSystemModule = eventSystem.GetComponent<InputSystemUIInputModule>();
		if (inputSystemModule == null)
			inputSystemModule = eventSystem.gameObject.AddComponent<InputSystemUIInputModule>();

		inputSystemModule.enabled = true;
		inputSystemModule.AssignDefaultActions();
		hasModule = true;
#endif

		if (!hasModule)
		{
			StandaloneInputModule standaloneModule = eventSystem.GetComponent<StandaloneInputModule>();
			if (standaloneModule == null)
				standaloneModule = eventSystem.gameObject.AddComponent<StandaloneInputModule>();
			standaloneModule.enabled = true;
		}

		Canvas rootCanvas = playButton != null ? playButton.GetComponentInParent<Canvas>() : FindFirstObjectByType<Canvas>();
		if (rootCanvas != null)
		{
			GraphicRaycaster raycaster = rootCanvas.GetComponent<GraphicRaycaster>();
			if (raycaster != null && !raycaster.enabled)
			{
				raycaster.enabled = true;
			}
		}

		if (!hasLoggedCanvasSetupWarning)
		{
			hasLoggedCanvasSetupWarning = true;
			if (logUiRaycastHits)
				Debug.Log("[MainMenuController] UI input pipeline verified.");
		}
	}

	private bool TryGetPointerClickPosition(out Vector2 pointerPosition)
	{
		pointerPosition = default;

#if ENABLE_INPUT_SYSTEM
		Mouse mouse = Mouse.current;
		if (mouse != null && mouse.leftButton.wasPressedThisFrame)
		{
			pointerPosition = mouse.position.ReadValue();
			return true;
		}
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
#endif

		return false;
	}

	private void LogUiRaycastTargetsAtPointer(Vector2 pointerPosition)
	{
		EventSystem eventSystem = EventSystem.current;
		if (eventSystem == null)
			return;

		PointerEventData pointerData = new PointerEventData(eventSystem)
		{
			position = pointerPosition
		};

		List<RaycastResult> results = new List<RaycastResult>();
		eventSystem.RaycastAll(pointerData, results);

		if (results.Count == 0)
		{
			Debug.Log("[MainMenuController] UI Raycast: no hit.");
			return;
		}

		string topName = results[0].gameObject != null ? results[0].gameObject.name : "<null>";
		Debug.Log($"[MainMenuController] UI Raycast top hit: {topName} (total hits: {results.Count})");

		for (int i = 0; i < Mathf.Min(results.Count, 5); i++)
		{
			GameObject hit = results[i].gameObject;
			if (hit != null)
				Debug.Log($"[MainMenuController] Hit[{i}] {hit.name}");
		}
	}

	private void OpenPanelAnimated(GameObject panel)
	{
		if (panel == null)
			return;

		panel.SetActive(true);
		Transform panelTransform = panel.transform;
		panelTransform.DOKill();
		panelTransform.localScale = Vector3.zero;
		panelTransform.DOScale(Vector3.one, 0.3f).SetEase(Ease.OutBack);
	}

	private void ClosePanelAnimated(GameObject panel)
	{
		if (panel == null)
			return;

		Transform panelTransform = panel.transform;
		panelTransform.DOKill();
		panelTransform.DOScale(Vector3.zero, 0.3f)
			.SetEase(Ease.InBack)
			.OnComplete(() =>
			{
				if (panel != null)
					panel.SetActive(false);
			});
	}
}
