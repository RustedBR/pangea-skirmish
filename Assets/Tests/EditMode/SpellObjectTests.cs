// SpellObjectTests.cs — magias miradas em árvore, rocha e crista (2026-12-26, Marcus: "deveria ser possível tentar quebrar objetos com magias").

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class SpellObjectTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>();
    private static readonly Vector2Int Half = new Vector2Int(2, 2);

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); SpellResolver.NoDodge = false; }

    [TearDown]
    public void TearDown()
    {
        UnitRegistry.Clear();
        foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject);
        _units.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    private void Map(params PropPlacement[] props) => Map(null, props);
    private void Map(System.Action<MapData> more, params PropPlacement[] props)
    {
        var map = MapData.CreateEmpty(40, 40); foreach (var p in props) map.props.Add(p); more?.Invoke(map);
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = 40; _grid.height = 40; _grid.Build();
    }

    private Unit Put(string name, Vector2Int at, Team team, int intel = 2)
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = "IronSword";
        u.stats = new UnitStatBlock { STR = 3, VIT = 3, DEX = 3, AGI = 3, INT = intel, WIS = 2 }.ToAttributeStats();
        u.Init(_grid, at, Color.white, CharacterSpriteCatalog.Default); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u);
        return u;
    }

    private static PlannedSpell At(string id, Vector2Int cell) => new PlannedSpell { SpellId = id, TargetTile = cell - Half };
    private int Hp(Vector2Int cell) => _grid.BlockInfo(cell, out _, out int hp, out _) ? hp : 0;
    private string Cast(Unit me, PlannedSpell ps, SpellField field = null) => string.Join(" ", SpellResolver.Resolve(me, ps, _units, _grid, field));
    private SpellPreview Aim(Unit me, PlannedSpell ps) => PlanSimulator.SpellAim(ps.Def, me, me.anchor, ps.TargetTile, -1, PlanPreview.Bodies(_units, me, out int i), i, false);

    [Test]
    public void SingleTarget_BurnsTheTree_AndNobodyBesideIt()
    {
        Map(new PropPlacement("GiantTree", 18, 10));
        var me = Put("maga", new Vector2Int(10, 10), Team.Player); var foe = Put("fera", new Vector2Int(18, 14), Team.Enemy); int life = foe.currentHP;
        var ps = At("Ember", new Vector2Int(19, 12));   // 4×4 em volta da célula pisa na fera: mesmo assim é a árvore
        CollectionAssert.IsEmpty(SpellResolver.DamageTargets(me, ps, _units), "ninguém precisa esquivar");
        string log = Cast(me, ps);
        Assert.AreEqual(30 - 3 * 3, Hp(new Vector2Int(19, 12)), log); Assert.AreEqual(life, foe.currentHP); StringAssert.Contains("racha a árvore", log); StringAssert.Contains("em chamas", log);
        _grid.TryBlockAt(new Vector2Int(19, 12), out var id); Assert.AreEqual(BlockElements.BurnRounds, _grid.BurnRoundsLeft(id));
    }

    [Test]
    public void WhatTheAimSays_IsWhatHappens([Values("Ember", "WaterJet", "StoneShard", "Gust", "Explosion", "Magma", "ArcaneFlame")] string spell,
        [Values("GiantTree", "HollowTree", "FallenLog", "MossBoulder", "MossRock", "SmallRock", "EdgeRoots", "Stump")] string prop)
    {
        Map(new PropPlacement(prop, 17, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var cell = new Vector2Int(17, 11);
        Assume.That(_grid.TryBlockAt(cell, out _)); _grid.Hit(cell, 5); int before = Hp(cell); int max = PropCatalog.Get(prop).hp;   // ferido, para a cura aparecer
        var ps = At(spell, cell); var p = Aim(me, ps); Assert.IsFalse(p.Held); Assert.AreEqual(1, p.Blocks.Count); var b = p.Blocks[0]; Assert.AreEqual(before, b.Hp);
        string log = Cast(me, ps, new SpellField());
        Assert.AreEqual(Mathf.Clamp(before - b.Damage, 0, max), Hp(cell), log); Assert.AreEqual(b.Falls, Hp(cell) == 0, log);
        Assert.AreEqual(b.Damage > 0 || spell == "Magma", p.Good, p.Label);
    }

    [Test]
    public void Earth_BreaksStone_AndFireOnlyHardensIt()
    {
        Map(new PropPlacement("MossRock", 17, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var cell = new Vector2Int(18, 11);
        Assert.AreEqual("Racha a rocha (28/28): tira 9", Aim(me, At("StoneShard", cell)).Label);
        var fire = Aim(me, At("Ember", cell)); Assert.IsFalse(fire.Good); Assert.AreEqual("Não fere a rocha: esse elemento fortalece", fire.Label);
        for (int i = 0; i < 3; i++) Cast(me, At("StoneShard", cell)); Assert.AreEqual(1, Hp(cell)); Assert.AreEqual("Quebra a rocha (1/28)", Aim(me, At("StoneShard", cell)).Label);
        Cast(me, At("StoneShard", cell)); Assert.IsFalse(_grid.TryBlockAt(cell, out _), "caiu"); Assert.IsTrue(_grid.IsAnchorInBounds(new Vector2Int(17, 10), 3), "o caminho abriu");
    }

    [Test]
    public void Area_BurstsOnTheNearFace_AndKeepsThatPoint_WhenTheTreeFalls()
    {
        Map(new PropPlacement("GiantTree", 18, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var cell = new Vector2Int(20, 12);
        var ps = At("Explosion", cell); var face = SpellResolver.AimCenter(me, ps); Assert.AreEqual(18, face.x, "bate na face de cá"); Assert.AreEqual((face, 1), SpellResolver.VisualAim(me, ps)); Assert.AreEqual(face, Aim(me, ps).Aim);
        CollectionAssert.AreEquivalent(SpellResolver.PreviewCells(me, ps), Aim(me, ps).Cells);
        var near = Put("fera", new Vector2Int(14, 10), Team.Enemy); near.stats.INT = 0; int life = near.currentHP;
        _grid.Hit(cell, 29); string log = Cast(me, ps);   // com 1 de vida, cai no meio da conta
        Assert.IsFalse(_grid.TryBlockAt(cell, out _), log); Assert.Less(near.currentHP, life, "quem estava colado do lado de cá também leva: " + log);
    }

    [Test]
    public void Magma_FallsOnTheObject_AndThePoolStays()
    {
        Map(new PropPlacement("Stump", 17, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var field = new SpellField(); var cell = new Vector2Int(18, 12);
        var ps = At("Magma", cell); var center = SpellResolver.AimCenter(me, ps); string log = Cast(me, ps, field); Assert.AreEqual(18 - 9, Hp(cell), log);
        Assert.AreEqual(1, field.Zones.Count); Assert.IsTrue(field.Zones[0].Cells.Contains(center)); Assert.AreEqual(9, field.Zones[0].Cells.Count);
        SpellResolver.TickEffects(_units, field); Assert.AreEqual(9, Hp(cell), "a poça não fere de novo a cada tick");
    }

    [Test]
    public void Steam_CanCoverAnObject_WithoutHurtingIt_AndManaOrHealingCannotAimIt()
    {
        Map(new PropPlacement("GiantTree", 18, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var field = new SpellField(); var cell = new Vector2Int(19, 11);
        var p = Aim(me, At("Steam", cell)); Assert.IsTrue(p.Good, p.Label); Cast(me, At("Steam", cell), field); Assert.AreEqual(1, field.Zones.Count); Assert.AreEqual(30, Hp(cell));
        Assert.IsFalse(SpellResolver.CanAimObject(SpellCatalog.Get("MindTide"))); Assert.IsFalse(SpellResolver.CanAimObject(SpellCatalog.Get("Balm"))); Assert.IsFalse(SpellResolver.CanAimObject(SpellCatalog.Get("Dash")));
    }

    [Test]
    public void AnotherTreeInTheWay_HoldsTheSpell_AndTakesIt()
    {
        Map(new PropPlacement("GiantTree", 16, 10), new PropPlacement("GiantTree", 22, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player);
        var ps = At("Ember", new Vector2Int(23, 12)); var p = Aim(me, ps); Assert.IsTrue(p.Held); Assert.AreEqual("Parede no caminho: a magia para ali", p.Label);
        Cast(me, ps); Assert.AreEqual(30, Hp(new Vector2Int(23, 12))); Assert.AreEqual(21, Hp(new Vector2Int(17, 12))); Assert.AreEqual(16, SpellResolver.VisualAim(me, ps).anchor.x);
    }

    [Test]
    public void TheTreeFellBefore_TheSpellIsAPlainGroundShot()
    {
        Map(new PropPlacement("GiantTree", 18, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var ps = At("Ember", new Vector2Int(19, 12));
        _grid.Hit(new Vector2Int(19, 12), 99); StringAssert.Contains("sem alvo", Cast(me, ps)); Assert.IsFalse(SpellResolver.ObjectAim(me, ps, out _, out _));
        var foe = Put("fera", new Vector2Int(18, 10), Team.Enemy); int life = foe.currentHP; foe.stats.INT = 0; Cast(me, ps); Assert.Less(foe.currentHP, life, "quem está no lugar leva");
    }

    [Test]
    public void Homing_IsKept_WhenTheSpellHitsAnObject()
    {
        Map(new PropPlacement("GiantTree", 18, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player); me.curveReady = true;
        Cast(me, At("Ember", new Vector2Int(19, 12))); Assert.IsTrue(me.curveReady); Assert.IsFalse(me.teleguiadoOrigin.HasValue, "não é erro");
        me.teleguiadoOrigin = new Vector2Int(5, 5); Assert.IsFalse(SpellResolver.ObjectAim(me, At("Ember", new Vector2Int(19, 12)), out _, out _), "o re-lançamento mira gente");
    }

    /// <summary>Parede de terreno (crista) de 2 blocos de fundura, x 15..17 e 18..20.</summary>
    private void RidgeMap() => Map(m =>
    {
        for (int i = 0; i < m.heights.Length; i++) m.heights[i] = 3;
        m.wallCells = new bool[40 * 40]; m.rampCells = new bool[40 * 40]; m.generated = true; m.genSeed = 1;
        for (int x = 15; x <= 20; x++) for (int y = 9; y <= 14; y++) { int f = m.Flat(x, y); m.heights[f] = 13; m.wallCells[f] = true; }
    });

    [Test]
    public void Ridge_IsHitOnTheFirstBlock_NeverTheOneBehind()
    {
        RidgeMap(); var me = Put("maga", new Vector2Int(8, 9), Team.Player); Vector2Int near = new Vector2Int(17, 11), far = new Vector2Int(19, 11);
        var p = Aim(me, At("StoneShard", near)); Assert.IsTrue(p.Good, p.Label); Assert.AreEqual("Racha a crista (20/20): tira 9", p.Label); Assert.AreEqual(9, p.Cells.Count);
        Assert.AreEqual(15, SpellResolver.AimCenter(me, At("StoneShard", near)).x, "a face de cá");
        Assert.IsTrue(Aim(me, At("StoneShard", far)).Held, "a crista da frente segura");
        Cast(me, At("StoneShard", far)); Assert.AreEqual(20, Hp(far)); Assert.AreEqual(11, Hp(near));
        Cast(me, At("StoneShard", near)); Cast(me, At("StoneShard", near)); Assert.IsFalse(_grid.TryBlockAt(near, out _), "abriu passagem");
        Assert.IsFalse(Aim(me, At("StoneShard", far)).Held); Cast(me, At("StoneShard", far)); Assert.AreEqual(11, Hp(far), "agora chega na de trás");
    }

    [Test]
    public void BorderObjects_CanBeAimed_EvenWhenNoBodyFitsThere()
    {
        Map(new PropPlacement("SmallRock", 0, 10)); var me = Put("maga", new Vector2Int(5, 9), Team.Player); var cell = new Vector2Int(0, 10); var ps = At("StoneShard", cell);
        Assert.Less(ps.TargetTile.x, 0); Assert.IsTrue(Aim(me, ps).Good); Cast(me, ps); Assert.AreEqual(1, Hp(cell));
    }

    [Test]
    public void Label_CountsEqualBlocksOnce()
    {
        RidgeMap(); var me = Put("maga", new Vector2Int(8, 9), Team.Player); var cell = new Vector2Int(15, 11);   // a área 3×3 pega duas cristas
        var fire = Aim(me, At("Explosion", cell)); Assert.AreEqual(2, fire.Blocks.Count); Assert.IsFalse(fire.Good); Assert.AreEqual("Não fere a crista: esse elemento fortalece", fire.Label);
        StringAssert.EndsWith(" · Crista (2): tira 9", Aim(me, At("Magma", cell)).Label);
    }

    [Test]
    public void TheEdgeOfATree_AimsTheTree_AndFreeGroundStaysGround()
    {
        const System.Reflection.BindingFlags P = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        Map(new PropPlacement("GiantTree", 18, 10)); var me = Put("maga", new Vector2Int(10, 10), Team.Player); me.plannedAnchor = me.anchor;
        var go = new GameObject("Plan"); go.SetActive(false); var pc = go.AddComponent<PlanningController>(); var ty = typeof(PlanningController);
        void Set(string f, object v) => ty.GetField(f, P).SetValue(pc, v); object Call(string f, params object[] a) => ty.GetMethod(f, P).Invoke(pc, a);
        Set("_grid", _grid); Set("_overlay", GroundOverlay.For(_grid)); Set("_allUnits", _units); Set("_controlled", me); Set("_pendingSpell", SpellCatalog.Get("Ember")); Call("RefreshSpellZone");
        Vector2Int? Obj(int x, int y) => (Vector2Int?)Call("SpellObjectAt", new Vector2Int(x, y), (Vector2Int?)(new Vector2Int(x, y) - Half), 4);
        Assert.AreEqual(new Vector2Int(19, 12), Obj(19, 12)); Assert.AreEqual(new Vector2Int(18, 12), Obj(17, 12), "raiz desenhada fora do tronco"); Assert.IsNull(Obj(15, 12), "chão livre");
        Assert.AreEqual(new Vector2Int(18, 13), Obj(18, 14));
        // alcança a face de cá: o objeto inteiro vale; uma célula mais longe, nada
        int reach = SpellResolver.Reach(me, SpellCatalog.Get("Ember")); var cells = (HashSet<Vector2Int>)ty.GetField("_spellObjects", P).GetValue(pc);
        me.plannedAnchor = new Vector2Int(18 - 3 - reach, 10); Call("RefreshSpellZone"); Assert.AreEqual(16, cells.Count, $"alcance {reach}");
        me.plannedAnchor = new Vector2Int(18 - 4 - reach, 10); Call("RefreshSpellZone"); Assert.AreEqual(0, cells.Count); Object.DestroyImmediate(go);
    }
}
