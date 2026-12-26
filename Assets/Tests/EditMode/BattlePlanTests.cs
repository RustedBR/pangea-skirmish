// BattlePlanTests.cs — plantas de batalha (2026-12-24): iguais em todo cliente, justas, sem time preso e com abrigo.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class BattlePlanTests
{
    private const int Body = 4;
    private static readonly int[] Seeds = { 1, 7, 21, 34, 55, 99, 777, 2024, -42, 31337 };
    private static readonly PlanKind[] All = { PlanKind.Clearing, PlanKind.TwoBanks, PlanKind.Gate, PlanKind.ThreeTrails, PlanKind.Islands, PlanKind.Wheel, PlanKind.Den };

    [Test]
    public void SameSeed_SameMap([ValueSource(nameof(All))] PlanKind kind)
    {
        var a = BattlePlan.Generate(kind, 321); var b = BattlePlan.Generate(kind, 321); var c = BattlePlan.Generate(kind, 322);
        CollectionAssert.AreEqual(a.heights, b.heights); CollectionAssert.AreEqual(a.terrainNames, b.terrainNames); CollectionAssert.AreEqual(a.wallCells, b.wallCells);
        CollectionAssert.AreEqual(Props(a), Props(b)); CollectionAssert.AreNotEqual(Props(a), Props(c));
        Assert.AreEqual((int)kind, a.genPlan); Assert.IsTrue(a.generated);
    }

    private static List<(string, int, int, int)> Props(MapData m) => m.props.Select(p => (p.id, p.x, p.y, p.rot)).ToList();

    /// <summary>Toda entrada tem lugar para quatro personagens, e de cada uma se anda até todas as outras sem quebrar nada.</summary>
    [Test]
    public void Entries_HoldFourBodies_AndReachEachOther([ValueSource(nameof(All))] PlanKind kind)
    {
        foreach (int seed in Seeds)
        {
            var m = BattlePlan.Generate(kind, seed);
            Assert.GreaterOrEqual(m.spawns.Select(s => s.team).Distinct().Count(), 2, "pelo menos dois lados");
            Check(m, $"{kind} semente {seed}");
        }
    }

    [Test]
    public void Wheel_From3To8Teams_EachWithItsOwnEntry([Values(3, 4, 5, 6, 7, 8)] int teams)
    {
        foreach (int seed in Seeds)
        {
            var m = BattlePlan.Generate(PlanKind.Wheel, seed, 0, teams);
            CollectionAssert.AreEquivalent(Enumerable.Range(0, teams), m.spawns.Select(s => s.team), "uma entrada por time");
            for (int i = 0; i < teams; i++) for (int j = i + 1; j < teams; j++) Assert.IsFalse(m.spawns[i].Rect.Overlaps(m.spawns[j].Rect));
            Check(m, $"Roda de {teams}, semente {seed}");
        }
    }

    private static void Check(MapData m, string what)
    {
        var fits = Fits(m); var seen = Reach(m, fits, FirstBody(m, fits, m.spawns[0].Rect, what));
        foreach (var s in m.spawns)
        {
            int free = 0;
            for (int x = s.x; x + Body <= s.x + s.w; x += Body + 1) for (int y = s.y; y + Body <= s.y + s.h; y += Body + 1) if (fits[x, y]) free++;
            Assert.GreaterOrEqual(free, 4, $"{what}: entrada do time {s.team} em ({s.x},{s.y})");
            var at = FirstBody(m, fits, s.Rect, what);
            Assert.IsTrue(seen[at.x, at.y], $"{what}: time {s.team} preso em ({s.x},{s.y})");
        }
    }

    private static Vector2Int FirstBody(MapData m, bool[,] fits, RectInt r, string what)
    {
        for (int x = r.xMin; x + Body <= r.xMax; x++) for (int y = r.yMin; y + Body <= r.yMax; y++) if (fits[x, y]) return new Vector2Int(x, y);
        Assert.Fail(what + ": entrada sem lugar"); return default;
    }

    /// <summary>Trilha e clareira têm abrigo ao alcance de uma ação de andar (13 casas ou mais).</summary>
    [Test]
    public void OpenGround_HasShelterWithinOneMove([ValueSource(nameof(All))] PlanKind kind)
    {
        foreach (int seed in Seeds)
        {
            var m = BattlePlan.Generate(kind, seed); var d = BattlePlan.ToCover(m); int far = 0, all = 0;
            for (int x = 0; x < m.width; x++) for (int y = 0; y < m.height; y++) if (m.TerrainAt(x, y) == "forest_dirt") { all++; if (d[x, y] > BattlePlan.ShelterReach) far++; }
            Assert.LessOrEqual(far * 20, all, $"{kind} semente {seed}: {far} de {all} casas sem abrigo");
        }
    }

    /// <summary>Os atalhos trancados estão mesmo trancados: tronco no lugar, em qualquer semente.</summary>
    [Test]
    public void Shortcuts_AreAlwaysLocked()
    {
        foreach (int seed in Seeds)
        {
            Log(PlanKind.Gate, seed, -30, -9); Log(PlanKind.Gate, seed, 22, 6);
            Log(PlanKind.TwoBanks, seed, -32, -2); Log(PlanKind.TwoBanks, seed, 24, -1);
            Log(PlanKind.ThreeTrails, seed, -4, 8);
        }
        void Log(PlanKind k, int seed, int gx, int gy)
        {
            var m = BattlePlan.Generate(k, seed); gx = BattlePlan.FitCell(gx, m.width, true); gy = BattlePlan.FitCell(gy, m.width, true);
            Assert.IsTrue(m.props.Exists(p => p.id == "FallenLog" && p.x + m.genOriginX == gx && p.y + m.genOriginY == gy), $"{k} semente {seed}: atalho ({gx},{gy}) sem tronco");
        }
    }

    /// <summary>Relevo e parede iguais para os dois lados (a mata e os enfeites podem variar).</summary>
    [Test]
    public void TwoTeamPlans_AreFair()
    {
        foreach (int seed in Seeds)
            foreach (var kind in BattlePlan.TeamPlans)
            {
                var m = BattlePlan.Generate(kind, seed); int n = m.width, bad = 0;
                for (int x = 0; x < n; x++)
                    for (int y = 0; y < n; y++)
                    {
                        var o = kind == PlanKind.ThreeTrails ? (n - 1 - x, y) : kind == PlanKind.TwoBanks || kind == PlanKind.Gate ? (n - 1 - x, n - 1 - y) : (y, x);
                        if (Mathf.Abs(m.HeightAt(x, y) - m.HeightAt(o.Item1, o.Item2)) > 1) bad++;
                    }
                Assert.LessOrEqual(bad, n * n / 50, $"{kind} semente {seed}: {bad} casas diferentes entre os lados");
                Assert.AreEqual(m.spawns.Count(s => s.team == 0), m.spawns.Count(s => s.team == 1));
            }
    }

    [Test]
    public void Props_NeverOverlap_NorSitCrooked([ValueSource(nameof(All))] PlanKind kind)
    {
        foreach (int seed in Seeds)
        {
            var m = BattlePlan.Generate(kind, seed); var taken = new HashSet<Vector2Int>();
            foreach (var p in m.props)
                for (int x = p.x; x < p.x + p.Size.x; x++) for (int y = p.y; y < p.y + p.Size.y; y++)
                {
                    Assert.IsTrue(taken.Add(new Vector2Int(x, y)), $"{kind} {seed}: dois objetos em ({x},{y})");
                    Assert.AreEqual(m.HeightAt(p.x, p.y), m.HeightAt(x, y), $"{kind} {seed}: {p.id} torto");
                    if (PropCatalog.Get(p.id).block != PropBlock.None) foreach (var s in m.spawns) Assert.IsFalse(s.Rect.Contains(new Vector2Int(x, y)), $"{kind} {seed}: {p.id} dentro da entrada");
                }
        }
    }

    /// <summary>Quem nasce, nasce na sua entrada; e o mapa sem planta segue com a metade de sempre.</summary>
    [Test]
    public void Zones_ComeFromThePlan_OrFromTheOldHalf()
    {
        GridManager Make(MapData m) { var g = new GameObject("g").AddComponent<GridManager>(); g.sourceMap = m; g.width = m.width; g.height = m.height; g.Build(); return g; }
        void Clean(GridManager g) { Object.DestroyImmediate(g.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig); }
        var a = Make(BattlePlan.Generate(PlanKind.Clearing, 5));
        Assert.AreEqual(3, SpawnZone.Zones(a, false, 0, 0).Count); Assert.AreEqual(3, SpawnZone.Zones(a, false, 1, 1).Count);
        a.RebuildFromMap(a.ExportToMapData());
        Assert.AreEqual(3, SpawnZone.Zones(a, false, 0, 0).Count, "sobrevive ao rebuild"); Clean(a);
        var w = Make(BattlePlan.Generate(PlanKind.Wheel, 5, 0, 8));
        var zones = Enumerable.Range(0, 8).Select(i => SpawnZone.Zones(w, true, i, i).Single()).ToList();
        Assert.AreEqual(8, zones.Distinct().Count(), "oito jogadores, oito lugares"); Clean(w);
        var old = Make(MapData.CreateEmpty(90, 90));
        Assert.AreEqual(new RectInt(0, 0, 45, 90), SpawnZone.Zones(old, false, 0, 0).Single()); Clean(old);
    }

    [Test]
    public void Expansion_ContinuesThePlan_OnlyInTheNewStrip()
    {
        MapData Grow()
        {
            var old = BattlePlan.Generate(PlanKind.Gate, 55); int n = old.width; var origin = new Vector2Int(old.genOriginX, old.genOriginY);
            var big = MapData.CreateEmpty(n + 18, n); big.genSeed = 55; big.generated = true; big.genPlan = old.genPlan; big.rampCells = new bool[(n + 18) * n]; big.wallCells = new bool[(n + 18) * n];
            for (int x = 0; x < n; x++) for (int y = 0; y < n; y++) big.heights[big.Flat(x, y)] = old.HeightAt(x, y);
            foreach (var p in old.props) big.props.Add(p.Shifted(0, 0));
            var r = new RectInt(n, 0, 18, n); BattlePlan.FillStrip(big, PlanKind.Gate, 55, origin, r); BattlePlan.PlantStrip(big, 55, origin, r);
            Assert.Greater(big.props.Count, old.props.Count + 5);
            for (int i = old.props.Count; i < big.props.Count; i++) Assert.GreaterOrEqual(big.props[i].x, n);
            return big;
        }
        var a = Grow(); var b = Grow();
        CollectionAssert.AreEqual(Props(a), Props(b)); CollectionAssert.AreEqual(a.heights, b.heights);
        int cross = 0; for (int y = 0; y < a.height; y++) if (Mathf.Abs(a.HeightAt(a.width - 19, y) - a.HeightAt(a.width - 18, y)) <= 2) cross++;
        Assert.Greater(cross, 24, "dá para entrar na faixa nova");
    }

    [Test]
    public void Pick_FitsTheMode()
    {
        for (int s = 0; s < 60; s++)
        {
            Assert.AreEqual(PlanKind.Wheel, BattlePlan.Pick(s, true, false));
            CollectionAssert.Contains(BattlePlan.TeamPlans, BattlePlan.Pick(s, false, false)); CollectionAssert.Contains(BattlePlan.CoopPlans, BattlePlan.Pick(s, false, true));
        }
        Assert.AreEqual(BattlePlan.TeamPlans.Length, Enumerable.Range(0, 60).Select(s => BattlePlan.Pick(s, false, false)).Distinct().Count(), "todas aparecem");
        CollectionAssert.AreEquivalent(All, Enumerable.Range(0, 200).Select(BattlePlan.PickAny).Distinct(), "o Sandbox sorteia as sete");
    }

    /// <summary>Descida: cada camada tem o seu mapa, igual em toda máquina, e nunca a mesma planta duas vezes seguidas.</summary>
    [Test]
    public void Layers_ChangeTheMap_AndNeverRepeatThePlanInARow()
    {
        foreach (var room in new[] { "ABC123", "QWERTY", "ZZZ999" })
            for (int l = 1; l < 12; l++)
            {
                Assert.AreEqual(BattlePlan.PickLayer(room, l), BattlePlan.PickLayer(room, l));
                Assert.AreNotEqual(BattlePlan.PickLayer(room, l), BattlePlan.PickLayer(room, l + 1), $"{room} camada {l}");
                Assert.AreNotEqual(BattlePlan.LayerSeed(room, l), BattlePlan.LayerSeed(room, l + 1));
            }
    }

    /// <summary>Trocar o mapa na descida não herda nada do anterior: objeto caído, fogo e tamanho.</summary>
    [Test]
    public void LoadNewMap_StartsClean()
    {
        var a = BattlePlan.Generate(PlanKind.Clearing, 5); var g = new GameObject("g").AddComponent<GridManager>();
        g.sourceMap = a; g.width = a.width; g.height = a.height; g.Build();
        var tree = a.props.Find(p => p.id == "GiantTree"); g.Hit(tree.Anchor, 1, new[] { SpellElement.Fire }); var log = a.props.Find(p => p.id == "FallenLog"); g.Hit(log.Anchor, 999);
        Assert.AreEqual(2, g.DamagedBlocks().Count);
        var b = BattlePlan.Generate(PlanKind.Wheel, 5, 0, 8);
        g.LoadNewMap(b);
        Assert.AreEqual(b.width, g.width); Assert.AreEqual(0, g.DamagedBlocks().Count); Assert.AreEqual(0, g.BurnTick().Count);
        Assert.AreEqual(b.props.Count, g.Props.Count); Assert.AreEqual((int)PlanKind.Wheel, g.GenPlan); Assert.AreEqual(8, g.Spawns.Count);
        g.LoadNewMap(a);
        Assert.AreEqual(a.props.Count, g.Props.Count, "o tronco derrubado no mapa antigo volta num mapa novo");
        Object.DestroyImmediate(g.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    /// <summary>Nascer na borda não faz o mapa crescer; chegar ao limite fora da entrada, sim.</summary>
    [Test]
    public void Map_DoesNotGrow_JustBecauseTeamsStartAtTheEdge()
    {
        TestKit.LoadTuning();
        var m = BattlePlan.Generate(PlanKind.Clearing, 5); var g = new GameObject("g").AddComponent<GridManager>();
        g.sourceMap = m; g.width = m.width; g.height = m.height; g.Build();
        var s = m.spawns[0]; var u = TestKit.Unit("U", new Vector2Int(s.x, s.y), Body); UnitRegistry.Clear(); UnitRegistry.Register(1, u);
        try
        {
            Assert.IsFalse(MapExpansion.ExpandIfNeeded(g, new List<Unit> { u }, null), "na entrada"); Assert.AreEqual(BattlePlan.DefaultSize, g.width);
            u.anchor = new Vector2Int(m.width / 2, 1);
            Assert.IsFalse(MapExpansion.AtEntry(g, u.anchor));
            Assert.IsTrue(MapExpansion.ExpandIfNeeded(g, new List<Unit> { u }, null), "no limite, fora da entrada");
        }
        finally { UnitRegistry.Clear(); Object.DestroyImmediate(u.gameObject); Object.DestroyImmediate(g.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig); }
    }

    private static bool[,] Fits(MapData m)
    {
        int w = m.width, h = m.height; var blocked = new bool[w, h]; var fits = new bool[w, h];
        foreach (var p in m.props) if (PropCatalog.Get(p.id).block != PropBlock.None) for (int x = p.x; x < p.x + p.Size.x; x++) for (int y = p.y; y < p.y + p.Size.y; y++) blocked[x, y] = true;
        for (int x = 0; x + Body <= w; x++) for (int y = 0; y + Body <= h; y++)
        {
            bool ok = true;
            for (int dx = 0; dx < Body && ok; dx++) for (int dy = 0; dy < Body && ok; dy++)
            {
                int c = m.HeightAt(x + dx, y + dy);
                ok = !blocked[x + dx, y + dy] && (dx + 1 == Body || Mathf.Abs(m.HeightAt(x + dx + 1, y + dy) - c) <= 2) && (dy + 1 == Body || Mathf.Abs(m.HeightAt(x + dx, y + dy + 1) - c) <= 2);
            }
            fits[x, y] = ok;
        }
        return fits;
    }

    private static bool[,] Reach(MapData m, bool[,] fits, Vector2Int from)
    {
        int w = m.width, h = m.height; var seen = new bool[w, h]; var q = new Queue<Vector2Int>(); q.Enqueue(from); seen[from.x, from.y] = true;
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            foreach (var d in new[] { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down })
            {
                var n = c + d;
                if (n.x < 0 || n.y < 0 || n.x >= w || n.y >= h || seen[n.x, n.y] || !fits[n.x, n.y]) continue;
                seen[n.x, n.y] = true; q.Enqueue(n);
            }
        }
        return seen;
    }
}
