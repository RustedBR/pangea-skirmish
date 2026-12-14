using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Redesenho do planejamento, etapa 8: a fileira do inimigo só mostra o que dá para saber.</summary>
public class EnemyIntelTests
{
    private Unit _enemy, _me;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        _enemy = TestKit.Unit("Atacante", new Vector2Int(10, 10), 4);
        _me = TestKit.Unit("Você", new Vector2Int(20, 10), 4);
        _enemy.queue.Add(new QueuedAction { Type = ActionType.Attack, Duration = 2, Attack = new PlannedAttack { TargetUnit = _me } });
        _enemy.queue.Add(new QueuedAction { Type = ActionType.Move, Duration = 1 });
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_enemy.gameObject);
        Object.DestroyImmediate(_me.gameObject);
    }

    [Test]
    public void NothingSeen_AllColumnsUnknown()
    {
        var s = EnemyIntel.KnownSteps(_enemy, 4, false, false);
        Assert.AreEqual(4, s.Count);
        Assert.IsTrue(s.TrueForAll(x => !x.Known && x.Ticks == 1));
    }

    [Test]
    public void SeeingTheCurrentAction_HidesTheRest()
    {
        var s = EnemyIntel.KnownSteps(_enemy, 4, true, false);
        Assert.AreEqual(3, s.Count, "o golpe de 2 casas e duas casas '?'");
        Assert.IsTrue(s[0].Known);
        Assert.AreEqual(ActionType.Attack, s[0].Type);
        Assert.AreEqual(2, s[0].Ticks);
        Assert.AreSame(_me, s[0].Target);
        Assert.IsFalse(s[1].Known || s[2].Known);
    }

    [Test]
    public void Vision_ShowsTheWholeQueue()
    {
        var s = EnemyIntel.KnownSteps(_enemy, 4, true, true);
        Assert.AreEqual(3, s.Count);
        Assert.AreEqual(ActionType.Move, s[1].Type);
        Assert.IsFalse(s[2].Known);
    }

    [Test]
    public void LongAction_IsCutAtTheLastColumn()
    {
        _enemy.queue[0].Duration = 6;
        var s = EnemyIntel.KnownSteps(_enemy, 4, true, true);
        Assert.AreEqual(1, s.Count);
        Assert.AreEqual(4, s[0].Ticks);
    }
}
