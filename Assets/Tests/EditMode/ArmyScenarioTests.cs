// ArmyScenarioTests.cs — batalha dos exércitos: 5 × 10, todos em pé, inimizade por exército e planejamento rápido.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class ArmyScenarioTests
{
    private GridManager _grid; private List<Unit> _units;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        var map = BattlePlan.Generate(PlanKind.Wheel, 11, ArmyScenario.MapSize, 5, army: true);
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = map.width; _grid.height = map.height; _grid.Build();
        _units = ArmyScenario.Muster(_grid);
    }

    [TearDown]
    public void TearDown()
    {
        ArmyScenario.Stop(); UnitRegistry.Clear();
        foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject);
        Object.DestroyImmediate(_grid.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    [Test]
    public void FiveArmiesOfTen_StandingApart_WithTheirOwnBody()
    {
        Assert.AreEqual(50, _units.Count);
        foreach (var g in _units.GroupBy(u => u.teamId))
        {
            Assert.AreEqual(10, g.Count()); Assert.AreEqual(1, g.Select(u => u.modelId).Distinct().Count());
            Assert.AreEqual(10, g.Select(u => u.weaponId + "/" + u.offhandId).Distinct().Count(), "dez versões diferentes");
        }
        var taken = new HashSet<Vector2Int>();
        foreach (var u in _units)
        {
            Assert.IsTrue(_grid.IsAnchorInBounds(u.anchor, 4), u.name);
            for (int x = 0; x < 4; x++) for (int y = 0; y < 4; y++) Assert.IsTrue(taken.Add(u.anchor + new Vector2Int(x, y)), u.name + " em cima de outro");
        }
    }

    [Test]
    public void Hostility_IsByArmy_AndTheLastArmyWins()
    {
        var a = _units[0]; var mate = _units[1]; var foe = _units.First(u => u.teamId != a.teamId);
        Assert.IsFalse(a.IsHostileTo(mate)); Assert.IsTrue(a.IsSameSide(mate)); Assert.IsTrue(a.IsHostileTo(foe)); Assert.IsFalse(a.IsSameSide(foe));
        Assert.AreEqual(5, ArmyScenario.AliveArmies(_units, out _));
        Assert.AreEqual(1, ArmyScenario.AliveArmies(_units.Where(u => u.teamId == 2).ToList(), out int s)); Assert.AreEqual("Magos", ArmyScenario.ArmyName(s));
    }

    [Test]
    public void EveryoneFindsSomethingToDo_Quickly()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); int moved = 0;
        foreach (var u in _units) { u.BeginPlanning(); BeastAI.Plan(u, _units, _grid); if (u.actionSequence.Count > 0) moved++; }
        Debug.Log($"[Exércitos] plano de 50 soldados: {sw.ElapsedMilliseconds} ms, {moved} com plano");
        Assert.GreaterOrEqual(moved, 45, "quase todos têm o que fazer");
        Assert.Less(sw.ElapsedMilliseconds, 5000);
    }

    [Test]
    public void SoldiersDoNotPileUp_AndTheWalkGetsCloserByRoute()
    {
        var ends = new List<(Unit u, Vector2Int a)>();
        foreach (var u in _units) { u.BeginPlanning(); BeastAI.Plan(u, _units, _grid); u.BuildQueueFromPlan(); var last = u.queue.LastOrDefault(q => q.Type == ActionType.Move); ends.Add((u, last != null ? last.Dest : u.anchor)); }
        int piled = 0;
        for (int i = 0; i < ends.Count; i++) for (int j = i + 1; j < ends.Count; j++)
            if (ends[i].u.teamId == ends[j].u.teamId && GridManager.FootprintsOverlap(ends[i].a, 4, ends[j].a, 4)) piled++;
        Assert.AreEqual(0, piled, "companheiros não terminam um em cima do outro");
        foreach (var (u, a) in ends) Assert.IsTrue(a != u.anchor || u.queue.Any(q => q.Type == ActionType.Attack), $"{u.name}: ou avança, ou já golpeia de onde está");
        foreach (var (u, a) in ends) if (u.queue.Count > 2 && u.queue[0].Type == ActionType.Move && u.queue[1].Type == ActionType.Move) Assert.Greater(ReachSearch.Chebyshev(u.anchor, u.queue[1].Dest), u.EffectiveMoveStep / 2, u.name + ": usa o movimento");
    }

    [Test]
    public void Replan_KeepsAStartedAction_AndRefillsTheRest()
    {
        var u = _units[0]; u.BeginPlanning(); BeastAI.Plan(u, _units, _grid); u.BuildQueueFromPlan();
        var head = u.queue[0]; head.IsReaction = true; SoldierAI.Replan(u, _units, _grid, 3); Assert.AreSame(head, u.queue[0], "a espera da reação fica");
        head.IsReaction = false; SoldierAI.Replan(u, _units, _grid, 2);
        Assert.LessOrEqual(ReachSearch.Chebyshev(u.anchor, u.queue[0].Dest), u.EffectiveMoveStep, "a primeira andada parte de onde o corpo está"); Assert.AreEqual(ActionType.Move, u.queue[0].Type, "longe do inimigo: anda, não gasta Fúria à toa");
        Assert.LessOrEqual(u.queue.Sum(q => q.Duration), 2, "só o que cabe no resto do round"); Assert.Greater(u.queue.Count, 0);
    }
}
