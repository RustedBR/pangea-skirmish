using System.Collections;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>Guerreiro FBX do Tripo (2026-12-05): unidade com a aparência "GuerreiroFbx" usa a animação por código nos ossos.</summary>
public class ClipRigTests
{
    private Battlefield _b;
    [UnitySetUp] public IEnumerator SetUp() { LogAssert.ignoreFailingMessages = true; _b = new Battlefield(); yield return _b.Build(); }
    [TearDown] public void TearDown() { Battlefield.Clean(); }

    [UnityTest]
    public IEnumerator FbxLook_UsesSkinnedRig_AndAnimates()
    {
        Assert.IsTrue(World3D.Has("GuerreiroFbx"), "FBX está em Resources/Models/Base");
        var u = _b.Add("Herói", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
        u.modelId = "GuerreiroFbx";
        u.Model3D.RebuildEquipment(WeaponCatalog.Get("IronSword"), "");
        yield return null;
        Assert.AreEqual("GuerreiroFbx", u.Model3D.ModelName);
        var sk = u.Model3D.GetComponentInChildren<SkinnedMeshRenderer>();
        Assert.IsNotNull(sk, "malha com esqueleto");
        u.Model3D.PlayAttack(0.5f);
        for (int i = 0; i < 10; i++) yield return null;
        u.Model3D.PlayDeath();
        for (int i = 0; i < 10; i++) yield return null;
        Assert.IsTrue(sk.enabled);
    }

    [UnityTest]
    public IEnumerator NewLooks_Spawn_AndSkeletonUsesGameAnimation()
    {
        var u = _b.Add("Herói", Team.Player, new Vector2Int(6, 6), "IronSword", 0);
        foreach (var id in new[] { "AventureiroFbx", "MagoFbx", "TanqueFbx", "ArqueiraFbx" })
        {
            u.modelId = id;
            u.Model3D.RebuildEquipment(WeaponCatalog.Get("IronSword"), "");
            yield return null;
            Assert.AreEqual(id, u.Model3D.ModelName);
            var r = (Renderer)u.Model3D.GetComponentInChildren<SkinnedMeshRenderer>() ?? u.Model3D.GetComponentInChildren<MeshRenderer>();
            Assert.IsNotNull(r.sharedMaterial.mainTexture, id + " mantém a textura");
        }
        u.modelId = "AventureiroFbx";
        u.Model3D.RebuildEquipment(WeaponCatalog.Get("IronSword"), "");
        yield return null; yield return null;
        var anim = u.Model3D.GetComponentInChildren<Animator>();
        var arm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var before = arm.localRotation;
        u.Model3D.PlayAttack(0.6f);
        yield return new WaitForSeconds(0.25f);   // frames de teste são curtos demais para o clipe andar
        Assert.Greater(Quaternion.Angle(before, arm.localRotation), 1f, "o golpe mexe o braço");
        Assert.AreEqual("IronSword", u.Model3D.WeaponModelName, "a arma vai na mão do esqueleto");
    }
}
