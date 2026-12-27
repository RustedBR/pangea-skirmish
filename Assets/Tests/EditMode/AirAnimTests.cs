using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Magias de ar (2026-12-27): gestos em todas as posturas e no urso, o sopro que segue ou volta, o salto que some e cai no lugar certo e o vento nos pés de quem tem Pressa.</summary>
public class AirAnimTests
{
    private static readonly string[] Bodies = { "AventureiroFbx", "MagoFbx", "GuerreiroFbx", "TanqueFbx", "ArqueiraFbx" }, Poses = { "shield", "sword", "dual", "staff", "greataxe", "bow", "unarmed" }, Gestures = { "gust", "pull", "step" };
    private Unit _u;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); _u = TestKit.Unit("P", footprint: 4); UnitModel3D.DashFxInEditor = false; DashFx.Light = false; }
    [TearDown]
    public void TearDown()
    {
        UnitModel3D.DashFxInEditor = false; DashFx.Light = false; UnitRegistry.Clear(); if (_u != null) Object.DestroyImmediate(_u.gameObject);
        foreach (var f in Object.FindObjectsByType<DashFx>(FindObjectsSortMode.None)) Object.DestroyImmediate(f.gameObject);
    }
    private UnitModel3D Model(string body, string weapon, string offhand = "")
    {
        if (body == "Urso") return UnitModel3D.Attach(_u, null, null, Color.red, "Urso", 1f, WeaponCatalog.Get("Claws"));
        _u.modelId = body; var m = UnitModel3D.Attach(_u, null, null, Color.blue, "", 1f, WeaponCatalog.Get(weapon)); if (offhand != "") m.EquipOffhand(offhand); return m;
    }
    private static void Run(UnitModel3D m, float seconds) { for (float t = 0f; t < seconds; t += 0.02f) { m.Step(0.02f); DashFx.Runner.Step(0.02f, null); } }
    private Transform Root(UnitModel3D m) => (Transform)typeof(UnitModel3D).GetField("_root", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(m);

    [Test]
    public void EveryBody_HasTheThreeGestures_InEveryPosture([ValueSource(nameof(Bodies))] string body)
    {
        var set = Resources.Load<GameObject>("Models/Base/" + body).GetComponentInChildren<WeaponClips>();
        foreach (var g in Gestures) foreach (var p in Poses) { var c = set.Air.Get(g + "_" + p); Assert.IsNotNull(c, $"{body}: falta {g}_{p}"); Assert.That(c.length, Is.InRange(1.0f, 1.45f), c.name); Assert.AreSame(c, set.Find(c.name, out var bank)); Assert.AreSame(set.Air, bank); }
        var bear = Resources.Load<GameObject>("Models/Base/Urso").GetComponentInChildren<MonsterClips>(); foreach (var g in Gestures) Assert.IsNotNull(bear.Get(g), "urso sem " + g);
    }

    [TestCase("Gust", FireKind.Gust)] [TestCase("WindStep", FireKind.Step)] [TestCase("Explosion", FireKind.Burst)] [TestCase("Mud", FireKind.Mire)] [TestCase("Sandstorm", FireKind.Sand)]
    public void EachAirSpell_HasItsOwnKind(string id, FireKind kind) { Assert.IsTrue(UnitModel3D.TryFire(SpellCatalog.Get(id), out var k)); Assert.AreEqual(kind, k); }

    [Test]
    public void Pull_UsesItsOwnGesture([Values("GuerreiroFbx", "Urso")] string body)
    {
        var m = Model(body, ""); var clip = typeof(UnitModel3D).GetField("_fireClip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); var beast = typeof(UnitModel3D).GetField("_fireBeast", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        string Name() => (string)beast.GetValue(m) ?? ((PoseBank.Clip)clip.GetValue(m)).name;
        m.PlayFire(FireKind.Gust, () => Vector3.right * 9f, 5f, 0f); StringAssert.StartsWith("gust", Name()); m.PlayFire(FireKind.Gust, () => Vector3.right * 9f, 5f, 0f, 1f, DashFx.GustPull); StringAssert.StartsWith("pull", Name());
    }

    [Test]
    public void Gust_ThroughAndPull_EndClean([Values(0, DashFx.GustThrough, DashFx.GustPull, DashFx.GustThrough | DashFx.GustPull)] int extra)
    {
        var m = Model("MagoFbx", "WoodenStaff"); UnitModel3D.DashFxInEditor = true; Run(m, 0.1f); var c = m.PlayFire(FireKind.Gust, () => _u.transform.position + Vector3.right * 9f, 5f, extra == 0 ? 0f : 8f, 1f, extra);
        Run(m, 1.0f); Assert.IsTrue(c.Landed); Assert.Greater(DashFx.Runner.Alive, 0); Run(m, 4f); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void Step_VanishesInTheSky_AndComesDownWhereTheUnitIs([Values("AventureiroFbx", "Urso")] string body)
    {
        var m = Model(body, "IronSword"); UnitModel3D.DashFxInEditor = true; Run(m, 0.1f); var root = Root(m); Vector3 from = _u.transform.position, to = from + Vector3.right * 12f; float ground = root.position.y; var c = m.PlayFire(FireKind.Step, () => to, 5f, 0f);
        Run(m, 0.24f); Assert.AreEqual(ground, root.position.y, 0.01f, "ainda no chão, agachado"); Run(m, 0.12f); Assert.Greater(root.position.y, ground + m.ModelScale * 0.3f, "subindo"); Assert.IsFalse(c.Landed);
        while (!c.Landed) Run(m, 0.02f); m.Step(0f); Assert.IsTrue(m.InSky); Assert.Less(root.lossyScale.magnitude, 0.01f, "fora de vista quando a regra o muda de lugar"); _u.transform.position = to;
        for (int i = 0; i < 100 && c.Clock < DashFx.SkyDown; i++) Run(m, 0.02f); Run(m, 0.04f); Assert.AreEqual(to.x, root.position.x, 0.01f); Assert.AreEqual(ground, root.position.y, 0.01f, "de volta ao chão"); Assert.IsFalse(m.InSky); Assert.Greater(root.lossyScale.magnitude, 0.5f);
        Run(m, 5f); Assert.IsFalse(m.CastingFire); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    /// <summary>Quem salta com tudo ligado: enquanto não há corpo, nada fica desenhado sozinho no chão do destino, e tudo volta na queda.</summary>
    [Test]
    public void InTheSky_NothingOfTheBodyStaysOnTheGround([Values("MagoFbx", "Urso")] string body, [Values(false, true)] bool light)
    {
        const System.Reflection.BindingFlags P = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance; string[] lists = { "_thorns", "_embers", "_damps", "_blades", "_tides", "_hastes" };
        int Count(string f) => ((System.Collections.ICollection)typeof(DashFx).GetField(f, P).GetValue(DashFx.Runner)).Count; string Alive() => string.Join(" ", System.Array.FindAll(lists, f => Count(f) > 0));
        var m = Model(body, "IronSword"); UnitModel3D.DashFxInEditor = true; DashFx.Light = light; _u.thornsDamage = 2; _u.stoneSkinRounds = 9; _u.physBarrier = 5; _u.burningTicks = 9; _u.soakedRounds = 9; _u.perfectDodges = 2; _u.perfectRounds = 9; _u.furyReady = 1f; _u.furyBurn = true; _u.hasteRounds = 9; _u.hasteStep = 3;
        Run(m, 0.8f); string on = Alive(); foreach (var f in new[] { "_thorns", "_embers", "_damps", "_tides", "_hastes" }) StringAssert.Contains(f, on, "aceso antes do salto");
        Vector3 to = _u.transform.position + Vector3.right * 12f; var c = m.PlayFire(FireKind.Step, () => to, 5f, 0f); int sky = 0; for (int i = 0; i < 400 && c.Clock < DashFx.SkyDown; i++) { m.Step(0.02f); DashFx.Runner.Step(0.02f, null); if (c.Landed) _u.transform.position = to; if (!m.InSky) continue; sky++; Assert.AreEqual("", Alive(), $"relógio {c.Clock:0.00}"); }
        Assert.Greater(sky, 5); Run(m, 0.5f); Assert.IsFalse(m.InSky); foreach (var f in new[] { "_thorns", "_embers", "_damps", "_tides", "_hastes" }) StringAssert.Contains(f, Alive(), "voltou com o corpo");
    }

    [Test]
    public void Haste_BlowsAroundTheFeet_WhileItLasts()
    {
        var m = Model("ArqueiraFbx", "ShortBow"); UnitModel3D.DashFxInEditor = true; Run(m, 0.2f); Assert.AreEqual(0f, m.HasteLevel); _u.hasteRounds = 1; _u.hasteStep = 3; Run(m, 0.5f); Assert.AreEqual(1f, m.HasteLevel, 0.01f); Assert.Greater(DashFx.Runner.Alive, 0);
        _u.hasteRounds = 0; Run(m, 2f); Assert.AreEqual(0f, m.HasteLevel); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void Slam_EndsClean([Values(false, true)] bool light) { DashFx.Light = light; UnitModel3D.DashFxInEditor = true; DashFx.Runner.Slam(Vector3.up * 2f, Vector3.right, 5f, 6, 0f); DashFx.Runner.Step(0.02f, null); Assert.Greater(DashFx.Runner.Alive, 0); for (float t = 0f; t < 4f; t += 0.02f) DashFx.Runner.Step(0.02f, null); Assert.AreEqual(0, DashFx.Runner.Alive); }
}
