// AI/Sim/SimPush.cs
// Rajada no simulador (2026-12-27): SpellResolver.Gust com os corpos do estado simulado. A conta é a PushRule, a mesma do jogo e da prévia.
// Quem usa: o round simulado (SimExecutor) e a geração de candidatos, que quer saber em que o alvo bate antes de escolher os incrementos.

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public static class SimPush
    {
        private static readonly List<PushBody> _b = new List<PushBody>(); private static readonly List<int> _at = new List<int>();

        /// <summary>GridManager.PushStepAt, mais a Muralha erguida dentro do round simulado: ela barra quem vem de fora e, sem altura no simulador, meio corpo fora dela já é a queda.</summary>
        public static PushStep Step(SimState s, Vector2Int start, Vector2Int at, Vector2Int next, int fp)
        {
            int on = s.Field.FreshUnder(next, fp); if (on > 0 && s.Field.FreshUnder(start, fp) == 0) return PushStep.Hit;
            var st = s.Shared.Terrain.PushStepAt(start, at, next, fp); return st == PushStep.Free && on > 0 && on < fp * fp ? PushStep.Fall : st;
        }

        /// <summary>SpellResolver.Gust. Who e Struck já vêm como índice de unidade; <paramref name="at"/> = de onde <paramref name="ci"/> conjura.</summary>
        public static List<PushMove> Moves(SimState s, int ci, Vector2Int at, SpellDef d, int target)
        {
            _b.Clear(); _at.Clear(); int by = -1, main = -1; var t = s.Units[target]; var from = t.Anchor; int tfp = t.Fp, cfp = s.Units[ci].Fp;
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i]; if (u.IsDead) continue; if (i == ci) by = _b.Count; if (i == target) main = _b.Count;
                _at.Add(i); _b.Add(new PushBody { At = i == ci ? at : u.Anchor, Fp = u.Fp, Foe = s.Shared.Hostile(i, ci), Id = u.Info.Id });
            }
            int cells = SpellResolver.PushTilesFor(d, s.Units[ci].S.INT); bool pull = d.BoostLevel(SpellBoosts.Pull) > 0;
            var hit = PushRule.Line(_b, by, at, cfp, main, from, tfp, cells, pull, d.BoostLevel(SpellBoosts.Hurricane) > 0,
                                    i => s.Shared.Terrain.ShotBlocked(from, tfp, _b[i].At, _b[i].Fp) || s.Field.BarrierOnLine(from, tfp, _b[i].At, _b[i].Fp) >= 0);
            var res = PushRule.Blow(_b, by, at, cfp, hit, cells, pull, (start, a, b, fp) => Step(s, start, a, b, fp));
            for (int k = 0; k < res.Count; k++) { var m = res[k]; m.Who = _at[m.Who]; if (m.Struck >= 0) m.Struck = _at[m.Struck]; res[k] = m; }
            return res;
        }
    }
}
