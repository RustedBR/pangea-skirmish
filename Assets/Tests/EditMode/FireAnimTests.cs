using System.Linq;
using UnityEditor;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Magias de fogo (2026-12-26): os cinco gestos em todas as posturas dos cinco corpos e no urso, o efeito que chega na hora certa, cresce com a magia e some.</summary>
public class FireAnimTests
{
    private static readonly string[] Bodies = { "AventureiroFbx", "MagoFbx", "GuerreiroFbx", "TanqueFbx", "ArqueiraFbx" };
    private static readonly string[] Poses = { "shield", "sword", "dual", "staff", "greataxe", "bow", "unarmed" }, Gestures = { "snap", "burst", "boil", "magma", "lance" };
    private Unit _u;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); _u = TestKit.Unit("P", footprint: 4); UnitModel3D.DashFxInEditor = false; DashFx.Light = false; }
    [TearDown]
    public void TearDown()
    {
        UnitModel3D.DashFxInEditor = false; DashFx.Light = false; Object.DestroyImmediate(_u.gameObject);
        foreach (var f in Object.FindObjectsByType<DashFx>(FindObjectsSortMode.None)) Object.DestroyImmediate(f.gameObject);
    }
    private UnitModel3D Model(string body, string weapon, string offhand = "")
    {
        if (body == "Urso") return UnitModel3D.Attach(_u, null, null, Color.red, "Urso", 1f, WeaponCatalog.Get("Claws"));
        _u.modelId = body; var m = UnitModel3D.Attach(_u, null, null, Color.blue, "", 1f, WeaponCatalog.Get(weapon)); if (offhand != "") m.EquipOffhand(offhand); return m;
    }
    private void Run(UnitModel3D m, float seconds) { for (float t = 0f; t < seconds; t += 0.02f) { m.Step(0.02f); DashFx.Runner.Step(0.02f, null); } }
    private static float Burn(UnitModel3D m, string prop)
    {
        var b = new MaterialPropertyBlock(); float max = 0f;
        foreach (var r in m.GetComponentsInChildren<Renderer>()) for (int i = 0; i < r.sharedMaterials.Length; i++) { r.GetPropertyBlock(b, i); max = Mathf.Max(max, b.GetFloat(prop)); }
        return max;
    }

    [Test]
    public void EveryBody_HasTheFiveGestures_InEveryPosture([ValueSource(nameof(Bodies))] string body)
    {
        var set = Resources.Load<GameObject>("Models/Base/" + body).GetComponentInChildren<WeaponClips>();
        foreach (var g in Gestures) foreach (var p in Poses)
        {
            var c = set.Fire.Get(g + "_" + p); Assert.IsNotNull(c, $"{body}: falta {g}_{p}"); Assert.That(c.length, Is.InRange(0.9f, 1.2f), c.name);
        }
        var bear = Resources.Load<GameObject>("Models/Base/Urso").GetComponentInChildren<MonsterClips>(); foreach (var g in Gestures) Assert.IsNotNull(bear.Get(g), "urso sem " + g);
    }

    /// <summary>O arquivo compacto bate com o FBX, também entre um quadro e outro. Se falhar: menu Pangea/Animações/Empacotar as magias.</summary>
    [Test]
    public void PackedPoses_MatchTheOriginalClips([ValueSource(nameof(Bodies))] string body, [Values("Fogo", "Agua", "Terra", "Ar", "Magico")] string element)
    {
        string name = body.Replace("Fbx", ""); var go = Object.Instantiate(Resources.Load<GameObject>("Models/Base/" + body));
        try
        {
            var set = go.GetComponentInChildren<WeaponClips>(); var bank = element == "Fogo" ? set.Fire : element == "Agua" ? set.Water : element == "Terra" ? set.Earth : element == "Ar" ? set.Air : set.Arcane; int many = element == "Fogo" ? 35 : element == "Agua" ? 28 : element == "Magico" ? 7 : 21; var root = go.GetComponentInChildren<Animator>().transform; var bones = bank.Bind(root); CollectionAssert.DoesNotContain(bones, null);
            var clips = AssetDatabase.LoadAllAssetsAtPath($"Assets/Art/Characters/{name}/{name}_{element}.fbx").OfType<AnimationClip>().Where(c => !c.name.StartsWith("__")).ToArray(); Assert.AreEqual(many, clips.Length); Assert.AreEqual(many, bank.Clips.Length);
            var at = new Vector3[bones.Length]; var rot = new Quaternion[bones.Length]; float far = 0f, turn = 0f, height = go.GetComponentsInChildren<Renderer>().Max(r => r.bounds.max.y); string worst = "", spun = "";
            foreach (var c in clips)
            {
                var p = bank.Get(c.name); Assert.IsNotNull(p, c.name); Assert.AreEqual(c.length, p.length, 1e-3f, c.name);
                for (float t = 0f; t < c.length; t += 0.0413f)
                {
                    c.SampleAnimation(root.gameObject, t); for (int i = 0; i < bones.Length; i++) { at[i] = bones[i].position; rot[i] = bones[i].rotation; }
                    bank.Sample(p, t, bones);
                    for (int i = 0; i < bones.Length; i++)
                    {
                        float d = (bones[i].position - at[i]).magnitude / height, g = Quaternion.Angle(bones[i].rotation, rot[i]); if (d > far) { far = d; worst = $"{c.name} {bones[i].name} em {t:F2} s"; } if (g > turn) { turn = g; spun = $"{c.name} {bones[i].name} em {t:F2} s"; }
                    }
                }
            }
            Debug.Log($"[Poses] {body}: maior diferença {far * 100f:F2}% da altura ({worst}), giro {turn:F2} graus ({spun})"); Assert.Less(far, 0.012f, worst); Assert.Less(turn, 4f, spun);
        }
        finally { Object.DestroyImmediate(go); }
    }

    [TestCase("Ember", FireKind.Snap)] [TestCase("Explosion", FireKind.Burst)] [TestCase("Steam", FireKind.Boil)] [TestCase("Magma", FireKind.Magma)] [TestCase("ArcaneFlame", FireKind.Lance)]
    public void EachFireSpell_HasItsOwnKind(string id, FireKind kind) { Assert.IsTrue(UnitModel3D.TryFire(SpellCatalog.Get(id), out var k)); Assert.AreEqual(kind, k); }

    [TestCase("Fury")] [TestCase("Leap")]
    public void OtherSpells_AreNotFire(string id) => Assert.IsFalse(UnitModel3D.TryFire(SpellCatalog.Get(id), out _));

    [TestCase("IronSword", "WoodenShield", "shield")] [TestCase("IronSword", "", "sword")] [TestCase("IronSword", "IronSword", "dual")] [TestCase("WoodenStaff", "", "staff")]
    [TestCase("ShortBow", "", "bow")] [TestCase("IronAxe", "", "greataxe")] [TestCase("Scepter", "", "sword")] [TestCase("", "", "unarmed")]
    public void Gesture_FollowsWhatIsInTheHands(string weapon, string offhand, string pose)
    {
        var m = Model("GuerreiroFbx", weapon, offhand); m.PlayFire(FireKind.Burst, () => Vector3.right * 8f, 5f, 1.7f);
        var f = typeof(UnitModel3D).GetField("_fireClip", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance); Assert.AreEqual("burst_" + pose, ((PoseBank.Clip)f.GetValue(m)).name);
    }

    [Test]
    public void EveryFire_LandsOnTime_AndLeavesNothingBehind([Values] FireKind kind, [Values("GuerreiroFbx", "ArqueiraFbx", "Urso")] string body, [Values(false, true)] bool light)
    {
        var m = Model(body, body == "ArqueiraFbx" ? "LongBow" : "IronAxe"); UnitModel3D.DashFxInEditor = true; DashFx.Light = light; Run(m, 0.1f);
        var c = m.PlayFire(kind, () => _u.transform.position + Vector3.right * 2.2f * m.ModelScale, m.ModelScale, kind == FireKind.Snap || kind == FireKind.Lance ? 0f : 1.7f); float t = 0f; while (!c.Landed && t < 2f) { Run(m, 0.02f); t += 0.02f; }
        if (!light) Assert.AreEqual(DashFx.FireContact(kind), t, 0.05f, "o dano cai no instante do estouro"); else Assert.Less(t, 0.70f);
        bool earth = kind >= FireKind.Shard; if (kind != FireKind.Wall) Assert.Greater(DashFx.Runner.Alive + (earth ? DashFx.Runner.RockCount : 0), light ? 0 : 20);   // a Muralha é desenhada pelos blocos da regra (WallTests)
        Run(m, 5f); Assert.IsFalse(m.CastingFire); Assert.AreEqual(0, DashFx.Runner.Alive); Assert.AreEqual(0, DashFx.Runner.RockCount); Assert.LessOrEqual(DashFx.Runner.transform.childCount, earth ? 2 : 1, "só a malha do fogo (e a das pedras, na Terra)");
    }

    [Test]
    public void Hold_WaitsForTheReaction_ThenLands()
    {
        var m = Model("MagoFbx", "WoodenStaff"); UnitModel3D.DashFxInEditor = true; Run(m, 0.1f); var c = m.PlayFire(FireKind.Snap, () => Vector3.right * 9f, 5f, 0f); c.Hold = true;
        Run(m, 1.5f); Assert.IsFalse(c.Landed); c.Hold = false; Run(m, 0.2f); Assert.IsTrue(c.Landed);
    }

    [Test]
    public void CasterGone_EndsTheSpell_WithoutBreakingTheOthers()
    {
        var m = Model("MagoFbx", "WoodenStaff"); UnitModel3D.DashFxInEditor = true; Run(m, 0.1f); var c = m.PlayFire(FireKind.Magma, () => Vector3.right * 9f, 5f, 1.7f); Run(m, 0.5f); Object.DestroyImmediate(m.gameObject.GetComponent<UnitModel3D>());
        for (float t = 0f; t < 4f; t += 0.02f) DashFx.Runner.Step(0.02f, null); Assert.IsTrue(c.Landed, "a batalha não fica esperando"); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void BiggerSpells_GrowAndTakeLonger()
    {
        Assert.AreEqual(1f, DashFx.FireGrow(1, 0)); Assert.AreEqual(1f, DashFx.FireGrow(0, 0)); Assert.Greater(DashFx.FireGrow(3, 0), DashFx.FireGrow(2, 0)); Assert.Greater(DashFx.FireGrow(1, 2), DashFx.FireGrow(1, 1));
        Assert.Greater(DashFx.BlastRadius(5.8f, 3.9f), DashFx.BlastRadius(5.8f, 1.7f) * 1.4f); Assert.Less(DashFx.FireRate(1.5f), DashFx.FireRate(1f)); Assert.AreEqual(1f, DashFx.FireRate(1f), 1e-4f);
    }

    [Test]
    public void Burning_LightsTheBody_FlaresOnDamage_AndGoesOut([Values("GuerreiroFbx", "Urso")] string body)
    {
        var m = Model(body, "IronSword"); UnitModel3D.DashFxInEditor = true; Run(m, 0.2f); Assert.AreEqual(0f, Burn(m, "_BurnBody"));
        _u.burningTicks = 5; Run(m, 1.2f); Assert.AreEqual(1f, m.BurnLevel, 0.01f); Assert.Greater(Burn(m, "_BurnBody"), 0.9f); Assert.AreEqual(0f, Burn(m, "_BurnFlash"), 0.01f); Assert.Greater(DashFx.Runner.FireBits, 3);
        _u.currentHP -= 1; Run(m, 0.04f); Assert.Greater(Burn(m, "_BurnFlash"), 0.6f, "acende quando o fogo tira vida");
        _u.burningTicks = 0; Run(m, 3f); Assert.AreEqual(0f, Burn(m, "_BurnBody")); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void EmberBlade_GlowsOnlyWithTheFireBoost([Values("IronSword", "IronAxe", "ShortBow", "")] string weapon)
    {
        var m = Model("GuerreiroFbx", weapon); UnitModel3D.DashFxInEditor = true; _u.furyReady = 1f; Run(m, 1.5f); Assert.AreEqual(0f, Burn(m, "_BurnHeat")); Assert.AreEqual(0f, Burn(m, "_BurnArm")); Assert.AreEqual(0, DashFx.Runner.FireBits, "Fúria comum não tem fogo");
        _u.furyBurn = true; Run(m, 1f); if (weapon == "") Assert.Greater(Burn(m, "_BurnArm"), 0.9f); else Assert.Greater(Burn(m, "_BurnHeat"), 0.9f); Assert.Greater(DashFx.Runner.FireBits, 2);
        _u.furyReady = 0f; _u.furyBurn = false; Run(m, 3f); Assert.AreEqual(0f, Burn(m, "_BurnHeat")); Assert.AreEqual(0f, Burn(m, "_BurnArm")); Assert.AreEqual(0, DashFx.Runner.Alive);
    }

    [Test]
    public void Fire_NeverReachesTheRules()
    {
        // Só desenho: conjurar com efeitos não muda a unidade nem o sorteio da batalha.
        var m = Model("MagoFbx", "WoodenStaff"); UnitModel3D.DashFxInEditor = true; int hp = _u.currentHP, mana = _u.currentMana; var at = _u.anchor;
        BattleRng.Seed(77); int a = BattleRng.Roll10000(); BattleRng.Seed(77); m.PlayFire(FireKind.Burst, () => Vector3.right * 9f, 5f, 1.7f); Run(m, 2f); Assert.AreEqual(a, BattleRng.Roll10000()); Assert.AreEqual(hp, _u.currentHP); Assert.AreEqual(mana, _u.currentMana); Assert.AreEqual(at, _u.anchor);
    }
}
