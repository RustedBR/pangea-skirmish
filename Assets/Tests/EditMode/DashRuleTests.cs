// DashRuleTests.cs — a regra única do Dash (2026-12-20): DashRule.Trace sozinha, e o jogo, a prévia do planejamento e o
// simulador da IA dando o MESMO fim sobre um terreno de verdade (parede, rampa, Muralha, corpo).
// Antes cada um tinha a sua cópia do laço e a IA nem usava a regra: planejava pousar no ponto mirado atravessando parede.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using Object = UnityEngine.Object;

public class DashRuleTests
{
    // ------------------------------------------------------------------ a regra sozinha

    private sealed class FakeWorld : IDashWorld
    {
        public int Climb = 2;
        public Func<Vector2Int, int, int> Body = (a, fp) => -1;
        public Func<Vector2Int, int, bool> Free = (a, fp) => true;
        public Func<Vector2Int, int, int> H = (a, fp) => 0;
        public int MaxStepClimb => Climb;
        public int BodyAt(Vector2Int a, int fp) => Body(a, fp);
        public bool CellFree(Vector2Int a, int fp) => Free(a, fp);
        public int AvgHeight(Vector2Int a, int fp) => H(a, fp);
    }

    private static readonly Vector2Int Origin = new Vector2Int(0, 0);

    [Test]
    public void OpenField_ArrivesAtTheAim()
    {
        var t = DashRule.Trace(Origin, new Vector2Int(6, 0), 3, 8, new FakeWorld());
        Assert.AreEqual(new Vector2Int(6, 0), t.End);
        Assert.AreEqual(DashStop.Arrived, t.Stop);
        Assert.AreEqual(6, t.Steps);
        Assert.IsTrue(t.Moved);
    }

    [Test]
    public void AnyAngle_FollowsTheIntegerLine()
    {
        foreach (var aim in new[] { new Vector2Int(5, 3), new Vector2Int(-4, 7), new Vector2Int(7, -7), new Vector2Int(0, -6) })
        {
            var t = DashRule.Trace(Origin, aim, 3, 12, new FakeWorld());
            Assert.AreEqual(aim, t.End, aim.ToString());
            Assert.AreEqual(DashStop.Arrived, t.Stop, aim.ToString());
        }
    }

    [Test]
    public void BeyondReach_StopsAtTheLastCellInReach()
    {
        var t = DashRule.Trace(Origin, new Vector2Int(40, 0), 3, 8, new FakeWorld());
        Assert.AreEqual(DashStop.Reach, t.Stop);
        Assert.LessOrEqual(ReachSearch.Chebyshev(Origin, t.End), 8, "o fim está ao alcance");
        Assert.Greater(ReachSearch.Chebyshev(Origin, t.End + Vector2Int.right), 8, "a próxima célula já não está");
    }

    [Test]
    public void Cliff_StopsBeforeTheStep()
    {
        var w = new FakeWorld { H = (a, fp) => a.x >= 10 ? 10 : 3 };   // degrau de 7 > 2 em x = 10
        var t = DashRule.Trace(Origin, new Vector2Int(20, 0), 3, 30, w);
        Assert.AreEqual(new Vector2Int(9, 0), t.End, "para no pé da parede");
        Assert.AreEqual(DashStop.Step, t.Stop);
    }

    [Test]
    public void Ramp_OneLevelPerCell_IsClimbed()
    {
        var w = new FakeWorld { H = (a, fp) => Mathf.Clamp(a.x - 5, 0, 6) };   // sobe 1 por célula de x = 6 a 11
        var t = DashRule.Trace(Origin, new Vector2Int(14, 0), 3, 30, w);
        Assert.AreEqual(new Vector2Int(14, 0), t.End, "a rampa passa");
        Assert.AreEqual(DashStop.Arrived, t.Stop);
    }

    [Test]
    public void EachStepIsChecked_NotTheTotalClimb()
    {
        // 2 por célula é o limite (passa); 3 por célula para
        var ok = new FakeWorld { H = (a, fp) => a.x * 2 };
        Assert.AreEqual(DashStop.Arrived, DashRule.Trace(Origin, new Vector2Int(10, 0), 3, 30, ok).Stop, "degrau de 2 passa");
        var bad = new FakeWorld { H = (a, fp) => a.x * 3 };
        var t = DashRule.Trace(Origin, new Vector2Int(10, 0), 3, 30, bad);
        Assert.AreEqual(DashStop.Step, t.Stop, "degrau de 3 para");
        Assert.AreEqual(Origin, t.End, "nem o primeiro passo cabe");
        Assert.IsFalse(t.Moved);
    }

    [Test]
    public void Body_StopsBeforeIt_AndReportsWho()
    {
        var w = new FakeWorld { Body = (a, fp) => Mathf.Abs(a.x - 8) < 3 && Mathf.Abs(a.y) < 3 ? 7 : -1 };   // corpo 3×3 em (8,0)
        var t = DashRule.Trace(Origin, new Vector2Int(12, 0), 3, 30, w);
        Assert.AreEqual(DashStop.Body, t.Stop);
        Assert.AreEqual(7, t.Blocker);
        Assert.AreEqual(new Vector2Int(5, 0), t.End, "o corpo de quem dá o Dash para encostado no outro");
    }

