using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Dia e noite na exploração (2026-12-27, Marcus: "descansar, na verdade, você passa mais ou menos 8 horas"; "vai ser algo da
    /// Exploration primeiro"). Todo frame: anda o relógio enquanto o grupo explora, acerta com o host de tempos em tempos, liga o
    /// visual da hora só na exploração e acende a luz em volta dos jogadores quando escurece.
    /// Só apresentação e relógio: nada disto entra na simulação da batalha.
    /// </summary>
    public partial class RoundManager
    {
        private float _nextClockSync;
        private string _shownClock;
        private int _lastPhase = -1;
        private readonly List<Vector4> _torchBuf = new List<Vector4>(DayNight.MaxTorches);

        /// <summary>Chamado no começo de todo Update.</summary>
        private void DayNightUpdate()
        {
            var T = Tuning.Get();
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.25f);   // um engasgo não pula meia hora
            DayNight.SetVisualActive(_exploring);
            if (_exploring)
            {
                DayNight.Advance(DayNight.HoursFor(dt, T.dayRealMinutes));
                if (RuntimeMultiplayerSession.IsHost && Time.unscaledTime >= _nextClockSync)
                {
                    _nextClockSync = Time.unscaledTime + Mathf.Max(1f, T.clockSyncSeconds);
                    PlacementSync.Instance?.HostSyncClock();
                }
            }
            DayNight.Tick(dt);
            if (_exploring)
            {
                RefreshExploreClock();
                int phase = DayNight.Current;
                if (phase != _lastPhase) { _lastPhase = phase; RefreshExplore(); }   // virou noite: o aviso das feras aparece na barra
            }
            UpdateTorches();
        }

        /// <summary>Todas as máquinas: todos descansaram na exploração e as 8 horas passaram.</summary>
        public void OnRestClockPassed()
        {
            _hud?.Log($"<color=#227446>☾</color> O grupo todo descansou: passaram {ExploreRules.RestHours} horas. Agora é {DayNight.Label(DayNight.Hour)}.");
            RefreshExplore();
        }

        /// <summary>O relógio da barra da exploração (só troca o texto, sem redesenhar a barra).</summary>
        private void RefreshExploreClock()
        {
            if (_hud == null) return;
            string c = DayNight.Label(DayNight.ShownHour);
            if (c == _shownClock) return;
            _shownClock = c;
            _hud.SetExploreClock(c);
        }

        /// <summary>Luz em volta de cada jogador vivo quando escurece (a minha primeiro; no máximo quatro).</summary>
        private void UpdateTorches()
        {
            _torchBuf.Clear();
            if (DayNight.ShownDarkness > 0.01f && _grid != null && _units != null)
            {
                var a = _grid.AnchorToWorldCenter(Vector2Int.zero, 1);
                var b = _grid.AnchorToWorldCenter(Vector2Int.right, 1);
                a.y = b.y = 0f;
                float cell = Mathf.Max(0.05f, (b - a).magnitude);
                float radius = cell * Mathf.Max(0.5f, Tuning.Get().torchRadiusTiles);
                var mine = LocalPlayerUnit();
                if (mine != null && !mine.IsDead) Add(mine);
                foreach (var u in _units)
                {
                    if (_torchBuf.Count >= DayNight.MaxTorches) break;
                    if (u == null || u == mine || u.IsDead || BeastAI.Controls(u)) continue;
                    Add(u);
                }
                void Add(Unit u)
                {
                    var p = u.transform.position + Vector3.up * cell * 0.8f;   // à altura da mão, para iluminar o chão em volta
                    _torchBuf.Add(new Vector4(p.x, p.y, p.z, radius));
                }
            }
            DayNight.SetTorches(_torchBuf);
        }
    }
}
