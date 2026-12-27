// AI/Sim/OpponentPolicy.cs
// Oponentes REATIVOS dentro da simulação (2026-12-06, DECISIONS): o plano dos humanos é oculto, então o simulador
// escolhe a próxima ação deles na hora em que a fila esvazia, olhando as posições SIMULADAS (não as da captura).
// Arquétipos: Agressor (mais perto), Conjurador (magia de dano/Concentrar), Defensor (cola no aliado ferido),
// Segurador (não sai do lugar), Focador (o hostil com menos vida). Feras sem plano esperto usam Agressor
// (aproximação do legado BeastAI.Plan).

using UnityEngine;

namespace PangeaSkirmish
{
    public enum OpponentArchetype : byte { Aggressor = 0, Caster = 1, Defender = 2, Holder = 3, Focuser = 4 }

    /// <summary>Política por unidade (índice de SimState.Units) + planos conhecidos (Visão arcana / rascunhos).</summary>
    public sealed class OpponentPolicySet
    {
        public OpponentArchetype[] ByIndex = new OpponentArchetype[0];
        /// <summary>Plano conhecido do oponente (rascunho visto com Visão arcana); null = política.</summary>
        public SimPlan[] FixedPlans = new SimPlan[0];

        public OpponentPolicySet Resize(int n)
        {
            if (ByIndex.Length != n) { var a = new OpponentArchetype[n]; System.Array.Copy(ByIndex, a, Mathf.Min(n, ByIndex.Length)); ByIndex = a; }
            if (FixedPlans.Length != n) { var f = new SimPlan[n]; System.Array.Copy(FixedPlans, f, Mathf.Min(n, FixedPlans.Length)); FixedPlans = f; }
            return this;
        }

        /// <summary>Padrão: Conjurador para quem tem magia de dano e INT ≥ STR; os outros Agressor.</summary>
        public static OpponentPolicySet Default(SimState s)
        {
            var p = new OpponentPolicySet().Resize(s.Count);
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                p.ByIndex[i] = u.Info.BestDamageSpell != null && u.S.INT >= u.S.STR ? OpponentArchetype.Caster : OpponentArchetype.Aggressor;
            }
            return p;
        }

