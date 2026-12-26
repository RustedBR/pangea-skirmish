using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using PangeaSkirmish;

/// <summary>Gerador da Floresta Primordial (2026-12-19): determinismo, expansão, clareira livre e mapa conectado.</summary>
public class ForestGeneratorTests
{
    [Test]
    public void SameSeed_SameMap_DifferentSeed_DifferentMap()
    {
        var a = ForestGenerator.Generate(123, 60, 60);
        var b = ForestGenerator.Generate(123, 60, 60);
        var c = ForestGenerator.Generate(124, 60, 60);
        CollectionAssert.AreEqual(a.heights, b.heights);
        CollectionAssert.AreEqual(a.terrainNames, b.terrainNames);
        CollectionAssert.AreEqual(a.rampCells, b.rampCells);
        Assert.AreEqual(a.props.Count, b.props.Count);
        for (int i = 0; i < a.props.Count; i++)
        {
            Assert.AreEqual(a.props[i].x, b.props[i].x);
            Assert.AreEqual(a.props[i].y, b.props[i].y);
        }
        Assert.AreNotEqual(string.Join(",", a.heights), string.Join(",", c.heights));
    }

    [Test]
    public void ClearingIsFlatAndFree()
    {
        var m = ForestGenerator.Generate(99, 90, 90);
        int cx = 45, cy = 45, h0 = m.HeightAt(cx, cy);
        Assert.AreEqual(ForestGenerator.PlainLevel, h0);
        for (int x = cx - 8; x <= cx + 8; x++)
            for (int y = cy - 8; y <= cy + 8; y++)
            {
                Assert.AreEqual(h0, m.HeightAt(x, y), $"clareira plana em ({x},{y})");
                foreach (var p in m.props) Assert.IsFalse(p.Covers(x, y), $"árvore na clareira em ({x},{y})");
            }
    }

    [Test]
    public void HasLowsHighsAndRamps()
    {
        int low = 0, high = 0, ramps = 0;
        foreach (int seed in new[] { 1, 2, 3 })
        {
            var m = ForestGenerator.Generate(seed, 90, 90);
            for (int i = 0; i < m.heights.Length; i++)
            {
                if (m.heights[i] == ForestGenerator.LowLevel) low++;
                if (m.heights[i] == ForestGenerator.HighLevel) high++;
                if (m.rampCells[i]) ramps++;
            }
        }
        Assert.Greater(low, 0, "pontos baixos");
        Assert.Greater(high, 0, "pontos altos");
        Assert.Greater(ramps, 0, "rampas");
    }

    [Test]
    public void EveryCellReachableFromCenter_WithClimbableSteps()
    {
        foreach (int seed in new[] { 7, 777, -42 })
        {
            var m = ForestGenerator.Generate(seed, 90, 90);
            var seen = new bool[90, 90];
            var q = new Queue<Vector2Int>();
            q.Enqueue(new Vector2Int(45, 45)); seen[45, 45] = true;
            var dirs = new[] { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };
            while (q.Count > 0)
            {
                var c = q.Dequeue();
                foreach (var d in dirs)
                {
                    var n = c + d;
                    if (n.x < 0 || n.y < 0 || n.x >= 90 || n.y >= 90 || seen[n.x, n.y]) continue;
                    if (Mathf.Abs(m.HeightAt(n.x, n.y) - m.HeightAt(c.x, c.y)) > 2) continue;
                    seen[n.x, n.y] = true; q.Enqueue(n);
                }
            }
            for (int x = 0; x < 90; x++)
                for (int y = 0; y < 90; y++)
                    if (!m.wallCells[m.Flat(x, y)])
                        Assert.IsTrue(seen[x, y], $"semente {seed}: célula ({x},{y}) sem caminho até o centro");
        }
    }

    [Test]
    public void HasTerrainWalls_TallerThanAStep()
    {
        int walls = 0;
        foreach (int seed in new[] { 1, 2, 3 })
        {
            var m = ForestGenerator.Generate(seed, 90, 90);
            for (int x = 1; x < 89; x++)
                for (int y = 1; y < 89; y++)
                {
                    if (!m.wallCells[m.Flat(x, y)]) continue;
                    // conta a parede de borda: algum vizinho fora dela fica bem abaixo (intransponível)
                    foreach (var d in new[] { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down })
                        if (!m.wallCells[m.Flat(x + d.x, y + d.y)] && m.HeightAt(x, y) - m.HeightAt(x + d.x, y + d.y) > 2) { walls++; break; }
                }
        }
        Assert.Greater(walls, 50, "paredes de terreno");
    }

    [Test]
    public void TerrainWall_BlocksShot_ButCliffEdgeDoesNot()
    {
        var map = MapData.CreateEmpty(40, 40);
        for (int i = 0; i < map.heights.Length; i++) map.heights[i] = 3;
        for (int y = 0; y < 40; y++) for (int x = 18; x < 21; x++) map.heights[map.Flat(x, y)] = 13;   // parede no meio
        for (int y = 0; y < 40; y++) for (int x = 30; x < 40; x++) map.heights[map.Flat(x, y)] = 6;    // patamar alto à direita
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.sourceMap = map; grid.width = 40; grid.height = 40; grid.Build();
        Assert.IsTrue(ShotLine.Blocked(grid, new Vector2Int(5, 10), 4, new Vector2Int(25, 10), 4).HasValue, "parede segura");
        Assert.IsFalse(ShotLine.Blocked(grid, new Vector2Int(22, 10), 4, new Vector2Int(33, 10), 4).HasValue, "atirar para o patamar alto passa");
        var rig = GameObject.Find("GridRig");
        Object.DestroyImmediate(grid.gameObject);
        if (rig != null) Object.DestroyImmediate(rig);
    }

    [Test]
    public void ExpansionStrip_ContinuesTheSameForest()
    {
        // Faixa nova pela esquerda: as células dela saem da mesma função global (semente + coordenada).
        var m = ForestGenerator.Generate(55, 40, 40);
        var origin = new Vector2Int(m.genOriginX, m.genOriginY);
        var big = MapData.CreateEmpty(49, 40);
        var newOrigin = origin - new Vector2Int(9, 0);
        ForestGenerator.FillRect(big, 55, newOrigin, 0, 0, 9, 40);
        for (int x = 0; x < 9; x++)
            for (int y = 0; y < 40; y++)
                Assert.AreEqual(ForestGenerator.Height(55, x + newOrigin.x, y + newOrigin.y), big.HeightAt(x, y));
        // E a borda antiga casa com a nova: a célula global vizinha tem a mesma altura que o gerador daria.
        Assert.AreEqual(ForestGenerator.Height(55, origin.x, origin.y + 5), ForestGenerator.Height(55, newOrigin.x + 9, newOrigin.y + 5));
    }

    [Test]
    public void SeedFor_IsStable()
    {
        Assert.AreEqual(ForestGenerator.SeedFor("ABC123"), ForestGenerator.SeedFor("ABC123"));
        Assert.AreNotEqual(ForestGenerator.SeedFor("ABC123"), ForestGenerator.SeedFor("ABC124"));
    }
}
