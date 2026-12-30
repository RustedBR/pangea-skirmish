using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Um passo da fila visto no campo: onde começa, onde termina, o que pinta no chão e o aviso.</summary>
    public struct PlanStep
    {
        public int Index;                 // posição na actionSequence (o número do chip é Index + 1)
        public ActionType Type;
        public Vector2Int At, Pos;        // anchor de quem planeja antes e depois do passo
        public bool Moves;                // andada, Dash ou Passo do vento
        public bool HasAim;               // golpe com célula mirada
        public Vector2Int Aim;
        public List<Vector2Int> Cells;     // forma do golpe ou área da magia (null = nada no chão)
        public SpellDef Spell;            // só nos passos de magia
        public string Warning;            // null = sem aviso
        public bool Warn => Warning != null;
        public bool Blocked;              // do jeito que está, a ação não sai (os outros avisos só alertam)
        public List<Vector2Int> Route;    // andada com Muralha na fila: o caminho no campo previsto (null = o de sempre)
        public List<PushMove> Pushes;     // Rajada ou Onda: para onde ela leva cada um (null = nada)
        public int Gaps;                  // andada: vãos estreitos que ela atravessa (+1 ação cada; espremer)
    }

    /// <summary>
    /// Percorre a fila planejada de uma unidade sem mexer em nada (redesenho 2026-12-13, etapa 5): de onde cada passo
    /// parte, onde para, o que o golpe pega e o que merece aviso. Os outros corpos ficam no anchor ATUAL, ou onde uma Rajada ou
    /// Onda da própria fila os põe, então é uma estimativa, como as prévias de hover.
    /// </summary>
    public static class PlanSimulator
    {
        /// <param name="canWalk">(de, até, casas da andada) = ela ainda alcança o destino (BFS do grid). null = só a distância.</param>
        public static List<PlanStep> Run(Unit me, IEnumerable<Unit> all, Func<Vector2Int, Vector2Int, int, bool> canWalk = null) => Run(me, all, canWalk, -1, false, out _, out _);

        /// <summary>
        /// Os outros corpos onde as Rajadas e Ondas da sua fila vão deixá-los: é dali que as miras das próximas ações contam. Sem nenhuma na fila é o
        /// <see cref="PlanPreview.Bodies"/> de sempre. <paramref name="upTo"/>: só o que vem antes deste passo (trocar o destino de um que já está na fila); −1 = todos.
        /// </summary>
        public static List<PlanBody> BodiesAhead(Unit me, IEnumerable<Unit> all, out int myIndex, int upTo = -1)
        {
            if (!HasPush(me, upTo)) return PlanPreview.Bodies(all, me, out myIndex);
            Run(me, all, null, upTo, true, out var bodies, out myIndex); return bodies;
        }
        /// <summary>A fila empurra alguém (Rajada ou Onda) antes do passo <paramref name="upTo"/>? (−1 = em qualquer passo)</summary>
        public static bool HasPush(Unit me, int upTo = -1)
        {
            if (me == null) return false; int n = upTo < 0 ? me.actionSequence.Count : Mathf.Min(upTo, me.actionSequence.Count);
            for (int i = 0; i < n; i++) { var a = me.actionSequence[i]; if (a.Type == ActionType.Spell && a.Index >= 0 && a.Index < me.plannedSpells.Count && me.plannedSpells[a.Index].Def is SpellDef d && (d.effect == SpellEffect.Push || WindRule.WaveOf(d) > 0)) return true; }
            return false;
        }

        /// <summary>
        /// Atualiza a parada (PlanEnd) de cada Dash e Passo do vento da fila para onde a regra os deixaria agora. Tirar ou trocar a ordem dos passos muda de
        /// onde eles partem: sem isto o resto do plano contava de um lugar onde você nunca ia estar. A parada que o jogador viu fica em Seen, para o aviso.
        /// </summary>
        public static void Settle(Unit me, IEnumerable<Unit> all)
        {
            if (me == null || !me.plannedSpells.Exists(sp => Unit.SpellMoveDest(sp).HasValue)) return;
            foreach (var s in Run(me, all, null, -1, true, out _, out _))
            {
                if (s.Type != ActionType.Spell || !s.Moves) continue;
                int k = me.actionSequence[s.Index].Index; var sp = me.plannedSpells[k];
                sp.Seen = sp.Seen ?? Unit.SpellMoveDest(sp); sp.PlanEnd = s.Pos == sp.TargetTile ? (Vector2Int?)null : s.Pos; me.plannedSpells[k] = sp;
            }
            me.RecomputePlannedAnchor();
        }

        /// <param name="upTo">Para antes deste passo (−1 = a fila inteira).</param>
        /// <param name="quick">Só importa onde os corpos param: pula as rotas, que são caras e a mira refaz a cada quadro.</param>
        private static List<PlanStep> Run(Unit me, IEnumerable<Unit> all, Func<Vector2Int, Vector2Int, int, bool> canWalk, int upTo, bool quick, out List<PlanBody> bodies, out int myIndex)
        {
            var steps = new List<PlanStep>(); bodies = new List<PlanBody>(); myIndex = -1;
            if (me == null) return steps;
            var units = new List<Unit>();
            if (all != null) units.AddRange(all);
            bodies = PlanPreview.Bodies(units, me, out myIndex);
            var pos = me.PlanStartAnchor; bool walls = me.Grid != null && HasWall(me);
            using var field = walls ? me.Grid.DreamWalls() : null;   // com Muralha na fila, cada passo é conferido no campo que ele vai encontrar
            int fp = me.stats.Footprint, lastMove = -1, count = upTo < 0 ? me.actionSequence.Count : Mathf.Min(upTo, me.actionSequence.Count); int curves = CurvesNow(me); bool pushed = false;
            var standing = bodies; Vector2Int Where(Unit u) { int k = 0; foreach (var o in units) { if (o == null || o.IsDead) continue; if (o == u) return standing[k].Anchor; k++; } return u.anchor; }

            for (int i = 0; i < count; i++)
            {
                var a = me.actionSequence[i];
                var step = new PlanStep { Index = i, Type = a.Type, At = pos, Pos = pos }; if (myIndex >= 0) { var mine = bodies[myIndex]; mine.Anchor = pos; bodies[myIndex] = mine; }   // a cura em si mesmo depois de andar cai no lugar novo
                if (a.Type == ActionType.Move && a.Index < me.plannedPath.Count)
                {
                    var to = me.plannedPath[a.Index];
                    step.Moves = true;
                    step.Pos = to;
                    step.Gaps = a.IsBonus || a.Carried ? 0 : Mathf.Max(0, a.SqueezeExtra);
                    // Reordenar pode deixar a andada longe demais.
                    if (a.Carried && !a.IsBonus && to != pos)
                    {
                        if (!quick) step.Warning = CarriedWarning(me, pos, to, me.PlannedMoveStep(i, pos), units, Where);
                        step.Blocked = step.Warning != null;
                    }
                    else if (!a.IsBonus && to != pos)
                    {
                        int walk = me.PlannedMoveStep(i, pos);   // com a Pressa de um Passo do vento que vem antes na fila
                        if (ReachSearch.Chebyshev(pos, to) > walk)
                            step.Warning = $"Longe demais daqui ({ReachSearch.Chebyshev(pos, to)} de {walk})";
                        else if (canWalk != null && !canWalk(pos, to, walk))
                            step.Warning = "Caminho bloqueado daqui (altura ou parede)";
                        step.Blocked = step.Warning != null; if ((walls || pushed) && !quick && step.Warning == null) step.Route = WalkRoute.Preview(me, pos, to, units, me.Grid, walk, Where);
                    }
                }
                else if (a.Type == ActionType.Spell && a.Index < me.plannedSpells.Count)
                {
                    var sp = me.plannedSpells[a.Index];
                    step.Spell = sp.Def;
                    if (Unit.SpellMoveDest(sp).HasValue) Jump(ref step, me, bodies, myIndex, sp, me.PlannedMoveStep(i, pos), walls);
                    else if (step.Spell != null && step.Spell.effect == SpellEffect.Barrier) Wall(ref step, me, sp, field);
                    else if (step.Spell != null && step.Spell.range > 0) Cast(ref step, me, units, bodies, myIndex, sp, curves > 0);
                }
                else if (a.Type == ActionType.Attack && a.Index < me.plannedAttacks.Count)
                    Strike(ref step, me, units, bodies, myIndex, me.plannedAttacks[a.Index]);
                curves = AfterAction(me, a, curves);

                pos = step.Pos; pushed |= step.Pushes != null;
                if (step.Moves) lastMove = i;
                steps.Add(step);
            }

            // Parar em cima de alguém só conta na última parada: é ela que o próximo planejamento separa.
            if (lastMove >= 0)
            {
                var s = steps[lastMove];
                for (int b = 0; b < bodies.Count; b++)
                {
                    if (b == myIndex || !GridManager.FootprintsOverlap(s.Pos, fp, bodies[b].Anchor, bodies[b].Size)) continue;
                    s.Warning = s.Warning ?? $"Termina em cima de {bodies[b].Name}: vocês se afastam no próximo planejamento";
                    steps[lastMove] = s;
                    break;
                }
            }
            return steps;
        }

        // ---- Teleguiado na fila (2026-12-27): quantos ataques à distância ainda saem conduzidos ----
        private static int CurvesNow(Unit me) => me.curveReady ? me.curveCharges + 1 : 0;

        /// <summary>Cargas depois desta ação: o preparo repõe (com o Eco dele), a magia num alvo ou no chão e o tiro gastam uma.</summary>
        private static int AfterAction(Unit me, ScheduledAction a, int curves)
        {
            if (a.Type == ActionType.Spell && a.Index < me.plannedSpells.Count)
            {
                var sp = me.plannedSpells[a.Index]; var d = sp.Def;
                if (d != null && d.effect == SpellEffect.PrepCurve) return d.BoostLevel(SpellBoost.Echo) + 1;
                int half = me.stats.Footprint / 2;
                bool atObject = sp.TargetUnit == null && me.Grid != null && me.Grid.TryBlockAt(sp.TargetTile + new Vector2Int(half, half), out _);   // no objeto a carga fica guardada
                return SpellResolver.Follows(d) && !atObject ? Mathf.Max(0, curves - 1) : curves;
            }
            return a.Type == ActionType.Attack && me.IsRanged ? Mathf.Max(0, curves - 1) : curves;
        }

        /// <summary>Cargas de Teleguiado que sobram depois de tudo o que já está na fila.</summary>
        public static int CurvesAhead(Unit me)
        {
            int curves = CurvesNow(me);
            foreach (var a in me.actionSequence) curves = AfterAction(me, a, curves);
            return curves;
        }

        /// <summary>
        /// Um passo só, magia ou golpe, de um corpo qualquer, partindo de <paramref name="at"/>, com os outros onde <paramref name="bodies"/> diz: é como os fantasmas da
        /// Visão arcana leem o plano dos outros com as mesmas contas da prévia. Quem ele empurra já fica no lugar novo em <paramref name="bodies"/>.
        /// </summary>
        public static PlanStep Single(Unit me, List<Unit> units, List<PlanBody> bodies, int myIndex, Vector2Int at, ActionType type, PlannedSpell sp, PlannedAttack atk, int walk, bool curve, GridManager.WallDream field, bool walls)
        {
            var step = new PlanStep { Type = type, At = at, Pos = at }; if (type == ActionType.Attack) { Strike(ref step, me, units, bodies, myIndex, atk); return step; } if (type != ActionType.Spell) return step;
            step.Spell = sp.Def; if (Unit.SpellMoveDest(sp).HasValue) Jump(ref step, me, bodies, myIndex, sp, walk, walls); else if (step.Spell != null && step.Spell.effect == SpellEffect.Barrier) Wall(ref step, me, sp, field); else if (step.Spell != null && step.Spell.range > 0) Cast(ref step, me, units, bodies, myIndex, sp, curve);
            return step;
        }

        /// <summary>
        /// Andada que veio do round anterior: a de agora ainda dá conta dela? Planejada com a Pressa, ela pode ter ficado longe demais, e a regra não anda nada
        /// (RoundManager.LimitOverlap). Contorna obstáculos como a regra, então uma um pouco mais longa que a andada ainda sai. null = sai.
        /// </summary>
        private static string CarriedWarning(Unit me, Vector2Int from, Vector2Int to, int walk, List<Unit> units, Func<Unit, Vector2Int> where)
        {
            int far = ReachSearch.Chebyshev(from, to), fp = me.stats.Footprint;
            if (me.Grid != null ? WalkRoute.Preview(me, from, to, units, me.Grid, walk, where) != null : far <= WalkRoute.Limit(walk, fp)) return null;
            if (far <= walk) return "Caminho bloqueado daqui (altura ou parede)";
            return $"Longe demais daqui ({far} de {walk})" + (me.hasteRounds <= 0 && far > me.stats.MoveStep + 1 ? ": a Pressa acabou" : "");   // +1: a Esquiva perfeita
        }

        /// <summary>
        /// Dash e Passo do vento vistos de onde você vai estar: onde a regra deixa o corpo, quem a Onda leva e o aviso quando não é o que você mirou (a fila mudou
        /// antes dele). Com os corpos onde a fila já os levou e o campo com as Muralhas dela.
        /// </summary>
        private static void Jump(ref PlanStep step, Unit me, List<PlanBody> bodies, int myIndex, PlannedSpell sp, int walk, bool walls)
        {
            var s = step.Spell; var g = me.Grid; var from = step.At; var aim = sp.TargetTile; int fp = me.stats.Footprint, reach = SpellResolver.Reach(me, s, walk), far = ReachSearch.Chebyshev(from, aim);
            var seen = sp.Seen ?? sp.PlanEnd ?? aim; string tooFar = far > reach ? $"Longe demais daqui ({far} de {reach})" : null; step.Moves = true;
            if (s.effect == SpellEffect.Leap)
            {
                var t = PlanPreview.DashEnd(from, aim, fp, reach, bodies, myIndex, a => g == null || (g.Stands(a, fp) && !g.TopBars(from, a, fp)), a => g == null ? 0 : g.AvgHeight(a, fp), Tuning.Get().maxStepClimb);
                step.Pos = t.End; step.Blocked = !t.Moved && (t.Blocker < 0 || !bodies[t.Blocker].Hostile);
                step.Warning = tooFar ?? (t.End == seen ? null : t.Blocker >= 0 ? $"{bodies[t.Blocker].Name} vai estar no caminho: o Dash para aqui"
                             : walls && (t.Stop == DashStop.Blocked || t.Stop == DashStop.Step) ? "A sua Muralha vai parar o Dash" : t.Moved ? "Daqui o Dash para em outro lugar" : "Sem espaço para o Dash daqui");
                return;
            }
            int Over(Vector2Int a) { for (int i = 0; i < bodies.Count; i++) if (i != myIndex && GridManager.FootprintsOverlap(bodies[i].Anchor, bodies[i].Size, a, fp)) return i; return -1; }
            var land = WindRule.Landing(from, aim, reach, a => (g == null || g.LandFits(a, fp)) && Over(a) < 0, a => g != null && g.OnTop(a, fp));
            step.Pos = land ?? from; step.Blocked = !land.HasValue;
            step.Warning = tooFar ?? (!land.HasValue ? "Sem espaço para reaparecer daqui" : land.Value == seen ? null : g != null && walls && !g.LandFits(seen, fp) ? "A sua Muralha vai estar neste lugar"   // inteiro sobre ela, cai em cima
                         : Over(seen) is int o && o >= 0 ? $"{bodies[o].Name} vai estar neste lugar: você cai ao lado" : "Daqui você cai em outro lugar");
            if (!land.HasValue) return;
            var wave = Wave(s, me, land.Value, bodies, myIndex); if (wave == null || wave.Count == 0) return;
            step.Pushes = wave; foreach (var m in wave) { var b = bodies[m.Who]; b.Anchor = m.To; bodies[m.Who] = b; }   // o golpe seguinte já os vê no lugar novo
        }

        /// <summary>
        /// Onda do Passo do vento, caindo em <paramref name="land"/>: para onde vai cada inimigo encostado. A mesma conta de SpellResolver.Wave e Shove (WindRule.Away e
        /// PushFit, em ordem de id, cada um já vendo o anterior no lugar novo). Parou contra algo (objeto, parede, borda, corpo) = batida (2026-12-30), que vai em
        /// Crash já como dano (SpellResolver.CrashDamage); os espinhos de uma Muralha somam. null = a magia não tem Onda; não mexe em <paramref name="bodies"/>.
        /// </summary>
        public static List<PushMove> Wave(SpellDef s, Unit me, Vector2Int land, List<PlanBody> bodies, int myIndex)
        {
            int cells = WindRule.WaveOf(s), fp = me.stats.Footprint; if (cells <= 0) return null;
            var g = me.Grid; var at = bodies.ConvertAll(b => b.Anchor); if (myIndex >= 0) at[myIndex] = land;
            var near = new List<int>(); for (int i = 0; i < bodies.Count; i++) if (i != myIndex && bodies[i].Hostile && GridManager.FootprintGap(land, fp, at[i], bodies[i].Size) <= 1) near.Add(i);
            near.Sort((x, y) => bodies[x].Id != bodies[y].Id ? bodies[x].Id.CompareTo(bodies[y].Id) : x.CompareTo(y));
            var moves = new List<PushMove>();
            foreach (int i in near)
            {
                int n = bodies[i].Size, code = SqueezeRule.FitFull; Vector2Int start = at[i], cur = start, end = start, into = start, dir = WindRule.Away(land, fp, start, n); var path = new List<Vector2Int>(); var stop = PushStop.Done;
                bool Taken(Vector2Int a) { for (int o = 0; o < at.Count; o++) if (o != i && GridManager.FootprintsOverlap(at[o], bodies[o].Size, a, n)) return true; return false; }
                for (int k = 0; k < cells && dir != Vector2Int.zero; k++)
                {
                    var next = cur + dir; int fit = g == null ? SqueezeRule.FitFull : g.PushFit(start, cur, code, next, n);
                    if (fit == SqueezeRule.FitNo || Taken(next)) { into = next; stop = Taken(next) || g == null || g.PushStepAt(start, cur, next, n) == PushStep.Hit ? (Taken(next) ? PushStop.Body : PushStop.Wall) : PushStop.Edge; break; }
                    cur = next; code = fit; path.Add(cur); if (fit == SqueezeRule.FitFull) end = cur;   // meio corpo na beira só passa, não para
                }
                path.RemoveRange(ReachSearch.Chebyshev(start, end), path.Count - ReachSearch.Chebyshev(start, end));
                int crash = stop == PushStop.Wall || stop == PushStop.Body ? SpellResolver.CrashDamage(cells - ReachSearch.Chebyshev(start, end)) : 0;
                at[i] = end; moves.Add(new PushMove { Who = i, Struck = -1, Fp = n, From = start, To = end, Into = into, Path = path, Stop = stop, Crash = crash });
            }
            return moves;
        }

        /// <summary>A Onda na etiqueta da mira ("a Onda empurra Fera 4 casas"); "" sem Onda.</summary>
        public static string WaveNote(Unit me, List<PushMove> wave, List<PlanBody> bodies) => PlanPreview.WaveLabel(wave, bodies, m => me.Grid == null ? null : me.Grid.TopName(m.From, m.To, m.Fp), m => Spikes(me.Grid, bodies, m));

        /// <summary>Espinhos da Muralha em que este empurrão termina: somam no dano de quem foi jogado nela.</summary>
        private static int Spikes(GridManager grid, List<PlanBody> bodies, PushMove m) => grid != null && grid.WallBars(m.From, m.Into, m.Fp) && UnitRegistry.Get(bodies[m.Who].Id) is Unit u ? SpellResolver.SpikesOn(u, m.To, grid) : 0;

        /// <summary>
        /// Passo da Muralha visto de onde você vai estar: os blocos que sobem mesmo, ou para onde a parede vai. O campo previsto muda junto, então o resto
        /// da fila já conta com ela; se você está em cima, vai com ela.
        /// </summary>
        private static void Wall(ref PlanStep step, Unit me, PlannedSpell sp, GridManager.WallDream field)
        {
            var grid = me.Grid; int fp = me.stats.Footprint; if (grid == null) { step.Cells = SpellResolver.PreviewCells(me, sp); return; }
            if (WallPlan.Reuses(sp.WallAct))
            {
                var bs = SpellResolver.ReusedWall(me, sp, step.Spell, grid, out string why, step.At); step.Cells = SpellResolver.WallCells(me, sp);
                if (bs.Count == 0) { step.Warning = char.ToUpperInvariant(why[0]) + why.Substring(1); step.Blocked = true; return; }
                var at = SpellResolver.CellsAt(bs); bool on = WallPlan.Touches(at, step.At, fp);
                if (sp.WallAct == (int)WallAct.Burst) { field?.Gone(sp.WallId); if (on) step.Pos = grid.NearestFreeAnchor(step.At, fp, true); return; }
                var dir = WallPlan.Dir(sp.WallDir); int n = WallPlan.Slide(at, dir, (p, q) => grid.CanShiftWall(p, q, sp.WallId));
                if (n == 0) { step.Warning = "Algo segura a parede deste lado"; step.Blocked = true; return; }
                field?.Push(sp.WallId, dir * n); if (on) step.Pos = grid.IsAnchorInBounds(step.At + dir * n, fp) ? step.At + dir * n : WallPlan.Seat(step.At + dir * n, fp, at.ConvertAll(p => p + dir * n), a => grid.IsAnchorInBounds(a, fp)) ?? step.At;
                return;
            }
            int max = SpellResolver.WallPieces(me, step.Spell); var target = SpellResolver.WallTarget(me, sp, step.At, sp.TargetUnit == me ? step.At : (Vector2Int?)null); var want = WallPlan.PiecesOf(sp.WallAct, sp.Pieces, target);
            var up = WallPlan.Valid(want, sp.WallAct, target, step.At, fp, SpellResolver.Reach(me, step.Spell), max, p => grid.CanRaiseWall(p));
            step.Cells = SpellResolver.CellsOfPieces(up.Count > 0 ? up : want);
            if (up.Count == 0) { step.Warning = "Nenhum bloco sobe daqui (alcance ou lugar ocupado)"; step.Blocked = true; return; }
            if (up.Count < Mathf.Min(want.Count, sp.WallAct == (int)WallAct.Ring ? want.Count : max)) step.Warning = $"{want.Count - up.Count} bloco(s) não sobem daqui";
            field?.Raise(up, SpellResolver.WallHeight(me)); if (WallPlan.Touches(up, step.At, fp)) step.Pos = WallPlan.Seat(step.At, fp, up, a => grid.IsAnchorInBounds(a, fp)) ?? step.At;
        }

        /// <summary>A fila tem alguma Muralha? (até o passo <paramref name="upTo"/>, sem contar ele; −1 = todos)</summary>
        public static bool HasWall(Unit me, int upTo = -1)
        {
            if (me == null) return false; int n = upTo < 0 ? me.actionSequence.Count : Mathf.Min(upTo, me.actionSequence.Count);
            for (int i = 0; i < n; i++) { var a = me.actionSequence[i]; if (a.Type == ActionType.Spell && a.Index >= 0 && a.Index < me.plannedSpells.Count && SpellCatalog.Get(me.plannedSpells[a.Index].SpellId) is SpellDef d && d.effect == SpellEffect.Barrier) return true; }
            return false;
        }

        /// <summary>O campo depois das Muralhas da fila, para as miras das próximas ações. null = a fila não tem nenhuma (nada a prever).</summary>
        public static GridManager.WallDream Ahead(Unit me, int upTo = -1)
        {
            if (me == null || me.Grid == null || !HasWall(me, upTo)) return null; var field = me.Grid.DreamWalls(); Walk(me, field, upTo); return field;
        }

        /// <summary>Onde você vai estar no fim da fila (ou antes do passo <paramref name="upTo"/>), já com a parede que leva você.</summary>
        public static Vector2Int EndOf(Unit me, int upTo = -1)
        {
            if (me.Grid == null) return Walk(me, null, upTo); using (var field = me.Grid.DreamWalls()) return Walk(me, field, upTo);
        }

        private static Vector2Int Walk(Unit me, GridManager.WallDream field, int upTo)
        {
            var pos = me.PlanStartAnchor; int n = upTo < 0 ? me.actionSequence.Count : Mathf.Min(upTo, me.actionSequence.Count);
            for (int i = 0; i < n; i++)
            {
                var a = me.actionSequence[i];
                if (a.Type == ActionType.Move && a.Index < me.plannedPath.Count) pos = me.plannedPath[a.Index];
                else if (a.Type == ActionType.Spell && a.Index < me.plannedSpells.Count)
                {
                    var sp = me.plannedSpells[a.Index]; var dst = Unit.SpellMoveDest(sp); var step = new PlanStep { At = pos, Pos = pos, Spell = sp.Def };
                    if (dst.HasValue) pos = dst.Value; else if (step.Spell != null && step.Spell.effect == SpellEffect.Barrier) { Wall(ref step, me, sp, field); pos = step.Pos; }
                }
            }
            return pos;
        }

        /// <summary>Magia de alvo ou área vista de onde você vai estar: as células, quem ela pega e o aviso (2026-12-26, no padrão do golpe).</summary>
        private static void Cast(ref PlanStep step, Unit me, List<Unit> units, List<PlanBody> bodies, int myIndex, PlannedSpell sp, bool curve)
        {
            var s = step.Spell; int fp = me.stats.Footprint, locked = -1;
            if (sp.TargetUnit != null)
            {
                if (sp.TargetUnit.IsDead) { step.Warning = $"{sp.TargetUnit.unitName} caiu: a magia sai no vazio"; }
                else { int idx = 0; foreach (var u in units) { if (u == null || u.IsDead) continue; if (u == sp.TargetUnit) { locked = idx; break; } idx++; } }
            }
            var p = SpellAim(s, me, step.At, sp.TargetTile, locked, bodies, myIndex, curve);
            step.HasAim = true; step.Aim = p.Aim; step.Cells = p.Cells; step.Pushes = p.Pushes;
            if (step.Warning == null && !p.Good) { step.Warning = p.Label; step.Blocked = p.Held; }
            if (p.Pushes != null) foreach (var m in p.Pushes) { var b = bodies[m.Who]; b.Anchor = m.To; bodies[m.Who] = b; }   // "Puxar e depois bater": o resto da fila já os vê no lugar novo
        }

        /// <summary>A prévia de uma magia com o terreno de verdade: terreno alto e parede no caminho. Mira (hover) e fila usam esta.</summary>
        public static SpellPreview SpellAim(SpellDef s, Unit me, Vector2Int from, Vector2Int tile, int locked, List<PlanBody> bodies, int myIndex, bool curve)
        {
            int fp = me.stats.Footprint; bool on = locked >= 0 && locked < bodies.Count; var target = on ? bodies[locked].Anchor : tile; int size = on ? bodies[locked].Size : 1;
            var center = on ? AttackShape.Center(target, size) : tile + new Vector2Int(fp / 2, fp / 2);
            if (!on && me.Grid != null && SpellResolver.CanAimObject(s) && me.Grid.TryBlockAt(center, out var block))
            {   // mirada num objeto: bate na face dele virada para cá, como SpellResolver.ObjectAim
                var stop = ShotLine.BlockedToObject(me.Grid, from, fp, center, out var face);
                var o = PlanPreview.Spell(s, from, fp, SpellResolver.Reach(me, s), face - new Vector2Int(fp / 2, fp / 2), -1, bodies, myIndex, stop.HasValue);
                if (s.area <= 0) { o.Cells = me.Grid.BlockCells(block); o.Hits.Clear(); }
                return WithBlocks(s, me, o);
            }
            int reach = on ? SpellResolver.ReachTo(me, s, from, target, size) : SpellResolver.Reach(me, s);   // o alcance só conta na unidade travada
            bool homes = curve && SpellResolver.Follows(s);   // SpellResolver.Homes
            bool held = !homes && locked != myIndex && me.Grid != null && ShotLine.Blocked(me.Grid, from, fp, target, size, tile: !on).HasValue;
            var p = PlanPreview.Spell(s, from, fp, reach, tile, on ? locked : -1, bodies, myIndex, held, on ? SpellResolver.ClampFrom(me, s, from, center) : (Vector2Int?)null);
            p = s.effect == SpellEffect.Push ? WithPush(s, me, from, p, on ? locked : -1, bodies, myIndex) : s.area > 0 ? WithBlocks(s, me, p) : p;
            if (on && locked != myIndex && !held && SpellResolver.UsesHeight(s))
                p.Label += HighGround.Note(true, HighGround.Levels(me.Grid, from, fp, target, size), s.effect == SpellEffect.Damage || s.effect == SpellEffect.Push || s.effect == SpellEffect.CancelMove);
            return p;
        }

        /// <summary>Rajada: para onde vai cada um e em que bate, pela conta da regra (PushRule), com você conjurando de <paramref name="from"/>. Lê o campo previsto, então já conta com a Muralha da fila.</summary>
        private static SpellPreview WithPush(SpellDef s, Unit me, Vector2Int from, SpellPreview p, int locked, List<PlanBody> bodies, int myIndex)
        {
            if (p.Held || p.Hits.Count == 0) return p;
            var grid = me.Grid; int main = locked >= 0 && p.GapShort == 0 && bodies[locked].Hostile ? locked : p.Hits[0].Index, fp = me.stats.Footprint, cells = SpellResolver.PushTilesFor(s, me.stats.INT); bool pull = s.BoostLevel(SpellBoosts.Pull) > 0; var t = bodies[main];
            var b = bodies.ConvertAll(o => new PushBody { At = o.Anchor, Fp = o.Size, Foe = o.Hostile, Id = o.Id }); if (myIndex >= 0) { var mine = b[myIndex]; mine.At = from; b[myIndex] = mine; }
            var hit = PushRule.Line(b, myIndex, from, fp, main, t.Anchor, t.Size, cells, pull, s.BoostLevel(SpellBoosts.Hurricane) > 0, i => ShotLine.Blocked(grid, t.Anchor, t.Size, b[i].At, b[i].Fp).HasValue);
            p.Pushes = PushRule.Blow(b, myIndex, from, fp, hit, cells, pull, (start, a, c, n) => grid == null ? PushStep.Free : grid.PushStepAt(start, a, c, n));
            p.Label = PlanPreview.PushLabel(p, bodies, main, from, fp, pull, m => grid == null ? "algo" : grid.BumpName(m.To, m.Into, m.Fp), m => grid == null ? null : grid.TopName(m.From, m.To, m.Fp),
                                            m => Spikes(grid, bodies, m));
            return p;
        }

        /// <summary>Os objetos dentro das células da magia, com o dano que a resolução vai dar.</summary>
        private static SpellPreview WithBlocks(SpellDef s, Unit me, SpellPreview p) =>
            me.Grid == null || !SpellResolver.HurtsObjects(s) ? p : PlanPreview.WithBlocks(s, p, me.Grid.GuessHits(p.Cells, SpellResolver.ObjectDamage(me), s.elements));

        private static void Strike(ref PlanStep step, Unit me, List<Unit> units, List<PlanBody> bodies, int myIndex,
                                   PlannedAttack atk)
        {
            var weapon = WeaponCatalog.Get(me.weaponId);
            int fp = me.stats.Footprint, blade = me.EffectiveAttackRange; var at = step.At; bool ranged = me.IsRanged;
            bool Caught(int i) => AttackResolver.Catches(me, at, bodies[i].Anchor, bodies[i].Size, blade, ranged);
            AttackPreview p;
            if (atk.Mode == AttackMode.Unit)
            {
                if (atk.TargetUnit == null || atk.TargetUnit.IsDead)
                {
                    step.Warning = $"{(atk.TargetUnit != null ? atk.TargetUnit.unitName : "O alvo")} caiu: o golpe não sai";
                    step.Blocked = true;
                    return;
                }
                int idx = 0;
                foreach (var u in units)
                {
                    if (u == null || u.IsDead) continue;
                    if (u == atk.TargetUnit) break;
                    idx++;
                }
                if (idx >= bodies.Count) return;
                int reach = me.RangeTo(step.At, bodies[idx].Anchor, bodies[idx].Size);
                p = PlanPreview.AttackUnit(weapon, step.At, fp, reach, atk.Vertical, bodies, myIndex, idx, me.stats.ShapeTiles,
                                           AttackResolver.ClampAim(me, step.At, AttackShape.Center(bodies[idx].Anchor, bodies[idx].Size)), Caught);
                // Alvo de unidade fora do alcance: a resolução nem dá o golpe (AttackResolver, AttackMode.Unit).
                if (GridManager.FootprintGap(step.At, fp, bodies[idx].Anchor, bodies[idx].Size) > reach)
                {
                    step.Warning = $"{atk.TargetUnit.unitName} fora do alcance daqui: o golpe não sai" + HighGround.Note(ranged, HighGround.Levels(me.Grid, step.At, fp, bodies[idx].Anchor, bodies[idx].Size), false);
                    step.Blocked = true;
                }
            }
            else if (atk.Mode == AttackMode.Tile)
            {
                p = PlanPreview.Attack(weapon, step.At, fp, atk.TargetTile, atk.Vertical, false, bodies, myIndex, me.stats.ShapeTiles, Caught);
                // A resolução recusa a mira fora do alcance (AttackResolver.ResolveMainHand, AttackMode.Tile).
                if (GridManager.FootprintGap(step.At, fp, atk.TargetTile, 1) > me.AimRangeTo(step.At, atk.TargetTile))
                {
                    step.Warning = "Mira fora do alcance daqui: o golpe não sai" + HighGround.Note(ranged, HighGround.AimLevels(me.Grid, step.At, fp, atk.TargetTile), false);
                    step.Blocked = true;
                }
            }
            else return;

            step.HasAim = true;
            step.Aim = p.Aim;
            step.Cells = p.Cells;
            if (step.Warning == null && !p.Good && !(atk.Mode == AttackMode.Tile && p.EnemyTiles == 0 && p.AllyTiles == 0 && HitsBlock(me.Grid, p.Cells)))
                step.Warning = p.Label;   // golpe só em obstáculo (2026-12-24) não é "golpe no vazio"
        }

        private static bool HitsBlock(GridManager grid, List<Vector2Int> cells)
        {
            if (grid == null || cells == null) return false;
            foreach (var c in cells) if (grid.TryBlockAt(c, out _)) return true;
            return false;
        }
    }
}
