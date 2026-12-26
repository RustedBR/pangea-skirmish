using UnityEngine;
using UnityEngine.Audio;

namespace PangeaSkirmish
{
    /// <summary>
    /// Música da batalha em camadas (2026-12-26, Marcus: "a musica precisa se misturar uma na outra"): a mesma
    /// música em três arquivos do mesmo tamanho, agendados para o mesmo instante e em loop. Nenhuma camada para
    /// ou volta ao começo; cada momento da batalha só muda os volumes (BattleMusicMix). Golpes não têm música.
    /// O snapshot "Reacao" do mixer é o passa-baixa da janela de reação.
    /// </summary>
    public partial class AudioManager
    {
        private const string ProfilePath = "Audio/BattleMusicProfile";
        private const string MixerPath = "Audio/BattleMusic";
        private const string ClipsPath = "Audio/Local/";
        private const double Lead = 0.1;   // folga para as três camadas entrarem juntas
        private static readonly string[] LayerNames = { "camada_fundo", "camada_sopros", "camada_percussao" };

        private BattleMusicProfile _profile;
        private AudioMixer _mixer;
        private AudioSource[] _layers;
        private BattleMusicMix _mix;
        private bool _battle;

        /// <summary>Assume a música na batalha. False = sem perfil ou sem as camadas (fica a música antiga).</summary>
        public bool StartBattleMusic()
        {
            StopBattleMusic();
            _profile = Resources.Load<BattleMusicProfile>(ProfilePath);
            var clips = new AudioClip[LayerNames.Length];
            for (int i = 0; i < clips.Length; i++)
            {
                clips[i] = Resources.Load<AudioClip>(ClipsPath + LayerNames[i]);
                if (_profile == null || clips[i] == null) return false;
                if (clips[i].samples != clips[0].samples) { Debug.LogWarning($"[Musica] {LayerNames[i]} tem outro tamanho: as camadas sairiam do lugar no loop."); return false; }
            }

            if (_layers == null)
            {
                _layers = new AudioSource[clips.Length];
                for (int i = 0; i < clips.Length; i++)
                {
                    var s = _layers[i] = gameObject.AddComponent<AudioSource>();
                    s.playOnAwake = false;
                    s.loop = true;
                    s.priority = 0;   // com muitos sons ao mesmo tempo, nenhuma camada pode ser cortada
                }
            }
            _mixer = Resources.Load<AudioMixer>(MixerPath);
            var groups = _mixer != null ? _mixer.FindMatchingGroups("Musica") : null;
            var group = groups != null && groups.Length > 0 ? groups[0] : null;
            if (group == null) Debug.LogWarning("[Musica] mixer BattleMusic sem o grupo Musica: sem filtro na reação.");
            for (int i = 0; i < clips.Length; i++)
            {
                clips[i].LoadAudioData();
                _layers[i].clip = clips[i];
                _layers[i].outputAudioMixerGroup = group;
            }

            _musicSource.Stop();   // a música do menu
            _musicSource.clip = null;
            _mix = null;
            _battle = true;
            RoundManager.OnMusicState += OnMusicState;
            return true;
        }

        public void StopBattleMusic()
        {
            RoundManager.OnMusicState -= OnMusicState;
            if (!_battle) return;
            _battle = false;
            _mix = null;
            Snapshot("Normal", 0f);
            foreach (var s in _layers) { s.Stop(); s.clip = null; }
        }

        /// <summary>O evento é estático e o Play entra sem recarregar o domínio: sem isto o objeto da partida anterior continuaria inscrito.</summary>
        private void OnDestroy() => RoundManager.OnMusicState -= OnMusicState;

        private void OnMusicState(MusicState state)
        {
            if (state == MusicState.ReacaoInicio) { Snapshot("Reacao", _profile.reactionFilterSeconds); return; }
            if (state == MusicState.ReacaoFim) { Snapshot("Normal", _profile.reactionFilterSeconds); return; }
            double now = AudioSettings.dspTime;
            if (_mix == null || (_mix.Ending && state != MusicState.FimDeBatalha))
            {   // primeira chamada (ou outra batalha depois do fim): as três entram juntas, do começo
                if (state == MusicState.FimDeBatalha) return;
                _mix = new BattleMusicMix(_profile);
                foreach (var s in _layers) { s.Stop(); s.timeSamples = 0; s.PlayScheduled(now + Lead); }
            }
            _mix.Set(state, now);
            ApplyLevels(now);
        }

        private void Snapshot(string name, float seconds)
        {
            var snap = _mixer != null ? _mixer.FindSnapshot(name) : null;
            if (snap != null) snap.TransitionTo(seconds);
        }

        private void ApplyLevels(double now)
        {
            float gain = GameSettings.MusicGain;
            for (int i = 0; i < _layers.Length; i++) _layers[i].volume = gain * _mix.Level(i, now);
        }

        private void Update()
        {
            if (!_battle || _mix == null) return;
            double now = AudioSettings.dspTime;
            ApplyLevels(now);
            if (_mix.Silent(now)) foreach (var s in _layers) if (s.isPlaying) s.Stop();
        }
    }
}