        public OpponentArchetype Of(int idx) => idx >= 0 && idx < ByIndex.Length ? ByIndex[idx] : OpponentArchetype.Aggressor;
        public SimPlan FixedOf(int idx) => idx >= 0 && idx < FixedPlans.Length ? FixedPlans[idx] : null;
    }

    public static class OpponentPolicy
    {
        /// <summary>Próxima ação de <paramref name="idx"/> (sempre devolve algo: na falta, Esperar 1).</summary>
        public static SimQueueItem Next(SimState s, int idx, OpponentArchetype a)
        {
            var u = s.Units[idx];
            switch (a)
            {
                case OpponentArchetype.Holder:
                {
                    int t = NearestHostile(s, idx, out int gap);
                    if (t >= 0 && gap <= u.RangeTo(s.Consts, s.Shared.Terrain, s.Units[t])) return Attack(s, idx, t);
                    return Wait();
                }
                case OpponentArchetype.Focuser:
                    return Chase(s, idx, WeakestHostile(s, idx));
                case OpponentArchetype.Defender:
                {
                    int t = NearestHostile(s, idx, out int gap);
                    if (t >= 0 && gap <= u.RangeTo(s.Consts, s.Shared.Terrain, s.Units[t])) return Attack(s, idx, t);
                    int ally = HurtAlly(s, idx);
                    if (ally >= 0 && SimRules.Gap(u.Anchor, u.Fp, s.Units[ally].Anchor, s.Units[ally].Fp) > 1)
                        return MoveToward(s, idx, s.Units[ally].Anchor, s.Units[ally].Fp, 1);
                    return Chase(s, idx, t);
                }
                case OpponentArchetype.Caster:
                {
                    int t = NearestHostile(s, idx, out int gap);
                    var sp = u.Info.BestDamageSpell;
                    if (t >= 0 && sp != null)
                    {
                        int reach = SimRules.SpellReach(s.Consts, u, s.Field, sp);
                        if (u.Mana >= sp.ManaPart && u.Sta >= sp.StaminaPart)
                        {
                            if (gap <= SimRules.SpellReachTo(s.Consts, u, s.Field, s.Shared.Terrain, sp, u.Anchor, s.Units[t].Anchor, s.Units[t].Fp)) return Spell(s, idx, sp, t);
                            return MoveToward(s, idx, s.Units[t].Anchor, s.Units[t].Fp, reach, SpellResolver.UsesHeight(sp) ? true : (bool?)null);
                        }
                        if (u.S.MaxMana > 0 && u.Mana < u.S.MaxMana && gap > u.RangeTo(s.Consts, s.Shared.Terrain, s.Units[t])) return Concentrate(s, idx);
                    }
                    return Chase(s, idx, t);
                }
                default:
                    return Chase(s, idx, NearestHostile(s, idx, out _));
            }
        }

        private static SimQueueItem Chase(SimState s, int idx, int t)
        {
            if (t < 0) return Wait();
            var u = s.Units[idx]; var e = s.Units[t];
            if (SimRules.Gap(u.Anchor, u.Fp, e.Anchor, e.Fp) <= u.RangeTo(s.Consts, s.Shared.Terrain, e)) return Attack(s, idx, t);
            return MoveToward(s, idx, e.Anchor, e.Fp, u.AttackRange(s.Consts), !u.Info.Melee);
        }

        public static int NearestHostile(SimState s, int idx, out int bestGap)
        {
            var u = s.Units[idx]; int best = -1; bestGap = int.MaxValue;
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(idx, i)) continue;
                int g = SimRules.Gap(u.Anchor, u.Fp, e.Anchor, e.Fp);
                if (g < bestGap) { bestGap = g; best = i; }
            }
            return best;
        }

        private static int WeakestHostile(SimState s, int idx)
        {
            int best = -1; long bestKey = long.MaxValue;
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(idx, i)) continue;
                long key = e.Hp;   // centi-HP absoluto: quem cai mais rápido
                if (key < bestKey) { bestKey = key; best = i; }
            }
            return best;
        }

        private static int HurtAlly(SimState s, int idx)
        {
            int best = -1; long bestPct = 60;   // só aliado abaixo de 60%
            for (int i = 0; i < s.Count; i++)
            {
                var a = s.Units[i];
                if (i == idx || a.IsDead || s.Shared.Hostile(idx, i)) continue;
                long pct = a.Hp / Mathf.Max(1, a.S.MaxHp);   // centi/max = %
                if (pct < bestPct) { bestPct = pct; best = i; }
            }
            return best;
        }

        /// <summary>
        /// Andada para a âncora alcançável de onde falta menos para o alvo entrar no alcance <paramref name="want"/>, contado de cada casa com o terreno
        /// alto (<paramref name="ranged"/>: arma à distância ou magia; null = distância fixa, a altura não conta).
        /// </summary>
        public static SimQueueItem MoveToward(SimState s, int idx, Vector2Int target, int tfp, int want, bool? ranged = null)
        {
            var u = s.Units[idx]; var T = s.Shared.Terrain;
            int Short(Vector2Int a) => Mathf.Max(0, SimRules.Gap(a, u.Fp, target, tfp) - (ranged.HasValue ? HighGround.Range(want, ranged.Value, T.HighLevels(a, u.Fp, target, tfp)) : want));
            var r = T.ReachableMove(u.Anchor, u.MoveStep(s.Field), u.Fp);
            Vector2Int best = u.Anchor; int left = Short(u.Anchor), bestD = 0;
            if (left <= 0) return Wait();
            for (int i = 0; i < r.Length; i++)
            {
                var a = r[i];
                int f = Short(a);   // chegar mais perto que o alcance não ajuda: prefere andar menos
                int d = Mathf.Max(Mathf.Abs(a.x - u.Anchor.x), Mathf.Abs(a.y - u.Anchor.y));
                if (f < left || (f == left && d < bestD)) { best = a; left = f; bestD = d; }
            }
            if (best == u.Anchor) return Wait();
            return new SimQueueItem { Type = ActionType.Move, Dest = best, Duration = Mathf.Max(1, s.Consts.TicksMove) + Mathf.Max(0, s.Shared.Terrain.MoveGaps(u.Anchor, best, u.Fp, Mathf.Max(1, u.MoveStep(s.Field)))), TargetIdx = -1, PlanIndex = -1 };
        }

        private static SimQueueItem Attack(SimState s, int idx, int t) => new SimQueueItem
        {
            Type = ActionType.Attack, Mode = AttackMode.Unit, TargetIdx = t, TargetTile = SimRules.Center(s.Units[t].Anchor, s.Units[t].Fp),
            Duration = s.Units[idx].Info.AttackTicks, PlanIndex = -1,
        };

        private static SimQueueItem Spell(SimState s, int idx, SpellDef sp, int t)
        {
            var u = s.Units[idx];
            return new SimQueueItem
            {
                Type = ActionType.Spell, SpellId = sp.id, Def = sp, TargetIdx = t, TargetTile = s.Units[t].Anchor,
                Duration = SimRules.ActionTicks(s.Consts, u.Info, u.S, ActionType.Spell, false, sp), PlanIndex = -1,
            };
        }

        private static SimQueueItem Concentrate(SimState s, int idx)
        {
            var u = s.Units[idx];
            return new SimQueueItem { Type = ActionType.Concentrate, Duration = SimRules.ActionTicks(s.Consts, u.Info, u.S, ActionType.Concentrate, false, null), TargetIdx = -1, PlanIndex = -1 };
        }

        private static SimQueueItem Wait() => new SimQueueItem { Type = ActionType.Wait, Duration = 1, TargetIdx = -1, PlanIndex = -1 };
    }
}
