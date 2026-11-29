using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using PangeaSkirmish;

/// <summary>Testes da mecânica de colisão real (GDD-028 fase 2).</summary>
public class CollisionTests
{
    [Test]
    public void CollisionGrid_OccupyRelease_IsFootprintFree()
    {
        var c = new CollisionGrid();
        c.Configure(20, 20);
        Assert.IsTrue(c.IsFootprintFree(new Vector2Int(3, 3), 3));
        object who = new object();
        c.Occupy(new Vector2Int(3, 3), 3, who);
        Assert.IsFalse(c.IsFootprintFree(new Vector2Int(3, 3), 3));
        Assert.IsFalse(c.IsFootprintFree(new Vector2Int(4, 4), 3)); // sobreposição parcial
        Assert.IsTrue(c.IsFootprintFree(new Vector2Int(3, 3), 3, who)); // ignore = quem ocupa
        c.Release(new Vector2Int(3, 3), 3);
        Assert.IsTrue(c.IsFootprintFree(new Vector2Int(3, 3), 3));
    }

    [Test]
    public void CollisionGrid_Walkable_Blocks()
    {
        var c = new CollisionGrid();
        c.Configure(10, 10);
        Assert.IsTrue(c.IsWalkable(2, 2));
        c.SetWalkable(2, 2, false);
        Assert.IsFalse(c.IsWalkable(2, 2));
    }

    [Test]
    public void CollisionGrid_ZLevel_RampDelta()
    {
        var c = new CollisionGrid();
        c.Configure(10, 10);
        c.SetZLevel(2, 2, 1);
        c.SetZLevel(3, 2, 2);
        Assert.AreEqual(1, c.HeightDelta(2, 2, 3, 2)); // Δ<=1 = rampa jogável
        c.SetZLevel(4, 2, 5);
        Assert.AreEqual(3, c.HeightDelta(3, 2, 4, 2)); // Δ>1 = bloqueia
    }

