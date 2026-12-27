// AiDashTests.cs — a IA confere o Dash na hora de usar e contorna quem parou no caminho dela (2026-12-25).
// Marcus: "A IA ta meio bugada, tentou usar algumas magias de dash muito erradas". Casos tirados da partida dele.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using Object = UnityEngine.Object;

public class AiDashTests
{
    private readonly List<Unit> _made = new List<Unit>(); private GridManager _grid;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning(); UnitRegistry.Clear(); SpellField.Current = null; RuntimeMultiplayerSession.IsMultiplayer = false;
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var u in _made) if (u != null) Object.DestroyImmediate(u.gameObject);
        _made.Clear(); UnitRegistry.Clear(); SpellField.Current = null; BattleRng.Reset();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);

    private Unit Make(string name, Vector2Int at, uint id, bool beast, int fp = 4, int range = 7, BeastRole role = BeastRole.Brute)
    {
        var u = TestKit.Unit(name, at, fp); u.team = beast ? Team.Enemy : Team.Player;
        if (beast) { u.ownerId = BeastAI.OwnerId; u.aiTier = 2; u.aiRole = (int)role; u.grimoire = new List<string> { "Leap" }; }
        u.stats.AttackRange = range; u.stats.WeaponReach = range; u.stats.AttackTicks = 1; u.currentMana = Mathf.Min(3, u.stats.MaxMana);
        UnitRegistry.Register(id, u); _made.Add(u);
        return u;
    }

    private void Map(MapData map)
    {
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = map.width; _grid.height = map.height; _grid.Build();
        foreach (var u in _made) typeof(Unit).GetField("_grid", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(u, _grid);
    }

    // ------------------------------------------------------------------ a decisão sozinha

    private sealed class World : IDashWorld
    {
        public List<(Vector2Int at, int fp)> Bodies = new List<(Vector2Int, int)>();
        public Func<Vector2Int, bool> Free = a => true;
        public int MaxStepClimb => 2;
        public int BodyAt(Vector2Int a, int fp) => Bodies.FindIndex(b => SimRules.Overlap(b.at, b.fp, a, fp));
        public bool CellFree(Vector2Int a, int fp) => Free(a);
        public int AvgHeight(Vector2Int a, int fp) => 0;
    }

    /// <summary>Um inimigo 4×4 (corpo 0) e, se houver, aliadas (corpos seguintes).</summary>
    private static DashUse Ask(Vector2Int from, Vector2Int aim, Vector2Int foe, out Vector2Int cell, Action<World> with = null, bool covered = false, int reach = 18,
                               bool frail = false, bool low = false, bool impact = false, bool strikes = true)
    {
        var w = new World(); w.Bodies.Add((foe, 4)); with?.Invoke(w);
        var q = new AiDash.Ask { From = from, Aim = aim, Fp = 4, Reach = reach, Range = 7, Step = 12, Frail = frail, Low = low, Impact = impact, Strikes = strikes };
        return AiDash.Decide(q, w, new List<(Vector2Int, int)> { (foe, 4) }, i => i == 0, i => covered, (a, i) => Mathf.Max(0, SimRules.Gap(a, 4, foe, 4) - 1), out cell, out _);
    }

    [Test]
    public void FoeAlreadyInReach_IsStruck_NotDashedAt()
    {
        // Rodada 2 da partida: o herói estava a 3 células, no alcance da garra, e a fera deu o Dash mesmo assim.
        Assert.AreEqual(DashUse.Strike, Ask(V(20, 20), V(8, 20), V(14, 20), out _));
        Assert.AreEqual(DashUse.Skip, Ask(V(20, 20), V(8, 20), V(14, 20), out _, strikes: false), "arma lenta: o golpe planejado depois entra agora");
        Assert.AreEqual(DashUse.Aim, Ask(V(20, 20), V(30, 30), V(11, 20), out var c, covered: true), "no alcance, mas atrás de uma árvore: cola nele");
        Assert.AreEqual(1, SimRules.Gap(c, 4, V(11, 20), 4));
    }

    [Test]
    public void ImpactThatHits_IsKept()
    {
        Assert.AreEqual(DashUse.Keep, Ask(V(20, 20), V(14, 20), V(14, 20), out _, impact: true), "o Impacto causa dano no contato");
        Assert.AreEqual(DashUse.Strike, Ask(V(20, 20), V(14, 20), V(14, 20), out _), "sem Impacto, golpear vale mais");
    }

    [Test]
    public void StaleAim_IsMovedToTheFoe_ByTheShortestWay()
    {
        // Rodada 1: o herói já estava longe e a fera pulou para o lado do lugar antigo.
        Assert.AreEqual(DashUse.Aim, Ask(V(30, 20), V(30, 36), V(14, 24), out var c));
        Assert.AreEqual(1, SimRules.Gap(c, 4, V(14, 24), 4), "cola no inimigo");
        Assert.AreEqual(V(18, 20), c, "a mais perto de quem pula, sem passar do alvo");
        Assert.AreEqual(DashUse.Keep, Ask(V(30, 20), V(18, 22), V(14, 24), out c), "mira ainda boa: fica como o plano");
        Assert.AreEqual(V(18, 22), c);
    }

    [Test]
    public void BlockedByAnAlly_WalksInstead_AndPaysNothing()
    {
        // Rodada 6: 0 célula, "parou: Body" na aliada, e a Mana foi embora.
        void Wall(World w) { for (int y = 0; y <= 60; y += 4) w.Bodies.Add((V(24, y), 4)); }
        Assert.AreEqual(DashUse.Walk, Ask(V(28, 20), V(10, 20), V(8, 20), out _, Wall));
    }

    [Test]
    public void LongApproach_IsKept()
    {
        Assert.AreEqual(DashUse.Keep, Ask(V(60, 20), V(42, 20), V(10, 20), out _), "encurta 18 células");
        Assert.AreEqual(DashUse.Aim, Ask(V(60, 20), V(60, 38), V(10, 20), out var c), "o plano não encurta; direto, sim");
        Assert.AreEqual(V(10, 20), c);
    }

    [Test]
    public void Escape_IsRespected()
    {
        Assert.AreEqual(DashUse.Keep, Ask(V(20, 20), V(36, 20), V(14, 20), out _, frail: true), "conjurador foge");
        Assert.AreEqual(DashUse.Keep, Ask(V(20, 20), V(36, 20), V(14, 20), out _, low: true), "HP baixo foge");
        Assert.AreEqual(DashUse.Strike, Ask(V(20, 20), V(19, 20), V(14, 20), out _, low: true), "HP baixo, mas o Dash chegava perto: não é fuga");
        Assert.AreEqual(DashUse.Skip, Ask(V(20, 20), V(36, 20), V(14, 20), out _, w => w.Free = a => a == V(20, 20), frail: true), "sem para onde fugir: não paga");
        Assert.AreEqual(DashUse.Skip, Ask(V(30, 20), V(48, 20), V(18, 20), out _, w => w.Bodies.Add((V(34, 20), 5)), low: true), "uma aliada fechou a fuga: não vira investida");
    }

    [Test]
    public void SlowStrike_OnlyWhenThereIsTime()
    {
        Assert.IsTrue(AiDash.StrikeFits(1, 1, true, 1), "golpe rápido sempre cabe");
        Assert.IsTrue(AiDash.StrikeFits(2, 1, false, 2)); Assert.IsFalse(AiDash.StrikeFits(2, 1, true, 4), "já vinha um golpe depois");
        Assert.IsFalse(AiDash.StrikeFits(3, 1, false, 2), "não cabe no round");
    }

    /// <summary>Garra (2 ações) no lugar do Dash (1): o que nem começaria no round sai da fila.</summary>
    [Test]
    public void SlowStrike_DropsWhatNoLongerFits()
    {
        int[] q = { 2, 1, 1, 1 };
        Assert.AreEqual(3, AiDash.KeepInRound(4, 4, i => q[i])); Assert.AreEqual(4, AiDash.KeepInRound(4, 5, i => q[i])); Assert.AreEqual(1, AiDash.KeepInRound(4, 1, i => q[i]), "o golpe sempre fica");
        int[] crosses = { 2, 1, 2 }; Assert.AreEqual(3, AiDash.KeepInRound(3, 4, i => crosses[i]), "a última começa no round e termina no seguinte: ela fica, e a fera não acaba parada");

        var beast = Make("Fera", V(20, 20), 1, true); Make("Heroi", V(14, 20), 2, false); beast.stats.AttackTicks = 2;
        QueuedAction Do(ActionType t, int ticks) => new QueuedAction { Type = t, Duration = ticks, Dest = V(20, 20) };
        var leap = new QueuedAction { Type = ActionType.Spell, Duration = 1, Spell = new PlannedSpell { SpellId = "Leap", TargetTile = V(8, 20) } };
        beast.queue.Clear(); beast.queue.AddRange(new[] { leap, Do(ActionType.Move, 1), Do(ActionType.Move, 1), Do(ActionType.Move, 1) });
        Assert.AreEqual(DashUse.Strike, AiDash.Apply(beast, _made, null, null, 4, out _));
        Assert.LessOrEqual(beast.queue.Sum(a => a.Remaining), 4, "a fila cabe no round");

        beast.queue.Clear(); beast.queue.AddRange(new[] { leap, Do(ActionType.Wait, 1), Do(ActionType.Attack, 2) });
        Assert.AreEqual(DashUse.Skip, AiDash.Apply(beast, _made, null, null, 4, out _), "já vinha um golpe mais adiante: só sai o Dash");
        Assert.AreEqual(2, beast.queue.Count);
    }

    // ------------------------------------------------------------------ jogo e simulador fazem igual

    private static SimPlan LeapPlan(SimState s, int self, Vector2Int to, int boosts = 0)
    {
        var p = new SimPlan().Begin(s, self, s.Units[self].Posture); p.AddSpell("Leap", boosts, -1, to); p.ComputeHash();
        return p;
    }

    private static SimRun RunOne(SimState s, int first, params SimPlan[] plans)
    {
        var opp = new OpponentPolicySet().Resize(s.Count); for (int i = 0; i < s.Count; i++) opp.ByIndex[i] = OpponentArchetype.Holder;
        var order = new List<int> { first }; for (int i = 0; i < s.Count; i++) if (i != first) order.Add(i);
        var run = new SimRun(); run.Begin(s, plans, opp, order.ToArray());
        return run;
    }

    /// <summary>Posições sorteadas com árvores e uma aliada: o que o jogo faz com a fila é o que o simulador da IA previu.</summary>
    [Test]
    public void GameAndSimulator_Agree()
    {
        var map = MapData.CreateEmpty(60, 60);
        foreach (var (x, y) in new[] { (14, 14), (30, 20), (22, 34), (42, 40), (12, 44) }) map.props.Add(new PropPlacement("GiantTree", x, y));
        var beast = Make("fera", V(5, 5), 1, true); var ally = Make("aliada", V(1, 1), 2, true, 5); var hero = Make("heroi", V(50, 50), 3, false);
        Map(map);
        var rng = new System.Random(7); var seen = new Dictionary<DashUse, int>();
        Vector2Int Spot(int fp, params Unit[] others)
        {
            while (true)
            {
                var a = V(rng.Next(0, 56), rng.Next(0, 56));
                if (_grid.IsAnchorInBounds(a, fp) && others.All(o => !GridManager.FootprintsOverlap(o.anchor, o.stats.Footprint, a, fp))) return a;
            }
        }
        for (int n = 0; n < 160; n++)
        {
            hero.anchor = Spot(4); beast.anchor = Spot(4, hero); ally.anchor = Spot(5, hero, beast);
            foreach (var u in _made) { u.plannedAnchor = u.anchor; u.currentMana = Mathf.Min(3, u.stats.MaxMana); u.queue.Clear(); }
            var aim = beast.anchor + V(rng.Next(-16, 17), rng.Next(-16, 17)); if (aim == beast.anchor) aim += Vector2Int.right;
            var s = SimState.Capture(new List<Unit>(_made), _grid, 1, n);
            var plan = LeapPlan(s, 0, aim); var run = RunOne(s, 0, plan, new SimPlan().Begin(s, 1, s.Units[1].Posture));
            run.Step();

            var dash = new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "Leap", TargetTile = aim }, Duration = TickRules.Duration(beast, ActionType.Spell, false, SpellCatalog.Get("Leap")) };
            beast.queue.Add(dash);
            var use = AiDash.Apply(beast, _made, _grid, null, 4, out var foe); seen[use] = seen.TryGetValue(use, out var k) ? k + 1 : 1;
            string what = $"caso {n}: {use} de {beast.anchor} mira {aim}, herói {hero.anchor}, aliada {ally.anchor}";
            int mana = beast.currentMana; var end = beast.anchor;
            if (use == DashUse.Keep || use == DashUse.Aim) { mana -= SpellCatalog.Get("Leap").ManaPart; end = DashRule.Trace(beast.anchor, beast.queue[0].Spell.TargetTile, 4, SpellResolver.Reach(beast, SpellCatalog.Get("Leap")), new GameDashWorld(beast, _made, _grid, null)).End; }
            else if (use == DashUse.Walk) end = beast.queue[0].Dest;
            else if (use == DashUse.Strike) { Assert.AreEqual(ActionType.Attack, beast.queue[0].Type, what); Assert.AreSame(hero, beast.queue[0].Attack.TargetUnit, what); }
            else Assert.AreEqual(0, beast.queue.Count, what);
            Assert.AreEqual(mana, s.Units[0].Mana, what); Assert.AreEqual(end, s.Units[0].Anchor, what);
            if (use == DashUse.Walk) Assert.IsTrue(_grid.IsAnchorInBounds(end, 4) && !_made.Any(o => o != beast && GridManager.FootprintsOverlap(o.anchor, o.stats.Footprint, end, 4)), what + ": anda para um lugar livre");
        }
        foreach (var u in new[] { DashUse.Keep, DashUse.Aim, DashUse.Strike, DashUse.Walk }) Assert.IsTrue(seen.ContainsKey(u), "o sorteio não passou por " + u);
    }

    [Test]
    public void FoeWalksIntoReach_BeforeTheDash_TakesAStrike()
    {
        var foe = Make("heroi", V(30, 40), 1, false); var me = Make("rival", V(30, 20), 2, true); foe.stats.AGI = 9; foe.currentStamina = 0;   // sem Stamina: não bloqueia nem esquiva
        var s = SimState.Capture(new List<Unit>(_made), null, 6, 0);
        var walk = new SimPlan().Begin(s, 0, s.Units[0].Posture); Assert.IsTrue(walk.CanAddMove(V(34, 29))); walk.AddMove(V(34, 29)); walk.ComputeHash();   // a 5 células dela
        var opp = new OpponentPolicySet().Resize(2); opp.ByIndex[0] = OpponentArchetype.Holder; opp.FixedPlans[0] = walk;
        var run = new SimRun(); run.Begin(s, new[] { LeapPlan(s, 1, V(30, 36)) }, opp, new[] { 0, 1 }); int mana = s.Units[1].Mana, hp = s.Units[0].Hp;
        run.RunToEnd();
        Assert.AreEqual(V(30, 20), s.Units[1].Anchor, "não saiu do lugar"); Assert.Less(s.Units[0].Hp, hp, "golpeou o herói que chegou");
        Assert.GreaterOrEqual(s.Units[1].Mana, mana, "e não gastou Mana");
    }

    [Test]
    public void SpellAfterAFailedOne_IsNotFree()
    {
        // Sem Mana para as duas: a segunda saía de graça porque só a frente da fila era conferida.
        var me = Make("fera", V(10, 10), 1, true); var foe = Make("heroi", V(20, 10), 2, false); me.grimoire = new List<string> { "Ember" }; me.currentMana = 0;
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 0); var u = s.Units[0];
        var run = RunOne(s, 0, new SimPlan().Begin(s, 0, u.Posture)); u.QClear();
        var d = SpellCatalog.Get("Ember"); Assert.Greater(d.ManaPart, 0);
        for (int k = 0; k < 2; k++) u.QAdd(new SimQueueItem { Type = ActionType.Spell, SpellId = "Ember", Def = d, TargetIdx = 1, TargetTile = foe.anchor, Duration = 1, PlanIndex = -1 });
        int hp = s.Units[1].Hp; run.Step();
        Assert.AreEqual(hp, s.Units[1].Hp, "nenhuma das duas acontece"); Assert.AreEqual(0, u.QCount);
    }

    // ------------------------------------------------------------------ andada barrada por aliada

    [Test]
    public void Closest_GoesPastTheAlly_InsteadOfStoppingAtHer()
    {
        var map = MapData.CreateEmpty(40, 40); var me = Make("rival", V(10, 18), 1, true); var ally = Make("grande", V(17, 16), 2, true, 5); Map(map);
        var goal = V(17, 18); var others = new List<(Unit u, Vector2Int a)> { (ally, ally.anchor) };   // o destino está debaixo da aliada
        bool Free(Vector2Int a) => WalkRoute.Fits(me, a, me.anchor, others);
        var way = WalkRoute.Closest(me.anchor, goal, V(12, 18), 12, 16, a => _grid.IsAnchorInBounds(a, 4), Free, _grid.CanStepBetween);
        Assert.IsNotNull(way); var end = way[way.Count - 1]; var prev = me.anchor;
        Assert.Less(ReachSearch.Chebyshev(end, goal), ReachSearch.Chebyshev(V(12, 18), goal), "mais perto do que encostar");
        Assert.LessOrEqual(ReachSearch.Chebyshev(me.anchor, end), 12, "dentro do alcance da andada"); Assert.LessOrEqual(way.Count, 16);
        foreach (var c in way) { Assert.IsTrue(Free(c), "não passa por dentro dela"); Assert.AreEqual(1, ReachSearch.Chebyshev(prev, c)); prev = c; }
        Assert.IsNull(WalkRoute.Closest(me.anchor, me.anchor, me.anchor, 12, 16, a => true, Free, (a, b) => true), "já está no melhor lugar");
    }

    [Test]
    public void BlockedWalk_OfHisMatch_ReachesTheOtherSide()
    {
        // Rodada 6 no mapa da partida: o Rival andou 1 célula, encostou na Fera Bruta Grande e golpeou o vazio a 24 células do herói.
        var foe = Make("heroi", V(3, 66), 1, false); var big = Make("grande", V(29, 53), 2, true, 5); var me = Make("rival", V(30, 49), 3, true);
        Map(BattlePlan.Generate(BattlePlan.PickLayer("QQCPPQ", 2), BattlePlan.LayerSeed("QQCPPQ", 2)));
        var s = SimState.Capture(new List<Unit>(_made), _grid, 6, 0); int step = Mathf.Max(1, s.Units[2].MoveStep(s.Field)); var to = V(20, 61);
        var walk = new SimPlan().Begin(s, 2, s.Units[2].Posture); if (!walk.CanAddMove(to)) Assert.Ignore($"passo {step}: o destino não cabe na andada desta ficha"); walk.AddMove(to); walk.ComputeHash();
        var stay = new SimPlan().Begin(s, 1, s.Units[1].Posture); stay.AddWait(4); stay.ComputeHash();
        var run = RunOne(s, 2, stay, walk); run.RunToEnd();
        Assert.LessOrEqual(ReachSearch.Chebyshev(s.Units[2].Anchor, to), 7, $"parou em {s.Units[2].Anchor}");
    }

    // ------------------------------------------------------------------ a busca

    private TeamPlanner Planner(out SimState s, Vector2Int beastAt, Vector2Int heroAt, int range, int fp = 3)
    {
        Make("B1", beastAt, 1, true, fp, range); Make("H1", heroAt, 2, false, fp, range);
        s = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        var cfg = AiConfig.From(TestKit.LoadTuning(), 2, false); var p = new TeamPlanner(s, cfg); p.SeedBaselines();
        return p;
    }

    private static List<Cand> Leaps(TeamPlanner tp, SimState s)
    {
        var c = new List<Cand>(); tp.Gen.Generate(new SimPlan().Begin(s, 0, Posture.Aggressive), 0, c, 128);
        return c.FindAll(x => x.Kind == CandKind.Spell && x.SpellId == "Leap");
    }

    [Test]
    public void Search_DoesNotOfferADash_AtAFoeInReach()
    {
        var tp = Planner(out var s, V(20, 20), V(14, 20), 7);
        Assert.IsEmpty(Leaps(tp, s), "a 4 células com alcance 7: golpear basta");
    }

    [Test]
    public void Search_LandsOnTheNearSide()
    {
        // Rodada 2: vindo da direita, a fera mirou do outro lado do herói e passou por ele.
        var tp = Planner(out var s, V(30, 20), V(10, 20), 1); var leaps = Leaps(tp, s);
        Assert.IsNotEmpty(leaps);
        foreach (var l in leaps) { Assert.Greater(l.Tile.x, 10, l.Tile.ToString()); Assert.LessOrEqual(30 - l.Tile.x, 17, l.Tile.ToString()); }
    }

    [Test]
    public void Plan_GetsNoPointsJustForDashing()
    {
        // Rodada 9: três golpes e um Dash no fim valiam 120 pontos a mais do que os três golpes.
        var tp = Planner(out var s, V(20, 20), V(14, 20), 7);
        SimPlan P(bool dash) { var p = new SimPlan().Begin(s, 0, Posture.Aggressive); p.AddAttack(AttackMode.Unit, 1, default, false, false, false); if (dash) p.AddSpell("Leap", 0, -1, V(17, 20)); p.ComputeHash(); return p; }
        Assert.AreEqual(tp.Eval.PlanStyle(P(false), 0), tp.Eval.PlanStyle(P(true), 0));
        var copy = P(true).CopyTo(new SimPlan()); Assert.AreEqual(P(true).StartAnchor, copy.StartAnchor, "a cópia parte do mesmo lugar");
    }
}
