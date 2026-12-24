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
    [TestCase("Hatchet", "", true)]
    [TestCase("Hatchet", "WoodenShield", true)]
    [TestCase("Hatchet", "IronSword", true)]
    [TestCase("IronAxe", "WoodenShield", true)]
    [TestCase("IronAxe", "", true)]
    [TestCase("Scepter", "", true)]
    [TestCase("ApprenticeWand", "WoodenShield", true)]
    [TestCase("Scepter", "IronSword", true)]
    [TestCase("WoodenStaff", "", true)]
    [TestCase("ArcaneStaff", "", true)]
    [TestCase("ShortBow", "", true)]
    [TestCase("LongBow", "", true)]
    [TestCase("", "", true)]
    [TestCase("", "WoodenShield", false)]
    public void OwnClips_WithEveryWeapon(string weapon, string offhand, bool own) =>
        Assert.AreEqual(own, Model(weapon, offhand).UsesOwnClips);

    // 2026-12-23: sem arma, o ataque é um soco da direita, o poderoso é um chute e o contra-ataque é um gancho.
    [TestCase("slash", HumanBodyBones.RightHand)]
    [TestCase("power", HumanBodyBones.RightFoot)]
    [TestCase("counter", HumanBodyBones.RightHand)]
    [TestCase("slash", HumanBodyBones.RightHand, "MagoFbx")]
    [TestCase("slash", HumanBodyBones.RightHand, "GuerreiroFbx")]
    [TestCase("slash", HumanBodyBones.RightHand, "TanqueFbx")]
    [TestCase("slash", HumanBodyBones.RightHand, "ArqueiraFbx")]
    [TestCase("power", HumanBodyBones.RightFoot, "MagoFbx")]
    [TestCase("power", HumanBodyBones.RightFoot, "GuerreiroFbx")]
    [TestCase("power", HumanBodyBones.RightFoot, "TanqueFbx")]
    [TestCase("power", HumanBodyBones.RightFoot, "ArqueiraFbx")]
    [TestCase("counter", HumanBodyBones.RightHand, "MagoFbx")]
    [TestCase("counter", HumanBodyBones.RightHand, "GuerreiroFbx")]
    [TestCase("counter", HumanBodyBones.RightHand, "TanqueFbx")]
    [TestCase("counter", HumanBodyBones.RightHand, "ArqueiraFbx")]
    public void Unarmed_HitsWithTheRightLimb_AtTheStrike(string clip, HumanBodyBones limb, string body = "AventureiroFbx")
    {
        _u.modelId = body;
        var m = Model("", "");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        var c = set.Get(clip, false, unarmed: true);
        Assert.IsNotNull(c); Assert.IsTrue(c.legacy);
        CollectionAssert.Contains(set.Unarmed, c);
        Vector3 At(float t) { c.SampleAnimation(anim.gameObject, t); return anim.transform.InverseTransformPoint(anim.GetBoneTransform(limb).position); }
        Vector3 start = At(0f), hit = At(set.StrikeTime);
        Assert.Greater(hit.z, start.z + 0.15f, "vai para a frente");
        if (clip != "slash") Assert.Greater(hit.y, start.y + 0.15f, "sobe");
        Assert.Less((At(c.length) - start).magnitude, 0.02f, "volta à guarda");
    }

    [TestCase("", "")]
    [TestCase("WoodenShield", "_shield")]
    [TestCase("IronSword", "_dual")]
    [TestCase("", "", "MagoFbx")]
    [TestCase("", "", "GuerreiroFbx")]
    [TestCase("", "", "TanqueFbx")]
    [TestCase("", "", "ArqueiraFbx")]
    [TestCase("WoodenShield", "_shield", "MagoFbx")]
    [TestCase("WoodenShield", "_shield", "GuerreiroFbx")]
    [TestCase("WoodenShield", "_shield", "TanqueFbx")]
    [TestCase("WoodenShield", "_shield", "ArqueiraFbx")]
    [TestCase("IronSword", "_dual", "MagoFbx")]
    [TestCase("IronSword", "_dual", "GuerreiroFbx")]
    [TestCase("IronSword", "_dual", "TanqueFbx")]
    [TestCase("IronSword", "_dual", "ArqueiraFbx")]
    public void Hatchet_HasItsOwnStrikes_WithTheEdgeLeading(string offhand, string suffix, string body = "AventureiroFbx")
    {
        _u.modelId = body;
        var m = Model("Hatchet", offhand);
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        bool shield = offhand == "WoodenShield", dual = offhand == "IronSword";
        var grip = anim.GetBoneTransform(HumanBodyBones.RightHand).Find(set.WeaponBone);
        var mesh = grip.GetComponentInChildren<MeshFilter>();
        // O gume é o lado em que a cabeça avança mais; o ponto fica no espaço da malha.
        var b = mesh.sharedMesh.bounds;
        float front = b.max.x > -b.min.x ? b.max.x : b.min.x, rear = b.max.x > -b.min.x ? b.min.x : b.max.x;
        Assert.Greater(Mathf.Abs(front), Mathf.Abs(rear) * 1.2f, "o gume se distingue do outro lado");
        float head = (b.max.z > -b.min.z ? b.max.z : b.min.z) * 0.8f;   // o cabo corre em Z e a mão fica na origem
        var edge = new Vector3(front, 0f, head); var back = new Vector3(rear, 0f, head);
        Assert.Greater(Mathf.Abs(head), 0.2f, "a cabeça fica longe da mão");
        foreach (var n in new[] { "slash", "power", "counter" })
        {
            var c = set.Get(n, shield, dual, true);
            Assert.IsNotNull(c, n); Assert.AreEqual(n + suffix, c.name); Assert.IsTrue(c.legacy, n);
            Assert.Greater(c.length, set.StrikeTime + 0.2f);
            Vector3 At(Vector3 p, float t) { c.SampleAnimation(anim.gameObject, t); return anim.transform.InverseTransformPoint(mesh.transform.TransformPoint(p)); }
            Vector3 move = At(edge, set.StrikeTime + 0.01f) - At(edge, set.StrikeTime - 0.03f);
            Vector3 face = At(edge, set.StrikeTime) - At(back, set.StrikeTime);
            Assert.Less(Vector3.Angle(face, move), 50f, n + ": o gume vai na frente do golpe");
        }
        Assert.AreSame(set.Get("walk", shield, dual), set.Get("walk", shield, dual, true), "o que não é golpe vem do conjunto da espada");
    }

    [TestCase("IronSword")]
    [TestCase("Hatchet")]
    [TestCase("IronSword", "MagoFbx")]
    [TestCase("IronSword", "GuerreiroFbx")]
    [TestCase("IronSword", "TanqueFbx")]
    [TestCase("IronSword", "ArqueiraFbx")]
    [TestCase("Scepter", "MagoFbx")]
    [TestCase("Scepter", "GuerreiroFbx")]
    [TestCase("Scepter", "TanqueFbx")]
    [TestCase("Scepter", "ArqueiraFbx")]
    [TestCase("Hatchet", "MagoFbx")]
    [TestCase("Hatchet", "GuerreiroFbx")]
    [TestCase("Hatchet", "TanqueFbx")]
    [TestCase("Hatchet", "ArqueiraFbx")]
    public void LeftHatchet_ChopsFromAbove_WithTheEdgeLeading(string weapon, string body = "AventureiroFbx")
    {
        _u.modelId = body;
        var m = Model(weapon, "Hatchet");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        var mesh = anim.GetBoneTransform(HumanBodyBones.LeftHand).Find(set.OffWeaponBone).GetComponentInChildren<MeshFilter>();
        var b = mesh.sharedMesh.bounds;
        float front = b.max.x > -b.min.x ? b.max.x : b.min.x, rear = b.max.x > -b.min.x ? b.min.x : b.max.x;
        float head = (b.max.z > -b.min.z ? b.max.z : b.min.z) * 0.8f;
        var c = set.Get("slash", false, true, weapon == "Hatchet", true, weapon == "Scepter");
        Assert.AreEqual(weapon == "Hatchet" ? "slash_dualaxe" : "slash_offaxe", c.name);
        var used = (AnimationClip)typeof(UnitModel3D).GetField("_ownSlash", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(m);
        Assert.AreSame(c, used, "o jogo usa o ataque do machado da esquerda");
        Vector3 At(float x, float t) { c.SampleAnimation(anim.gameObject, t); return anim.transform.InverseTransformPoint(mesh.transform.TransformPoint(new Vector3(x, 0f, head))); }
        Assert.Less(At(front, 0.95f).y, At(front, 0.79f).y - 0.4f, "desce de cima para baixo");
        foreach (float t in new[] { 0.85f, 0.87f, 0.89f })
            Assert.Less(Vector3.Angle(At(front, t) - At(rear, t), At(0f, t + 0.017f) - At(0f, t - 0.017f)), 50f, $"o gume desce na frente em {t}");
    }

    // 2026-12-23: a esquiva se atira bem para o lado, em todas as posturas (com escudo, para a direita).
    [TestCase("IronSword", "")]
    [TestCase("IronSword", "WoodenShield")]
    [TestCase("IronSword", "IronSword")]
    [TestCase("Hatchet", "Hatchet")]
    [TestCase("IronSword", "", "MagoFbx")]
    [TestCase("IronSword", "WoodenShield", "MagoFbx")]
    [TestCase("IronSword", "IronSword", "MagoFbx")]
    [TestCase("IronSword", "IronSword", "GuerreiroFbx")]
    [TestCase("IronSword", "IronSword", "TanqueFbx")]
    [TestCase("IronSword", "IronSword", "ArqueiraFbx")]
    [TestCase("IronSword", "", "GuerreiroFbx")]
    [TestCase("IronSword", "", "TanqueFbx")]
    [TestCase("IronSword", "", "ArqueiraFbx")]
    [TestCase("IronSword", "WoodenShield", "GuerreiroFbx")]
    [TestCase("IronSword", "WoodenShield", "TanqueFbx")]
    [TestCase("IronSword", "WoodenShield", "ArqueiraFbx")]
    public void Dodge_ThrowsTheBodyToTheSide_AndComesBack(string weapon, string offhand, string body = "AventureiroFbx")
    {
        _u.modelId = body;
        var m = Model(weapon, offhand);
        var anim = m.GetComponentInChildren<Animator>();
        var c = (AnimationClip)typeof(UnitModel3D).GetField("_ownDodge", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(m);
        var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        Vector3 At(float t) { c.SampleAnimation(anim.gameObject, t); return anim.transform.InverseTransformPoint(hips.position); }
        Vector3 start = At(0f), far = At(0.45f) - start;
        Assert.Greater(Mathf.Abs(far.x), 0.3f, "vai longe para o lado");
        Assert.Greater(Mathf.Abs(far.x), Mathf.Abs(far.z) * 3f, "mais para o lado do que para trás");
        Assert.AreEqual(offhand == "WoodenShield" ? 1f : -1f, Mathf.Sign(far.x));
        Assert.Less((At(c.length) - start).magnitude, 0.02f, "volta ao lugar");
    }

    [Test]
    public void BodyWithoutTheSet_KeepsTheLibrary()
    {
        _u.modelId = "ArqueiraFbx";   // só com escudo, sem arma: nenhum corpo tem esse conjunto
        Assert.IsFalse(Model("", "WoodenShield").UsesOwnClips);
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
    [TestCase("walk", 0.1f, 0.35f, true, false, "GuerreiroFbx")]
    [TestCase("walk", 0.1f, 0.35f, true, false, "TanqueFbx")]
    [TestCase("walk", 0.1f, 0.35f, true, false, "ArqueiraFbx")]
    [TestCase("run", 0.05f, 0.2f, true, false, "GuerreiroFbx")]
    [TestCase("run", 0.05f, 0.2f, true, false, "TanqueFbx")]
    [TestCase("run", 0.05f, 0.2f, true, false, "ArqueiraFbx")]
    [TestCase("squeeze", 0.1f, 0.45f, true, false, "GuerreiroFbx")]
    [TestCase("squeeze", 0.1f, 0.45f, true, false, "TanqueFbx")]
    [TestCase("squeeze", 0.1f, 0.45f, true, false, "ArqueiraFbx")]
    [TestCase("run", 0.05f, 0.2f, false, false, "GuerreiroFbx")]
    [TestCase("run", 0.05f, 0.2f, false, false, "TanqueFbx")]
    [TestCase("run", 0.05f, 0.2f, false, false, "ArqueiraFbx")]
    public void PlantedFoot_MatchesStride(string clip, float from, float to, bool shield, bool dual = false, string body = "AventureiroFbx")
    {
        _u.modelId = body;
        var m = Model("IronSword", shield ? "WoodenShield" : dual ? "IronSword" : "");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        var c = set.Get(clip, shield, dual);
        float stride = clip == "walk" ? set.WalkStride : clip == "run" ? set.RunStride : set.SqueezeStride;
        var toes = anim.GetBoneTransform(HumanBodyBones.LeftToes);
        float Z(float k) { c.SampleAnimation(anim.gameObject, c.length * k); return anim.transform.InverseTransformPoint(toes.position).z; }
        Assert.AreEqual(stride * (to - from), Z(from) - Z(to), 0.012f);
    }

    /// <summary>Marcus: a arma fica inclinada e o tiro sai da gema; reta, o pulso quebrava.</summary>
    private static void AssertGemAhead(Vector3 aim, string what)
    {
        aim.Normalize();
        Assert.Less(Mathf.Abs(Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg), 25f, what + ": virada para o alvo");
        Assert.That(Mathf.Asin(aim.y) * Mathf.Rad2Deg, Is.InRange(25f, 65f), what + ": gema para cima e à frente");
    }

    // 2026-12-23: varinha e cetro atacam de longe; no acerto a ponta mira o alvo e a magia sai dela.
    [TestCase("Scepter", "", "")]
    [TestCase("ApprenticeWand", "", "")]
    [TestCase("Scepter", "WoodenShield", "_shield")]
    [TestCase("Scepter", "IronSword", "_dual")]
    [TestCase("ApprenticeWand", "Hatchet", "_dual")]
    [TestCase("Scepter", "", "", "MagoFbx")]
    [TestCase("Scepter", "", "", "GuerreiroFbx")]
    [TestCase("Scepter", "", "", "TanqueFbx")]
    [TestCase("Scepter", "", "", "ArqueiraFbx")]
    [TestCase("ApprenticeWand", "", "", "MagoFbx")]
    [TestCase("Scepter", "WoodenShield", "_shield", "MagoFbx")]
    [TestCase("ApprenticeWand", "WoodenShield", "_shield", "MagoFbx")]
    [TestCase("ApprenticeWand", "WoodenShield", "_shield", "GuerreiroFbx")]
    [TestCase("ApprenticeWand", "WoodenShield", "_shield", "TanqueFbx")]
    [TestCase("ApprenticeWand", "WoodenShield", "_shield", "ArqueiraFbx")]
    [TestCase("Scepter", "IronSword", "_dual", "MagoFbx")]
    [TestCase("Scepter", "IronSword", "_dual", "GuerreiroFbx")]
    [TestCase("Scepter", "IronSword", "_dual", "TanqueFbx")]
    [TestCase("Scepter", "IronSword", "_dual", "ArqueiraFbx")]
    [TestCase("ApprenticeWand", "Hatchet", "_dual", "MagoFbx")]
    [TestCase("ApprenticeWand", "Hatchet", "_dual", "GuerreiroFbx")]
    [TestCase("ApprenticeWand", "Hatchet", "_dual", "TanqueFbx")]
    [TestCase("ApprenticeWand", "Hatchet", "_dual", "ArqueiraFbx")]
    public void Wand_ShootsForward_AndCastsFromTheTip(string weapon, string offhand, string suffix, string body = "AventureiroFbx")
    {
        _u.modelId = body;
        var m = Model(weapon, offhand);
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        AnimationClip Used(string f) => (AnimationClip)typeof(UnitModel3D).GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(m);
        var mesh = anim.GetBoneTransform(HumanBodyBones.RightHand).Find(set.WeaponBone).GetComponentInChildren<MeshFilter>();
        var b = mesh.sharedMesh.bounds;
        var tip = new Vector3(0f, 0f, b.max.z > -b.min.z ? b.max.z : b.min.z);
        Assert.AreEqual(offhand == "Hatchet" ? "slash_offaxe" : "slash" + suffix, Used("_ownSlash").name);
        Assert.AreEqual("power" + suffix, Used("_ownPower").name);
        Assert.AreEqual("counter" + suffix, Used("_ownCounter").name);
        foreach (var f in new[] { "_ownSlash", "_ownPower", "_ownCounter" })
        {
            var c = Used(f);
            CollectionAssert.Contains(set.Wand, c, "clipe da varinha, não do machado ou da espada");
            c.SampleAnimation(anim.gameObject, set.StrikeTime);
            var aim = anim.transform.InverseTransformDirection(mesh.transform.TransformPoint(tip) - mesh.transform.position);
            AssertGemAhead(aim, c.name + " no acerto");
            // Marcus: é tiro, não corte. A gema já está à frente antes do disparo e a arma nunca vai para trás.
            c.SampleAnimation(anim.gameObject, set.StrikeTime - 0.08f);
            aim = anim.transform.InverseTransformDirection(mesh.transform.TransformPoint(tip) - mesh.transform.position);
            AssertGemAhead(aim, c.name + " antes de atirar");
            if (f == "_ownCounter") continue;   // o contra-ataque apara antes
            for (float t = 0f; t <= set.StrikeTime; t += 0.03f)
            {
                c.SampleAnimation(anim.gameObject, t);
                Assert.Greater(anim.transform.InverseTransformDirection(mesh.transform.TransformPoint(tip) - mesh.transform.position).normalized.z, 0.1f, $"{c.name}: sem levar a arma para trás em {t}");
            }
        }
        Assert.AreEqual(m.MuzzleWorld, m.SpellWorld, "a magia sai da arma da direita");
        if (offhand != "WoodenShield") { CollectionAssert.Contains(set.Wand, Used("_ownCast")); CollectionAssert.Contains(set.Wand, Used("_ownRelease")); }
    }

    [TestCase("Scepter", "ApprenticeWand", "_dualwand")]
    [TestCase("IronSword", "Scepter", "_offwand")]
    [TestCase("Hatchet", "Scepter", "_axewand")]
    [TestCase("Scepter", "ApprenticeWand", "_dualwand", "MagoFbx")]
    [TestCase("Scepter", "ApprenticeWand", "_dualwand", "GuerreiroFbx")]
    [TestCase("Scepter", "ApprenticeWand", "_dualwand", "TanqueFbx")]
    [TestCase("Scepter", "ApprenticeWand", "_dualwand", "ArqueiraFbx")]
    [TestCase("IronSword", "Scepter", "_offwand", "MagoFbx")]
    [TestCase("IronSword", "Scepter", "_offwand", "GuerreiroFbx")]
    [TestCase("IronSword", "Scepter", "_offwand", "TanqueFbx")]
    [TestCase("IronSword", "Scepter", "_offwand", "ArqueiraFbx")]
    [TestCase("Hatchet", "Scepter", "_axewand", "MagoFbx")]
    [TestCase("Hatchet", "Scepter", "_axewand", "GuerreiroFbx")]
    [TestCase("Hatchet", "Scepter", "_axewand", "TanqueFbx")]
    [TestCase("Hatchet", "Scepter", "_axewand", "ArqueiraFbx")]
    public void LeftWand_ShootsInsteadOfCutting(string weapon, string offhand, string suffix, string body = "AventureiroFbx")
    {
        _u.modelId = body;
        var m = Model(weapon, offhand);
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        var mesh = anim.GetBoneTransform(HumanBodyBones.LeftHand).Find(set.OffWeaponBone).GetComponentInChildren<MeshFilter>();
        var b = mesh.sharedMesh.bounds;
        var tip = new Vector3(0f, 0f, b.max.z > -b.min.z ? b.max.z : b.min.z);
        foreach (var (field, name, shot) in new[] { ("_ownSlash", "slash", 0.89f), ("_ownPower", "power", suffix == "_dualwand" ? 0.65f : 0.79f) })
        {
            var c = (AnimationClip)typeof(UnitModel3D).GetField(field, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(m);
            Assert.AreEqual(name + suffix, c.name);
            foreach (float t in new[] { shot - 0.05f, shot })
            {
                c.SampleAnimation(anim.gameObject, t);
                var aim = anim.transform.InverseTransformDirection(mesh.transform.TransformPoint(tip) - mesh.transform.position);
                AssertGemAhead(aim, $"{c.name} (esquerda) em {t}");
            }
        }
    }

    // 2026-12-23 (Marcus): os cajados estavam quase da altura do personagem.
    [TestCase("WoodenStaff")]
    [TestCase("ArcaneStaff")]
    public void Staff_IsShorterThanTheBody_AndLongerThanTheSword(string id)
    {
        float Len(string n) { var f = Resources.Load<GameObject>("Models/Base/" + n).GetComponentInChildren<MeshFilter>(); return f.sharedMesh.bounds.size.z * f.transform.localScale.z; }
        Assert.Greater(Len(id), Len("IronSword"));
        Assert.Less(Len(id), 0.75f);
    }

    // 2026-12-23: o Mago tem ossos de capa, manga e saia, e todos os conjuntos do Aventureiro.
    [Test]
    public void Mago_HasClothBones_AndTheSameRhythmAsTheHero()
    {
        _u.modelId = "MagoFbx";
        var m = Model("WoodenStaff", "");
        var anim = m.GetComponentInChildren<Animator>();
        Assert.IsTrue(anim.avatar.isHuman);
        Assert.IsTrue(m.UsesOwnClips);
        var hero = Resources.Load<GameObject>("Models/Base/AventureiroFbx").GetComponentInChildren<WeaponClips>();
        var mage = m.GetComponentInChildren<WeaponClips>();
        foreach (var (mine, his, count) in new[] { (mage.Staff, hero.Staff, 15), (mage.Sword, hero.Sword, 15), (mage.SwordShield, hero.SwordShield, 15), (mage.DualWield, hero.DualWield, 15), (mage.Wand, hero.Wand, 20), (mage.Axe, hero.Axe, 11), (mage.GreatAxe, hero.GreatAxe, 15), (mage.Bow, hero.Bow, 15), (mage.Unarmed, hero.Unarmed, 15) })
        {
            Assert.AreEqual(count, mine.Length);
            foreach (var c in mine)   // mesmo ritmo: o acerto e as esperas da batalha contam com ele
            {
                Assert.AreEqual(his.First(h => h.name == c.name).length, c.length, 0.02f, c.name);
                CollectionAssert.DoesNotContain(his, c, "o clipe é do esqueleto do Mago");
            }
        }
        foreach (var n in new[] { "Capa_C3", "Manga_L2", "Saia_F2" })
        {
            var bone = anim.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name == n);
            Assert.IsNotNull(bone, n);
            var walk = m.GetComponentInChildren<WeaponClips>().Get("walk", false, staff: true);
            walk.SampleAnimation(anim.gameObject, 0f); var a = bone.localRotation;
            walk.SampleAnimation(anim.gameObject, walk.length * 0.5f);
            Assert.Greater(Quaternion.Angle(a, bone.localRotation), 0.5f, n + " mexe na andada");
        }
        foreach (var r in anim.GetComponentsInChildren<SkinnedMeshRenderer>()) Assert.IsNotNull(r.sharedMaterial.mainTexture, r.name);
        foreach (var off in new[] { "", "WoodenShield", "Buckler" }) Assert.IsTrue(Model("Scepter", off).UsesOwnClips, "cetro + " + off);
        Assert.IsTrue(Model("", "").UsesOwnClips);
        Assert.IsFalse(Model("", "WoodenShield").UsesOwnClips);   // só com escudo, como no Aventureiro
    }

    // 2026-12-24: o Guerreiro usa o corpo novo, com ossos na saia de tiras, e todos os conjuntos do Aventureiro.
    [Test]
    public void Guerreiro_HasSkirtBones_AndTheSameRhythmAsTheHero()
    {
        _u.modelId = "GuerreiroFbx";
        var m = Model("IronSword", "WoodenShield");
        Assert.IsTrue(m.UsesOwnClips);
        var names = m.GetComponentsInChildren<Transform>().Select(t => t.name).ToArray();
        foreach (var n in new[] { "Saia_F1", "Saia_F2", "Saia_FL1", "Saia_SR2", "Saia_BL2" }) CollectionAssert.Contains(names, n);
        foreach (var r in m.GetComponentsInChildren<SkinnedMeshRenderer>()) Assert.IsNotNull(r.sharedMaterial.mainTexture, r.name);
        var hero = Resources.Load<GameObject>("Models/Base/AventureiroFbx").GetComponentInChildren<WeaponClips>();
        var war = m.GetComponentInChildren<WeaponClips>();
        foreach (var (mine, his, count) in new[] { (war.Sword, hero.Sword, 15), (war.SwordShield, hero.SwordShield, 15), (war.DualWield, hero.DualWield, 15), (war.Axe, hero.Axe, 11), (war.Wand, hero.Wand, 20), (war.GreatAxe, hero.GreatAxe, 15), (war.Staff, hero.Staff, 15), (war.Bow, hero.Bow, 15), (war.Unarmed, hero.Unarmed, 15) })
        {
            Assert.AreEqual(count, mine.Length);
            foreach (var c in mine)
            {
                Assert.AreEqual(his.First(h => h.name == c.name).length, c.length, 0.02f, c.name);
                CollectionAssert.DoesNotContain(his, c, "o clipe é do esqueleto do Guerreiro");
            }
        }
        Assert.IsTrue(Model("IronSword", "").UsesOwnClips);
        Assert.IsTrue(Model("IronAxe", "").UsesOwnClips);
        Assert.IsTrue(Model("", "").UsesOwnClips);
        Assert.IsFalse(Model("", "WoodenShield").UsesOwnClips);   // só com escudo, como nos outros
        // Um corpo sem os golpes de machado ou varinha fica na biblioteca, em vez de cortar com a espada.
        war.Axe = war.Wand = new AnimationClip[0];
        Assert.IsNull(war.Get("slash", false, axe: true)); Assert.IsNull(war.Get("idle", true, wand: true));
        Assert.IsNotNull(war.Get("slash", false));
    }

    // 2026-12-24: o Tanque usa o corpo novo, com ossos no pano e nas placas do quadril, e todos os conjuntos do Aventureiro.
    [Test]
    public void Tanque_HasSkirtBones_AndTheSameRhythmAsTheHero()
    {
        _u.modelId = "TanqueFbx";
        var m = Model("IronSword", "WoodenShield");
        Assert.IsTrue(m.UsesOwnClips);
        Assert.IsTrue(m.GetComponentInChildren<Animator>().avatar.isHuman);
        var names = m.GetComponentsInChildren<Transform>().Select(t => t.name).ToArray();
        foreach (var n in new[] { "Saia_F1", "Saia_F2", "Saia_B2", "Saia_SL1", "Saia_SR1" }) CollectionAssert.Contains(names, n);
        foreach (var r in m.GetComponentsInChildren<SkinnedMeshRenderer>()) Assert.IsNotNull(r.sharedMaterial.mainTexture, r.name);
        var hero = Resources.Load<GameObject>("Models/Base/AventureiroFbx").GetComponentInChildren<WeaponClips>();
        var tank = m.GetComponentInChildren<WeaponClips>();
        foreach (var (mine, his, count) in new[] { (tank.Sword, hero.Sword, 15), (tank.SwordShield, hero.SwordShield, 15), (tank.DualWield, hero.DualWield, 15), (tank.Axe, hero.Axe, 11), (tank.Wand, hero.Wand, 20), (tank.GreatAxe, hero.GreatAxe, 15), (tank.Staff, hero.Staff, 15), (tank.Bow, hero.Bow, 15), (tank.Unarmed, hero.Unarmed, 15) })
        {
            Assert.AreEqual(count, mine.Length);
            foreach (var c in mine)
            {
                Assert.AreEqual(his.First(h => h.name == c.name).length, c.length, 0.02f, c.name);
                CollectionAssert.DoesNotContain(his, c, "o clipe é do esqueleto do Tanque");
            }
        }
        Assert.IsTrue(Model("IronSword", "").UsesOwnClips);
        Assert.IsTrue(Model("IronAxe", "").UsesOwnClips);
        Assert.IsTrue(Model("", "").UsesOwnClips);
        Assert.IsFalse(Model("", "WoodenShield").UsesOwnClips);   // só com escudo, como nos outros
    }

    // 2026-12-24: a Arqueira usa o corpo novo, com ossos na barra do colete e na aljava; e todos os conjuntos do Aventureiro.
    [Test]
    public void Arqueira_HasSkirtAndQuiverBones_AndTheSameRhythmAsTheHero()
    {
        _u.modelId = "ArqueiraFbx";
        var m = Model("ShortBow", "");
        Assert.IsTrue(m.UsesOwnClips);
        Assert.IsTrue(m.GetComponentInChildren<Animator>().avatar.isHuman);
        var names = m.GetComponentsInChildren<Transform>().Select(t => t.name).ToArray();
        foreach (var n in new[] { "Saia_F1", "Saia_F2", "Saia_BL2", "Saia_SL1", "Saia_SR1", "Aljava" }) CollectionAssert.Contains(names, n);
        foreach (var r in m.GetComponentsInChildren<SkinnedMeshRenderer>()) Assert.IsNotNull(r.sharedMaterial.mainTexture, r.name);
        var hero = Resources.Load<GameObject>("Models/Base/AventureiroFbx").GetComponentInChildren<WeaponClips>();
        var archer = m.GetComponentInChildren<WeaponClips>();
        foreach (var (mine, his, count) in new[] { (archer.Bow, hero.Bow, 15), (archer.Sword, hero.Sword, 15), (archer.SwordShield, hero.SwordShield, 15), (archer.DualWield, hero.DualWield, 15), (archer.Axe, hero.Axe, 11), (archer.Wand, hero.Wand, 20), (archer.GreatAxe, hero.GreatAxe, 15), (archer.Staff, hero.Staff, 15), (archer.Unarmed, hero.Unarmed, 15) })
        {
            Assert.AreEqual(count, mine.Length);
            foreach (var c in mine)
            {
                Assert.AreEqual(his.First(h => h.name == c.name).length, c.length, 0.02f, c.name);
                CollectionAssert.DoesNotContain(his, c, "o clipe é do esqueleto da Arqueira");
            }
        }
        Assert.IsTrue(Model("IronSword", "").UsesOwnClips);
        Assert.IsTrue(Model("IronSword", "WoodenShield").UsesOwnClips);
        Assert.IsTrue(Model("LongBow", "").UsesOwnClips);
        Assert.IsTrue(Model("", "").UsesOwnClips);
    }

    // 2026-12-23: as animações foram feitas com o escudo no osso Escudo_L (Y = frente do escudo para dentro); o jogo tem que prender no mesmo lado do antebraço.
    [TestCase("AventureiroFbx")]
    [TestCase("MagoFbx")]
    [TestCase("GuerreiroFbx")]
    [TestCase("TanqueFbx")]
    [TestCase("ArqueiraFbx")]
    public void Shield_SitsOnTheSameSideOfTheForearm_AsInTheClips(string body)
    {
        _u.modelId = body;
        var m = Model("IronSword", "WoodenShield");
        var anim = m.GetComponentInChildren<Animator>();
        m.GetComponentInChildren<WeaponClips>().Get("idle").SampleAnimation(anim.gameObject, 0f);
        var fore = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        Vector3 Side(Vector3 p) => Vector3.ProjectOnPlane(p - fore.position, anim.GetBoneTransform(HumanBodyBones.LeftHand).position - fore.position);
        var game = m.Rigs["Shield"].GetComponentInChildren<MeshRenderer>().transform.position;
        Assert.Less(Vector3.Angle(Side(game), Side(fore.Find("Escudo_L").position)), 12f, body);
    }

    // 2026-12-23: o cajado fica nas duas mãos, atira inclinado pela ponta e a magia sai dela.
    [TestCase("WoodenStaff", "AventureiroFbx")]
    [TestCase("ArcaneStaff", "AventureiroFbx")]
    [TestCase("WoodenStaff", "MagoFbx")]
    [TestCase("WoodenStaff", "GuerreiroFbx")]
    [TestCase("WoodenStaff", "TanqueFbx")]
    [TestCase("WoodenStaff", "ArqueiraFbx")]
    [TestCase("ArcaneStaff", "MagoFbx")]
    [TestCase("ArcaneStaff", "GuerreiroFbx")]
    [TestCase("ArcaneStaff", "TanqueFbx")]
    [TestCase("ArcaneStaff", "ArqueiraFbx")]
    public void Staff_StaysInBothHands_AndShootsFromTheTip(string weapon, string body)
    {
        _u.modelId = body;
        var m = Model(weapon, "");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        AnimationClip Used(string f) => (AnimationClip)typeof(UnitModel3D).GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(m);
        var mesh = anim.GetBoneTransform(HumanBodyBones.RightHand).Find(set.WeaponBone).GetComponentInChildren<MeshFilter>();
        var b = mesh.sharedMesh.bounds;
        var tip = new Vector3(0f, 0f, b.max.z > -b.min.z ? b.max.z : b.min.z);
        var left = new[] { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftIndexProximal }.Select(anim.GetBoneTransform).First(t => t != null);
        Assert.AreEqual(15, set.Staff.Length);
        foreach (var c in set.Staff)
        {
            Assert.IsTrue(c.legacy, c.name);
            if (c.name == "death" || c.name == "squeeze") continue;   // a esquerda solta: ferimento e fresta
            for (float t = 0f; t <= c.length; t += 0.05f)
            {
                c.SampleAnimation(anim.gameObject, t);
                Vector3 P(Vector3 w) => anim.transform.InverseTransformPoint(w);
                Vector3 grip = P(mesh.transform.position), axis = (P(mesh.transform.TransformPoint(tip)) - grip).normalized, d = P(left.position) - grip;
                Assert.Less(Vector3.ProjectOnPlane(d, axis).magnitude, 0.085f, $"{c.name}: a esquerda segura o cabo em {t}");
                Assert.Less(Vector3.Dot(d, axis), -0.05f, $"{c.name}: abaixo da direita em {t}");
            }
        }
        foreach (var f in new[] { "_ownSlash", "_ownPower", "_ownCounter" })
        {
            CollectionAssert.Contains(set.Staff, Used(f));
            foreach (float t in new[] { set.StrikeTime - 0.05f, set.StrikeTime })
            {
                Used(f).SampleAnimation(anim.gameObject, t);
                AssertGemAhead(anim.transform.InverseTransformDirection(mesh.transform.TransformPoint(tip) - mesh.transform.position), $"{Used(f).name} em {t}");
            }
        }
        Assert.AreEqual(m.MuzzleWorld, m.SpellWorld, "a magia sai da ponta");
    }

    // 2026-12-23: o machado de duas mãos fica nas duas mãos (a direita desliza pelo cabo) e o golpe desce de cima para a frente.
    [TestCase("AventureiroFbx")]
    [TestCase("MagoFbx")]
    [TestCase("GuerreiroFbx")]
    [TestCase("TanqueFbx")]
    [TestCase("ArqueiraFbx")]
    public void GreatAxe_StaysInBothHands_AndChopsDown(string body)
    {
        _u.modelId = body;
        var m = Model("IronAxe", "");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        Assert.IsTrue(m.UsesOwnClips);
        AnimationClip Used(string f) => (AnimationClip)typeof(UnitModel3D).GetField(f, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(m);
        var right = anim.GetBoneTransform(HumanBodyBones.RightHand);
        var mesh = right.Find(set.WeaponBone).GetComponentInChildren<MeshFilter>();
        var b = mesh.sharedMesh.bounds;
        var tip = new Vector3(0f, 0f, b.max.z > -b.min.z ? b.max.z : b.min.z);
        var left = new[] { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftIndexProximal }.Select(anim.GetBoneTransform).First(t => t != null);
        Assert.AreEqual(15, set.GreatAxe.Length);
        Vector3 P(Vector3 w) => anim.transform.InverseTransformPoint(w);
        Vector3 Axis() => (P(mesh.transform.TransformPoint(tip)) - P(mesh.transform.position)).normalized;
        foreach (var c in set.GreatAxe)
        {
            Assert.IsTrue(c.legacy, c.name);
            if (c.name == "death" || c.name == "squeeze" || c.name == "cast" || c.name == "release") continue;   // a esquerda solta: ferimento, fresta e magia
            for (float t = 0f; t <= c.length; t += 0.05f)
            {
                c.SampleAnimation(anim.gameObject, t);
                Assert.Less(Vector3.ProjectOnPlane(P(left.position) - P(mesh.transform.position), Axis()).magnitude, 0.1f, $"{c.name}: a esquerda segura o cabo em {t}");
                Assert.Less(Vector3.Dot(P(left.position) - P(right.position), Axis()), 0.02f, $"{c.name}: a esquerda abaixo da direita em {t}");
            }
        }
        foreach (var f in new[] { "_ownSlash", "_ownPower", "_ownCounter" })
        {
            var c = Used(f);
            CollectionAssert.Contains(set.GreatAxe, c);
            c.SampleAnimation(anim.gameObject, 0.5f);
            float up = P(mesh.transform.TransformPoint(tip)).y;
            Assert.Greater(up, P(anim.GetBoneTransform(HumanBodyBones.Head).position).y, c.name + ": erguido acima da cabeça");
            c.SampleAnimation(anim.gameObject, set.StrikeTime);
            var d = Axis();
            Assert.Greater(d.z, 0.85f, c.name + ": bate à frente");
            Assert.Less(P(mesh.transform.TransformPoint(tip)).y, up, c.name + ": já está descendo");
            c.SampleAnimation(anim.gameObject, set.StrikeTime + 0.05f);   // acerta na altura da cabeça do alvo e segue até embaixo
            Assert.Less(P(mesh.transform.TransformPoint(tip)).y, up * 0.5f, c.name + ": desce até o fim");
        }
    }

    // 2026-12-23: o arco fica na esquerda, a flecha aponta para a frente com a corda nos dedos, e a corda solta antes do acerto.
    [TestCase("ShortBow")]
    [TestCase("LongBow")]
    [TestCase("ShortBow", "MagoFbx")]
    [TestCase("ShortBow", "GuerreiroFbx")]
    [TestCase("ShortBow", "TanqueFbx")]
    [TestCase("ShortBow", "ArqueiraFbx")]
    [TestCase("LongBow", "MagoFbx")]
    [TestCase("LongBow", "GuerreiroFbx")]
    [TestCase("LongBow", "TanqueFbx")]
    [TestCase("LongBow", "ArqueiraFbx")]
    public void Bow_StringFollowsTheFingers_AndLetsGoBeforeTheHit(string id, string body = "AventureiroFbx")
    {
        _u.modelId = body;
        var m = Model(id, "");
        var anim = m.GetComponentInChildren<Animator>();
        var set = m.GetComponentInChildren<WeaponClips>();
        var bow = m.GetComponentInChildren<BowString>();
        Assert.IsNotNull(bow);
        Assert.AreEqual(set.OffWeaponBone, FindUp(bow.transform, set.OffWeaponBone), "arco no osso da esquerda");
        var nock = anim.GetBoneTransform(HumanBodyBones.RightHand).Find(set.WeaponBone);
        Assert.AreEqual(15, set.Bow.Length);
        Vector3 D(Vector3 w) => anim.transform.InverseTransformDirection(w).normalized;
        foreach (var c in set.Bow) Assert.IsTrue(c.legacy, c.name);
        foreach (var n in new[] { "idle", "walk", "run", "block", "intercept", "dodge", "hit", "pushed" })
        {
            var c = set.Get(n, false, bow: true);
            for (float t = 0f; t <= c.length; t += 0.05f)
            {
                c.SampleAnimation(anim.gameObject, t);
                Assert.IsTrue(bow.Holds(nock.position), $"{n}: dedos na corda em {t}");
            }
        }
        foreach (var n in new[] { "slash", "power", "counter" })
        {
            var c = set.Get(n, false, bow: true);
            c.SampleAnimation(anim.gameObject, set.BowRelease - 0.02f);
            Assert.IsTrue(bow.Holds(nock.position), n + ": corda puxada");
            bow.Pull(nock.position);
            Assert.Less(bow.Nock.x, bow.Rest.x - 0.2f, n + ": puxada de verdade");
            Assert.Greater(D(nock.forward).z, 0.97f, n + ": a flecha aponta para o alvo");
            Assert.Greater(Vector3.Dot(D(nock.forward), D(bow.transform.right)), 0.97f, n + ": e o arco também");
            Assert.Greater(D(bow.transform.up).y, 0.8f, n + ": arco em pé");
            c.SampleAnimation(anim.gameObject, c.length);
            Assert.IsTrue(bow.Holds(nock.position), n + ": termina com outra flecha encaixada");
        }
        Assert.Less(set.BowRelease, set.StrikeTime);
        Assert.Greater(set.BowGrab, set.StrikeTime);
        bow.Release();
        Assert.AreEqual(bow.Rest, bow.Nock);

        // Morte (Marcus, 2026-12-23): flecha e arco escapam da mão e terminam no chão, longe dos dedos.
        var fall = set.Get("death", false, bow: true);
        fall.SampleAnimation(anim.gameObject, 0f);
        Assert.IsTrue(bow.Holds(nock.position), "death: começa com a flecha na corda");
        Assert.AreEqual(1.5f, fall.length, 0.02f, "death: o clipe inteiro, até ele parar no chão");
        Assert.AreEqual(fall.length, m.FallSeconds, 0.02f, "death: o corpo só some depois da queda");
        fall.SampleAnimation(anim.gameObject, fall.length);
        float H(Vector3 w) => anim.transform.InverseTransformPoint(w).y;
        var bowBone = anim.GetBoneTransform(HumanBodyBones.LeftHand).Find(set.OffWeaponBone);
        float head = H(anim.GetBoneTransform(HumanBodyBones.Head).position);
        Assert.Less(head, 0.25f, "death: corpo no chão");
        Assert.Less(H(nock.position), 0.05f, "death: flecha no chão");
        Assert.Less(H(bowBone.position), 0.15f, "death: arco no chão");
        Assert.Greater(Vector3.Distance(anim.transform.InverseTransformPoint(nock.position), anim.transform.InverseTransformPoint(anim.GetBoneTransform(HumanBodyBones.RightHand).position)), 0.15f, "death: a mão largou a flecha");
    }

    private static string FindUp(Transform t, string name)
    {
        for (; t != null; t = t.parent) if (t.name == name) return name;
        return null;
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

    [TestCase("AventureiroFbx")]
    [TestCase("MagoFbx")]
    [TestCase("GuerreiroFbx")]
    [TestCase("TanqueFbx")]
    [TestCase("ArqueiraFbx")]
    public void Block_StandsShieldInFrontOfChest(string body)
    {
        _u.modelId = body;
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
