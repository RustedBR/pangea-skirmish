using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Aresta de uma célula que dá para fora de um conjunto: <see cref="Side"/> aponta para o vizinho de fora.</summary>
    public struct CellEdge
    {
        public Vector2Int Cell;
        public Vector2Int Side;   // (0,-1), (1,0), (0,1) ou (-1,0)
        public CellEdge(Vector2Int cell, Vector2Int side) { Cell = cell; Side = side; }
        public override string ToString() => $"{Cell}→{Side}";
    }

    /// <summary>
    /// Geometria do desenho no chão do planejamento (redesenho 2026-12-13). Só contas, sem cena:
    /// área de Andar (união das pegadas), faixa de Atacar (alcance fora do corpo) e contornos.
    /// </summary>
    public static class PlanGeometry
    {
        /// <summary>Os 4 lados na ordem do protótipo (region): y−, x+, y+, x−.</summary>
        public static readonly Vector2Int[] Sides =
            { new Vector2Int(0, -1), new Vector2Int(1, 0), new Vector2Int(0, 1), new Vector2Int(-1, 0) };

        /// <summary>Área de Andar: todas as células cobertas pelo corpo N×N em algum dos anchors.</summary>
        public static HashSet<Vector2Int> FootprintUnion(IEnumerable<Vector2Int> anchors, int fp)
        {
            var set = new HashSet<Vector2Int>();
            if (anchors == null) return set;
            foreach (var a in anchors)
                for (int dx = 0; dx < fp; dx++)
                    for (int dy = 0; dy < fp; dy++) set.Add(new Vector2Int(a.x + dx, a.y + dy));
            return set;
        }

        /// <summary>
        /// Faixa de Atacar: células ao alcance <paramref name="range"/> do corpo (Chebyshev, como FootprintGap)
        /// que ficam FORA do próprio corpo. <paramref name="inBounds"/> filtra células fora do mapa (null = todas).
        /// </summary>
        public static HashSet<Vector2Int> RangeBand(Vector2Int anchor, int fp, int range, Func<Vector2Int, bool> inBounds)
        {
            var set = new HashSet<Vector2Int>();
            for (int x = anchor.x - range; x < anchor.x + fp + range; x++)
                for (int y = anchor.y - range; y < anchor.y + fp + range; y++)
                {
                    var c = new Vector2Int(x, y);
                    if (inBounds != null && !inBounds(c)) continue;
                    if (GridManager.FootprintGap(anchor, fp, c, 1) > range) continue;
                    if (GridManager.InFootprint(anchor, fp, c)) continue;
                    set.Add(c);
                }
            return set;
        }

        /// <summary>Arestas do contorno externo: cada lado de célula cujo vizinho não está no conjunto.</summary>
        public static List<CellEdge> OuterEdges(ICollection<Vector2Int> cells)
        {
            var edges = new List<CellEdge>();
            if (cells == null) return edges;
            var set = cells as HashSet<Vector2Int> ?? new HashSet<Vector2Int>(cells);
            foreach (var c in set)
                foreach (var s in Sides)
                    if (!set.Contains(c + s)) edges.Add(new CellEdge(c, s));
            return edges;
        }

        /// <summary>Contorno de uma pegada (corpo N×N): 4·N arestas.</summary>
        public static List<CellEdge> FootprintOutline(Vector2Int anchor, int fp) =>
            OuterEdges(GridManager.FootprintCellsOf(anchor, fp));
    }
}
