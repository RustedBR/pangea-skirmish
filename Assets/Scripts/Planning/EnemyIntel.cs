using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Uma casa da fileira de um inimigo na linha do tempo do planejamento.</summary>
    public struct IntelStep
    {
        public bool Known;                // false = "?" (uma casa)
        public ActionType Type;
        public int Ticks;
        public Unit Target;               // quem ele ataca ou enfeitiça (null = sem alvo de unidade)
        public SpellDef Spell;
        public bool IsReaction, IsLost;
    }

    /// <summary>
    /// O que dá para saber de um inimigo ao planejar (redesenho, etapa 8): só o que já está na fila dele
    /// (a ação em curso, ou tudo com Visão). O resto das casas do round é "?". Não lê os rascunhos: esses têm
    /// fileira própria na barra.
    /// </summary>
    public static class EnemyIntel
    {
        public static List<IntelStep> KnownSteps(Unit enemy, int columns, bool seeCurrent, bool seeAll)
        {
            var list = new List<IntelStep>();
            int used = 0, index = 0;
            if (enemy != null)
                foreach (var q in enemy.queue)
                {
                    if (used >= columns || !(seeAll || (seeCurrent && index == 0))) break;
                    index++;
                    int ticks = Mathf.Min(q.Remaining, columns - used);
                    if (ticks <= 0) continue;
                    bool spell = q.Type == ActionType.Spell;
                    list.Add(new IntelStep
                    {
                        Known = true, Type = q.Type, Ticks = ticks,
                        Target = q.Type == ActionType.Attack ? q.Attack.TargetUnit : spell ? q.Spell.TargetUnit : null,
                        Spell = spell ? q.Spell.Def : null,
                        IsReaction = q.IsReaction, IsLost = q.IsLost,
                    });
                    used += ticks;
                }
            for (; used < columns; used++) list.Add(new IntelStep { Ticks = 1 });
            return list;
        }
    }
}
