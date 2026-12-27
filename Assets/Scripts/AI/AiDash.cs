// AI/AiDash.cs
// O Dash da IA conferido na hora de usar (2026-12-25, Marcus: "A IA tentou usar algumas magias de dash muito erradas").
// O plano do round sai uma vez só, com cada um onde ESTAVA. Quando chega a vez do Dash o inimigo já andou, já está no alcance da arma, ou
// uma aliada parou no meio do caminho: a fera pulava para o lugar velho, passava do alvo ou pagava por um Dash de zero células.
// Jogo (RoundManager) e simulador da IA (SimExecutor) chamam Decide, a mesma conta, antes de cobrar a magia. Só inteiros e ordem fixa:
// igual em toda máquina do lockstep. Não vale para o jogador: ele mira, ele decide.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>O que a IA faz com o Dash planejado quando chega a hora dele.</summary>
    public enum DashUse : byte
    {
        Keep,     // vai como planejado
        Aim,      // vai, mirando outra célula
        Strike,   // já alcança alguém: golpeia em vez de gastar Mana para colar
        Walk,     // daqui o Dash não ajuda: anda até lá pelo caminho de verdade
        Skip,     // não serve para nada: sai da fila sem custo
    }

    public static class AiDash
    {
        /// <summary>Quem vai dar o Dash, na hora de dar.</summary>
        public struct Ask
        {
            public Vector2Int From, Aim;
            public int Fp, Reach, Range, Step;
            /// <summary>Alcance da arma de uma âncora até o inimigo i, com o terreno alto. null = <see cref="Range"/> em todo lugar.</summary>
            public Func<Vector2Int, int, int> RangeTo;
            /// <summary>Conjurador ou Suporte: o Dash dele é sempre fuga.</summary>
            public bool Frail;
            /// <summary>HP baixo: se a mira afasta do inimigo mais perto, é fuga.</summary>
            public bool Low;
            /// <summary>Tem Impacto: bater em alguém no caminho causa dano.</summary>
            public bool Impact;
            /// <summary>Vale trocar o Dash por um golpe (<see cref="StrikeFits"/>); senão ele só sai da fila e o golpe planejado depois entra agora.</summary>
            public bool Strikes;
        }

        /// <summary>Um golpe de <paramref name="strike"/> ações no lugar do Dash cabe? Rápido como o Dash, sim; mais lento, só se não vinha outro golpe depois (em qualquer lugar da fila) e o round ainda tem tempo.</summary>
        public static bool StrikeFits(int strike, int dash, bool strikeLater, int ticksLeft) => strike <= Mathf.Max(1, dash) || (!strikeLater && strike <= ticksLeft);

        /// <summary>
        /// Um golpe mais lento entrou no lugar do Dash: quantas ações do começo da fila ainda COMEÇAM no round? O resto sai. A última pode passar para o
        /// seguinte, como em qualquer plano: a fera ocupada planeja o que sobra (2026-12-27; antes ela era cortada e a fera acabava parada). <paramref name="ticks"/>: duração da ação i da fila, já com o golpe na frente.
        /// </summary>
        public static int KeepInRound(int count, int ticksLeft, Func<int, int> ticks)
        {
            int used = 0;
            for (int i = 0; i < count; i++) { if (used >= ticksLeft) return Mathf.Max(1, i); used += ticks(i); }
            return count;
        }

        /// <summary>
        /// <paramref name="foes"/>: inimigos vivos em ordem de id. <paramref name="foeBody"/>: o corpo de índice i do <paramref name="world"/> é inimigo?
        /// <paramref name="covered"/>: o tiro daqui até o inimigo i para numa cobertura? <paramref name="far"/>: passos que faltam por terra de uma âncora até
        /// colar no inimigo i. Devolve também a mira nova (Aim) e o inimigo de quem se trata (−1 = nenhum).
        /// </summary>
        public static DashUse Decide(in Ask q, IDashWorld world, List<(Vector2Int at, int fp)> foes, Func<int, bool> foeBody, Func<int, bool> covered,
                                     Func<Vector2Int, int, int> far, out Vector2Int aim, out int foe)
        {
            aim = q.Aim; foe = -1;
            var rangeTo = q.RangeTo; int range = q.Range, fp = q.Fp;
            int Range(Vector2Int a, int i) => rangeTo != null ? rangeTo(a, i) : range;
            bool Lands(Vector2Int a) { for (int i = 0; i < foes.Count; i++) if (SimRules.Gap(a, fp, foes[i].at, foes[i].fp) <= Range(a, i)) return true; return false; }
            int now = int.MaxValue, hit = -1, hitGap = int.MaxValue;
            for (int i = 0; i < foes.Count; i++)
            {
                int g = SimRules.Gap(q.From, q.Fp, foes[i].at, foes[i].fp);
                if (g < now) { now = g; foe = i; }
                if (g < hitGap && g <= Range(q.From, i) && (g <= 1 || !covered(i))) { hit = i; hitGap = g; }
            }
            var plan = DashRule.Trace(q.From, q.Aim, q.Fp, q.Reach, world);
            bool rams = plan.Blocker >= 0 && foeBody(plan.Blocker);
            int after = plan.Moved ? NearestGap(plan.End, q.Fp, foes) : now;
            if (foe < 0 || q.Frail) return plan.Moved || rams ? DashUse.Keep : DashUse.Skip;
            if (q.Low && SimRules.Gap(q.Aim, q.Fp, foes[foe].at, foes[foe].fp) > now)
            {   // fuga pela intenção, não pelo resultado: se o caminho fechou ou há outro inimigo do lado de lá, nunca vira investida
                if (plan.Moved && after > now) return DashUse.Keep;
                if (hit < 0) return DashUse.Skip;
                foe = hit; return q.Strikes ? DashUse.Strike : DashUse.Skip;
            }
            if (q.Impact && rams) return DashUse.Keep;
            if (hit >= 0) { foe = hit; return q.Strikes ? DashUse.Strike : DashUse.Skip; }
            if (plan.Moved && Lands(plan.End)) return DashUse.Keep;   // de onde ele para já alcança alguém

            // O plano ficou velho: a célula colada no inimigo mais perto que a reta alcança, com o menor trajeto.
            var f = foes[foe]; int bd = int.MaxValue, bm = 0; bool found = false; var best = q.From;
            for (int x = f.at.x - q.Fp; x <= f.at.x + f.fp; x++)
            for (int y = f.at.y - q.Fp; y <= f.at.y + f.fp; y++)
            {
                if (x != f.at.x - q.Fp && x != f.at.x + f.fp && y != f.at.y - q.Fp && y != f.at.y + f.fp) continue;   // só a volta
                int dx = Mathf.Abs(x - q.From.x), dy = Mathf.Abs(y - q.From.y), d = Mathf.Max(dx, dy), m = dx + dy;
                if (d == 0 || d > q.Reach || d > bd || (d == bd && m >= bm)) continue;
                var a = new Vector2Int(x, y);
                if (!world.CellFree(a, q.Fp) || world.BodyAt(a, q.Fp) >= 0 || DashRule.Trace(q.From, a, q.Fp, q.Reach, world).End != a) continue;
                found = true; best = a; bd = d; bm = m;
            }
            if (found) { aim = best; return DashUse.Aim; }

            // Não cola: vale se encurta um bom pedaço do caminho (o planejado, que pode contornar uma parede, ou direto para ele).
            var charge = DashRule.Trace(q.From, f.at, q.Fp, q.Reach, world);
            int left = far(q.From, foe), byPlan = plan.Moved ? far(plan.End, foe) : left, byCharge = charge.Moved ? far(charge.End, foe) : left;
            int gain = left - Mathf.Min(byPlan, byCharge);
            if (gain < Mathf.Max(1, q.Step / 2)) return DashUse.Walk;
            if (byPlan <= byCharge) return DashUse.Keep;
            aim = f.at;
            return DashUse.Aim;
        }

        private static int NearestGap(Vector2Int a, int fp, List<(Vector2Int at, int fp)> foes)
        {
            int best = int.MaxValue;
            for (int i = 0; i < foes.Count; i++) best = Mathf.Min(best, SimRules.Gap(a, fp, foes[i].at, foes[i].fp));
            return best;
        }

        /// <summary>Conjurador e Suporte só usam o Dash para fugir (CandidateGen). Sem papel definido, decide pela ficha.</summary>
        public static bool Frail(int aiRole, float intel, float str)
        {
            var r = aiRole != 0 ? (BeastRole)aiRole : intel > str ? BeastRole.Caster : BeastRole.Brute;
            return r == BeastRole.Caster || r == BeastRole.Support;
        }

        // ---------------------------------------------------------------- jogo

        private static readonly List<Unit> _foeUnits = new List<Unit>();
        private static readonly List<(Vector2Int at, int fp)> _foes = new List<(Vector2Int, int)>();

        /// <summary>
        /// Confere o Dash que está na frente da fila de <paramref name="u"/> (unidade da IA) e acerta a fila: muda a mira, troca por um golpe ou por uma
        /// andada, ou tira. Chamar ANTES de cobrar. <paramref name="ticksLeft"/>: ações que ela ainda tem no round. Devolve o que fez e com quem.
        /// </summary>
        public static DashUse Apply(Unit u, List<Unit> units, GridManager grid, SpellField field, int ticksLeft, out Unit foe)
        {
            foe = null;
            var q = u.queue[0]; var s = q.Spell.Def; int fp = u.stats.Footprint, step = Mathf.Max(1, u.EffectiveMoveStep);
            _foeUnits.Clear(); _foes.Clear();
            foreach (var o in units) if (o != null && o != u && !o.IsDead && o.IsHostileTo(u)) _foeUnits.Add(o);
            _foeUnits.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            foreach (var o in _foeUnits) _foes.Add((o.anchor, o.stats.Footprint));
            var ask = new Ask
            {
                From = u.anchor, Aim = q.Spell.TargetTile, Fp = fp, Reach = SpellResolver.Reach(u, s), Range = u.EffectiveAttackRange, RangeTo = (a, i) => u.RangeTo(a, _foes[i].at, _foes[i].fp), Step = step,
                Frail = Frail(u.aiRole, u.stats.INT, u.stats.STR), Low = u.currentHP * 100 < u.stats.MaxHP * Tuning.Get().aiRetreatHpPct,
                Impact = s.BoostLevel(SpellBoost.Impact) > 0, Strikes = StrikeFits(TickRules.Duration(u, ActionType.Attack, false), q.Duration, u.queue.FindIndex(1, a => a.Type == ActionType.Attack) >= 0, ticksLeft),
            };
            var use = Decide(ask, new GameDashWorld(u, units, grid, field), _foes, i => units[i].IsHostileTo(u),
                             i => grid != null && ShotLine.Blocked(grid, u.anchor, fp, _foes[i].at, _foes[i].fp).HasValue,
                             (a, i) => Far(grid, a, fp, i), out var aim, out int k);
            if (k >= 0) foe = _foeUnits[k];
            switch (use)
            {
                case DashUse.Aim:
                    var sp = q.Spell; sp.TargetTile = aim; sp.TargetUnit = null; q.Spell = sp;
                    break;
                case DashUse.Strike:
                    u.queue[0] = new QueuedAction { Type = ActionType.Attack, Duration = TickRules.Duration(u, ActionType.Attack, false),
                                                    Attack = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = foe, TargetTile = foe.anchor } };
                    if (u.queue[0].Duration > q.Duration)
                    {
                        int keep = KeepInRound(u.queue.Count, ticksLeft, i => u.queue[i].Remaining);
                        u.queue.RemoveRange(keep, u.queue.Count - keep);
                    }
                    break;
                case DashUse.Walk:
                    bool Stands(Vector2Int a) => grid == null || (grid.Stands(a, fp) && !grid.TopBars(u.anchor, a, fp));
                    var way = WalkRoute.Closest(u.anchor, foe.anchor, u.anchor, step, step, Stands, a => !Taken(units, u, a, fp), (a, b) => grid == null || grid.CanStepBetween(a, b),
                                                a => Far(grid, a, fp, k));
                    if (way == null) { u.queue.RemoveAt(0); return DashUse.Skip; }
                    u.queue[0] = new QueuedAction { Type = ActionType.Move, Dest = way[way.Count - 1], Duration = TickRules.Duration(u, ActionType.Move, false) };
                    break;
                case DashUse.Skip:
                    u.queue.RemoveAt(0);
                    break;
            }
            return use;
        }

        /// <summary>Passos por terra até colar no inimigo i (o mesmo campo da busca da IA); sem grade, em linha reta.</summary>
        private static int Far(GridManager grid, Vector2Int a, int fp, int i) =>
            grid == null ? Mathf.Max(0, SimRules.Gap(a, fp, _foes[i].at, _foes[i].fp) - 1) : SoldierAI.TerrainOf(grid).GoalDist(a, _foes[i].at, _foes[i].fp, fp);

        private static bool Taken(List<Unit> units, Unit self, Vector2Int a, int fp)
        {
            foreach (var o in units) if (o != null && o != self && !o.IsDead && GridManager.FootprintsOverlap(o.anchor, o.stats.Footprint, a, fp)) return true;
            return false;
        }
    }
}
