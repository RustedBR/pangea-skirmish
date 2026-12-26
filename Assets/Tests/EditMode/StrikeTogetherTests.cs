// StrikeTogetherTests.cs — golpes da mesma ação ao mesmo tempo (2026-12-25): quem pode sair junto, e um golpe não mexe no estado do outro.

using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class StrikeTogetherTests
{
    private const BindingFlags F = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly List<GameObject> _gos = new List<GameObject>();

    [SetUp] public void SetUp() => TestKit.LoadTuning();
    [TearDown] public void TearDown() { foreach (var g in _gos) if (g != null) Object.DestroyImmediate(g); _gos.Clear(); AttackResolver.AimLock = null; SpellResolver.PendingPushes.Clear(); }

    private Unit At(int x, int y) { var u = TestKit.Unit("u" + x + "_" + y, new Vector2Int(x, y), 4); _gos.Add(u.gameObject); return u; }
    private static RoundManager.StrikeCast Cast(params Unit[] us) => new RoundManager.StrikeCast { Units = new List<Unit>(us) };

    [Test]
    public void FarApart_GoTogether_SharedPerson_WaitsInOrder()
    {
        var a = Cast(At(0, 0), At(5, 0)); var b = Cast(At(40, 0), At(45, 0)); var c = Cast(At(5, 6), a.Units[1]); var d = Cast(At(80, 0), At(85, 0));
        CollectionAssert.AreEqual(new[] { 0, 1, 3 }, RoundManager.Ready(new List<RoundManager.StrikeCast> { a, b, c, d }, new List<RoundManager.StrikeCast>()));
        CollectionAssert.AreEqual(new[] { 1 }, RoundManager.Ready(new List<RoundManager.StrikeCast> { c, d }, new List<RoundManager.StrikeCast> { a }), "quem divide o alvo espera; o de longe entra");
    }

    [Test]
    public void ALaterStrike_NeverPassesAnEarlierOne_ItDependsOn()
    {
        var a = Cast(At(0, 0), At(5, 0)); var b = Cast(a.Units[1], At(10, 0)); var c = Cast(b.Units[1], At(20, 0));
        CollectionAssert.AreEqual(new[] { 0 }, RoundManager.Ready(new List<RoundManager.StrikeCast> { a, b, c }, new List<RoundManager.StrikeCast>()), "c depende de b, que ainda espera a");
    }

    [Test]
    public void TooClose_OrNeedingTheScreen_GoesAlone()
    {
        Assert.IsTrue(RoundManager.Clash(Cast(At(0, 0)), Cast(At(4 + RoundManager.StrikeSpacing - 1, 0))), "um empurrão alcança o outro");
        Assert.IsFalse(RoundManager.Clash(Cast(At(0, 10)), Cast(At(4 + RoundManager.StrikeSpacing + 1, 10))));
        var solo = Cast(At(0, 30)); solo.Alone = true; Assert.IsTrue(RoundManager.Clash(solo, Cast(At(90, 30))));
    }

    [Test]
    public void TwoStrikesAtOnce_KeepTheirOwnState()
    {
        var go = new GameObject("rm"); go.SetActive(false); _gos.Add(go); var rm = go.AddComponent<RoundManager>();
        var attacker = typeof(RoundManager).GetField("_reactionAttacker", F); var apart = typeof(RoundManager).GetMethod("Apart", F);
        var a = At(0, 0); var b = At(40, 0); int ended = 0; var seen = new List<string>();
        IEnumerator Strike(Unit me, int waits)
        {
            attacker.SetValue(rm, me); AttackResolver.AimLock = me.anchor; SpellResolver.PendingPushes.Add(new SpellResolver.PushOrder { Unit = me });
            for (int i = 0; i < waits; i++) yield return null;
            seen.Add((ReferenceEquals(attacker.GetValue(rm), me) && AttackResolver.AimLock == me.anchor && SpellResolver.PendingPushes.Count == 1 && SpellResolver.PendingPushes[0].Unit == me) + "");
        }
        var x = (IEnumerator)apart.Invoke(rm, new object[] { Strike(a, 3), (System.Action)(() => ended++) }); var y = (IEnumerator)apart.Invoke(rm, new object[] { Strike(b, 2), (System.Action)(() => ended++) });
        bool mx = true, my = true; for (int i = 0; i < 10; i++) { if (mx) mx = x.MoveNext(); if (my) my = y.MoveNext(); }
        Assert.AreEqual(2, ended); CollectionAssert.AreEqual(new[] { "True", "True" }, seen, "cada golpe vê só o que é dele");
    }

    [Test]
    public void AStrikeThatBreaks_DoesNotHoldTheRound()
    {
        var go = new GameObject("rm"); go.SetActive(false); _gos.Add(go); var rm = go.AddComponent<RoundManager>(); bool ended = false;
        IEnumerator Bad() { yield return null; throw new System.InvalidOperationException("teste"); }
        UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, "InvalidOperationException: teste");
        var x = (IEnumerator)typeof(RoundManager).GetMethod("Apart", F).Invoke(rm, new object[] { Bad(), (System.Action)(() => ended = true) });
        while (x.MoveNext()) { }
        Assert.IsTrue(ended);
    }

    [Test]
    public void Initiative_IsShort_AfterTheFirstRound([Values(2, 4, 8, 12)] int people)
    {
        var (spin, step, hold) = RoundManager.InitiativeTimes(people, false); Assert.LessOrEqual(spin + step * people + hold, 2.11f); Assert.Greater(step, 0.05f, "dá para ver um parar depois do outro");
        var full = RoundManager.InitiativeTimes(people, true); Assert.Greater(full.spin + full.step * people, 4f, "a apresentação do 1º round continua");
    }
}
