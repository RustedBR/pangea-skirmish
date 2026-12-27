// AI/Sim/SimDash.cs
// O mundo do Dash para o simulador e a busca da IA (2026-12-20): terreno em cache (SimTerrain), Muralhas (SimField) e,
// quando se quer, os corpos do estado simulado. A regra em si é DashRule.Trace — a mesma do jogo.

using UnityEngine;

namespace PangeaSkirmish
{
    public sealed class SimDashWorld : IDashWorld
    {
        private SimState _s;
        private int _self;
        private bool _bodies;
        private Vector2Int _from;

        /// <summary>Aponta o mundo para um estado. <paramref name="withBodies"/>: no round simulado os corpos barram; no
        /// planejamento não se sabe onde eles vão estar, então só terreno e Muralha contam.</summary>
        public SimDashWorld Set(SimState s, int self, bool withBodies, Vector2Int? from = null)
        {
            _s = s; _self = self; _bodies = withBodies; _from = from ?? s.Units[self].Anchor;
            return this;
        }

        public int MaxStepClimb => _s.Shared.Consts.MaxStepClimb;

        public int BodyAt(Vector2Int anchor, int fp)
        {
            if (!_bodies) return -1;
            for (int i = 0; i < _s.Count; i++)
            {
                if (i == _self) continue;
                var e = _s.Units[i];
                if (!e.IsDead && SimRules.Overlap(e.Anchor, e.Fp, anchor, fp)) return i;
            }
            return -1;
        }

        public bool CellFree(Vector2Int anchor, int fp) =>
            _s.Shared.Terrain.InBounds(anchor, fp) && !_s.Shared.Terrain.WallBars(_from, anchor, fp) && !_s.Field.WallBars(_from, anchor, fp);

        public int AvgHeight(Vector2Int anchor, int fp) => _s.Shared.Terrain.AvgHeight(anchor, fp);
    }

    public static class SimDash
    {
        /// <summary>Alcance do Dash do simulador (SpellResolver.Reach, caso Leap): passo de andada × multiplicador da magia.</summary>
        public static int LeapReach(int moveStep, SpellDef def) => Mathf.Max(1, Mathf.RoundToInt(moveStep * def.multiplier));

        /// <summary>Onde o Dash mirado em <paramref name="aim"/> para, só com terreno e Muralha (sem corpos).</summary>
        public static DashTrace Plan(SimDashWorld w, SimState s, int self, Vector2Int from, Vector2Int aim, int fp, int reach)
            => DashRule.Trace(from, aim, fp, reach, w.Set(s, self, false, from));

        /// <summary>
        /// Onde a unidade <paramref name="self"/> fica depois de uma ação da fila que veio do round anterior, partindo de
        /// <paramref name="at"/>: andada no destino; Dash pela DashRule (terreno e Muralha, sem corpos); Passo do vento no
        /// ponto mirado; outras ações não mudam o lugar.
        /// </summary>
        public static Vector2Int AfterQueued(SimDashWorld w, SimState s, int self, Vector2Int at, in SimQueueItem q)
        {
            if (q.Type == ActionType.Move) return q.Dest;
            if (q.Type != ActionType.Spell || q.Def == null) return at;
            if (q.Def.effect == SpellEffect.Teleport) return q.TargetTile;
            if (q.Def.effect != SpellEffect.Leap) return at;
            var u = s.Units[self];
            return Plan(w, s, self, at, q.TargetTile, u.Fp, LeapReach(u.MoveStep(s.Field), q.Def)).End;
        }
    }
}
