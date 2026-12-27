using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Monta a fila de uma unidade a partir de uma INTENÇÃO (GDD-016 §5): o jogador (ou a IA
    /// das feras) diz o que quer e o montador gera as andadas e os ataques que cabem no
    /// orçamento de ticks. Determinístico: só usa o estado da batalha, com desempates fixos.
    ///
    /// Todo método substitui o plano atual da unidade (ResetPlan) e devolve true se gerou
    /// alguma ação.
    /// </summary>
    public static class IntentBuilder
    {
        // ------------------------------------------------------------------ intenções

        /// <summary>Investir: vai até o alvo e gasta o tempo restante atacando.</summary>
        public static bool Charge(Unit self, Unit target, List<Unit> units, GridManager grid,
                                  int maxMoves = int.MaxValue, int maxAttacks = int.MaxValue)
        {
            if (!Begin(self, grid) || target == null || target.IsDead) return false;
            var blockers = Blockers(self, units);
            Approach(self, target, grid, blockers, maxMoves, reserveTicks: 0);
            for (int n = 0; n < maxAttacks; n++)
                if (!TryAttack(self, target)) break;
            return Finish(self);
        }

        /// <summary>
        /// Investida da fera com magias físicas (2026-11-29): defesa conforme o dano do round anterior
        /// (Pele de pedra / Escudo mágico), Salto ou Fluxo para fechar distância, e Fúria antes do golpe.
        /// Determinística (só estado da batalha, desempates fixos).
        /// </summary>
        public static bool BeastCharge(Unit self, Unit target, List<Unit> units, GridManager grid, bool hitPhysical, bool hitMagical)
        {
            if (!Begin(self, grid) || target == null || target.IsDead) return false;
            var blockers = Blockers(self, units);
            int fp = self.stats.Footprint;

            if (hitPhysical && self.stoneSkinRounds <= 0) TrySelfSpell(self, "StoneSkin");
            if (hitMagical && self.magicShieldRounds <= 0) TrySelfSpell(self, "MagicShield");

            // 2026-12-01 (Marcus): feras com pequenas diferenças por tamanho.
            // Pequena pula sempre que o alvo está fora do alcance; média/grande só quando está longe.
            bool small = self.stats.Footprint <= BeastAI.FootprintOf(BeastAI.BeastSize.Small);
            int range = self.EffectiveAttackRange;
            int moveTicks = Mathf.Max(1, TickRules.Duration(self, ActionType.Move, false));
            int walkReach = self.EffectiveMoveStep * Mathf.Max(1, self.remainingAP / moveTicks);
            int gap0 = Gap(self.plannedAnchor, fp, target);
            bool leapt = false;
            if (gap0 > range + (small ? 0 : walkReach / 2) && LeapSavesTicks(self, gap0 - range))
            {
                leapt = TryLeap(self, target, grid, blockers);
                if (!leapt && !small) TrySelfSpell(self, "Flow");
            }

            // Anda até o alcance guardando tempo para UM golpe.
            int atkCost = TickRules.Duration(self, ActionType.Attack, false);
            Approach(self, target, grid, blockers, int.MaxValue, reserveTicks: atkCost + 1);
            // Não chegou só andando: tenta o pulo (se ainda não pulou) e anda de novo, ainda guardando o golpe.
            if (!InReach(self, self.plannedAnchor, target) && !leapt && LeapSavesTicks(self, Gap(self.plannedAnchor, fp, target) - range) && TryLeap(self, target, grid, blockers))
                Approach(self, target, grid, blockers, int.MaxValue, reserveTicks: atkCost + 1);

            if (InReach(self, self.plannedAnchor, target))
            {
                // Vai chegar ao alcance neste round: Fúria se couber e golpeia ao menos uma vez.
                if (self.furyReady <= 0f) TrySelfSpell(self, "Fury");
                while (TryAttack(self, target)) { }
                // Sobra de tempo: golpes planejados (se o alvo sair, esperam ele voltar até o fim do round).
                for (int guard = 0; self.remainingAP >= atkCost && guard < 8; guard++)
                {
                    self.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = target, TargetTile = target.anchor });
                    self.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = self.plannedAttacks.Count - 1 });
                    self.RecomputeTickBudget();
                }
            }
            else
            {
                // Não alcança neste round: usa todo o tempo para chegar o mais perto possível.
                Approach(self, target, grid, blockers, int.MaxValue, reserveTicks: 0);
                while (TryWall(self, target, grid)) { }
            }
            return Finish(self);
        }

        /// <summary>
        /// Alvo no alto e fora do alcance (2026-12-27): não há como pegá-lo, então derruba a Muralha, a crista ou o objeto em que ele está
        /// (<see cref="GridManager.BreakAim"/>), sem gastar golpe no bloco que os anteriores já derrubam. Se todos caem, os golpes que sobram são nele, que desceu.
        /// false = não cabe, ele não está no alto, dá para alcançá-lo de outro lugar ou nada do que o sustenta está ao alcance.
        /// </summary>
        internal static bool TryWall(Unit self, Unit target, GridManager grid)
        {
            if (!self.CanFit(ActionType.Attack) || InReach(self, self.plannedAnchor, target)) return false;
            if (grid.WallAt(AttackShape.Center(target.anchor, target.stats.Footprint)) == null && !SoldierAI.Above(self, self.plannedAnchor, target, grid)) return false;
            var done = new List<Vector2Int>(); foreach (var a in self.plannedAttacks) if (a.Mode == AttackMode.Tile) done.Add(a.TargetTile);
            if (PerchAim(self, self.plannedAnchor, target, grid, done, out var best))
                self.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Tile, TargetTile = best });
            else if (done.Count > 0 && Gap(self.plannedAnchor, self.stats.Footprint, target) <= self.EffectiveAttackRange)
                self.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = target, TargetTile = target.anchor });
            else return false;
            self.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = self.plannedAttacks.Count - 1 });
            self.RecomputeTickBudget();
            return true;
        }

        /// <summary>A célula que esta unidade golpeia, de <paramref name="at"/>, para derrubar o que sustenta <paramref name="target"/>; <paramref name="done"/> = golpes em célula já planejados dali.</summary>
        public static bool PerchAim(Unit self, Vector2Int at, Unit target, GridManager grid, List<Vector2Int> done, out Vector2Int aim)
        {
            int fp = self.stats.Footprint, per = Mathf.Max(1, Mathf.RoundToInt(self.stats.DamagePerTile)); var w = WeaponCatalog.Get(self.weaponId); var mid = AttackShape.Center(at, fp); var lost = new Dictionary<BlockId, int>();
            List<Vector2Int> Shape(Vector2Int q) => AttackShape.Cells(w, mid, q, false);
            if (done != null) foreach (var d in done) grid.CountBlocks(Shape(d), per, lost);
            return grid.BreakAim(at, fp, target.anchor, target.stats.Footprint, self.EffectiveAttackRange + (self.IsRanged ? HighGround.MaxSteps : 0), q => self.AimRangeTo(at, q), Shape, id => lost.TryGetValue(id, out int n) ? n : 0, out aim);
        }

        internal static bool TrySelfSpell(Unit self, string id)
        {
            var s = SpellCatalog.Get(id);
            if (s == null || !self.CanFitSpell(s, out _)) return false;
            AddSpell(self, s, self.plannedAnchor);
            return true;
        }

        private static void AddSpell(Unit self, SpellDef s, Vector2Int tile)
        {
            self.plannedSpells.Add(new PlannedSpell { SpellId = s.id, Boosts = s.boosts, TargetTile = tile });
            self.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = self.plannedSpells.Count - 1 });
            self.RecomputePlannedAnchor();
            self.RecomputeTickBudget();
        }

        /// <summary>
        /// 2026-12-01 (Marcus, feedback #71): a fera só pula quando o Salto poupa pelo menos 2 ticks de andada
        /// (3 feras pulavam 20+ tiles quase todo round). Compara andar <paramref name="missing"/> tiles com
        /// pular (ticks do Salto) e andar o que sobrar.
        /// </summary>
        public const int MinLeapTicksSaved = 2;
        private static bool LeapSavesTicks(Unit self, int missing)
        {
            var s = SpellCatalog.Get("Leap");
            if (s == null || missing <= 0) return false;
            int step = Mathf.Max(1, self.EffectiveMoveStep);
            int moveTicks = Mathf.Max(1, TickRules.Duration(self, ActionType.Move, false));
            int reach = SpellResolver.Reach(self, s);
            int leapTicks = Mathf.Max(1, TickRules.Duration(self, ActionType.Spell, false, s));
            int walkAll = Mathf.CeilToInt(missing / (float)step) * moveTicks;
            int walkRest = Mathf.Max(0, Mathf.CeilToInt((missing - reach) / (float)step)) * moveTicks;
            return walkAll - (leapTicks + walkRest) >= MinLeapTicksSaved;
        }

        /// <summary>Salto até o ponto livre ao alcance mais perto do alvo.</summary>
        private static bool TryLeap(Unit self, Unit target, GridManager grid, List<Unit> blockers)
        {
            var s = SpellCatalog.Get("Leap");
            if (s == null || !self.CanFitSpell(s, out _)) return false;
            int fp = self.stats.Footprint, reach = SpellResolver.Reach(self, s);
            var from = self.plannedAnchor;
            Vector2Int best = from; int bestGap = Gap(from, fp, target);
            var world = new GameDashWorld(self, blockers, grid, SpellField.Current);
            for (int dx = -reach - fp; dx <= reach + fp; dx++)
            for (int dy = -reach - fp; dy <= reach + fp; dy++)
            {
                var a = new Vector2Int(from.x + dx, from.y + dy);
                if (ReachSearch.Chebyshev(from, a) > reach || !grid.IsAnchorInBounds(a, fp)) continue;
                bool free = true;
                foreach (var o in blockers) if (GridManager.FootprintsOverlap(a, fp, o.anchor, o.stats.Footprint)) { free = false; break; }
                if (!free) continue;
                int g = Gap(a, fp, target);
                if (!(g < bestGap || (g == bestGap && best != from && Before(a, best)))) continue;
                // Só pousa onde a reta chega (DashRule, 2026-12-20): parede, degrau, árvore ou corpo no caminho param o Dash antes.
                if (DashRule.Trace(from, a, fp, reach, world).End != a) continue;
                bestGap = g; best = a;
            }
            if (best == from) return false;
            AddSpell(self, s, best);
            return true;
        }

        /// <summary>
        /// Golpear e recuar: vai até o alvo, ataca UMA vez e gasta o resto do tempo voltando
        /// para <paramref name="endAt"/> (ou para onde estava, se null).
        /// </summary>
        public static bool HitAndRun(Unit self, Unit target, List<Unit> units, GridManager grid, Vector2Int? endAt = null)
        {
            if (!Begin(self, grid) || target == null || target.IsDead) return false;
            var blockers = Blockers(self, units);
            Vector2Int home = endAt ?? self.PlanStartAnchor;

            // Guarda tempo para o golpe: aproximar sem conseguir bater não é "golpear e recuar".
            int atkCost = TickRules.Duration(self, ActionType.Attack, false);
            Approach(self, target, grid, blockers, int.MaxValue, reserveTicks: atkCost);
            if (!TryAttack(self, target)) return Finish(self);
            // Já estava no alcance (não precisou andar)? Então "recuar" é afastar-se dos inimigos.
            if (self.plannedAnchor == home && !endAt.HasValue) FleeSteps(self, units, grid, blockers);
            else WalkToward(self, home, grid, blockers, int.MaxValue);
            return Finish(self);
        }

        /// <summary>Andar até um ponto, em quantas andadas couberem.</summary>
        public static bool MoveTo(Unit self, Vector2Int dest, List<Unit> units, GridManager grid)
        {
            if (!Begin(self, grid)) return false;
            WalkToward(self, dest, grid, Blockers(self, units), int.MaxValue);
            return Finish(self);
        }

        /// <summary>
        /// Recuar: gasta todo o movimento se afastando dos inimigos — ou indo até
        /// <paramref name="toward"/>, se informado.
        /// </summary>
        public static bool Retreat(Unit self, List<Unit> units, GridManager grid, Vector2Int? toward = null)
        {
            if (!Begin(self, grid)) return false;
            var blockers = Blockers(self, units);
            if (toward.HasValue) { WalkToward(self, toward.Value, grid, blockers, int.MaxValue); return Finish(self); }

            FleeSteps(self, units, grid, blockers);
            return Finish(self);
        }

        /// <summary>Gasta o tempo restante em andadas que aumentam a distância ao hostil mais próximo.</summary>
        private static void FleeSteps(Unit self, List<Unit> units, GridManager grid, List<Unit> blockers)
        {
            int fp = self.stats.Footprint;
            int moveCost = TickRules.Duration(self, ActionType.Move, false);
            while (self.remainingAP >= moveCost)
            {
                Vector2Int pos = self.plannedAnchor;
                int here = NearestHostileGap(self, pos, units);
                if (here == int.MaxValue) break; // sem inimigos: nada de que fugir
                Vector2Int best = pos; int bestGap = here;
                foreach (var a in grid.GetReachableAnchors(pos, self.EffectiveMoveStep, fp, blockers))
                {
                    int g = NearestHostileGap(self, a, units);
                    if (g > bestGap || (g == bestGap && best != pos && Before(a, best))) { bestGap = g; best = a; }
                }
                if (best == pos) break; // encurralada
                AddMove(self, best);
            }
        }

        // ------------------------------------------------------------------ peças

        private static bool Begin(Unit self, GridManager grid)
        {
            if (self == null || self.IsDead || grid == null) return false;
            self.ResetPlan();
            self.RecomputeTickBudget();
            return true;
        }

        private static bool Finish(Unit self)
        {
            self.RecomputeTickBudget();
            return self.actionSequence.Count > 0;
        }

        private static List<Unit> Blockers(Unit self, List<Unit> units)
        {
            var list = new List<Unit>();
            foreach (var o in units) if (o != null && o != self && !o.IsDead) list.Add(o);
            return list;
        }

        private static int Gap(Vector2Int from, int fp, Unit target) =>
            GridManager.FootprintGap(from, fp, target.anchor, target.stats.Footprint);

        /// <summary>De <paramref name="from"/> a arma chega nele, com o terreno alto?</summary>
        private static bool InReach(Unit self, Vector2Int from, Unit target) => Gap(from, self.stats.Footprint, target) <= self.RangeTo(from, target);

        /// <summary>Desempate fixo entre âncoras (x, depois y) — a ordem da lista nunca decide.</summary>
        internal static bool Before(Vector2Int a, Vector2Int b) => a.x < b.x || (a.x == b.x && a.y < b.y);

        private static int NearestHostileGap(Unit self, Vector2Int from, List<Unit> units)
        {
            int best = int.MaxValue;
            foreach (var u in units)
            {
                if (u == null || u == self || u.IsDead || !u.IsHostileTo(self)) continue;
                best = Mathf.Min(best, Gap(from, self.stats.Footprint, u));
            }
            return best;
        }

        internal static void AddMove(Unit self, Vector2Int dest)
        {
            self.plannedPath.Add(dest);
            self.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = self.plannedMoveCount });
            self.plannedMoveCount++;
            self.plannedAnchor = dest;
            self.RecomputeTickBudget();
        }

        /// <summary>Acrescenta um ataque se o alvo está no alcance (da posição planejada) e cabe na fila.</summary>
        private static bool TryAttack(Unit self, Unit target)
        {
            if (!self.CanFit(ActionType.Attack)) return false;
            if (!InReach(self, self.plannedAnchor, target)) return false;
            self.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = target, TargetTile = target.anchor });
            self.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = self.plannedAttacks.Count - 1 });
            self.RecomputeTickBudget();
            return true;
        }

        /// <summary>Anda em direção ao alvo até ele entrar no alcance, guardando <paramref name="reserveTicks"/>.</summary>
        private static void Approach(Unit self, Unit target, GridManager grid, List<Unit> blockers, int maxMoves, int reserveTicks)
        {
            int fp = self.stats.Footprint;
            int moveCost = TickRules.Duration(self, ActionType.Move, false);
            for (int step = 0; step < maxMoves && self.remainingAP - reserveTicks >= moveCost; step++)
            {
                Vector2Int pos = self.plannedAnchor;
                int here = Gap(pos, fp, target);
                if (here <= self.RangeTo(pos, target)) break;
                Vector2Int best = pos; int bestGap = here;
                if (TutorialHud.Active || TutorialSession.Active)   // lições roteirizadas: a investida de sempre
                    foreach (var a in grid.GetReachableAnchors(pos, self.EffectiveMoveStep, fp, blockers))
                    {
                        int g = Gap(a, fp, target);
                        if (g < bestGap || (g == bestGap && best != pos && Before(a, best))) { bestGap = g; best = a; }
                    }
                else best = SoldierAI.StepToward(self, pos, target, blockers, grid);   // pelo caminho real, contornando árvores e corpos (2026-12-25)
                if (best == pos) break; // sem caminho melhor
                AddMove(self, best);
            }
        }

        /// <summary>Anda em direção a um ponto (distância de xadrez entre âncoras) até chegar ou acabar o tempo.</summary>
        private static void WalkToward(Unit self, Vector2Int dest, GridManager grid, List<Unit> blockers, int maxMoves)
        {
            int fp = self.stats.Footprint;
            int moveCost = TickRules.Duration(self, ActionType.Move, false);
            for (int step = 0; step < maxMoves && self.remainingAP >= moveCost; step++)
            {
                Vector2Int pos = self.plannedAnchor;
                int here = Dist(pos, dest);
                if (here == 0) break;
                Vector2Int best = pos; int bestD = here;
                foreach (var a in grid.GetReachableAnchors(pos, self.EffectiveMoveStep, fp, blockers))
                {
                    int d = Dist(a, dest);
                    if (d < bestD || (d == bestD && best != pos && Before(a, best))) { bestD = d; best = a; }
                }
                if (best == pos) break;
                AddMove(self, best);
            }
        }

        private static int Dist(Vector2Int a, Vector2Int b) =>
            Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y)) * 100 + Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);
    }
}
