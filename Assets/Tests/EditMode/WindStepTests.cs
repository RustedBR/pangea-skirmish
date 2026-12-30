// WindStepTests.cs — o Passo do vento escolhido pelo Marcus em 2026-12-26: cair no alto das coisas, descer de lá, Pressa e Onda. Regra, prévia, simulador da IA, rede e desenho.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class WindStepTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field; private bool _squeeze;
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);
    private static readonly Vector2Int[] Sides = { V(1, 0), V(-1, 0), V(0, 1), V(0, -1) };

    [SetUp] public void SetUp() { TestKit.LoadTuning(); _squeeze = Tuning.Get().squeezeEnabled; UnitRegistry.Clear(); SpellResolver.NoDodge = false; SpellResolver.DeferPushes = false; SpellResolver.WallBlocks.Clear(); SpellResolver.NextWallId = 0; _field = new SpellField(); SpellField.Current = _field; UnitModel3D.DashFxInEditor = false; DashFx.Light = false; }
    [TearDown]
    public void TearDown()
    {
        Tuning.Get().squeezeEnabled = _squeeze; UnitModel3D.DashFxInEditor = false; DashFx.Light = false;
        SpellResolver.WallBlocks.Clear(); SpellResolver.PendingPushes.Clear(); UnitRegistry.Clear(); SpellField.Current = null; foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
        foreach (var f in Object.FindObjectsByType<DashFx>(FindObjectsSortMode.None)) Object.DestroyImmediate(f.gameObject);
    }

    private const int W = 56, H = 48;
    private void Map(System.Action<MapData> more = null)
    {
        var map = MapData.CreateEmpty(W, H); for (int i = 0; i < map.heights.Length; i++) map.heights[i] = 3; more?.Invoke(map);
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = W; _grid.height = H; _grid.Build();
    }
    private void Map(string prop, int x, int y, int rot = 0) => Map(m => m.props.Add(new PropPlacement(prop, x, y, rot)));
    private static void Ridge(MapData m, int x0, int y0, int x1, int y1, int height = 13)
    {
        m.wallCells ??= new bool[W * H]; m.rampCells ??= new bool[W * H]; m.generated = true; m.genSeed = 1;
        for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) { int f = m.Flat(x, y); m.heights[f] = height; m.wallCells[f] = true; }
    }
    private Unit Put(string name, Vector2Int at, Team team, int intel = 6, int fp = 4, string weapon = "IronSword")
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = weapon; u.stats = new UnitStatBlock { STR = 6, VIT = 6, DEX = 6, AGI = 3, INT = intel, WIS = 4, Footprint = fp }.ToAttributeStats();
        u.Init(_grid, at, Color.white, ""); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u); u.currentHP = u.stats.MaxHP; u.currentMana = u.stats.MaxMana; return u;
    }
    private static int Boosts(int haste, int wave) => SpellBoosts.WithLevel(SpellBoosts.WithLevel(0, SpellBoosts.Haste, haste), SpellBoosts.Wave, wave);
    private static PlannedSpell Step(Vector2Int to, int haste = 0, int wave = 0) => new PlannedSpell { SpellId = "WindStep", TargetTile = to, Boosts = Boosts(haste, wave) };
    private string Cast(Unit me, PlannedSpell ps) => string.Join("\n", SpellResolver.Resolve(me, ps, _units, _grid, _field));
    private void Raise(Unit me, params Vector2Int[] at) => Cast(me, new PlannedSpell { SpellId = "Rampart", TargetTile = at[0], WallAct = (int)WallAct.Pillars, Pieces = at.ToList() });
    private SimState Sim() => SimState.Capture(_units, _grid, 1, 1);
    /// <summary>A mesma magia no simulador: o estado depois de um round em que só ela acontece.</summary>
    private SimState InSim(Unit me, PlannedSpell ps)
    {
        var s = Sim(); var run = new SimRun(); run.Begin(s, null, null, null); foreach (var u in s.Units) { u.QClear(); u.PolicyDriven = false; }
        s.Units[_units.IndexOf(me)].QAdd(new SimQueueItem { Type = ActionType.Spell, SpellId = ps.SpellId, Def = ps.Def, Boosts = ps.Boosts, TargetIdx = -1, TargetTile = ps.TargetTile, Duration = 1, Paid = true, PlanIndex = -1 }); run.RunToEnd(); return s;
    }
    private void Sane(string what)
    {
        foreach (var u in _units)
        {
            if (u.IsDead) continue; int fp = u.stats.Footprint; Assert.IsTrue(_grid.Stands(u.anchor, fp), $"{what}: {u.unitName} em {u.anchor} não está num lugar inteiro");
            foreach (var o in _units) if (o != u && !o.IsDead) Assert.IsFalse(GridManager.FootprintsOverlap(u.anchor, fp, o.anchor, o.stats.Footprint), $"{what}: {u.unitName} e {o.unitName} no mesmo lugar");
        }
    }

    // ------------------------------------------------------------------ quem cabe onde

    [TestCase("MossBoulder", 4)] [TestCase("Stump", 4)] [TestCase("GiantTree", 3)] [TestCase("HollowTree", 3)] [TestCase("MossRock", 3)] [TestCase("FallenLog", 3)] [TestCase("EdgeRoots", 3)] [TestCase("SmallRock", 2)] [TestCase("Fern", 0)]
    public void EachThing_HoldsTheBodiesItShould(string id, int biggest)
    {
        for (int rot = 0; rot < 2; rot++)
        {
            Map(id, 20, 20, rot); var p = _grid.PropAt(20, 20); var s = p.Size;
            for (int fp = 2; fp <= 5; fp++)
                for (int x = 18 - fp; x <= 22 + s.x; x++) for (int y = 18 - fp; y <= 22 + s.y; y++)
                {
                    var a = V(x, y); bool inside = x >= 20 && y >= 20 && x + fp <= 20 + s.x && y + fp <= 20 + s.y, off = x + fp <= 20 || y + fp <= 20 || x >= 20 + s.x || y >= 20 + s.y, holds = inside && fp <= biggest;
                    Assert.AreEqual(holds, _grid.PerchOf(a, fp) != null, $"{id} giro {rot}, corpo {fp} em {a}"); Assert.AreEqual(holds || off || id == "Fern", _grid.LandFits(a, fp), $"{id} giro {rot}, corpo {fp} em {a}"); Assert.AreEqual(_grid.LandFits(a, fp), new SimTerrain(_grid).LandFits(a, fp));
                }
            Object.DestroyImmediate(_grid.gameObject);
        }
        Map(id, 0, 0); if (biggest >= 2) Assert.IsNotNull(_grid.PerchOf(V(0, 0), 2), "na borda do mapa"); Assert.IsNull(_grid.PerchOf(V(-1, 0), 2));
    }

    [Test]
    public void LandsOnWalls_OwnOrNot_OnlyWithTheWholeBody()
    {
        Map(); var me = Put("maga", V(16, 20), Team.Player, 8); var foe = Put("rival", V(16, 30), Team.Enemy, 8); Raise(me, V(24, 20)); Raise(foe, V(24, 27));
        Cast(me, Step(V(24, 20))); Assert.AreEqual(V(24, 20), me.anchor); Assert.AreEqual(16, _grid.WallUnder(me.anchor, 4)); Assert.AreEqual(_grid.GetHeight(24, 20), _grid.FeetLevel(me.anchor, 4));
        Cast(me, Step(V(24, 27))); Assert.AreEqual(V(24, 27), me.anchor, "na Muralha inimiga também"); int hp = me.currentHP; me.TeleportTo(V(16, 24));
        Cast(me, Step(V(26, 27))); Assert.AreEqual(0, _grid.WallUnder(me.anchor, 4) % 16, "nunca meio corpo"); Assert.AreEqual(0, _grid.WallUnder(me.anchor, 4), "mirou no chão: chão"); Assert.AreEqual(hp, me.currentHP); Sane("Muralha");
    }

    [TestCase(6, 4, true)] [TestCase(3, 4, false)] [TestCase(3, 3, true)]
    public void LandsOnTheMapWalls_IfTheyAreWideEnough_AndGetsDown(int wide, int fp, bool fits)
    {
        Map(m => Ridge(m, 24, 10, 23 + wide, 40)); var me = Put("maga", V(14, 20), Team.Player, 12, fp); Cast(me, Step(V(24, 20))); Assert.AreEqual(fits, _grid.OnTop(me.anchor, fp), me.anchor.ToString()); Assert.AreEqual(fits ? 13 : 3, _grid.FeetLevel(me.anchor, fp)); Sane("crista"); if (!fits) return;
        foreach (var to in new[] { V(23 - fp, 20), V(24 + wide, 20) }) { var way = _grid.GetMoveRoute(me.anchor, to, fp, 12); Assert.IsNotNull(way, to.ToString()); Assert.AreEqual(0, _grid.MoveGaps(me.anchor, to, fp, 12)); }
        Assert.IsNull(_grid.GetMoveRoute(V(16, 20), V(24, 20), fp), "andando ninguém sobe");
    }

    [Test]
    public void LandsOnProps_AndTheTreeTakesOnlySmallBodies()
    {
        Map(m => { m.props.Add(new PropPlacement("MossBoulder", 24, 20)); m.props.Add(new PropPlacement("Stump", 24, 28)); m.props.Add(new PropPlacement("GiantTree", 24, 12)); });
        var big = Put("grande", V(14, 20), Team.Player, 12); var three = Put("médio", V(8, 20), Team.Player, 12, 3); var two = Put("pequeno", V(8, 26), Team.Player, 12, 2);
        Cast(big, Step(V(24, 20))); Assert.AreEqual(V(24, 20), big.anchor); Assert.AreEqual(9, _grid.FeetLevel(big.anchor, 4)); Assert.Greater(big.transform.position.y, _grid.AnchorToWorldCenter(V(14, 20), 4).y + 1f, "o corpo aparece no topo desenhado"); Cast(big, Step(V(24, 28))); Assert.AreEqual(6, _grid.FeetLevel(big.anchor, 4));
        Cast(big, Step(V(24, 16))); Cast(big, Step(V(24, 12))); Assert.IsNull(_grid.PerchOf(big.anchor, 4), "corpo de 4 não cabe na árvore"); Assert.AreEqual(3, _grid.FeetLevel(big.anchor, 4));
        big.TeleportTo(V(40, 40)); three.TeleportTo(V(17, 12)); Cast(three, Step(V(25, 13))); Assert.AreEqual(V(25, 13), three.anchor); Assert.AreEqual("GiantTree", _grid.PerchOf(three.anchor, 3).id); three.TeleportTo(V(40, 30)); two.TeleportTo(V(17, 12)); Cast(two, Step(V(24, 12))); Assert.AreEqual(V(24, 12), two.anchor); Sane("objetos");
    }

    [Test]
    public void Occupied_GroundLooksForGround_TopLooksForTheNearest_AndTooFarFails()
    {
        Map(m => { m.props.Add(new PropPlacement("FallenLog", 24, 20)); for (int x = 30; x < W; x++) for (int y = 24; y < H; y++) if ((x + y) % 2 == 0) m.heights[m.Flat(x, y)] = 13; }); var me = Put("maga", V(14, 20), Team.Player, 12, 3); var foe = Put("rival", V(24, 20), Team.Enemy, 6, 3); var other = Put("outro", V(21, 24), Team.Enemy, 6, 3);
        Assert.AreEqual("FallenLog", _grid.PerchOf(foe.anchor, 3).id); Cast(me, Step(V(26, 20))); Assert.AreEqual(V(27, 20), me.anchor, "mirou num topo ocupado: o resto do tronco"); me.TeleportTo(V(14, 20));
        Cast(me, Step(V(21, 23))); Assert.IsFalse(_grid.OnTop(me.anchor, 3), "mirou no chão: cai no chão, mesmo com o tronco colado"); Assert.AreNotEqual(V(14, 20), me.anchor); me.TeleportTo(V(50, 44)); foe.TeleportTo(V(5, 5));
        string log = Cast(me, Step(V(5, 5), 2, 2)); Assert.AreEqual(V(50, 44), me.anchor); Assert.AreEqual((0, 0), (me.hasteRounds, me.hasteStep), "sem salto não há Pressa"); Assert.AreEqual(V(5, 5), foe.anchor, "nem Onda"); StringAssert.Contains("sem espaço", log);
    }

    /// <summary>A mira ficou longe demais (tiraram as andadas da fila, ou empurraram quem salta): cai no ponto do alcance mais perto dela, na reta, e não a qualquer distância. Regra, simulador e a conta que a prévia usa.</summary>
    [TestCase(40, 30, "")] [TestCase(28, 20, "")] [TestCase(5, 40, "")] [TestCase(40, 20, "MossBoulder")] [TestCase(40, 20, "GiantTree")]
    public void AimBeyondTheReach_FallsAtTheEndOfTheReach_OnTheLine(int x, int y, string prop)
    {
        var from = V(10, 20); var aim = V(x, y); int reach = 12; var end = SpellResolver.DashCell(from, aim, reach); Map(m => { if (prop != "") m.props.Add(new PropPlacement(prop, end.x, end.y)); }); var me = Put("maga", from, Team.Player, 6); Assert.AreEqual(reach, SpellResolver.Reach(me, SpellCatalog.Get("WindStep"))); Assert.Greater(ReachSearch.Chebyshev(from, aim), reach);
        var ps = Step(aim, 1); me.queue.Add(new QueuedAction { Type = ActionType.Spell, Duration = 2, Spell = ps }); Assert.AreEqual(end, me.PlanStartAnchor, "o salto que veio do round anterior: o plano parte de onde ele cai"); var late = Sim(); Assert.AreEqual(end, new SimPlan().Begin(late, 0, late.Units[0].Posture).ProjAnchor); me.queue.Clear();
        var s = InSim(me, ps); var seen = WindRule.Landing(from, aim, reach, a => _grid.LandFits(a, 4), a => _grid.OnTop(a, 4)); Cast(me, ps);
        Assert.LessOrEqual(ReachSearch.Chebyshev(from, me.anchor), reach, $"caiu em {me.anchor}"); if (prop == "GiantTree") Assert.LessOrEqual(ReachSearch.Chebyshev(end, me.anchor), 4, "ocupado: o livre mais perto dali"); else Assert.AreEqual(end, me.anchor); Assert.AreEqual(me.anchor, s.Units[0].Anchor); Assert.AreEqual(me.anchor, seen); Assert.AreEqual(1, me.hasteRounds, "o salto valeu"); Sane("longe");
    }

    /// <summary>A regra, a prévia e o simulador da IA dão o mesmo lugar, com objetos, cristas, Muralhas e gente no caminho.</summary>
    [Test]
    public void Rule_Preview_AndSimulator_LandInTheSamePlace([Values(1, 2, 3, 4)] int seed)
    {
        var r = new System.Random(seed); string[] ids = { "MossBoulder", "Stump", "GiantTree", "HollowTree", "MossRock", "FallenLog", "EdgeRoots", "SmallRock" }; var taken = new List<RectInt>();
        Map(m =>
        {
            Ridge(m, 40, 6, 45, 30);
            for (int t = 0; t < 60; t++) { var p = new PropPlacement(ids[r.Next(ids.Length)], r.Next(2, 32), r.Next(2, 36), r.Next(2)); var box = new RectInt(p.x - 1, p.y - 1, p.Size.x + 2, p.Size.y + 2); if (taken.Any(o => o.Overlaps(box))) continue; taken.Add(box); m.props.Add(p); }
        });
        int[] sizes = { 4, 3, 2, 4, 3 }; for (int i = 0; i < sizes.Length; i++) for (int t = 0; t < 400; t++) { var a = V(r.Next(2, 48), r.Next(2, 40)); if (!_grid.LandFits(a, sizes[i]) || _units.Any(u => GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, a, sizes[i]))) continue; Put("u" + i, a, i % 2 == 0 ? Team.Player : Team.Enemy, r.Next(2, 9), sizes[i]); break; }
        Raise(_units[0], _units[0].anchor + V(6, 0), _units[0].anchor + V(0, 6)); int moved = 0, tops = 0, side = 0;
        for (int k = 0; k < 50; k++)
        {
            var me = _units[r.Next(_units.Count)]; int fp = me.stats.Footprint, reach = SpellResolver.Reach(me, SpellCatalog.Get("WindStep")); var aim = me.anchor + V(r.Next(-reach, reach + 1), r.Next(-reach, reach + 1)); if (aim == me.anchor) continue; var ps = Step(aim, 0, r.Next(3)); string at = $"semente {seed}, tentativa {k}: corpo {fp} de {me.anchor} para {aim}";
            var bodies = PlanPreview.Bodies(_units, me, out int mine); var seen = PlanPreview.Teleport("Passo do vento", me.anchor, aim, fp, reach, bodies, mine, a => _grid.LandFits(a, fp), a => _grid.OnTop(a, fp)); var rule = SpellResolver.WindLanding(me, ps, _units, _grid); var s = InSim(me, ps);
            Assert.IsTrue(rule.HasValue, at); Assert.IsTrue(seen.CanCommit, at); Assert.AreEqual(rule.Value, seen.End, at + " (prévia)"); Cast(me, ps); Assert.AreEqual(rule.Value, me.anchor, at); Sane(at);
            for (int i = 0; i < _units.Count; i++) Assert.AreEqual(_units[i].anchor, s.Units[i].Anchor, $"{at}: {_units[i].unitName} no simulador"); moved++; if (_grid.OnTop(me.anchor, fp)) tops++; if (me.anchor != aim) side++;
        }
        Assert.Greater(moved, 30); Assert.Greater(tops, 0); Assert.Greater(side, 5);
    }

    // ------------------------------------------------------------------ descer, e nunca subir andando

    [Test]
    public void GetsDown_FromEveryTop_ByEverySide_WithoutPayingAnything([Values("MossBoulder", "Stump", "GiantTree", "HollowTree", "FallenLog", "EdgeRoots", "MossRock", "SmallRock", "Muralha", "Crista")] string what, [Values(true, false)] bool squeeze)
    {
        Tuning.Get().squeezeEnabled = squeeze; if (what == "Crista") Map(m => Ridge(m, 24, 20, 29, 25)); else if (what == "Muralha") { Map(); Raise(Put("maga", V(4, 4), Team.Player, 30), V(24, 20)); Assert.AreEqual(1, SpellResolver.WallBlocks.Count + 0); } else Map(what, 24, 20);
        for (int fp = 2; fp <= 4; fp++)
        {
            var tops = new List<Vector2Int>(); for (int x = 20; x < 34; x++) for (int y = 16; y < 30; y++) if (_grid.OnTop(V(x, y), fp) && _grid.LandFits(V(x, y), fp)) tops.Add(V(x, y)); if (tops.Count == 0) continue;
            foreach (var a in tops)
            {
                var sim = new SimTerrain(_grid); var game = _grid.GetMoveDistances(a, 12, fp); foreach (var c in game.Keys) Assert.IsTrue(_grid.Stands(c, fp), $"{what}: para em {c}"); CollectionAssert.AreEquivalent(game.Keys, sim.ReachableMove(a, 12, fp), $"{what}, corpo {fp} em {a}");
                foreach (var d in Sides)
                {
                    var to = a + d * 11; Assert.IsFalse(_grid.OnTop(to, fp)); var way = _grid.GetMoveRoute(a, to, fp, 12); Assert.IsNotNull(way, $"{what}, corpo {fp}: de {a} para {to}"); Assert.IsTrue(game.ContainsKey(to)); Assert.AreEqual(0, _grid.MoveGaps(a, to, fp, 12), "descer não é vão");
                    CollectionAssert.AreEqual(way, sim.Route(a, to, fp, 12, null)); Assert.AreEqual(0, sim.MoveGaps(a, to, fp, 12)); var tight = _grid.SqueezedOn(a, fp); Assert.IsFalse(way.Exists(c => tight(c)));
                }
            }
        }
    }

    [Test]
    public void Mud_KeepsYouUp_AndOneStepIsNotEnough() { Map("MossBoulder", 24, 20); Assert.IsFalse(_grid.GetMoveDistances(V(24, 20), 1, 4).Keys.Any(a => a != V(24, 20)), "sair de um topo de 4 casas pede 4 passos"); Assert.IsTrue(_grid.GetMoveDistances(V(24, 20), 4, 4).Keys.Any(a => a != V(24, 20))); }

    [Test]
    public void NobodyClimbsOnFoot_NorByDash_Shove_OrSeparation()
    {
        Map(m => { m.props.Add(new PropPlacement("MossBoulder", 24, 20)); m.props.Add(new PropPlacement("FallenLog", 24, 30)); }); var me = Put("maga", V(16, 20), Team.Player, 8); var foe = Put("fera", V(20, 20), Team.Enemy); var small = Put("rato", V(24, 27), Team.Enemy, 6, 3);
        foreach (int fp in new[] { 2, 3, 4 }) foreach (var a in _grid.GetMoveDistances(V(16, 20), 14, fp).Keys) Assert.IsNull(_grid.PerchOf(a, fp), a.ToString());
        Assert.IsNull(_grid.GetMoveRoute(V(16, 20), V(24, 20), 4)); Assert.IsFalse(new GameDashWorld(me, _units, _grid, _field).CellFree(V(24, 20), 4)); Assert.IsTrue(_grid.TopBars(V(20, 20), V(24, 20), 4)); Assert.IsFalse(_grid.TopBars(V(24, 30), V(27, 30), 3), "no mesmo tronco anda-se");
        Cast(me, Step(V(16, 20) + V(0, 1), 0, 2)); Assert.AreEqual(V(20, 20), foe.anchor, "o pedregulho segura o empurrão"); Assert.IsNull(_grid.PerchOf(foe.anchor, 4)); foreach (var a in new[] { V(24, 20), V(23, 20), V(25, 21) }) Assert.IsNull(_grid.PerchOf(_grid.NearestFreeAnchor(a, 4), 4));
        small.TeleportTo(V(24, 30)); foe.TeleportTo(V(40, 40)); var twin = Put("gêmeo", V(25, 30), Team.Player, 6, 3); OverlapResolver.ResolveUnits(_grid, _units); Sane("separou"); Assert.IsNotNull(_grid.PerchOf(small.anchor, 3) ?? _grid.PerchOf(twin.anchor, 3), "pelo menos um continua no tronco");
    }

    [Test]
    public void FromATop_YouOnlyGoDown_NeverToAnotherTop()
    {
        Map(m => { m.props.Add(new PropPlacement("MossBoulder", 24, 20)); Ridge(m, 28, 14, 33, 30); for (int x = 20; x < 28; x++) for (int y = 24; y < 40; y++) m.heights[m.Flat(x, y)] = 9; for (int x = 14; x < 28; x++) for (int y = 8; y < 20; y++) m.heights[m.Flat(x, y)] = 10; });
        var keys = _grid.GetMoveDistances(V(24, 20), 12, 4).Keys; Assert.IsTrue(keys.Any(a => a.y >= 24 && a.x >= 20 && a.x <= 24), "platô na altura dos pés: vai"); Assert.IsFalse(keys.Any(a => a.y + 4 <= 20 && a.x >= 14 && a.x + 4 <= 28), "um nível acima dos pés: não"); Assert.IsFalse(keys.Any(a => a.x + 4 > 28 && a.x <= 33 && a.y + 4 > 14 && a.y <= 30), "nem para a crista ao lado");
        var me = Put("maga", V(16, 21), Team.Player, 8, 3); Raise(me, V(20, 20)); Assert.AreEqual(1, SpellResolver.WallBlocks.Count); Assert.IsFalse(_grid.GetMoveDistances(V(24, 20), 12, 4).Keys.Any(a => _grid.WallUnder(a, 4) > 0), "nem para a Muralha"); CollectionAssert.AreEquivalent(_grid.GetMoveDistances(V(24, 20), 12, 4).Keys, new SimTerrain(_grid).ReachableMove(V(24, 20), 12, 4));
    }

    // ------------------------------------------------------------------ altura, tiro e quebra

    [Test]
    public void Height_CountsTheTop_AndTheOwnPerchNeverStopsTheShot()
    {
        Map(m => { m.props.Add(new PropPlacement("MossBoulder", 20, 20)); m.props.Add(new PropPlacement("Stump", 20, 30)); m.props.Add(new PropPlacement("GiantTree", 34, 20)); });
        Assert.AreEqual((9, 6), (_grid.FeetLevel(V(20, 20), 4), _grid.FeetLevel(V(20, 30), 4))); Assert.AreEqual((2, -2, 1), (HighGround.Levels(_grid, V(20, 20), 4, V(28, 20), 4), HighGround.Levels(_grid, V(28, 20), 4, V(20, 20), 4), HighGround.Levels(_grid, V(20, 30), 4, V(28, 30), 4)));
        Assert.IsNull(ShotLine.Blocked(_grid, V(20, 20), 4, V(28, 20), 4), "o próprio pedregulho não segura"); Assert.IsNull(ShotLine.Blocked(_grid, V(28, 20), 4, V(20, 20), 4)); Assert.IsNull(ShotLine.Blocked(_grid, V(21, 21), 2, V(28, 20), 4), "nem com sobra em volta"); Assert.IsNotNull(ShotLine.Blocked(_grid, V(20, 20), 4, V(42, 20), 4), "outra árvore segura sempre"); Assert.IsNotNull(ShotLine.Blocked(_grid, V(12, 20), 4, V(28, 20), 4), "do chão para o chão o pedregulho segura");
        Assert.AreEqual(ShotLine.Blocked(_grid, V(12, 20), 4, V(36, 22), 1, tile: true), new SimTerrain(_grid).ShotStop(V(12, 20), 4, V(36, 22), 1, tile: true)); var me = Put("maga", V(28, 14), Team.Player, 20); Raise(me, V(28, 20)); Assert.IsNotNull(ShotLine.Blocked(_grid, V(20, 20), 4, V(40, 26), 4) ?? ShotLine.Blocked(_grid, V(20, 20), 4, V(38, 20), 4), "Muralha mais alta que os pés segura");
        Assert.IsNull(ShotLine.BlockedToObject(_grid, V(20, 30), 4, V(20, 20) + V(1, 3), out _), "de cima do toco mira-se o pedregulho");
    }

    [Test]
    public void WhenItBreaks_YouComeDownWithIt_Unhurt([Values("golpe", "área", "fogo", "rede")] string how)
    {
        string id = how == "fogo" ? "Stump" : "MossBoulder"; Map(id, 24, 20); var me = Put("maga", V(14, 20), Team.Player, 12); var foe = Put("rival", V(24, 28), Team.Enemy); Cast(me, Step(V(24, 20))); Assert.IsNotNull(_grid.PerchOf(me.anchor, 4)); int hp = me.currentHP; me.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(34, 20) }); float up = me.transform.position.y;
        if (how == "golpe") _grid.Hit(V(25, 21), 9999); else if (how == "área") _grid.HitCells(new HashSet<Vector2Int> { V(24, 20), V(25, 20) }, 9999, perBlockFlat: true); else if (how == "rede") _grid.ApplyBlockStates(new List<KeyValuePair<BlockId, int>> { new KeyValuePair<BlockId, int>(BlockOf(V(24, 20)), 0) });
        else { _grid.Hit(V(25, 21), 5, new[] { SpellElement.Fire }); for (int i = 0; i < 9 && _grid.PropAt(24, 20) != null; i++) { _grid.Hit(V(25, 21), 1); _grid.BurnTick(); } }
        Assert.IsNull(_grid.PropAt(24, 20), how); Assert.AreEqual(V(24, 20), me.anchor); Assert.AreEqual(hp, me.currentHP); Assert.AreEqual(3, _grid.FeetLevel(me.anchor, 4)); Assert.Less(me.transform.position.y, up - 0.5f, "o corpo desce na tela"); Assert.AreEqual(V(34, 20), me.queue[0].Dest); Sane(how);
    }

    /// <summary>Só esta magia no simulador, com as filas de agora e sem o resto do round: a vida e as filas têm de bater com as do jogo.</summary>
    private SimState Alone(Unit me, PlannedSpell ps)
    {
        foreach (var u in _units) u.remainingReactions = 0; var s = Sim(); var run = SimExecutor.Start(s, null, OpponentPolicySet.Default(s));
        for (int i = 0; i < s.Count; i++) { s.Units[i].QClear(); foreach (var q in _units[i].queue) s.Units[i].QAdd(new SimQueueItem { Type = q.Type, Dest = q.Dest, Def = q.Type == ActionType.Spell ? q.Spell.Def : null, TargetTile = q.Spell.TargetTile, Duration = 1, TargetIdx = -1 }); s.Units[i].PendingLeap = _units[i].pendingLeapThisTick; s.Units[i].PendingMove = _units[i].pendingMoveThisTick; s.Units[i].PendingMoveDest = _units[i].pendingMoveDest; }
        typeof(SimRun).GetMethod("ResolveSpell", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(run, new object[] { _units.IndexOf(me), new SimQueueItem { Type = ActionType.Spell, SpellId = ps.SpellId, Def = ps.Def, Boosts = ps.Boosts, TargetIdx = ps.TargetUnit != null ? _units.IndexOf(ps.TargetUnit) : -1, TargetTile = ps.TargetTile, Duration = 1 } }); return s;
    }
    private static PlannedSpell Blast(Unit t) => new PlannedSpell { SpellId = "Explosion", TargetUnit = t, TargetTile = t.anchor };

    /// <summary>A Explosão derruba a crista E fere quem está em cima: antes o primeiro bloco caía, o corpo saía da área e a magia dava "sem alvo".</summary>
    [Test]
    public void Explosion_HurtsWhoIsOnTheRidge_AsTheSimulatorSays([Values(7, 9, 14)] int intel)
    {
        foreach (var at in new[] { V(24, 11), V(25, 12), V(26, 13), V(26, 14), V(26, 15) })
        {
            Map(m => Ridge(m, 24, 8, 29, 18)); var me = Put("maga", V(14, at.y), Team.Player, intel); var foe = Put("fera", at, Team.Enemy); foe.currentHP = 900; var ps = Blast(foe); var s = Alone(me, ps); string log = $"de {at}, INT {intel}\n" + Cast(me, ps);
            StringAssert.Contains("derruba a crista", log); StringAssert.DoesNotContain("sem alvo", log); Assert.Less(foe.currentHP, 900, log); Assert.AreEqual(s.Units[1].Hp, foe.currentHP * 100, log); Sane(log); TearDown(); SetUp();
        }
    }

    [Test]
    public void Explosion_HurtsWhoStandsAcrossTwoWallBlocks_ThatFallTogether()
    {
        Map(); var me = Put("maga", V(12, 22), Team.Player, 14); var foe = Put("rival", V(16, 32), Team.Enemy, 14); Raise(foe, V(24, 20), V(24, 24)); foe.TeleportTo(V(24, 22)); Assert.AreEqual(16, _grid.WallUnder(foe.anchor, 4)); foreach (var b in SpellResolver.WallBlocks) b.hp = b.zone.Hp = 1; foe.currentHP = 900;
        var ps = Blast(foe); var s = Alone(me, ps); string log = Cast(me, ps); Assert.AreEqual(0, SpellResolver.WallBlocks.Count); Assert.Less(foe.currentHP, 899, log); Assert.AreEqual(s.Units[1].Hp, foe.currentHP * 100, log); Sane(log);
    }

    /// <summary>Vários blocos no mesmo golpe: quem estava em cima só é recolocado depois do último, então desce no mesmo lugar e a fila dele não muda.</summary>
    [Test]
    public void ManyBlocksAtOnce_TheBodyComesDownInTheSamePlace([Values("Crista", "Muralha")] string what)
    {
        Map(m => { if (what == "Crista") Ridge(m, 24, 18, 29, 29); }); var foe = Put("fera", V(14, 32), Team.Enemy, 14); if (what == "Muralha") Raise(foe, V(24, 20), V(28, 20), V(24, 24), V(28, 24)); foe.TeleportTo(V(26, 22)); Assert.IsTrue(_grid.OnTop(foe.anchor, 4)); foe.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(38, 22) }); int hp = foe.currentHP;
        var all = new HashSet<Vector2Int>(); for (int x = 24; x < 32; x++) for (int y = 18; y < 30; y++) all.Add(V(x, y)); Assert.Greater(_grid.HitCells(all, 9999, perBlockFlat: true).Count(r => r.Destroyed), 3); Assert.AreEqual(V(26, 22), foe.anchor); Assert.AreEqual(V(38, 22), foe.queue[0].Dest); Assert.AreEqual(3, _grid.FeetLevel(foe.anchor, 4)); Assert.AreEqual(hp, foe.currentHP); Sane(what);
    }
    private BlockId BlockOf(Vector2Int c) { Assert.IsTrue(_grid.TryBlockAt(c, out var id)); return id; }

    // ------------------------------------------------------------------ Pressa

    [TestCase(1, 3)] [TestCase(2, 6)]
    public void Haste_LastsUntilTheEndOfTheNextRound_AndDoesNotAdd(int level, int more)
    {
        Map(); var me = Put("maga", V(14, 20), Team.Player, 8); int walk = me.EffectiveMoveStep; string log = Cast(me, Step(V(20, 20), level)); StringAssert.Contains("Pressa", log); Assert.AreEqual(walk + more, me.EffectiveMoveStep); Assert.AreEqual(walk + more, Sim().Units[0].MoveStep(new SimField()));
        Cast(me, Step(V(24, 20), 1)); Assert.AreEqual(walk + more, me.EffectiveMoveStep, "duas não somam: vale a maior"); me.EndRoundBuffs(); Assert.AreEqual(walk + more, me.EffectiveMoveStep, "o próximo round inteiro"); me.EndRoundBuffs(); Assert.AreEqual(walk, me.EffectiveMoveStep); Assert.AreEqual((0, 0), (me.hasteRounds, me.hasteStep));
        var s = InSim(me, Step(V(28, 20), level)); Assert.AreEqual((1, more), (s.Units[0].HasteRounds, s.Units[0].HasteStep)); Assert.AreEqual(walk + more, s.Units[0].MoveStep(s.Field)); s.Units[0].EndRoundBuffs(); Assert.AreEqual(walk, s.Units[0].MoveStep(s.Field)); Assert.AreEqual(0, s.Units[0].HasteStep);
        Cast(me, Step(V(20, 20), level)); var mud = new SpellZone { Kind = SpellEffect.ZoneMud, TicksLeft = 4 }; mud.Cells.Add(me.anchor); _field.Zones.Add(mud); Assert.AreEqual(1, me.EffectiveMoveStep, "na Lama, 1");
    }

    [Test]
    public void Plan_CountsTheHasteThatIsInTheQueue()
    {
        Map(); var me = Put("maga", V(8, 20), Team.Player, 8); int walk = me.EffectiveMoveStep; var land = V(14, 20); var far = land + V(walk + 6, 0);
        me.plannedSpells.Add(Step(land, 2)); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 0 }); me.plannedPath.Add(far); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = 0 }); me.RecomputePlannedAnchor();
        Assert.AreEqual((walk, walk + 6, walk + 6), (me.PlannedMoveStep(0), me.PlannedMoveStep(1), me.PlannedMoveStep())); List<PlanStep> Run() => PlanSimulator.Run(me, _units, (a, b, step) => _grid.GetMoveRoute(a, b, 4, step) != null); Assert.IsNull(Run()[1].Warning);
        me.plannedSpells[0] = Step(land); StringAssert.Contains("Longe demais", Run()[1].Warning); me.plannedSpells[0] = Step(land, 1); StringAssert.Contains("Longe demais", Run()[1].Warning);
        var s = Sim(); var plan = new SimPlan().Begin(s, 0, s.Units[0].Posture); Assert.IsFalse(plan.CanAddMove(V(8, 20) + V(walk + 6, 0))); plan.AddSpell("WindStep", Boosts(2, 0), -1, land); Assert.AreEqual(walk + 6, plan.ProjMoveStep()); Assert.IsTrue(plan.CanAddMove(far));
    }

    /// <summary>Erguer uma Muralha e cair em cima dela no mesmo plano: a fila já conta com a parede.</summary>
    [Test]
    public void Plan_RaiseAWall_AndLandOnIt()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); void Plan(Vector2Int to) { me.plannedSpells.Clear(); me.actionSequence.Clear(); me.plannedSpells.Add(new PlannedSpell { SpellId = "Rampart", TargetTile = V(20, 20), Pieces = new List<Vector2Int> { V(20, 20) } }); me.plannedSpells.Add(Step(to)); for (int i = 0; i < 2; i++) me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = i }); }
        Plan(V(20, 20)); Assert.IsNull(PlanSimulator.Run(me, _units)[1].Warning, "inteiro em cima"); Plan(V(22, 20)); StringAssert.Contains("Muralha", PlanSimulator.Run(me, _units)[1].Warning); Assert.AreEqual(3, _grid.GetHeight(20, 20), "o mapa de verdade não muda");
        using (PlanSimulator.Ahead(me)) Assert.IsTrue(_grid.OnTop(V(20, 20), 4));
    }

    // ------------------------------------------------------------------ Onda

    [TestCase(1, 2)] [TestCase(2, 4)]
    public void Wave_PushesEveryFoeTouching_Harmlessly(int level, int cells)
    {
        Map(); var me = Put("maga", V(8, 8), Team.Player, 12); var right = Put("direita", V(24, 20), Team.Enemy); var up = Put("cima", V(20, 24), Team.Enemy); var ally = Put("aliado", V(16, 20), Team.Player); var off = Put("longe", V(20, 14), Team.Enemy); int hp = right.currentHP + up.currentHP + off.currentHP; right.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(30, 20) });
        me.TeleportTo(V(12, 26)); var ps = Step(V(20, 20), 0, level); var s = InSim(me, ps); string log = Cast(me, ps); StringAssert.Contains("empurra 2", log); Assert.AreEqual(V(24 + cells, 20), right.anchor); Assert.AreEqual(V(20, 24 + cells), up.anchor); Assert.AreEqual(V(16, 20), ally.anchor); Assert.AreEqual(V(20, 14), off.anchor, "vão de 3: não sente"); Assert.AreEqual(hp, right.currentHP + up.currentHP + off.currentHP); Assert.AreEqual(V(30 + cells, 20), right.queue[0].Dest, "a fila acompanha");
        for (int i = 0; i < _units.Count; i++) Assert.AreEqual(_units[i].anchor, s.Units[i].Anchor, _units[i].unitName + " no simulador");
    }

    [TestCase(1, false)] [TestCase(2, true)]
    public void Wave_ThrowsFromTheTop_OnlyIfTheWholeBodyLeaves(int level, bool falls)
    {
        Map("MossBoulder", 24, 20); var me = Put("maga", V(12, 20), Team.Player, 12); var foe = Put("fera", V(24, 20), Team.Enemy); int hp = foe.currentHP; var ps = Step(V(20, 20), 0, level); var s = InSim(me, ps); Cast(me, ps); Assert.AreEqual(V(20, 20), me.anchor); Assert.AreEqual(falls ? V(28, 20) : V(24, 20), foe.anchor); Assert.AreEqual(hp, foe.currentHP); Assert.AreEqual(foe.anchor, s.Units[1].Anchor); Sane("onda");
    }

    [Test]
    public void Wave_StopsAtTheWall_AndIsOnlyScheduledDuringTheAction()
    {
        Map("GiantTree", 30, 20); var me = Put("maga", V(12, 20), Team.Player, 12); var foe = Put("fera", V(24, 20), Team.Enemy); SpellResolver.DeferPushes = true; Cast(me, Step(V(20, 20), 0, 2)); SpellResolver.DeferPushes = false; Assert.AreEqual(V(24, 20), foe.anchor, "o empurrão espera a queda aparecer"); var o = SpellResolver.TakePendingPushes().Single(); Assert.AreEqual((foe, V(24, 20), V(26, 20)), (o.Unit, o.From, o.To)); Assert.IsFalse(o.Lunge);
    }

    // ------------------------------------------------------------------ empurrado antes de saltar

    /// <summary>O salto e o Dash miram um ponto fixo: quem é empurrado antes deles desvia só as andadas de antes. As de depois ficam onde foram planejadas, no jogo e no simulador.</summary>
    [Test]
    public void ShovedBeforeTheLeap_TheWalkAfterItKeepsItsPlace([Values("WindStep", "Leap")] string spell, [Values(false, true)] bool sameTick, [Values(false, true)] bool ridge)
    {
        Map(m => { if (ridge) Ridge(m, 25, 0, 28, H - 1); }); var me = Put("maga", V(16, 20), Team.Player, 14); var foe = Put("rival", V(22, 20), Team.Enemy, 9); var leap = new QueuedAction { Type = ActionType.Spell, Duration = 2, Spell = new PlannedSpell { SpellId = spell, TargetTile = V(30, 20) } }; QueuedAction Walk(int x) => new QueuedAction { Type = ActionType.Move, Dest = V(x, 20) };
        if (sameTick) me.pendingLeapThisTick = true; else { me.queue.Add(Walk(18)); me.queue.Add(leap); } me.queue.Add(Walk(36)); me.queue.Add(Walk(40)); var gust = new PlannedSpell { SpellId = "Gust", TargetUnit = me, TargetTile = me.anchor };
        var s = Alone(foe, gust); Cast(foe, gust); Assert.AreEqual(V(12, 20), me.anchor); Assert.AreEqual(me.anchor, s.Units[0].Anchor); var walks = me.queue.Where(q => q.Type == ActionType.Move).Select(q => q.Dest.x).ToList(); CollectionAssert.AreEqual(sameTick ? new[] { 36, 40 } : new[] { 14, 36, 40 }, walks);
        for (int k = 0; k < me.queue.Count; k++) if (me.queue[k].Type == ActionType.Move) Assert.AreEqual(me.queue[k].Dest, s.Units[0].Q[k].Dest, "simulador, passo " + k);
        me.pendingLeapThisTick = false; if (sameTick) { me.TeleportTo(V(16, 20)); foe.TeleportTo(V(22, 20)); Cast(foe, gust); Assert.AreNotEqual(36, me.queue[0].Dest.x, "depois de cair, o empurrão volta a deslocar"); }
    }

    // ------------------------------------------------------------------ a fila no planejamento (2026-12-27)

    private static void Queue(Unit me, PlannedSpell ps) { me.plannedSpells.Add(ps); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = me.plannedSpells.Count - 1 }); }
    private static void Queue(Unit me, Vector2Int walk, bool carried = false) { me.plannedPath.Add(walk); me.plannedMoveCount = me.plannedPath.Count; me.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = me.plannedPath.Count - 1, Carried = carried, CarriedDuration = carried ? 1 : 0 }); }
    private static void Queue(Unit me, Unit foe) { me.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = foe }); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = me.plannedAttacks.Count - 1 }); }
    private List<PlanStep> Steps(Unit me) { PlanSimulator.Settle(me, _units); return PlanSimulator.Run(me, _units, (a, b, step) => _grid.GetMoveRoute(a, b, me.stats.Footprint, step) != null); }
    private static PlannedSpell Dash(Vector2Int to) => new PlannedSpell { SpellId = "Leap", TargetTile = to };

    [Test]
    public void Plan_WithoutTheWalksBefore_TheStepIsTooFar_AndTheRestCountsFromWhereTheRuleLands()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 8); int walk = me.EffectiveMoveStep, reach = SpellResolver.Reach(me, SpellCatalog.Get("WindStep")); var aim = V(4 + walk + reach, 20);
        Queue(me, V(4 + walk, 20)); Queue(me, Step(aim)); Queue(me, aim + V(0, 5)); Assert.IsTrue(Steps(me).All(s => !s.Warn)); PlanEditor.RemoveAt(me, 0); var after = Steps(me);
        Assert.AreEqual($"Longe demais daqui ({walk + reach} de {reach})", after[0].Warning); Assert.IsFalse(after[0].Blocked, "o salto sai, só que cai em outro lugar"); var rule = SpellResolver.WindLanding(me, me.plannedSpells[0], _units, _grid).Value; Assert.AreEqual(rule, after[0].Pos); Assert.AreEqual(rule, after[1].At, "a andada seguinte parte de onde a regra cai");
        PlanEditor.RemoveAt(me, 1); Steps(me); Assert.AreEqual(rule, me.plannedAnchor, "e as próximas miras também"); Assert.AreEqual(V(4, 20), me.anchor, "o plano não mexe em ninguém");
    }

    [Test]
    public void Plan_DashThatCountedOnTheHaste_ShowsWhereItReallyStops()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 8); var dash = SpellCatalog.Get("Leap"); int walk = me.EffectiveMoveStep, fast = SpellResolver.Reach(me, dash, walk + 6), slow = SpellResolver.Reach(me, dash, walk); var aim = V(10 + fast, 20);
        Queue(me, Step(V(10, 20), 2)); Queue(me, Dash(aim)); var s = Steps(me); Assert.IsNull(s[1].Warning); Assert.AreEqual(aim, s[1].Pos); PlanEditor.RemoveAt(me, 0); s = Steps(me);
        Assert.AreEqual($"Longe demais daqui ({6 + fast} de {slow})", s[0].Warning); Assert.AreEqual(V(4 + slow, 20), s[0].Pos); Cast(me, Dash(aim)); Assert.AreEqual(s[0].Pos, me.anchor, "na hora ele para ali mesmo");
    }

    /// <summary>A parada mudou sem ficar longe: o aviso diz por quê, e continua lá a cada vez que a fila é redesenhada.</summary>
    [Test]
    public void Plan_SomeoneIsInTheWayAgain_WhenTheGustLeavesTheQueue()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 9); var foe = Put("fera", V(12, 20), Team.Enemy); var gust = new PlannedSpell { SpellId = "Gust", TargetUnit = foe, TargetTile = foe.anchor };
        Queue(me, gust); Queue(me, Step(V(12, 20))); Assert.IsNull(Steps(me)[1].Warning, "a Rajada tirou a fera dali"); PlanEditor.RemoveAt(me, 0); var land = SpellResolver.WindLanding(me, Step(V(12, 20)), _units, _grid).Value; for (int i = 0; i < 2; i++) { var s = Steps(me)[0]; Assert.AreEqual("fera vai estar neste lugar: você cai ao lado", s.Warning); Assert.AreEqual(land, s.Pos); }
        me.plannedSpells.Clear(); me.actionSequence.Clear(); Queue(me, gust); Queue(me, Dash(V(14, 20))); Assert.AreEqual(V(12, 20), Steps(me)[1].Pos, "para antes de onde ela foi parar"); PlanEditor.RemoveAt(me, 0); for (int i = 0; i < 2; i++) { var s = Steps(me)[0]; Assert.AreEqual("fera vai estar no caminho: o Dash para aqui", s.Warning); Assert.AreEqual(V(8, 20), s.Pos); }
        me.plannedSpells.Clear(); me.actionSequence.Clear(); Queue(me, new PlannedSpell { SpellId = "Leap", TargetTile = V(14, 20), PlanEnd = V(8, 20) }); Assert.IsNull(Steps(me)[0].Warning, "mirado assim, com ela na frente: era isso mesmo");
    }

    /// <summary>Objetos, cristas e gente de todo tamanho em volta do pouso: a fila põe cada inimigo onde a Onda de verdade o põe.</summary>
    [Test]
    public void Plan_TheWaveMovesTheFoes_WhereTheRuleDoes()
    {
        string[] ids = { "MossBoulder", "Stump", "GiantTree", "MossRock", "FallenLog", "SmallRock" }; int moved = 0, tops = 0, held = 0;
        for (int seed = 1; seed <= 40; seed++)
        {
            var r = new System.Random(seed); var taken = new List<RectInt>(); Map(m => { Ridge(m, 34, 14, 39, 26); for (int t = 0; t < 14; t++) { var p = new PropPlacement(ids[r.Next(ids.Length)], r.Next(14, 32), r.Next(12, 32), r.Next(2)); var box = new RectInt(p.x - 1, p.y - 1, p.Size.x + 2, p.Size.y + 2); if (taken.Any(o => o.Overlaps(box))) continue; taken.Add(box); m.props.Add(p); } });
            var me = Put("maga", V(4, 20), Team.Player, 40); var aim = V(r.Next(16, 36), r.Next(14, 28)); var ps = Step(aim, 0, r.Next(1, 3)); var land = SpellResolver.WindLanding(me, ps, _units, _grid).Value;
            for (int i = 0; i < 7; i++) for (int t = 0; t < 60; t++) { int fp = r.Next(2, 5); var a = land + V(r.Next(-6, 6), r.Next(-6, 6)); if (!_grid.LandFits(a, fp) || GridManager.FootprintsOverlap(land, 4, a, fp) || _units.Any(u => GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, a, fp))) continue; Put("u" + i, a, i % 4 == 3 ? Team.Player : Team.Enemy, 3, fp); break; }
            _units.Reverse();   // a ordem da lista não conta: vale a dos ids
            Queue(me, ps); Assert.IsTrue(PlanSimulator.HasPush(me)); var bodies = PlanSimulator.BodiesAhead(me, _units, out int mine); var step = Steps(me)[0]; var before = _units.ConvertAll(u => u.anchor); Cast(me, ps); Assert.AreEqual(me.anchor, step.Pos);
            for (int i = 0; i < _units.Count; i++) if (i != mine) Assert.AreEqual(_units[i].anchor, bodies[i].Anchor, $"semente {seed}: {_units[i].unitName} de {before[i]}, pouso {me.anchor}, nível {ps.Boosts}");
            if (step.Pushes != null) foreach (var p in step.Pushes) { Assert.AreEqual(before[p.Who], p.From); Assert.AreEqual(p.Cells, p.Path.Count); if (p.Cells == 0) held++; else moved++; if (_grid.OnTop(p.From, p.Fp)) tops++; }
            TearDown(); SetUp();
        }
        Assert.Greater(moved, 20); Assert.Greater(tops, 3); Assert.Greater(held, 3);
    }

    [TestCase(0, false)] [TestCase(2, true)]
    public void Plan_StrikeAfterTheWave_KnowsHeWasPushedAway(int level, bool lost)
    {
        Map("MossBoulder", 24, 20); var me = Put("maga", V(14, 20), Team.Player, 12); var foe = Put("fera", V(28, 20), Team.Enemy); Queue(me, Step(V(24, 20), 0, level)); Queue(me, foe); var s = Steps(me);
        Assert.AreEqual(lost, s[1].Blocked, s[1].Warning); if (lost) StringAssert.Contains("fera fora do alcance daqui", s[1].Warning); Cast(me, me.plannedSpells[0]); Assert.AreEqual(lost, GridManager.FootprintGap(me.anchor, 4, foe.anchor, 4) > me.RangeTo(me.anchor, foe.anchor, 4), "na hora é igual");
    }

    [Test]
    public void Aim_SaysWhoTheWaveTakes()
    {
        Map("MossBoulder", 24, 20); var me = Put("maga", V(14, 20), Team.Player, 12); var foe = Put("Fera", V(28, 20), Team.Enemy); Put("Ana", V(24, 16), Team.Player); var up = Put("Lobo", V(24, 24), Team.Enemy); me.plannedAnchor = me.anchor; using var s = new Screen(this, me);
        string Label(int wave, Vector2Int to, out List<PushMove> w) { var p = s.Jump(SpellBoosts.Apply(SpellCatalog.Get("WindStep"), Boosts(0, wave)), to, out w); return p.Label; }
        StringAssert.EndsWith(" · em cima do pedregulho · a Onda empurra Fera 4 casas e Lobo 4 casas", Label(2, V(24, 20), out var hit)); Assert.AreEqual(2, hit.Count); StringAssert.DoesNotContain("Onda", Label(0, V(24, 20), out hit)); Assert.IsNull(hit);
        StringAssert.EndsWith(" · a Onda não pega ninguém", Label(1, V(14, 28), out _)); foe.TeleportTo(V(40, 40)); up.TeleportTo(V(24, 20)); StringAssert.EndsWith(" · a Onda derruba Lobo do pedregulho", Label(2, V(20, 20), out _)); StringAssert.EndsWith(" · a Onda pega Lobo, que não sai do lugar", Label(1, V(20, 20), out _));
    }

    [Test]
    public void Aim_TheWaveAgainstTheSpikes_SaysTheDamage()
    {
        Map(); var me = Put("maga", V(14, 20), Team.Player, 12); var foe = Put("Fera", V(24, 20), Team.Enemy); foe.TeleportTo(V(40, 40)); Cast(me, new PlannedSpell { SpellId = "Rampart", Boosts = SpellBoosts.WithLevel(0, SpellBoost.Element, 2), TargetTile = V(30, 20), WallAct = (int)WallAct.Pillars, Pieces = new List<Vector2Int> { V(30, 20) } }); foe.TeleportTo(V(24, 20)); me.plannedAnchor = me.anchor;
        using var s = new Screen(this, me); int hp = foe.currentHP; var p = s.Jump(SpellBoosts.Apply(SpellCatalog.Get("WindStep"), Boosts(0, 2)), V(20, 20), out _); Cast(me, Step(V(20, 20), 0, 2)); Assert.AreEqual(V(26, 20), foe.anchor); int hurt = hp - foe.currentHP; Assert.AreEqual(4, hurt, "2 dos espinhos e 2 da batida (2026-12-30)"); StringAssert.EndsWith($" · a Onda empurra Fera 2 casas (+{hurt} da batida e dos espinhos)", p.Label);
    }

    /// <summary>A mira de verdade (PlanningController), sem cena.</summary>
    private sealed class Screen : System.IDisposable
    {
        private const System.Reflection.BindingFlags P = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance; private readonly GameObject _go = new GameObject("Plan"); private readonly PlanningController _pc; private readonly Unit _me;
        public Screen(WindStepTests t, Unit me) { _go.SetActive(false); _pc = _go.AddComponent<PlanningController>(); _me = me; Set("_grid", t._grid); Set("_overlay", GroundOverlay.For(t._grid)); Set("_allUnits", t._units); Set("_controlled", me); }
        public void Set(string f, object v) => typeof(PlanningController).GetField(f, P).SetValue(_pc, v); public T Get<T>(string f) => (T)typeof(PlanningController).GetField(f, P).GetValue(_pc); public object Call(string f, params object[] a) => typeof(PlanningController).GetMethod(f, P).Invoke(_pc, a);
        public DashPreview Jump(SpellDef s, Vector2Int aim, out List<PushMove> wave) { var a = new object[] { s, _me.plannedAnchor, aim, null, null }; var p = (DashPreview)Call("MoveSpellAim", a); wave = (List<PushMove>)a[4]; return p; }
        public void Dispose() => Object.DestroyImmediate(_go);
    }

    [Test]
    public void Plan_MudCountsWhereTheWalkStarts_NotWhereYouAre()
    {
        Map(); var me = Put("maga", V(14, 20), Team.Player, 8); int walk = me.EffectiveMoveStep; var mud = new SpellZone { Kind = SpellEffect.ZoneMud, TicksLeft = 9 }; mud.Cells.Add(V(15, 21)); _field.Zones.Add(mud); Assert.AreEqual(1, me.EffectiveMoveStep, "está na Lama");
        Queue(me, Step(V(24, 20), 1)); Queue(me, V(24 + 12, 20)); Assert.IsNull(Steps(me)[1].Warning, "o salto já a tirou da Lama"); PlanEditor.RemoveAt(me, 1); Assert.AreEqual(V(24, 20), me.plannedAnchor);
        using (var s = new Screen(this, me)) { s.Set("_retargetIdx", -1); s.Call("RefreshMoveZone"); Assert.IsTrue(s.Get<List<Vector2Int>>("_reachable").Contains(V(24 + walk + 3, 20)), "a área azul é a da Pressa, fora da Lama"); var dash = SpellCatalog.Get("Leap"); Assert.AreEqual(SpellResolver.Reach(me, dash, walk + 3), s.Jump(dash, V(30, 20), out _).MaxSteps, "e o Dash também"); }
        Cast(me, me.plannedSpells[0]); Assert.AreEqual(walk + 3, me.EffectiveMoveStep); me.hasteRounds = me.hasteStep = 0;
        me.TeleportTo(V(26, 20)); me.plannedSpells.Clear(); me.actionSequence.Clear(); me.plannedPath.Clear(); Queue(me, Step(V(13, 20))); Queue(me, V(13 + 12, 20)); Assert.AreEqual("Longe demais daqui (12 de 1)", Steps(me)[1].Warning, "o salto cai dentro dela");
    }

    [TestCase(1, false)] [TestCase(2, true)]
    public void Plan_LongWalkLeftFromTheLastRound_WarnsThatTheHasteIsOver(int level, bool lost)
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, 8); int walk = me.EffectiveMoveStep, far = walk + 3 * level; Assert.AreEqual(!lost, far <= WalkRoute.Limit(walk, 4), "premissa: um pouco mais longa que a andada ainda sai"); Queue(me, V(4 + far, 20), carried: true);
        var s = Steps(me)[0]; Assert.AreEqual(lost ? $"Longe demais daqui ({far} de {walk}): a Pressa acabou" : null, s.Warning); Assert.AreEqual(lost, s.Blocked); me.hasteRounds = 1; me.hasteStep = 3 * level; Assert.IsNull(Steps(me)[0].Warning, "com a Pressa ainda valendo, sai");
    }

    // ------------------------------------------------------------------ marcas de chão no alto

    /// <summary>ESCOLHE/ALVO, golpe, magia e mira: em cima do objeto a marca aparece na altura do corpo; no chão, no chão; no objeto vazio, em lugar nenhum.</summary>
    [Test]
    public void GroundMarks_AreAtTheHeightOfTheBodyStandingThere()
    {
        Map(m => { m.props.Add(new PropPlacement("MossBoulder", 24, 20)); m.props.Add(new PropPlacement("MossBoulder", 24, 30)); }); var me = Put("maga", V(14, 20), Team.Player, 12); Assert.IsNull(ActionFx.MarkLift(_grid, V(25, 21)), "ninguém em cima"); Cast(me, Step(V(24, 20))); float top = _grid.BodyLift(me.anchor, 4); Assert.Greater(top, 1f);
        foreach (var c in GridManager.FootprintCellsOf(me.anchor, 4)) { Assert.AreEqual(top, ActionFx.MarkLift(_grid, c), c.ToString()); Assert.IsNull(ActionFx.MarkLift(_grid, c + V(0, 10)), "o outro pedregulho está vazio"); } Assert.AreEqual(0f, ActionFx.MarkLift(_grid, V(14, 20))); Assert.AreEqual(2f, ActionFx.MarkLift(_grid, V(25, 31), 2f), "quem chama já sabe a altura");
        me.currentHP = 0; Assert.IsTrue(me.IsDead); Assert.IsNull(ActionFx.MarkLift(_grid, V(25, 21)), "morto não segura marca");
    }

    // ------------------------------------------------------------------ tutorial

    [TestCase(1)] [TestCase(8)]
    public void Tutorial_TellsTheRealReachAndTime_AndJumpsInsideIt(int intel)
    {
        Map(); var me = Put("herói", V(28, 30), Team.Player, intel); var go = new GameObject("dir"); go.SetActive(false); var d = go.AddComponent<TutorialDirector>(); d.PlayerUnit = me; d.Fera = Put("fera", V(40, 40), Team.Enemy); d.Grid = _grid; var l = TutorialScenario.Build(d).Find(x => x.id == "windstep"); var def = SpellCatalog.Get("WindStep"); int reach = SpellResolver.Reach(me, def), time = TickRules.Duration(me, ActionType.Spell, false, def);
        l.setup(); StringAssert.Contains($"{reach} células", l.instruction); StringAssert.Contains("no alto", l.instruction); StringAssert.DoesNotContain("5 células", l.instruction.Replace($"{reach} células", "")); var from = me.anchor; l.demo(); Assert.IsTrue(l.gate()); Assert.AreEqual(reach, ReachSearch.Chebyshev(from, me.anchor), "salta o alcance inteiro, e nada além"); Assert.IsNull(l.assertion());
        StringAssert.Contains($"{reach} células</b> em <b>{time} aç", l.feedbackFn()); Object.DestroyImmediate(go);
    }

    // ------------------------------------------------------------------ rede, mapa e arquivo

    [Test]
    public void Network_CarriesTheLanding_TheHaste_AndTheSameCost()
    {
        Map("MossBoulder", 24, 20); var me = Put("maga", V(14, 20), Team.Player, 12); var foe = Put("rival", V(18, 26), Team.Enemy); me.plannedSpells.Add(new PlannedSpell { SpellId = "WindStep", Boosts = Boosts(1, 2), TargetTile = V(18, 24), PlanEnd = V(18, 22) }); me.plannedSpells.Add(Step(V(24, 20)));
        me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 0 }); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 1 }); me.plannedPath.Add(V(32, 20)); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = 0 }); me.plannedMoveCount = 1; me.RefreshSqueeze();
        var wire = JsonUtility.FromJson<UnitPlanWire>(JsonUtility.ToJson(UnitPlanWire.FromUnit(me))); var extra = me.actionSequence.Select(a => a.SqueezeExtra).ToList(); var twin = Put("gêmea", V(14, 20), Team.Player, 12); UnitPlanWire.ApplyToUnit(wire, twin);
        Assert.AreEqual(V(18, 22), twin.plannedSpells[0].PlanEnd); Assert.IsNull(twin.plannedSpells[1].PlanEnd); Assert.AreEqual(Boosts(1, 2), twin.plannedSpells[0].Boosts); CollectionAssert.AreEqual(extra, twin.actionSequence.Select(a => a.SqueezeExtra)); Assert.AreEqual(0, extra[2], "descer do pedregulho não custa");
        var units = new List<Unit> { me }; var hash = typeof(UnitStateEntry).Assembly.GetType("PangeaSkirmish.LockstepBattleSync").GetMethod("ComputeStateHash"); ulong Hash() => (ulong)hash.Invoke(null, new object[] { units, _grid }); ulong before = Hash(); me.hasteRounds = 1; me.hasteStep = 3; ulong three = Hash(); me.hasteStep = 6; Assert.AreNotEqual(before, three); Assert.AreNotEqual(three, Hash());
        var entry = JsonUtility.FromJson<UnitStateEntry>(JsonUtility.ToJson(UnitStateEntry.From(me))); StringAssert.Contains("Pressa", UnitStateEntry.From(foe).DiffTo(entry)); entry.ApplyTo(twin); Assert.AreEqual((1, 6), (twin.hasteRounds, twin.hasteStep));
    }

    [Test]
    public void MapGrows_AndWhoIsOnTopStaysOnTop()
    {
        Map("MossBoulder", 20, 20); var me = Put("maga", V(12, 20), Team.Player, 12); Put("batedor", V(1, 1), Team.Player); Cast(me, Step(V(20, 20))); var was = me.anchor; Assert.IsTrue(MapExpansion.ExpandIfNeeded(_grid, _units, null)); Assert.AreNotEqual(was, me.anchor); Assert.AreEqual("MossBoulder", _grid.PerchOf(me.anchor, 4)?.id);
        Assert.AreEqual(0f, (me.transform.position - me.WorldOf(me.anchor)).magnitude, 1e-3f);
    }

    // ------------------------------------------------------------------ IA

    [Test]
    public void Beast_MayClimbToShoot_OnlyWhereTheRuleLands_AndKnowsTheWayDown()
    {
        Map("MossBoulder", 24, 20); var foe = Put("fera", V(24, 27), Team.Enemy, 10, 4, "WoodenStaff"); var me = Put("herói", V(38, 18), Team.Player, 6); foe.ownerId = BeastAI.OwnerId; foe.aiTier = 3; foe.aiRole = (int)BeastRole.Caster; foe.grimoire = new List<string> { "WindStep", "Ember" }; foe.currentStamina = foe.stats.MaxStamina;
        List<Cand> Offers() { var s = Sim(); var tp = new TeamPlanner(s, AiConfig.From(Tuning.Get(), 3, false)); tp.SeedBaselines(); var c = new List<Cand>(); tp.Gen.Generate(new SimPlan().Begin(s, 0, s.Units[0].Posture), 0, c, 400); foreach (var x in c) if (x.Kind == CandKind.Spell && x.SpellId == "WindStep") Assert.IsTrue(_grid.LandFits(x.Tile, 4) && ReachSearch.Chebyshev(foe.anchor, x.Tile) <= SpellResolver.Reach(foe, SpellBoosts.Apply(SpellCatalog.Get("WindStep"), x.Boosts)), x.Tile.ToString()); return c; }
        var offers = Offers(); Assert.IsTrue(offers.Any(c => c.Kind == CandKind.Spell && c.SpellId == "WindStep" && c.Tile == V(24, 20)), string.Join(", ", offers.Select(c => $"{c.Kind} {c.SpellId} {c.Tile}")));
        foe.TeleportTo(V(24, 20)); offers = Offers(); Assert.IsTrue(offers.Any(c => c.Kind == CandKind.Move && !_grid.OnTop(c.Dest, 4)), "sabe descer andando"); Assert.IsFalse(offers.Any(c => c.SpellId == "WindStep" && c.Prior < 300 && _grid.OnTop(c.Tile, 4)), "já está no melhor lugar");
    }

    [Test]
    public void DistanceToSomeoneOnTop_IsNeverInfinite()
    {
        Map(m => { m.props.Add(new PropPlacement("HollowTree", 24, 20)); Ridge(m, 36, 14, 41, 34); }); var t = new SimTerrain(_grid); int tree = t.GoalDist(V(10, 20), V(25, 21), 2, 4), ridge = t.GoalDist(V(24, 30), V(38, 24), 2, 4); Assert.Less(tree, 30); Assert.Less(ridge, 30); Assert.AreEqual(0, t.GoalDist(V(20, 20), V(25, 21), 2, 4), "colado na árvore");
        Assert.Less(t.GoalDist(V(25, 21), V(10, 20), 4, 3), 30, "quem está em cima sabe quanto falta descendo"); Assert.Less(t.GoalDist(V(37, 24), V(10, 20), 4, 4), 60); Assert.Greater(t.GoalDist(V(25, 21), V(10, 20), 4, 3), 3);
    }

    // ------------------------------------------------------------------ desenho

    [Test]
    public void Body_RisesVanishes_AndOnlyShowsUpWhereTheRulePutsIt([Values(1f / 60f, 1f / 8f)] float dt)
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); UnitModel3D.DashFxInEditor = true; me.modelId = "MagoFbx"; var m = me.Model3D != null ? me.Model3D : UnitModel3D.Attach(me, null, null, Color.blue, "", 1f, WeaponCatalog.Get("WoodenStaff")); void Frame() { m.Step(dt); DashFx.Runner.Step(dt, null); } Frame();
        var to = V(22, 20); Vector3 from = me.transform.position, feet = me.WorldOf(to); var cast = m.PlayFire(FireKind.Step, () => feet, m.ModelScale, 0f); float high = 0f; bool sky = false, gone = false; for (float t = 0f; t < 3f && !cast.Landed; t += dt) { Frame(); if (!cast.Landed) Assert.Less(Flat(m.RootWorld - from), 0.05f); high = Mathf.Max(high, m.RootWorld.y - from.y); sky |= m.InSky; }
        Assert.IsTrue(cast.Landed); Assert.Less(cast.Clock, DashFx.SkyDrop, "nunca pula do alto direto para a queda"); if (dt < 0.05f) Assert.Greater(high, m.ModelScale * 1.5f, "o corpo sobe de verdade"); me.TeleportTo(to);
        for (float t = 0f; t < 3f && cast.Clock < DashFx.SkyDown; t += dt) { Frame(); Assert.Less(Flat(m.RootWorld - feet), 0.05f, "nada de deslizar"); if (cast.Clock < DashFx.SkyDrop - dt) { Assert.IsFalse(Seen(m), "no alto não há corpo na tela"); gone = true; } } if (dt < 0.05f) { Assert.IsTrue(sky); Assert.IsTrue(gone); } Assert.GreaterOrEqual(cast.Clock, DashFx.SkyDown);
        for (float t = 0f; t < 4f; t += dt) Frame(); Assert.IsFalse(m.InSky); Assert.Less((m.RootWorld - feet).magnitude, 0.05f); Assert.AreEqual(0, DashFx.Runner.Alive);
    }
    private static bool Seen(UnitModel3D m) => m.GetComponentsInChildren<SkinnedMeshRenderer>().Any(r => r.transform.lossyScale.y > 0.01f);
    private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

    [Test]
    public void InTheArmies_TheBodyNeverShowsAtTheDestinationBeforeFalling()
    {
        Map(); var me = Put("maga", V(12, 20), Team.Player, 8); UnitModel3D.DashFxInEditor = true; DashFx.Light = true; me.modelId = "MagoFbx"; var m = me.Model3D != null ? me.Model3D : UnitModel3D.Attach(me, null, null, Color.blue, "", 1f, WeaponCatalog.Get("WoodenStaff")); m.Step(0.02f); var to = V(22, 20); var feet = me.WorldOf(to); m.PlayFire(FireKind.Step, () => feet, m.ModelScale, 0f); me.TeleportTo(to); m.Step(0.02f); Assert.IsTrue(m.InSky && !Seen(m), "sumido desde o primeiro quadro"); for (int i = 0; i < 200; i++) { DashFx.Runner.Step(0.02f, null); m.Step(0.02f); } Assert.IsFalse(m.InSky); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    // ------------------------------------------------------------------ sorteio: jogo e simulador

    /// <summary>Objetos, cristas e Muralhas ao acaso, com saltos, Ondas, golpes nos objetos e quedas: ninguém fica mal posto, e a andada do simulador é a do jogo.</summary>
    [Test]
    public void Fuzz_NobodyEndsMisplaced_AndTheSimulatorWalksTheSame([Values(1, 2, 3, 4, 5)] int seed)
    {
        var r = new System.Random(seed); string[] ids = { "MossBoulder", "Stump", "GiantTree", "HollowTree", "MossRock", "FallenLog", "EdgeRoots", "SmallRock" }; var taken = new List<RectInt>();
        Map(m =>
        {
            Ridge(m, 38, 8, 43, 30); Ridge(m, 8, 38, 26, 40); for (int x = 46; x < W; x++) for (int y = 0; y < H; y++) m.heights[m.Flat(x, y)] = 6;
            for (int t = 0; t < 70; t++) { var p = new PropPlacement(ids[r.Next(ids.Length)], r.Next(3, 32), r.Next(3, 32), r.Next(4)); var box = new RectInt(p.x - 1, p.y - 1, p.Size.x + 2, p.Size.y + 2); if (taken.Any(o => o.Overlaps(box))) continue; taken.Add(box); m.props.Add(p); }
        });
        int[] sizes = { 4, 3, 2, 4, 3, 2, 4 }; for (int i = 0; i < sizes.Length; i++) for (int t = 0; t < 400; t++) { var a = V(r.Next(3, 50), r.Next(3, 42)); if (!_grid.IsAnchorInBounds(a, sizes[i]) || _units.Any(u => GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, a, sizes[i]))) continue; Put("u" + i, a, i % 2 == 0 ? Team.Player : Team.Enemy, r.Next(2, 14), sizes[i]); break; }
        foreach (var u in _units) { u.stats.VIT = 400; u.currentHP = u.stats.MaxHP; } int tops = 0;
        for (int step = 0; step < 24; step++)
        {
            var me = _units[r.Next(_units.Count)]; int pick = r.Next(10), fp = me.stats.Footprint, reach = SpellResolver.Reach(me, SpellCatalog.Get("WindStep")); string log;
            if (pick < 6)
            {   // de preferência no alto de alguma coisa
                var aims = new List<Vector2Int>(); for (int x = -reach; x <= reach; x++) for (int y = -reach; y <= reach; y++) if (_grid.OnTop(me.anchor + V(x, y), fp) && _grid.LandFits(me.anchor + V(x, y), fp)) aims.Add(me.anchor + V(x, y)); var ps = Step(aims.Count > 0 ? aims[r.Next(aims.Count)] : me.anchor + V(r.Next(-reach, reach + 1), r.Next(-reach, reach + 1)), r.Next(3), r.Next(3));
                var s0 = InSim(me, ps); log = Cast(me, ps); for (int i = 0; i < _units.Count; i++) Assert.AreEqual(_units[i].anchor, s0.Units[i].Anchor, $"semente {seed}, passo {step}: {_units[i].unitName} no simulador\n{log}"); Assert.AreEqual((me.hasteRounds, me.hasteStep), (s0.Units[_units.IndexOf(me)].HasteRounds, s0.Units[_units.IndexOf(me)].HasteStep));
            }
            else if (pick < 8 && _grid.Props.Count > 0) { var p = _grid.Props[r.Next(_grid.Props.Count)]; _grid.Hit(p.Anchor, r.Next(5, 60)); log = "golpe em " + p.id; }
            else if (pick < 9) { Raise(me, me.anchor + V(r.Next(-8, 9), r.Next(-8, 9)), me.anchor + V(r.Next(-8, 9), r.Next(-8, 9))); log = "Muralha"; }
            else log = string.Join(" ", SpellResolver.EndRoundWalls(_units, _grid, _field));
            string at = $"semente {seed}, passo {step}: {log}"; Sane(at); var sim = new SimTerrain(_grid); var s = Sim();
            foreach (var u in _units)
            {
                int n = u.stats.Footprint; if (_grid.OnTop(u.anchor, n)) tops++; Assert.AreEqual(_grid.GetHeight(AttackShape.Center(u.anchor, n).x, AttackShape.Center(u.anchor, n).y) + (_grid.PerchOf(u.anchor, n) is PropPlacement on ? PropCatalog.Get(on.id).Rise : 0), _grid.FeetLevel(u.anchor, n));
                var game = _grid.GetMoveDistances(u.anchor, 9, n); CollectionAssert.AreEquivalent(game.Keys, sim.ReachableMove(u.anchor, 9, n), $"{at}: {u.unitName}"); foreach (var a in game.Keys) if (_grid.PerchOf(a, n) != null) Assert.AreSame(_grid.PerchOf(u.anchor, n), _grid.PerchOf(a, n), $"{at}: {u.unitName} subiu andando em {a}");
                var far = game.Keys.OrderByDescending(k => game[k]).ThenBy(k => k.x).ThenBy(k => k.y).First(); CollectionAssert.AreEqual(_grid.GetMoveRoute(u.anchor, far, n, 9), sim.Route(u.anchor, far, n, 9, s.Field), $"{at}: rota de {u.unitName}"); Assert.AreEqual(Mathf.Max(0, _grid.MoveGaps(u.anchor, far, n, 9)), Mathf.Max(0, sim.MoveGaps(u.anchor, far, n, 9)), $"{at}: vãos de {u.unitName}");
            }
        }
        Assert.Greater(tops, 10, "o sorteio tem de pôr gente no alto");
    }
}
