using UnityEngine;

/// <summary>
/// Drives native Android haptic feedback in response to game events.
///
/// Subscribes to <see cref="GameEvents.OnBlockPlaced"/> and
/// <see cref="GameEvents.OnLinesCleared"/> in OnEnable/OnDisable so the
/// component is safe to enable or disable at runtime (e.g., from a Settings menu).
///
/// Android API levels:
///   API 26+ (Android 8.0) – VibrationEffect.createOneShot with custom amplitude.
///   Below API 26          – legacy Vibrator.vibrate(ms) (deprecated but functional).
///   Non-Android / Editor  – Handheld.Vibrate() silent fallback.
/// </summary>
public class HapticManager : MonoBehaviour
{
    public static HapticManager Instance { get; private set; }

    // -------------------------------------------------------------------------
    // Inspector
    // -------------------------------------------------------------------------

    [Header("Master Toggle")]
    [Tooltip("Global kill-switch. Uncheck to silence all haptics without destroying the component.")]
    [SerializeField] private bool hapticsEnabled = true;

    [Header("Block Drop (light pulse)")]
    [Tooltip("Duration in milliseconds for the block-placement vibration.")]
    [SerializeField] private long blockDropDurationMs = 15L;
    [Tooltip("Amplitude for the block-placement vibration (1–255). -1 = device default.")]
    [SerializeField] [Range(-1, 255)] private int blockDropAmplitude = 80;

    [Header("Line Clear (heavy thud)")]
    [Tooltip("Duration in milliseconds for the line-clear vibration.")]
    [SerializeField] private long lineClearDurationMs = 50L;
    [Tooltip("Amplitude for the line-clear vibration (1–255). -1 = device default.")]
    [SerializeField] [Range(-1, 255)] private int lineClearAmplitude = 220;

    // -------------------------------------------------------------------------
    // Native Android handle
    // -------------------------------------------------------------------------

#if UNITY_ANDROID && !UNITY_EDITOR
    private AndroidJavaObject _vibrator;
    private bool               _supportsVibrationEffect; // API 26+

    private void Awake()
    {
        Instance = this;
        CacheVibrator();
    }

    /// <summary>
    /// Retrieves the Android Vibrator system service and checks the API level
    /// so we know which vibration API to call at runtime.
    /// </summary>
    private void CacheVibrator()
    {
        try
        {
            // android.os.Build.VERSION.SDK_INT
            using (AndroidJavaClass buildVersion = new AndroidJavaClass("android.os.Build$VERSION"))
            {
                int sdkInt = buildVersion.GetStatic<int>("SDK_INT");
                _supportsVibrationEffect = sdkInt >= 26;
            }

            // UnityPlayer.currentActivity.getSystemService(Context.VIBRATOR_SERVICE)
            using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                _vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[HapticManager] Could not cache Android Vibrator: {ex.Message}");
            _vibrator = null;
        }
    }
#endif

#if !UNITY_ANDROID || UNITY_EDITOR
    private void Awake()
    {
        Instance = this;
    }
#endif

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    // -------------------------------------------------------------------------
    // Event subscription lifecycle
    // -------------------------------------------------------------------------

    private void OnEnable()
    {
        GameEvents.OnBlockPlaced  += HandleBlockPlaced;
        GameEvents.OnLinesCleared += HandleLinesCleared;
    }

    private void OnDisable()
    {
        GameEvents.OnBlockPlaced  -= HandleBlockPlaced;
        GameEvents.OnLinesCleared -= HandleLinesCleared;
    }

    // -------------------------------------------------------------------------
    // Event handlers
    // -------------------------------------------------------------------------

    /// <summary>Short, crisp feedback when any block is committed to the grid.</summary>
    private void HandleBlockPlaced()
    {
        if (!hapticsEnabled)
            return;

        Vibrate(blockDropDurationMs, blockDropAmplitude);
    }

    /// <summary>
    /// Stronger thud when one or more lines are cleared.
    /// The payload (line count) is currently unused — extend this if you want
    /// escalating intensity per combo line count.
    /// </summary>
    private void HandleLinesCleared(int linesCleared)
    {
        if (!hapticsEnabled)
            return;

        Vibrate(lineClearDurationMs, lineClearAmplitude);
    }

    // -------------------------------------------------------------------------
    // Core vibration dispatcher
    // -------------------------------------------------------------------------

    /// <summary>
    /// Vibrates for <paramref name="durationMs"/> milliseconds at the given
    /// <paramref name="amplitude"/> (1–255; pass -1 for the device default).
    ///
    /// Resolution order:
    ///   1. Android API 26+ → VibrationEffect.createOneShot (precise amplitude)
    ///   2. Android API &lt;26 → Vibrator.vibrate(long) (legacy, no amplitude control)
    ///   3. Fallback → Handheld.Vibrate()
    /// </summary>
    public void Vibrate(long durationMs, int amplitude)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_vibrator != null)
        {
            try
            {
                if (_supportsVibrationEffect)
                {
                    // VibrationEffect.createOneShot(long milliseconds, int amplitude)
                    using (AndroidJavaClass vibrationEffect = new AndroidJavaClass("android.os.VibrationEffect"))
                    {
                        AndroidJavaObject effect = vibrationEffect.CallStatic<AndroidJavaObject>(
                            "createOneShot", durationMs, amplitude);

                        _vibrator.Call("vibrate", effect);
                    }
                }
                else
                {
                    // Legacy pre-Oreo path — no amplitude control
                    _vibrator.Call("vibrate", durationMs);
                }

                return; // Native path succeeded; skip fallback.
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[HapticManager] Native vibration failed, falling back: {ex.Message}");
            }
        }
#endif
        // Universal fallback — works in Editor for smoke-testing, and on
        // devices where the Vibrator service was unavailable above.
        Handheld.Vibrate();
    }
}
