using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Distâncias da andada para o planejamento (redesenho 2026-12-13): a mesma busca em largura de
    /// GridManager.GetReachableAnchors (8 vizinhos, custo 1, cada passo checado por canStep), só que
    /// devolvendo os passos até cada anchor. É uma CÓPIA do algoritmo: GetReachableAnchors fica intacto
    /// porque a resolução e a IA (lockstep) dependem dele. ReachSearchTests prende os dois no mesmo conjunto.
    /// </summary>
    public static class ReachSearch
    {
        /// <summary>
        /// Anchors alcançáveis a partir de <paramref name="from"/> em até <paramref name="budget"/> passos e
        /// quantos passos cada um custa. <paramref name="inBounds"/> diz se o corpo cabe no anchor;
        /// <paramref name="canStep"/>(de, para) diz se o passo entre vizinhos é legal (altura, parede).
        /// O próprio from entra com 0 se couber. Ordem de inserção igual à de GetReachableAnchors (dx externo, dy interno).
        /// </summary>
        public static Dictionary<Vector2Int, int> Distances(Vector2Int from, int budget,
                                                            Func<Vector2Int, bool> inBounds,
                                                            Func<Vector2Int, Vector2Int, bool> canStep)
        {
            budget = Mathf.Max(0, budget);
            int side = budget * 2 + 1;
            var dist = new int[side, side];
            for (int ix = 0; ix < side; ix++)
                for (int iy = 0; iy < side; iy++) dist[ix, iy] = -1;
            dist[budget, budget] = 0;

            var queue = new Queue<Vector2Int>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                int dcur = dist[cur.x - from.x + budget, cur.y - from.y + budget];
                if (dcur >= budget) continue;
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var nxt = new Vector2Int(cur.x + dx, cur.y + dy);
                    int ix = nxt.x - from.x + budget, iy = nxt.y - from.y + budget;
                    if (ix < 0 || iy < 0 || ix >= side || iy >= side) continue;
                    if (dist[ix, iy] >= 0) continue;
                    if (!inBounds(nxt)) continue;
                    if (!canStep(cur, nxt)) continue;
                    dist[ix, iy] = dcur + 1;
                    queue.Enqueue(nxt);
                }
            }

            var result = new Dictionary<Vector2Int, int>();
            for (int dx = -budget; dx <= budget; dx++)
            for (int dy = -budget; dy <= budget; dy++)
            {
                int d = dist[dx + budget, dy + budget];
                if (d < 0) continue;
                var anchor = new Vector2Int(from.x + dx, from.y + dy);
                if (!inBounds(anchor)) continue;
                result.Add(anchor, d);
            }
            return result;
        }

        /// <summary>Distância de Chebyshev entre dois anchors (o "longe demais" da prévia).</summary>
        public static int Chebyshev(Vector2Int a, Vector2Int b) =>
            Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
    }
}
