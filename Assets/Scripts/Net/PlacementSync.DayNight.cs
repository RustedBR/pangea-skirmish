// Net/PlacementSync.DayNight.cs
// Relógio do dia na exploração (2026-12-27, Marcus). O relógio só anda sozinho na exploração; cada máquina anda o seu
// (DayNight.Advance) e o host, de tempos em tempos, manda a hora oficial para todos acertarem. Acampar (votação) e descer já
// levam a hora no próprio RPC (PlacementSync.cs). A hora não entra na simulação da batalha: só no orçamento das feras, que o
// host calcula com o relógio dele.
//
// Descansar sozinho (ação da exploração): o relógio é um só para o grupo, então as 8 horas só passam quando TODOS os vivos
// tiverem descansado nesta camada (jogando sozinho, é na hora). Até lá cada descanso leva só os 8 s da ação.

using System.Collections.Generic;
using Unity.Netcode;

namespace PangeaSkirmish
{
    public partial class PlacementSync
    {
        private readonly HashSet<uint> _hostRestFinished = new HashSet<uint>();
        private bool _hostRestClockPassed;

        /// <summary>Host: manda a hora oficial para todos (exploração).</summary>
        public void HostSyncClock()
        {
            if (!IsServer) return;
            ClockClientRpc(DayNight.Hour);
        }

        [ClientRpc]
        private void ClockClientRpc(float clock)
        {
            if (IsServer) return;   // o host já está na hora dele
            DayNight.SetHour(clock);
        }

        private void ClearHostRestClock() { _hostRestFinished.Clear(); _hostRestClockPassed = false; }

        /// <summary>Host: alguém terminou o "Descansar" da exploração.</summary>
        private void HostRestFinished(uint unitId)
        {
            if (!IsServer) return;
            _hostRestFinished.Add(unitId);
            HostTryRestClock();
        }

        /// <summary>Host: se todos os vivos presentes já descansaram, passam as 8 horas.</summary>
        private void HostTryRestClock()
        {
            if (_hostRestClockPassed || _hostRestFinished.Count == 0) return;
            foreach (var id in Voters())
            {
                var v = UnitRegistry.Get(id);
                if (v != null && !v.IsDead && Present(id) && !_hostRestFinished.Contains(id)) return;   // ainda falta alguém
            }
            _hostRestClockPassed = true;
            RestClockClientRpc(DayNight.Wrap(DayNight.Hour + ExploreRules.RestHours));
        }

        [ClientRpc]
        private void RestClockClientRpc(float clock)
        {
            DayNight.SetHourFastForward(clock);
            if (_round != null) _round.OnRestClockPassed();
        }
    }
}
