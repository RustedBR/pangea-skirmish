using System.Collections.Generic;

namespace PangeaSkirmish
{
    /// <summary>
    /// Põe de volta o plano que estava na tela por cima do estado novo do anfitrião (ressincronia, 2026-12-27). O que ainda dá para fazer fica, mesmo
    /// que mereça aviso (o planejador já avisa "longe demais" e "caminho bloqueado"); o que não tem mais como existir sai: alvo morto ou sumido, poção
    /// que não está na mochila, parede que caiu, ação que não cabe mais no round ou no recurso. Sem cena nem HUD.
    /// </summary>
    public static class PlanRebase
    {
        /// <param name="was">O plano como estava, tirado antes de copiar o estado.</param>
        /// <param name="carried">A fila que tinha atravessado o round, antes. Igual à de agora: as mudanças do jogador nas ações herdadas também voltam.</param>
        /// <param name="stash">As ações herdadas que ele tinha tirado do plano, com o progresso delas.</param>
        /// <returns>Quantas ações saíram.</returns>
        public static int Restore(Unit u, UnitPlanWire was, List<QueuedWire> carried, List<(string key, ScheduledAction a)> stash)
        {
            if (u == null || was == null || u.IsDead || !u.CanPlanThisRound) return 0;
            if (QueuedWire.Same(carried, QueuedWire.FromQueue(u.CarriedQueue)))
            {
                UnitPlanWire.ApplyToUnit(was, u);
                u.carriedStash.Clear(); if (stash != null) u.carriedStash.AddRange(stash);
            }
            else UnitPlanWire.ApplyToUnit(OnTopOf(UnitPlanWire.FromUnit(u), was), u);   // a fila herdada mudou: fica a do anfitrião, e as ações novas vêm depois dela
            u.RecomputePlannedAnchor(); u.RecomputeTickBudget();

            int before = u.actionSequence.Count;
            for (int i = 0; i < u.actionSequence.Count;)
                if (Gone(u, was, i)) PlanEditor.RemoveAt(u, i); else i++;
            // Do fim para o começo: o que veio antes no plano tem preferência.
            for (int i = u.actionSequence.Count - 1; i >= 0 && !(u.PlanStartsInRound() && u.ProjectPlan().ok); i--)
                if (!u.actionSequence[i].Carried) PlanEditor.RemoveAt(u, i);
            u.RecomputeTickBudget();
            return before - u.actionSequence.Count;
        }

        /// <summary>O plano herdado do anfitrião com as ações novas do jogador no fim.</summary>
        private static UnitPlanWire OnTopOf(UnitPlanWire now, UnitPlanWire was)
        {
            now.posture = was.posture; now.defaultReaction = was.defaultReaction;
            foreach (var a in was.sequence)
            {
                if (a.carried) continue;
                var c = new ScheduledWire { type = a.type, index = a.index, isBonus = a.isBonus, isAimed = a.isAimed, bonusStepX = a.bonusStepX, bonusStepY = a.bonusStepY };
                switch ((ActionType)a.type)
                {
                    case ActionType.Move:
                        if (a.index < 0 || a.index >= was.pathX.Count) continue;
                        c.index = now.pathX.Count; now.pathX.Add(was.pathX[a.index]); now.pathY.Add(was.pathY[a.index]); now.plannedMoveCount++;
                        if (a.isBonus && was.hasPlannedBonus) { now.hasPlannedBonus = true; now.plannedBonusAnchorX = was.plannedBonusAnchorX; now.plannedBonusAnchorY = was.plannedBonusAnchorY; }
                        break;
                    case ActionType.Attack:
                        if (a.index < 0 || a.index >= was.attacks.Count) continue;
                        c.index = now.attacks.Count; now.attacks.Add(was.attacks[a.index]); break;
                    case ActionType.Spell:
                        if (a.index < 0 || a.index >= was.spells.Count) continue;
                        c.index = now.spells.Count; now.spells.Add(was.spells[a.index]); break;
                    case ActionType.UseItem:
                        if (a.index < 0 || a.index >= was.items.Count) continue;
                        c.index = now.items.Count; now.items.Add(was.items[a.index]); break;
                    case ActionType.Concentrate:
                        now.concentrations++; break;
                }
                now.sequence.Add(c);
            }
            return now;
        }

        /// <summary>Esta ação não tem mais como existir?</summary>
        private static bool Gone(Unit u, UnitPlanWire was, int i)
        {
            var a = u.actionSequence[i];
            switch (a.Type)
            {
                case ActionType.Move: return a.Index < 0 || a.Index >= u.plannedPath.Count;
                case ActionType.Attack:
                    if (a.Index < 0 || a.Index >= u.plannedAttacks.Count) return true;
                    var atk = u.plannedAttacks[a.Index];
                    return atk.Mode == AttackMode.Unit && (atk.TargetUnit == null || atk.TargetUnit.IsDead);
                case ActionType.Spell:
                    if (a.Index < 0 || a.Index >= u.plannedSpells.Count) return true;
                    var sp = u.plannedSpells[a.Index];
                    if (sp.Def == null || (sp.TargetUnit != null && sp.TargetUnit.IsDead)) return true;
                    if (WallPlan.Reuses(sp.WallAct)) return SpellResolver.WallsOf(u.Grid, sp.WallId).Count == 0;
                    // Mirava alguém que não existe mais aqui: virou uma magia sem alvo, que ele não escolheu.
                    return sp.TargetUnit == null && was.spells.Exists(w => w.targetUnitId != 0 && w.spellId == sp.SpellId && w.targetTileX == sp.TargetTile.x && w.targetTileY == sp.TargetTile.y && UnitRegistry.Get(w.targetUnitId) == null);
                case ActionType.UseItem:
                    if (a.Index < 0 || a.Index >= u.plannedItems.Count) return true;
                    string id = u.plannedItems[a.Index]; int have = 0, use = 0;
                    foreach (var b in u.backpack) if (b == id) have++;
                    for (int k = 0; k <= i; k++) { var o = u.actionSequence[k]; if (o.Type == ActionType.UseItem && o.Index >= 0 && o.Index < u.plannedItems.Count && u.plannedItems[o.Index] == id) use++; }
                    return use > have;
                default: return false;
            }
        }
    }
}
