// GustTests.cs — a Rajada nova no mapa de verdade (2026-12-27): força, batida, Furacão, Puxar, Vento forte, prévia, espera da animação e o simulador da IA.

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class GustTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field;
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);
    private static readonly SpellDef Def = SpellCatalog.Get("Gust");

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); SpellResolver.NoDodge = false; SpellResolver.DeferPushes = false; SpellResolver.WallBlocks.Clear(); SpellResolver.PendingPushes.Clear(); SpellResolver.NextWallId = 0; _field = new SpellField(); SpellField.Current = _field; }
    [TearDown]
    public void TearDown()
    {
        SpellResolver.DeferPushes = false; SpellResolver.WallBlocks.Clear(); SpellResolver.PendingPushes.Clear(); AttackResolver.PendingAutoDodges.Clear(); UnitRegistry.Clear(); SpellField.Current = null; foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject); _grid = null; var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    private const int W = 56, H = 48;
    private void Map(System.Action<MapData> more = null)
    {
        var map = MapData.CreateEmpty(W, H); for (int i = 0; i < map.heights.Length; i++) map.heights[i] = 3; more?.Invoke(map);
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = W; _grid.height = H; _grid.Build();
    }
    private static void Ridge(MapData m, int x0, int y0, int x1, int y1, int height)
    {
        m.wallCells ??= new bool[W * H]; m.rampCells ??= new bool[W * H]; m.generated = true; m.genSeed = 1;
        for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) { int f = m.Flat(x, y); m.heights[f] = height; m.wallCells[f] = true; }
    }
    /// <summary>Muita vida e muita defesa mágica: o dano da magia fica no mínimo e o resto do que ele perde é batida.</summary>
    private Unit Put(string name, Vector2Int at, Team team, int intel = 9, int fp = 4)
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = "IronSword"; u.stats = new UnitStatBlock { STR = 6, VIT = 60, DEX = 6, AGI = 3, INT = intel, WIS = 60, Footprint = fp }.ToAttributeStats();
        u.Init(_grid, at, Color.white, ""); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u); u.currentHP = u.stats.MaxHP; return u;
    }
    private static int Floor => Tuning.Get().minDamageFloor;
    private static int Boosts(int gale = 0, int pull = 0, int far = 0) => SpellBoosts.WithLevel(SpellBoosts.WithLevel(SpellBoosts.WithLevel(0, SpellBoosts.Hurricane, gale), SpellBoosts.Pull, pull), SpellBoosts.StrongWind, far);
    private static PlannedSpell At(Unit foe, int boosts = 0) => new PlannedSpell { SpellId = "Gust", Boosts = boosts, TargetUnit = foe, TargetTile = foe.anchor };
    private string Cast(Unit me, PlannedSpell ps) => string.Join("\n", SpellResolver.Resolve(me, ps, _units, _grid, _field));
    private string Raise(Unit me, int spikes, params Vector2Int[] at) => Cast(me, new PlannedSpell { SpellId = "Rampart", Boosts = SpellBoosts.WithLevel(0, SpellBoost.Element, spikes), TargetTile = at[0], WallAct = (int)WallAct.Pillars, Pieces = at.ToList() });
    private static int Lost(Unit u) => u.stats.MaxHP - u.currentHP;
    private SpellPreview Aim(Unit me, PlannedSpell ps) { var b = PlanPreview.Bodies(_units, me, out int i); return PlanSimulator.SpellAim(ps.Def, me, me.anchor, ps.TargetTile, ps.TargetUnit != null ? _units.Where(u => !u.IsDead).ToList().IndexOf(ps.TargetUnit) : -1, b, i, false); }

    // ------------------------------------------------------------------ força

    [TestCase(7, 2)] [TestCase(8, 4)] [TestCase(15, 4)] [TestCase(16, 6)]
    public void Strength_ByIntelligence_PlusTwoPerStrongWind(int intel, int cells)
    {
        for (int far = 0; far < 3; far++)
        {
            Assert.AreEqual(cells + 2 * far, SpellResolver.PushTilesFor(SpellBoosts.Apply(Def, Boosts(far: far)), intel)); Map(); var me = Put("maga", V(4, 20), Team.Player, intel); var foe = Put("Fera", V(10, 20), Team.Enemy);
            string log = Cast(me, At(foe, Boosts(far: far))); Assert.AreEqual(V(10 + cells + 2 * far, 20), foe.anchor, log); Assert.AreEqual(Floor, Lost(foe), "sem batida, só a magia"); TearDown(); SetUp();
        }
        foreach (var id in new[] { "Explosion", "WaterJet" }) Assert.AreEqual(SpellCatalog.Get(id).pushTiles, SpellResolver.PushTilesFor(SpellCatalog.Get(id), intel), "as outras não escalam"); Assert.AreEqual((1, 2, 3), (SpellResolver.PushWeak, SpellResolver.PushMedium, SpellResolver.PushStrong), "Dash, Interpor e Bloqueio não mudaram");
    }

    [Test]
    public void Text_TellsTheRealNumbers()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 9); StringAssert.Contains("empurra 4 casas para longe", SpellResolver.Describe(me, Def)); StringAssert.Contains("puxa o alvo 8 casas, até encostar em você", SpellResolver.Describe(me, SpellBoosts.Apply(Def, Boosts(pull: 1, far: 2)))); StringAssert.Contains("2, 4 ou 6 casas", SpellResolver.Describe(null, Def));
        foreach (var s in SpellCatalog.All()) StringAssert.DoesNotContain("{", SpellResolver.Describe(me, s), s.id);
    }

    // ------------------------------------------------------------------ batida

    [TestCase("GiantTree", "a árvore")] [TestCase("MossBoulder", "o pedregulho")] [TestCase("FallenLog", "o tronco")] [TestCase("SmallRock", "a pedra")] [TestCase("Stump", "o toco")]
    public void Props_HoldTheBody_AndHurtOnePerMissingCell(string prop, string name)
    {
        Map(m => m.props.Add(new PropPlacement(prop, 16, 20))); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); _grid.TryBlockAt(V(16, 20), out var id); _grid.BlockInfo(V(16, 20), out _, out int hp, out _);
        Assert.AreEqual($"Pega Fera, empurra 2 casas e bate contra {name}: +2 de dano", Aim(me, At(foe)).Label); string log = Cast(me, At(foe)); Assert.AreEqual(V(12, 20), foe.anchor, log); Assert.AreEqual(Floor + 2, Lost(foe), log); StringAssert.Contains(name, log); _grid.BlockInfo(V(16, 20), out _, out int after, out _); Assert.AreEqual(hp, after, "o objeto não perde vida");
        Cast(me, At(foe)); Assert.AreEqual(V(12, 20), foe.anchor); Assert.AreEqual(2 * Floor + 2 + 4, Lost(foe), "encostado: a força inteira");
    }

    [Test]
    public void Fern_IsNotInTheWay_ButTheRidgeAndTheMapBorderAre()
    {
        Map(m => { m.props.Add(new PropPlacement("Fern", 15, 21)); Ridge(m, 30, 18, 32, 26, 13); }); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); Cast(me, At(foe)); Assert.AreEqual(V(14, 20), foe.anchor); Assert.AreEqual(Floor, Lost(foe));
        me.TeleportTo(V(18, 20)); foe.TeleportTo(V(25, 20)); StringAssert.Contains("bate contra a parede: +3 de dano", Aim(me, At(foe)).Label); Cast(me, At(foe)); Assert.AreEqual(V(26, 20), foe.anchor); Assert.AreEqual(2 * Floor + 3, Lost(foe));
        me.TeleportTo(V(42, 36)); foe.TeleportTo(V(50, 36)); StringAssert.Contains("bate contra a borda do mapa: +2 de dano", Aim(me, At(foe)).Label); Cast(me, At(foe)); Assert.AreEqual(V(52, 36), foe.anchor); Assert.AreEqual(3 * Floor + 5, Lost(foe));
    }

    [Test]
    public void AnotherFoe_BothAreHurt_AnAllyOnlyHolds_ACorpseDoesNot()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); var wolf = Put("Lobo", V(15, 20), Team.Enemy); var ana = Put("Ana", V(40, 20), Team.Player);
        Assert.AreEqual("Pega Fera, empurra 1 casa e bate em Lobo: +3 nos dois", Aim(me, At(foe)).Label); string log = Cast(me, At(foe)); Assert.AreEqual((V(11, 20), V(15, 20)), (foe.anchor, wolf.anchor), log); Assert.AreEqual((Floor + 3, 3), (Lost(foe), Lost(wolf)), log);
        ana.TeleportTo(V(15, 20)); wolf.TeleportTo(V(40, 30)); foe.TeleportTo(V(10, 20)); Assert.AreEqual("Pega Fera, empurra 1 casa e bate em Ana, do seu time: +3 em Fera", Aim(me, At(foe)).Label); Cast(me, At(foe)); Assert.AreEqual((2 * Floor + 6, 0), (Lost(foe), Lost(ana)));
        ana.TeleportTo(V(40, 20)); wolf.TeleportTo(V(15, 20)); foe.TeleportTo(V(10, 20)); wolf.currentHP = 0; Cast(me, At(foe)); Assert.AreEqual(V(14, 20), foe.anchor); Assert.AreEqual(3 * Floor + 6, Lost(foe));
    }

    [Test]
    public void Cliff_StopsAtTheEdge_WithoutDamage()
    {
        Map(m => { for (int x = 0; x < W; x++) for (int y = 0; y < H; y++) m.heights[m.Flat(x, y)] = x < 16 ? 9 : 3; }); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(11, 20), Team.Enemy);
        Assert.AreEqual("Pega Fera e empurra 1 casa: para na beira", Aim(me, At(foe)).Label); Cast(me, At(foe)); Assert.AreEqual(V(12, 20), foe.anchor); Assert.AreEqual(Floor, Lost(foe)); Assert.AreEqual("Pega Fera: já está na beira e não sai", Aim(me, At(foe)).Label);
        me.TeleportTo(V(26, 20)); foe.TeleportTo(V(18, 20)); StringAssert.Contains("bate contra o barranco: +2 de dano", Aim(me, At(foe)).Label);
    }

    [Test]
    public void OffTheWall_FallsToTheGround_WithoutDamage_AndTheWallHoldsWhoIsBelow()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(16, 20), Team.Enemy); foe.TeleportTo(V(40, 40)); Raise(me, 0, V(16, 20)); foe.TeleportTo(V(16, 20)); Assert.AreEqual(16, _grid.WallUnder(foe.anchor, 4));
        StringAssert.StartsWith("Pega Fera e derruba da Muralha · 3 patamares abaixo", Aim(me, At(foe)).Label); string log = Cast(me, At(foe)); Assert.AreEqual(V(20, 20), foe.anchor, log); Assert.AreEqual(Floor, Lost(foe), log); Assert.IsTrue(_grid.IsAnchorInBounds(foe.anchor, 4));
        foe.TeleportTo(V(16, 20)); foe.currentHP = foe.stats.MaxHP; me.stats.INT = 0; me.TeleportTo(V(10, 20)); Cast(me, At(foe)); Assert.AreEqual(V(20, 20), foe.anchor, "com só 2 casas termina de cair"); me.stats.INT = 9; me.TeleportTo(V(4, 20));
        var below = Put("Lobo", V(20, 20), Team.Enemy); foe.TeleportTo(V(16, 20)); foe.currentHP = foe.stats.MaxHP; Cast(me, At(foe)); Assert.AreEqual(V(16, 20), foe.anchor, "embaixo ocupado: fica na beira"); Assert.AreEqual((Floor + 4, 4), (Lost(foe), Lost(below)));
        below.TeleportTo(V(40, 40)); me.TeleportTo(V(32, 20)); foe.TeleportTo(V(22, 20)); foe.currentHP = foe.stats.MaxHP; StringAssert.Contains("bate contra a Muralha: +2 de dano", Aim(me, At(foe)).Label); Cast(me, At(foe)); Assert.AreEqual((V(20, 20), Floor + 2), (foe.anchor, Lost(foe)));
    }

    [Test]
    public void OffABoulder_FallsToo()
    {
        Map(m => m.props.Add(new PropPlacement("MossBoulder", 16, 20))); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(16, 20), Team.Enemy); Assert.IsNotNull(_grid.PerchOf(foe.anchor, 4)); StringAssert.StartsWith("Pega Fera e derruba do pedregulho · 2 patamares abaixo", Aim(me, At(foe)).Label);
        string log = Cast(me, At(foe)); Assert.AreEqual(V(20, 20), foe.anchor, log); Assert.AreEqual(Floor, Lost(foe), log);
    }

    [Test]
    public void Spikes_AddToTheBump_AndBarriersDoNotHoldIt()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); Raise(me, 2, V(16, 20)); var foe = Put("Fera", V(10, 20), Team.Enemy); foe.magicShieldRounds = 2; foe.magicBarrier = 50; foe.physBarrier = 50;
        Assert.AreEqual("Pega Fera, empurra 2 casas e bate contra a Muralha: +4 de dano", Aim(me, At(foe)).Label); string log = Cast(me, At(foe)); Assert.AreEqual(V(12, 20), foe.anchor, log); Assert.AreEqual(2 + 2, Lost(foe), "o escudo segura a magia, nunca a batida: " + log); Assert.AreEqual(50, foe.physBarrier);
    }

    /// <summary>De um chão alto, o topo da Muralha fica a menos de um degrau dos pés: ela segura do mesmo jeito, então a batida dói do mesmo jeito, baixa ou alta.</summary>
    [Test]
    public void TheWallHurts_EvenWhenItsTopIsAlmostAtTheFeet([Values(3, 6, 9)] int floor, [Values(5, 9, 16)] int mason)
    {
        Map(m => { for (int x = 0; x < 20; x++) for (int y = 0; y < H; y++) m.heights[m.Flat(x, y)] = floor; }); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(14, 20), Team.Enemy); me.stats.INT = mason; me.TeleportTo(V(28, 20)); Raise(me, 0, V(20, 20)); Assert.AreEqual(16, _grid.WallUnder(V(20, 20), 4)); me.stats.INT = 9; me.TeleportTo(V(4, 20));
        var ps = At(foe); StringAssert.Contains("empurra 2 casas e bate contra a Muralha: +2 de dano", Aim(me, ps).Label); var sim = SimPush.Moves(SimState.Capture(_units, _grid, 1, 1), 0, me.anchor, Def, 1).Single(); Assert.AreEqual((V(16, 20), 2, PushStop.Wall), (sim.To, sim.Crash, sim.Stop)); string log = Cast(me, ps); Assert.AreEqual((V(16, 20), Floor + 2), (foe.anchor, Lost(foe)), log);
    }

    /// <summary>2026-12-30 (Marcus: "qualquer coisa que empurra deveria dar dano se bater num objeto"): os outros empurrões também batem, 1 por casa que faltava (tuning pushCrashDamagePerCell).</summary>
    [Test]
    public void OtherPushes_HurtToo_WhenSomethingHoldsThem()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 15, 20))); var me = Put("maga", V(4, 20), Team.Player, 3); var foe = Put("Fera", V(11, 20), Team.Enemy); string log = Cast(me, new PlannedSpell { SpellId = "WaterJet", Boosts = SpellBoosts.WithLevel(0, SpellBoost.Element, 2), TargetUnit = foe, TargetTile = foe.anchor }); Assert.AreEqual((V(11, 20), Floor + 2), (foe.anchor, Lost(foe)), log); StringAssert.Contains("batida", log);
        SpellResolver.PushAway(foe, me, SpellResolver.PushStrong, me, _units, _grid, _field); Assert.AreEqual((V(11, 20), Floor + 2 + 3), (foe.anchor, Lost(foe)));
    }

    // ------------------------------------------------------------------ incrementos

    [Test]
    public void Pull_BringsUntilItTouches_AndAHurdleHurts()
    {
        Map(m => m.props.Add(new PropPlacement("Stump", 24, 30))); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(11, 20), Team.Enemy); Assert.AreEqual("Pega Fera e puxa 3 casas: encosta em você", Aim(me, At(foe, Boosts(pull: 1))).Label);
        Cast(me, At(foe, Boosts(pull: 1))); Assert.AreEqual((V(8, 20), Floor), (foe.anchor, Lost(foe))); Assert.AreEqual("Pega Fera: já encosta em você", Aim(me, At(foe, Boosts(pull: 1))).Label);
        me.TeleportTo(V(18, 30)); foe.TeleportTo(V(29, 30)); foe.currentHP = foe.stats.MaxHP; string log = Cast(me, At(foe, Boosts(pull: 1))); Assert.AreEqual((V(28, 30), Floor + 3), (foe.anchor, Lost(foe)), "a magia passa por cima do toco, o corpo não: " + log);
    }

    /// <summary>Puxado do alto por quem está perto, ele não cabe entre os dois: cai inteiro ao lado, encostado, nunca em cima de quem puxa. Regra, prévia e simulador iguais.</summary>
    [Test]
    public void Pull_OffATop_NeverLandsOnTheCaster([Values("MossBoulder", "Stump", "Muralha", "Crista")] string what, [Values(5, 9, 16)] int intel)
    {
        for (int gap = 2; gap <= 6; gap++)
        {
            Map(m => { if (what == "Crista") Ridge(m, 24, 20, 29, 23, 13); else if (what != "Muralha") m.props.Add(new PropPlacement(what, 24, 20)); }); var me = Put("maga", V(16, 20), Team.Player, intel); var foe = Put("Fera", V(40, 40), Team.Enemy); if (what == "Muralha") Raise(me, 0, V(24, 20)); me.TeleportTo(V(21 - gap, 20)); foe.TeleportTo(V(24, 20)); Assert.IsTrue(_grid.OnTop(foe.anchor, 4));
            var ps = At(foe, Boosts(pull: 1)); var p = Aim(me, ps); var s = SimState.Capture(_units, _grid, 1, 1); var sim = SimPush.Moves(s, 0, me.anchor, ps.Def, 1).Single(); string log = $"{what}, vão {gap}, INT {intel}: {p.Label}\n" + Cast(me, ps);
            Assert.IsFalse(GridManager.FootprintsOverlap(me.anchor, 4, foe.anchor, 4), log); Assert.IsFalse(_grid.OnTop(foe.anchor, 4), log); Assert.IsTrue(_grid.IsAnchorInBounds(foe.anchor, 4), log); Assert.AreEqual(Floor, Lost(foe), log); if (gap < 6 || intel > 9) Assert.AreEqual(1, GridManager.FootprintGap(me.anchor, 4, foe.anchor, 4), log);
            Assert.AreEqual(foe.anchor, p.Pushes.Single().To, log); Assert.AreEqual(foe.anchor, sim.To, log); StringAssert.Contains("derruba d", p.Label); var path = p.Pushes[0].Path; Assert.AreEqual(p.Pushes[0].Cells, path.Count, log); Assert.IsFalse(path.Exists(c => GridManager.FootprintsOverlap(c, 4, me.anchor, 4)), log); TearDown(); SetUp();
        }
    }

    [Test]
    public void Pull_OffATop_WithNoRoomBeside_StaysAtTheEdge_Unhurt()
    {
        Map(m => m.props.Add(new PropPlacement("MossBoulder", 24, 20))); var me = Put("maga", V(19, 20), Team.Player, 9); var foe = Put("Fera", V(24, 20), Team.Enemy); var near = new[] { V(23, 24), V(23, 16), V(19, 24), V(19, 16), V(15, 24), V(15, 16) }.Select((a, i) => Put("u" + i, a, Team.Player)).ToList(); var ps = At(foe, Boosts(pull: 1));
        StringAssert.StartsWith("Pega Fera: já está na beira e não sai", Aim(me, ps).Label); var sim = SimPush.Moves(SimState.Capture(_units, _grid, 1, 1), 0, me.anchor, ps.Def, 1).Single(); Assert.AreEqual((V(24, 20), 0), (sim.To, sim.Crash)); string log = Cast(me, ps); Assert.AreEqual((V(24, 20), Floor), (foe.anchor, Lost(foe)), log); foreach (var u in near) Assert.AreEqual(0, Lost(u));
        near[0].TeleportTo(V(40, 40)); Cast(me, ps); Assert.AreEqual(V(23, 24), foe.anchor, "abriu um lugar: cai nele");
    }

    [Test]
    public void Hurricane_TakesWhoIsBehind_WithoutTheSpellDamage_EvenIfTheTargetDies()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); var wolf = Put("Lobo", V(15, 20), Team.Enemy); var bear = Put("Urso", V(11, 30), Team.Enemy);
        Assert.AreEqual("Pega Fera e empurra 4 casas · leva também Lobo", Aim(me, At(foe, Boosts(gale: 1))).Label); string log = Cast(me, At(foe, Boosts(gale: 1))); Assert.AreEqual((V(14, 20), V(19, 20), V(11, 30)), (foe.anchor, wolf.anchor, bear.anchor), log); Assert.AreEqual((Floor, 0), (Lost(foe), Lost(wolf)), log);
        foe.TeleportTo(V(10, 20)); wolf.TeleportTo(V(15, 20)); foe.currentHP = 1; log = Cast(me, At(foe, Boosts(gale: 1))); Assert.IsTrue(foe.IsDead); Assert.AreEqual((V(10, 20), V(19, 20)), (foe.anchor, wolf.anchor), log);
    }

    [Test]
    public void Hurricane_OrderAndDoubleHits_AgainstAWall()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 24, 20))); var me = Put("maga", V(4, 20), Team.Player, 16); var foe = Put("Fera", V(10, 20), Team.Enemy); var mid = Put("Lobo", V(14, 20), Team.Enemy); var last = Put("Urso", V(18, 20), Team.Enemy); var p = Aim(me, At(foe, Boosts(gale: 1)));
        string log = Cast(me, At(foe, Boosts(gale: 1))); Assert.AreEqual((V(12, 20), V(16, 20), V(20, 20)), (foe.anchor, mid.anchor, last.anchor), log); Assert.AreEqual((Floor + 4, 8, 8), (Lost(foe), Lost(mid), Lost(last)), log); Assert.AreEqual("Pega Fera, empurra 2 casas e bate em Lobo: +4 nos dois · leva também Urso (+8) e Lobo (+4)", p.Label);
        TearDown(); SetUp(); Map(); me = Put("maga", V(4, 20), Team.Player); foe = Put("Fera", V(10, 20), Team.Enemy); mid = Put("Lobo", V(15, 20), Team.Enemy); p = Aim(me, At(foe, Boosts(gale: 1, pull: 1))); log = Cast(me, At(foe, Boosts(gale: 1, pull: 1)));
        Assert.AreEqual((V(8, 20), V(12, 20)), (foe.anchor, mid.anchor), log); Assert.AreEqual((Floor + 1, 1), (Lost(foe), Lost(mid)), log); Assert.AreEqual("Pega Fera e puxa 2 casas: encosta em você · leva também Lobo (+1) · Fera: mais 1", p.Label);
    }

    [Test]
    public void Dodged_NobodyFlies_AndAnObjectIsHitAsBefore()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 12, 30))); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); var wolf = Put("Lobo", V(15, 20), Team.Enemy); foe.stats.AGI = 60; foe.stats.DEX = 60; foe.perfectDodges = 1; string log = Cast(me, At(foe, Boosts(gale: 1))); Assert.AreEqual((V(10, 20), V(15, 20)), (foe.anchor, wolf.anchor), log); Assert.AreEqual((0, 0), (Lost(foe), Lost(wolf)), log);
        me.TeleportTo(V(4, 30)); _grid.BlockInfo(V(12, 31), out _, out int hp, out _); Cast(me, new PlannedSpell { SpellId = "Gust", Boosts = Boosts(1, 1, 2), TargetTile = V(12, 31) - V(2, 2) }); _grid.BlockInfo(V(12, 31), out _, out int after, out _); Assert.AreEqual(hp - SpellResolver.ObjectDamage(me), after);
    }

    // ------------------------------------------------------------------ espera da animação

    /// <summary>A animação de verdade (RoundManager.PlayPendingPushes), quadro a quadro, sem cena.</summary>
    private void Play()
    {
        var go = new GameObject("rm"); go.SetActive(false); var rm = go.AddComponent<RoundManager>(); var hud = new GameObject("hud"); hud.SetActive(false); const BindingFlags F = BindingFlags.NonPublic | BindingFlags.Instance; bool light = DashFx.Light; DashFx.Light = true;
        try
        {
            typeof(RoundManager).GetField("_hud", F).SetValue(rm, hud.AddComponent<BattleHUD>()); typeof(RoundManager).GetField("_grid", F).SetValue(rm, _grid); typeof(RoundManager).GetField("_units", F).SetValue(rm, _units); go.SetActive(true); int left = 20000;
            void Drive(System.Collections.IEnumerator e) { while (e.MoveNext()) { Assert.Greater(--left, 0, "não terminou"); if (e.Current is System.Collections.IEnumerator inner) Drive(inner); } }
            Drive((System.Collections.IEnumerator)typeof(RoundManager).GetMethod("PlayPendingPushes", F).Invoke(rm, new object[] { null }));
        }
        finally { DashFx.Light = light; Object.DestroyImmediate(go); Object.DestroyImmediate(hud); }
    }

    /// <summary>Com DeferPushes nada anda nem fere pela batida; andando e chamando Land (ou com a animação de verdade), tudo termina igual ao modo direto, com as andadas da fila também.</summary>
    [Test]
    public void Deferred_EndsTheSameAsDirect([NUnit.Framework.Range(1, 12)] int seed, [Values(false, true)] bool play)
    {
        (Vector2Int at, int hp, Vector2Int dest)[] Run(bool defer)
        {
            var me = Scene(new System.Random(seed), out var foe, out int boosts); foreach (var u in _units) if (u != me) u.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = u.anchor + V(1, 0) });
            var before = _units.ConvertAll(u => u.anchor); SpellResolver.DeferPushes = defer; Cast(me, At(foe, boosts)); SpellResolver.DeferPushes = false;
            if (defer)
            {
                CollectionAssert.AreEqual(before, _units.ConvertAll(u => u.anchor)); foreach (var u in _units) if (u != foe) Assert.AreEqual(u.stats.MaxHP, u.currentHP); if (play) Play();
                var orders = SpellResolver.TakePendingPushes(); Assert.AreEqual(orders.Count, orders.Select(o => o.Unit).Distinct().Count());
                foreach (var o in orders) if (o.From != o.To) { Assert.AreEqual(o.To, o.Path[o.Path.Count - 1]); o.Unit.DashTo(o.To); SpellResolver.ShiftQueuedMoves(o.Unit, o.From, _grid); } foreach (var o in orders) SpellResolver.Land(o);
            }
            Assert.AreEqual(0, SpellResolver.PendingPushes.Count); var r = _units.Select(u => (u.anchor, u.currentHP, u.queue.Count > 0 ? u.queue[0].Dest : V(-1, -1))).ToArray(); TearDown(); SetUp(); return r;
        }
        CollectionAssert.AreEqual(Run(false), Run(true));
    }

    /// <summary>Onda do Passo do vento contra a Muralha com espinhos: eles doem no contato, depois do deslize, como na Rajada, mesmo se ninguém saiu do lugar e mesmo se matam. O total não muda, e o simulador faz igual.</summary>
    [Test]
    public void Wave_TheSpikesHurtOnContact_NotWhileTheCasterIsInTheSky([Values(24, 25, 26)] int wall, [Values(false, true)] bool dies)
    {
        (Vector2Int at, bool dead, int hp)[] Run(int how)
        {
            Map(); var me = Put("maga", V(8, 20), Team.Player, 12); Raise(me, 2, V(wall + 4, 20)); var foe = Put("Fera", V(24, 20), Team.Enemy); var other = Put("Lobo", V(24, 16), Team.Enemy); if (dies) foe.currentHP = 2; foreach (var u in _units) u.remainingReactions = 0; int hp = foe.currentHP; me.TeleportTo(V(12, 20)); var ps = new PlannedSpell { SpellId = "WindStep", TargetTile = V(20, 20), Boosts = SpellBoosts.WithLevel(0, SpellBoosts.Wave, 2) };
            if (how == 2)
            {
                var s = SimState.Capture(_units, _grid, 1, 1); var run = SimExecutor.Start(s, null, OpponentPolicySet.Default(s)); foreach (var u in s.Units) u?.QClear();
                typeof(SimRun).GetMethod("ResolveSpell", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(run, new object[] { 0, new SimQueueItem { Type = ActionType.Spell, SpellId = "WindStep", Boosts = ps.Boosts, Def = ps.Def, TargetIdx = -1, TargetTile = ps.TargetTile, Duration = 1 } });
                var r2 = Enumerable.Range(0, s.Count).Select(i => (s.Units[i].Anchor, s.Units[i].IsDead, s.Units[i].IsDead ? 0 : s.Units[i].Hp / 100)).ToArray(); TearDown(); SetUp(); return r2;
            }
            SpellResolver.DeferPushes = how == 1; string log = Cast(me, ps); SpellResolver.DeferPushes = false;
            // 2026-12-30: além dos espinhos (2), a batida da Onda (4 casas) contra a Muralha: 1 por casa que faltava.
            int crash = 4 - (wall - 24);
            if (how == 1) { Assert.AreEqual(V(24, 20), foe.anchor); Assert.AreEqual(hp, foe.currentHP, "ela ainda está no céu\n" + log); var o = SpellResolver.PendingPushes.Single(x => x.Unit == foe); Assert.AreEqual((V(wall, 20), 2 + crash, crash), (o.To, o.Hurt, o.StruckHurt)); Play(); }
            Assert.AreEqual(V(wall, 20), foe.anchor); Assert.AreEqual(dies ? 0 : hp - 2 - crash, Mathf.Max(0, foe.currentHP)); var r = _units.Select(u => (u.anchor, u.IsDead, u.IsDead ? 0 : u.currentHP)).ToArray(); TearDown(); SetUp(); return r;
        }
        var direct = Run(0); CollectionAssert.AreEqual(direct, Run(1), "animado"); CollectionAssert.AreEqual(direct, Run(2), "simulador");
    }

    /// <summary>Dois alvos da Explosão empurrados um para cima do outro: o segundo já vê o primeiro no lugar novo.</summary>
    [Test]
    public void Explosion_TwoTargets_NeverEndInTheSamePlace_WhenDeferred([NUnit.Framework.Range(1, 8)] int seed)
    {
        Map(); var r = new System.Random(seed); var me = Put("maga", V(4, 20), Team.Player, 12); var c = V(18, 20); for (int i = 0; i < 6; i++) for (int t = 0; t < 60; t++) { int fp = r.Next(2, 5); var a = c + V(r.Next(-5, 4), r.Next(-5, 4)); if (_units.Any(u => GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, a, fp))) continue; Put("u" + i, a, Team.Enemy, 3, fp); break; }
        SpellResolver.DeferPushes = true; string log = Cast(me, new PlannedSpell { SpellId = "Explosion", Boosts = SpellBoosts.WithLevel(0, SpellBoost.Area, 2), TargetTile = c - V(2, 2) }); foreach (var o in SpellResolver.TakePendingPushes()) o.Unit.DashTo(o.To);
        foreach (var a in _units) foreach (var b in _units) if (a != b) Assert.IsFalse(GridManager.FootprintsOverlap(a.anchor, a.stats.Footprint, b.anchor, b.stats.Footprint), $"{a.unitName} e {b.unitName}\n{log}");
    }

    [Test]
    public void Rng_IsNeverConsumed()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 24, 20))); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); Put("Lobo", V(15, 20), Team.Enemy); BattleRng.Seed(77); int a = BattleRng.Roll10000(); BattleRng.Seed(77); Cast(me, At(foe, Boosts(1, 0, 2))); Assert.AreEqual(a, BattleRng.Roll10000()); BattleRng.Reset();
    }

    // ------------------------------------------------------------------ sorteios: prévia e simulador contra a regra

    /// <summary>Campo ao acaso: objetos, crista, degrau, Muralhas (com e sem espinhos), corpos no chão e em cima das coisas, alguns já por cima de outros. O alvo está ao alcance.</summary>
    private Unit Scene(System.Random r, out Unit foe, out int boosts)
    {
        string[] props = { "GiantTree", "MossBoulder", "MossRock", "SmallRock", "Stump", "Fern", "EdgeRoots", "FallenLog" }; int step = r.Next(3);
        for (; ; TearDown(), SetUp())
        {
            Map(m =>
            {
                if (step > 0) for (int x = 34; x < W; x++) for (int y = 0; y < H; y++) m.heights[m.Flat(x, y)] = step == 1 ? 9 : 0;
                if (r.Next(2) == 0) Ridge(m, 26, 8, 28, 16, 13); for (int k = r.Next(3, 9); k > 0; k--) { var p = new PropPlacement(props[r.Next(props.Length)], r.Next(6, 44), r.Next(6, 38), r.Next(4)); var s = p.Size; if (!m.props.Exists(o => o.x < p.x + s.x + 1 && p.x < o.x + o.Size.x + 1 && o.y < p.y + s.y + 1 && p.y < o.y + o.Size.y + 1)) m.props.Add(p); }
            });
            Unit Drop(string name, Team team, int intel, int fp, Vector2Int near, int far, bool over = false)
            {
                for (int t = 0; t < 300; t++) { var a = near + V(r.Next(-far, far + 1), r.Next(-far, far + 1)); if (a.x < 0 || a.y < 0 || a.x + fp > W || a.y + fp > H || !_grid.Stands(a, fp) || (!over && _units.Any(u => GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, a, fp)))) continue; return Put(name, a, team, intel, fp); }
                return null;
            }
            var mason = Put("pedreiro", V(1, 1), r.Next(2) == 0 ? Team.Player : Team.Enemy, 6); for (int k = r.Next(0, 4); k > 0; k--) { mason.TeleportTo(V(1, 1)); var at = V(r.Next(8, 40), r.Next(8, 36)); mason.stats.INT = 60; Raise(mason, r.Next(3), at); }
            var me = Drop("maga", Team.Player, new[] { 5, 12, 18 }[r.Next(3)], r.Next(2, 6), V(22, 22), 12); foe = me == null ? null : Drop("alvo", Team.Enemy, 5, r.Next(1, 7), me.anchor, 9); boosts = Boosts(r.Next(2), r.Next(2), r.Next(3)); if (foe == null) continue;
            for (int k = r.Next(1, 6); k > 0; k--) Drop("u" + k, r.Next(3) == 0 ? Team.Player : Team.Enemy, 5, r.Next(1, 6), foe.anchor, 9, r.Next(8) == 0);
            foreach (var u in _units) { u.remainingReactions = 0; u.ownerId = u == me ? u.ownerId : BeastAI.OwnerId; }
            if (GridManager.FootprintGap(me.anchor, me.stats.Footprint, foe.anchor, foe.stats.Footprint) <= SpellResolver.Reach(me, Def) - 7) return me;
        }
    }

    [Test]
    public void Fuzz_TheAimTellsExactlyWhatTheRuleDoes()
    {
        int flew = 0, bumped = 0, others = 0;
        for (int seed = 1; seed <= 250; seed++)
        {
            var me = Scene(new System.Random(seed), out var foe, out int boosts); var p = Aim(me, At(foe, boosts)); var before = _units.ConvertAll(u => u.anchor); string log = Cast(me, At(foe, boosts)), w = $"semente {seed}: {p.Label}\n{log}";
            if (p.Held) { CollectionAssert.AreEqual(before, _units.ConvertAll(u => u.anchor), w); foreach (var u in _units) Assert.AreEqual(0, Lost(u), w); TearDown(); SetUp(); continue; }
            var hurt = _units.ConvertAll(u => u == foe ? Floor : 0); foreach (var m in p.Pushes) { before[m.Who] = m.To; hurt[m.Who] += m.Crash; if (m.Struck >= 0 && _units[m.Struck].IsHostileTo(me)) hurt[m.Struck] += m.Crash; if (m.Cells > 0) flew++; if (m.Crash > 0) bumped++; if (_units[m.Who] != foe) others++; }
            CollectionAssert.AreEqual(before, _units.ConvertAll(u => u.anchor), w); for (int i = 0; i < _units.Count; i++) if (SpellResolver.WallBlocks.All(b => b.spikes == 0)) Assert.AreEqual(hurt[i], Lost(_units[i]), w + "\n" + _units[i].unitName);
            foreach (var u in _units) Assert.IsTrue(_grid.Stands(u.anchor, u.stats.Footprint), w + $"\n{u.unitName} mal posto em {u.anchor}"); TearDown(); SetUp();
        }
        Assert.Greater(flew, 100); Assert.Greater(bumped, 60); Assert.Greater(others, 15);
    }

    [Test]
    public void Fuzz_TheSimulatorDoesTheSameAsTheGame()
    {
        var resolve = typeof(SimRun).GetMethod("ResolveSpell", BindingFlags.NonPublic | BindingFlags.Instance); int moved = 0, dead = 0;
        for (int seed = 1000; seed <= 1300; seed++)
        {
            var r = new System.Random(seed); var me = Scene(r, out var foe, out int boosts); foreach (var u in _units) { if (r.Next(4) == 0) u.currentHP = r.Next(1, 9); if (u != me && r.Next(2) == 0) { u.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = u.anchor + V(r.Next(-2, 3), r.Next(-2, 3)) }); u.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = u.anchor + V(r.Next(-4, 5), r.Next(-4, 5)) }); } }
            var s = SimState.Capture(_units, _grid, 1, 7); foreach (var u in _units) Assert.AreEqual(u.currentHP * 100, s.Units[_units.IndexOf(u)].Hp); var run = SimExecutor.Start(s, null, OpponentPolicySet.Default(s)); for (int i = 0; i < s.Count; i++) { s.Units[i].QClear(); foreach (var q in _units[i].queue) s.Units[i].QAdd(new SimQueueItem { Type = q.Type, Dest = q.Dest, Duration = 1, TargetIdx = -1 }); }
            var ps = At(foe, boosts); resolve.Invoke(run, new object[] { _units.IndexOf(me), new SimQueueItem { Type = ActionType.Spell, SpellId = "Gust", Boosts = boosts, Def = ps.Def, TargetIdx = _units.IndexOf(foe), TargetTile = foe.anchor, Duration = 1 } });
            var from = _units.ConvertAll(u => u.anchor); string log = Cast(me, ps), w = $"semente {seed}, incrementos {boosts}\n{log}\n";
            for (int i = 0; i < _units.Count; i++)
            {
                var u = _units[i]; var x = s.Units[i]; Assert.AreEqual(u.anchor, x.Anchor, w + u.unitName); Assert.AreEqual(u.IsDead, x.IsDead, w + u.unitName); if (u.anchor != from[i]) moved++; if (u.IsDead) { dead++; continue; }
                Assert.AreEqual(u.currentHP * 100, x.Hp, w + u.unitName); Assert.AreEqual(u.queue.Count, x.QCount, w); for (int k = 0; k < x.QCount; k++) Assert.AreEqual(u.queue[k].Dest, x.Q[k].Dest, w + u.unitName + ": andada " + k);
            }
            TearDown(); SetUp();
        }
        Assert.Greater(moved, 120); Assert.Greater(dead, 10);
    }

    /// <summary>A Muralha erguida dentro do round simulado, que o terreno capturado não conhece, também segura.</summary>
    [Test]
    public void Simulator_KnowsTheWallRaisedInTheSameRound()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); var s = SimState.Capture(_units, _grid, 1, 1); s.Field.Add(new SimZone { Kind = SpellEffect.Barrier, X0 = 16, Y0 = 20, X1 = 19, Y1 = 23, Hp = 30, HpMax = 30, CasterIdx = 0, WallId = 1 }); var m = SimPush.Moves(s, 0, me.anchor, Def, 1).Single(); Assert.AreEqual((V(12, 20), 2, PushStop.Wall), (m.To, m.Crash, m.Stop));
        s.Units[1].Anchor = V(16, 20); m = SimPush.Moves(s, 0, me.anchor, Def, 1).Single(); Assert.AreEqual((V(20, 20), 0), (m.To, m.Crash), "em cima dela: cai"); Assert.AreEqual(8, s.Field.FreshUnder(V(14, 20), 4)); Assert.AreEqual(0, s.Field.FreshUnder(V(12, 20), 4));
    }

    // ------------------------------------------------------------------ fila

    [Test]
    public void Plan_PullThenStrike_HasNoWarning_AndTheAimSeesHimHere()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(12, 20), Team.Enemy); me.plannedSpells.Add(At(foe, Boosts(pull: 1))); me.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = foe }); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 0 }); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = 0 });
        var steps = PlanSimulator.Run(me, _units); Assert.IsNull(steps[0].Warning); Assert.AreEqual(1, steps[0].Pushes.Count); Assert.IsNull(steps[1].Warning, "já puxado, está ao alcance"); var bodies = PlanSimulator.BodiesAhead(me, _units, out int i); Assert.AreEqual(0, i); Assert.AreEqual(V(8, 20), bodies[1].Anchor); Assert.AreEqual(V(12, 20), foe.anchor, "a prévia não mexe em ninguém");
        me.plannedSpells[0] = At(foe); Assert.IsTrue(PlanSimulator.Run(me, _units)[1].Blocked, "empurrado, sai do alcance"); me.plannedSpells.Clear(); me.actionSequence.Clear(); Assert.IsFalse(PlanSimulator.HasPush(me)); Assert.AreEqual(V(12, 20), PlanSimulator.BodiesAhead(me, _units, out _)[1].Anchor);
    }

    [Test]
    public void Plan_CountsTheWallTheQueueRaisesFirst()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); me.plannedSpells.Add(new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Pillars, TargetTile = V(16, 20), Pieces = new List<Vector2Int> { V(16, 20) } }); me.plannedSpells.Add(At(foe)); for (int k = 0; k < 2; k++) me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = k });
        var m = PlanSimulator.Run(me, _units)[1].Pushes.Single(); Assert.AreEqual((V(12, 20), 2, PushStop.Wall), (m.To, m.Crash, m.Stop)); Assert.IsFalse(_grid.AnyWall);
    }

    /// <summary>A mira de verdade (PlanningController), sem cena, com os métodos que a tela chama.</summary>
    private object Screen(Unit me, string method, params object[] args) => Screen(me, -1, method, args);
    private object Screen(Unit me, int retarget, string method, params object[] args)
    {
        const BindingFlags P = BindingFlags.NonPublic | BindingFlags.Instance; var go = new GameObject("Plan"); go.SetActive(false); var pc = go.AddComponent<PlanningController>(); void Set(string f, object v) => typeof(PlanningController).GetField(f, P).SetValue(pc, v); object Call(string f, params object[] a) => typeof(PlanningController).GetMethod(f, P).Invoke(pc, a);
        Set("_grid", _grid); Set("_overlay", GroundOverlay.For(_grid)); Set("_allUnits", _units); Set("_controlled", me); Set("_retargetIdx", retarget);
        try { if (method == "MoveAim") Call("RefreshMoveZone"); if (method == "Zone") { Set("_pendingSpell", args[0]); Call("RefreshSpellZone"); return typeof(PlanningController).GetField("_attackable", P).GetValue(pc); } return Call(method, args); } finally { Object.DestroyImmediate(go); }
    }
    private static void Queue(Unit me, PlannedSpell ps) { me.plannedSpells.Add(ps); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = me.plannedSpells.Count - 1 }); }

    /// <summary>Dash e Passo do vento mirados depois de uma Rajada: a tela diz onde a regra vai parar, com a fera já no lugar novo.</summary>
    [TestCase("Leap", 10, 0, 10)] [TestCase("Leap", 16, 1, 8)] [TestCase("WindStep", 10, 0, 10)]
    public void Aim_OfTheJump_SeesTheFoeWhereTheGustLeavesHim(string spell, int foeX, int pull, int lands)
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(foeX, 20), Team.Enemy); me.plannedAnchor = me.anchor; Queue(me, At(foe, Boosts(pull: pull))); var def = SpellCatalog.Get(spell); var aim = V(spell == "Leap" ? 12 : 10, 20);
        var p = (DashPreview)Screen(me, "MoveSpellAim", def, me.anchor, aim, null, null); Assert.AreEqual(V(lands, 20), p.End, p.Label); var zone = (List<Vector2Int>)Screen(me, "Zone", def); Assert.IsTrue(zone.Contains(V(lands, 20))); Cast(me, me.plannedSpells[0]); Cast(me, new PlannedSpell { SpellId = spell, TargetTile = aim }); Assert.AreEqual(V(lands, 20), me.anchor, "na hora");
    }

    /// <summary>Andar depois da Rajada vê o lugar livre; trocar o destino de uma andada que vem antes dela ainda vê a fera ali.</summary>
    [Test]
    public void Aim_OfTheWalk_CountsOnlyTheGustsBeforeIt()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); me.plannedPath.Add(V(4, 21)); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = 0 }); Queue(me, At(foe)); me.plannedAnchor = V(4, 21);
        Assert.AreEqual(MovePreviewState.Ok, ((MovePreview)Screen(me, "MoveAim", V(4, 21), V(10, 20), 15)).State, "ela já não está ali"); Assert.AreEqual(MovePreviewState.Over, ((MovePreview)Screen(me, "MoveAim", V(4, 21), V(14, 20), 15)).State, "está aqui");
        Assert.AreEqual(MovePreviewState.Over, ((MovePreview)Screen(me, 0, "MoveAim", V(4, 20), V(10, 20), 15)).State, "antes da Rajada ela ainda está"); Assert.IsFalse(PlanSimulator.HasPush(me, 1)); Assert.IsTrue(PlanSimulator.HasPush(me, 2)); Assert.AreEqual(V(10, 20), PlanSimulator.BodiesAhead(me, _units, out _, 1)[1].Anchor);
    }

    /// <summary>Puxar, recuar e mirar de novo: a nota do clique mede onde ela vai estar, e a altura também é a de lá.</summary>
    [Test]
    public void Note_OutOfReach_MeasuresWhereTheFoeWillBe()
    {
        Map(m => m.props.Add(new PropPlacement("MossBoulder", 28, 20))); var me = Put("maga", V(12, 20), Team.Player); var foe = Put("Fera", V(27, 26), Team.Enemy); foe.TeleportTo(V(28, 20)); Assert.IsNotNull(_grid.PerchOf(foe.anchor, 4)); var ember = SpellCatalog.Get("Ember"); int reach = SpellResolver.Reach(me, ember); Assert.AreEqual(15, reach, "premissa");
        Queue(me, At(foe, Boosts(pull: 1, far: 1))); var where = (System.Func<Unit, Vector2Int>)Screen(me, "WhereAhead", -1); Assert.AreEqual(V(22, 20), where(foe), "puxada para fora do pedregulho"); var from = V(6, 20);
        Assert.IsNull(Screen(me, "FarNote", ember, from, where(foe), foe), "vão 13: alcança"); StringAssert.Contains("(19 > 13)", (string)Screen(me, "FarNote", ember, from, foe.anchor, foe), "onde ela está agora: longe, e dois patamares acima");
        Assert.AreEqual((reach, reach - 2), ((int)Screen(me, "SpellReachTo", ember, from, where(foe), foe), (int)Screen(me, "SpellReachTo", ember, from, foe.anchor, foe)));
    }

    // ------------------------------------------------------------------ IA

    private Unit Beast(string name, Vector2Int at, BeastRole role, int intel, params string[] grimoire)
    {
        var u = Put(name, at, Team.Enemy, intel); u.weaponId = "Claws"; u.ownerId = BeastAI.OwnerId; u.aiTier = 4; u.aiRole = (int)role; u.grimoire = grimoire.ToList(); u.stats.WIS = 8; u.stats.VIT = 8; u.currentHP = u.stats.MaxHP; u.currentMana = u.stats.MaxMana; u.currentStamina = u.stats.MaxStamina; return u;
    }
    private List<Cand> Winds(Unit beast, int tier = 4)
    {
        var s = SimState.Capture(_units, _grid, 1, 6); var cfg = AiConfig.From(Tuning.Get(), tier, false); var planner = new TeamPlanner(s, cfg); planner.SeedBaselines(); var l = new List<Cand>(); int i = _units.IndexOf(beast); planner.Gen.Generate(new SimPlan().Begin(s, i, s.Units[i].Posture), i, l, 256); return l.FindAll(c => c.Kind == CandKind.Spell && c.SpellId == "Gust");
    }
    private static bool With(List<Cand> l, SpellBoost b) => l.Exists(c => SpellBoosts.Level(c.Boosts, b) > 0);

    [Test]
    public void Beast_OnlyConsidersTheBoostsThatDoSomething()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 40, 30))); var hero = Put("herói", V(20, 20), Team.Player, 3); var mage = Beast("maga", V(10, 20), BeastRole.Caster, 9, "Gust"); var l = Winds(mage); Assert.IsNotEmpty(l, $"mana {mage.currentMana}, alcance {SpellResolver.Reach(mage, Def)}"); Assert.IsFalse(With(l, SpellBoosts.Hurricane), "ninguém atrás"); Assert.IsFalse(With(l, SpellBoosts.Pull), "ninguém aproveita"); Assert.IsTrue(With(l, SpellBoosts.StrongWind));
        int prior = l.Find(c => c.Boosts == 0).Prior; hero.TeleportTo(V(34, 30)); mage.TeleportTo(V(24, 30)); Assert.Greater(Winds(mage).Find(c => c.Boosts == 0).Prior, prior, "com uma árvore atrás dele vale mais"); hero.TeleportTo(V(20, 20)); mage.TeleportTo(V(10, 20));
        Put("escudeiro", V(25, 20), Team.Player, 3); Assert.IsTrue(With(Winds(mage), SpellBoosts.Hurricane));
        var brute = Beast("bruto", V(4, 40), BeastRole.Brute, 3, "Fury"); int reach = brute.EffectiveAttackRange + brute.EffectiveMoveStep; hero.TeleportTo(V(34, 40)); mage.TeleportTo(V(24, 40)); brute.TeleportTo(V(34 - 3 - reach - 2, 40)); Assert.IsTrue(With(Winds(mage), SpellBoosts.Pull), "puxado, o bruto chega nele"); brute.TeleportTo(V(34 - 3 - reach, 40)); Assert.IsFalse(With(Winds(mage), SpellBoosts.Pull), "o bruto já chegava");
    }

    [Test]
    public void Brute_UsesItOnlyForTheBump_OrToPull()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 40, 30))); var hero = Put("herói", V(20, 20), Team.Player, 3); var brute = Beast("bruto", V(12, 20), BeastRole.Brute, 9, "Gust"); int reach = brute.EffectiveAttackRange; brute.TeleportTo(V(12, 10)); hero.TeleportTo(V(15 + reach + 5, 10)); Assert.LessOrEqual(reach + 5, SpellResolver.Reach(brute, Def)); Assert.IsEmpty(Winds(brute), "no campo aberto e longe demais para puxar até o golpe: bate, não venta"); hero.TeleportTo(V(35, 30)); brute.TeleportTo(V(26, 30)); Assert.IsNotEmpty(Winds(brute), "contra a árvore vale");
        hero.TeleportTo(V(15 + reach + 2, 10)); brute.TeleportTo(V(12, 10)); var l = Winds(brute); Assert.IsTrue(With(l, SpellBoosts.Pull), "puxado, entra no alcance da garra");
    }

    [Test]
    public void Beast_ThrowsTheHeroAgainstTheTree()
    {
        Map(m => m.props.Add(new PropPlacement("GiantTree", 25, 20))); var hero = Put("herói", V(20, 20), Team.Player, 3); hero.stats.VIT = 6; hero.stats.WIS = 2; hero.currentHP = hero.stats.MaxHP; var mage = Beast("maga", V(10, 20), BeastRole.Caster, 9, "Gust");
        var cfg = AiConfig.From(Tuning.Get(), 4, false); cfg.NodeBudget = 500; var ai = new AiDirector(SimState.Capture(_units, _grid, 1, 6), cfg); ai.RunSync(); var plan = ai.Result.First(p => p.UnitId == UnitRegistry.GetId(mage)); string text = string.Join(", ", Enumerable.Range(0, plan.Count).Select(i => $"{plan.Actions[i].Type} {plan.Actions[i].SpellId} {plan.Actions[i].Boosts}"));
        Assert.IsTrue(Enumerable.Range(0, plan.Count).Any(i => plan.Actions[i].SpellId == "Gust"), text);
    }

    // ------------------------------------------------------------------ incrementos: custo, rede e desenho

    [Test]
    public void Boosts_CostLevelsAndWire()
    {
        Assert.AreEqual((2, 1, 1), (SpellBoosts.Cost(Def, SpellBoosts.Hurricane), SpellBoosts.Cost(Def, SpellBoosts.Pull), SpellBoosts.Cost(Def, SpellBoosts.StrongWind))); Assert.AreEqual((1, 1, 2), (SpellBoosts.MaxLevel(Def, SpellBoosts.Hurricane), SpellBoosts.MaxLevel(Def, SpellBoosts.Pull), SpellBoosts.MaxLevel(Def, SpellBoosts.StrongWind)));
        int all = Boosts(1, 1, 2); Assert.AreEqual(6, SpellBoosts.Apply(Def, all).ManaPart); Assert.AreEqual(all, SpellBoosts.Clamp(Def, Boosts(3, 3, 3))); int packed = 0; for (int i = 0; i < SpellBoosts.All.Length; i++) packed = SpellBoosts.WithLevel(packed, SpellBoosts.All[i], i % 4); for (int i = 0; i < SpellBoosts.All.Length; i++) Assert.AreEqual(i % 4, SpellBoosts.Level(packed, SpellBoosts.All[i]), "níveis não se misturam");
        foreach (var s in SpellCatalog.All()) foreach (var b in SpellBoosts.All) if (SpellBoosts.MaxLevel(s, b) > 0) { Assert.IsNotEmpty(SpellBoosts.Name(s, b), s.id); Assert.IsNotNull(Resources.Load<Texture2D>("UI/Icons/" + SpellBoosts.IconName(s, b)), $"{s.id}: {SpellBoosts.IconName(s, b)}"); }
        foreach (var id in new[] { "Fury", "StoneSkin", "Curve", "MagicShield", "Flow", "Explosion", "WaterJet", "StoneShard", "Rampart" }) Assert.IsNotNull(SpellBoosts.ElementOf(SpellCatalog.Get(id)), id);
        Map(); var me = Put("maga", V(4, 20), Team.Player); var foe = Put("Fera", V(10, 20), Team.Enemy); me.plannedSpells.Add(At(foe, all)); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 0 }); var to = Put("cópia", V(30, 30), Team.Player); UnitPlanWire.ApplyToUnit(JsonUtility.FromJson<UnitPlanWire>(JsonUtility.ToJson(UnitPlanWire.FromUnit(me))), to); Assert.AreEqual(all, to.plannedSpells[0].Boosts);
        Assert.AreEqual(all, DraftWire.ToDraft(JsonUtility.FromJson<DraftWire>(JsonUtility.ToJson(DraftWire.FromDraft(PlanDraft.FromUnit(me)))), 1).Blocks[0].Boosts); Assert.AreEqual(15, NetProtocol.Version);
    }
}
