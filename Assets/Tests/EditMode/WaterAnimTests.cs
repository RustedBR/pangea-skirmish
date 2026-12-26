using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Magias de água (2026-12-26): gestos em todas as posturas e no urso, a Onda que junta e estoura, a cura que alcança quem a regra cura, a lama que fica e o corpo encharcado.</summary>
public class WaterAnimTests
{
    private static readonly string[] Bodies = { "AventureiroFbx", "MagoFbx", "GuerreiroFbx", "TanqueFbx", "ArqueiraFbx" }, Poses = { "shield", "sword", "dual", "staff", "greataxe", "bow", "unarmed" }, Gestures = { "jet", "cure", "mire", "tide" };
    private readonly List<Unit> _units = new List<Unit>(); private Unit _u;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); _u = New("P"); UnitModel3D.DashFxInEditor = false; DashFx.Light = false; }
    [TearDown]
    public void TearDown()
    {
        UnitModel3D.DashFxInEditor = false; DashFx.Light = false; UnitRegistry.Clear(); foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear();
        foreach (var f in Object.FindObjectsByType<DashFx>(FindObjectsSortMode.None)) Object.DestroyImmediate(f.gameObject);
    }
    private Unit New(string name) { var u = TestKit.Unit(name, footprint: 4); _units.Add(u); return u; }
    private UnitModel3D Model(string body, string weapon, string offhand = "")
    {
        if (body == "Urso") return UnitModel3D.Attach(_u, null, null, Color.red, "Urso", 1f, WeaponCatalog.Get("Claws"));
        _u.modelId = body; var m = UnitModel3D.Attach(_u, null, null, Color.blue, "", 1f, WeaponCatalog.Get(weapon)); if (offhand != "") m.EquipOffhand(offhand); return m;
    }
    private static void Run(UnitModel3D m, float seconds) { for (float t = 0f; t < seconds; t += 0.02f) { m.Step(0.02f); DashFx.Runner.Step(0.02f, null); } }
    private static float Lands(UnitModel3D m, DashFx.Cast c) { float t = 0f; while (!c.Landed && t < 3f) { Run(m, 0.02f); t += 0.02f; } return t; }
    private static float Paint(UnitModel3D m, string prop)
    {
        var b = new MaterialPropertyBlock(); float max = 0f;
        foreach (var r in m.GetComponentsInChildren<Renderer>()) for (int i = 0; i < r.sharedMaterials.Length; i++) { r.GetPropertyBlock(b, i); max = Mathf.Max(max, b.GetFloat(prop)); }
        return max;
    }

    [Test]
    public void EveryBody_HasTheFourGestures_InEveryPosture([ValueSource(nameof(Bodies))] string body)
    {
        var set = Resources.Load<GameObject>("Models/Base/" + body).GetComponentInChildren<WeaponClips>();
        foreach (var g in Gestures) foreach (var p in Poses) { var c = set.Water.Get(g + "_" + p); Assert.IsNotNull(c, $"{body}: falta {g}_{p}"); Assert.That(c.length, Is.InRange(1.0f, 1.45f), c.name); Assert.AreSame(c, set.Find(c.name, out var bank)); Assert.AreSame(set.Water, bank); }
        var bear = Resources.Load<GameObject>("Models/Base/Urso").GetComponentInChildren<MonsterClips>(); foreach (var g in Gestures) Assert.IsNotNull(bear.Get(g), "urso sem " + g);
    }

    [TestCase("WaterJet", FireKind.Jet)] [TestCase("Balm", FireKind.Cure)] [TestCase("Mud", FireKind.Mire)] [TestCase("MindTide", FireKind.Tide)] [TestCase("Steam", FireKind.Boil)]
    public void EachWaterSpell_HasItsOwnKind(string id, FireKind kind) { Assert.IsTrue(UnitModel3D.TryFire(SpellCatalog.Get(id), out var k)); Assert.AreEqual(kind, k); }

    [Test]
    public void Wave_GathersOnTheChest_AndBurstsLater([Values("GuerreiroFbx", "Urso")] string body)
    {
        var m = Model(body, ""); UnitModel3D.DashFxInEditor = true; Run(m, 0.1f); float plain = Lands(m, m.PlayFire(FireKind.Jet, () => _u.transform.position + Vector3.right * 9f, 5f, 0f)); Run(m, 4f);
        float wave = Lands(m, m.PlayFire(FireKind.Jet, () => _u.transform.position + Vector3.right * 9f, 5f, 0f, 1f, 1)); Assert.AreEqual(DashFx.SurgeSeconds, wave - plain, 0.05f); Run(m, 5f); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void FarTargets_TakeLongerToReach_ButNeverDouble([Values(FireKind.Jet, FireKind.Mire, FireKind.Tide, FireKind.Snap, FireKind.Magma)] FireKind kind)
    {
        var m = Model("MagoFbx", "WoodenStaff"); UnitModel3D.DashFxInEditor = true; Run(m, 0.1f); float near = Lands(m, m.PlayFire(kind, () => _u.transform.position + Vector3.right * m.ModelScale, 5f, 0f)); Run(m, 4f);
        float far = Lands(m, m.PlayFire(kind, () => _u.transform.position + Vector3.right * m.ModelScale * 5f, 5f, 0f)); Assert.Greater(far, near + 0.03f, "vê-se a magia atravessar o campo"); Assert.Less(far, near * 2f); Run(m, 5f); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void RangeAndArea_MakeItBigger() { Assert.Greater(DashFx.FireGrow(0, 0, 3), DashFx.FireGrow(0, 0, 1)); Assert.Greater(DashFx.FireGrow(3, 0, 0), DashFx.FireGrow(1, 0, 0)); Assert.AreEqual(1f, DashFx.FireGrow(1, 0, 0)); }

    [Test]
    public void Balm_WrapsExactlyWhoTheRuleHeals()
    {
        var map = MapData.CreateEmpty(40, 40); var grid = new GameObject("g").AddComponent<GridManager>(); grid.sourceMap = map; grid.width = 40; grid.height = 40; grid.Build();
        try
        {
            Unit Put(string n, Vector2Int at, Team team, int hp) { var u = New(n); u.team = team; u.Init(grid, at, Color.white, CharacterSpriteCatalog.Default); u.currentHP = hp; return u; }
            var me = Put("eu", new Vector2Int(10, 10), Team.Player, 5); var near = Put("perto", new Vector2Int(18, 10), Team.Player, 5); var foe = Put("fera", new Vector2Int(18, 14), Team.Enemy, 5); var far = Put("longe", new Vector2Int(30, 30), Team.Player, 5); var all = new List<Unit> { me, near, foe, far };
            var ps = new PlannedSpell { SpellId = "Balm", TargetUnit = near, TargetTile = near.anchor }; var c = SpellResolver.AimCenter(me, ps); int r = SpellResolver.AreaRadius(ps.Def); var wrapped = all.Where(u => SpellResolver.Heals(me, u, c, r)).ToList();
            SpellResolver.Resolve(me, ps, all, grid, null); CollectionAssert.AreEquivalent(all.Where(u => u.currentHP > 5).ToList(), wrapped); CollectionAssert.AreEqual(new[] { near }, wrapped);
        }
        finally { Object.DestroyImmediate(grid.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig); }
    }

    [Test]
    public void Balm_DrawsMoreForMoreAllies_AndWorksWithNobody([Values(0, 1, 3)] int allies)
    {
        var m = Model("ArqueiraFbx", "ShortBow"); UnitModel3D.DashFxInEditor = true; Run(m, 0.1f); var folk = Enumerable.Range(0, allies).Select(i => ((System.Func<Vector3>)(() => Vector3.right * (6f + 5f * i)), 5f)).ToList();
        var c = m.PlayFire(FireKind.Cure, () => Vector3.right * 6f, 5f, 1.7f, 1f, 0, folk); Lands(m, c); Assert.IsTrue(c.Landed); Assert.GreaterOrEqual(DashFx.Runner.FireBits, 5 + 25 * allies); Run(m, 5f); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void MudStays_WhileTheZoneLives_LikeLavaAndSteam()
    {
        foreach (var kind in new[] { SpellEffect.ZoneMud, SpellEffect.ZoneLava, SpellEffect.ZoneSteam, SpellEffect.ZoneSandstorm })
        {
            var grid = new GameObject("g").AddComponent<GridManager>(); var z = new SpellZone { Kind = kind, Name = "z" }; z.Cells.Add(Vector2Int.zero); Assert.AreEqual(kind != SpellEffect.ZoneSandstorm, FireZone.Attach(z, grid), kind.ToString());
            Assert.AreEqual(kind != SpellEffect.ZoneSandstorm ? 1 : 0, z.Visuals.Count); foreach (var v in z.Visuals) Object.DestroyImmediate(v); Object.DestroyImmediate(grid.gameObject);
        }
        var key = new object(); var inside = new List<(Vector3, float)> { (Vector3.zero, 5f) };
        for (float t = 0f; t < 6f; t += 0.02f) { DashFx.Runner.KeepZone(key, Vector3.zero, Vector3.right * 1.7f, Vector3.forward * 1.7f, 5f, false, true, inside); DashFx.Runner.Step(0.02f, null); if (t > 1f) Assert.Greater(DashFx.Runner.Alive, 0, "a lama não some antes da zona"); }
        for (float t = 0f; t < 3f; t += 0.02f) DashFx.Runner.Step(0.02f, null); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void Soaked_WetsTheBody_AndDries([Values("GuerreiroFbx", "Urso")] string body)
    {
        var m = Model(body, "IronSword"); UnitModel3D.DashFxInEditor = true; Run(m, 0.2f); Assert.AreEqual(0f, Paint(m, "_WetBody")); Assert.AreEqual(0, DashFx.Runner.Alive);
        _u.soakedRounds = 2; Run(m, 1f); Assert.AreEqual(1f, m.WetLevel, 0.01f); Assert.Greater(Paint(m, "_WetBody"), 0.9f); Assert.Greater(DashFx.Runner.Alive, 1); Assert.AreEqual(0f, Paint(m, "_BurnBody"), "molhado não acende");
        _u.soakedRounds = 0; Run(m, 3f); Assert.AreEqual(0f, Paint(m, "_WetBody")); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void Water_PutsTheFireOut_WithSteam_ButAFireThatEndsAloneDoesNotHiss()
    {
        var heard = new List<string>(); DashFx.Heard = (n, v) => heard.Add(n);
        try
        {
            var m = Model("GuerreiroFbx", "IronSword"); UnitModel3D.DashFxInEditor = true; _u.burningTicks = 6; Run(m, 0.5f); _u.burningTicks = 0; Run(m, 0.1f); CollectionAssert.Contains(heard, "sfx_steam", "apagado antes da hora");
            Run(m, 3f); heard.Clear(); _u.burningTicks = 1; Run(m, 0.5f); _u.burningTicks = 0; Run(m, 0.5f); CollectionAssert.DoesNotContain(heard, "sfx_steam", "queimou até o fim");
        }
        finally { DashFx.Heard = null; }
    }

    [Test]
    public void EverySound_Exists_AndDoesNotReplaceTheOldHeal()
    {
        foreach (var s in new[] { "sfx_water_coil", "sfx_jet", "sfx_splash", "sfx_water_gather", "sfx_water_burst", "sfx_balm_gather", "sfx_balm_flow", "sfx_balm", "sfx_mud_gather", "sfx_mud_slam", "sfx_mud", "sfx_tide_gather", "sfx_tide", "sfx_tide_grab", "sfx_mana_in", "sfx_heal" })
        { var c = Resources.Load<AudioClip>("Audio/" + s); Assert.IsNotNull(c, s); Assert.Less(c.length, 1.7f, s); }
    }

    [Test]
    public void Water_NeverReachesTheRules([Values(FireKind.Jet, FireKind.Cure, FireKind.Mire, FireKind.Tide)] FireKind kind)
    {
        var m = Model("MagoFbx", "WoodenStaff"); UnitModel3D.DashFxInEditor = true; int hp = _u.currentHP, mana = _u.currentMana; var at = _u.anchor;
        BattleRng.Seed(77); int a = BattleRng.Roll10000(); BattleRng.Seed(77); m.PlayFire(kind, () => Vector3.right * 9f, 5f, 1.7f, 1f, 2, new List<(System.Func<Vector3>, float)> { (() => Vector3.right * 9f, 5f) }); Run(m, 2f);
        Assert.AreEqual(a, BattleRng.Roll10000()); Assert.AreEqual(hp, _u.currentHP); Assert.AreEqual(mana, _u.currentMana); Assert.AreEqual(at, _u.anchor);
    }
}
