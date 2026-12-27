using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Mira das magias no padrão de Andar e Atacar (2026-12-26): células, quem ela pega e a etiqueta.</summary>
public class PlanSpellTests
{
    [SetUp] public void SetUp() => TestKit.LoadTuning();
    private static SpellDef S(string id) => SpellCatalog.Get(id);
    private static List<PlanBody> Field(int foeX, int allyX = 40) => new List<PlanBody> { new PlanBody(new Vector2Int(0, 0), 4, "Eu", false), new PlanBody(new Vector2Int(foeX, 0), 4, "Fera", true), new PlanBody(new Vector2Int(allyX, 0), 4, "Ana", false) };

    [Test]
    public void SingleTarget_CoversTheWholeBody_AndSaysTheEffect()
    {
        var p = PlanPreview.Spell(S("Ember"), Vector2Int.zero, 4, 8, new Vector2Int(8, 0), 1, Field(8), 0);
        Assert.IsTrue(p.Good); Assert.AreEqual(16, p.Cells.Count); Assert.AreEqual(1, p.Hits.Count); Assert.AreEqual("Pega Fera e deixa queimando", p.Label);
    }

    [Test]
    public void Area_IsTheRealSquare_AndCountsTheTiles()
    {
        var s = S("Explosion"); int side = 2 * SpellResolver.AreaRadius(s) + 1; var p = PlanPreview.Spell(s, Vector2Int.zero, 4, 8, new Vector2Int(8, 0), 1, Field(8), 0);
        Assert.AreEqual(side * side, p.Cells.Count); Assert.AreEqual(side * side, p.Hits[0].Tiles); Assert.AreEqual($"Pega Fera: {side * side} tiles da área e empurra", p.Label);
        var big = PlanPreview.Spell(SpellBoosts.Apply(s, SpellBoosts.WithLevel(0, SpellBoost.Area, 2)), Vector2Int.zero, 4, 8, new Vector2Int(8, 0), 1, Field(8), 0);
        Assert.AreEqual((side + 4) * (side + 4), big.Cells.Count, "o incremento Área aparece na mira");
    }

    [Test]
    public void OutOfReach_StopsAtTheNearestPoint_WithAWarning()
    {
        var p = PlanPreview.Spell(S("Ember"), Vector2Int.zero, 4, 8, new Vector2Int(20, 0), 1, Field(20), 0);
        Assert.IsFalse(p.Good); Assert.Greater(p.GapShort, 0); StringAssert.StartsWith($"Fora do alcance (faltam {p.GapShort})", p.Label);
        Assert.LessOrEqual(GridManager.FootprintGap(Vector2Int.zero, 4, p.Aim, 1), 8);
    }

    [Test]
    public void EmptyGround_AndAWallInTheWay_Warn_ButAZoneIsFine()
    {
        var empty = PlanPreview.Spell(S("Ember"), Vector2Int.zero, 4, 8, new Vector2Int(0, 6), -1, Field(30), 0); Assert.IsFalse(empty.Good); Assert.AreEqual("Magia no vazio: não pega ninguém", empty.Label);
        var held = PlanPreview.Spell(S("Ember"), Vector2Int.zero, 4, 8, new Vector2Int(8, 0), 1, Field(8), 0, true); Assert.IsFalse(held.Good); Assert.AreEqual("Parede no caminho: a magia para ali", held.Label);
        var steam = PlanPreview.Spell(S("Steam"), Vector2Int.zero, 4, 8, new Vector2Int(0, 6), -1, Field(30), 0); Assert.IsTrue(steam.Good); StringAssert.StartsWith("Vapor em 3×3 por", steam.Label);
    }

    [Test]
    public void Lava_WarnsAboutYourOwnTeam_AndHealOnlyCountsIt()
    {
        var lava = PlanPreview.Spell(S("Magma"), Vector2Int.zero, 4, 8, new Vector2Int(8, 0), 2, Field(30, 8), 0); Assert.IsFalse(lava.Good); StringAssert.Contains("também fere Ana, do seu time", lava.Label);
        var heal = PlanPreview.Spell(S("Balm"), Vector2Int.zero, 4, 8, new Vector2Int(8, 0), 2, Field(30, 8), 0); Assert.IsTrue(heal.Good); Assert.AreEqual("Cura Ana", heal.Label);
        var foe = PlanPreview.Spell(S("Balm"), Vector2Int.zero, 4, 8, new Vector2Int(8, 0), 1, Field(8), 0); Assert.IsFalse(foe.Good); Assert.AreEqual("Não cura ninguém: só o seu time na área", foe.Label);
    }

    [Test]
    public void ClampAim_IsTheSameForTheRuleAndThePreview([Values(3, 9, 17)] int x, [Values(0, 5)] int y)
    {
        var u = TestKit.Unit("P", footprint: 4); u.anchor = Vector2Int.zero; var s = S("Ember"); var c = new Vector2Int(x, y);
        Assert.AreEqual(SpellResolver.ClampToReach(u, s, c), SpellResolver.ClampAim(u.anchor, 4, HighGround.Range(SpellResolver.Reach(u, s), true, HighGround.Levels(u, c)), c)); Object.DestroyImmediate(u.gameObject);
    }
}
