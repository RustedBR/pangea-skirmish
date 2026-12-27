using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Redesenho do planejamento, etapa 5: o que cada passo da fila mostra no campo (PlanSimulator).</summary>
public class PlanSimulatorTests
{
    private static readonly Vector2Int Start = new Vector2Int(17, 9);
    private Unit _me, _enemy;
    private List<Unit> _all;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        RuntimeMultiplayerSession.IsMultiplayer = false;
        _me = TestKit.Unit("Você", Start, 4);
        _enemy = TestKit.Unit("Atacante", new Vector2Int(40, 9), 4);
        _me.team = Team.Player; _enemy.team = Team.Enemy;
        _all = new List<Unit> { _me, _enemy };
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var u in _all) Object.DestroyImmediate(u.gameObject);
    }

    private void Walk(Vector2Int to)
    {
        _me.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = _me.plannedMoveCount });
        _me.plannedPath.Add(to);
        _me.plannedMoveCount++;
    }

    private void Attack(PlannedAttack a)
    {
        _me.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = _me.plannedAttacks.Count });
        _me.plannedAttacks.Add(a);
    }

    private void Concentrate() => _me.actionSequence.Add(new ScheduledAction { Type = ActionType.Concentrate });

    [Test]
    public void Steps_KeepTheRealNumberAndPosition()
    {
        var a = Start + new Vector2Int(3, 0);
        var b = a + new Vector2Int(0, 3);
        Walk(a); Concentrate(); Walk(b);

        var s = PlanSimulator.Run(_me, _all);
        Assert.AreEqual(3, s.Count);
        Assert.AreEqual(1, s[1].Index);
        Assert.AreEqual(a, s[1].Pos, "Concentrar fica onde a andada anterior parou");
        Assert.AreEqual(a, s[2].At);
        Assert.AreEqual(b, s[2].Pos);
        Assert.IsFalse(s[0].Warn || s[1].Warn || s[2].Warn);
    }

    [Test]
    public void Move_TooFarAfterReorder_Warns()
    {
        int reach = _me.EffectiveMoveStep;
        var near = Start + new Vector2Int(reach, 0);
        var far = near + new Vector2Int(reach, 0);
        Walk(near); Walk(far);
        Assert.IsTrue(PlanEditor.Move(_me, 1, 0));

        var s = PlanSimulator.Run(_me, _all);
        Assert.IsTrue(s[0].Warn, "a segunda andada passou para a frente e não alcança");
        StringAssert.StartsWith("Longe demais daqui", s[0].Warning);
        Assert.IsTrue(s[0].Blocked, "andada longe demais não sai");
    }

    [Test]
    public void Move_OverSomeone_WarnsOnlyOnTheLastStop()
    {
        _enemy.anchor = Start + new Vector2Int(3, 0);
        Walk(_enemy.anchor);
        var over = PlanSimulator.Run(_me, _all)[0];
        Assert.IsTrue(over.Warn);
        Assert.IsFalse(over.Blocked, "terminar em cima de alguém alerta, mas a andada sai");

        Walk(Start + new Vector2Int(8, 0));   // saiu de cima: a parada do meio não avisa
        var s = PlanSimulator.Run(_me, _all);
        Assert.IsFalse(s[0].Warn);
        Assert.IsFalse(s[1].Warn);
    }

    [Test]
    public void Attack_StartsFromWhereThePlanIs_AndWarnsOnAMiss()
    {
        _enemy.anchor = Start + new Vector2Int(9, 0);
        var walk = Start + new Vector2Int(5, 0);   // encosta no inimigo
        Walk(walk);
        Attack(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = _enemy });

        var s = PlanSimulator.Run(_me, _all)[1];
        Assert.AreEqual(walk, s.At);
        Assert.IsTrue(s.HasAim);
        Assert.Greater(s.Cells.Count, 0);
        Assert.IsNull(s.Warning);

        _enemy.anchor = Start + new Vector2Int(30, 0);
        var far = PlanSimulator.Run(_me, _all)[1];
        Assert.IsTrue(far.Blocked, "o alvo saiu do alcance: o golpe não sai");
        StringAssert.Contains("fora do alcance", far.Warning);
    }

    [Test]
    public void Attack_TileOutOfReach_SaysTheStrikeDoesNotGoOut()
    {
        Attack(new PlannedAttack { Mode = AttackMode.Tile, TargetTile = Start + new Vector2Int(20, 0) });
        Assert.AreEqual("Mira fora do alcance daqui: o golpe não sai", PlanSimulator.Run(_me, _all)[0].Warning);
    }

    [Test]
    public void Dash_MovesToPlanEnd()
    {
        var end = Start + new Vector2Int(6, 0);
        _enemy.anchor = end + new Vector2Int(4, 0);   // é ele quem para o Dash uma casa antes da mira
        _me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 0 });
        _me.plannedSpells.Add(new PlannedSpell { SpellId = "Leap", TargetTile = end + Vector2Int.right, PlanEnd = end });

        var s = PlanSimulator.Run(_me, _all)[0];
        Assert.IsTrue(s.Moves);
        Assert.AreEqual(end, s.Pos);
        Assert.IsNull(s.Warning, "parou onde o jogador viu ao mirar");
        Assert.IsNull(s.Cells);
    }
}
