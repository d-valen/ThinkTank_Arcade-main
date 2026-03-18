using UnityEngine;

/// <summary>
/// Centralised audio controller for the Malicious Block mini-game.
/// Attach this to a GameObject in the initial scene and assign the
/// music and sfx AudioSources plus all relevant AudioClips in the
/// inspector. Persists across scene loads.
/// </summary>
public class AudioManager : MonoBehaviour
{
	public static AudioManager Instance { get; private set; }

	[Header("Audio Sources")]
	public AudioSource musicSource;
	public AudioSource sfxSource;

	[Header("Sound Effects")]
	public AudioClip blockPlaceSound;
	public AudioClip lineClearSound;
	public AudioClip errorSound;
	public AudioClip nukeSound;
	public AudioClip ddosSound;
	public AudioClip quarantineSound;
	public AudioClip ramFullSound;
    public AudioClip powerupSpawnSound;
    public AudioClip powerupClearSound;

	private void Awake()
	{
		if (Instance != null && Instance != this)
		{
			Destroy(gameObject);
			return;
		}

		Instance = this;
		DontDestroyOnLoad(gameObject);
	}

	/// <summary>
	/// Plays a one-shot sound effect with a slight randomised pitch
	/// for extra juice. Safe to call even if sources or clips are null.
	/// </summary>
	public void PlaySFX(AudioClip clip)
	{
		if (sfxSource == null || clip == null)
			return;

		// Slight pitch variation for variety.
		float randomPitch = Random.Range(0.9f, 1.1f);
		sfxSource.pitch = randomPitch;
		sfxSource.PlayOneShot(clip);
	}
}
