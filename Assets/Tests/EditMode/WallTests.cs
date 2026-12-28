// WallTests.cs — a Muralha redesenhada pelo Marcus em 2026-12-26: formatos, quem sobe e quem sai, andar em cima, empurrar, explodir, dano, tempo, rede e simulador.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class WallTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field;
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); SpellResolver.NoDodge = false; SpellResolver.DeferPushes = false; SpellResolver.WallBlocks.Clear(); SpellResolver.NextWallId = 0; _field = new SpellField(); SpellField.Current = _field; }
    [TearDown]
    public void TearDown()
    {
        SpellResolver.WallBlocks.Clear(); SpellResolver.PendingPushes.Clear(); UnitRegistry.Clear(); SpellField.Current = null; foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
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
    private Unit Put(string name, Vector2Int at, Team team, int intel = 6, int fp = 4, string weapon = "IronSword")
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = weapon; u.stats = new UnitStatBlock { STR = 6, VIT = 6, DEX = 6, AGI = 3, INT = intel, WIS = 0, Footprint = fp }.ToAttributeStats();
        u.Init(_grid, at, Color.white, ""); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u); u.currentHP = u.stats.MaxHP; return u;
    }
    private static int Boost(SpellBoost b, int level) => SpellBoosts.WithLevel(0, b, level);
    private string Cast(Unit me, PlannedSpell ps) => string.Join("\n", SpellResolver.Resolve(me, ps, _units, _grid, _field));
    private string Raise(Unit me, WallAct act, params Vector2Int[] at) => RaiseWith(me, act, 0, at);
    private string RaiseWith(Unit me, WallAct act, int boosts, params Vector2Int[] at) => Cast(me, new PlannedSpell { SpellId = "Rampart", Boosts = boosts, TargetTile = at[0], WallAct = (int)act, Pieces = act == WallAct.Ring ? null : at.ToList() });
    private static PlannedSpell Again(WallAct act, int id, int dir = 0) => new PlannedSpell { SpellId = "Rampart", WallAct = (int)act, WallId = id, WallDir = dir };
    private static List<Vector2Int> Blocks() => SpellResolver.WallBlocks.Select(b => b.Cell).ToList();
    private int[] Heights() { var h = new int[W * H]; for (int x = 0; x < W; x++) for (int y = 0; y < H; y++) h[y * W + x] = _grid.GetHeight(x, y); return h; }
    private int Hash() => _grid.MixTerrainHash(14695981039346656037UL, 1099511628211UL).GetHashCode();

    /// <summary>O que nunca pode acontecer depois de qualquer ação da Muralha.</summary>
    private void Sane(string what)
    {
        foreach (var u in _units)
        {
            if (u.IsDead) continue; int fp = u.stats.Footprint;
            Assert.AreEqual(SqueezeRule.FitFull, _grid.MoveFit(u.anchor, fp), $"{what}: {u.unitName} em {u.anchor} não está num lugar inteiro");
            foreach (var o in _units) if (o != u && !o.IsDead) Assert.IsFalse(GridManager.FootprintsOverlap(u.anchor, fp, o.anchor, o.stats.Footprint), $"{what}: {u.unitName} e {o.unitName} no mesmo lugar");
        }
        foreach (var b in SpellResolver.WallBlocks)
        {
            CollectionAssert.AreEquivalent(SpellResolver.BlockCells(b.x, b.y), b.zone.Cells, what); Assert.AreEqual(b.hp, b.zone.Hp, what);
            foreach (var c in SpellResolver.BlockCells(b.x, b.y)) { Assert.AreSame(b, _grid.WallAt(c), what); Assert.AreEqual(_grid.GetHeight(b.x, b.y), _grid.GetHeight(c.x, c.y), what + ": topo plano"); }
        }
        Assert.AreEqual(SpellResolver.WallBlocks.Count, _field.Zones.Count(z => z.Kind == SpellEffect.Barrier), what);
    }

    // ------------------------------------------------------------------ contas

    [TestCase(0, 3)] [TestCase(1, 3)] [TestCase(8, 9)] [TestCase(17, 15)] [TestCase(30, 15)]
    public void Numbers_FollowIntelligence_AndTheSimulatorAgrees(int intel, int blocks)
    {
        Map(); var u = Put("maga", V(10, 10), Team.Player, intel); var s = SpellCatalog.Get("Rampart"); int i = Mathf.FloorToInt(u.stats.INT);
        Assert.AreEqual(blocks, SpellResolver.WallPieces(u, s)); Assert.AreEqual(blocks + 4, SpellResolver.WallPieces(u, SpellBoosts.Apply(s, Boost(SpellBoost.Pieces, 2))));
        var strong = SpellBoosts.Apply(s, Boost(SpellBoost.Power, 2)); Assert.AreEqual((20 + 4 * i) * 2, SpellResolver.WallHp(u, strong)); Assert.AreEqual(blocks, SpellResolver.WallPieces(u, strong), "Potência é só vida"); Assert.AreEqual(2 + i, SpellResolver.WallCrush(u));
        foreach (var d in new[] { s, strong }) { Assert.AreEqual(SpellResolver.WallPieces(u, d), SimRules.WallPieces(u.stats.INT, d)); Assert.AreEqual(SpellResolver.WallHp(u, d), SimRules.WallHp(u.stats.INT, d)); }
        Assert.AreEqual(3, s.ticksBase); Assert.AreEqual(2, s.durationRounds);
    }

    [Test]
    public void Ring_ClosesAroundTheBody_AndSharesTheLifeWhenBlocksAreFew()
    {
        CollectionAssert.AreEqual(new[] { V(6, 6), V(10, 6), V(14, 6), V(6, 10), V(14, 10), V(6, 14), V(10, 14), V(14, 14) }, WallPlan.Ring(V(10, 10)));
        Assert.AreEqual(V(10, 10), WallPlan.RingCenter(V(10, 10), 4)); Assert.AreEqual(V(10, 10), WallPlan.RingCenter(V(10, 10), 3)); Assert.AreEqual(V(9, 9), WallPlan.RingCenter(V(10, 10), 2)); Assert.AreEqual(V(9, 9), WallPlan.RingCenter(V(10, 10), 1));
        Assert.AreEqual(15, WallPlan.BlockHp(40, (int)WallAct.Ring, 3)); Assert.AreEqual(40, WallPlan.BlockHp(40, (int)WallAct.Ring, 8)); Assert.AreEqual(40, WallPlan.BlockHp(40, (int)WallAct.Line, 3));
        Map(); var me = Put("maga", V(4, 20), Team.Player, 0); var foe = Put("fera", V(12, 20), Team.Enemy); int life = foe.currentHP; string log = Cast(me, new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Ring, TargetTile = V(12, 20), TargetUnit = foe });
        Assert.AreEqual(8, SpellResolver.WallBlocks.Count, log); Assert.AreEqual(20 * 3 / 8, SpellResolver.WallBlocks[0].hp); Assert.AreEqual(V(12, 20), foe.anchor); Assert.AreEqual(life, foe.currentHP); Sane("anel");
        Assert.AreEqual(1, _grid.GetMoveDistances(foe.anchor, 12, 4).Count, "preso: só o próprio lugar");
    }

    [Test]
    public void Ring_FollowsTheTarget_WhileInReach_ElseStaysWhereItWasPlanned()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 6); var foe = Put("fera", V(14, 20), Team.Enemy); var ps = new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Ring, TargetTile = V(14, 20), TargetUnit = foe };
        foe.TeleportTo(V(14, 26)); Cast(me, ps); Assert.Contains(V(10, 22), Blocks()); Assert.AreEqual(V(14, 26), foe.anchor);
        SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks)); foe.TeleportTo(V(48, 40)); Cast(me, ps); Assert.Contains(V(10, 16), Blocks());
    }

    // ------------------------------------------------------------------ subir

    [Test]
    public void Raising_LiftsAllies_ShovesFoes_AndSkipsWhatHasNoRoom()
    {
        Map(m => { m.props.Add(new PropPlacement("SmallRock", 25, 21)); for (int y = 0; y < H; y++) m.heights[m.Flat(17, y)] = 4; });
        var me = Put("maga", V(4, 20), Team.Player, 12); var ally = Put("aliado", V(12, 20), Team.Player); var foe = Put("fera", V(20, 21), Team.Enemy); int a = ally.currentHP, f = foe.currentHP; var before = Heights();
        string log = Raise(me, WallAct.Line, V(12, 20), V(16, 20), V(20, 20), V(24, 20), V(28, 20)); CollectionAssert.AreEqual(new[] { V(12, 20), V(16, 20), V(20, 20), V(28, 20) }, Blocks(), log); Sane("linha");
        Assert.AreEqual(V(12, 20), ally.anchor); Assert.AreEqual(4, _grid.WallUnder(ally.anchor, 4) / 4); Assert.AreEqual(a, ally.currentHP); Assert.AreEqual(0, _grid.WallUnder(foe.anchor, 4)); Assert.AreEqual(SpellResolver.WallCrush(me), f - foe.currentHP);
        Assert.AreEqual(3 + SpellResolver.WallHeight(me), _grid.GetHeight(12, 20)); Assert.AreEqual(4 + SpellResolver.WallHeight(me), _grid.GetHeight(16, 20), "sobe a partir do ponto mais alto"); Assert.AreEqual(3, _grid.GroundHeight(16, 20)); Assert.AreEqual(4, _grid.GroundHeight(17, 20));
        SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks)); CollectionAssert.AreEqual(before, Heights(), "o chão volta igual"); Assert.AreEqual(V(12, 20), ally.anchor); Assert.AreEqual(a, ally.currentHP, "descer não machuca"); Sane("caiu");
    }

    [Test]
    public void Raising_UnderTheCaster_AndTwoAlliesOnOneBlock()
    {
        Map(); var me = Put("maga", V(20, 20), Team.Player, 8); var small = Put("um", V(26, 20), Team.Player, 6, 2); var other = Put("dois", V(26, 22), Team.Player, 6, 3); var big = Put("grande", V(33, 20), Team.Player, 6, 5); int life = big.currentHP;
        string log = Raise(me, WallAct.Pillars, V(21, 21), V(26, 20), V(34, 20)); Sane("aliados"); Assert.AreEqual(3, SpellResolver.WallBlocks.Count, log); Assert.AreEqual(V(21, 21), me.anchor, "encaixa no bloco"); Assert.AreEqual(V(26, 20), small.anchor, "id menor fica");
        Assert.AreEqual(0, _grid.WallUnder(other.anchor, 3), "sem lugar em cima, sai para o lado"); Assert.AreEqual(0, _grid.WallUnder(big.anchor, 5), "5×5 não cabe num bloco"); Assert.AreEqual(life, big.currentHP);
    }

    [Test]
    public void QueuedWalks_FollowWhoWasMoved()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 8); var foe = Put("fera", V(16, 20), Team.Enemy); foe.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(16, 30) }); Raise(me, WallAct.Pillars, V(16, 20));
        var d = foe.anchor - V(16, 20); Assert.AreNotEqual(Vector2Int.zero, d); Assert.AreEqual(V(16, 30) + d, foe.queue[0].Dest);
    }

    // ------------------------------------------------------------------ andar em cima e descer

    [Test]
    public void FromTheTop_EveryBodyStepsDown_AnySide_AtNoExtraCost([Values(1, 2, 3, 4)] int fp, [Values(true, false)] bool squeeze)
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 8); var ally = Put("aliado", V(24, 20), Team.Player, 6, fp); var T = Tuning.Get(); bool was = T.squeezeEnabled; T.squeezeEnabled = squeeze;
        try
        {
            Raise(me, WallAct.Pillars, V(24, 20)); Assert.AreEqual(fp * fp, _grid.WallUnder(ally.anchor, fp)); var from = ally.anchor; var d = _grid.GetMoveDistances(from, 9, fp);
            foreach (var to in new[] { V(24 - fp, 20), V(28, 20), V(24, 20 - fp), V(24, 24), V(24 - fp, 20 - fp), V(28, 24), V(28, 20 - fp), V(24 - fp, 24) })
            {
                Assert.IsTrue(d.ContainsKey(to), $"desce até {to}"); var r = _grid.GetMoveRoute(from, to, fp, 9); Assert.IsNotNull(r); Assert.AreEqual(d[to], r.Count); Assert.AreEqual(0, _grid.MoveGaps(from, to, fp)); Assert.IsNull(_grid.GetMoveRoute(to, from, fp, 9), "e não sobe de volta");
            }
            foreach (var a in d.Keys) Assert.IsTrue(_grid.IsAnchorInBounds(a, fp), $"para inteiro em {a}");
            foreach (var kv in _grid.GetMoveDistances(V(18, 20), 12, fp)) Assert.AreEqual(0, _grid.WallUnder(kv.Key, fp), "do chão ninguém entra");
        }
        finally { T.squeezeEnabled = was; }
    }

    [Test]
    public void OnTop_WalksFromBlockToBlock_EvenOverAStep_ButNotAcrossAGap()
    {
        Map(m => { for (int x = 28; x < W; x++) for (int y = 0; y < H; y++) m.heights[m.Flat(x, y)] = 6; }); var me = Put("maga", V(20, 20), Team.Player, 17); Raise(me, WallAct.Line, V(20, 20), V(24, 20), V(28, 20), V(32, 20)); Sane("degrau");
        Assert.AreEqual(3, _grid.GetHeight(28, 20) - _grid.GetHeight(27, 20)); var up = _grid.GetMoveRoute(V(20, 20), V(32, 20), 4, 12); Assert.IsNotNull(up, "sobe o degrau dentro da mesma parede"); Assert.IsNotNull(_grid.GetMoveRoute(V(32, 20), V(20, 20), 4, 12));
        foreach (var a in up) Assert.AreEqual(16, _grid.WallUnder(a, 4), "por cima"); SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks));
        me.TeleportTo(V(8, 20)); Raise(me, WallAct.Pillars, V(8, 20), V(13, 20)); Assert.IsNull(_grid.GetMoveRoute(V(8, 20), V(13, 20), 4, 20), "vão de 1 célula já separa os pilares");
    }

    [TestCase(6, 11)] [TestCase(3, 13)]
    public void Wall_IsNeverAStairToTheTopOfARidge(int ground, int intel)
    {
        int ridge = ground == 6 ? 13 : 13; Map(m => { for (int i = 0; i < m.heights.Length; i++) m.heights[i] = ground; Ridge(m, 24, 18, 29, 26, ridge); }); var me = Put("maga", V(20, 20), Team.Player, ground == 6 ? 0 : 24 + intel);
        Raise(me, WallAct.Pillars, V(20, 20)); Assert.LessOrEqual(Mathf.Abs(ridge - _grid.GetHeight(20, 20)), 2, "o degrau seria baixo"); Assert.IsNull(_grid.GetMoveRoute(V(20, 20), V(24, 20), 4, 12)); Assert.IsNull(_grid.GetRoute(V(20, 20), V(24, 20), 4, 12));
        var sim = new SimTerrain(_grid); foreach (var a in _grid.GetMoveDistances(V(20, 20), 10, 4).Keys) Assert.IsFalse(a.x + 4 > 24 && a.x < 30 && a.y + 4 > 18 && a.y < 27, $"crista em {a}"); CollectionAssert.AreEquivalent(_grid.GetMoveDistances(V(20, 20), 10, 4).Keys, sim.ReachableMove(V(20, 20), 10, 4));
        SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks)); Sane("caiu"); Assert.AreEqual(ground, _grid.GetHeight(me.anchor.x, me.anchor.y));
    }

    [Test]
    public void NobodyEnters_ByDash_Shove_OrFromATableAtTheSameHeight_OnlyFromTheSky()
    {
        Map(m => { for (int y = 0; y < H; y++) for (int x = 30; x < W; x++) m.heights[m.Flat(x, y)] = 11; }); var me = Put("maga", V(16, 20), Team.Player, 8); var high = Put("mesa", V(30, 20), Team.Player); Raise(me, WallAct.Line, V(22, 20), V(26, 20)); int top = _grid.GetHeight(26, 20); Assert.LessOrEqual(Mathf.Abs(top - 11), 2);
        Assert.IsTrue(_grid.WallBars(V(30, 20), V(29, 20), 4)); foreach (var a in _grid.GetMoveDistances(V(30, 20), 8, 4).Keys) Assert.AreEqual(0, _grid.WallUnder(a, 4)); foreach (var a in _grid.GetReachableAnchors(V(30, 20), 8, 4, null)) Assert.AreEqual(0, _grid.WallUnder(a, 4));
        var world = new GameDashWorld(me, _units, _grid, _field); Assert.IsFalse(world.CellFree(V(22, 20), 4)); Assert.IsTrue(new GameDashWorld(high, _units, _grid, _field).CellFree(V(32, 20), 4));
        Cast(me, new PlannedSpell { SpellId = "WindStep", TargetTile = V(22, 20) }); Assert.AreEqual(V(22, 20), me.anchor); Assert.AreEqual(16, _grid.WallUnder(me.anchor, 4), "o Passo do vento cai em cima");
    }

    // ------------------------------------------------------------------ empurrar

    [Test]
    public void Push_CarriesWhoIsOnTop_EvenWithAFoeGluedInFront()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 10); var ally = Put("aliado", V(20, 20), Team.Player); var foe = Put("fera", V(24, 20), Team.Enemy); Raise(me, WallAct.Pillars, V(20, 20)); var b = SpellResolver.WallBlocks[0]; b.hp = b.zone.Hp = 17; int rounds = b.roundsLeft, f = foe.currentHP, a = ally.currentHP; int id = b.wallId;
        string log = Cast(me, Again(WallAct.Push, id, 0)); Sane("empurrou"); Assert.AreEqual(V(23, 20), b.Cell, log); Assert.AreEqual(V(23, 20), ally.anchor, "vai junto"); Assert.AreEqual(V(27, 20), foe.anchor, "arrastado"); Assert.AreEqual(SpellResolver.WallCrush(me), f - foe.currentHP); Assert.AreEqual(a, ally.currentHP);
        Assert.AreEqual(17, b.hp); Assert.AreEqual(rounds, b.roundsLeft); Assert.AreEqual(3, _grid.GetHeight(20, 20)); Assert.AreEqual(3, _grid.GetHeight(22, 23)); Assert.Greater(_grid.GetHeight(26, 23), 5);
    }

    [TestCase(29, 3)] [TestCase(26, 2)] [TestCase(25, 1)] [TestCase(24, 0)]
    public void Push_StopsBeforeWhatDoesNotMove_AndTheWholeWallStaysTogether(int rock, int cells)
    {
        Map(m => m.props.Add(new PropPlacement("SmallRock", rock, 25))); var me = Put("maga", V(12, 20), Team.Player, 10); var friend = Put("amigo", V(24, 20), Team.Player); int life = friend.currentHP; Raise(me, WallAct.Line, V(20, 16), V(20, 20), V(20, 24)); int id = SpellResolver.NextWallId;
        string log = Cast(me, Again(WallAct.Push, id, 0)); Sane("parou"); CollectionAssert.AreEquivalent(new[] { V(20 + cells, 16), V(20 + cells, 20), V(20 + cells, 24) }, Blocks(), log); Assert.AreEqual(V(24 + cells, 20), friend.anchor); Assert.AreEqual(life, friend.currentHP, "aliado é arrastado sem dano");
    }

    [Test]
    public void Push_RingDragsThePrisoner_AndNobodyEndsOnAnotherWall()
    {
        Map(); var me = Put("maga", V(8, 20), Team.Player, 17); var foe = Put("fera", V(18, 20), Team.Enemy); Cast(me, new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Ring, TargetTile = V(18, 20), TargetUnit = foe }); int ring = SpellResolver.NextWallId; Cast(me, Again(WallAct.Push, ring, 2)); Sane("anel"); Assert.AreEqual(V(18, 23), foe.anchor); Assert.AreEqual(1, _grid.GetMoveDistances(foe.anchor, 9, 4).Count, "continua preso");
        var tiny = Put("rato", V(33, 10), Team.Enemy, 6, 3); Raise(me, WallAct.Pillars, V(29, 10)); int a = SpellResolver.NextWallId; Put("outra", V(44, 10), Team.Player, 17); Raise(_units[3], WallAct.Pillars, V(36, 10)); me.TeleportTo(V(24, 10)); Cast(me, Again(WallAct.Push, a, 0)); Sane("corredor"); Assert.AreEqual(0, _grid.WallUnder(tiny.anchor, 3), "não vai parar em cima da outra parede");
    }

    [Test]
    public void Reuse_NeedsYourOwnStandingWall_InReach()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 6); var other = Put("outra", V(12, 26), Team.Player, 6); Raise(me, WallAct.Pillars, V(18, 20)); int id = SpellResolver.NextWallId; var at = V(18, 20);
        StringAssert.Contains("não é sua", Cast(other, Again(WallAct.Push, id))); StringAssert.Contains("já caiu", Cast(me, Again(WallAct.Burst, 99))); me.TeleportTo(V(51, 43)); StringAssert.Contains("fora do alcance", Cast(me, Again(WallAct.Burst, id))); CollectionAssert.AreEqual(new[] { at }, Blocks());
        var ps = Again(WallAct.Burst, id); Assert.AreEqual(3, ps.Def.ticksBase); Assert.AreEqual("Explodir a Muralha", ps.Name); Assert.AreEqual("Muralha em anel", new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Ring }.Name);
    }

    // ------------------------------------------------------------------ explodir

    [Test]
    public void Burst_HurtsEachTouchingFoeOnce_AndAlliesLandUnharmed()
    {
        Map(); var me = Put("maga", V(10, 20), Team.Player, 10); var ally = Put("aliado", V(20, 20), Team.Player); Raise(me, WallAct.Line, V(20, 20), V(24, 20)); var glued = Put("colada", V(22, 24), Team.Enemy); var near = Put("na ponta", V(28, 20), Team.Enemy); var far = Put("a duas", V(20, 14), Team.Enemy); int g = glued.currentHP, n = near.currentHP, f = far.currentHP, a = ally.currentHP;
        string log = Cast(me, Again(WallAct.Burst, SpellResolver.NextWallId)); Assert.AreEqual(0, SpellResolver.WallBlocks.Count, log); Assert.AreEqual(SpellResolver.WallCrush(me), g - glued.currentHP, "encostada nos dois blocos, leva uma vez"); Assert.AreEqual(SpellResolver.WallCrush(me), n - near.currentHP); Assert.AreEqual(f, far.currentHP); Assert.AreEqual(a, ally.currentHP); Assert.AreEqual(3, _grid.GetHeight(20, 20)); Sane("explodiu");
    }

    // ------------------------------------------------------------------ dano, elemento e tiro

    [Test]
    public void Elements_AirTriples_EarthMends_AndTheHeatWalksWithTheBlock()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 10); Raise(me, WallAct.Line, V(20, 20), V(24, 20)); var b = SpellResolver.WallBlocks[0]; int full = b.hp; var c = V(20, 20);
        _grid.Hit(c, 5, new[] { SpellElement.Air }); Assert.AreEqual(full - 15, b.hp); _grid.Hit(c, 5, new[] { SpellElement.Earth }); Assert.AreEqual(full - 10, b.hp); _grid.Hit(c, 90, new[] { SpellElement.Earth }); Assert.AreEqual(full, b.hp, "conserta até a vida cheia");
        _grid.Hit(c, 4, new[] { SpellElement.Fire }); Assert.AreEqual(12, _grid.GuessHits(new[] { c }, 4, new[] { SpellElement.Water })[0].Damage); Cast(me, Again(WallAct.Push, b.wallId, 2)); _grid.Hit(b.Cell, 4, new[] { SpellElement.Water }); Assert.AreEqual(full - 16, b.hp, "fogo, empurrão, água: racha");
        _grid.Hit(b.Cell, 4, new[] { SpellElement.Fire }); SpellResolver.EndRoundWalls(_units, _grid, _field); int left = b.hp; _grid.Hit(b.Cell, 4, new[] { SpellElement.Water }); Assert.AreEqual(left - 4, b.hp, "esfriou no fim do round"); Assert.AreEqual(b.hp, b.zone.Hp);
        var area = SpellResolver.CellsOfPieces(Blocks()); int other = SpellResolver.WallBlocks[1].hp; Assert.AreEqual(2, _grid.HitCells(area, 3, perBlockFlat: true).Count); Assert.AreEqual(other - 3, SpellResolver.WallBlocks[1].hp, "magia em área: uma vez por bloco");
        Assert.IsTrue(_grid.BlockInfo(b.Cell, out string name, out int hp, out int max)); Assert.AreEqual("a Muralha", name); Assert.AreEqual(b.hp, hp); Assert.AreEqual(full, max);
        var r = _grid.Hit(b.Cell, 9999); Assert.IsTrue(r.Destroyed); StringAssert.Contains("derruba a Muralha", GridManager.Describe(r, "x")); Assert.AreEqual(1, SpellResolver.WallBlocks.Count); Sane("quebrou");
    }

    [Test]
    public void Shots_StopOnTheWall_AndHurtIt_ButWhoIsOnTopShootsOver()
    {
        Map(); var me = Put("maga", V(8, 20), Team.Player, 12); var archer = Put("arqueiro", V(8, 26), Team.Player, 3, 4, "LongBow"); var foe = Put("fera", V(24, 20), Team.Enemy); var foe2 = Put("fera 2", V(24, 26), Team.Enemy); Raise(me, WallAct.Line, V(18, 20), V(18, 24), V(18, 28)); var b = SpellResolver.WallBlocks[0]; int hp = b.hp, life = foe.currentHP;
        string log = Cast(me, new PlannedSpell { SpellId = "Ember", TargetUnit = foe, TargetTile = foe.anchor }); Assert.AreEqual(hp - SpellResolver.ObjectDamage(me), b.hp, log); Assert.AreEqual(life, foe.currentHP); StringAssert.Contains("Muralha", log);
        int sum = SpellResolver.WallBlocks.Sum(x => x.hp), l2 = foe2.currentHP; BattleRng.Seed(3); log = AttackResolver.ResolveAttack(archer, new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = foe2, TargetTile = foe2.anchor }, _units); Assert.Less(SpellResolver.WallBlocks.Sum(x => x.hp), sum, log); Assert.AreEqual(l2, foe2.currentHP);
        archer.TeleportTo(V(18, 24)); Assert.AreEqual(16, _grid.WallUnder(archer.anchor, 4)); Assert.IsNull(ShotLine.Blocked(_grid, archer.anchor, 4, foe2.anchor, 4), "a própria parede não atrapalha"); Assert.IsNull(ShotLine.Blocked(_grid, foe2.anchor, 4, archer.anchor, 4));
        me.TeleportTo(V(18, 20)); Assert.IsNull(ShotLine.Blocked(_grid, V(18, 20), 4, V(18, 24), 4));
    }

    [Test]
    public void Wall_CanBeAimed_AndTheLabelTellsLifeAndDamage()
    {
        Map(); var me = Put("maga", V(8, 20), Team.Player, 12); Raise(me, WallAct.Pillars, V(18, 20)); var ps = new PlannedSpell { SpellId = "Gust", TargetTile = V(19, 21) - V(2, 2) }; Assert.IsTrue(SpellResolver.ObjectAim(me, ps, out var face, out var held)); Assert.IsNull(held); Assert.AreEqual(18, face.x);
        var p = PlanSimulator.SpellAim(ps.Def, me, me.anchor, ps.TargetTile, -1, PlanPreview.Bodies(_units, me, out int i), i, false); int hp = SpellResolver.WallBlocks[0].hp; Assert.IsTrue(p.Good, p.Label); StringAssert.Contains("Muralha", p.Label); StringAssert.Contains($"{hp}/{hp}", p.Label); StringAssert.Contains((SpellResolver.ObjectDamage(me) * 3).ToString(), p.Label);
        Cast(me, ps); Assert.AreEqual(hp - 3 * SpellResolver.ObjectDamage(me), SpellResolver.WallBlocks[0].hp);
    }

    // ------------------------------------------------------------------ tempo e espinhos

    [Test]
    public void Time_TwoFullRoundsAfterTheOneItRises_PlusDuration([Values(0, 1, 2)] int more)
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); RaiseWith(me, WallAct.Pillars, Boost(SpellBoost.Effect, more), V(20, 20)); var before = me.anchor; for (int i = 0; i < 2 + more; i++) { SpellResolver.EndRoundWalls(_units, _grid, _field); Assert.AreEqual(1, SpellResolver.WallBlocks.Count, $"fim de round {i + 1}"); }
        var log = SpellResolver.EndRoundWalls(_units, _grid, _field); Assert.AreEqual(0, SpellResolver.WallBlocks.Count); Assert.AreEqual(0, _field.Zones.Count); Assert.AreEqual(1, log.Count); Assert.AreEqual(3, _grid.GetHeight(21, 21)); Assert.IsFalse(_grid.AnyWall);
    }

    [Test]
    public void Spikes_HurtWhoIsGlued_AtTheEndOfTheRound_AndWhoIsShovedAgainstIt()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); RaiseWith(me, WallAct.Line, Boost(SpellBoost.Element, 2), V(20, 20), V(24, 20)); var glued = Put("colada", V(22, 24), Team.Enemy); var ally = Put("aliada", V(22, 16), Team.Player); var far = Put("longe", V(30, 20), Team.Enemy); int g = glued.currentHP, a = ally.currentHP, f = far.currentHP;
        SpellResolver.EndRoundWalls(_units, _grid, _field); Assert.AreEqual(2, g - glued.currentHP, "uma vez, mesmo nos dois blocos"); Assert.AreEqual(a, ally.currentHP); Assert.AreEqual(f, far.currentHP);
        far.TeleportTo(V(29, 20)); f = far.currentHP; var wind = Put("vento", V(38, 20), Team.Player, 9); int hp = SpellResolver.WallBlocks[1].hp; string log = Cast(wind, new PlannedSpell { SpellId = "Gust", TargetUnit = far, TargetTile = far.anchor }); int hurt = f - far.currentHP; Assert.AreEqual(V(28, 20), far.anchor, log); far.currentHP = 999; far.anchor = V(28, 20); int again = far.currentHP; Cast(wind, new PlannedSpell { SpellId = "Gust", TargetUnit = far, TargetTile = far.anchor }); Assert.AreEqual(hurt + 1, again - far.currentHP, "sem andar nada também fura, e falta mais uma casa para a batida");
    }

    // ------------------------------------------------------------------ mapa, rede e fila

    [Test]
    public void Expansion_KeepsTheWallAndTheGroundUnderIt()
    {
        Map(m => { for (int y = 0; y < H; y++) m.heights[m.Flat(13, y)] = 4; }); var me = Put("maga", V(20, 20), Team.Player, 8); Raise(me, WallAct.Pillars, V(12, 20)); var b = SpellResolver.WallBlocks[0]; me.queue.Add(new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "Rampart", TargetTile = V(30, 30), Pieces = new List<Vector2Int> { V(30, 30) } } }); me.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(22, 20) });
        var scout = Put("batedor", V(1, 1), Team.Player); Assert.IsTrue(MapExpansion.ExpandIfNeeded(_grid, _units, null)); var off = scout.anchor - V(1, 1); Assert.Greater(off.x, 0); Assert.Greater(off.y, 0); Assert.AreEqual(V(12, 20) + off, b.Cell); Sane("cresceu"); Assert.AreEqual(V(30, 30) + off, me.queue[0].Spell.Pieces[0]); Assert.AreEqual(V(30, 30) + off, me.queue[0].Spell.TargetTile); Assert.AreEqual(V(22, 20) + off, me.queue[1].Dest);
        Assert.AreEqual(4, _grid.GroundHeight(13 + off.x, 21 + off.y)); SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData> { b }); Assert.AreEqual(3, _grid.GetHeight(12 + off.x, 20 + off.y)); Assert.AreEqual(4, _grid.GetHeight(13 + off.x, 20 + off.y));
    }

    [Test]
    public void Wire_Hash_AndSnapshotCarryTheWall()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); me.plannedSpells.Add(new PlannedSpell { SpellId = "Rampart", WallAct = 3, WallId = 7, WallDir = 2, TargetTile = V(5, 6) }); var w = JsonUtility.FromJson<UnitPlanWire>(JsonUtility.ToJson(UnitPlanWire.FromUnit(me))); var to = Put("cópia", V(30, 30), Team.Player); UnitPlanWire.ApplyToUnit(w, to);
        var got = to.plannedSpells[0]; Assert.AreEqual((3, 7, 2, V(5, 6)), (got.WallAct, got.WallId, got.WallDir, got.TargetTile)); me.plannedSpells.Clear();
        int none = Hash(); Raise(me, WallAct.Line, V(20, 20), V(24, 20), V(28, 20)); int up = Hash(); Assert.AreNotEqual(none, up); SpellResolver.WallBlocks.Reverse(); Assert.AreEqual(up, Hash(), "a ordem da lista não conta"); SpellResolver.WallBlocks.Reverse(); SpellResolver.WallBlocks[1].roundsLeft--; Assert.AreNotEqual(up, Hash()); SpellResolver.WallBlocks[1].roundsLeft++;
        var snap = new StateSnapshot { nextWallId = SpellResolver.NextWallId }; foreach (var b in SpellResolver.WallBlocks) snap.walls.Add(b.Clone()); var back = JsonUtility.FromJson<StateSnapshot>(JsonUtility.ToJson(snap)); SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks)); Assert.AreEqual(none, Hash()); SpellResolver.RaiseWalls(_grid, _field, back.walls, null); Assert.AreEqual(up, Hash(), "quem volta tem a mesma parede"); Assert.AreEqual(1, back.nextWallId);
        Assert.IsTrue(SpellResolver.OwnsWall(me, SpellResolver.WallBlocks[0]), "dono pelo registro"); Assert.IsFalse(SpellResolver.OwnsWall(to, SpellResolver.WallBlocks[0])); Assert.AreEqual(15, NetProtocol.Version);
    }

    [Test]
    public void CarriedAction_DoesNotTurnIntoAnotherUse()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); me.plannedSpells.Add(new PlannedSpell { SpellId = "Rampart" }); me.plannedSpells.Add(new PlannedSpell { SpellId = "Rampart", WallAct = 1 }); me.plannedSpells.Add(Again(WallAct.Push, 1)); me.plannedSpells.Add(Again(WallAct.Burst, 1));
        string K(int i) => me.CarriedKey(new ScheduledAction { Type = ActionType.Spell, Index = i }); Assert.AreEqual(K(0), K(1)); Assert.AreNotEqual(K(0), K(2)); Assert.AreNotEqual(K(2), K(3));
    }

    [Test]
    public void Plan_WarnsWhenYourOwnWallGetsInTheWay()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); void Plan(params object[] acts)
        {
            me.plannedSpells.Clear(); me.plannedPath.Clear(); me.actionSequence.Clear();
            foreach (var a in acts) if (a is PlannedSpell ps) { me.plannedSpells.Add(ps); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = me.plannedSpells.Count - 1 }); } else { me.plannedPath.Add((Vector2Int)a); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = me.plannedPath.Count - 1 }); }
        }
        List<PlanStep> Run() => PlanSimulator.Run(me, _units, (a, b, step) => _grid.GetMoveRoute(a, b, 4, step) != null); PlannedSpell Up(params Vector2Int[] at) => new PlannedSpell { SpellId = "Rampart", TargetTile = at[0], Pieces = at.ToList() };
        Plan(Up(V(18, 16), V(18, 20), V(18, 24)), V(23, 20)); var s = Run(); Assert.IsNull(s[0].Warning); Assert.AreEqual(48, s[0].Cells.Count); StringAssert.Contains("bloqueado", s[1].Warning); Assert.IsTrue(s[1].Blocked); Plan(Up(V(18, 20)), V(18, 21)); Assert.IsTrue(Run()[1].Blocked);
        Plan(Up(V(12, 20)), V(16, 20)); Assert.IsNull(Run()[1].Warning, "em cima da própria parede: desce andando"); Plan(Up(V(51, 43))); Assert.IsTrue(Run()[0].Blocked);
        Raise(me, WallAct.Line, V(18, 12), V(18, 16), V(18, 20), V(18, 24), V(18, 28)); int id = SpellResolver.NextWallId; Plan(V(24, 20)); Assert.IsTrue(Run()[0].Blocked); Plan(Again(WallAct.Burst, id), V(24, 20)); Assert.IsNull(Run()[0].Warning); Assert.IsNull(Run()[1].Warning, "explode e anda pelo buraco"); Plan(Again(WallAct.Burst, id), Again(WallAct.Push, id, 0)); StringAssert.Contains("já caiu", Run()[1].Warning); Plan(Again(WallAct.Burst, 55)); Assert.IsTrue(Run()[0].Blocked); StringAssert.Contains("já caiu", Run()[0].Warning);
        me.TeleportTo(V(14, 20)); me.plannedAnchor = me.anchor; Plan(Again(WallAct.Push, id, 0)); Assert.IsFalse(Run()[0].Warn);
    }

    [Test]
    public void Plan_KnowsTheWallCarriesYou_AndTheRuleKeepsYourClick()
    {
        Map(); var me = Put("maga", V(20, 20), Team.Player, 8); var foe = Put("fera", V(27, 26), Team.Enemy); Raise(me, WallAct.Pillars, V(20, 20)); int id = SpellResolver.NextWallId; var before = Heights(); var list = new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks); int hash = Hash();
        me.plannedSpells.Add(Again(WallAct.Push, id, 0)); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 0 }); me.RecomputePlannedAnchor(); Assert.AreEqual(V(23, 20), me.plannedAnchor);
        using (var field = PlanSimulator.Ahead(me)) { Assert.IsNotNull(field); Assert.AreEqual(16, _grid.WallUnder(V(23, 20), 4)); Assert.AreEqual(3, _grid.GetHeight(20, 20)); Assert.AreEqual(V(20, 20), _grid.StandingWallAt(V(20, 21)).Cell, "na tela ela ainda está aqui"); Assert.AreEqual(V(23, 20), PlanSimulator.EndOf(me), "previsão dentro de previsão"); Assert.AreEqual(16, _grid.WallUnder(V(23, 20), 4)); }
        CollectionAssert.AreEqual(before, Heights()); CollectionAssert.AreEqual(list, SpellResolver.WallBlocks); Assert.AreEqual(hash, Hash()); Assert.AreSame(list[0], _grid.WallAt(V(20, 20))); Assert.AreEqual(V(20, 20), list[0].Cell); Assert.IsNull(PlanSimulator.Ahead(foe));
        me.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(30, 20) }); Cast(me, Again(WallAct.Push, id, 0)); Assert.AreEqual(V(23, 20), me.anchor); Assert.AreEqual(V(30, 20), me.queue[0].Dest, "anda até onde clicou");
    }

    [Test]
    public void WhoFalls_NeverLandsInsideSomeone_AndNobodyIsHurtByABlockThatDoesNotRise()
    {
        Map(); var me = Put("maga", V(8, 20), Team.Player, 8); var ally = Put("aliado", V(22, 20), Team.Player); Raise(me, WallAct.Line, V(20, 20), V(24, 20)); var foe = Put("fera", V(20, 16), Team.Enemy); _grid.HitCells(SpellResolver.CellsOfPieces(new List<Vector2Int> { V(20, 20) }), 9999); Sane("quebrou embaixo"); Assert.AreEqual(1, SpellResolver.WallBlocks.Count);
        SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks)); TearDown(); SetUp();
        Map(m => { for (int x = 4; x < 50; x++) for (int y = 4; y < 44; y++) if ((x < 20 || x > 28 || y < 20 || y > 26) && x >= 18 && x <= 30 && y >= 18 && y <= 28) m.props.Add(new PropPlacement("SmallRock", x, y)); });
        me = Put("maga", V(8, 20), Team.Player, 8); var rat = Put("rato", V(27, 20), Team.Enemy, 6, 2); var big = Put("fera", V(20, 20), Team.Enemy, 6, 7); int r = rat.currentHP; string log = Raise(me, WallAct.Pillars, V(24, 20)); Assert.AreEqual(0, SpellResolver.WallBlocks.Count, log); Assert.AreEqual(r, rat.currentHP); Assert.AreEqual(V(27, 20), rat.anchor); Assert.AreEqual(V(20, 20), big.anchor);
    }

    [Test]
    public void WhoComesBack_GrowsTheMapTheSameWay()
    {
        Map(m => { for (int y = 0; y < H; y++) m.heights[m.Flat(13, y)] = 4; }); var me = Put("maga", V(20, 20), Team.Player, 8); Put("batedor", V(1, 1), Team.Player); Assert.IsTrue(MapExpansion.ExpandIfNeeded(_grid, _units, null)); Raise(me, WallAct.Pillars, me.anchor + V(6, 0)); var host = _grid; var walls = SpellResolver.WallBlocks.Select(b => b.Clone()).ToList(); int hash = Hash(); var heights = new List<int>(); for (int x = 0; x < host.width; x++) for (int y = 0; y < host.height; y++) heights.Add(host.GetHeight(x, y));
        SpellResolver.WallBlocks.Clear(); _field = new SpellField(); Map(m => { for (int y = 0; y < H; y++) m.heights[m.Flat(13, y)] = 4; }); Assert.IsTrue(MapExpansion.Replay(_grid, host.Growths)); Assert.AreEqual(host.width, _grid.width); Assert.AreEqual(host.GenOrigin, _grid.GenOrigin); SpellResolver.RaiseWalls(_grid, _field, walls, null); Assert.AreEqual(hash, Hash()); var mine = new List<int>(); for (int x = 0; x < _grid.width; x++) for (int y = 0; y < _grid.height; y++) mine.Add(_grid.GetHeight(x, y)); CollectionAssert.AreEqual(heights, mine);
        Assert.IsTrue(MapExpansion.Replay(_grid, host.Growths), "já está igual"); Assert.IsFalse(MapExpansion.Replay(_grid, new List<int> { 1, 0, 0, 0 })); Object.DestroyImmediate(host.gameObject);
    }

    [Test]
    public void Drafts_TellWhatTheWallWillDo_AndTheCardKnowsTheBurst()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); var foe = Put("rival", V(24, 20), Team.Enemy); Raise(me, WallAct.Pillars, V(20, 20)); me.plannedSpells.Add(Again(WallAct.Burst, SpellResolver.NextWallId)); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 0 });
        var d = PlanDraft.FromUnit(me); var back = DraftWire.ToDraft(JsonUtility.FromJson<DraftWire>(JsonUtility.ToJson(DraftWire.FromDraft(d))), 1).Blocks[0]; Assert.AreEqual((4, SpellResolver.NextWallId), (back.WallAct, back.WallId)); int hash = d.ContentHash(); me.plannedSpells[0] = Again(WallAct.Push, SpellResolver.NextWallId); Assert.AreNotEqual(hash, PlanDraft.FromUnit(me).ContentHash());
    }

    // ------------------------------------------------------------------ IA

    private SimState Sim() => SimState.Capture(_units, _grid, 1, 1);

    [Test]
    public void Beast_InsideTheRing_KnowsItIsCaged_AndMayHitTheWall()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 3); var foe = Put("fera", V(24, 20), Team.Enemy, 6, 4, "Claws"); foe.ownerId = BeastAI.OwnerId; Assert.IsFalse(CandidateGen.Caged(Sim(), 1, foe.anchor)); Cast(me, new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Ring, TargetTile = foe.anchor, TargetUnit = foe }); Assert.AreEqual(8, SpellResolver.WallBlocks.Count); me.TeleportTo(V(2, 40));
        var s = Sim(); Assert.IsTrue(CandidateGen.Caged(s, 1, foe.anchor)); int before = s.Field.BarrierHp(); Assert.Greater(before, 0);
        var plan = new SimPlan().Begin(s, 1, s.Units[1].Posture); Assert.IsTrue(plan.CanAddAttack(AttackMode.Tile, -1, false, false)); plan.AddAttack(AttackMode.Tile, -1, V(29, 22), false, false, false); var o = new SimOutcome(); SimExecutor.RunRound(s, new[] { plan }, null, o, 1); Assert.Less(o.WallHp, before, "o golpe conta na parede");
    }

    /// <summary>Fera presa no anel, com o herói longe demais para bater: quem não sabe sair quebra a parede; quem sabe o Passo do vento sai por ele (Marcus, 2026-12-26).</summary>
    [Test]
    public void Beast_InTheRing_BreaksOut_OrLeavesWithTheWindStep([Values(false, true)] bool wind)
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 0); var foe = Put("fera", V(24, 20), Team.Enemy, 8, 4, "Claws"); foe.ownerId = BeastAI.OwnerId; foe.aiTier = 3; foe.aiRole = (int)(wind ? BeastRole.Support : BeastRole.Brute); foe.grimoire = wind ? new List<string> { "WindStep" } : new List<string> { "StoneSkin" }; foe.currentMana = foe.stats.MaxMana; foe.currentStamina = foe.stats.MaxStamina;
        Cast(me, new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Ring, TargetTile = foe.anchor, TargetUnit = foe }); Assert.AreEqual(8, SpellResolver.WallBlocks.Count); var cfg = AiConfig.From(Tuning.Get(), 3, false); cfg.NodeBudget = 400; var ai = new AiDirector(Sim(), cfg); ai.RunSync(); SimPlan plan = null; foreach (var p in ai.Result) if (p.UnitId == 2) plan = p; Assert.IsNotNull(plan);
        bool hits = false, leaves = false; for (int i = 0; i < plan.Count; i++) { var a = plan.Actions[i]; hits |= a.Type == ActionType.Attack && a.Mode == AttackMode.Tile && _grid.WallAt(a.TargetTile) != null; leaves |= a.SpellId == "WindStep" && _grid.WallUnder(a.Dest, 4) == 0 && _grid.IsAnchorInBounds(a.Dest, 4) && a.Dest != foe.anchor; }
        string text = string.Join(", ", Enumerable.Range(0, plan.Count).Select(i => $"{plan.Actions[i].Type} {plan.Actions[i].SpellId} {plan.Actions[i].TargetTile}→{plan.Actions[i].Dest}")); if (wind) Assert.IsTrue(leaves, text); else Assert.IsTrue(hits, text);
    }

    [Test]
    public void Simulator_HoldsAreaSpellsBehindTheWall_AndLetsWhoIsOnTopBeHit()
    {
        Map(); var mage = Put("maga", V(30, 20), Team.Enemy, 12); mage.ownerId = BeastAI.OwnerId; mage.currentMana = mage.stats.MaxMana; var hero = Put("herói", V(16, 20), Team.Player, 8); Raise(hero, WallAct.Line, V(22, 16), V(22, 20), V(22, 24)); int walls = SpellResolver.WallBlocks.Count; Assert.AreEqual(3, walls);
        long Hurt(string id, bool locked) { var s = Sim(); var plan = new SimPlan().Begin(s, 0, s.Units[0].Posture); Assert.IsTrue(plan.CanAddSpell(id, 0, locked ? 1 : -1, hero.anchor)); plan.AddSpell(id, 0, locked ? 1 : -1, hero.anchor); var o = new SimOutcome(); SimExecutor.RunRound(s, new[] { plan }, null, o, 1); return o.DmgTaken[1]; }
        foreach (var id in new[] { "Explosion", "Ember" }) Assert.AreEqual(0, Hurt(id, true), id + " para na parede"); SpellResolver.WallBlocks.ForEach(b => b.hp = b.zone.Hp = 1); foreach (var id in new[] { "Explosion", "Ember" }) Assert.AreEqual(0, Hurt(id, true)); hero.TeleportTo(V(22, 20)); Assert.Greater(Hurt("Ember", true), 0, "em cima da parede, leva");
    }

    // ------------------------------------------------------------------ desenho

    [Test]
    public void Drawing_FollowsTheRule_AndLeavesNothingBehind()
    {
        Map(); UnitModel3D.DashFxInEditor = true; DashFx.Light = false; try
        {
            var me = Put("maga", V(8, 20), Team.Player, 8); var ally = Put("aliado", V(20, 20), Team.Player); var foe = Put("fera", V(24, 20), Team.Enemy); void Run(float s) { for (float t = 0f; t < s; t += 1f / 30f) DashFx.Runner.Step(1f / 30f, null); }
            void Settled(string what) { foreach (var u in _units) Assert.Less((u.transform.position - u.WorldOf(u.anchor)).magnitude, 1e-3f, $"{what}: {u.unitName} parou fora do lugar"); Assert.AreEqual(SpellResolver.WallBlocks.Count, DashFx.Runner.WallCount, what); }
            var foot = ally.transform.position; Raise(me, WallAct.Line, V(20, 16), V(20, 20), V(20, 24)); DashFx.Runner.Step(1f / 60f, null); Assert.Less((ally.transform.position - foot).magnitude, 0.6f, "sobe junto, não aparece lá em cima"); Assert.Greater(DashFx.Runner.WallBusy, 0f); Run(2.5f); Settled("subiu"); Assert.AreEqual(0f, DashFx.Runner.WallBusy);
            Cast(me, Again(WallAct.Push, SpellResolver.NextWallId, 0)); Run(1f); Settled("empurrou"); _grid.Hit(SpellResolver.WallBlocks[0].Cell, 5); _grid.Hit(SpellResolver.WallBlocks[0].Cell, 9999); Run(1f); Settled("quebrou"); for (int i = 0; i < 3; i++) SpellResolver.EndRoundWalls(_units, _grid, _field); Run(2f); Settled("acabou");
            Raise(me, WallAct.Pillars, V(30, 30)); Run(1f); Cast(me, Again(WallAct.Burst, SpellResolver.NextWallId)); Run(4f); Settled("explodiu"); Assert.AreEqual(0, DashFx.Runner.RockCount); Assert.AreEqual(0, DashFx.Runner.WallCount);
        }
        finally { UnitModel3D.DashFxInEditor = false; }
    }

    // ------------------------------------------------------------------ sorteio: jogo e simulador

    /// <summary>Muralhas e corpos ao acaso, com empurrões, explosões e quedas: ninguém fica mal posto, o terreno volta igual e a andada do simulador é a do jogo.</summary>
    [Test]
    public void Fuzz_NobodyEndsMisplaced_TheGroundComesBack_AndTheSimulatorWalksTheSame([Values(1, 2, 3, 4, 5, 6)] int seed)
    {
        var r = new System.Random(seed); Map(m =>
        {
            for (int k = 0; k < 14; k++) m.props.Add(new PropPlacement("SmallRock", r.Next(4, W - 6), r.Next(4, H - 6))); for (int x = 36; x < W; x++) for (int y = 0; y < H; y++) m.heights[m.Flat(x, y)] = x < 39 ? 3 + (x - 35) : 6; Ridge(m, 9, 30, 14, 41, 13);
        });
        var ground = Heights(); int[] sizes = { 4, 4, 4, 2, 3, 6, 4, 3 };
        for (int i = 0; i < 8; i++)
        {
            for (int t = 0; t < 200; t++) { var a = V(r.Next(12, 44), r.Next(8, 36)); if (!_grid.IsAnchorInBounds(a, sizes[i]) || _grid.GetHeight(a.x, a.y) > 8 || _units.Any(u => GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, a, sizes[i]))) continue; Put("u" + i, a, i % 2 == 0 ? Team.Player : Team.Enemy, r.Next(2, 18), sizes[i]); break; }
        }
        foreach (var u in _units) { u.stats.VIT = 400; u.currentHP = u.stats.MaxHP; }
        for (int step = 0; step < 24; step++)
        {
            var me = _units[r.Next(_units.Count)]; var own = SpellResolver.WallBlocks.Where(b => SpellResolver.OwnsWall(me, b)).ToList(); string log; int pick = r.Next(10);
            if (own.Count > 0 && pick < 4) log = Cast(me, Again(WallAct.Push, own[r.Next(own.Count)].wallId, r.Next(4)));
            else if (own.Count > 0 && pick < 5) log = Cast(me, Again(WallAct.Burst, own[r.Next(own.Count)].wallId));
            else if (pick < 6) log = string.Join(" ", SpellResolver.EndRoundWalls(_units, _grid, _field));
            else
            {
                var act = (WallAct)r.Next(3); var at = me.anchor + V(r.Next(-9, 10), r.Next(-9, 10)); var ps = new PlannedSpell { SpellId = "Rampart", WallAct = (int)act, TargetTile = at };
                if (act == WallAct.Line) ps.Pieces = WallPlan.Line(at, at + V(r.Next(-20, 21), r.Next(-20, 21)), 9); else if (act == WallAct.Pillars) ps.Pieces = Enumerable.Range(0, 5).Select(_ => me.anchor + V(r.Next(-12, 13), r.Next(-12, 13))).ToList(); else if (r.Next(2) == 0) ps.TargetUnit = _units[r.Next(_units.Count)];
                log = Cast(me, ps);
            }
            Sane($"semente {seed}, passo {step}: {log}"); var sim = new SimTerrain(_grid); var s = SimState.Capture(_units, _grid, 1, 1);
            foreach (var u in _units)
            {
                int fp = u.stats.Footprint; var game = _grid.GetMoveDistances(u.anchor, 8, fp); CollectionAssert.AreEquivalent(game.Keys, sim.ReachableMove(u.anchor, 8, fp), $"semente {seed}, passo {step}: {u.unitName}"); CollectionAssert.AreEquivalent(_grid.GetReachableAnchors(u.anchor, 8, fp, null), sim.Reachable(u.anchor, 8, fp));
                var far = game.Keys.OrderByDescending(k => game[k]).ThenBy(k => k.x).ThenBy(k => k.y).First(); CollectionAssert.AreEqual(_grid.GetMoveRoute(u.anchor, far, fp, 8), sim.Route(u.anchor, far, fp, 8, s.Field), $"rota de {u.unitName}"); Assert.AreEqual(_grid.MoveGaps(u.anchor, far, fp, 8), sim.MoveGaps(u.anchor, far, fp, 8));
            }
        }
        SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks)); CollectionAssert.AreEqual(ground, Heights(), "o terreno volta igual"); Assert.AreEqual(0, _field.Zones.Count);
    }
}
