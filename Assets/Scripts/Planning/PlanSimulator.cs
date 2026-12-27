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
        public int Gaps;                  // andada: vãos estreitos que ela atravessa (+1 ação cada; espremer)
    }

    /// <summary>
    /// Percorre a fila planejada de uma unidade sem mexer em nada (redesenho 2026-12-13, etapa 5): de onde cada passo
    /// parte, onde para, o que o golpe pega e o que merece aviso. Os outros corpos ficam no anchor ATUAL, então é uma
    /// estimativa, como as prévias de hover.
    /// </summary>
    public static class PlanSimulator
    {
        /// <param name="canWalk">(de, até) = a andada ainda alcança o destino (BFS do grid). null = só a distância.</param>
        public static List<PlanStep> Run(Unit me, IEnumerable<Unit> all, Func<Vector2Int, Vector2Int, bool> canWalk = null)
        {
            var steps = new List<PlanStep>();
            if (me == null) return steps;
            var units = new List<Unit>();
            if (all != null) units.AddRange(all);
            var bodies = PlanPreview.Bodies(units, me, out int myIndex);
            var pos = me.PlanStartAnchor; bool walls = me.Grid != null && HasWall(me);
            using var field = walls ? me.Grid.DreamWalls() : null;   // com Muralha na fila, cada passo é conferido no campo que ele vai encontrar
            int fp = me.stats.Footprint, lastMove = -1; bool curve = me.curveReady;

            for (int i = 0; i < me.actionSequence.Count; i++)
            {
                var a = me.actionSequence[i];
                var step = new PlanStep { Index = i, Type = a.Type, At = pos, Pos = pos };
                if (a.Type == ActionType.Move && a.Index < me.plannedPath.Count)
                {
                    var to = me.plannedPath[a.Index];
                    step.Moves = true;
                    step.Pos = to;
                    step.Gaps = a.IsBonus || a.Carried ? 0 : Mathf.Max(0, a.SqueezeExtra);
                    // Reordenar pode deixar a andada longe demais; a que veio do round anterior já está em curso.
                    if (!a.IsBonus && !a.Carried && to != pos)
                    {
                        if (ReachSearch.Chebyshev(pos, to) > me.EffectiveMoveStep)
                            step.Warning = $"Longe demais daqui ({ReachSearch.Chebyshev(pos, to)} de {me.EffectiveMoveStep})";
                        else if (canWalk != null && !canWalk(pos, to))
                            step.Warning = "Caminho bloqueado daqui (altura ou parede)";
                        step.Blocked = step.Warning != null; if (walls && step.Warning == null) step.Route = WalkRoute.Preview(me, pos, to, units, me.Grid);
                    }
                }
                else if (a.Type == ActionType.Spell && a.Index < me.plannedSpells.Count)
                {
                    var sp = me.plannedSpells[a.Index];
                    step.Spell = sp.Def;
                    var dst = Unit.SpellMoveDest(sp);
                    if (dst.HasValue) { step.Moves = true; step.Pos = dst.Value; if (walls) step.Warning = LandsAsPlanned(me, step.Spell, pos, sp, dst.Value); }
                    else if (step.Spell != null && step.Spell.effect == SpellEffect.Barrier) Wall(ref step, me, sp, field);
                    else if (step.Spell != null && step.Spell.range > 0) Cast(ref step, me, units, bodies, myIndex, sp, curve);
                    if (step.Spell != null && step.Spell.effect == SpellEffect.PrepCurve) curve = true;
                    else if (step.Spell != null && step.Spell.effect != SpellEffect.Barrier && step.Spell.range > 0 && sp.TargetUnit != null) curve = false;   // o Teleguiado vale para uma
                }
                else if (a.Type == ActionType.Attack && a.Index < me.plannedAttacks.Count)
                    Strike(ref step, me, units, bodies, myIndex, me.plannedAttacks[a.Index]);

                pos = step.Pos;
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

        /// <summary>Dash e Passo do vento com uma Muralha da própria fila no caminho: o aviso, ou null se chegam onde foi planejado.</summary>
        private static string LandsAsPlanned(Unit me, SpellDef s, Vector2Int from, PlannedSpell sp, Vector2Int planned)
        {
            var g = me.Grid; int fp = me.stats.Footprint; if (s == null || from == planned) return null;
            if (s.effect != SpellEffect.Leap) return g.IsAnchorInBounds(planned, fp) && !g.WallBars(from, planned, fp) ? null : "A sua Muralha vai estar neste lugar";
            var end = DashRule.Trace(from, sp.TargetTile, fp, SpellResolver.Reach(me, s), new GameDashWorld(me, null, g, null, from)).End; return ReachSearch.Chebyshev(from, end) + 1 < ReachSearch.Chebyshev(from, planned) ? "A sua Muralha vai parar o Dash" : null;
        }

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
            step.HasAim = true; step.Aim = p.Aim; step.Cells = p.Cells;
            if (step.Warning == null && !p.Good) { step.Warning = p.Label; step.Blocked = p.Held; }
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
            int reach = SpellResolver.Reach(me, s) + (s.range > 0 && me.Grid != null ? HighGround.Steps(me.Grid, from, fp, center) : 0);
            bool homes = curve && on && (s.effect == SpellEffect.Damage || s.effect == SpellEffect.Push || s.effect == SpellEffect.CancelMove);   // SpellResolver.Homes
            bool held = !homes && locked != myIndex && me.Grid != null && ShotLine.Blocked(me.Grid, from, fp, target, size).HasValue;
            var p = PlanPreview.Spell(s, from, fp, reach, tile, on ? locked : -1, bodies, myIndex, held);
            return s.area > 0 ? WithBlocks(s, me, p) : p;
        }

        /// <summary>Os objetos dentro das células da magia, com o dano que a resolução vai dar.</summary>
        private static SpellPreview WithBlocks(SpellDef s, Unit me, SpellPreview p) =>
            me.Grid == null || !SpellResolver.HurtsObjects(s) ? p : PlanPreview.WithBlocks(s, p, me.Grid.GuessHits(p.Cells, SpellResolver.ObjectDamage(me), s.elements));

        private static void Strike(ref PlanStep step, Unit me, List<Unit> units, List<PlanBody> bodies, int myIndex,
                                   PlannedAttack atk)
        {
            var weapon = WeaponCatalog.Get(me.weaponId);
            int fp = me.stats.Footprint, reach = me.EffectiveAttackRange;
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
                p = PlanPreview.AttackUnit(weapon, step.At, fp, reach, atk.Vertical, bodies, myIndex, idx, me.stats.ShapeTiles);
                // Alvo de unidade fora do alcance: a resolução nem dá o golpe (AttackResolver, AttackMode.Unit).
                if (GridManager.FootprintGap(step.At, fp, atk.TargetUnit.anchor, atk.TargetUnit.stats.Footprint) > reach)
                {
                    step.Warning = $"{atk.TargetUnit.unitName} fora do alcance daqui: o golpe não sai";
                    step.Blocked = true;
                }
            }
            else if (atk.Mode == AttackMode.Tile)
            {
                p = PlanPreview.Attack(weapon, step.At, fp, atk.TargetTile, atk.Vertical, false, bodies, myIndex, me.stats.ShapeTiles);
                // A resolução recusa a mira fora do alcance (AttackResolver.ResolveMainHand, AttackMode.Tile).
                if (GridManager.FootprintGap(step.At, fp, atk.TargetTile, 1) > reach)
                {
                    step.Warning = "Mira fora do alcance daqui: o golpe não sai";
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
