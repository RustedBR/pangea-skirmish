using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Geometria da zona de nascimento, a mesma no cliente e no host.</summary>
    public static class SpawnZone
    {
        /// <summary>
        /// Células onde o jogador pode nascer. Times (PvP e Coop): time 0 na metade x &lt; w/2, time 1 na outra.
        /// Todos contra todos: um quadrante por slot (0=SO, 1=SE, 2=NO, 3=NE).
        /// </summary>
        public static RectInt ZoneRect(bool freeForAll, int slotIdx, int team, int w, int h)
        {
            int halfW = w / 2, halfH = h / 2;
            if (!freeForAll) return new RectInt(team == 0 ? 0 : halfW, 0, team == 0 ? halfW : w - halfW, h);
            bool right = slotIdx == 1 || slotIdx == 3, top = slotIdx >= 2;
            return new RectInt(right ? halfW : 0, top ? halfH : 0, right ? w - halfW : halfW, top ? h - halfH : halfH);
        }

        /// <summary>
        /// Onde o jogador pode nascer (2026-12-24, Marcus: "entrada pelas trilhas"): as entradas do time dele na planta. No todos contra
        /// todos o "time" é o slot. Mapa sem planta: a metade ou o quadrante de sempre.
        /// </summary>
        public static List<RectInt> Zones(GridManager grid, bool freeForAll, int slotIdx, int team)
        {
            var l = new List<RectInt>(); int side = freeForAll ? slotIdx : team;
            foreach (var z in grid.Spawns) if (z.team == side) l.Add(z.Rect);
            if (l.Count == 0) l.Add(ZoneRect(freeForAll, slotIdx, team, grid.width, grid.height));
            return l;
        }

        /// <summary>O corpo inteiro (âncora = canto, fp×fp) cabe na zona?</summary>
        public static bool BodyInZone(RectInt zone, Vector2Int anchor, int fp) =>
            anchor.x >= zone.xMin && anchor.y >= zone.yMin && anchor.x + fp <= zone.xMax && anchor.y + fp <= zone.yMax;

        /// <summary>
        /// Âncora do corpo centrado na célula apontada, encostada para dentro da zona: apontar para a beirada
        /// pintada põe o personagem rente a ela em vez de recusar.
        /// </summary>
        public static Vector2Int SnapAnchor(RectInt zone, Vector2Int cell, int fp)
        {
            int off = (fp - 1) / 2;
            return new Vector2Int(Mathf.Clamp(cell.x - off, zone.xMin, Mathf.Max(zone.xMin, zone.xMax - fp)),
                                  Mathf.Clamp(cell.y - off, zone.yMin, Mathf.Max(zone.yMin, zone.yMax - fp)));
        }
    }
}
