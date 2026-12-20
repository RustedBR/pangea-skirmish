using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>
/// Rotas de terreno (2026-12-20): a execução da andada e o simulador da IA usam a mesma BFS de
/// IsAnchorInBounds/CanStepBetween — desviam de props, respeitam degraus/rampas e Muralha.
/// </summary>
public class RouteTests
{
    private GridManager _grid;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
    }

    [TearDown]
    public void TearDown()
    {
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        _grid = null;
        var rig = GameObject.Find("GridRig");
        if (rig != null) Object.DestroyImmediate(rig);
    }

    private GridManager Build(MapData map)
    {
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map;
        _grid.width = map.width; _grid.height = map.height;
        _grid.Build();
        return _grid;
    }

    private static void AssertValidRoute(GridManager grid, Vector2Int from, Vector2Int to,
                                         IList<Vector2Int> route, int fp)
    {
        Assert.IsNotNull(route);
        Assert.Greater(route.Count, 0, "rota vazia");
        Assert.AreEqual(to, route[route.Count - 1], "não termina no destino");
        var prev = from;
        foreach (var c in route)
        {
            Assert.IsTrue(grid.IsAnchorInBounds(c, fp), $"corpo fora do mapa/pisando em obstáculo em {c}");
            Assert.IsTrue(grid.CanStepBetween(prev, c), $"passo inválido {prev}→{c}");
            prev = c;
        }
    }

    [Test]
    public void GridRoute_DetoursAroundProp_AndTerrainAiMatchesGame()
    {
        var map = MapData.CreateEmpty(32, 24);
        map.props.Add(new PropPlacement("GiantTree", 12, 10));   // 4×4: 12..15 × 10..13
        var grid = Build(map);
        var from = new Vector2Int(6, 11); var to = new Vector2Int(20, 11);
        var route = grid.GetRoute(from, to, 1, 30);
        AssertValidRoute(grid, from, to, route, 1);
        bool outside = false;
        foreach (var c in route) if (c.y < 10 || c.y > 13) outside = true;
        Assert.IsTrue(outside, "passou por fora do retângulo da árvore em vez da linha reta");
        foreach (var c in route)
            Assert.IsFalse(grid.IsPropBlocked(c.x, c.y), $"rota dentro do prop em {c}");
        Assert.IsNull(grid.GetRoute(from, to, 1, 12), "orçamento menor que o desvio não alcança");

        var terrain = new SimTerrain(grid);
        var aiRoute = terrain.Route(from, to, 1, 30, null);
        AssertValidRoute(grid, from, to, aiRoute, 1);
        CollectionAssert.AreEqual(route, aiRoute, "IA e jogo usam o mesmo caminho");

        // Corpo 4×4 também contorna: a âncora não pode pisar no retângulo da árvore.
        var from4 = new Vector2Int(4, 8); var to4 = new Vector2Int(22, 8);
        var route4 = grid.GetRoute(from4, to4, 4, 50);
        AssertValidRoute(grid, from4, to4, route4, 4);
        foreach (var c in route4)
            Assert.IsFalse(GridManager.FootprintsOverlap(c, 4, new Vector2Int(12, 10), 4), $"corpo 4×4 sobre a árvore em {c}");
    }

    [Test]
    public void GridRoute_RespectsHeightStep_AndUsesTheGap()
    {
        var map = MapData.CreateEmpty(32, 24);
        // Parede de altura 3 na coluna 15..17, aberta só em y=3.
        for (int y = 0; y < 24; y++)
            for (int x = 15; x <= 17; x++)
                map.heights[map.Flat(x, y)] = y == 3 ? 0 : 3;
        var grid = Build(map);
        var from = new Vector2Int(10, 8); var to = new Vector2Int(22, 8);
        var route = grid.GetRoute(from, to, 1, 40);
        AssertValidRoute(grid, from, to, route, 1);
        bool throughGap = false;
        foreach (var c in route) if (c.y == 3 && c.x >= 15 && c.x <= 17) throughGap = true;
        Assert.IsTrue(throughGap, "só passa pela abertura em y=3, descendo do patamar");

        // Fechar a abertura: o degrau de 3 vira parede em toda a coluna.
        for (int x = 15; x <= 17; x++) grid.Collision.SetZLevel(x, 3, 3);
        Assert.IsNull(grid.GetRoute(from, to, 1, 40), "sem a abertura o bloco de altura 3 é intransponível");
    }

    [Test]
    public void SimTerrainRoute_AvoidsMuralha_InvalidatesCache_AndBlocksWhenClosed()
    {
        var map = MapData.CreateEmpty(32, 24);
        var grid = Build(map);
        var terrain = new SimTerrain(grid);
        var field = new SimField();
        var from = new Vector2Int(8, 10); var to = new Vector2Int(18, 10);

        field.Add(new SimZone { Kind = SpellEffect.Barrier, X0 = 12, Y0 = 4, X1 = 14, Y1 = 18 });
        var detour = terrain.Route(from, to, 1, 40, field);
        AssertValidRoute(grid, from, to, new List<Vector2Int>(detour), 1);
        Assert.Greater(detour.Length, ReachSearch.Chebyshev(from, to), "desviou da Muralha");
        foreach (var c in detour)
            Assert.IsFalse(c.x >= 12 && c.x <= 14 && c.y >= 4 && c.y <= 18, $"rota dentro da Muralha em {c}");

        // A geometria mudou: a chave do cache muda e a coluna fica fechada de ponta a ponta.
        field.Add(new SimZone { Kind = SpellEffect.Barrier, X0 = 12, Y0 = 0, X1 = 14, Y1 = 3 });
        field.Add(new SimZone { Kind = SpellEffect.Barrier, X0 = 12, Y0 = 19, X1 = 14, Y1 = 23 });
        Assert.IsNull(terrain.Route(from, to, 1, 40, field), "coluna fechada pela Muralha");

        // Sem Muralha, a rota volta a ser a reta.
        var plain = terrain.Route(from, to, 1, 40, null);
        Assert.AreEqual(ReachSearch.Chebyshev(from, to), plain.Length);
    }
}
