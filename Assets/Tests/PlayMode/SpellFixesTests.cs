using System.Collections;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>Correções das magias Esquiva perfeita (Física+Água) e Teleguiado (Física+Ar), 2026-12-05.</summary>
public class SpellFixesTests
{
    private Battlefield _b;
    [UnitySetUp] public IEnumerator SetUp() { LogAssert.ignoreFailingMessages = true; _b = new Battlefield(); yield return _b.Build(); }
    [TearDown] public void TearDown() { Battlefield.Clean(); }

    [UnityTest]
    public IEnumerator Correnteza_AddsDodgeTiles_OnlyWhilePerfectDodgeLasts()
    {
        var u = _b.Add("Ágil", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
        int baseTiles = RoundManager.DodgeMoveTiles(u);
        u.perfectRounds = 4; u.flowDodgeBonus = 2;
        Assert.AreEqual(baseTiles + 2 * 3, RoundManager.DodgeMoveTiles(u), "Correnteza soma 1 tile (×3) por nível");
        u.perfectRounds = 0;
        Assert.AreEqual(baseTiles, RoundManager.DodgeMoveTiles(u), "sem Esquiva perfeita ativa não soma");
        yield return null;
    }

    [UnityTest]
    public IEnumerator SpendCurve_WithoutEco_ClearsFlag_WithEco_KeepsCharge()
    {
        var u = _b.Add("Arqueiro", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
        u.curveReady = true; u.curveCharges = 1;
        u.SpendCurve();
        Assert.IsTrue(u.curveReady, "Eco: ainda sobra uma carga");
        u.SpendCurve();
        Assert.IsFalse(u.curveReady);
        yield return null;
    }

    [UnityTest]
    public IEnumerator Rampart_RaisesLineOfBlocks_BlocksShots_AndBreaks()
    {
        SpellResolver.WallBlocks.Clear();
        var mage = _b.Add("Maga", Team.Player, new Vector2Int(10, 10), "ArcaneStaff", 0, intel: 8);
        var field = new SpellField();
        var p1 = new Vector2Int(22, 10); var p2 = new Vector2Int(25, 10);   // corpo médio ocupa 10..18; vão de 3
        int h0 = _b.Grid.GetHeight(p1.x, p1.y);
        var ps = new PlannedSpell { SpellId = "Rampart", TargetTile = p1, Pieces = new System.Collections.Generic.List<Vector2Int> { p1, p2 } };
        SpellResolver.Resolve(mage, ps, _b.Units, _b.Grid, field);
        Assert.AreEqual(2, SpellResolver.WallBlocks.Count, "dois blocos 3×3 em linha");
        Assert.AreEqual(h0 + SpellResolver.WallHeight(mage), _b.Grid.GetHeight(p1.x + 1, p1.y + 1), "o bloco subiu");
        Assert.IsNotNull(field.BarrierOnLine(new Vector2Int(14, 11), new Vector2Int(30, 11)), "a parede bloqueia tiros");

        // Quebra: dano em células do bloco até desmoronar devolve o terreno.
        var cells = new System.Collections.Generic.HashSet<Vector2Int>(SpellResolver.CellsOfPieces(new System.Collections.Generic.List<Vector2Int> { p1 }));
        SpellResolver.DamageWallsInCells(field, cells, 9999, mage);
        Assert.AreEqual(1, SpellResolver.WallBlocks.Count, "um bloco desmoronou");
        Assert.AreEqual(h0, _b.Grid.GetHeight(p1.x + 1, p1.y + 1), "terreno devolvido");
        SpellResolver.WallBlocks.Clear();
        yield return null;
    }

    [UnityTest]
    public IEnumerator Rampart_PushesAndHurtsUnitOnTop()
    {
        SpellResolver.WallBlocks.Clear();
        var mage = _b.Add("Maga", Team.Player, new Vector2Int(10, 10), "ArcaneStaff", 0, intel: 8);
        var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(22, 10), "IronSword", 1);
        int hp = foe.currentHP;
        var p1 = new Vector2Int(22, 10);
        var ps = new PlannedSpell { SpellId = "Rampart", TargetTile = p1, Pieces = new System.Collections.Generic.List<Vector2Int> { p1 } };
        SpellResolver.Resolve(mage, ps, _b.Units, _b.Grid, new SpellField());
        Assert.Less(foe.currentHP, hp, "dano de pedra");
        var cells = new System.Collections.Generic.HashSet<Vector2Int>(SpellResolver.CellsOfPieces(new System.Collections.Generic.List<Vector2Int> { p1 }));
        bool overlap = false;
        for (int dx = 0; dx < foe.stats.Footprint; dx++) for (int dy = 0; dy < foe.stats.Footprint; dy++)
            if (cells.Contains(new Vector2Int(foe.anchor.x + dx, foe.anchor.y + dy))) overlap = true;
        Assert.IsFalse(overlap, "foi empurrado para fora da parede");
        SpellResolver.WallBlocks.Clear();
        yield return null;
    }

    [UnityTest]
    public IEnumerator Rampart_Power_StrengthensWall()
    {
        SpellResolver.WallBlocks.Clear();
        var mage = _b.Add("Maga", Team.Player, new Vector2Int(10, 10), "ArcaneStaff", 0, intel: 8);
        var p1 = new Vector2Int(22, 10);
        int boosts = SpellBoosts.WithLevel(0, SpellBoost.Power, 2);
        var ps = new PlannedSpell { SpellId = "Rampart", Boosts = boosts, TargetTile = p1, Pieces = new System.Collections.Generic.List<Vector2Int> { p1 } };
        Assert.AreEqual(2, SpellResolver.WallPower(ps.Def), "Potência chega na definição");
        var field = new SpellField();
        SpellResolver.Resolve(mage, ps, _b.Units, _b.Grid, field);
        Assert.AreEqual(SpellResolver.WallHp(mage, 2), SpellResolver.WallBlocks[0].hp);
        Assert.Greater(SpellResolver.WallHp(mage, 2), SpellResolver.WallHp(mage, 0));
        Assert.Greater(SpellResolver.WallHeight(mage, 2), SpellResolver.WallHeight(mage, 0));
        Assert.Greater(SpellResolver.WallPieces(mage, 2), SpellResolver.WallPieces(mage, 0));
        Assert.GreaterOrEqual(SpellResolver.WallHeight(mage), 5, "altura mínima lê como parede");
        SpellResolver.WallBlocks.Clear();
        yield return null;
    }

    [UnityTest]
    public IEnumerator Attack_OnUnitOutOfRange_BecomesFreeStrikeAtMaxReach_NoBonus()
    {
        var a = _b.Add("Atacante", Team.Player, new Vector2Int(10, 10), "IronSword", 0);
        var far = _b.Add("Longe", Team.Enemy, new Vector2Int(40, 10), "IronSword", 1);
        var atk = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = far };
        var r = AttackResolver.ClampIfOutOfRange(a, atk);
        Assert.IsTrue(r.Clamped);
        Assert.AreEqual(AttackMode.Tile, r.Mode);
        Assert.LessOrEqual(GridManager.FootprintGap(a.anchor, a.stats.Footprint, r.TargetTile, 1), a.EffectiveAttackRange, "cai dentro do alcance");
        Assert.Greater(r.TargetTile.x, a.anchor.x, "na direção do alvo");
        far.transform.position = far.transform.position;   // alvo parado
        var near = _b.Add("Perto", Team.Enemy, new Vector2Int(a.anchor.x + a.stats.Footprint, 10), "IronSword", 1);
        Assert.IsFalse(AttackResolver.ClampIfOutOfRange(a, new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = near }).Clamped, "no alcance: ataque normal");
        yield return null;
    }
}