    [Test]
    public void UnitBridge_RegistersAndClearsOccupancy()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        var u = TestKit.Unit("U", new Vector2Int(2, 2));
        u.Init(grid, new Vector2Int(2, 2), Color.white, "");
        UnitCollisionBridge.SyncAll(grid);
        Assert.IsFalse(grid.Collision.IsFootprintFree(new Vector2Int(2, 2), u.stats.Footprint));
        Object.DestroyImmediate(u.gameObject);
        UnitCollisionBridge.SyncAll(grid);
        Assert.IsTrue(grid.Collision.IsFootprintFree(new Vector2Int(2, 2), 3));
        Object.DestroyImmediate(grid.gameObject);
    }

    [Test]
    public void Barrier_RegistersAsOccupant()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        var field = new SpellField();
        var wall = new SpellZone { Kind = SpellEffect.Barrier, Caster = null, Name = "Muralha" };
        wall.Cells.Add(new Vector2Int(5, 5));   // Cells é readonly: usa Add
        field.Add(wall, grid);
        Assert.IsTrue(grid.Collision.IsOccupied(5, 5));
        Object.DestroyImmediate(grid.gameObject);
    }

    [Test]
    public void Grid_IsAnchorInBounds_RejectsNonWalkableCell()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        grid.Collision.SetWalkable(5, 5, false);
        // Footprint 3x3 em (3,3) cobre (5,5) → inválido; em (10,10) → válido.
        Assert.IsFalse(grid.IsAnchorInBounds(new Vector2Int(3, 3), 3));
        Assert.IsTrue(grid.IsAnchorInBounds(new Vector2Int(10, 10), 3));
        Object.DestroyImmediate(grid.gameObject);
    }

    [Test]
    public void Grid_CanStepBetween_BlocksZJumpAndNonWalkable()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        grid.Collision.SetZLevel(2, 2, 1);
        grid.Collision.SetZLevel(3, 2, 2);
        Assert.IsTrue(grid.CanStepBetween(new Vector2Int(2, 2), new Vector2Int(3, 2))); // Δ1 = rampa
        grid.Collision.SetZLevel(3, 2, 3);
        Assert.IsTrue(grid.CanStepBetween(new Vector2Int(2, 2), new Vector2Int(3, 2))); // Δ2 = ainda atravessa (GDD-029)
        grid.Collision.SetZLevel(3, 2, 4);
        Assert.IsFalse(grid.CanStepBetween(new Vector2Int(2, 2), new Vector2Int(3, 2))); // Δ3 = parede
        grid.Collision.SetZLevel(3, 2, 1);
        grid.Collision.SetWalkable(3, 2, false);
        Assert.IsFalse(grid.CanStepBetween(new Vector2Int(2, 2), new Vector2Int(3, 2))); // chão sólido
        Object.DestroyImmediate(grid.gameObject);
    }

    // ── GDD-029: sobreposição na ação + empurrão no planejamento ──

    [Test]
    public void Overlap_EqualSizes_BothMoveHalf()
    {
        var bodies = new List<OverlapResolver.Body> { new OverlapResolver.Body(new Vector2Int(10, 10), 9), new OverlapResolver.Body(new Vector2Int(16, 10), 9) };
        var r = OverlapResolver.Separate(bodies, (i, a) => true, 32);
        Assert.AreEqual(new Vector2Int(8, 10), r[0]);   // sobreposição de 3 colunas: 2 para um lado, 1 para o outro
        Assert.AreEqual(new Vector2Int(17, 10), r[1]);
        Assert.LessOrEqual(r[0].x + 9, r[1].x);
    }

    [Test]
    public void Overlap_BiggerMovesLess()
    {
        var bodies = new List<OverlapResolver.Body> { new OverlapResolver.Body(new Vector2Int(10, 10), 18), new OverlapResolver.Body(new Vector2Int(22, 14), 9) };
        var r = OverlapResolver.Separate(bodies, (i, a) => true, 32);
        int bigMoved = Mathf.Abs(r[0].x - 10) + Mathf.Abs(r[0].y - 10);
        int smallMoved = Mathf.Abs(r[1].x - 22) + Mathf.Abs(r[1].y - 14);
        Assert.Less(bigMoved, smallMoved);
        Assert.LessOrEqual(r[0].x + 18, r[1].x);
    }

    [Test]
    public void Overlap_BlockedSide_OtherTakesAll()
    {
        var bodies = new List<OverlapResolver.Body> { new OverlapResolver.Body(new Vector2Int(0, 0), 9), new OverlapResolver.Body(new Vector2Int(4, 0), 9) };
        var r = OverlapResolver.Separate(bodies, (i, a) => a.x >= 0 && a.y >= 0, 32);  // unidade 0 colada na borda
        Assert.AreEqual(new Vector2Int(0, 0), r[0]);
        Assert.AreEqual(new Vector2Int(9, 0), r[1]);
    }

    [Test]
    public void Overlap_ThreeStacked_AllSeparated()
    {
        var bodies = new List<OverlapResolver.Body> { new OverlapResolver.Body(new Vector2Int(30, 30), 9), new OverlapResolver.Body(new Vector2Int(31, 30), 9), new OverlapResolver.Body(new Vector2Int(32, 31), 9) };
        var r = OverlapResolver.Separate(bodies, (i, a) => true, 64);
        for (int i = 0; i < 3; i++)
            for (int j = i + 1; j < 3; j++)
                Assert.IsFalse(GridManager.FootprintsOverlap(r[i], 9, r[j], 9), $"{i} e {j} ainda sobrepostos");
    }

    [Test]
    public void Overlap_RandomPiles_NeverLeftOverlapping()
    {
        var rng = new System.Random(1);
        int[] sizes = { 9, 9, 9, 4, 18 };
        for (int t = 0; t < 1000; t++)
        {
            int n = rng.Next(2, 7);
            var bodies = new List<OverlapResolver.Body>();
            for (int i = 0; i < n; i++)
                bodies.Add(new OverlapResolver.Body(new Vector2Int(rng.Next(40, 56), rng.Next(40, 56)), sizes[rng.Next(sizes.Length)]));
            var r = OverlapResolver.Separate(bodies, (i, a) => true, 32);
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    Assert.IsFalse(GridManager.FootprintsOverlap(r[i], bodies[i].Size, r[j], bodies[j].Size), $"caso {t}: {i} e {j} sobrepostos");
        }
    }

    // ── GDD-029: expansão do mapa ──

    [Test]
    public void Expansion_OnlyTriggeredSide()
    {
        var s = MapExpansion.Plan(90, 90, new[] { (new Vector2Int(78, 40), 9) }, 9, 9);
        Assert.AreEqual(9, s.Right);
        Assert.AreEqual(0, s.Left); Assert.AreEqual(0, s.Up); Assert.AreEqual(0, s.Down);
        Assert.IsFalse(MapExpansion.Plan(90, 90, new[] { (new Vector2Int(40, 40), 9) }, 9, 9).Any);
    }

    [Test]
    public void Expansion_StripCopiesBorderHeight()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        grid.SetCell(19, 5, grid.GetTerrainName(19, 5), 2, "");
        var u = TestKit.Unit("U", new Vector2Int(10, 5));
        u.Init(grid, new Vector2Int(10, 5), Color.white, "");
        var units = new List<Unit> { u };
        bool grew = MapExpansion.ExpandIfNeeded(grid, units, null);
        Assert.IsTrue(grew);
        Assert.Greater(grid.width, 20);
        Assert.AreEqual(2, grid.GetHeight(grid.width - 1, 5 + 9), "faixa nova não seguiu a altura da borda"); // grid 20x20 também cresce para baixo (+9)
        Assert.AreEqual(new Vector2Int(10, 14), u.anchor, "unidade não foi deslocada junto com a faixa de baixo");
        Object.DestroyImmediate(u.gameObject);
        Object.DestroyImmediate(grid.gameObject);
    }
}
