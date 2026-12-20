using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Mudanças na fila planejada (redesenho 2026-12-13, etapa 5): tirar, reordenar e limpar. A actionSequence manda;
    /// as listas por tipo (andadas, golpes, magias, poções) e os Index acompanham. Sem cena nem HUD.
    /// </summary>
    public static class PlanEditor
    {
        /// <summary>Tira o passo <paramref name="i"/> e o dado dele. false = índice fora da fila.</summary>
        public static bool RemoveAt(Unit u, int i)
        {
            if (u == null || i < 0 || i >= u.actionSequence.Count) return false;
            var a = u.actionSequence[i];
            u.StashCarried(a);   // herdada: o progresso fica guardado para quem puser de volta
            u.actionSequence.RemoveAt(i);
            switch (a.Type)
            {
                case ActionType.Move:
                    if (a.Index < u.plannedPath.Count) { u.plannedPath.RemoveAt(a.Index); u.plannedMoveCount--; Reindex(u, a.Type, a.Index); }
                    if (a.IsBonus) u.hasPlannedBonus = false;
                    break;
                case ActionType.Attack:
                    if (a.Index < u.plannedAttacks.Count) { u.plannedAttacks.RemoveAt(a.Index); Reindex(u, a.Type, a.Index); }
                    break;
                case ActionType.Spell:
                    if (a.Index < u.plannedSpells.Count) { u.plannedSpells.RemoveAt(a.Index); Reindex(u, a.Type, a.Index); }
                    break;
                case ActionType.UseItem:
                    if (a.Index < u.plannedItems.Count) { u.plannedItems.RemoveAt(a.Index); Reindex(u, a.Type, a.Index); }
                    break;
                case ActionType.Concentrate:
                    if (u.plannedConcentrations > 0) u.plannedConcentrations--;
                    break;
            }
            Recompute(u);
            return true;
        }

        /// <summary>
        /// Leva o passo <paramref name="from"/> para a posição <paramref name="to"/>. false = índice inválido, ou a nova
        /// ordem faria uma ação começar depois do fim do round (nada muda).
        /// </summary>
        public static bool Move(Unit u, int from, int to)
        {
            if (u == null || from < 0 || to < 0 || from >= u.actionSequence.Count || to >= u.actionSequence.Count) return false;
            var a = u.actionSequence[from];
            u.actionSequence.RemoveAt(from);
            u.actionSequence.Insert(to, a);
            if (!u.PlanStartsInRound())
            {
                u.actionSequence.RemoveAt(to);
                u.actionSequence.Insert(from, a);
                u.RefreshSqueeze();   // PlanStartsInRound recalculou na ordem nova
                return false;
            }
            Recompute(u);
            return true;
        }

        /// <summary>Zera o plano inteiro, inclusive poções e custos.</summary>
        public static void Clear(Unit u)
        {
            if (u == null) return;
            foreach (var a in u.actionSequence) u.StashCarried(a);
            u.actionSequence.Clear();
            u.plannedPath.Clear();
            u.plannedAttacks.Clear();
            u.plannedSpells.Clear();
            u.plannedItems.Clear();
            u.plannedMoveCount = 0;
            u.plannedConcentrations = 0;
            u.hasPlannedBonus = false;
            u.bonusDamageThisAttack = false;
            u.reservedMana = 0;
            Recompute(u);
        }

        private static void Reindex(Unit u, ActionType type, int removed)
        {
            for (int k = 0; k < u.actionSequence.Count; k++)
            {
                var x = u.actionSequence[k];
                if (x.Type != type || x.Index <= removed) continue;
                x.Index--;
                u.actionSequence[k] = x;
            }
        }

        private static void Recompute(Unit u)
        {
            u.RecomputePlannedAnchor();
            u.RecomputeTickBudget();
        }
    }
}
