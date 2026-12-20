using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>
/// Redesenho do planejamento, etapa 1: GridManager.GetReachableAnchorDistances (método novo, cópia da BFS)
/// dá o MESMO conjunto que GetReachableAnchors (intacto: resolução e IA no lockstep dependem dele).
/// </summary>
public class ReachSearchTests
{
    private GridManager _grid;
    private bool _flag;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        _flag = Tuning.Get().squeezeEnabled; Tuning.Get().squeezeEnabled = false;   // estes testes comparam a BFS estrita
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.width = 40; _grid.height = 40;
        _grid.Build();
    }

    [TearDown]
    public void TearDown()
    {
        Tuning.Get().squeezeEnabled = _flag;
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
    }

    private void AssertSameSet(Vector2Int from, int budget, int fp, List<Unit> blockers = null, string ctx = "")
    {
        var old = _grid.GetReachableAnchors(from, budget, fp, blockers);
        var dist = _grid.GetReachableAnchorDistances(from, budget, fp, blockers);
        CollectionAssert.AreEquivalent(old, dist.Keys, $"{ctx}: conjunto diferente (from {from}, budget {budget}, fp {fp})");
        foreach (var kv in dist)
        {
            Assert.LessOrEqual(kv.Value, budget, $"{ctx}: {kv.Key} além do orçamento");
            Assert.GreaterOrEqual(kv.Value, ReachSearch.Chebyshev(from, kv.Key), $"{ctx}: {kv.Key} mais perto que Chebyshev");
        }
    }

    [Test]
    public void Distances_SameSetAsGetReachableAnchors_OpenField()
    {
        foreach (int fp in new[] { 1, 3, 4, 6 })
            foreach (int budget in new[] { 0, 1, 5, 8 })
                AssertSameSet(new Vector2Int(15, 15), budget, fp, null, "campo aberto");
    }

    [Test]
    public void Distances_SameSetAsGetReachableAnchors_MapBorder()
    {
        foreach (int fp in new[] { 1, 4 })
        {
            AssertSameSet(new Vector2Int(0, 0), 8, fp, null, "canto");
            AssertSameSet(new Vector2Int(2, 20), 8, fp, null, "borda esquerda");
            AssertSameSet(new Vector2Int(40 - fp, 40 - fp), 8, fp, null, "canto oposto");
        }
    }

    [Test]
    public void Distances_SameSetAsGetReachableAnchors_WallsAndSteps()
    {
        // Parede: coluna x=20 sem chão (não caminhável) de y=0 a y=24.
        for (int y = 0; y <= 24; y++) _grid.Collision.SetWalkable(20, y, false);
        // Platô: degrau de 4 (> maxStepClimb) em x 8..12, y 26..32.
        for (int x = 8; x <= 12; x++)
            for (int y = 26; y <= 32; y++) _grid.Collision.SetZLevel(x, y, 4);

        foreach (int fp in new[] { 1, 4 })
        {
            AssertSameSet(new Vector2Int(16, 10), 8, fp, null, "perto da parede");
            AssertSameSet(new Vector2Int(10, 20), 8, fp, null, "perto do platô");
            AssertSameSet(new Vector2Int(9, 28), 6, fp, null, "em cima do platô");
        }

        // O degrau realmente corta: um anchor no platô não é alcançável de baixo (fp 1).
        var below = _grid.GetReachableAnchorDistances(new Vector2Int(10, 20), 8, 1);
        Assert.IsFalse(below.ContainsKey(new Vector2Int(10, 27)), "subiu um degrau de 4");
        Assert.IsTrue(below.ContainsKey(new Vector2Int(10, 25)), "o chão antes do degrau ficou de fora");
    }

    [Test]
    public void Distances_SameSetAsGetReachableAnchors_WithBlockers_BothOverlapModes()
    {
        var other = TestKit.Unit("B", new Vector2Int(18, 15), 4);
        var tuning = Tuning.Get();
        bool prev = tuning.unitsOverlapInAction;
        try
        {
            var blockers = new List<Unit> { other };
            tuning.unitsOverlapInAction = true;
            AssertSameSet(new Vector2Int(12, 15), 8, 4, blockers, "sobreposição ligada");
            tuning.unitsOverlapInAction = false;
            AssertSameSet(new Vector2Int(12, 15), 8, 4, blockers, "sobreposição desligada");
            Assert.IsFalse(_grid.GetReachableAnchorDistances(new Vector2Int(12, 15), 8, 4, blockers).ContainsKey(new Vector2Int(18, 15)),
                           "desligada: terminar em cima da unidade não vale");
        }
        finally
        {
            tuning.unitsOverlapInAction = prev;
            Object.DestroyImmediate(other.gameObject);
        }
    }

    [Test]
    public void Distances_IncludeFromWithZero()
    {
        var d = _grid.GetReachableAnchorDistances(new Vector2Int(15, 15), 8, 4);
        Assert.AreEqual(0, d[new Vector2Int(15, 15)]);
    }

    [Test]
    public void Distances_OpenField_AreChebyshev()
    {
        var from = new Vector2Int(0, 0);
        var d = ReachSearch.Distances(from, 6, a => true, (a, b) => true);
        Assert.AreEqual(13 * 13, d.Count);
        foreach (var kv in d) Assert.AreEqual(ReachSearch.Chebyshev(from, kv.Key), kv.Value, kv.Key.ToString());
    }

    [Test]
    public void Distances_Wall_IncreasesDistance()
    {
        // Parede em x=3 de y=-20 a y=5: de (0,0) até (6,0) é preciso contornar por y=6 (6 + 6 passos).
        bool InBounds(Vector2Int a) => !(a.x == 3 && a.y >= -20 && a.y <= 5);
        var d = ReachSearch.Distances(Vector2Int.zero, 20, InBounds, (a, b) => true);
        Assert.AreEqual(12, d[new Vector2Int(6, 0)]);
        Assert.IsFalse(d.ContainsKey(new Vector2Int(3, 0)), "célula da parede");
        Assert.IsFalse(ReachSearch.Distances(Vector2Int.zero, 11, InBounds, (a, b) => true).ContainsKey(new Vector2Int(6, 0)),
                       "com 11 passos não dá a volta");
    }

    [Test]
    public void Distances_Step_BlocksCrossing()
    {
        // Degrau entre x=2 e x=3 (canStep falso nos dois sentidos), aberto só em y=4.
        bool CanStep(Vector2Int a, Vector2Int b) => (a.x <= 2) == (b.x <= 2) || (a.y == 4 && b.y == 4);
        var d = ReachSearch.Distances(Vector2Int.zero, 10, a => true, CanStep);
        Assert.AreEqual(4, d[new Vector2Int(2, 4)]);
        Assert.AreEqual(5, d[new Vector2Int(3, 4)], "cruza só pela passagem em y=4");
        Assert.AreEqual(9, d[new Vector2Int(4, 0)], "volta descendo do outro lado (5 + 4)");
    }
}
