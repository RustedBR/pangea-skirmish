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
            var pos = me.PlanStartAnchor;
            int fp = me.stats.Footprint, lastMove = -1;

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
                        step.Blocked = step.Warning != null;
                    }
                }
                else if (a.Type == ActionType.Spell && a.Index < me.plannedSpells.Count)
                {
                    var sp = me.plannedSpells[a.Index];
                    step.Spell = sp.Def;
                    var dst = Unit.SpellMoveDest(sp);
                    if (dst.HasValue) { step.Moves = true; step.Pos = dst.Value; }
                    else if (step.Spell != null && step.Spell.range >= 0
                             && (sp.TargetUnit != null || step.Spell.area > 0 || step.Spell.effect == SpellEffect.Barrier))
                        step.Cells = SpellResolver.PreviewCells(me, sp);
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
