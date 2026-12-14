using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Redesenho do planejamento, etapa 1: área de Andar, faixa de Atacar e contornos (PlanGeometry).</summary>
public class PlanGeometryTests
{
    [Test]
    public void FootprintUnion_NeighborAnchors_NoDuplicates()
    {
        var u = PlanGeometry.FootprintUnion(new[] { new Vector2Int(0, 0), new Vector2Int(1, 0) }, 2);
        Assert.AreEqual(6, u.Count, "2×2 em (0,0) e (1,0) cobrem 3×2");
        Assert.IsTrue(u.Contains(new Vector2Int(2, 1)));
        Assert.IsFalse(u.Contains(new Vector2Int(3, 0)));
    }

    [Test]
    public void FootprintUnion_MatchesAnchorsPlusBody()
    {
        var anchors = new List<Vector2Int>();
        for (int x = -2; x <= 2; x++)
            for (int y = -2; y <= 2; y++) anchors.Add(new Vector2Int(x, y));
        var u = PlanGeometry.FootprintUnion(anchors, 4);
        Assert.AreEqual(8 * 8, u.Count, "anchors 5×5 + corpo 4×4 = 8×8 células");
        Assert.AreEqual(0, PlanGeometry.FootprintUnion(null, 4).Count);
    }

    [Test]
    public void RangeBand_4x4_Range2_Is48Cells_WithoutBody()
    {
        var a = new Vector2Int(10, 10);
        var band = PlanGeometry.RangeBand(a, 4, 2, null);
        Assert.AreEqual(48, band.Count, "(4 + 2·2)² − 4² = 48");
        foreach (var c in band)
        {
            Assert.IsFalse(GridManager.InFootprint(a, 4, c), $"{c} é do corpo");
            Assert.LessOrEqual(GridManager.FootprintGap(a, 4, c, 1), 2);
        }
    }

    [Test]
    public void RangeBand_EqualsReachCellsMinusBody()
    {
        // ReachCells (PlanningController) = células com FootprintGap ≤ alcance dentro do mapa; a faixa tira o corpo.
        var a = new Vector2Int(1, 3);
        int fp = 3, range = 5;
        System.Func<Vector2Int, bool> inMap = c => c.x >= 0 && c.y >= 0 && c.x < 30 && c.y < 30;
        var expected = new HashSet<Vector2Int>();
        for (int x = a.x - range; x < a.x + fp + range; x++)
            for (int y = a.y - range; y < a.y + fp + range; y++)
            {
                var c = new Vector2Int(x, y);
                if (!inMap(c) || GridManager.FootprintGap(a, fp, c, 1) > range) continue;
                if (!GridManager.FootprintsOverlap(a, fp, c, 1)) expected.Add(c);
            }
        CollectionAssert.AreEquivalent(expected, PlanGeometry.RangeBand(a, fp, range, inMap));
    }

    [Test]
    public void OuterEdges_Square4x4_Has16()
    {
        var edges = PlanGeometry.OuterEdges(GridManager.FootprintCellsOf(new Vector2Int(5, 5), 4));
        Assert.AreEqual(16, edges.Count);
    }

    [Test]
    public void OuterEdges_LShape_NoInnerEdges()
    {
        var cells = new HashSet<Vector2Int> { new Vector2Int(0, 0), new Vector2Int(1, 0), new Vector2Int(0, 1) };
        var edges = PlanGeometry.OuterEdges(cells);
        Assert.AreEqual(8, edges.Count, "3 células × 4 lados − 2 lados internos × 2");
        foreach (var e in edges)
        {
            Assert.IsTrue(cells.Contains(e.Cell));
            Assert.IsFalse(cells.Contains(e.Cell + e.Side), $"aresta interna {e}");
            Assert.AreEqual(1, Mathf.Abs(e.Side.x) + Mathf.Abs(e.Side.y), "lado em 4 direções");
        }
        Assert.AreEqual(0, PlanGeometry.OuterEdges(new List<Vector2Int>()).Count);
    }

    [Test]
    public void OuterEdges_RingKeepsHoleEdges()
    {
        // Anel 3×3 sem o meio: 12 arestas por fora + 4 em volta do buraco.
        var cells = new HashSet<Vector2Int>();
        for (int x = 0; x < 3; x++)
            for (int y = 0; y < 3; y++)
                if (x != 1 || y != 1) cells.Add(new Vector2Int(x, y));
        Assert.AreEqual(16, PlanGeometry.OuterEdges(cells).Count);
    }

    [Test]
    public void FootprintOutline_Is4NEdges_OnTheBody()
    {
        var a = new Vector2Int(-3, 7);
        var edges = PlanGeometry.FootprintOutline(a, 3);
        Assert.AreEqual(12, edges.Count);
        foreach (var e in edges)
        {
            Assert.IsTrue(GridManager.InFootprint(a, 3, e.Cell));
            Assert.IsFalse(GridManager.InFootprint(a, 3, e.Cell + e.Side));
        }
    }
}
