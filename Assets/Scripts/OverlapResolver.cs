using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// GDD-029 §3: na fase de ação as unidades podem ficar umas sobre as outras; ao entrar no
    /// planejamento cada par sobreposto se afasta no eixo de menor penetração. As duas andam,
    /// e a maior anda menos (a parte de cada uma é proporcional ao tamanho da OUTRA).
    /// Se o destino de uma não é válido (borda, parede), a outra anda a sobreposição inteira.
    /// Determinístico (ordem da lista, sem RNG): seguro para o lockstep do multiplayer.
    /// </summary>
    public static class OverlapResolver
    {
        public struct Body
        {
            public Vector2Int Anchor;
            public int Size;
            public Body(Vector2Int anchor, int size) { Anchor = anchor; Size = Mathf.Max(1, size); }
        }

        /// <summary>
        /// Núcleo puro (testável sem cena). Devolve os anchors finais na mesma ordem de <paramref name="bodies"/>.
        /// <paramref name="canPlace"/>(índice, anchor) diz se aquele corpo pode ficar ali.
        /// </summary>
        public static Vector2Int[] Separate(IReadOnlyList<Body> bodies, Func<int, Vector2Int, bool> canPlace, int maxPasses)
        {
            var pos = new Vector2Int[bodies.Count];
            for (int i = 0; i < bodies.Count; i++) pos[i] = bodies[i].Anchor;

            for (int pass = 0; pass < Mathf.Max(1, maxPasses); pass++)
            {
                bool moved = false;
                for (int i = 0; i < bodies.Count; i++)
                for (int j = i + 1; j < bodies.Count; j++)
                {
                    int sa = bodies[i].Size, sb = bodies[j].Size;
                    Vector2Int a = pos[i], b = pos[j];
                    int ox = Mathf.Min(a.x + sa, b.x + sb) - Mathf.Max(a.x, b.x);
                    int oy = Mathf.Min(a.y + sa, b.y + sb) - Mathf.Max(a.y, b.y);
                    if (ox <= 0 || oy <= 0) continue;

                    // Centros ×2 para ficar em inteiros.
                    int cdx = (2 * b.x + sb) - (2 * a.x + sa);
                    int cdy = (2 * b.y + sb) - (2 * a.y + sa);
                    bool alongX = ox < oy || (ox == oy && Mathf.Abs(cdx) >= Mathf.Abs(cdy));
                    int p = alongX ? ox : oy;
                    int cd = alongX ? cdx : cdy;
                    int sign = cd >= 0 ? 1 : -1;            // centros iguais: i vai para o lado negativo
                    var axis = alongX ? Vector2Int.right : Vector2Int.up;

                    int shareA = (p * sb + (sa + sb) / 2) / (sa + sb);   // maior anda menos (arredondado)
                    int shareB = p - shareA;
                    var candA = a - axis * (sign * shareA);
                    var candB = b + axis * (sign * shareB);
                    bool okA = shareA == 0 || canPlace(i, candA);
                    bool okB = shareB == 0 || canPlace(j, candB);

                    if (okA && okB) { pos[i] = candA; pos[j] = candB; moved = true; }
                    else if (okA && canPlace(i, a - axis * (sign * p))) { pos[i] = a - axis * (sign * p); moved = true; }
                    else if (okB && canPlace(j, b + axis * (sign * p))) { pos[j] = b + axis * (sign * p); moved = true; }
                }
                if (!moved) break;
            }

            // Rede de segurança: amontoados de 3+ podem oscilar entre pares. Quem ainda estiver
            // sobreposto vai para o anchor válido livre mais próximo (anéis crescentes, ordem fixa).
            for (int i = 0; i < bodies.Count; i++)
            {
                if (!OverlapsAny(pos, bodies, i, pos[i])) continue;
                bool placed = false;
                for (int r = 1; r <= 64 && !placed; r++)
                for (int dx = -r; dx <= r && !placed; dx++)
                for (int dy = -r; dy <= r && !placed; dy++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                    var c = pos[i] + new Vector2Int(dx, dy);
                    if (!canPlace(i, c) || OverlapsAny(pos, bodies, i, c)) continue;
                    pos[i] = c; placed = true;
                }
            }
            return pos;
        }

        private static bool OverlapsAny(Vector2Int[] pos, IReadOnlyList<Body> bodies, int self, Vector2Int at)
        {
            for (int k = 0; k < bodies.Count; k++)
                if (k != self && GridManager.FootprintsOverlap(at, bodies[self].Size, pos[k], bodies[k].Size)) return true;
            return false;
        }

        /// <summary>Separa as unidades vivas do grid. Devolve quantas foram empurradas.</summary>
        /// <param name="snap">false: só muda a posição lógica; quem chamou anima o corpo (Unit.AnimateMoveFrom).</param>
        public static int ResolveUnits(GridManager grid, IList<Unit> units, Action<Unit, Vector2Int, Vector2Int> onPushed = null, bool snap = true)
        {
            if (grid == null || units == null) return 0;
            var list = new List<Unit>();
            foreach (var u in units)
                if (u != null && !u.IsDead && (u.Grid == null || u.Grid == grid)) list.Add(u);
            if (list.Count < 2) return 0;

            var bodies = new List<Body>(list.Count);
            foreach (var u in list) bodies.Add(new Body(u.anchor, u.stats.Footprint));

            var t = Tuning.Get();
            var result = Separate(bodies, (i, a) => grid.IsAnchorInBounds(a, bodies[i].Size) && !grid.WallBars(list[i].anchor, a, bodies[i].Size), t != null ? t.overlapPushMaxPasses : 32);

            int pushed = 0;
            for (int i = 0; i < list.Count; i++)
            {
                if (result[i] == list[i].anchor) continue;
                var from = list[i].anchor;
                if (snap) list[i].TeleportTo(result[i]);
                else
                {
                    var u = list[i];
                    u.anchor = result[i]; u.plannedAnchor = result[i]; u.plannedBonusAnchor = result[i];
                }
                onPushed?.Invoke(list[i], from, result[i]);
                pushed++;
            }
            return pushed;
        }
    }
}
