using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Dash "passo relâmpago" (2026-12-25): preparo, voo segurado, freada ou trombada, com vultos, em todos os corpos e armas.</summary>
public class DashAnimTests
{
    private static readonly string[] Bodies = { "AventureiroFbx", "MagoFbx", "GuerreiroFbx", "TanqueFbx", "ArqueiraFbx" };
    private static readonly string[] Poses = { "shield", "sword", "dual", "staff", "greataxe", "bow", "unarmed" };
    private Unit _u;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); _u = TestKit.Unit("D", footprint: 4); UnitModel3D.DashFxInEditor = false; DashFx.Light = false; }
    [TearDown]
    public void TearDown()
    {
        UnitModel3D.DashFxInEditor = false; DashFx.Light = false;
        Object.DestroyImmediate(_u.gameObject);
        foreach (var f in Object.FindObjectsByType<DashFx>(FindObjectsSortMode.None)) Object.DestroyImmediate(f.gameObject);
    }

    private UnitModel3D Model(string body, string weapon, string offhand)
    {
        _u.modelId = body;
        var m = UnitModel3D.Attach(_u, null, null, Color.blue, "", 1f, WeaponCatalog.Get(weapon));
        if (offhand != "") m.EquipOffhand(offhand);
        return m;
    }

    [Test]
    public void EveryBody_HasDashAndTackle_ForEveryPosture([ValueSource(nameof(Bodies))] string body)
    {
        var set = Resources.Load<GameObject>("Models/Base/" + body).GetComponentInChildren<WeaponClips>();
        Assert.AreEqual(Poses.Length * 2, set.Dash.Length);
        foreach (var p in Poses)
        {
            var dash = set.Dash.FirstOrDefault(c => c != null && c.name == "dash_" + p); var tackle = set.Dash.FirstOrDefault(c => c != null && c.name == "tackle_" + p);
            Assert.IsNotNull(dash, "dash_" + p); Assert.IsNotNull(tackle, "tackle_" + p);
            Assert.IsTrue(dash.legacy && tackle.legacy, p);
            Assert.Greater(dash.length, UnitModel3D.DashBrake + 0.4f, p + ": sobra tempo para voltar à guarda");
            Assert.Greater(tackle.length, 0.6f, p);
        }
    }

    [TestCase("IronSword", "WoodenShield", "shield")]
    [TestCase("IronSword", "", "sword")]
    [TestCase("Hatchet", "", "sword")]
    [TestCase("Scepter", "", "sword")]
    [TestCase("IronSword", "Hatchet", "dual")]
    [TestCase("WoodenStaff", "", "staff")]
    [TestCase("IronAxe", "", "greataxe")]
    [TestCase("LongBow", "", "bow")]
    [TestCase("", "", "unarmed")]
    public void EachWeapon_PicksItsPosture(string weapon, string offhand, string pose)
    {
        foreach (var body in Bodies)
        {
            var m = Model(body, weapon, offhand);
            Assert.IsTrue(m.HasDash, body);
            var f = typeof(UnitModel3D).GetField("_ownDash", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.AreEqual("dash_" + pose, ((AnimationClip)f.GetValue(m)).name, body);
        }
    }

    [Test]
    public void ClipClock_WindsUp_HoldsTheFlight_AndNeverGoesBack([Values(0f, 0.14f, 0.35f, 0.55f)] float fly, [Values(false, true)] bool hit)
    {
        float last = 0f; bool wasTackle = false;
        for (float t = 0f; t < 0.2f + fly + 0.3f; t += 0.01f)
        {
            bool tackle = UnitModel3D.DashClipAt(t, 0.2f, fly, hit, out float at);
            if (tackle && !wasTackle) { wasTackle = true; last = 0f; Assert.GreaterOrEqual(t, 0.2f + fly - 0.001f, "só bate quando chega"); }
            Assert.GreaterOrEqual(at, last - 1e-4f, "t=" + t);
            if (t < 0.2f) Assert.LessOrEqual(at, UnitModel3D.DashLaunch + 1e-4f, "no preparo o corpo não sai do lugar");
            else if (t < 0.2f + fly - 0.001f) Assert.LessOrEqual(at, UnitModel3D.DashBrake + 1e-4f, "no voo a pose fica no ar");
            last = at;
        }
        Assert.AreEqual(hit, wasTackle);
    }

    [Test]
    public void FlightTime_IsShort_AndGrowsWithDistance()
    {
        Assert.AreEqual(0f, RoundManager.DashFly(0));
        for (int c = 1; c < 42; c++) Assert.LessOrEqual(RoundManager.DashFly(c), RoundManager.DashFly(c + 1));
        Assert.Less(RoundManager.DashFly(5), 0.2f); Assert.LessOrEqual(RoundManager.DashFly(42), 0.55f);
    }

    /// <summary>A trombada começa exatamente onde o voo parou: sem pulo no contato.</summary>
    [Test]
    public void Tackle_StartsFromTheFlightPose([ValueSource(nameof(Bodies))] string body)
    {
        var go = Object.Instantiate(Resources.Load<GameObject>("Models/Base/" + body));
        try
        {
            var set = go.GetComponentInChildren<WeaponClips>(); var anim = go.GetComponentInChildren<Animator>();
            var ids = new[] { HumanBodyBones.Hips, HumanBodyBones.Head, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.RightHand, HumanBodyBones.LeftHand };
            foreach (var p in Poses)
            {
                set.Dash.First(c => c.name == "dash_" + p).SampleAnimation(anim.gameObject, UnitModel3D.DashFlyTo);
                var a = ids.Select(i => anim.GetBoneTransform(i).position).ToArray();
                set.Dash.First(c => c.name == "tackle_" + p).SampleAnimation(anim.gameObject, 0f);
                for (int i = 0; i < ids.Length; i++) Assert.Less(Vector3.Distance(a[i], anim.GetBoneTransform(ids[i]).position), 0.08f, p + " " + ids[i]);
            }
        }
        finally { Object.DestroyImmediate(go); }
    }

    [TestCase("AventureiroFbx", "IronSword", "WoodenShield")]
    [TestCase("MagoFbx", "WoodenStaff", "")]
    [TestCase("ArqueiraFbx", "LongBow", "")]   // corda e flecha usam material sem textura: não pode registrar erro
    public void Dash_LeavesFourGhosts_AimsWhereItGoes_AndCleansUp(string body, string weapon, string offhand)
    {
        var m = Model(body, weapon, offhand);
        for (int i = 0; i < 10; i++) m.Step(0.02f);
        UnitModel3D.DashFxInEditor = true;
        int before = DashFx.Ghosts; var dir = new Vector3(1f, 0f, 0.2f).normalized; const float fly = 0.3f;
        Vector3 from = _u.transform.position;
        m.PlayDash(dir, 0.2f, fly, false, from + dir * 10f);
        for (float t = 0f; t < 1.6f; t += 0.02f)
        {
            _u.transform.position = from + dir * 10f * Mathf.Clamp01((t - 0.2f) / fly);
            m.Step(0.02f); DashFx.Runner.Step(0.02f, null);
            if (t > 0.4f && t < 0.48f) Assert.Less(Vector3.Angle(m.transform.Find("Model3D").forward, dir), 5f, "o corpo aponta para onde vai");
        }
        Assert.AreEqual(4, DashFx.Ghosts - before, "vultos");
        Assert.AreEqual(0, DashFx.Runner.Alive, "tudo some depois");
        Assert.AreEqual(0, DashFx.Runner.transform.childCount, "nenhum vulto esquecido");
    }

    /// <summary>Dash cortado no meio (morreu, sumiu da cena): nada fica preso na tela.</summary>
    [Test]
    public void InterruptedDash_LeavesNothingBehind([Values(false, true)] bool gone)
    {
        var m = Model("AventureiroFbx", "IronSword", "WoodenShield");
        for (int i = 0; i < 5; i++) m.Step(0.02f);
        UnitModel3D.DashFxInEditor = true; Vector3 from = _u.transform.position;
        m.PlayDash(Vector3.right, 0.1f, 0.5f, false, from + Vector3.right * 20f);
        for (float t = 0f; t < 0.35f; t += 0.02f) { _u.transform.position = from + Vector3.right * 20f * Mathf.Clamp01((t - 0.1f) / 0.5f); m.Step(0.02f); DashFx.Runner.Step(0.02f, null); }
        Assert.Greater(DashFx.Runner.Alive, 0);
        if (gone) { Object.DestroyImmediate(_u.gameObject); _u = TestKit.Unit("D", footprint: 4); } else m.PlayDeath();
        for (float t = 0f; t < 2f; t += 0.02f) DashFx.Runner.Step(0.02f, null);
        Assert.AreEqual(0, DashFx.Runner.Alive); Assert.AreEqual(0, DashFx.Runner.transform.childCount);
    }

    [Test]
    public void BigBattle_SkipsTheGhosts()
    {
        var m = Model("AventureiroFbx", "IronSword", "");
        UnitModel3D.DashFxInEditor = true; DashFx.Light = true;
        int before = DashFx.Ghosts;
        m.PlayDash(Vector3.right, 0.1f, 0.2f, true, _u.transform.position + Vector3.right * 4f);
        for (float t = 0f; t < 0.6f; t += 0.02f) { m.Step(0.02f); DashFx.Runner.Step(0.02f, null); }
        Assert.AreEqual(before, DashFx.Ghosts);
    }

    [Test]
    public void Bear_Leaps_WithTheSameMarks()
    {
        var set = Resources.Load<GameObject>("Models/Base/Urso").GetComponentInChildren<MonsterClips>();
        Assert.Greater(set.Get("dash").length, UnitModel3D.DashBrake + 0.3f);
        Assert.Greater(set.Get("tackle").length, 0.6f);
        var go = Object.Instantiate(set.gameObject);
        try
        {
            Transform B(string n) => go.GetComponentsInChildren<Transform>().First(t => t.name == n);
            float Low() => Mathf.Min(B("L_Hand").position.y, B("R_Hand").position.y, B("L_Foot").position.y, B("R_Foot").position.y);
            set.Get("dash").SampleAnimation(go, 0f); float ground = Low();
            set.Get("dash").SampleAnimation(go, 0.4f);
            Assert.Greater(Low(), ground + 0.05f, "no voo nenhuma pata encosta no chão: não é andada");
            set.Get("dash").SampleAnimation(go, 0.15f);
            Assert.Less(Low(), ground + 0.03f, "no preparo as patas ficam no chão");
        }
        finally { Object.DestroyImmediate(go); }
    }
}
