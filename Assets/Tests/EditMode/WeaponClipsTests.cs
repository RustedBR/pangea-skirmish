using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Aventureiro em peças (2026-12-22): animações próprias de espada e escudo, e a biblioteca antiga no resto.</summary>
public class WeaponClipsTests
{
    private GameObject _go;
    private Unit _u;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); _u = TestKit.Unit("T"); _go = _u.gameObject; _u.modelId = "AventureiroFbx"; }
    [TearDown] public void TearDown() => Object.DestroyImmediate(_go);

    private UnitModel3D Model(string weapon, string offhand)
    {
        var m = UnitModel3D.Attach(_u, null, null, Color.blue, "", 1f, WeaponCatalog.Get(weapon));
        Assert.IsNotNull(m);
        if (offhand != "") m.EquipOffhand(offhand);
        return m;
    }

    [Test]
    public void Prefab_IsHumanoid_WithTexture_AndCompleteSet()
    {
        var p = Resources.Load<GameObject>("Models/Base/AventureiroFbx");
        Assert.IsTrue(p.GetComponentInChildren<Animator>().avatar.isHuman);
        var set = p.GetComponentInChildren<WeaponClips>();
        foreach (var n in new[] { "idle", "walk", "slash", "run", "block", "hit", "dodge", "counter", "death", "cast", "release", "power", "intercept", "squeeze", "pushed" })
        {
            Assert.IsNotNull(set.Get(n), "falta o clipe " + n);
            Assert.IsTrue(set.Get(n).legacy, n + " precisa ser Legacy para mexer nos ossos de um corpo Humanoid");
            Assert.IsNotNull(set.Get(n, false), "falta o clipe só de espada " + n);
            Assert.IsTrue(set.Get(n, false).legacy, n);
            Assert.AreNotSame(set.Get(n), set.Get(n, false), n + " é outro clipe");
            var dual = set.Get(n, false, true);
            Assert.IsNotNull(dual, "falta o clipe de duas armas " + n);
            Assert.IsTrue(dual.legacy, n);
            Assert.AreNotSame(set.Get(n, false), dual, n + " é outro clipe");
        }
        Assert.Greater(set.Get("slash").length, set.StrikeTime + 0.2f);
        foreach (var r in p.GetComponentsInChildren<SkinnedMeshRenderer>()) Assert.IsNotNull(r.sharedMaterial.mainTexture, r.name);
    }

    [TestCase("IronSword", "WoodenShield", true)]
    [TestCase("IronSword", "", true)]
    [TestCase("IronSword", "IronSword", true)]
    [TestCase("IronSword", "Hatchet", true)]
    [TestCase("IronSword", "Scepter", true)]
    [TestCase("IronAxe", "WoodenShield", false)]
    public void OwnClips_OnlyWithSwordInTheRightHand(string weapon, string offhand, bool own) =>
        Assert.AreEqual(own, Model(weapon, offhand).UsesOwnClips);

    [Test]
    public void OtherBodies_KeepTheLibrary()
    {
        _u.modelId = "GuerreiroFbx";
        Assert.IsFalse(Model("IronSword", "WoodenShield").UsesOwnClips);
    }

    [Test]
    public void Library_LeavesGripAndCapeAtRest_OwnClipMovesThem()
    {
        var m = Model("IronSword", "WoodenShield");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        Transform Bone(string n) => anim.GetComponentsInChildren<Transform>().First(t => t.name == n);
        var grip = Bone(set.WeaponBone); var cape = Bone("Capa_C2");
        Assert.IsTrue(m.GetComponentsInChildren<Transform>().Any(t => t.parent == grip), "a arma fica no osso da pegada");
        var mix = new ClipAnimator(anim);
        mix.Begin(); mix.Layer("idle", 0f, 1f); mix.Apply();
        Quaternion g = grip.localRotation, k = cape.localRotation;
        mix.Begin(); mix.LayerOwn(set.Get("slash"), set.StrikeTime, 1f, false); mix.Apply();
        Assert.Greater(Quaternion.Angle(g, grip.localRotation), 5f, "o golpe inclina a espada no punho");
        Assert.Greater(Quaternion.Angle(k, cape.localRotation), 2f, "a capa voa no golpe");
        mix.Begin(); mix.Layer("idle", 0f, 1f); mix.Apply();
        Assert.Less(Quaternion.Angle(g, grip.localRotation), 0.5f, "volta à pegada de sempre");
        Assert.Less(Quaternion.Angle(k, cape.localRotation), 0.5f);
    }

    // Pé esquerdo apoiado no começo da volta: a ponta (onde ele apoia; o calcanhar sobe girando nela) recua o que o corpo avança.
    [TestCase("walk", 0.1f, 0.35f, true)]
    [TestCase("run", 0.05f, 0.2f, true)]
    [TestCase("squeeze", 0.1f, 0.45f, true)]
    [TestCase("run", 0.05f, 0.2f, false)]
    [TestCase("squeeze", 0.1f, 0.45f, false)]
    [TestCase("walk", 0.1f, 0.35f, false, true)]
    [TestCase("run", 0.05f, 0.2f, false, true)]
    [TestCase("squeeze", 0.1f, 0.45f, false, true)]
    public void PlantedFoot_MatchesStride(string clip, float from, float to, bool shield, bool dual = false)
    {
        var m = Model("IronSword", shield ? "WoodenShield" : dual ? "IronSword" : "");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        var c = set.Get(clip, shield, dual);
        float stride = clip == "walk" ? set.WalkStride : clip == "run" ? set.RunStride : set.SqueezeStride;
        var toes = anim.GetBoneTransform(HumanBodyBones.LeftToes);
        float Z(float k) { c.SampleAnimation(anim.gameObject, c.length * k); return anim.transform.InverseTransformPoint(toes.position).z; }
        Assert.AreEqual(stride * (to - from), Z(from) - Z(to), 0.012f);
    }

    [Test]
    public void Spell_LeavesTheFreeHand_OrTheWeaponWithShield()
    {
        var sword = Model("IronSword", "");
        var hand = sword.GetComponentInChildren<Animator>().GetBoneTransform(HumanBodyBones.LeftHand).position;
        Assert.Less(Vector3.Distance(sword.SpellWorld, hand), 0.1f * sword.ModelScale);
        Object.DestroyImmediate(_go); SetUp();
        var shield = Model("IronSword", "WoodenShield");
        Assert.AreEqual(shield.MuzzleWorld, shield.SpellWorld);
    }

    [Test]
    public void DualWield_LeftWeaponFollowsItsGripBone_AndCastsTheSpell()
    {
        var m = Model("IronSword", "IronSword");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        var grip = anim.GetBoneTransform(HumanBodyBones.LeftHand).Find(set.OffWeaponBone);
        Assert.IsNotNull(grip, "o corpo precisa do osso " + set.OffWeaponBone);
        Assert.AreEqual(1, grip.childCount, "a segunda arma fica no osso da pegada");
        Vector3 Blade() => anim.transform.InverseTransformDirection(m.SpellWorld - grip.position).normalized;
        set.Get("release", false, true).SampleAnimation(anim.gameObject, 0.25f);
        Assert.Less(Vector3.Angle(Blade(), Vector3.forward), 35f, "soltar magia aponta a lâmina esquerda para o alvo");
        set.Get("cast", false, true).SampleAnimation(anim.gameObject, 0f);
        Assert.Less(Vector3.Angle(Blade(), Vector3.up), 45f, "conjurar ergue a lâmina esquerda");
    }

    // Passa pela mistura que o jogo usa: a pose final tem de ser a do clipe próprio, sem a biblioteca por cima
    // (2026-12-22: a corrida antiga cobria a nova e os testes de clipe isolado não viam).
    [TestCase("walk", "WoodenShield")]
    [TestCase("run", "WoodenShield")]
    [TestCase("squeeze", "WoodenShield")]
    [TestCase("walk", "")]
    [TestCase("run", "")]
    [TestCase("squeeze", "")]
    [TestCase("walk", "IronSword")]
    [TestCase("run", "IronSword")]
    [TestCase("squeeze", "IronSword")]
    public void Moving_FinalPoseIsTheOwnClip(string clip, string offhand)
    {
        var m = Model("IronSword", offhand);
        var anim = m.GetComponentInChildren<Animator>();
        var c = m.GetComponentInChildren<WeaponClips>().Get(clip, offhand == "WoodenShield", offhand == "IronSword");
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        void Set(string n, object v) => typeof(UnitModel3D).GetField(n, F).SetValue(m, v);
        float Get(string n) => (float)typeof(UnitModel3D).GetField(n, F).GetValue(m);
        Set("_walkBlend", 1f); Set("_moveSpeed", 6f);
        if (clip == "run") m.SetRunGait(true);
        if (clip == "squeeze") Set("_squeezeK", 1f);
        var tick = typeof(UnitModel3D).GetMethod("AnimateClips", F);
        for (int i = 0; i < 10; i++) tick.Invoke(m, new object[] { 0.05f, -1f, 0f, 0f, -1f, -1f, -1f, -1f, -1f, 0f, -1f });

        var bones = new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightUpperArm }.Select(anim.GetBoneTransform).ToArray();
        var got = bones.Select(b => b.localRotation).ToArray();
        float clock = Get(clip == "squeeze" ? "_squeezeClock" : "_ownWalkClock");
        c.SampleAnimation(anim.gameObject, Mathf.Repeat(clock * c.length, c.length));
        for (int i = 0; i < bones.Length; i++) Assert.Less(Quaternion.Angle(got[i], bones[i].localRotation), 1f, clip + ": " + bones[i].name);
    }

    [Test]
    public void Block_StandsShieldInFrontOfChest()
    {
        var m = Model("IronSword", "WoodenShield");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        set.Get("block").SampleAnimation(anim.gameObject, 0.35f);
        var shield = m.Rigs["Shield"].GetComponentInChildren<MeshRenderer>().transform;
        Vector3 face = anim.transform.InverseTransformDirection(m.Rigs["Shield"].GetChild(0).forward);
        Assert.Less(Vector3.Angle(face, Vector3.forward), 35f, "o umbo aponta para o inimigo");
        Assert.Greater(anim.transform.InverseTransformPoint(shield.position).z, 0.1f, "na frente do corpo");
    }

    [Test]
    public void Death_EndsLyingOnTheGround_CounterStrikesWithTheAttack()
    {
        var m = Model("IronSword", "WoodenShield");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        float Height(string clip, float at)
        {
            var c = set.Get(clip); c.SampleAnimation(anim.gameObject, c.length * at);
            return anim.transform.InverseTransformPoint(anim.GetBoneTransform(HumanBodyBones.Head).position).y;
        }
        Assert.Less(Height("death", 1f), Height("death", 0f) * 0.3f, "a cabeça termina junto do chão");
        Assert.Greater(set.Get("power").length, set.StrikeTime + 0.2f, "o golpe poderoso também");
        Assert.Greater(set.Get("counter").length, set.StrikeTime + 0.2f, "o contra-ataque acerta no mesmo instante do golpe");
    }
}
