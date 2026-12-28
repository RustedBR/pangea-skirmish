// MapStreamTests.cs — mapa contínuo em chunks (2026-12-27, Marcus): cresce um chunk em todo lado perto de jogador, corta o que ficou longe
// de tudo, a borda SO volta a crescer e o encontro de cada camada do cooperativo sai igual em toda máquina.

using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class MapStreamTests
{
    private const int Body = 4, Strip = GridManager.ChunkSize;
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);
    private static List<(Vector2Int, int)> Bodies(params Vector2Int[] at) { var l = new List<(Vector2Int, int)>(); foreach (var a in at) l.Add((a, Body)); return l; }

    [TearDown]
    public void Clean()
    {
        UnitRegistry.Clear();
        foreach (var g in Object.FindObjectsByType<GridManager>(FindObjectsSortMode.None)) Object.DestroyImmediate(g.gameObject);
        var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    // ------------------------------------------------------------------ plano puro

    [Test]
    public void EveryPlayerNearAnEdge_GrowsThatSide_ByAWholeChunk()
    {
        var p = Bodies(V(2, 40), V(80, 3));   // um perto da esquerda, outro perto da direita e de baixo
        var s = MapExpansion.PlanStream(90, 90, p, p, 9, Strip, 54, 72);
        Assert.AreEqual(Strip, s.Left); Assert.AreEqual(Strip, s.Right); Assert.AreEqual(Strip, s.Down); Assert.AreEqual(0, s.Up);
        Assert.AreEqual(18, MapExpansion.ChunkStrip(9)); Assert.AreEqual(36, MapExpansion.ChunkStrip(19)); Assert.AreEqual(18, MapExpansion.ChunkStrip(18));
    }

    [Test]
    public void FarChunk_IsTrimmed_OnlyWhenNothingHoldsIt()
    {
        // Grupo colado na esquerda de um mapa largo: cresce à esquerda e o chunk da direita, longe de tudo, sai.
        var s = MapExpansion.PlanStream(144, 90, Bodies(V(3, 40)), Bodies(V(3, 40)), 9, Strip, 54, 72);
        Assert.AreEqual(Strip, s.Left); Assert.AreEqual(-Strip, s.Right);
        // Uma muralha (ou unidade caída) perto da direita segura o chunk.
        var held = MapExpansion.PlanStream(144, 90, Bodies(V(3, 40)), new List<(Vector2Int, int)> { (V(3, 40), Body), (V(120, 40), 1) }, 9, Strip, 54, 72);
        Assert.AreEqual(0, held.Right);
        // Nunca abaixo do lado mínimo, e nada é cortado sem distância de corte.
        Assert.AreEqual(0, MapExpansion.PlanStream(72, 72, null, Bodies(V(30, 30)), 9, Strip, 54, 72).Left);
        Assert.IsFalse(MapExpansion.PlanStream(200, 200, null, Bodies(V(100, 100)), 9, Strip, 0, 72).Any);
        // Só um lado folgado: só ele sai.
        var one = MapExpansion.PlanStream(90, 90, null, Bodies(V(80, 40)), 9, Strip, 54, 72);
        Assert.AreEqual(-Strip, one.Left); Assert.AreEqual(0, one.Right);
        // Dois lados folgados num mapa que só pode perder um chunk: sai o mais longe (direita, 74 contra 72).
        var both = MapExpansion.PlanStream(150, 90, null, Bodies(V(72, 40)), 9, Strip, 54, 120);
        Assert.AreEqual(0, both.Left); Assert.AreEqual(-Strip, both.Right);
    }

    // ------------------------------------------------------------------ a borda SO (bug de 26/12)

    /// <summary>Quem anda até a borda SO dentro da própria entrada fazia o mapa nunca crescer. Agora a entrada só segura no primeiro round.</summary>
    [Test]
    public void SouthWestEdge_Grows_FromInsideTheEntry_AfterTheFirstRound()
    {
        TestKit.LoadTuning();
        var m = BattlePlan.Generate(PlanKind.Clearing, 5);
        // Lugar dentro de uma entrada encostada na borda SO (y alto), longe das outras bordas.
        var at = V(-1, -1);
        foreach (var z in m.spawns)
        {
            if (z.y + z.h < m.height - 2 || at.x >= 0) continue;
            for (int x = z.x; x < z.x + z.w; x++) if (x >= 9 && m.width - (x + Body) >= 9) { at = V(x, m.height - Body - 1); break; }
        }
        Assert.GreaterOrEqual(at.x, 0, "a Clareira tem entrada encostada na borda SO");
        var g = Grid(m);
        Assert.IsTrue(MapExpansion.AtEntry(g, at));
        var u = TestKit.Unit("U", at, Body); UnitRegistry.Register(1, u);
        try
        {
            Assert.IsFalse(MapExpansion.ExpandIfNeeded(g, new List<Unit> { u }, null, 1), "no primeiro round a entrada segura o mapa");
            Assert.IsTrue(MapExpansion.ExpandIfNeeded(g, new List<Unit> { u }, null, 2), "depois, a borda SO cresce");
            Assert.AreEqual(m.height + Strip, g.height); Assert.AreEqual(at, u.anchor, "crescer em cima não desloca ninguém");
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    /// <summary>Com a vista girada, crescer só em cima (sem deslocar células) movia o mundo inteiro na tela.</summary>
    [Test]
    public void RotatedView_GrowingUp_DoesNotMoveTheWorld()
    {
        var g = new GameObject("g").AddComponent<GridManager>(); g.width = 20; g.height = 20; g.Build();
        foreach (int deg in new[] { 90, 180, 270 })
        {
            g.SetViewOrientation(deg);
            var before = g.AnchorToWorldCenter(V(5, 7), 1);
            var shift = MapExpansion.EnsureArea(g, new RectInt(0, g.height - 2, 4, 6), null);
            Assert.AreEqual(Vector2Int.zero, shift);
            var after = g.AnchorToWorldCenter(V(5, 7), 1);
            Assert.AreEqual(before.x, after.x, 1e-3f, $"{deg}°"); Assert.AreEqual(before.z, after.z, 1e-3f, $"{deg}°");
        }
    }

    // ------------------------------------------------------------------ corte e reconexão

    /// <summary>Crescer 2 chunks e cortar 1 dá o mesmo chão que crescer 1: o que foi cortado volta igual (mesma semente, coordenada global).</summary>
    [Test]
    public void GrowThenTrim_SameGroundAsGrowingLess_AndReplays()
    {
        TestKit.LoadTuning();
        var m = BattlePlan.Generate(PlanKind.Islands, 21);
        var a = Grid(m);
        Assert.IsTrue(MapExpansion.Replay(a, new List<int> { 2 * Strip, 0, 0, 0, -Strip, 0, 0, 0 }));
        var b = Grid(m, "b");
        Assert.IsTrue(MapExpansion.Replay(b, new List<int> { Strip, 0, 0, 0 }));
        Assert.AreEqual(b.width, a.width); Assert.AreEqual(b.GenOrigin, a.GenOrigin);
        for (int x = 0; x < a.width; x++)
            for (int y = 0; y < a.height; y++)
                Assert.AreEqual(b.GetHeight(x, y), a.GetHeight(x, y), $"({x},{y})");
        foreach (var p in a.Props) Assert.IsTrue(p.x >= 0 && p.y >= 0 && p.x + p.Size.x <= a.width && p.y + p.Size.y <= a.height, $"{p.id} fora do mapa");
        foreach (var z in a.Spawns) Assert.IsTrue(z.x >= 0 && z.y >= 0 && z.x + z.w <= a.width && z.y + z.h <= a.height, "entrada fora do mapa");
        var c = Grid(m, "c");
        Assert.IsTrue(MapExpansion.Replay(c, a.Growths), "quem reconecta refaz o corte igual");
        Assert.AreEqual(a.width, c.width); Assert.AreEqual(a.GenOrigin, c.GenOrigin);
    }

    // ------------------------------------------------------------------ encontro da camada nova

    [Test]
    public void Encounter_IsAheadOfTheParty_SameEverywhere_AndChangesDirection()
    {
        var party = MapExpansion.PartyCenter(Bodies(V(10, 10), V(20, 14)), V(0, 0));
        Assert.AreEqual(V(17, 14), party);
        Assert.AreEqual(V(5, 5), MapExpansion.PartyCenter(new List<(Vector2Int, int)>(), V(5, 5)));
        var dirs = new HashSet<Vector2Int>();
        for (int layer = 2; layer <= 12; layer++)
        {
            int seed = BattlePlan.LayerSeed("ABCD", layer);
            var c = MapExpansion.EncounterCenter(party, seed, layer, 40);
            Assert.AreEqual(c, MapExpansion.EncounterCenter(party, seed, layer, 40));
            var d = c - party;
            int cheb = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            Assert.IsTrue(cheb == 40 || cheb == 28, $"camada {layer}: {d}");
            dirs.Add(new Vector2Int(System.Math.Sign(d.x), System.Math.Sign(d.y)));
        }
        Assert.Greater(dirs.Count, 2, "o caminho não vai sempre para o mesmo lado");
        var area = MapExpansion.EncounterArea(V(100, 50), 9);
        Assert.IsTrue(area.Contains(V(100, 50))); Assert.AreEqual(2 * (MapExpansion.EncounterHalf + 9), area.width);
    }

    [Test]
    public void EnsureArea_GrowsWholeChunks_UntilTheEncounterFits()
    {
        TestKit.LoadTuning();
        var m = BattlePlan.Generate(PlanKind.Den, 7); var g = Grid(m);
        var area = MapExpansion.EncounterArea(V(g.width + 25, -10), 9);
        var shift = MapExpansion.EnsureArea(g, area, null);
        var moved = new RectInt(area.position + shift, area.size);
        Assert.IsTrue(moved.xMin >= 0 && moved.yMin >= 0 && moved.xMax <= g.width && moved.yMax <= g.height, $"{moved} em {g.width}x{g.height}");
        Assert.AreEqual(0, g.width % Strip); Assert.AreEqual(0, g.height % Strip);
        Assert.AreEqual(Vector2Int.zero, MapExpansion.EnsureArea(g, moved, null), "já cabe: nada muda");
    }

    // ------------------------------------------------------------------ a planta do node seguinte encaixada

    [Test]
    public void Dock_LaysAWholePlan_WithATrailFromTheParty_AndReplays()
    {
        TestKit.LoadTuning(); int size = BattlePlan.DefaultSize; float wild = 0f, laid = 0f; int n = 0;
        for (int seed = 1; seed <= 16; seed++)
        {
            var first = BattlePlan.CoopPlans[seed % BattlePlan.CoopPlans.Length]; var next = BattlePlan.CoopPlans[(seed * 5 + 1) % BattlePlan.CoopPlans.Length];
            var m = BattlePlan.Generate(first, seed); var g = Grid(m); string what = $"{first} → {next}, semente {seed}";
            var z = g.Spawns[seed % g.Spawns.Count]; var party = V(z.x + z.w / 2, z.y + z.h / 2);
            Assert.IsTrue(MapExpansion.Dock(g, next, seed * 77, party, 40, null, out var shift, out var there), what); party += shift;
            Assert.AreEqual(2 * size * size, g.width * g.height, what + ": dois mapas lado a lado"); Assert.AreEqual((int)next, g.GenPlan);
            Assert.GreaterOrEqual(Mathf.Max(Mathf.Abs(there.x - party.x), Mathf.Abs(there.y - party.y)), 20, what + ": as feras não nascem em cima do grupo");
            foreach (int fp in new[] { 4, 5 })
                Assert.IsNotNull(g.GetMoveRoute(party - V(fp / 2, fp / 2), there - V(fp / 2, fp / 2), fp), $"{what}: corpo {fp} chega de {party} a {there}");
            // quem reconecta parte do mapa do começo
            var c = Grid(m, "c"); Assert.IsTrue(MapExpansion.Replay(c, g.Growths), what); CollectionAssert.AreEqual(g.Growths, c.Growths, what);
            for (int x = 0; x < g.width; x++) for (int y = 0; y < g.height; y++) Assert.AreEqual(g.GetHeight(x, y), c.GetHeight(x, y), $"{what} ({x},{y})");
            Assert.AreEqual(g.Props.Count, c.Props.Count, what);
            // outro node por cima: o mapa não cresce sem fim
            MapExpansion.Dock(g, first, seed * 91, there, 40, null, out var s2, out var t2);
            Assert.LessOrEqual(g.width * g.height, 3 * size * size, what + ": o terceiro node");
            Assert.IsNotNull(g.GetMoveRoute(there + s2 - V(2, 2), t2 - V(2, 2), 4), what + ": e do segundo ao terceiro");
            var strip = MapData.CreateEmpty(size, size); BattlePlan.FillStrip(strip, next, seed, V(200, 200), new RectInt(0, 0, size, size)); BattlePlan.PlantStrip(strip, seed, V(200, 200), new RectInt(0, 0, size, size));
            wild += Trees(strip); laid += Trees(BattlePlan.Generate(next, seed)); n++;
            Object.DestroyImmediate(g.gameObject); Object.DestroyImmediate(c.gameObject);
        }
        Debug.Log($"[Encaixe] árvores por mapa: faixa {wild / n:0}, planta {laid / n:0}"); Assert.Less(wild, laid * 1.5f, "a mata da borda não é mais fechada que a da planta");
    }
    private static int Trees(MapData m) => m.props.FindAll(p => p.id == "GiantTree" || p.id == "HollowTree").Count;

    private static GridManager Grid(MapData m, string name = "g")
    {
        var g = new GameObject(name).AddComponent<GridManager>();
        g.sourceMap = m; g.width = m.width; g.height = m.height; g.Build();
        return g;
    }
}
