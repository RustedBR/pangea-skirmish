// FriendsPlaytestFixTests.cs — os três problemas do teste com amigos na versão web (2026-12-30): o Magma não feria ao cair, os empurrões
// (fora a Rajada) não batiam em nada, e as feras usavam o Hit Again do Teleguiado numa mira que não pegava ninguém.

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class FriendsPlaytestFixTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field;
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); SpellResolver.NoDodge = false; SpellResolver.DeferPushes = false; SpellResolver.WallBlocks.Clear(); SpellResolver.PendingPushes.Clear(); SpellResolver.NextWallId = 0; _field = new SpellField(); SpellField.Current = _field; }
    [TearDown]
    public void TearDown()
    {
        SpellResolver.DeferPushes = false; SpellResolver.WallBlocks.Clear(); SpellResolver.PendingPushes.Clear(); AttackResolver.PendingAutoDodges.Clear(); UnitRegistry.Clear(); SpellField.Current = null;
        foreach (var z in _field.Zones) foreach (var g in z.Visuals) if (g != null) Object.DestroyImmediate(g);
        foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject); _grid = null; var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    private const int W = 56, H = 48;
    private void Map(System.Action<MapData> more = null)
    {
        var map = MapData.CreateEmpty(W, H); for (int i = 0; i < map.heights.Length; i++) map.heights[i] = 3; more?.Invoke(map);
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = W; _grid.height = H; _grid.Build();
    }
    /// <summary>Muita vida e muita defesa mágica: o que ele perde é só a batida ou a lava.</summary>
    private Unit Put(string name, Vector2Int at, Team team, int intel = 9, int fp = 4)
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = "IronSword"; u.stats = new UnitStatBlock { STR = 6, VIT = 60, DEX = 6, AGI = 3, INT = intel, WIS = 60, Footprint = fp }.ToAttributeStats();
        u.Init(_grid, at, Color.white, ""); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u); u.currentHP = u.stats.MaxHP; return u;
    }
    private string Cast(Unit me, PlannedSpell ps) => string.Join("\n", SpellResolver.Resolve(me, ps, _units, _grid, _field));
    private static int Lost(Unit u) => u.stats.MaxHP - u.currentHP;
    private int Push(Unit victim, Unit from, int cells) => SpellResolver.PushAway(victim, from, cells, from, _units, _grid, _field);

    // ------------------------------------------------------------------ Magma

    [Test]
    public void Magma_HurtsWhoIsAlreadyUnder_TheMomentItLands_ButNotTheCaster()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(12, 20), Team.Enemy); int tick = SpellResolver.TickDamage(SpellCatalog.Get("Magma")); Assume.That(tick, Is.GreaterThan(0));
        string log = Cast(me, new PlannedSpell { SpellId = "Magma", TargetUnit = foe, TargetTile = foe.anchor });
        Assert.AreEqual(1, _field.Zones.Count, log); Assert.IsTrue(_field.Zones[0].Touches(foe), log); Assert.AreEqual(tick, Lost(foe), "ao cair, antes de qualquer tick: " + log); StringAssert.Contains("pego pela lava", log);
        SpellResolver.TickEffects(_units, _field); Assert.AreEqual(2 * tick, Lost(foe), "e a lava segue ferindo a cada ação");
        Cast(me, new PlannedSpell { SpellId = "Magma", TargetTile = me.anchor }); Assert.AreEqual(0, Lost(me), "não fere quem conjurou");
    }

    [Test]
    public void Magma_Landing_IsTheSameInTheSimulator()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(12, 20), Team.Enemy); var ps = new PlannedSpell { SpellId = "Magma", TargetTile = foe.anchor };
        var s = SimState.Capture(_units, _grid, 1, 1); var run = SimExecutor.Start(s, null, OpponentPolicySet.Default(s)); foreach (var u in s.Units) u?.QClear();
        typeof(SimRun).GetMethod("ResolveSpell", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(run, new object[] { 0, new SimQueueItem { Type = ActionType.Spell, SpellId = "Magma", Def = ps.Def, TargetIdx = -1, TargetTile = ps.TargetTile, Duration = 1 } });
        int simLost = (s.Units[1].S.MaxHp * 100 - s.Units[1].Hp) / 100;
        string log = Cast(me, ps); Assert.Greater(Lost(foe), 0, log); Assert.AreEqual(Lost(foe), simLost, log);
    }

    // ------------------------------------------------------------------ batida dos empurrões

    [Test]
    public void Block_PushIntoATree_HurtsOnePerMissingCell_InTheOpenNothing()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 16, 20))); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy);
        Assert.AreEqual(2, Push(foe, me, SpellResolver.PushStrong)); Assert.AreEqual((V(12, 20), 1), (foe.anchor, Lost(foe)), "andou 2 das 3: 1 de batida");
        Assert.AreEqual(0, Push(foe, me, SpellResolver.PushStrong)); Assert.AreEqual((V(12, 20), 1 + 3), (foe.anchor, Lost(foe)), "encostado: as 3 casas");
        foe.TeleportTo(V(10, 36)); me.TeleportTo(V(4, 36)); foe.currentHP = foe.stats.MaxHP; Assert.AreEqual(3, Push(foe, me, SpellResolver.PushStrong)); Assert.AreEqual(0, Lost(foe), "livre: sem batida");
    }

    [Test]
    public void Push_IntoAnotherFoe_HurtsBoth_AnAllyOnlyHolds()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); var wolf = Put("Lobo", V(15, 20), Team.Enemy);
        Assert.AreEqual(1, Push(foe, me, SpellResolver.PushStrong)); Assert.AreEqual((V(11, 20), 2, 2), (foe.anchor, Lost(foe), Lost(wolf)));
        var ana = Put("Ana", V(15, 30), Team.Player); foe.TeleportTo(V(10, 30)); me.TeleportTo(V(4, 30)); foe.currentHP = foe.stats.MaxHP; wolf.currentHP = wolf.stats.MaxHP;
        Push(foe, me, SpellResolver.PushStrong); Assert.AreEqual((V(11, 30), 2, 0), (foe.anchor, Lost(foe), Lost(ana)), "aliada de quem empurra só segura");
    }

    [Test]
    public void Push_OffACliffEdge_DoesNotHurt()
    {
        Map(m => { for (int x = 0; x < W; x++) for (int y = 0; y < H; y++) m.heights[m.Flat(x, y)] = x < 16 ? 9 : 3; }); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(11, 20), Team.Enemy);
        Push(foe, me, SpellResolver.PushStrong); Assert.AreEqual(0, Lost(foe), "a beira não é batida");
    }

    [Test]
    public void TheCrashDamage_IsTheTuningKnob()
    {
        var t = Tuning.Get(); int was = t.pushCrashDamagePerCell;
        try
        {
            t.pushCrashDamagePerCell = 2; Assert.AreEqual(6, SpellResolver.CrashDamage(3)); Assert.AreEqual(0, SpellResolver.CrashDamage(0));
            Map(m => m.props.Add(new PropPlacement("GiantTree", 16, 20))); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(12, 20), Team.Enemy); Push(foe, me, SpellResolver.PushStrong); Assert.AreEqual(6, Lost(foe));
            t.pushCrashDamagePerCell = 0; foe.currentHP = foe.stats.MaxHP; Push(foe, me, SpellResolver.PushStrong); Assert.AreEqual(0, Lost(foe), "0 desliga a batida");
        }
        finally { t.pushCrashDamagePerCell = was; }
    }

    /// <summary>Deferido (a animação de verdade) termina igual ao direto, com a batida no contato.</summary>
    [Test]
    public void Deferred_TheBumpLandsOnContact()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 16, 20))); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy);
        SpellResolver.DeferPushes = true; Push(foe, me, SpellResolver.PushStrong); SpellResolver.DeferPushes = false; Assert.AreEqual((V(10, 20), 0), (foe.anchor, Lost(foe)), "ainda não andou");
        var o = SpellResolver.TakePendingPushes().Single(); Assert.AreEqual((V(12, 20), 1, 1), (o.To, o.Hurt, o.StruckHurt)); foe.DashTo(o.To); SpellResolver.Land(o); Assert.AreEqual(1, Lost(foe));
    }

    [Test]
    public void Wall_DraggingAFoeIntoSomething_AddsTheBumpToTheCrush()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 10); var foe = Put("fera", V(24, 20), Team.Enemy); var wolf = Put("lobo", V(30, 20), Team.Enemy);
        Cast(me, new PlannedSpell { SpellId = "Rampart", TargetTile = V(20, 20), WallAct = (int)WallAct.Pillars, Pieces = new List<Vector2Int> { V(20, 20) } }); int id = SpellResolver.NextWallId; int f = foe.currentHP, w = wolf.currentHP;
        string log = Cast(me, new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Push, WallId = id, WallDir = 0 });
        Assert.AreEqual(SpellResolver.WallCrush(me) + 1, f - foe.currentHP, "o lobo segurou o arrasto: esmagamento + 1 de batida\n" + log); Assert.AreEqual(w, wolf.currentHP, log); StringAssert.Contains("batida", log);
        foreach (var a in _units) foreach (var b in _units) if (a != b) Assert.IsFalse(GridManager.FootprintsOverlap(a.anchor, a.stats.Footprint, b.anchor, b.stats.Footprint), log);
    }

    // ------------------------------------------------------------------ Hit Again da fera

    [Test]
    public void AutoHitAgain_AimsAtWhoEscaped_WhenTheBlowReachesHim()
    {
        Map(); var beast = Put("fera", V(10, 20), Team.Enemy); var hero = Put("herói", V(14, 20), Team.Player);
        Assert.AreEqual(AttackShape.Center(hero.anchor, 4), AttackResolver.AutoHitAgainAim(beast, hero, _units));
    }

    [Test]
    public void AutoHitAgain_SkipsAFarTarget_TakesAnotherInReach_OrDoesNotReact()
    {
        Map(); var beast = Put("fera", V(10, 20), Team.Enemy); var hero = Put("herói", V(40, 20), Team.Player);
        Assert.IsNull(AttackResolver.AutoHitAgainAim(beast, hero, _units), "fora de alcance: não gasta a reação");
        Assert.IsNull(AttackResolver.AutoHitAgainAim(beast, null, _units), "golpe no vazio sem ninguém perto: também não");
        var near = Put("aliado", V(10, 24), Team.Player); Assert.AreEqual(AttackShape.Center(near.anchor, 4), AttackResolver.AutoHitAgainAim(beast, hero, _units), "outro inimigo ao alcance");
    }

    [Test]
    public void AutoHitAgain_WithTheHoming_CountsFromTheMissPoint_WithDexPlusInt()
    {
        Map(); var beast = Put("fera", V(4, 20), Team.Enemy, 9); var hero = Put("herói", V(40, 20), Team.Player); int reach = Mathf.RoundToInt(beast.stats.DEX + beast.stats.INT);
        beast.teleguiadoOrigin = V(36, 20); Assert.AreEqual(AttackShape.Center(hero.anchor, 4), AttackResolver.AutoHitAgainAim(beast, hero, _units), "do ponto do erro ele chega");
        beast.teleguiadoOrigin = V(40 - reach - 12, 40); Assert.IsNull(AttackResolver.AutoHitAgainAim(beast, hero, _units), "longe demais do ponto do erro");
        beast.teleguiadoOrigin = null;
    }
}
