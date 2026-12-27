using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Visão arcana (2026-12-27): o gesto em todas as posturas e no urso, o olho grande que abre e some, o pequeno que fica sobre a cabeça enquanto a visão dura.</summary>
public class SightAnimTests
{
    private static readonly string[] Bodies = { "AventureiroFbx", "MagoFbx", "GuerreiroFbx", "TanqueFbx", "ArqueiraFbx" }, Poses = { "shield", "sword", "dual", "staff", "greataxe", "bow", "unarmed" };
    private Unit _u;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); _u = TestKit.Unit("P", footprint: 4); UnitModel3D.DashFxInEditor = false; DashFx.Light = false; }
    [TearDown]
    public void TearDown()
    {
        UnitModel3D.DashFxInEditor = false; DashFx.Light = false; UnitRegistry.Clear(); if (_u != null) Object.DestroyImmediate(_u.gameObject); foreach (var f in Object.FindObjectsByType<DashFx>(FindObjectsSortMode.None)) Object.DestroyImmediate(f.gameObject);
    }
    private UnitModel3D Model(string body, string weapon)
    {
        if (body == "Urso") return UnitModel3D.Attach(_u, null, null, Color.red, "Urso", 1f, WeaponCatalog.Get("Claws")); _u.modelId = body; return UnitModel3D.Attach(_u, null, null, Color.blue, "", 1f, WeaponCatalog.Get(weapon));
    }
    private static void Run(UnitModel3D m, float seconds) { for (float t = 0f; t < seconds; t += 0.02f) { m.Step(0.02f); DashFx.Runner.Step(0.02f, null); } }

    [Test]
    public void EveryBody_HasTheGesture_InEveryPosture([ValueSource(nameof(Bodies))] string body)
    {
        var set = Resources.Load<GameObject>("Models/Base/" + body).GetComponentInChildren<WeaponClips>(); foreach (var p in Poses) { var c = set.Arcane.Get("sight_" + p); Assert.IsNotNull(c, $"{body}: falta sight_{p}"); Assert.That(c.length, Is.InRange(1.3f, 1.5f), c.name); Assert.AreSame(c, set.Find(c.name, out var bank)); Assert.AreSame(set.Arcane, bank); }
        var bear = Resources.Load<GameObject>("Models/Base/Urso").GetComponentInChildren<MonsterClips>(); Assert.IsNotNull(bear.Get("sight"), "urso sem sight");
    }

    [Test] public void TheSpell_HasItsOwnKind_AndSounds() { Assert.IsTrue(UnitModel3D.TryFire(SpellCatalog.Get("ArcaneSight"), out var k)); Assert.AreEqual(FireKind.Sight, k); foreach (var s in new[] { "sfx_sight_gather", "sfx_sight_open" }) Assert.IsNotNull(Resources.Load<AudioClip>("Audio/" + s), s); }

    [Test]
    public void Cast_LandsOnce_AndEndsClean([Values("MagoFbx", "Urso")] string body, [Values(false, true)] bool light)
    {
        var m = Model(body, "WoodenStaff"); UnitModel3D.DashFxInEditor = true; DashFx.Light = light; Run(m, 0.1f); Vector3 at = _u.transform.position; var c = m.PlayFire(FireKind.Sight, () => _u.transform.position, 5f, 0f); Run(m, 0.5f); Assert.AreEqual(light, c.Landed, "no modo leve não há preparo"); Run(m, 0.3f); Assert.IsTrue(c.Landed); Run(m, 5f); Assert.IsFalse(m.CastingFire); Assert.AreEqual(0, DashFx.Runner.Alive); Assert.AreEqual(at, _u.transform.position, "a flutuada é só do corpo");
    }

    [Test]
    public void TheEye_StaysWhileTheSightLasts([Values("MagoFbx", "Urso")] string body)
    {
        var m = Model(body, "WoodenStaff"); UnitModel3D.DashFxInEditor = true; Run(m, 1f); Assert.AreEqual(0, DashFx.Runner.Alive); _u.foresightPlans = 1; Run(m, 1f); Assert.AreEqual(1, DashFx.Runner.Alive); _u.foresightPlans = 0; _u.foresightRounds = 1; Run(m, 1f); Assert.AreEqual(1, DashFx.Runner.Alive); _u.foresightRounds = 0; Run(m, 2f); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    /// <summary>A cópia fantasma toca o que o corpo toca, com as armas, e não deixa nada para trás.</summary>
    [Test]
    public void GhostBody_PlaysTheRealGestures([Values("AventureiroFbx", "MagoFbx", "GuerreiroFbx", "TanqueFbx", "ArqueiraFbx", "Urso")] string body)
    {
        var m = Model(body, "WoodenStaff"); var mat = new Material(Resources.Load<Shader>("Shaders/PangeaPlanGhost")); var r = m.MakeGhost(t => mat); Assert.IsNotNull(r); Assert.Greater(r.Parts.Count, 0); Assert.IsEmpty(r.Go.GetComponentsInChildren<Collider>(true)); Assert.IsEmpty(r.Go.GetComponentsInChildren<Unit>(true));
        foreach (var g in new[] { "idle", "walk", "slash", "dash", "cast", "snap", "jet", "shard", "gust", "sight" }) { Assert.IsTrue(r.Pose(g, 0.3f), g); Assert.Greater(r.Length(g), 0.2f, g); } Assert.IsFalse(r.Pose("nada", 0f)); r.Kill(); Assert.IsTrue(r.Go == null); Object.DestroyImmediate(mat);
    }

    [Test]
    public void EverySpell_KnowsItsGesture() { foreach (var s in SpellCatalog.All()) { Assert.IsNotEmpty(UnitModel3D.GestureOf(s, out float hit), s.id); Assert.That(hit, Is.InRange(0.1f, 1.5f), s.id); } }
}
