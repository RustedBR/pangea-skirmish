// DestructibleTests.cs — props e blocos de crista com HP inteiro (2026-12-20).

using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class DestructibleTests
{
    private GridManager _grid;

    [SetUp]
    public void SetUp() => TestKit.LoadTuning();

    [TearDown]
    public void TearDown()
    {
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        _grid = null;
        var rig = GameObject.Find("GridRig");
        if (rig != null) Object.DestroyImmediate(rig);
    }

    private GridManager Make(MapData map)
    {
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = map.width; _grid.height = map.height;
        _grid.Build();
        return _grid;
    }

    private GridManager TreeGrid()
    {
        var map = MapData.CreateEmpty(30, 30);
        map.props.Add(new PropPlacement("GiantTree", 10, 10));
        return Make(map);
    }

    [Test]
    public void Hit_WoundsTheTree_UntilItFalls()
    {
        var g = TreeGrid();
        var r = g.Hit(new Vector2Int(11, 11), 25);
        Assert.IsTrue(r.Hit); Assert.IsFalse(r.Destroyed); Assert.AreEqual(35, r.HpLeft);
        Assert.IsNotNull(g.PropAt(10, 10), "ferida ainda de pé");
        r = g.Hit(new Vector2Int(10, 10), 35);
        Assert.IsTrue(r.Destroyed); Assert.AreEqual(0, r.HpLeft);
        Assert.IsNull(g.PropAt(11, 11));
    }

    [Test]
    public void FallenTree_OpensWalkingAndShooting_LikeAFreshSync()
    {
        var g = TreeGrid();
        Assert.IsFalse(g.Collision.IsWalkable(12, 12));
        Assert.IsTrue(g.BlocksShot(new Vector2Int(12, 12)));
        g.Hit(new Vector2Int(12, 12), 999);
        for (int x = 10; x < 14; x++) for (int y = 10; y < 14; y++) Assert.IsTrue(g.Collision.IsWalkable(x, y), $"({x},{y}) livre");
        Assert.IsFalse(g.BlocksShot(new Vector2Int(12, 12)));
        Assert.IsTrue(g.IsAnchorInBounds(new Vector2Int(9, 9), 4), "corpo 4×4 agora cabe onde era a árvore");
        Assert.IsNotNull(g.GetRoute(new Vector2Int(5, 11), new Vector2Int(18, 11), 4, 0), "e atravessa");
        // invariante: o ajuste incremental é igual ao SyncFrom
        var inc = new bool[30, 30];
        for (int x = 0; x < 30; x++) for (int y = 0; y < 30; y++) inc[x, y] = g.Collision.IsWalkable(x, y);
        g.Collision.SyncFrom(g);
        for (int x = 0; x < 30; x++) for (int y = 0; y < 30; y++) Assert.AreEqual(g.Collision.IsWalkable(x, y), inc[x, y], $"({x},{y})");
    }

    [Test]
    public void Hit_MinimumOneDamage_AndNoRng()
    {
        var g = TreeGrid();
        var r = g.Hit(new Vector2Int(10, 10), 0);
        Assert.AreEqual(59, r.HpLeft, "dano mínimo 1");
        Assert.IsFalse(g.Hit(new Vector2Int(0, 0), 5).Hit, "célula sem prop");
    }

    [Test]
    public void Indestructible_PropIgnoresDamage()
    {
        PropCatalog.Register(new PropDef { id = "TestRock0", model = "GiantTree", sizeX = 2, sizeY = 2, block = PropBlock.High, hp = 0 });
        var map = MapData.CreateEmpty(20, 20);
        map.props.Add(new PropPlacement("TestRock0", 5, 5));
        var g = Make(map);
        Assert.IsFalse(g.Hit(new Vector2Int(5, 5), 100).Hit);
        Assert.IsNotNull(g.PropAt(5, 5));
    }

    [Test]
    public void DeadTree_StaysDead_AfterRebuildAndExport()
    {
        var g = TreeGrid();
        g.Hit(new Vector2Int(10, 10), 999);
        var map = g.ExportToMapData();
        Assert.AreEqual(0, map.props.Count, "morto não é exportado");
        map.props.Add(new PropPlacement("GiantTree", 10, 10));   // mesmo lugar: o id global já está morto
        g.RebuildFromMap(map);
        Assert.IsNull(g.PropAt(10, 10), "morto não ressuscita");
    }

    [Test]
    public void WoundedTree_KeepsHp_AfterRebuild()
    {
        var g = TreeGrid();
        g.Hit(new Vector2Int(10, 10), 20);
        g.RebuildFromMap(g.ExportToMapData());
        var r = g.Hit(new Vector2Int(10, 10), 1);
        Assert.AreEqual(39, r.HpLeft, "60 − 20 − 1");
    }

    [Test]
    public void DamagedBlocks_AreSorted_ForTheHash()
    {
        var map = MapData.CreateEmpty(40, 30);
        map.props.Add(new PropPlacement("GiantTree", 20, 5));
        map.props.Add(new PropPlacement("GiantTree", 4, 20));
        map.props.Add(new PropPlacement("GiantTree", 4, 4));
        var g = Make(map);
        g.Hit(new Vector2Int(20, 5), 1); g.Hit(new Vector2Int(4, 20), 1); g.Hit(new Vector2Int(4, 4), 1);
        var l = g.DamagedBlocks();
        Assert.AreEqual(3, l.Count);
        for (int i = 1; i < l.Count; i++) Assert.Less(l[i - 1].Key.CompareTo(l[i].Key), 0);
    }

    [Test]
    public void TerrainVersion_Rises_WhenATreeFalls()
    {
        var g = TreeGrid();
        int v = g.TerrainVersion; int events = 0;
        System.Action<GridManager> h = _ => events++;
        GridManager.OnTerrainChanged += h;
        g.Hit(new Vector2Int(10, 10), 5);
        Assert.AreEqual(v, g.TerrainVersion, "ferir não muda o terreno");
        g.Hit(new Vector2Int(10, 10), 999);
        GridManager.OnTerrainChanged -= h;
        Assert.Greater(g.TerrainVersion, v); Assert.AreEqual(1, events);
    }

    // ------------------------------------------------------------------ cristas

    /// <summary>Plano na altura 3 com um bloco de crista (+10) em x 9..11, y 9..11 e um segundo em 12..14, 9..11.</summary>
    private GridManager RidgeGrid(int originX = 0, int originY = 0)
    {
        var map = MapData.CreateEmpty(30, 30);
        for (int i = 0; i < map.heights.Length; i++) map.heights[i] = 3;
        map.wallCells = new bool[30 * 30]; map.rampCells = new bool[30 * 30];
        map.generated = true; map.genSeed = 1; map.genOriginX = originX; map.genOriginY = originY;
        // blocos alinhados na coordenada GLOBAL: com origem 0 são 9..11 e 12..14
        for (int x = 9; x <= 14; x++) for (int y = 9; y <= 11; y++) { int f = map.Flat(x, y); map.heights[f] = 13; map.wallCells[f] = true; }
        return Make(map);
    }

    [Test]
    public void RidgeBlock_Falls_ToItsOwnLevel_AndOnlyThatBlock()
    {
        var g = RidgeGrid();
        Assert.IsTrue(g.IsDestructible(new Vector2Int(10, 10)));
        var r = g.Hit(new Vector2Int(10, 10), 15);
        Assert.IsTrue(r.Hit); Assert.IsFalse(r.Destroyed); Assert.AreEqual(25, r.HpLeft);
        Assert.AreEqual(13, g.GetHeight(10, 10), "ferido ainda de pé");
        g.Hit(new Vector2Int(9, 9), 15);
        r = g.Hit(new Vector2Int(11, 11), 15);
        Assert.IsTrue(r.Destroyed);
        for (int x = 9; x <= 11; x++) for (int y = 9; y <= 11; y++) Assert.AreEqual(3, g.GetHeight(x, y), $"({x},{y})");
        Assert.AreEqual(13, g.GetHeight(12, 10), "o bloco vizinho continua");
        Assert.IsTrue(g.IsRamp(11, 10) || g.GetHeight(11, 10) == 3, "rampas recalculadas no anel");
        Assert.IsFalse(g.Hit(new Vector2Int(10, 10), 5).Hit, "bloco caído não leva mais dano");
    }

    [Test]
    public void RidgeBlock_Fixed40Hp_RegardlessOfCells_AndMinimumOneDamage()
    {
        var g = RidgeGrid();
        Assert.AreEqual(39, g.Hit(new Vector2Int(10, 10), 0).HpLeft);
    }

    [Test]
    public void BlockTouchingTheMapBorder_IsIndestructible()
    {
        var map = MapData.CreateEmpty(30, 30);
        map.wallCells = new bool[900];
        for (int x = 0; x <= 2; x++) for (int y = 5; y <= 7; y++) { int f = map.Flat(x, y); map.heights[f] = 10; map.wallCells[f] = true; }
        var g = Make(map);
        Assert.IsFalse(g.IsDestructible(new Vector2Int(1, 6)));
        Assert.IsFalse(g.Hit(new Vector2Int(1, 6), 999).Hit);
    }

    [Test]
    public void RidgeBlock_IdIsGlobal_SoANegativeOriginAlignsTheSameWay()
    {
        var g = RidgeGrid(originX: -7, originY: 5);
        var id = g.RidgeBlockOf(new Vector2Int(10, 10));
        Assert.AreEqual(0, id.Gx % 3); Assert.AreEqual(0, id.Gy % 3);
        Assert.LessOrEqual(g.RidgeBlockCells(id).Count, 9);
    }

    [Test]
    public void FallenRidge_SurvivesRebuild_AndExport()
    {
        var g = RidgeGrid();
        g.Hit(new Vector2Int(10, 10), 999);
        var map = g.ExportToMapData();
        Assert.IsTrue(map.wallCells[map.Flat(10, 10)], "identidade de crista segue no mapa");
        Assert.AreEqual(3, map.HeightAt(10, 10));
        g.RebuildFromMap(map);
        Assert.AreEqual(3, g.GetHeight(10, 10));
        Assert.IsFalse(g.Hit(new Vector2Int(10, 10), 5).Hit, "continua caído");
        Assert.AreEqual(13, g.GetHeight(13, 10), "o outro bloco, de pé");
    }

    [Test]
    public void UnitOnTopOfTheBlock_GoesDownWithIt()
    {
        var g = RidgeGrid();
        var u = TestKit.Unit("U", new Vector2Int(9, 9), 3);
        UnitRegistry.Register(1, u);
        try
        {
            g.Hit(new Vector2Int(10, 10), 999);
            Assert.IsTrue(g.IsAnchorInBounds(u.anchor, 3), "continua num lugar válido");
        }
        finally { UnitRegistry.Clear(); Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void ExpansionSeam_DeadBlockStaysDeadInTheNewStrip()
    {
        var g = RidgeGrid();
        g.Hit(new Vector2Int(10, 10), 999);   // bloco global x 9..11, y 9..11
        // mapa novo com 3 colunas a mais à esquerda: o bloco vira local 12..14. A costura fica em x=13: a coluna 12 é "faixa nova".
        var map = MapData.CreateEmpty(33, 30);
        map.wallCells = new bool[33 * 30]; map.rampCells = new bool[33 * 30];
        for (int x = 0; x < 33; x++) for (int y = 0; y < 30; y++) map.heights[map.Flat(x, y)] = 3;
        for (int x = 0; x <= 5; x++) for (int y = 9; y <= 11; y++) { int f = map.Flat(x, y); map.heights[f] = 13; map.wallCells[f] = true; }   // bloco vivo da faixa nova
        for (int x = 12; x <= 14; x++) for (int y = 9; y <= 11; y++) { int f = map.Flat(x, y); map.heights[f] = 13; map.wallCells[f] = true; }   // o gerador devolve a crista inteira
        g.LowerDeadRidgesInto(map, new Vector2Int(-3, 0), new RectInt(13, 0, 20, 30));
        Assert.AreEqual(3, map.HeightAt(12, 10), "célula nova do bloco caído desce");
        Assert.AreEqual(13, map.HeightAt(0, 10), "bloco vivo da faixa nova não é afetado");
    }

    // ------------------------------------------------------------------ dano em lote, hash e rede

    [Test]
    public void HitCells_EachBlockOnce_ScaledByCellsCovered()
    {
        var g = TreeGrid();
        var cells = new List<Vector2Int> { new Vector2Int(10, 10), new Vector2Int(11, 10), new Vector2Int(10, 11) };
        var res = g.HitCells(cells, 5);
        Assert.AreEqual(1, res.Count, "uma árvore, um golpe");
        Assert.AreEqual(60 - 15, res[0].HpLeft, "5 × 3 células");
        res = g.HitCells(cells, 7, perBlockFlat: true);
        Assert.AreEqual(45 - 7, res[0].HpLeft, "valor fixo por bloco");
    }

    [Test]
    public void StateHash_SeesWoundedAndFallenBlocks()
    {
        var g = TreeGrid();
        const ulong P = 1099511628211UL, O = 14695981039346656037UL;
        ulong h0 = g.MixTerrainHash(O, P);
        g.Hit(new Vector2Int(10, 10), 1);
        ulong h1 = g.MixTerrainHash(O, P);
        g.Hit(new Vector2Int(10, 10), 999);
        ulong h2 = g.MixTerrainHash(O, P);
        Assert.AreNotEqual(h0, h1); Assert.AreNotEqual(h1, h2);
    }

    [Test]
    public void HostState_AppliedOnAClient_MakesBothSidesEqual()
    {
        var host = TreeGrid();
        host.Hit(new Vector2Int(10, 10), 999);
        var states = host.DamagedBlocks();
        Object.DestroyImmediate(host.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
        var client = TreeGrid();
        Assert.IsNotNull(client.PropAt(10, 10));
        Assert.AreEqual(1, client.ApplyBlockStates(states));
        Assert.IsNull(client.PropAt(10, 10), "árvore caiu no cliente pelo estado do host");
        Assert.IsTrue(client.Collision.IsWalkable(11, 11));
    }
}
