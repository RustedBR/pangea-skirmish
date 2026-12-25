using UnityEngine;

namespace PangeaSkirmish
{
    public partial class AudioManager : MonoBehaviour
    {
        public static AudioManager I { get; private set; }

        // Gameplay
        public AudioClip sfxStep;
        public AudioClip sfxAttack;
        public AudioClip sfxHit;
        public AudioClip sfxDeath;
        public AudioClip sfxDice;
        public AudioClip sfxRound;

        // Combat
        public AudioClip sfxCritical;
        public AudioClip sfxMiss;

        // Notifications
        public AudioClip sfxVictory;
        public AudioClip sfxDefeat;
        public AudioClip sfxTimerWarning;

        // UI
        public AudioClip sfxUIClick;
        public AudioClip sfxUIHover;
        public AudioClip sfxUIConfirm;

        // Steps
        public AudioClip sfxStepGrass;
        public AudioClip sfxDash;

        // Câmera — whoosh do giro de vista (Q/E). Se o arquivo não existir em
        // Resources, o CameraController cai no sfxDash como aproximação.
        public AudioClip sfxViewRotate;

        // BGM
        public AudioClip bgmBattle;
        public AudioClip bgmMenu;

        private AudioSource _sfxSource;
        private AudioSource _musicSource;

        /// <summary>AudioSource da música (para ajuste de volume em runtime pelo GameSettings).</summary>
        public AudioSource musicSource => _musicSource;

        private void Awake()
        {
            if (I != null) { Destroy(gameObject); return; }
            I = this;
            DontDestroyOnLoad(gameObject);
            gameObject.AddComponent<AudioListener>();

            _sfxSource = gameObject.AddComponent<AudioSource>();
            _sfxSource.playOnAwake = false;

            _musicSource = gameObject.AddComponent<AudioSource>();
            _musicSource.playOnAwake = false;
            _musicSource.loop = true;
            // Respeita volume salvo em GameSettings (PlayerPrefs)
            _musicSource.volume = GameSettings.MusicGain;

            string path = "Audio/";
            sfxStep          = Resources.Load<AudioClip>(path + "sfx_step");
            sfxAttack        = Resources.Load<AudioClip>(path + "sfx_attack");
            sfxHit           = Resources.Load<AudioClip>(path + "sfx_hit");
            sfxDeath         = Resources.Load<AudioClip>(path + "sfx_death");
            sfxDice          = Resources.Load<AudioClip>(path + "sfx_dice");
            sfxRound         = Resources.Load<AudioClip>(path + "sfx_round");
            sfxCritical      = Resources.Load<AudioClip>(path + "sfx_critical");
            sfxMiss          = Resources.Load<AudioClip>(path + "sfx_miss");
            sfxVictory       = Resources.Load<AudioClip>(path + "sfx_victory");
            sfxDefeat        = Resources.Load<AudioClip>(path + "sfx_defeat");
            sfxTimerWarning  = Resources.Load<AudioClip>(path + "sfx_timer_warning");
            sfxUIClick       = Resources.Load<AudioClip>(path + "sfx_ui_click");
            sfxUIHover       = Resources.Load<AudioClip>(path + "sfx_ui_hover");
            sfxUIConfirm     = Resources.Load<AudioClip>(path + "sfx_ui_confirm");
            sfxStepGrass     = Resources.Load<AudioClip>(path + "sfx_step_grass");
            sfxDash          = Resources.Load<AudioClip>(path + "sfx_dash");
            sfxViewRotate    = Resources.Load<AudioClip>(path + "sfx_view_rotate");
            bgmBattle        = Resources.Load<AudioClip>(path + "bgm_battle");
            bgmMenu          = Resources.Load<AudioClip>(path + "bgm_menu");
        }

        public void Play(AudioClip clip)
        {
            if (clip == null || _sfxSource == null) return;
            _sfxSource.PlayOneShot(clip, GameSettings.SfxGain);
        }

        private readonly System.Collections.Generic.Dictionary<string, AudioClip> _named =
            new System.Collections.Generic.Dictionary<string, AudioClip>();

        /// <summary>Clip de Resources/Audio pelo nome do arquivo (ex.: "sfx_slash"), com cache. Null se não existir.</summary>
        public AudioClip Named(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (!_named.TryGetValue(name, out var clip))
            {
                clip = Resources.Load<AudioClip>("Audio/" + name);
                _named[name] = clip;
            }
            return clip;
        }

        /// <summary>Toca um som pelo nome; se o arquivo não existir, toca <paramref name="fallback"/> (pode ser null).</summary>
        public void PlayNamed(string name, AudioClip fallback = null, float volume = 1f)
        {
            var clip = Named(name) ?? fallback;
            if (clip == null || _sfxSource == null) return;
            LastNamed = name;
            _sfxSource.PlayOneShot(clip, GameSettings.SfxGain * volume);
        }

        /// <summary>Último som pedido por nome (testes).</summary>
        public static string LastNamed;

        public void PlayAtPoint(AudioClip clip, Vector3 pos)
        {
            if (clip == null) return;
            AudioSource.PlayClipAtPoint(clip, pos, GameSettings.SfxGain);
        }

        public void PlayMusic(AudioClip clip)
        {
            if (clip == null || _musicSource == null) return;
            StopBattleMusic();
            _musicSource.volume = GameSettings.MusicGain;
            if (_musicSource.clip == clip && _musicSource.isPlaying) return;
            _musicSource.Stop();
            _musicSource.clip = clip;
            _musicSource.Play();
        }

        public void StopMusic()
        {
            StopBattleMusic();
            if (_musicSource != null && _musicSource.isPlaying)
            {
                _musicSource.Stop();
                _musicSource.clip = null;
            }
        }
    }
}
