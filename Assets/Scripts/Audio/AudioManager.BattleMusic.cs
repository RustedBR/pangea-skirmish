using UnityEngine;
using UnityEngine.Audio;

namespace PangeaSkirmish
{
    /// <summary>
    /// Música dinâmica da batalha: um clipe por estado. As trocas são agendadas no relógio do áudio
    /// (dspTime + PlayScheduled) para a próxima batida, então não dependem de Time.timeScale nem do framerate.
    /// Uma fonte à parte dá o toque do golpe; o snapshot "Reacao" do mixer é o passa-baixa.
    /// </summary>
    public partial class AudioManager
    {
        private const string ProfilePath = "Audio/BattleMusicProfile";
        private const string MixerPath = "Audio/BattleMusic";
        private const string ClipsPath = "Audio/Local/";
        private const double Lead = 0.05;   // folga mínima para o PlayScheduled

        /// <summary>Uma fonte e o que ela está tocando.</summary>
        private class Voice
        {
            public AudioSource source;
            public AudioClip clip;
            public double start;        // dspTime em que entra
            public int startSample;

            public int Sample(double now) => now > start && source.isPlaying ? source.timeSamples : startSample;
            public void Stop() { source.Stop(); source.clip = null; clip = null; }
        }

        private BattleMusicProfile _profile;
        private AudioMixer _mixer;
        private AudioSource _stingerSource;
        private AudioClip _clipIntro, _clipInit, _clipPlan, _clipActions, _clipHit;
        private Voice _current, _next, _previous;   // tocando, agendada, saindo
        private float _fadeIn, _nextFade;           // duração da entrada da atual e da agendada
        private int _actionsSample;                 // onde as ações pararam
        private int _actionsStopSample;
        private double _endStart = -1;              // fim de batalha: começo do fade-out
        private bool _battle;

        /// <summary>Assume a música na batalha. False = sem perfil ou sem clipes (fica a música antiga).</summary>
        public bool StartBattleMusic()
        {
            StopBattleMusic();
            _profile = Resources.Load<BattleMusicProfile>(ProfilePath);
            _clipIntro = Resources.Load<AudioClip>(ClipsPath + "intro");
            _clipInit = Resources.Load<AudioClip>(ClipsPath + "iniciativa");
            _clipPlan = Resources.Load<AudioClip>(ClipsPath + "planejamento");
            _clipActions = Resources.Load<AudioClip>(ClipsPath + "acoes");
            _clipHit = Resources.Load<AudioClip>(ClipsPath + "ataque");
            if (_profile == null || _clipPlan == null || _clipInit == null || _clipActions == null) return false;
            foreach (var c in new[] { _clipIntro, _clipInit, _clipPlan, _clipActions, _clipHit })
                if (c != null) c.LoadAudioData();

            if (_current == null) { _current = NewVoice(); _next = NewVoice(); _previous = NewVoice(); }
            if (_stingerSource == null) _stingerSource = NewMusicSource();
            _mixer = Resources.Load<AudioMixer>(MixerPath);
            var groups = _mixer != null ? _mixer.FindMatchingGroups("Musica") : null;
            var group = groups != null && groups.Length > 0 ? groups[0] : null;
            if (group == null) Debug.LogWarning("[Musica] mixer BattleMusic sem o grupo Musica: sem filtro na reação.");
            _current.source.outputAudioMixerGroup = _next.source.outputAudioMixerGroup =
                _previous.source.outputAudioMixerGroup = _stingerSource.outputAudioMixerGroup = group;

            _musicSource.Stop();   // a música do menu
            _musicSource.clip = null;
            _actionsSample = 0;
            _endStart = -1;
            _battle = true;
            RoundManager.OnMusicState += OnMusicState;
            return true;
        }

        public void StopBattleMusic()
        {
            RoundManager.OnMusicState -= OnMusicState;
            if (!_battle) return;
            _battle = false;
            Snapshot("Normal", 0f);
            _current.Stop();
            _next.Stop();
            _previous.Stop();
            _stingerSource.Stop();
        }

        private AudioSource NewMusicSource()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            return s;
        }

        private Voice NewVoice() => new Voice { source = NewMusicSource() };

