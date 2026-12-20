// FarBeastTests.cs — fera a dezenas de células do herói, em terreno com parede (2026-12-20).
// Reproduz o que o Editor.log mostrou: feras paradas na zona de nascimento gastando o round em Dash que falha, porque a IA
// achava que o Dash atravessava parede. Agora o plano da fera e o round simulado têm de acabar no MESMO lugar, e quem
// está longe tem de andar na direção do inimigo POR ROTA (dando a volta na parede), não em linha reta contra ela.

using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class FarBeastTests
{
    private GameTuning _t;
    private GridManager _grid;
    private readonly List<Unit> _made = new List<Unit>();

    [SetUp]
    public void SetUp()
    {
        _t = TestKit.LoadTuning();
        UnitRegistry.Clear();
        SpellField.Current = null;
        RuntimeMultiplayerSession.IsMultiplayer = false;
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var u in _made) if (u != null) Object.DestroyImmediate(u.gameObject);
        _made.Clear();
        UnitRegistry.Clear();
        SpellField.Current = null;
        BattleRng.Reset();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        _grid = null;
        var rig = GameObject.Find("GridRig");
        if (rig != null) Object.DestroyImmediate(rig);
    }

    private GridManager BuildGrid(MapData map)
    {
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = map.width; _grid.height = map.height;
        _grid.Build();
        return _grid;
    }

    private Unit Human(string name, Vector2Int at, uint id)
    {
        var u = TestKit.Unit(name, at, 3);
        u.team = Team.Player;
        u.currentHP = u.stats.MaxHP; u.currentStamina = u.stats.MaxStamina; u.currentMana = u.stats.MaxMana;
        UnitRegistry.Register(id, u);
        _made.Add(u);
        return u;
    }

    private Unit Beast(string name, Vector2Int at, uint id, BeastRole role, int tier, params string[] grimoire)
    {
        var u = TestKit.Unit(name, at, 3);
        u.team = Team.Enemy;
        u.ownerId = BeastAI.OwnerId;
        u.aiTier = tier;
        u.aiRole = (int)role;
        u.grimoire = new List<string>(grimoire);
        if (role == BeastRole.Caster || role == BeastRole.Support) { u.stats.INT = 7; u.stats.WIS = 8; }
        else { u.stats.STR = 7; u.stats.VIT = 6; }
        u.currentHP = u.stats.MaxHP; u.currentStamina = u.stats.MaxStamina; u.currentMana = u.stats.MaxMana;
        UnitRegistry.Register(id, u);
        _made.Add(u);
        return u;
    }

    private AiConfig Cfg(int tier, int budget)
    {
        var c = AiConfig.From(_t, tier, false);
        c.NodeBudget = budget;
        return c;
    }

    private static SimPlan PlanFor(IReadOnlyList<SimPlan> res, uint id)
    {
        foreach (var p in res) if (p.UnitId == id) return p;
        return null;
    }

    private static string Describe(SimState s, SimPlan p, int idx, Vector2Int endSim)
    {
        var sb = new StringBuilder();
        sb.Append($"@{s.Units[idx].Anchor}: ");
        for (int i = 0; i < p.Count; i++)
        {
            var a = p.Actions[i];
            switch (a.Type)
            {
                case ActionType.Move: sb.Append($"Mov→{a.Dest} "); break;
                case ActionType.Spell: sb.Append($"{a.SpellId}→{a.TargetTile} "); break;
                case ActionType.Attack: sb.Append("Atq "); break;
                case ActionType.Wait: sb.Append("Esp "); break;
                default: sb.Append(a.Type + " "); break;
            }
        }
        sb.Append($"=> fim simulado {endSim}");
        return sb.ToString();
    }

    private static Vector2Int SimEnd(SimState s, SimPlan[] plans, int idx)
    {
        var o = new SimOutcome();
        SimExecutor.RunRound(s, plans, OpponentPolicySet.Default(s), o);
        return o.EndAnchor[idx];
    }

    private static int GapTo(SimState s, int idx, Vector2Int at, int other) =>
        SimRules.Gap(at, s.Units[idx].Fp, s.Units[other].Anchor, s.Units[other].Fp);

    // ------------------------------------------------------------------ plano limpo, 46 células

    [Test]
    public void Flat_FarBrute_Approaches()
    {
        Beast("B1", new Vector2Int(60, 5), 1, BeastRole.Brute, 3, "StoneSkin", "Leap", "Fury");
        Human("H1", new Vector2Int(14, 5), 2);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        var ai = new AiDirector(s, Cfg(3, 400)); ai.RunSync();
        var p = PlanFor(ai.Result, 1);
        var plans = new[] { p };
        var end = SimEnd(s, plans, 0);
        Debug.Log("[FarBeast] flat: " + Describe(s, p, 0, end));
        Assert.Less(GapTo(s, 0, end, 1), GapTo(s, 0, s.Units[0].Anchor, 1), "a fera se aproximou do herói. " + Describe(s, p, 0, end));
    }

    // ------------------------------------------------------------------ parede colada na fera

    /// <summary>Plano na altura 3; crista (13) em x 56..58, y 0..39: a fera em (61,25) tem a parede na cara e a abertura só em y ≥ 40.</summary>
    private static MapData WallMap()
    {
        var map = MapData.CreateEmpty(80, 64);
        for (int x = 0; x < 80; x++)
            for (int y = 0; y < 64; y++)
                map.heights[map.Flat(x, y)] = (x >= 56 && x <= 58 && y < 40) ? 13 : 3;
        return map;
    }

    /// <summary>O herói parado: o simulador não o faz correr até a fera, então o fim simulado é só o que o plano da fera manda.</summary>
    private static OpponentPolicySet HeroHolds(SimState s)
    {
        var p = OpponentPolicySet.Default(s);
        for (int i = 0; i < s.Count; i++) p.ByIndex[i] = OpponentArchetype.Holder;
        return p;
    }

    private static Vector2Int SimEndHolding(SimState s, SimPlan[] plans, int idx)
    {
        var o = new SimOutcome();
        SimExecutor.RunRound(s, plans, HeroHolds(s), o);
        return o.EndAnchor[idx];
    }

    private static int RouteTo(SimState s, int idx, Vector2Int at, int other) =>
        s.Shared.Terrain.GoalDist(at, s.Units[other].Anchor, s.Units[other].Fp, s.Units[idx].Fp);

    [Test]
    public void WallPocket_BeastGoesAroundTheWall_NotIntoIt()
    {
        BuildGrid(WallMap());
        Beast("B1", new Vector2Int(61, 25), 1, BeastRole.Brute, 3, "StoneSkin", "Leap", "Fury");
        Human("H1", new Vector2Int(14, 25), 2);
        var s = SimState.Capture(new List<Unit>(_made), _grid, 1, 6);
        var ai = new AiDirector(s, Cfg(3, 400)); ai.RunSync();
        var p = PlanFor(ai.Result, 1);
        var end = SimEndHolding(s, new[] { p }, 0);
        int before = RouteTo(s, 0, s.Units[0].Anchor, 1), after = RouteTo(s, 0, end, 1);
        Debug.Log("[FarBeast] parede: " + Describe(s, p, 0, end) + $" | rota {before}→{after}");
        Assert.AreNotEqual(s.Units[0].Anchor, end, "a fera saiu do lugar. " + Describe(s, p, 0, end));
        Assert.Less(after, before - 4, $"a fera encurtou a ROTA até o herói (andar rente à parede não encurta). {Describe(s, p, 0, end)}");
    }

    [Test]
    public void WallPocket_NoDashThatStaysPut()
    {
        BuildGrid(WallMap());
        Beast("B1", new Vector2Int(61, 25), 1, BeastRole.Brute, 3, "StoneSkin", "Leap", "Fury");
        Human("H1", new Vector2Int(14, 25), 2);
        var s = SimState.Capture(new List<Unit>(_made), _grid, 1, 6);
        var ai = new AiDirector(s, Cfg(3, 400)); ai.RunSync();
        var p = PlanFor(ai.Result, 1);
        var at = s.Units[0].Anchor;
        for (int i = 0; i < p.Count; i++)
        {
            var a = p.Actions[i];
            if (a.Type == ActionType.Move) at = a.Dest;
            if (a.Type == ActionType.Spell && a.Def != null && a.Def.effect == SpellEffect.Leap)
            {
                Assert.AreNotEqual(at, a.Dest, $"Dash que não sai do lugar na ação {i}: " + Describe(s, p, 0, at));
                at = a.Dest;
            }
        }
    }

    // ------------------------------------------------------------------ floresta de verdade, várias sementes

    private static Vector2Int PlanProjection(SimState s, SimPlan p, int idx)
    {
        var at = s.Units[idx].Anchor;
        for (int i = 0; i < p.Count; i++)
        {
            var a = p.Actions[i];
            if (a.Type == ActionType.Move) at = a.Dest;
            else if (a.Type == ActionType.Spell && a.Def != null && (a.Def.effect == SpellEffect.Leap || a.Def.effect == SpellEffect.Teleport)) at = a.Dest;
        }
        return at;
    }

    private Vector2Int NearestValid(Vector2Int want, int fp)
    {
        for (int r = 0; r < 12; r++)
            for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                    var c = want + new Vector2Int(dx, dy);
                    if (_grid.IsAnchorInBounds(c, fp)) return c;
                }
        return want;
    }

    /// <summary>
    /// Fera a leste e herói a oeste, os dois onde o corpo 3×3 cabe E existe rota entre eles (a do jogo, GridManager.GetRoute):
    /// o gerador abre caminho para células soltas, mas um corpo largo ainda pode nascer num bolsão fechado por árvores, e
    /// aí a "fera parada" não é falha da IA.
    /// </summary>
    private void PickReachablePair(int seed, out Vector2Int bpos, out Vector2Int hpos)
    {
        var rng = new System.Random(seed);
        for (int attempt = 0; attempt < 80; attempt++)
        {
            bpos = NearestValid(new Vector2Int(84 + rng.Next(0, 12), 20 + rng.Next(0, 45)), 3);
            hpos = NearestValid(new Vector2Int(36 + rng.Next(0, 10), 30 + rng.Next(0, 30)), 3);
            if (_grid.GetRoute(bpos, hpos, 3, 0) != null) return;
        }
        Assert.Fail($"semente {seed}: nenhuma dupla alcançável em 80 tentativas");
        bpos = hpos = default;
    }

    private void ResetWorld()
    {
        foreach (var u in _made) if (u != null) Object.DestroyImmediate(u.gameObject);
        _made.Clear(); UnitRegistry.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        _grid = null;
        var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    private struct ForestRun
    {
        public SimState S; public SimPlan Plan; public Vector2Int Start, End, Proj;
        public int RouteBefore, RouteAfter, GapBefore, GapAfter, Leaps;
        public string Text;
    }

    private ForestRun RunForest(int seed, BeastRole role, int budget, params string[] grimoire)
    {
        ResetWorld();
        var map = ForestGenerator.Generate(seed * 7919, 100, 90);
        BuildGrid(map);
        PickReachablePair(seed, out var bpos, out var hpos);
        Beast("B1", bpos, 1, role, 3, grimoire.Length > 0 ? grimoire : new[] { "StoneSkin", "Leap", "Fury" });
        Human("H1", hpos, 2);
        var s = SimState.Capture(new List<Unit>(_made), _grid, 1, 6);
        var ai = new AiDirector(s, Cfg(3, budget)); ai.RunSync();
        var p = PlanFor(ai.Result, 1);
        Assert.Less(RouteTo(s, 0, bpos, 1), SimTerrain.Unreachable, $"semente {seed}: o jogo tem rota e o campo de distância da IA não ({bpos}→{hpos})");
        var r = new ForestRun { S = s, Plan = p, Start = bpos };
        r.End = SimEndHolding(s, new[] { p }, 0);
        r.Proj = PlanProjection(s, p, 0);
        r.RouteBefore = RouteTo(s, 0, bpos, 1); r.RouteAfter = RouteTo(s, 0, r.End, 1);
        r.GapBefore = GapTo(s, 0, bpos, 1); r.GapAfter = GapTo(s, 0, r.End, 1);
        for (int i = 0; i < p.Count; i++)
            if (p.Actions[i].Type == ActionType.Spell && p.Actions[i].Def != null && p.Actions[i].Def.effect == SpellEffect.Leap) r.Leaps++;
        r.Text = $"seed {seed}: {Describe(s, p, 0, r.End)} | projeção {r.Proj} | herói {hpos} | rota {r.RouteBefore}→{r.RouteAfter} gap {r.GapBefore}→{r.GapAfter}";
        return r;
    }

    // ------------------------------------------------------------------ dois Moves seguidos (2026-12-20)

    /// <summary>
    /// Achado olhando por que a conjuradora planejava duas andadas e não saía do lugar: com dois Moves seguidos, o primeiro andava para o destino do SEGUNDO
    /// (a regra "empurrado neste mesmo tick" lia o próximo Move da fila). Quando esse destino passava do alcance de uma andada, a
    /// fera não saía do lugar o round inteiro, por mais que o plano dissesse "andar 12 + andar 12".
    /// </summary>
    [Test]
    public void TwoMovesInARow_EachWalksToItsOwnDestination()
    {
        Beast("B1", new Vector2Int(60, 5), 1, BeastRole.Brute, 3, "StoneSkin");
        Human("H1", new Vector2Int(2, 5), 2);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        var plan = new SimPlan().Begin(s, 0, s.Units[0].Posture);
        var a = new Vector2Int(48, 5); var b = new Vector2Int(36, 5);   // 12 + 12: o segundo está a 24 do começo, além de uma andada
        Assert.IsTrue(plan.CanAddMove(a), "o primeiro Move cabe");
        plan.AddMove(a);
        Assert.IsTrue(plan.CanAddMove(b), "o segundo Move cabe a partir do primeiro");
        plan.AddMove(b);

        var w = s.Clone(SimExecutor.Pool);
        var run = SimExecutor.Start(w, new[] { plan }, HeroHolds(w));
        var seen = new List<Vector2Int>();
        int guard = 0;
        while (guard++ < 200)
        {
            bool more = run.Step();
            var at = w.Units[0].Anchor;
            if (seen.Count == 0 || seen[seen.Count - 1] != at) seen.Add(at);
            if (!more) break;
        }
        Assert.AreEqual(new Vector2Int(36, 5), w.Units[0].Anchor, "fim do round: no destino do segundo Move. Passou por: " + string.Join(" → ", seen));
        CollectionAssert.Contains(seen, new Vector2Int(48, 5), "parou no destino do primeiro Move antes de seguir. Passou por: " + string.Join(" → ", seen));
    }

    [Test]
    public void TwoMovesInARow_InTheForest_BothHappen()
    {
        int checkedSeeds = 0;
        for (int seed = 1; seed <= 12; seed++)
        {
            ResetWorld();
            BuildGrid(ForestGenerator.Generate(seed * 7919, 100, 90));
            PickReachablePair(seed, out var bpos, out var hpos);
            Beast("B1", bpos, 1, BeastRole.Brute, 3, "StoneSkin");
            Human("H1", hpos, 2);
            var s = SimState.Capture(new List<Unit>(_made), _grid, 1, 6);
            var route = s.Shared.Terrain.Route(bpos, hpos, 3, 0, s.Field);
            if (route == null || route.Length < 30) continue;
            var plan = new SimPlan().Begin(s, 0, s.Units[0].Posture);
            var a = route[11]; var b = route[Mathf.Min(route.Length - 1, 23)];   // 12 passos e mais 12 pela rota
            if (!plan.CanAddMove(a)) continue;
            plan.AddMove(a);
            if (!plan.CanAddMove(b)) continue;
            plan.AddMove(b);
            var end = SimEndHolding(s, new[] { plan }, 0);
            Assert.AreEqual(plan.ProjAnchor, end, $"semente {seed}: dois Moves seguidos têm de terminar onde o plano projetou. {Describe(s, plan, 0, end)}");
            checkedSeeds++;
        }
        Assert.GreaterOrEqual(checkedSeeds, 6, "sementes com rota longa o bastante para o teste");
    }

    // ------------------------------------------------------------------ empurrão no meio do tick

    [Test]
    public void Push_ShiftsThisTicksMove_AndTheQueuedOnesFollowIt()
    {
        var u = Human("U", new Vector2Int(10, 10), 1);
        u.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = new Vector2Int(30, 10), Duration = 1 });
        u.pendingMoveThisTick = true;
        u.pendingMoveDest = new Vector2Int(20, 10);
        var before = u.anchor;
        u.anchor = before + new Vector2Int(0, 3);   // empurrado 3 células para cima
        SpellResolver.ShiftQueuedMoves(u, before, null);
        Assert.AreEqual(new Vector2Int(20, 13), u.pendingMoveDest, "a andada deste tick anda o mesmo deslocamento");
        Assert.AreEqual(new Vector2Int(30, 13), u.queue[0].Dest, "e a da fila também");
    }

    [Test]
    public void Push_WithNoMoveThisTick_LeavesThePendingDestAlone()
    {
        var u = Human("U", new Vector2Int(10, 10), 1);
        u.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = new Vector2Int(30, 10), Duration = 1 });
        u.pendingMoveThisTick = false;
        u.pendingMoveDest = new Vector2Int(99, 99);   // sobra de um tick antigo: não pode ser usada
        var before = u.anchor;
        u.anchor = before + new Vector2Int(0, 3);
        SpellResolver.ShiftQueuedMoves(u, before, null);
        Assert.AreEqual(new Vector2Int(99, 99), u.pendingMoveDest, "sem andada neste tick, o destino pendente não muda");
        Assert.AreEqual(new Vector2Int(30, 13), u.queue[0].Dest, "a fila segue a partir do lugar novo");
    }

    [Test]
    public void Forest_PlanAndSimulationEndInTheSamePlace()
    {
        // O herói parado: nada move a fera além do próprio plano. Se o plano diz que pousa/anda até X, o round simulado tem de acabar em X
        // (antes, em 16 de 30 florestas o plano contava com um Dash que a parede/degrau cortava).
        var bad = new StringBuilder();
        int n = 0, leaps = 0;
        for (int seed = 1; seed <= 30; seed++)
        {
            var r = RunForest(seed, BeastRole.Brute, 400);
            n++; leaps += r.Leaps;
            if (r.Proj != r.End) bad.AppendLine(r.Text);
        }
        Assert.IsTrue(bad.Length == 0, $"plano e round divergem em alguma semente (de {n}, {leaps} Dashes no total):\n{bad}");
    }

    [Test]
    public void Forest_FarBeasts_WalkTowardTheEnemyByRoute()
    {
        var sb = new StringBuilder(); var fail = new StringBuilder();
        int n = 0, closer = 0, idle = 0;
        for (int seed = 1; seed <= 30; seed++)
        {
            var r = RunForest(seed, BeastRole.Brute, 400);
            n++;
            sb.AppendLine(r.Text);
            if (r.End == r.Start) idle++;
            if (r.RouteAfter < r.RouteBefore) closer++; else fail.AppendLine(r.Text);
        }
        Debug.Log($"[FarBeast] floresta (herói parado): n={n} parada={idle} maisPertoPorRota={closer}\n{sb}");
        Assert.AreEqual(0, idle, "nenhuma fera ficou parada na zona de nascimento:\n" + fail);
        Assert.GreaterOrEqual(closer, n - 2, "quase todas encurtam a rota até o herói:\n" + fail);
    }

    [Test]
    public void Forest_FarCaster_AlsoClosesInByRoute()
    {
        int n = 0, closer = 0; var fail = new StringBuilder();
        for (int seed = 1; seed <= 12; seed++)
        {
            var r = RunForest(seed, BeastRole.Caster, 1500, "Ember", "StoneSkin");
            n++;
            if (r.RouteAfter < r.RouteBefore) closer++; else fail.AppendLine(r.Text);
        }
        Assert.GreaterOrEqual(closer, n - 1, $"a conjuradora também se aproxima (alvo: entrar no alcance da magia):\n{fail}");
    }
}