    [Test]
    public void BlockedCell_StopsBeforeIt()
    {
        var w = new FakeWorld { Free = (a, fp) => !(a.x <= 7 && 7 < a.x + fp) };   // coluna 7 fechada (Muralha, prop)
        var t = DashRule.Trace(Origin, new Vector2Int(12, 0), 3, 30, w);
        Assert.AreEqual(DashStop.Blocked, t.Stop);
        Assert.AreEqual(new Vector2Int(4, 0), t.End);
    }

    [Test]
    public void FirstStepBlocked_DoesNotMove()
    {
        var w = new FakeWorld { Free = (a, fp) => a.x < 1 };
        var t = DashRule.Trace(Origin, new Vector2Int(9, 0), 3, 30, w);
        Assert.IsFalse(t.Moved);
        Assert.AreEqual(Origin, t.End);
    }

    [Test]
    public void AimingAtYourself_IsNoMove()
    {
        var t = DashRule.Trace(Origin, Origin, 3, 8, new FakeWorld());
        Assert.AreEqual(DashStop.NoMove, t.Stop);
        Assert.AreEqual(Origin, t.End);
    }

    // ------------------------------------------------------------------ jogo × prévia × simulador, no mesmo terreno

    private GridManager _grid;
    private SpellField _field;
    private readonly List<Unit> _units = new List<Unit>();
    private const int Fp = 4;

    /// <summary>Plano na altura 3, parede (13) em x 20–22, rampa subindo 1 por célula em x 30–35 até uma mesa (9) em x ≥ 36.</summary>
    private void BuildWorld()
    {
        TestKit.LoadTuning();
        UnitRegistry.Clear();
        var map = MapData.CreateEmpty(64, 40);
        for (int x = 0; x < 64; x++)
            for (int y = 0; y < 40; y++)
            {
                int h = 3;
                if (x >= 20 && x <= 22) h = 13;
                else if (x >= 30 && x <= 35) h = 3 + (x - 29);   // 4,5,6,7,8,9
                else if (x >= 36) h = 9;
                map.heights[map.Flat(x, y)] = h;
            }
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = 64; _grid.height = 40; _grid.Build();
        _field = new SpellField();
        // Muralha de verdade (terreno e zona), para jogo, simulador e prévia lerem a mesma parede.
        SpellResolver.WallBlocks.Clear(); var wall = new List<SpellResolver.WallBlockData>();
        for (int y = 8; y <= 16; y += 4) wall.Add(new SpellResolver.WallBlockData { x = 44, y = y, hp = 40, hpMax = 40, height = 6, wallId = 1, roundsLeft = 9 });
        SpellResolver.RaiseWalls(_grid, _field, wall, null);
        SpellField.Current = _field;
    }

