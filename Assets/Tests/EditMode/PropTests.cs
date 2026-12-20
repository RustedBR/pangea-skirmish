using NUnit.Framework;
using UnityEngine;
using PangeaSkirmish;

/// <summary>Props de várias células da Floresta Primordial (2026-12-19): ocupação, bloqueio e cópia no mapa.</summary>
public class PropTests
{
    private const string LowId = "TestRoots";

    [OneTimeSetUp]
    public void RegisterLowProp() =>
        PropCatalog.Register(new PropDef { id = LowId, model = "GiantTree", sizeX = 3, sizeY = 2, block = PropBlock.Low });

    private static GridManager Grid(MapData map)
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.sourceMap = map;
        grid.width = map.width; grid.height = map.height;
        grid.Build();
        return grid;
    }

    private static void Destroy(GridManager grid)
    {
        var rig = GameObject.Find("GridRig");
        Object.DestroyImmediate(grid.gameObject);
        if (rig != null) Object.DestroyImmediate(rig);
    }

    [Test]
    public void HighProp_BlocksWalkAndShot()
    {
        var map = MapData.CreateEmpty(30, 30);
        map.props.Add(new PropPlacement("GiantTree", 10, 10));
        var grid = Grid(map);
        Assert.IsFalse(grid.Collision.IsWalkable(10, 10), "canto do footprint");
        Assert.IsFalse(grid.Collision.IsWalkable(13, 13), "outro canto (4×4)");
        Assert.IsTrue(grid.Collision.IsWalkable(14, 14), "fora do footprint");
        Assert.IsTrue(grid.BlocksShot(new Vector2Int(12, 12)));
        Assert.IsFalse(grid.IsAnchorInBounds(new Vector2Int(8, 8), 4), "corpo 4×4 pisando na árvore");
        Assert.IsTrue(grid.IsAnchorInBounds(new Vector2Int(4, 4), 4));
        Destroy(grid);
    }

    [Test]
    public void LowProp_BlocksWalkButNotShot_AndRotationSwapsSize()
    {
        var map = MapData.CreateEmpty(30, 30);
        map.props.Add(new PropPlacement(LowId, 5, 5, rot: 1));   // 3×2 girado = 2×3
        var grid = Grid(map);
        Assert.IsFalse(grid.Collision.IsWalkable(6, 7));
        Assert.IsTrue(grid.Collision.IsWalkable(7, 5), "giro 1 troca largura e profundidade");
        Assert.IsFalse(grid.BlocksShot(new Vector2Int(6, 7)), "raiz é baixa: o tiro passa");
        Assert.AreEqual(PropBlock.Low, grid.PropBlockAt(5, 5));
        Destroy(grid);
    }

    [Test]
    public void AddProp_RejectsOverlapAndOutOfBounds()
    {
        var grid = Grid(MapData.CreateEmpty(30, 30));
        Assert.IsTrue(grid.AddProp(new PropPlacement("GiantTree", 2, 2)));
        Assert.IsFalse(grid.AddProp(new PropPlacement("GiantTree", 5, 5)), "pisa na primeira");
        Assert.IsFalse(grid.AddProp(new PropPlacement("GiantTree", 27, 27)), "sai do mapa");
        Assert.IsFalse(grid.Collision.IsWalkable(3, 3));
        Destroy(grid);
    }

    [Test]
    public void Props_SurviveExportAndRebuildWithOffset()
    {
        var map = MapData.CreateEmpty(30, 30);
        map.props.Add(new PropPlacement("GiantTree", 10, 10));
        var grid = Grid(map);
        var exported = grid.ExportToMapData();
        Assert.AreEqual(1, exported.props.Count);
        var bigger = MapData.CreateEmpty(39, 30);
        bigger.props = grid.ExportProps(9, 0);   // como a expansão pela esquerda
        grid.RebuildFromMap(bigger);
        Assert.IsTrue(grid.Collision.IsWalkable(10, 10), "o lugar antigo ficou livre");
        Assert.IsFalse(grid.Collision.IsWalkable(19, 10), "a árvore andou junto com o mapa");
        grid.Collision.SyncFrom(grid);
        Assert.IsFalse(grid.Collision.IsWalkable(19, 10), "ressincronizar a colisão mantém o bloqueio");
        Destroy(grid);
    }

    [Test]
    public void ShotLine_HighPropBetween_Blocks_LowPropDoesNot()
    {
        var map = MapData.CreateEmpty(40, 40);
        map.props.Add(new PropPlacement("GiantTree", 15, 13));   // 15..18 × 13..16, no meio da reta
        map.props.Add(new PropPlacement(LowId, 15, 30));          // raiz 3×2 no meio de outra reta
        var grid = Grid(map);
        var from = new Vector2Int(5, 14); var to = new Vector2Int(26, 14);   // corpos 4×4 dos dois lados da árvore
        Assert.IsTrue(ShotLine.Blocked(grid, from, 4, to, 4).HasValue, "tronco alto no caminho");
        Assert.IsFalse(ShotLine.Blocked(grid, new Vector2Int(5, 29), 4, new Vector2Int(26, 29), 4).HasValue, "raiz baixa: passa por cima");
        Assert.IsFalse(ShotLine.Blocked(grid, new Vector2Int(5, 2), 4, new Vector2Int(26, 2), 4).HasValue, "reta livre acima da árvore");
        Destroy(grid);
    }

    [Test]
    public void ShotLine_IgnoresCellsInsideTheBodies()
    {
        // Um prop "colado" que só encosta nas células dos próprios corpos não conta (a reta sai do centro de cada um).
        bool Blocks(int x, int y) => x == 3 || x == 9;
        Assert.IsFalse(ShotLine.Blocked(Blocks, new Vector2Int(0, 0), 4, new Vector2Int(8, 0), 4).HasValue);
        Assert.IsTrue(ShotLine.Blocked((x, y) => x == 5, new Vector2Int(0, 0), 4, new Vector2Int(8, 0), 4).HasValue);
    }

    [Test]
    public void InsertLine_ShiftsPropsAfterTheLine()
    {
        var map = MapData.CreateEmpty(30, 30);
        map.props.Add(new PropPlacement("GiantTree", 10, 10));
        map.props.Add(new PropPlacement("GiantTree", 1, 1));
        var grid = Grid(map);
        var inserted = grid.InsertLine(column: true, index: 5, copyFrom: 4);
        Assert.AreEqual(11, inserted.props.Find(p => p.y == 10).x);
        Assert.AreEqual(1, inserted.props.Find(p => p.y == 1).x);
        Destroy(grid);
    }
}
