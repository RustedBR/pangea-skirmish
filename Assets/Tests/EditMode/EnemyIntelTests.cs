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

    // ── etapa 11: a ameaça na placa do inimigo ────────────────────────────────────────────────────────
    [Test]
    public void AttackTick_CurrentAction_ReportsWhenTheBlowLands()
    {
        // fila: golpe de 2 em mim, depois andada. O golpe cai na ação 2 do round.
        Assert.AreEqual(2, EnemyIntel.AttackTick(_enemy, _me, false));
    }

    [Test]
    public void AttackTick_WithoutVision_DoesNotLookPastTheCurrentAction()
    {
        _enemy.queue.Clear();
        _enemy.queue.Add(new QueuedAction { Type = ActionType.Move, Duration = 1 });
        _enemy.queue.Add(new QueuedAction { Type = ActionType.Attack, Duration = 2, Attack = new PlannedAttack { TargetUnit = _me } });
        Assert.AreEqual(0, EnemyIntel.AttackTick(_enemy, _me, false), "sem Visão, o 2º bloco é invisível");
        Assert.AreEqual(3, EnemyIntel.AttackTick(_enemy, _me, true), "com Visão: 1 de andada + 2 do golpe");
    }

    [Test]
    public void AttackTick_AnotherTarget_IsNotMyThreat()
    {
        var other = TestKit.Unit("Outro", new Vector2Int(30, 10), 4);
        _enemy.queue[0].Attack = new PlannedAttack { TargetUnit = other };
        Assert.AreEqual(0, EnemyIntel.AttackTick(_enemy, _me, true));
        Object.DestroyImmediate(other.gameObject);
    }

    [Test]
    public void AttackTick_EmptyQueue_IsZero()
    {
        _enemy.queue.Clear();
        Assert.AreEqual(0, EnemyIntel.AttackTick(_enemy, _me, true));
        Assert.AreEqual(0, EnemyIntel.AttackTick(null, _me, true));
    }

    // ── Vida no cartão: golpes conhecidos e ganho da postura ──────────────────────────────────────────
    [Test]
    public void ExpectedDamage_CountsKnownBlowOnMe_NotOnOthers()
    {
        _me.team = Team.Player; _enemy.team = Team.Enemy;
        var all = new System.Collections.Generic.List<Unit> { _me, _enemy };
        Assert.Greater(EnemyIntel.ExpectedDamage(_me, all, false), 0, "golpe em curso mirado em mim");
        _enemy.queue.Clear();
        Assert.AreEqual(0, EnemyIntel.ExpectedDamage(_me, all, true), "sem fila não há dano previsto");
    }

    [Test]
    public void ProjectCard_IncludesPostureHpGain()
    {
        int hp = _me.currentHP, max = _me.stats.MaxHP;
        _me.plannedPosture = Posture.Defensive;
        Assert.Greater(_me.PlanMaxHP, max, "Defensiva aumenta o máximo");
        Assert.AreEqual(hp + _me.PlanMaxHP - max, _me.ProjectCard().hp);
    }
}