    [TearDown]
    public void Clean()
    {
        foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject);
        _units.Clear();
        UnitRegistry.Clear();
        SpellField.Current = null; SpellResolver.WallBlocks.Clear();
        SpellResolver.PendingPushes.Clear();
        var rig = GameObject.Find("GridRig");
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        if (rig != null) Object.DestroyImmediate(rig);
        _grid = null;
    }

    private Unit Place(string name, Vector2Int at, Team team, uint id)
    {
        var u = TestKit.Unit(name, at, Fp);
        u.team = team;
        u.Init(_grid, at, Color.white, "");
        UnitRegistry.Register(id, u);
        _units.Add(u);
        return u;
    }

    private bool PreviewFree(Vector2Int a) => _grid.IsAnchorInBounds(a, Fp) && !BarrierAt(a);

    private bool BarrierAt(Vector2Int a)
    {
        foreach (var z in _field.Zones)
            if (z.Kind == SpellEffect.Barrier)
                foreach (var c in z.Cells)
                    if (GridManager.FootprintsOverlap(a, Fp, c, 1)) return true;
        return false;
    }

    [Test]
    public void GamePreviewAndSimulator_StopWhereTheRuleSays()
    {
        BuildWorld();
        var hero = Place("Herói", new Vector2Int(5, 10), Team.Player, 1);
        var blocker = Place("Barreira", new Vector2Int(26, 24), Team.Enemy, 2);
        var def = SpellCatalog.Get("Leap");
        int reach = SpellResolver.Reach(hero, def);
        var all = new List<Unit> { hero, blocker };
        var s = SimState.Capture(all, _grid, 1, 3);
        int me = s.IndexOf(1);
        Assert.GreaterOrEqual(me, 0);
        var simWorld = new SimDashWorld();
        int climb = Tuning.Get().maxStepClimb;

        var rng = new System.Random(20261220);
        int compared = 0, cut = 0;
        for (int n = 0; n < 400; n++)
        {
            var from = new Vector2Int(rng.Next(2, 56), rng.Next(2, 34));
            if (!_grid.IsAnchorInBounds(from, Fp) || BarrierAt(from)) continue;
            if (GridManager.FootprintsOverlap(from, Fp, blocker.anchor, Fp)) continue;
            var aim = from + new Vector2Int(rng.Next(-reach, reach + 1), rng.Next(-reach, reach + 1));
            if (aim == from || aim.x < 0 || aim.y < 0 || aim.x >= 64 || aim.y >= 40) continue;
            if (ReachSearch.Chebyshev(from, aim) > reach) continue;   // a prévia recusa "longe demais"; o jogo só recorta

            // regra pura com o mundo do jogo, simulador (com corpos: é como o round roda) e prévia do planejamento (corpos pelo
            // anchor atual; terreno e Muralha pelos callbacks). Tudo ANTES de resolver: o jogo empurra o inimigo da frente.
            hero.anchor = from;
            var ruled = DashRule.Trace(from, aim, Fp, reach, new GameDashWorld(hero, all, _grid, _field)).End;
            var sim = DashRule.Trace(from, aim, Fp, reach, simWorld.Set(s, me, true)).End;
            var bodies = PlanPreview.Bodies(all, hero, out int myIdx);
            var prev = PlanPreview.Dash(from, aim, Fp, reach, bodies, myIdx, PreviewFree, a => _grid.AvgHeight(a, Fp), climb).End;

            // jogo
            var blockerAt = blocker.anchor;
            SpellResolver.PendingPushes.Clear();
            SpellResolver.Resolve(hero, new PlannedSpell { SpellId = "Leap", TargetTile = aim }, all, _grid, _field);
            var game = hero.anchor;
            blocker.anchor = blockerAt;
            SpellResolver.PendingPushes.Clear();

            Assert.AreEqual(ruled, game, $"jogo × regra: {from}→{aim}");
            Assert.AreEqual(game, sim, $"jogo × simulador: {from}→{aim}");
            Assert.AreEqual(game, prev, $"jogo × prévia: {from}→{aim}");
            compared++;
            if (game != aim) cut++;
        }
        Assert.Greater(compared, 150, "casos comparados");
        Assert.Greater(cut, 30, "o terreno cortou Dashes (parede, Muralha, corpo), senão o teste não prova nada");
    }

    [Test]
    public void PlanningWithoutBodies_NeverGoesPastTheRealStop()
    {
        // quem planeja não sabe onde os corpos vão estar: o pouso planejado só pode ser igual ou MAIS longe que o do round,
        // nunca atrás de uma parede que o round não atravessa
        BuildWorld();
        var hero = Place("Herói", new Vector2Int(5, 10), Team.Player, 1);
        var def = SpellCatalog.Get("Leap");
        int reach = SpellResolver.Reach(hero, def);
        var all = new List<Unit> { hero };
        var s = SimState.Capture(all, _grid, 1, 3);
        int me = s.IndexOf(1);
        var world = new SimDashWorld();
        var from = new Vector2Int(5, 10);
        foreach (var aim in new[] { new Vector2Int(30, 10), new Vector2Int(26, 10), new Vector2Int(5, 30), new Vector2Int(40, 12), new Vector2Int(48, 14) })
        {
            hero.anchor = from;
            var planned = SimDash.Plan(world, s, me, from, aim, Fp, reach).End;
            SpellResolver.PendingPushes.Clear();
            SpellResolver.Resolve(hero, new PlannedSpell { SpellId = "Leap", TargetTile = aim }, all, _grid, _field);
            Assert.AreEqual(hero.anchor, planned, $"mira {aim}: sem corpos no caminho o plano e o round batem");
        }
    }

    [Test]
    public void TheWall_StopsAtItsFoot_AndTheRampIsClimbed()
    {
        BuildWorld();
        var hero = Place("Herói", new Vector2Int(13, 10), Team.Player, 1);
        var all = new List<Unit> { hero };
        int reach = SpellResolver.Reach(hero, SpellCatalog.Get("Leap"));
        Assert.GreaterOrEqual(reach, 8, "o Dash do herói de teste precisa alcançar a parede e a rampa");
        SpellResolver.Resolve(hero, new PlannedSpell { SpellId = "Leap", TargetTile = new Vector2Int(28, 10) }, all, _grid, _field);
        Assert.AreEqual(new Vector2Int(16, 10), hero.anchor, "o corpo 4×4 para no pé da parede (x 20): âncora 16 ocupa 16–19");

        hero.anchor = new Vector2Int(26, 10);
        var aim = new Vector2Int(26 + Mathf.Min(reach, 12), 10);
        SpellResolver.Resolve(hero, new PlannedSpell { SpellId = "Leap", TargetTile = aim }, all, _grid, _field);
        Assert.AreEqual(aim, hero.anchor, "subiu a rampa (1 de degrau por célula) até a mira");
        Assert.GreaterOrEqual(hero.anchor.x, 31, "passou da base da rampa");
    }
}