        private void OnMusicState(MusicState state)
        {
            switch (state)
            {
                case MusicState.Intro: Request(_clipIntro != null ? _clipIntro : _clipPlan); break;
                case MusicState.Iniciativa: Request(_clipInit); break;
                case MusicState.Planejamento: Request(_clipPlan); break;
                case MusicState.Acoes: Request(_clipActions); break;
                case MusicState.ReacaoInicio: Snapshot("Reacao", _profile.reactionFilterSeconds); break;
                case MusicState.ReacaoFim: Snapshot("Normal", _profile.reactionFilterSeconds); break;
                case MusicState.Ataque:
                    if (_clipHit != null) _stingerSource.PlayOneShot(_clipHit, GameSettings.MusicGain * _profile.stingerVolume);
                    break;
                case MusicState.FimDeBatalha:
                    _next.Stop();
                    _endStart = AudioSettings.dspTime;
                    break;
            }
        }

        private void Snapshot(string name, float seconds)
        {
            var snap = _mixer != null ? _mixer.FindSnapshot(name) : null;
            if (snap != null) snap.TransitionTo(seconds);
        }

        /// <summary>Agenda a troca para o clipe pedido (a última chamada vale).</summary>
        private void Request(AudioClip clip)
        {
            double now = AudioSettings.dspTime;
            Promote(now);
            _next.Stop();   // cancela o que ainda não entrou

            bool ended = _endStart >= 0;
            bool silent = ended || _current.clip == null || (!_current.source.isPlaying && now > _current.start);
            if (ended) { _current.Stop(); _previous.Stop(); _endStart = -1; }
            if (!silent && _current.clip == clip) return;

            double at = now + Lead;
            float fade = silent ? 0f : _profile.crossfadeSeconds;
            if (!silent)
            {
                int sample = _current.Sample(now);
                // Negativo = a atual ainda não entrou (Intro e Planejamento chegam no mesmo quadro).
                double pos = (double)sample / _current.clip.frequency - System.Math.Max(0, _current.start - now);
                double length = (double)_current.clip.samples / _current.clip.frequency;
                double wait;
                if (_current.clip == _clipIntro && clip == _clipPlan)
                {
                    // A intro termina sozinha e o planejamento entra colado, sem crossfade.
                    wait = System.Math.Max(0, length - pos);
                    fade = 0f;
                }
                else
                {
                    double beat = 60.0 / _profile.bpm;
                    wait = beat - pos % beat;
                    if (wait < Lead) wait += beat;
                    // A volta do loop é a batida zero.
                    if (pos + wait > length && length - pos >= Lead) wait = length - pos;
                }
                at = now + System.Math.Max(wait, fade > 0f ? Lead : 0);
                if (_current.clip == _clipActions)
                    _actionsStopSample = (int)((sample + (at - now) * _clipActions.frequency) % _clipActions.samples);
            }

            _next.clip = clip;
            _next.start = at;
            _next.startSample = clip == _clipActions ? Mathf.Clamp(_actionsSample, 0, clip.samples - 1) : 0;
            _nextFade = fade;
            var s = _next.source;
            s.clip = clip;
            s.loop = clip != _clipIntro;
            s.volume = fade > 0f ? 0f : GameSettings.MusicGain;
            s.timeSamples = _next.startSample;
            s.PlayScheduled(at);
            if (silent) Promote(at);   // nada tocando: já é a atual, para a próxima troca não a cancelar
        }

        /// <summary>Chegou a hora da agendada: ela vira a atual e a atual passa a sair.</summary>
        private void Promote(double now)
        {
            if (_next.clip == null || now < _next.start) return;
            if (_current.clip == _clipActions) _actionsSample = _actionsStopSample;
            _previous.Stop();
            var free = _previous;
            _previous = _current;
            _current = _next;
            _next = free;
            _fadeIn = _nextFade;
        }

        private void Update()
        {
            if (!_battle) return;
            double now = AudioSettings.dspTime;
            Promote(now);
            float gain = GameSettings.MusicGain;
            float k = _fadeIn <= 0f ? 1f : Mathf.Clamp01((float)(now - _current.start) / _fadeIn);
            float end = 1f;
            if (_endStart >= 0)
                end = _profile.endFadeSeconds <= 0f ? 0f : 1f - Mathf.Clamp01((float)(now - _endStart) / _profile.endFadeSeconds);

            if (_next.clip != null) _next.source.volume = _nextFade > 0f ? 0f : gain;
            _current.source.volume = gain * k * end;
            if (_previous.clip != null)
            {
                _previous.source.volume = gain * (1f - k) * end;
                if (k >= 1f) _previous.Stop();
            }
            if (end <= 0f) { _current.Stop(); _previous.Stop(); }
        }
    }
}
