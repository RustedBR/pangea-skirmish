using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Espremer (2026-12-20, Marcus): na andada, um corpo N×N que não cabe num trecho (prop, parede, crista) passa
    /// comprimido para (N−1)×(N−1), sem pausa; cada vão atravessado custa +1 tick. Corpo 1×1 não tem o que comprimir.
    /// Código de encaixe por anchor: 0 = não cabe, 1 = cabe inteiro, 2..5 = só espremido (2 + índice do deslocamento do subcorpo).
    /// Funções puras: o jogo e o simulador da IA usam as mesmas.
    /// </summary>
    public static class SqueezeRule
    {
        /// <summary><see cref="FitDrop"/> (2026-12-26): meio corpo para fora da Muralha, descendo. Só passa, nunca para; não é vão (não custa ação nem encolhe o corpo).</summary>
        public const int FitNo = 0, FitFull = 1, FitDrop = 6;

        /// <summary>Onde o subcorpo (N−1) fica dentro da caixa N×N, na ordem fixa da regra.</summary>
        public static readonly Vector2Int[] Offsets = { new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(1, 1) };

        /// <summary>Limite de passos da busca que conta vãos (fixo: igual no jogo e na simulação).</summary>
        public const int CostSearchSteps = 40;

        public static bool IsSqueezed(int code) => code >= 2 && code < FitDrop;

        /// <summary>Célula de referência do corpo para testar o passo de altura (o anchor, ou o canto do subcorpo).</summary>
        public static Vector2Int RefCell(Vector2Int a, int code) => IsSqueezed(code) ? a + Offsets[code - 2] : a;

        /// <summary>Vãos da rota: cada corrida seguida de anchors espremidos conta 1 (o ponto de partida conta como "inteiro").</summary>
        public static int CountGaps(IReadOnlyList<Vector2Int> route, Func<Vector2Int, bool> isSqueezed)
        {
            int gaps = 0; bool prev = false;
            for (int i = 0; i < route.Count; i++)
            {
                bool sq = isSqueezed(route[i]);
                if (sq && !prev) gaps++;
                prev = sq;
            }
            return gaps;
        }

        /// <summary>Duração de uma andada em ticks: a base mais 1 por vão.</summary>
        public static int MoveTicks(int baseTicks, int gaps) => Mathf.Max(1, baseTicks) + Mathf.Max(0, gaps);
    }
}
