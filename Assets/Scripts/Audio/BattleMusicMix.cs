using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Volume de cada camada da música ao longo da batalha. Só a conta, sem som: o relógio vem de fora
    /// (dspTime), então a câmera lenta e o framerate não mudam o tempo da mistura.
    /// </summary>
    public class BattleMusicMix
    {
        public const int Layers = 3;   // fundo, sopros, percussão

        private readonly BattleMusicProfile _profile;
        private readonly float[] _from = { 1f, 1f, 1f };
        private MusicMix _to = new MusicMix(1f, 1f, 1f, 0f);
        private double _start, _introUntil = -1, _endStart = -1;
        private bool _planWaits;   // o planejamento chegou durante a introdução

        public BattleMusicMix(BattleMusicProfile profile) { _profile = profile; }

        /// <summary>A batalha acabou: a música está sumindo ou já sumiu.</summary>
        public bool Ending => _endStart >= 0;
        public bool Silent(double now) => Ending && now - _endStart >= _profile.endFadeSeconds;

        public void Set(MusicState state, double now)
        {
            Settle(now);
            switch (state)
            {
                case MusicState.Intro:
                    _to = new MusicMix(1f, 1f, 1f, 0f);
                    _start = now;
                    _introUntil = now + _profile.introSeconds;
                    _planWaits = false;
                    break;
                case MusicState.Planejamento:
                    if (now < _introUntil) _planWaits = true;
                    else Go(_profile.planejamento, now);
                    break;
                case MusicState.Iniciativa: Go(_profile.iniciativa, now); break;
                case MusicState.Acoes: Go(_profile.acoes, now); break;
                case MusicState.FimDeBatalha: if (!Ending) _endStart = now; break;
            }
        }

        /// <summary>Volume da camada (0 a 1) em <paramref name="now"/>.</summary>
        public float Level(int layer, double now)
        {
            Settle(now);
            float end = !Ending ? 1f : _profile.endFadeSeconds <= 0f ? 0f : 1f - Mathf.Clamp01((float)(now - _endStart) / _profile.endFadeSeconds);
            return At(layer, now) * end;
        }

        private float At(int layer, double now)
        {
            float k = _to.seconds <= 0f ? 1f : Mathf.Clamp01((float)(now - _start) / _to.seconds);
            return Mathf.Lerp(_from[layer], _to[layer], k * k * (3f - 2f * k));
        }

        /// <summary>A mistura nova sai do volume que está soando, mesmo no meio de outra.</summary>
        private void Go(MusicMix to, double now)
        {
            float a = At(0, now), b = At(1, now), c = At(2, now);
            _from[0] = a; _from[1] = b; _from[2] = c;
            _to = to;
            _start = now;
            _introUntil = -1;
            _planWaits = false;
        }

        /// <summary>Terminou a introdução com o planejamento esperando: começa a baixar no ponto certo.</summary>
        private void Settle(double now)
        {
            if (_planWaits && now >= _introUntil) Go(_profile.planejamento, _introUntil);
        }
    }
}
