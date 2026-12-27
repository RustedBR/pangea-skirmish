using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using PangeaSkirmish;

/// <summary>Regras das paredes de terreno (2026-12-19): linha de visão das magias, Dash e terreno alto.</summary>
public class WallRulesTests
{
    private GridManager _grid;

    /// <summary>Plano na altura 3, parede (13) na coluna 20–22 e uma mesa (9) em x ≥ 34.</summary>
    [SetUp]
    public void Build()
    {
        var map = MapData.CreateEmpty(48, 40);
        for (int x = 0; x < 48; x++)
            for (int y = 0; y < 40; y++)
                map.heights[map.Flat(x, y)] = x >= 20 && x <= 22 ? 13 : x >= 34 ? 9 : 3;
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = 48; _grid.height = 40; _grid.Build();
    }

    [TearDown]
    public void Clean()
    {
        var rig = GameObject.Find("GridRig");
        foreach (var u in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None)) Object.DestroyImmediate(u.gameObject);
        Object.DestroyImmediate(_grid.gameObject);
        if (rig != null) Object.DestroyImmediate(rig);
    }

    private Unit Place(string name, Vector2Int at, Team team, string weapon = "")
    {
        var u = TestKit.Unit(name, at, 4);
        u.team = team;
        u.weaponId = weapon;   // a arma entra nos stats no Init
        u.Init(_grid, at, Color.white, "");
        return u;
    }

    [Test]
    public void BodyOverCliffEdge_IsNotAValidSpot_RampIs()
    {
        Assert.IsFalse(_grid.IsAnchorInBounds(new Vector2Int(18, 10), 4), "metade no plano, metade na parede");
        Assert.IsFalse(_grid.IsAnchorInBounds(new Vector2Int(32, 10), 4), "borda da mesa");
        Assert.IsTrue(_grid.IsAnchorInBounds(new Vector2Int(5, 10), 4), "plano");
        Assert.IsTrue(_grid.IsAnchorInBounds(new Vector2Int(20, 10), 3), "em cima da parede (topo andável)");
    }

    [Test]
    public void HighGround_CountsLevelSteps()
    {
        Assert.AreEqual(2, HighGround.Levels(_grid, new Vector2Int(36, 10), 4, new Vector2Int(10, 10)), "mesa (9) sobre plano (3) = 2 patamares");
        Assert.AreEqual(-2, HighGround.Levels(_grid, new Vector2Int(5, 10), 4, new Vector2Int(36, 10)), "de baixo para cima perde os mesmos 2");
    }

    [Test]
    public void AiTerrain_MatchesGameHighGroundAndHeights()
    {
        var t = new SimTerrain(_grid);
        foreach (var from in new[] { new Vector2Int(36, 10), new Vector2Int(5, 10), new Vector2Int(18, 10), new Vector2Int(31, 4) })
            foreach (var to in new[] { new Vector2Int(10, 10), new Vector2Int(36, 30), new Vector2Int(21, 5) })
            {
                Assert.AreEqual(HighGround.Levels(_grid, from, 4, to), t.HighLevels(from, 4, to), $"{from}→{to}"); Assert.AreEqual(HighGround.AimLevels(_grid, from, 4, to), t.AimLevels(from, 4, to), $"mira {from}→{to}");
                Assert.AreEqual(HighGround.Levels(_grid, from, 4, to, 4), t.HighLevels(from, 4, to, 4), $"corpo {from}→{to}"); Assert.AreEqual(HighGround.TopLevels(_grid, from, 4, to), t.TopLevels(from, 4, to), $"alto {from}→{to}");
            }
        foreach (var a in new[] { new Vector2Int(18, 3), new Vector2Int(32, 8), new Vector2Int(5, 5) })
            Assert.AreEqual(_grid.AvgHeight(a, 4), t.AvgHeight(a, 4), $"altura média em {a}");
    }

    [Test]
    public void RangedUnit_GetsRangeFromAbove_MeleeLosesItBothWays()
    {
        Vector2Int high = new Vector2Int(36, 10), low = new Vector2Int(10, 10);
        var archer = Place("Arqueira", high, Team.Enemy, "LongBow"); int bow = archer.EffectiveAttackRange;
        Assert.IsTrue(archer.IsRanged); Assert.AreEqual(bow + 2, archer.RangeTo(high, low, 4), "2 patamares acima"); Assert.AreEqual(bow - 2, archer.RangeTo(low, high, 4), "2 patamares abaixo");
        var brute = Place("Fera", new Vector2Int(40, 20), Team.Enemy, "IronSword");
        Assert.IsFalse(brute.IsRanged, "pelo tipo da arma, não pelo número"); Assert.AreEqual(7, brute.EffectiveAttackRange, "espada de um corpo 4×4");
        Assert.AreEqual(3, brute.RangeTo(high, low, 4), "de cima"); Assert.AreEqual(3, brute.RangeTo(low, high, 4), "de baixo"); Assert.AreEqual(7, brute.RangeTo(low, new Vector2Int(4, 10), 4), "no mesmo patamar nada muda");
    }

    [Test]
    public void Spell_ThroughWall_IsHeldByTheWall()
    {
        var caster = Place("Mago", new Vector2Int(10, 10), Team.Player);
        var target = Place("Alvo", new Vector2Int(26, 10), Team.Enemy);
        int hp = target.currentHP;
        var all = new List<Unit> { caster, target };
        var ps = new PlannedSpell { SpellId = "Ember", TargetUnit = target, TargetTile = target.anchor };
        var log = SpellResolver.Resolve(caster, ps, all, _grid, null);
        Assert.AreEqual(hp, target.currentHP, "a parede segurou a magia");
        Assert.IsTrue(string.Join("\n", log).Contains("parede"), string.Join("\n", log));
    }

    [Test]
    public void Dash_StopsAtTheFootOfTheWall()
    {
        var hero = Place("Herói", new Vector2Int(8, 10), Team.Player);
        var all = new List<Unit> { hero };
        var ps = new PlannedSpell { SpellId = "Leap", TargetTile = new Vector2Int(30, 10) };
        SpellResolver.Resolve(hero, ps, all, _grid, null);
        var dest = hero.anchor;   // DashTo troca a âncora no destino final
        Assert.Greater(dest.x, 8, "o Dash andou");
        Assert.LessOrEqual(dest.x + 4, 20, $"o corpo para antes da parede (destino {dest})");
    }
}
