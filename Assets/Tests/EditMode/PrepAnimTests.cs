using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Magias físicas no corpo (2026-12-26): os quatro gestos em todas as posturas dos cinco corpos e no urso, e o efeito que entra, acende e some com o bônus.</summary>
public class PrepAnimTests
{
    private static readonly string[] Bodies = { "AventureiroFbx", "MagoFbx", "GuerreiroFbx", "TanqueFbx", "ArqueiraFbx" };
    private static readonly string[] Poses = { "shield", "sword", "dual", "staff", "greataxe", "bow", "unarmed" }, Gestures = { "fury", "stone", "flow", "aim" };
    private Unit _u;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); _u = TestKit.Unit("P", footprint: 4); UnitModel3D.DashFxInEditor = false; DashFx.Light = false; }
    [TearDown]
    public void TearDown()
    {
        UnitModel3D.DashFxInEditor = false; DashFx.Light = false;
        Object.DestroyImmediate(_u.gameObject);
        foreach (var f in Object.FindObjectsByType<DashFx>(FindObjectsSortMode.None)) Object.DestroyImmediate(f.gameObject);
    }

    private UnitModel3D Model(string body, string weapon, string offhand)
    {
        if (body == "Urso") return UnitModel3D.Attach(_u, null, null, Color.red, "Urso", 1f, WeaponCatalog.Get("Claws"));
        _u.modelId = body;
        var m = UnitModel3D.Attach(_u, null, null, Color.blue, "", 1f, WeaponCatalog.Get(weapon));
        if (offhand != "") m.EquipOffhand(offhand);
        return m;
    }

    private static float Metal(UnitModel3D m)
    {
        var b = new MaterialPropertyBlock(); float max = 0f;
        foreach (var r in m.GetComponentsInChildren<Renderer>()) for (int i = 0; i < r.sharedMaterials.Length; i++) { r.GetPropertyBlock(b, i); max = Mathf.Max(max, b.GetFloat("_MetalBody"), b.GetFloat("_MetalArm")); }
        return max;
    }
    private void Run(UnitModel3D m, float seconds) { for (float t = 0f; t < seconds; t += 0.02f) { m.Step(0.02f); DashFx.Runner.Step(0.02f, null); } }

    [Test]
    public void EveryBody_HasTheFourGestures_InEveryPosture([ValueSource(nameof(Bodies))] string body)
    {
        var set = Resources.Load<GameObject>("Models/Base/" + body).GetComponentInChildren<WeaponClips>();
        foreach (var g in Gestures) foreach (var p in Poses)
        {
            var c = set.Physical.FirstOrDefault(x => x != null && x.name == g + "_" + p);
            Assert.IsNotNull(c, $"{body}: falta {g}_{p}"); Assert.IsTrue(c.legacy); Assert.That(c.length, Is.InRange(0.9f, 1.2f), c.name);
        }
        var bear = Resources.Load<GameObject>("Models/Base/Urso").GetComponentInChildren<MonsterClips>(); foreach (var g in Gestures) Assert.IsNotNull(bear.Get(g), "urso sem " + g);
    }

    [TestCase("IronSword", "WoodenShield", "shield")]
    [TestCase("IronSword", "", "sword")]
    [TestCase("IronSword", "IronSword", "dual")]
    [TestCase("WoodenStaff", "", "staff")]
    [TestCase("ShortBow", "", "bow")]
    [TestCase("IronAxe", "", "greataxe")]
    [TestCase("Scepter", "", "sword")]
    [TestCase("", "", "unarmed")]
    public void Gesture_FollowsWhatIsInTheHands(string weapon, string offhand, string pose)
    {
        var m = Model("GuerreiroFbx", weapon, offhand); m.PlayPrep(PrepKind.Fury);
        var f = typeof(UnitModel3D).GetField("_prepClip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.AreEqual("fury_" + pose, ((AnimationClip)f.GetValue(m)).name);
    }

    [TestCase("TanqueFbx", "IronSword", "WoodenShield")]
    [TestCase("MagoFbx", "WoodenStaff", "")]
    [TestCase("Urso", "", "")]
    public void Metal_ComesWithTheBarrier_LightsOnABlock_AndLeavesWhenItBreaks(string body, string weapon, string offhand)
    {
        var m = Model(body, weapon, offhand); UnitModel3D.DashFxInEditor = true; Run(m, 0.2f); Assert.AreEqual(0f, Metal(m));
        m.PlayPrep(PrepKind.Stone); _u.stoneSkinRounds = 2; _u.physBarrier = 10;
        Run(m, 0.2f); Assert.AreEqual(0f, m.AuraLevel(PrepKind.Stone), "antes da batida ainda não há metal");
        Run(m, 2f); Assert.AreEqual(1f, m.AuraLevel(PrepKind.Stone), 0.01f); float calm = Metal(m); Assert.Greater(calm, 0.3f); Assert.IsFalse(m.Preparing);
        _u.physBarrier = 4; Run(m, 0.06f); Assert.Greater(Metal(m), calm + 0.05f, "acende quando absorve");
        Run(m, 1.5f); Assert.AreEqual(calm, Metal(m), 0.02f, "e volta a ficar fraco");
        _u.physBarrier = 0; Run(m, 2f); Assert.AreEqual(0f, Metal(m), "quebrou: some"); Assert.AreEqual(0, DashFx.Runner.Alive, "nada fica na tela");
    }

    [Test]
    public void Expired_FadesQuietly_AndDeathClearsEverything()
    {
        var m = Model("GuerreiroFbx", "IronSword", ""); UnitModel3D.DashFxInEditor = true; Run(m, 0.2f);
        _u.stoneSkinRounds = 1; _u.physBarrier = 5; _u.furyReady = 1f; _u.perfectDodges = 2; _u.perfectRounds = 2; Run(m, 2f);
        Assert.Greater(m.AuraLevel(PrepKind.Fury), 0.9f, "bônus recebido de um aliado também aparece"); Assert.Greater(DashFx.Runner.Alive, 0);
        _u.stoneSkinRounds = 0; _u.physBarrier = 0; Run(m, 0.04f); int alive = DashFx.Runner.Alive; Run(m, 1f); Assert.AreEqual(0f, m.AuraLevel(PrepKind.Stone)); Assert.LessOrEqual(alive, 6, "acabou o tempo: sem lascas");
        _u.currentHP = 0; m.PlayDeath(); Run(m, 2f); foreach (PrepKind k in System.Enum.GetValues(typeof(PrepKind))) Assert.AreEqual(0f, m.AuraLevel(k), k.ToString());
        Assert.AreEqual(0f, Metal(m)); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void EveryMagic_RunsOnEveryKindOfBody_WithoutLeftovers([Values(PrepKind.Fury, PrepKind.Stone, PrepKind.Magic, PrepKind.Flow, PrepKind.Aim)] PrepKind kind, [Values("GuerreiroFbx", "ArqueiraFbx", "Urso")] string body, [Values(false, true)] bool light)
    {
        var m = Model(body, body == "ArqueiraFbx" ? "LongBow" : "IronAxe", ""); UnitModel3D.DashFxInEditor = true; DashFx.Light = light; Run(m, 0.1f);
        m.PlayPrep(kind); Run(m, 3f); Assert.IsFalse(m.Preparing); Assert.AreEqual(0, DashFx.Runner.Alive); Assert.AreEqual(0, DashFx.Runner.transform.childCount);
    }

    /// <summary>Magia física e logo depois um Dash: o gesto antigo sai de cena e não cobre o arranque.</summary>
    [Test]
    public void Dash_TakesOverFromAGesture()
    {
        var m = Model("GuerreiroFbx", "IronSword", ""); UnitModel3D.DashFxInEditor = true; Run(m, 0.1f); m.PlayPrep(PrepKind.Fury); Run(m, 0.6f); Assert.IsTrue(m.Preparing);
        m.PlayDash(Vector3.right, 0.2f, 0.2f, false, _u.transform.position + Vector3.right * 6f); Assert.IsFalse(m.Preparing);
    }
}
