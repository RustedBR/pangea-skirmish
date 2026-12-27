// SightTests.cs: Visão arcana (Marcus, 2026-12-27): os incrementos Visão compartilhada e Premonição, iguais no jogo e no simulador, e o que os fantasmas leem do
// plano dos outros (GhostSteps): nada que a regra não faça, e nada que mude a regra.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class SightTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field;
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning(); UnitRegistry.Clear(); RuntimeMultiplayerSession.IsMultiplayer = false; SpellResolver.NoDodge = false; SpellResolver.DeferPushes = false; SpellResolver.WallBlocks.Clear(); _field = new SpellField(); SpellField.Current = _field; BattleRng.Seed(7);
        var map = MapData.CreateEmpty(60, 40); for (int i = 0; i < 2400; i++) map.heights[i] = 3; _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = 60; _grid.height = 40; _grid.Build();
    }
    [TearDown]
    public void TearDown()
    {
        if (PlanGhosts.Any) PlanGhosts.I.Clear(); var g = GameObject.Find("FantasmasDoPlano"); if (g != null) Object.DestroyImmediate(g); foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear(); if (_grid != null) Object.DestroyImmediate(_grid.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
        UnitRegistry.Clear(); SpellField.Current = null; BattleRng.Reset(); TestKit.LoadTuning();
    }
    private Unit Put(string name, Vector2Int at, Team team, string weapon = "IronSword")
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = weapon; u.modelId = "GuerreiroFbx"; u.stats = new UnitStatBlock { STR = 6, VIT = 40, DEX = 6, AGI = 5, INT = 6, WIS = 6, Footprint = 4 }.ToAttributeStats(); u.Init(_grid, at, Color.white, ""); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u); u.currentHP = u.stats.MaxHP; u.currentMana = u.stats.MaxMana; u.currentStamina = u.stats.MaxStamina; return u;
    }
    private static int Boosts(int share, int react) => SpellBoosts.WithLevel(SpellBoosts.WithLevel(0, SpellBoosts.SharedSight, share), SpellBoosts.Premonition, react);
    private static PlannedSpell Sight(int share, int react, Unit me) => new PlannedSpell { SpellId = "ArcaneSight", Boosts = Boosts(share, react), TargetTile = me.anchor };
    private List<string> Cast(Unit me, int share, int react) => SpellResolver.Resolve(me, Sight(share, react, me), _units, _grid, _field);
    private void EndRound() { foreach (var u in _units) { u.EndRoundBuffs(); u.ResetReactionsForRound(); } }
    private SimState InSim(Unit me, PlannedSpell ps)
    {
        var s = SimState.Capture(_units, _grid, 1, 1); var run = new SimRun(); run.Begin(s, null, null, null); foreach (var u in s.Units) { u.QClear(); u.PolicyDriven = false; }
        s.Units[_units.IndexOf(me)].QAdd(new SimQueueItem { Type = ActionType.Spell, SpellId = ps.SpellId, Def = ps.Def, Boosts = ps.Boosts, TargetIdx = -1, TargetTile = ps.TargetTile, Duration = 1, Paid = true, PlanIndex = -1 }); run.RunToEnd(); return s;
    }

    [Test]
    public void Cost_IsOneMana_PlusOnePerLevel()
    {
        int Mana(int share, int react) => SpellBoosts.Apply(SpellCatalog.Get("ArcaneSight"), Boosts(share, react)).ManaPart; Assert.AreEqual(1, Mana(0, 0)); Assert.AreEqual(2, Mana(1, 0)); Assert.AreEqual(3, Mana(2, 0)); Assert.AreEqual(4, Mana(2, 1));
        var d = SpellCatalog.Get("ArcaneSight"); Assert.AreEqual(2, SpellBoosts.MaxLevel(d, SpellBoosts.SharedSight)); Assert.AreEqual(1, SpellBoosts.MaxLevel(d, SpellBoosts.Premonition)); Assert.AreEqual(0, SpellBoosts.MaxLevel(SpellCatalog.Get("Ember"), SpellBoosts.Premonition));
    }

    [Test]
    public void SharedSight_ReachesAlliesInsideTheRing_NeverFoes()
    {
        var me = Put("maga", V(20, 20), Team.Player); var near = Put("perto", V(29, 20), Team.Player); var far = Put("longe", V(30, 20), Team.Player); var foe = Put("fera", V(20, 26), Team.Enemy); Assert.AreEqual(6, GridManager.FootprintGap(me.anchor, 4, near.anchor, 4));
        Cast(me, 0, 0); Assert.IsTrue(me.HasPlanningVision); Assert.IsFalse(near.HasPlanningVision, "sem o incremento, só quem conjurou");
        Cast(me, 1, 0); Assert.IsTrue(near.HasPlanningVision); Assert.AreEqual(1, near.foresightRounds); Assert.IsFalse(far.HasPlanningVision, "7 casas"); Cast(me, 2, 0); Assert.IsTrue(far.HasPlanningVision, "nível 2: 12 casas"); Assert.IsFalse(foe.HasPlanningVision); Assert.AreEqual(0, foe.foresightRounds);
        EndRound(); Assert.AreEqual(1, near.foresightRounds, "entrou neste round: vale o próximo inteiro"); EndRound(); Assert.AreEqual(0, near.foresightRounds);
    }

    [Test]
    public void Premonition_GivesOneMoreReaction_WhileTheSightLasts()
    {
        var me = Put("maga", V(20, 20), Team.Player); var ally = Put("aliado", V(26, 20), Team.Player); Assert.AreEqual(1, me.remainingReactions); Cast(me, 1, 1); Assert.AreEqual(2, me.remainingReactions, "já vale no round em que foi lançada"); Assert.AreEqual(1, ally.remainingReactions, "só quem conjurou");
        Cast(me, 0, 1); Assert.AreEqual(2, me.remainingReactions, "lançar de novo não soma"); EndRound(); Assert.AreEqual(2, me.remainingReactions); Cast(me, 0, 0); Assert.AreEqual(2, me.remainingReactions); EndRound(); Assert.AreEqual(2, me.remainingReactions, "renovada sem o incremento, a premonição segue até a visão acabar"); EndRound(); Assert.AreEqual(1, me.remainingReactions); Assert.AreEqual(0, me.foresightReactions);
    }

    [Test]
    public void Simulator_EndsTheRoundLikeTheGame([Values(0, 1, 2)] int share, [Values(0, 1)] int react)
    {
        var me = Put("maga", V(20, 20), Team.Player); Put("perto", V(28, 20), Team.Player); Put("longe", V(34, 20), Team.Player); Put("fera", V(20, 28), Team.Enemy); var s = InSim(me, Sight(share, react, me)); Cast(me, share, react); EndRound();
        for (int i = 0; i < _units.Count; i++) { var u = _units[i]; var x = s.Units[i]; Assert.AreEqual(u.foresightRounds, x.ForesightRounds, u.unitName); Assert.AreEqual(u.foresightPlans, x.ForesightPlans, u.unitName); Assert.AreEqual(u.remainingReactions, x.ReactionsLeft, u.unitName); Assert.AreEqual(u.foresightReactions, x.ForesightReactions, u.unitName); }
    }

    // ------------------------------------------------------------------ fantasmas

    private static DraftBlock Walk(Vector2Int to, int n) => new DraftBlock { Type = ActionType.Move, Ticks = 1, Dest = to, Tiles = n };
    private static DraftBlock Hit(Unit t) => new DraftBlock { Type = ActionType.Attack, Ticks = 2, TargetUnitId = UnitRegistry.GetId(t) };
    private static PlanDraft Plan(Unit u, params DraftBlock[] b) { var d = new PlanDraft { UnitId = UnitRegistry.GetId(u), RoundNum = 1, Rev = 1, Source = DraftSource.HumanDraft, Locked = true, ConfidencePct = 100, Blocks = b.ToList() }; d.AssignIds(); return d; }

    [Test]
    public void Steps_FollowThePlan_FromStopToStop()
    {
        var me = Put("eu", V(10, 20), Team.Player); var foe = Put("fera", V(30, 20), Team.Enemy); var l = GhostSteps.From(Plan(foe, Walk(V(22, 20), 8), Walk(V(14, 20), 8), Hit(me)), foe, _units); Assert.AreEqual(3, l.Count);
        Assert.AreEqual(V(30, 20), l[0].At); Assert.AreEqual(V(22, 20), l[0].Pos); Assert.AreEqual(V(22, 20), l[1].At); Assert.AreEqual(V(14, 20), l[2].Pos); Assert.AreEqual(2, l[2].Tick0); Assert.AreEqual(me, l[2].Target); Assert.IsTrue(l[2].Cells.Exists(c => c.x >= me.anchor.x && c.x < me.anchor.x + 4 && c.y >= me.anchor.y && c.y < me.anchor.y + 4), "a área do golpe alcança o alvo"); Assert.AreEqual(V(30, 20), foe.anchor, "ler o plano não move ninguém");
        foreach (var c in l[0].Route) Assert.IsTrue(_grid.IsCellDrawn(c));
    }

    [Test]
    public void Next_StartsWhereTheWalkOfThisTickEnds()
    {
        var me = Put("eu", V(10, 20), Team.Player); var foe = Put("fera", V(30, 20), Team.Enemy); Assert.IsNull(GhostSteps.Next(foe, _units)); foe.queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = 1 }); foe.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(20, 20), Duration = 1 });
        foe.pendingMoveThisTick = true; foe.pendingMoveDest = V(26, 20); var s = GhostSteps.Next(foe, _units); Assert.AreEqual(ActionType.Move, s.Type); Assert.AreEqual(V(26, 20), s.At); Assert.AreEqual(V(20, 20), s.Pos); Assert.AreEqual(1, s.Tick0); foe.pendingMoveThisTick = false; Assert.AreEqual(2, foe.queue.Count);
    }

    private static DraftBlock Magic(string id, int ticks, Unit t, Vector2Int at, int boosts = 0) => new DraftBlock { Type = ActionType.Spell, Ticks = ticks, SpellId = id, Boosts = boosts, TargetUnitId = t != null ? UnitRegistry.GetId(t) : 0, TargetTile = at, HasTargetTile = t == null, Dest = at };
    private static bool Over(List<Vector2Int> cells, Vector2Int a) => cells != null && cells.Exists(c => c.x >= a.x && c.x < a.x + 4 && c.y >= a.y && c.y < a.y + 4);

    [Test]
    public void Steps_SayWhatTheRuleDoes_NotMore()
    {
        var me = Put("eu", V(10, 20), Team.Player); var foe = Put("fera", V(30, 20), Team.Enemy);
        var l = GhostSteps.From(Plan(foe, Hit(me)), foe, _units); Assert.IsNull(l[0].Cells, "alvo fora do alcance: o golpe não sai, então não há casas"); Assert.AreEqual(me, l[0].Target, "mas o fio continua"); Assert.AreEqual(2, l[0].Lands, "a ação em que o golpe cai"); Assert.AreEqual("1-2", l[0].When);
        l = GhostSteps.From(Plan(foe, Walk(V(40, 20), 10), Magic("Balm", 1, foe, foe.anchor)), foe, _units); Assert.IsTrue(Over(l[1].Cells, V(40, 20)), "a cura em si mesmo vai junto"); Assert.IsFalse(Over(l[1].Cells, V(30, 20)));
        var wide = Hit(me); l = GhostSteps.From(Plan(foe, Walk(V(14, 20), 16), wide), foe, _units); var flat = l[1].Cells; wide.Vertical = true; l = GhostSteps.From(Plan(foe, Walk(V(14, 20), 16), wide), foe, _units); CollectionAssert.AreNotEquivalent(flat, l[1].Cells, "golpe girado (R)");
        l = GhostSteps.From(Plan(foe, new DraftBlock { Type = ActionType.Spell, Ticks = 2, SpellId = "Rampart", HasTargetTile = true, TargetTile = V(22, 20), WallAct = (int)WallAct.Pillars, Pieces = new List<Vector2Int> { V(22, 20) } }), foe, _units); Assert.IsNotNull(l[0].Cells); Assert.Contains(V(22, 20), l[0].Cells, "a Muralha aparece no chão"); Assert.AreEqual(0, SpellResolver.WallBlocks.Count, "e não sobe de verdade");
    }

    [Test]
    public void DraftWire_CarriesTheTurnedSwing_AndTheKeyIgnoresTheConfidence()
    {
        var me = Put("eu", V(10, 20), Team.Player); var foe = Put("fera", V(16, 20), Team.Enemy); var b = Hit(me); b.Vertical = true; var d = Plan(foe, b); var back = DraftWire.ToDraft(JsonUtility.FromJson<DraftWire>(JsonUtility.ToJson(DraftWire.FromDraft(d))), 1); Assert.IsTrue(back.Blocks[0].Vertical); Assert.AreEqual(GhostSteps.Key(d), GhostSteps.Key(back));
        var sure = d.Clone(); sure.ConfidencePct = 12; sure.Source = DraftSource.AiThinking; Assert.AreEqual(GhostSteps.Key(d), GhostSteps.Key(sure), "só a dúvida mudou"); b.Vertical = false; Assert.AreNotEqual(GhostSteps.Key(d), GhostSteps.Key(Plan(foe, b)));
    }

    [Test]
    public void Next_AimsWhereTheTargetWillBe_AndTheDashStopsBeforeWhoIsInTheWay()
    {
        var me = Put("eu", V(10, 20), Team.Player); var foe = Put("fera", V(16, 20), Team.Enemy); foe.queue.Add(new QueuedAction { Type = ActionType.Attack, Attack = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = me }, Duration = 1 }); me.pendingMoveThisTick = true; me.pendingMoveDest = V(12, 20);
        Assert.IsTrue(Over(GhostSteps.Next(foe, _units).Cells, V(12, 20))); me.pendingMoveDest = V(2, 20); Assert.IsNull(GhostSteps.Next(foe, _units).Cells, "ele vai sair do alcance"); me.pendingMoveThisTick = false;
        foe.queue.Clear(); foe.queue.Add(new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "Leap", TargetTile = V(8, 20), PlanEnd = V(8, 20) }, Duration = 1 }); var s = GhostSteps.Next(foe, _units); Assert.GreaterOrEqual(s.Pos.x, 14, "para antes do corpo no caminho"); Assert.IsTrue(s.Moves);
    }

    /// <summary>Partida do Marcus (2026-12-27): a fera começou o Escudo mágico no fim de um round e terminou no seguinte. Ocupada, ela não planeja: é a fila que diz o que ela faz.</summary>
    [Test]
    public void Queue_LeftFromTheLastRound_IsReadWholeAndInOrder()
    {
        var me = Put("eu", V(10, 20), Team.Player); var foe = Put("fera", V(30, 20), Team.Enemy); foe.queue.Add(new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "MagicShield", TargetTile = foe.anchor }, Duration = 2, Elapsed = 1 });
        var l = GhostSteps.FromQueue(foe, _units); Assert.AreEqual(1, l.Count); Assert.AreEqual("Escudo mágico", l[0].Name); Assert.AreEqual((0, 1, 1), (l[0].Tick0, l[0].Ticks, l[0].Lands), "falta uma ação"); Assert.AreEqual(foe.anchor, l[0].Pos);
        foe.queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = 1 }); foe.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(16, 20), Duration = 1 }); foe.queue.Add(new QueuedAction { Type = ActionType.Attack, Attack = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = me }, Duration = 2 });
        l = GhostSteps.FromQueue(foe, _units); Assert.AreEqual(4, l.Count); Assert.AreEqual(V(16, 20), l[3].At); Assert.AreEqual((3, 5), (l[3].Tick0, l[3].Lands)); Assert.IsTrue(Over(l[3].Cells, me.anchor)); Assert.AreEqual(4, foe.queue.Count, "ler não gasta a fila"); int key = GhostSteps.QueueKey(foe); foe.queue[0].Elapsed = 0; Assert.AreNotEqual(key, GhostSteps.QueueKey(foe)); Assert.IsEmpty(GhostSteps.FromQueue(me, _units));
    }

    [Test]
    public void Ghosts_StandWhereItActs_AndLeaveTheRulesAlone()
    {
        var me = Put("eu", V(10, 20), Team.Player); var foe = Put("fera", V(30, 20), Team.Enemy); foreach (var u in _units) if (u.Model3D == null) Assert.Ignore("sem modelo 3D nesta máquina"); BattleRng.Seed(31); int dice = BattleRng.Next(0, 1000000); BattleRng.Seed(31); var before = SimState.Capture(_units, _grid, 1, 1).ContentHash(); var g = PlanGhosts.I; g.Viewer = me;
        g.Show(foe, Plan(foe, Walk(V(22, 20), 8), Walk(V(14, 20), 8), Hit(me)), _units); Assert.AreEqual(1, g.Plans); Assert.AreEqual(1, g.Standing, "um parado, onde ele bate"); for (int i = 0; i < 60; i++) g.Step(0.1f, null); g.Show(foe, Plan(foe, Hit(me)), _units); Assert.AreEqual(0, g.Standing, "age sem sair do lugar: o corpo de verdade já está lá"); g.Focus(foe); g.Step(0.1f, null);
        g.Hide(foe); for (int i = 0; i < 20; i++) g.Step(0.1f, null); Assert.AreEqual(0, g.Plans); Assert.AreEqual(dice, BattleRng.Next(0, 1000000), "desenho não sorteia"); Assert.AreEqual(before, SimState.Capture(_units, _grid, 1, 1).ContentHash()); Assert.IsNull(GameObject.Find("FantasmaDoPlano")); Assert.IsNull(GameObject.Find("FantasmaParado"));
    }
}
