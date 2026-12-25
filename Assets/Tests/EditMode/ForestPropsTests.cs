using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using PangeaSkirmish;

/// <summary>Objetos da Floresta Primordial (2026-12-24): fichas, tamanho na tela e onde o gerador os planta.</summary>
public class ForestPropsTests
{
    private const int N = 90, Body = 4;
    private static readonly string[] Ids = { "GiantTree", "HollowTree", "FallenLog", "MossBoulder", "MossRock", "SmallRock", "EdgeRoots", "Stump", "Fern" };

    [TearDown]
    public void TearDown()
    {
        foreach (var g in Object.FindObjectsByType<GridManager>(FindObjectsSortMode.None)) Object.DestroyImmediate(g.gameObject);
        var rig = GameObject.Find("GridRig");
        if (rig != null) Object.DestroyImmediate(rig);
    }

    private static GridManager Grid(MapData map)
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.sourceMap = map; grid.width = map.width; grid.height = map.height;
        grid.Build();
        return grid;
    }

    /// <summary>
    /// O que o jogador vê combina com a regra: quem segura o tiro é alto (personagem tem 6 de altura), quem deixa passar é baixo.
    /// Mede o modelo já posto no mapa, com o pé enterrado.
    /// </summary>
    [Test]
    public void Look_MatchesTheRule_TallHoldsTheShot_LowDoesNot()
    {
        foreach (var id in Ids)
        {
            var d = PropCatalog.Get(id);
            Assert.IsNotNull(d, id);
            Assert.IsNotNull(Resources.Load<GameObject>("Models/Base/" + d.model), id + ": modelo");
            var map = MapData.CreateEmpty(24, 24);
            map.props.Add(new PropPlacement(id, 8, 8));
            var grid = Grid(map);
            var go = GameObject.Find($"Prop_{id}_8_8");
            Assert.IsNotNull(go, id + ": posto no mapa");
            var rs = go.GetComponentsInChildren<Renderer>();
            foreach (var r in rs) Assert.IsNotNull(r.sharedMaterial.mainTexture, id + ": textura");
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            float ground = grid.AnchorToWorldCenter(new Vector2Int(8, 8), 1).y, top = b.max.y - ground;
            Assert.LessOrEqual(b.min.y, ground + 0.05f, id + ": encosta no chão");
            if (d.block == PropBlock.High) Assert.GreaterOrEqual(top, 4f, id + ": alto");
            else Assert.LessOrEqual(top, 3f, id + ": baixo");
            TearDown();
        }
    }

    [Test]
    public void Names_AreInPortuguese_AndBlocksHaveLife()
    {
        foreach (var id in Ids)
        {
            var d = PropCatalog.Get(id);
            Assert.AreNotEqual(id, d.Label, "nome na tela");
            StringAssert.EndsWith(d.Label.ToLowerInvariant(), d.TheLabel);
            if (d.block == PropBlock.None) Assert.AreEqual(0, d.hp, id); else Assert.Greater(d.hp, 0, id);
        }
        var fell = new DestructResult { Hit = true, Destroyed = true, Name = "MossRock", HpMax = 45 };
        Assert.AreEqual("Ana quebra a rocha", GridManager.Describe(fell, "Ana"));
        fell.Name = "GiantTree";
        Assert.AreEqual("Ana derruba a árvore", GridManager.Describe(fell, "Ana"));
        fell.Destroyed = false; fell.Name = "EdgeRoots"; fell.HpLeft = 12; fell.HpMax = 30;
        Assert.AreEqual("Ana racha as raízes (12/30)", GridManager.Describe(fell, "Ana"));
    }

    [Test]
    public void Fern_IsOnlyDecoration_RootsStopTheBody_LogStopsTheShot()
    {
        var map = MapData.CreateEmpty(40, 40);
        map.props.Add(new PropPlacement("Fern", 15, 5));
        map.props.Add(new PropPlacement("EdgeRoots", 15, 15, 1));   // 3×7
        map.props.Add(new PropPlacement("FallenLog", 15, 27, 1));   // 3×8
        var g = Grid(map);
        Assert.IsTrue(g.IsAnchorInBounds(new Vector2Int(14, 4), Body), "anda por cima da samambaia");
        Assert.IsFalse(g.IsAnchorInBounds(new Vector2Int(14, 16), Body), "raízes barram o corpo");
        Assert.IsFalse(ShotLine.Blocked(g, new Vector2Int(5, 4), Body, new Vector2Int(26, 4), Body).HasValue, "samambaia não segura tiro");
        Assert.IsFalse(ShotLine.Blocked(g, new Vector2Int(5, 17), Body, new Vector2Int(26, 17), Body).HasValue, "o tiro passa por cima das raízes");
        Assert.IsTrue(ShotLine.Blocked(g, new Vector2Int(5, 29), Body, new Vector2Int(26, 29), Body).HasValue, "o tronco segura");
        Assert.IsFalse(g.IsDestructible(new Vector2Int(15, 5)), "samambaia não tem vida");
        Assert.IsTrue(g.Hit(new Vector2Int(16, 28), 10).Destroyed, "tronco: 10 de vida");
        Assert.IsTrue(g.IsAnchorInBounds(new Vector2Int(14, 28), Body), "sem o tronco, passa");
    }

    [Test]
    public void Generator_IsTheSameForTheSameSeed_PropByProp()
    {
        var a = ForestGenerator.Generate(321, N, N).props; var b = ForestGenerator.Generate(321, N, N).props;
        CollectionAssert.AreEqual(a.Select(p => (p.id, p.x, p.y, p.rot)), b.Select(p => (p.id, p.x, p.y, p.rot)));
    }

    /// <summary>Todo mapa tem cobertura em volta da clareira, árvores de sobra e pelo menos um exemplar de quase tudo.</summary>
    [Test]
    public void Generator_FurnishesTheForest()
    {
        var total = new Dictionary<string, int>();
        foreach (int seed in new[] { 1, 2, 3, 99, 777, 2024 })
        {
            var m = ForestGenerator.Generate(seed, N, N);
            int ring = 0, trees = 0;
            foreach (var p in m.props)
            {
                total[p.id] = total.TryGetValue(p.id, out int n) ? n + 1 : 1;
                var c = new Vector2(p.x + p.Size.x * 0.5f - 45f, p.y + p.Size.y * 0.5f - 45f);
                if (p.id != "Fern" && c.magnitude < 20f) ring++;
                if (p.id == "GiantTree" || p.id == "HollowTree") trees++;
            }
            Assert.GreaterOrEqual(ring, 4, $"semente {seed}: cobertura na clareira");
            Assert.GreaterOrEqual(trees, 12, $"semente {seed}: árvores");
        }
        foreach (var id in Ids) Assert.IsTrue(total.ContainsKey(id), "nunca aparece: " + id);
    }

    /// <summary>
    /// Nenhum objeto fecha caminho: toda âncora 4×4 livre que se alcançava do centro no mapa pelado continua alcançável com a
    /// mata no lugar. E ninguém pisa em ninguém, nem fica torto num degrau.
    /// </summary>
    [Test]
    public void Generator_NeverClosesAPassage_NorOverlaps()
    {
        foreach (int seed in new[] { 1, 2, 7, 55, 123, 31337 })
        {
            var m = ForestGenerator.Generate(seed, N, N);
            var taken = new bool[N, N]; var blocked = new bool[N, N];
            foreach (var p in m.props)
            {
                int h0 = m.HeightAt(p.x, p.y);
                for (int dx = 0; dx < p.Size.x; dx++)
                    for (int dy = 0; dy < p.Size.y; dy++)
                    {
                        int x = p.x + dx, y = p.y + dy;
                        Assert.IsFalse(taken[x, y], $"semente {seed}: dois objetos em ({x},{y})");
                        Assert.AreEqual(h0, m.HeightAt(x, y), $"semente {seed}: {p.id} torto em ({x},{y})");
                        taken[x, y] = true;
                        if (PropCatalog.Get(p.id).block != PropBlock.None) blocked[x, y] = true;
                    }
            }
            var bare = Reach(m, new bool[N, N], out _); var full = Reach(m, blocked, out var fits);
            for (int x = 0; x + Body <= N; x++)
                for (int y = 0; y + Body <= N; y++)
                    if (bare[x, y] && fits[x, y]) Assert.IsTrue(full[x, y], $"semente {seed}: ({x},{y}) ficou isolada");
        }
    }

    /// <summary>A faixa que o mapa ganha ao crescer recebe objetos inteiros, só nela, e iguais em todo cliente.</summary>
    [Test]
    public void ExpansionStrip_GetsItsOwnProps_AndLeavesTheOldOnesAlone()
    {
        MapData Grow()
        {
            var old = ForestGenerator.Generate(55, 60, 60);
            var big = MapData.CreateEmpty(78, 60);
            big.genSeed = 55; big.generated = true;
            var origin = new Vector2Int(old.genOriginX, old.genOriginY);
            ForestGenerator.FillRect(big, 55, origin, 0, 0, 78, 60);
            foreach (var p in old.props) big.props.Add(p.Shifted(0, 0));
            ForestGenerator.PlaceProps(big, 55, origin, 60, 0, 78, 60);
            Assert.Greater(big.props.Count, old.props.Count, "a faixa nova também tem mata");
            for (int i = old.props.Count; i < big.props.Count; i++)
                Assert.IsTrue(big.props[i].x >= 60 && big.props[i].x + big.props[i].Size.x <= 78, "só na faixa nova");
            return big;
        }
        CollectionAssert.AreEqual(Grow().props.Select(p => (p.id, p.x, p.y, p.rot)), Grow().props.Select(p => (p.id, p.x, p.y, p.rot)));
    }

    private static bool[,] Reach(MapData m, bool[,] blocked, out bool[,] fits)
    {
        fits = new bool[N, N];
        for (int x = 0; x + Body <= N; x++)
            for (int y = 0; y + Body <= N; y++)
            {
                bool ok = true;
                for (int dx = 0; dx < Body && ok; dx++)
                    for (int dy = 0; dy < Body && ok; dy++)
                    {
                        int h = m.HeightAt(x + dx, y + dy);
                        ok = !blocked[x + dx, y + dy]
                             && (dx + 1 == Body || Mathf.Abs(m.HeightAt(x + dx + 1, y + dy) - h) <= 2)
                             && (dy + 1 == Body || Mathf.Abs(m.HeightAt(x + dx, y + dy + 1) - h) <= 2);
                    }
                fits[x, y] = ok;
            }
        var seen = new bool[N, N];
        var q = new Queue<Vector2Int>();
        q.Enqueue(new Vector2Int(43, 43)); seen[43, 43] = true;
        while (q.Count > 0)
        {
            var c = q.Dequeue();
            foreach (var d in new[] { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down })
            {
                var n = c + d;
                if (n.x < 0 || n.y < 0 || n.x >= N || n.y >= N || seen[n.x, n.y] || !fits[n.x, n.y]) continue;
                seen[n.x, n.y] = true; q.Enqueue(n);
            }
        }
        return seen;
    }
}
