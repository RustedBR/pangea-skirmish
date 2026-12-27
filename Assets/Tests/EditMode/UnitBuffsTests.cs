// UnitBuffsTests.cs — efeitos nos cartões das unidades (2026-12-25): o que está ativo e quanto resta.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class UnitBuffsTests
{
    private Unit _u; private readonly List<UnitBuff> _list = new List<UnitBuff>();
    [SetUp] public void SetUp() { TestKit.LoadTuning(); _u = TestKit.Unit("u", new Vector2Int(5, 5), 4); _u.currentMana = _u.stats.MaxMana; }
    [TearDown] public void TearDown() { if (_u != null) Object.DestroyImmediate(_u.gameObject); }
    private UnitBuff Get(string name) { UnitBuffs.Collect(_u, _list); return _list.First(b => b.Name == name); }
    private bool Has(string name) { UnitBuffs.Collect(_u, _list); return _list.Any(b => b.Name == name); }

    [Test]
    public void Fury_WithEcho_CountsDown_AsItIsSpent()
    {
        _u.furyReady = 1f; _u.furyCharges = 2;
        Assert.AreEqual("×3", Get("Fúria").Short); StringAssert.StartsWith("3 golpes · +", Get("Fúria").Full);
        _u.SpendFury(); Assert.AreEqual("×2", Get("Fúria").Short); _u.SpendFury(); StringAssert.StartsWith("1 golpe ·", Get("Fúria").Full);
        _u.SpendFury(); Assert.IsFalse(Has("Fúria"), "gastou tudo: some do cartão");
    }

    [Test]
    public void Homing_AndShields_ShowWhatIsLeft()
    {
        _u.curveReady = true; Assert.AreEqual("×1", Get("Teleguiado").Short); _u.curveCharges = 1; Assert.AreEqual("2 tiros", Get("Teleguiado").Full);
        _u.stoneSkinRounds = 2; Assert.AreEqual("2r", Get("Escudo físico").Short); Assert.AreEqual("2 rounds", Get("Escudo físico").Full); _u.burningTicks = 4; Assert.AreEqual("4a", Get("Queimando").Short);
        _u.perfectDodges = 2; _u.perfectRounds = 1; Assert.AreEqual("×2 · 1r", Get("Esquiva perfeita").Short); Assert.AreEqual("2 esquivas · 1 round", Get("Esquiva perfeita").Full);
        UnitBuffs.Collect(_u, _list); Assert.AreEqual("Teleguiado", _list[0].Name, "preparos guardados vêm primeiro");
    }

    [Test]
    public void Shield_LastsRounds_HoweverManyActionsARoundHas()
    {
        var all = new List<Unit> { _u }; var field = new SpellField();
        SpellResolver.Resolve(_u, new PlannedSpell { SpellId = "StoneSkin", TargetTile = _u.anchor }, all, null, field);
        int barrier = _u.physBarrier; Assert.Greater(barrier, 0); Assert.AreEqual(2, _u.stoneSkinRounds);
        for (int i = 0; i < 12; i++) SpellResolver.TickEffects(all, field);   // round em cascata: muito mais de 4 ações
        Assert.AreEqual(barrier, _u.physBarrier, "ação não gasta o escudo");
        _u.EndRoundBuffs(); Assert.AreEqual(2, _u.stoneSkinRounds, "o round em que foi lançado não conta");
        _u.EndRoundBuffs(); Assert.AreEqual(1, _u.stoneSkinRounds); Assert.AreEqual(barrier, _u.physBarrier);
        _u.EndRoundBuffs(); Assert.AreEqual(0, _u.stoneSkinRounds); Assert.AreEqual(0, _u.physBarrier, "acabou: a barreira some");
    }

    [TestCase("StoneSkin", 2)] [TestCase("MagicShield", 2)] [TestCase("Flow", 2)] [TestCase("ArcaneSight", 1)]
    public void DurationIncrement_AddsOneRoundPerLevel(string id, int basic)
    {
        var all = new List<Unit> { _u };
        for (int level = 0; level <= 3; level++)
        {
            _u.stoneSkinRounds = _u.magicShieldRounds = _u.perfectRounds = _u.foresightRounds = 0; _u.freshBuffs = Unit.RoundBuff.None;
            SpellResolver.Resolve(_u, new PlannedSpell { SpellId = id, TargetTile = _u.anchor, Boosts = SpellBoosts.WithLevel(0, SpellBoost.Effect, level) }, all, null, new SpellField());
            int Left() => _u.stoneSkinRounds + _u.magicShieldRounds + _u.perfectRounds + _u.foresightRounds;
            Assert.AreEqual(basic + level, Left(), $"{id} com Duração {level}");
            _u.EndRoundBuffs(); for (int r = basic + level; r > 0; r--) { Assert.AreEqual(r, Left()); _u.EndRoundBuffs(); }
            Assert.AreEqual(0, Left());
        }
    }

    [Test]
    public void SharedShield_LastsTheSame_OnTheAlly()
    {
        var ally = TestKit.Unit("aliado", new Vector2Int(9, 5), 4); ally.team = _u.team;
        try
        {
            int boosts = SpellBoosts.WithLevel(SpellBoosts.WithLevel(0, SpellBoost.Share, 1), SpellBoost.Effect, 1);
            SpellResolver.Resolve(_u, new PlannedSpell { SpellId = "StoneSkin", TargetTile = _u.anchor, Boosts = boosts }, new List<Unit> { _u, ally }, null, new SpellField());
            Assert.AreEqual((3, 3), (_u.stoneSkinRounds, ally.stoneSkinRounds)); Assert.Greater(ally.physBarrier, 0);
            ally.EndRoundBuffs(); Assert.AreEqual(3, ally.stoneSkinRounds, "para o aliado o round do lançamento também não conta");
        }
        finally { Object.DestroyImmediate(ally.gameObject); }
    }

    [Test]
    public void TheAiSimulator_EndsBuffsLikeTheGame()
    {
        _u.stoneSkinRounds = 1; _u.physBarrier = 5; _u.thornsDamage = 1; _u.magicShieldRounds = 2; _u.magicBarrier = 4; _u.soakedRounds = 1; _u.hasteRounds = 1; _u.hasteStep = 6; _u.freshBuffs = Unit.RoundBuff.Soaked;
        var s = new SimUnit { StoneSkinRounds = 1, PhysBarrier = 5, Thorns = 1, MagicShieldRounds = 2, MagicBarrier = 4, SoakRounds = 1, HasteRounds = 1, HasteStep = 6, FreshBuffs = Unit.RoundBuff.Soaked };
        _u.EndRoundBuffs(); s.EndRoundBuffs();
        Assert.AreEqual((_u.stoneSkinRounds, _u.physBarrier, _u.thornsDamage, _u.magicShieldRounds, _u.magicBarrier, _u.soakedRounds), (s.StoneSkinRounds, s.PhysBarrier, s.Thorns, s.MagicShieldRounds, s.MagicBarrier, s.SoakRounds));
        Assert.AreEqual((0, 0), (_u.hasteRounds, _u.hasteStep)); Assert.AreEqual((0, 0), (s.HasteRounds, s.HasteStep));
        Assert.AreEqual((0, 0, 0, 1, 4, 1), (_u.stoneSkinRounds, _u.physBarrier, _u.thornsDamage, _u.magicShieldRounds, _u.magicBarrier, _u.soakedRounds));
    }

    [Test]
    public void EveryIcon_Exists()
    {
        _u.furyReady = 1f; _u.curveReady = true; _u.trueAimCrit = 1f; _u.perfectDodges = 1; _u.stoneSkinRounds = _u.magicShieldRounds = _u.flowRounds = _u.foresightRounds = _u.burningTicks = _u.soakedRounds = _u.hasteRounds = 2; _u.hasteStep = 3; _u.blockFlat = 3; _u.dodgeReactTiles = 1; _u.currentMana = 0;
        UnitBuffs.Collect(_u, _list); Assert.GreaterOrEqual(_list.Count, 13); StringAssert.Contains("+3 casas", _list.Find(b => b.Name == "Pressa").Extra);
        foreach (var b in _list) Assert.IsNotNull(Resources.Load<Texture2D>("UI/Icons/" + b.Icon), b.Name + ": " + b.Icon);
        Assert.AreEqual(1f, UnitBuffs.Pulse(5f)); Assert.Greater(UnitBuffs.Pulse(0.3f), 1.4f);
    }
}
