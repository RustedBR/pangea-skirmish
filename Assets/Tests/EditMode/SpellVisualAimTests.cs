using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>O desenho da magia vai para onde a regra resolve (2026-12-22: a chama aparecia em quem já tinha fugido).</summary>
public class SpellVisualAimTests
{
    private readonly List<Unit> _made = new List<Unit>();

    [SetUp] public void SetUp() => TestKit.LoadTuning();

    [TearDown]
    public void TearDown()
    {
        foreach (var u in _made) if (u != null) Object.DestroyImmediate(u.gameObject);
        _made.Clear();
    }

    private Unit Make(string name, Vector2Int at, Team team)
    {
        var u = TestKit.Unit(name, at); u.team = team; _made.Add(u);
        return u;
    }

    [TestCase("Ember")]
    [TestCase("ArcaneFlame")]
    public void LockedTarget_FollowedInReach_ButNotAfterEscaping(string spell)
    {
        var bear = Make("Urso", new Vector2Int(23, 35), Team.Enemy);
        var hero = Make("Herói", new Vector2Int(23, 30), Team.Player);
        var all = new List<Unit> { bear, hero };
        var ps = new PlannedSpell { SpellId = spell, TargetUnit = hero, TargetTile = hero.anchor };

        Assert.AreEqual((hero.anchor, hero.stats.Footprint), SpellResolver.VisualAim(bear, ps), "ao alcance segue o alvo");
        CollectionAssert.Contains(SpellResolver.DamageTargets(bear, ps, all), hero);

        hero.anchor = new Vector2Int(40, 86);   // fugiu, como na partida do Marcus
        var (at, fp) = SpellResolver.VisualAim(bear, ps);
        int reach = SpellResolver.Reach(bear, ps.Def);
        Assert.AreEqual(SpellResolver.AimCenter(bear, ps), at, "mesmo ponto da regra");
        Assert.LessOrEqual(GridManager.FootprintGap(bear.anchor, bear.stats.Footprint, at, fp), reach, "a magia não passa do alcance");
        Assert.IsFalse(GridManager.FootprintsOverlap(at, fp, hero.anchor, hero.stats.Footprint), "não cai em cima de quem fugiu");
        CollectionAssert.DoesNotContain(SpellResolver.DamageTargets(bear, ps, all), hero);
    }
}
