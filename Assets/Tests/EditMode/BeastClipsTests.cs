using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Urso quadrúpede (2026-12-22): prefab com as 22 animações, na frente certa, e a mistura de clipes.</summary>
public class BeastClipsTests
{
    private static readonly string[] Names =
    {
        "idle", "walk", "run", "slash", "bite", "smash", "counter", "hit", "block", "intercept",
        "dodge", "dash", "tackle", "pushed", "squeeze", "cast", "roar", "death", "fury", "stone", "flow", "aim", "snap", "burst", "boil", "magma", "lance",
    };
    private GameObject _go;
    private MonsterClips _set;

    [SetUp]
    public void SetUp()
    {
        _go = Object.Instantiate(Resources.Load<GameObject>("Models/Base/Urso"));
        _set = _go.GetComponent<MonsterClips>();
    }

    [TearDown] public void TearDown() => Object.DestroyImmediate(_go);

    private Transform Bone(string n) => _go.GetComponentsInChildren<Transform>().First(t => t.name == n);

    [Test]
    public void Prefab_HasEveryClip_AndStrikeFitsAttacks()
    {
        foreach (var n in Names) Assert.IsNotNull(_set.Get(n), "falta o clipe " + n);
        foreach (var n in new[] { "slash", "bite", "smash", "counter" })
            Assert.Greater(_set.Get(n).length, _set.StrikeTime + 0.2f, n + " tem volta depois do acerto");
        Assert.Greater(Bone(_set.HeadBone).position.z, 0.1f, "a frente do urso é +Z");
        Assert.Less(Bone("L_Hand").position.x, Bone("R_Hand").position.x, "esquerda e direita no lugar");
    }

    [Test]
    public void Block_And_Intercept_AreDifferentPoses()
    {
        var hand = Bone("L_Hand");
        _set.Get("block").SampleAnimation(_go, 0.35f); var a = hand.position;
        _set.Get("intercept").SampleAnimation(_go, 0.35f);
        Assert.Greater(Vector3.Distance(a, hand.position), 0.2f);
    }

    [Test]
    public void Mixer_FullWeightReplaces_HalfWeightBlends_LoopWraps()
    {
        var mix = new BeastAnimator(_go, _set);
        var head = Bone("Head");
        Vector3 Head(System.Action layers) { mix.Begin(); layers(); mix.Apply(); return head.position; }
        var idle = Head(() => mix.Layer("idle", 0f, 1f, true));
        var roar = Head(() => { mix.Layer("idle", 0f, 1f, true); mix.Layer("roar", 1.2f, 1f); });
        var half = Head(() => { mix.Layer("idle", 0f, 1f, true); mix.Layer("roar", 1.2f, 0.5f); });
        Assert.Greater(Vector3.Distance(idle, roar), 0.2f, "o rugido ergue a cabeça");
        Assert.Less(Vector3.Distance(idle, half), Vector3.Distance(idle, roar));
        Assert.Greater(Vector3.Distance(idle, half), 0.05f);
        var wrapped = Head(() => mix.Layer("idle", mix.Length("idle"), 1f, true));
        Assert.Less(Vector3.Distance(idle, wrapped), 0.01f);
    }
}
