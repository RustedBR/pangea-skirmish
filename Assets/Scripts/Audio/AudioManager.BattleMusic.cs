using UnityEngine;
using UnityEngine.Audio;

namespace PangeaSkirmish
{
    /// <summary>
    /// Música dinâmica da batalha: duas fontes com crossfade em tempo real (não depende de Time.timeScale),
    /// uma terceira para o toque do golpe e o snapshot "Reacao" do mixer (passa-baixa).
    /// </summary>
    public partial class AudioManager
    {
        private const string ProfilePath = "Audio/BattleMusicProfile";
        private const string MixerPath = "Audio/BattleMusic";

        private BattleMusicProfile _profile;
        private AudioMixer _mixer;
        private AudioSource _otherSource, _stingerSource;
        private AudioClip _cutIntro, _cutInit, _cutPlan, _cutActions, _cutHit;
        private float _fade = 1f;          // 0..1: quanto o _musicSource já entrou
        private float _otherStartGain;     // ganho do que está saindo, no começo do crossfade
        private bool _battle;
        private MusicState? _afterIntro;   // estado que chegou enquanto a intro ainda tocava
        private int _actionsSample;

        /// <summary>Assume a música na batalha. False = sem perfil ou sem clipe (fica a música antiga).</summary>
        public bool StartBattleMusic()
        {
            StopBattleMusic();
            _profile = Resources.Load<BattleMusicProfile>(ProfilePath);
            if (_profile == null || _profile.clip == null) return false;
            _profile.clip.LoadAudioData();

            _cutIntro = Cut(_profile.intro, "intro");
            _cutInit = Cut(_profile.iniciativa, "iniciativa");
            _cutPlan = Cut(_profile.planejamento, "planejamento");
            _cutActions = Cut(_profile.acoes, "acoes");
            _cutHit = Cut(_profile.ataque, "ataque");

            if (_otherSource == null) _otherSource = NewMusicSource();
            if (_stingerSource == null) _stingerSource = NewMusicSource();
            _mixer = Resources.Load<AudioMixer>(MixerPath);
            var groups = _mixer != null ? _mixer.FindMatchingGroups("Musica") : null;
            var group = groups != null && groups.Length > 0 ? groups[0] : null;
            if (group == null) Debug.LogWarning("[Musica] mixer BattleMusic sem o grupo Musica: sem filtro na reação.");
            _musicSource.outputAudioMixerGroup = _otherSource.outputAudioMixerGroup = _stingerSource.outputAudioMixerGroup = group;

            _musicSource.Stop();
            _musicSource.clip = null;
            _actionsSample = 0;
            _afterIntro = null;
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
            _otherSource.Stop();
            _stingerSource.Stop();
            _musicSource.Stop();
            _musicSource.clip = null;
            _musicSource.outputAudioMixerGroup = null;
            _musicSource.loop = true;
            foreach (var c in new[] { _cutIntro, _cutInit, _cutPlan, _cutActions, _cutHit })
                if (c != null) Destroy(c);
        }

        private AudioSource NewMusicSource()
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.playOnAwake = false;
            return s;
        }

        /// <summary>Recorta o trecho num clipe próprio: o loop e a retomada ficam exatos.</summary>
        private AudioClip Cut(MusicSegment seg, string label)
        {
            var src = _profile.clip;
            int from = Mathf.Clamp(Mathf.RoundToInt(seg.start * src.frequency), 0, src.samples);
            int to = Mathf.Clamp(Mathf.RoundToInt(seg.end * src.frequency), 0, src.samples);
            if (to <= from)
            {
                Debug.LogWarning($"[Musica] trecho '{label}' ({seg.start}–{seg.end} s) fora da gravação ({src.length:0.0} s).");
                return null;
            }
            var data = new float[(to - from) * src.channels];
            if (!src.GetData(data, from))
            {
                Debug.LogWarning($"[Musica] não deu para ler '{src.name}': use Load Type = Decompress On Load.");
                return null;
            }
            var cut = AudioClip.Create("musica_" + label, to - from, src.channels, src.frequency, false);
            cut.SetData(data, 0);
            return cut;
        }

        private void OnMusicState(MusicState state)
        {
            switch (state)
            {
                case MusicState.Intro: Switch(_cutIntro, false); break;
                case MusicState.Iniciativa: _afterIntro = null; Switch(_cutInit, true); break;
                case MusicState.Planejamento:
                    // A intro toca inteira se o jogador ainda está planejando.
                    if (IntroPlaying) _afterIntro = state;
                    else Switch(_cutPlan, true);
                    break;
                case MusicState.Acoes: _afterIntro = null; Switch(_cutActions, true, _actionsSample); break;
                case MusicState.ReacaoInicio: Snapshot("Reacao", _profile.reactionFilterSeconds); break;
                case MusicState.ReacaoFim: Snapshot("Normal", _profile.reactionFilterSeconds); break;
                case MusicState.Ataque:
                    if (_cutHit != null) _stingerSource.PlayOneShot(_cutHit, GameSettings.MusicGain * _profile.stingerVolume);
                    break;
                case MusicState.FimDeBatalha: _afterIntro = null; Switch(null, false); break;
            }
        }

        private bool IntroPlaying => _musicSource.clip != null && _musicSource.clip == _cutIntro && _musicSource.isPlaying;

        private void Snapshot(string name, float seconds)
        {
            var snap = _mixer != null ? _mixer.FindSnapshot(name) : null;
            if (snap != null) snap.TransitionTo(seconds);
        }

        private void Switch(AudioClip next, bool loop, int startSample = 0)
        {
            if (next != null && _musicSource.clip == next && _musicSource.isPlaying) return;
            if (_cutActions != null && _musicSource.clip == _cutActions) _actionsSample = _musicSource.timeSamples;

            float gain = Mathf.Max(GameSettings.MusicGain, 0.0001f);
            _otherStartGain = Mathf.Clamp01(_musicSource.volume / gain);
            // As fontes trocam de papel: a atual vira a que sai.
            (_musicSource, _otherSource) = (_otherSource, _musicSource);
            _musicSource.Stop();
            _musicSource.clip = next;
            _musicSource.loop = loop;
            _musicSource.volume = 0f;
            _fade = 0f;
            if (next == null) return;
            _musicSource.timeSamples = Mathf.Clamp(startSample, 0, next.samples - 1);
            _musicSource.Play();
        }

        private void Update()
        {
            if (!_battle) return;
            if (_afterIntro.HasValue && !IntroPlaying)
            {
                var s = _afterIntro.Value;
                _afterIntro = null;
                OnMusicState(s);
            }
            float len = _profile.crossfadeSeconds;
            _fade = len <= 0f ? 1f : Mathf.Clamp01(_fade + Time.unscaledDeltaTime / len);
            float gain = GameSettings.MusicGain;
            _musicSource.volume = gain * _fade;
            _otherSource.volume = gain * _otherStartGain * (1f - _fade);
            if (_fade >= 1f && _otherSource.isPlaying) _otherSource.Stop();
        }
    }
}
