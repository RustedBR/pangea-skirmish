// SqueezeStagesTests.cs — espremer, etapas 2 a 5: espelho do simulador, ticks do plano e destinos inteiros (2026-12-20).

using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class SqueezeStagesTests
{
    private GridManager _grid;
    private bool _flag;
    private readonly List<Unit> _made = new List<Unit>();

    [SetUp]
    public void SetUp() { TestKit.LoadTuning(); _flag = Tuning.Get().squeezeEnabled; }

    [TearDown]
    public void TearDown()
    {
        Tuning.Get().squeezeEnabled = _flag;
        foreach (var u in _made) if (u != null) Object.DestroyImmediate(u.gameObject);
        _made.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        _grid = null;
    }

    private GridManager WallWithGap(int gap)
    {
        PropCatalog.Register(new PropDef { id = "SqWallA", model = "GiantTree", sizeX = 20, sizeY = 6, block = PropBlock.High });
        PropCatalog.Register(new PropDef { id = "SqWallB", model = "GiantTree", sizeX = 20 - gap, sizeY = 6, block = PropBlock.High });
        var map = MapData.CreateEmpty(40, 40);
        map.props.Add(new PropPlacement("SqWallA", 0, 10));
        map.props.Add(new PropPlacement("SqWallB", 20 + gap, 10));
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = 40; _grid.height = 40;
        _grid.Build();
        return _grid;
    }

    private Unit UnitOn(GridManager g, Vector2Int at, int fp)
    {
        var u = TestKit.Unit("Sq" + _made.Count, at, fp);
        typeof(Unit).GetField("_grid", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(u, g);
        _made.Add(u);
        return u;
    }

    private static void PlanMove(Unit u, Vector2Int dest)
    {
        u.plannedPath.Add(dest);
        u.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = u.plannedMoveCount });
        u.plannedMoveCount++;
        u.RecomputePlannedAnchor();
        u.RecomputeTickBudget();
    }

    // ------------------------------------------------------------------ simulador = jogo

    [Test]
    public void SimTerrain_ReachRouteAndGaps_MatchTheGrid()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = true;
        var st = new SimTerrain(g);
        var from = new Vector2Int(19, 7);
        var real = new HashSet<Vector2Int>(g.GetMoveDistances(from, 14, 4).Keys);
        var sim = new HashSet<Vector2Int>(st.ReachableMove(from, 14, 4));
        Assert.IsTrue(real.SetEquals(sim), "mesmos destinos alcançáveis");
        Assert.IsTrue(real.Contains(new Vector2Int(19, 18)), "alcança o outro lado do muro");
        foreach (var a in sim) Assert.IsFalse(g.IsSqueezedAnchor(a, 4), "nunca para dentro do vão: " + a);

        var to = new Vector2Int(19, 18);
        var rg = g.GetMoveRoute(from, to, 4);
        var rs = st.Route(from, to, 4, 0, null);
        Assert.IsNotNull(rs);
        Assert.AreEqual(rg.Count, rs.Length);
        for (int i = 0; i < rs.Length; i++) Assert.AreEqual(rg[i], rs[i], "passo " + i);
        Assert.AreEqual(1, g.MoveGaps(from, to, 4));
        Assert.AreEqual(1, st.MoveGaps(from, to, 4));
        Assert.IsTrue(st.HasSqueeze(4));
        Assert.IsFalse(st.HasSqueeze(1), "corpo 1×1 nunca espreme");
    }

    [Test]
    public void SimTerrain_FlagOff_IsTheStrictReach()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = false;
        var st = new SimTerrain(g);
        var from = new Vector2Int(19, 7);
        Assert.IsFalse(st.HasSqueeze(4));
        var a = new HashSet<Vector2Int>(st.ReachableMove(from, 14, 4));
        var b = new HashSet<Vector2Int>(st.Reachable(from, 14, 4));
        Assert.IsTrue(a.SetEquals(b));
        Assert.IsFalse(a.Contains(new Vector2Int(19, 18)));
        Assert.AreEqual(0, st.MoveGaps(from, new Vector2Int(19, 18), 4));
    }

    // ------------------------------------------------------------------ ticks do plano

    [Test]
    public void PlannedMove_ThroughAGap_CostsOneExtraTick()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = true;
        var u = UnitOn(g, new Vector2Int(19, 5), 4);
        int baseT = TickRules.Duration(u, ActionType.Move, false);
        PlanMove(u, new Vector2Int(19, 18));
        Assert.AreEqual(1, u.actionSequence[0].SqueezeExtra);
        Assert.AreEqual(baseT + 1, TickRules.Duration(u, u.actionSequence[0]));
        Assert.AreEqual(baseT + 1, u.PlannedTicks());
        PlanMove(u, new Vector2Int(19, 5));   // volta pelo mesmo vão: paga de novo
        Assert.AreEqual(1, u.actionSequence[1].SqueezeExtra);
        Assert.AreEqual(2 * baseT + 2, u.PlannedTicks());
    }

    [Test]
    public void PlannedMove_FlagOff_OrOneByOne_PaysNothing()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = false;
        var off = UnitOn(g, new Vector2Int(19, 5), 4);
        PlanMove(off, new Vector2Int(19, 7));
        Assert.AreEqual(0, off.actionSequence[0].SqueezeExtra);
        Tuning.Get().squeezeEnabled = true;
        var one = UnitOn(g, new Vector2Int(21, 5), 1);
        PlanMove(one, new Vector2Int(21, 18));
        Assert.AreEqual(0, one.actionSequence[0].SqueezeExtra);
        PlanMove(off, new Vector2Int(19, 8));   // recalcula ligado: ainda sem vão
        Assert.AreEqual(0, off.actionSequence[1].SqueezeExtra);
    }

    [Test]
    public void RemovingTheFirstMove_ReDerivesTheCostOfTheSecond()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = true;
        var u = UnitOn(g, new Vector2Int(19, 5), 4);
        PlanMove(u, new Vector2Int(19, 8));    // antes do muro: 0 vão
        PlanMove(u, new Vector2Int(19, 18));   // atravessa: 1 vão
        Assert.AreEqual(0, u.actionSequence[0].SqueezeExtra);
        Assert.AreEqual(1, u.actionSequence[1].SqueezeExtra);
        PlanEditor.RemoveAt(u, 0);
        Assert.AreEqual(1, u.actionSequence[0].SqueezeExtra, "agora parte da posição original, e ainda atravessa o vão");
    }

    [Test]
    public void BuiltQueue_CarriesTheSqueezedDuration()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = true;
        var u = UnitOn(g, new Vector2Int(19, 5), 4);
        int baseT = TickRules.Duration(u, ActionType.Move, false);
        PlanMove(u, new Vector2Int(19, 18));
        u.BuildQueueFromPlan();
        Assert.AreEqual(1, u.queue.Count);
        Assert.AreEqual(baseT + 1, u.queue[0].Duration);
    }

    [Test]
    public void ReorderingMoves_ReDerivesTheCost()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = true;
        var u = UnitOn(g, new Vector2Int(19, 5), 4);
        PlanMove(u, new Vector2Int(19, 18));   // atravessa
        PlanMove(u, new Vector2Int(19, 20));   // já do outro lado: 0 vão
        Assert.AreEqual(1, u.actionSequence[0].SqueezeExtra);
        Assert.AreEqual(0, u.actionSequence[1].SqueezeExtra);
        Assert.IsTrue(PlanEditor.Move(u, 1, 0));
        // agora (19,20) sai de (19,5) e atravessa (1 vão); (19,18) parte de (19,20), já do outro lado: 0
        Assert.AreEqual(1, u.actionSequence[0].SqueezeExtra);
        Assert.AreEqual(0, u.actionSequence[1].SqueezeExtra);
        Assert.IsTrue(PlanEditor.Move(u, 0, 1));   // volta à ordem de antes
        Assert.AreEqual(1, u.actionSequence[0].SqueezeExtra);
        Assert.AreEqual(0, u.actionSequence[1].SqueezeExtra);
    }
}
