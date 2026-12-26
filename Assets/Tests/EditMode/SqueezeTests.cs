// SqueezeTests.cs — espremer: corpo N×N passa por vão de N−1, +1 tick por vão (2026-12-20).

using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class SqueezeTests
{
    private GridManager _grid;
    private bool _flag;

    [SetUp]
    public void SetUp() { TestKit.LoadTuning(); _flag = Tuning.Get().squeezeEnabled; }

    [TearDown]
    public void TearDown()
    {
        Tuning.Get().squeezeEnabled = _flag;
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        _grid = null;
        var rig = GameObject.Find("GridRig");
        if (rig != null) Object.DestroyImmediate(rig);
    }

    /// <summary>Mapa 40×40 com um muro de props (y 10..15) de ponta a ponta e um vão de <paramref name="gap"/> células em x=20.</summary>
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

    [Test]
    public void FlagOff_NothingChanges_FourByFourCannotCrossAThreeWideGap()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = false;
        Assert.IsNull(g.GetMoveRoute(new Vector2Int(19, 5), new Vector2Int(19, 20), 4));
        Assert.AreEqual(0, g.MoveGaps(new Vector2Int(19, 5), new Vector2Int(19, 20), 4));
        Assert.AreEqual(SqueezeRule.FitNo, g.MoveFit(new Vector2Int(19, 12), 4));
    }

    [Test]
    public void FourByFour_CrossesAThreeWideGap_PayingOneGap()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = true;
        Assert.IsTrue(g.IsSqueezedAnchor(new Vector2Int(19, 12), 4), "no meio do vão o corpo está espremido");
        var r = g.GetMoveRoute(new Vector2Int(19, 5), new Vector2Int(19, 20), 4);
        Assert.IsNotNull(r);
        Assert.AreEqual(new Vector2Int(19, 20), r[r.Count - 1]);
        Assert.AreEqual(1, g.MoveGaps(new Vector2Int(19, 5), new Vector2Int(19, 20), 4), "uma corrida seguida de espremidos = 1 vão");
    }

    [Test]
    public void TwoWideGap_StopsEveryone_ButTheOneByOneAndTwoByTwo()
    {
        var g = WallWithGap(2);
        Tuning.Get().squeezeEnabled = true;
        Assert.IsNull(g.GetMoveRoute(new Vector2Int(19, 5), new Vector2Int(19, 20), 4), "4×4 vira 3×3: não cabe em 2");
        var r2 = g.GetMoveRoute(new Vector2Int(19, 5), new Vector2Int(19, 20), 2);
        Assert.IsNotNull(r2, "2×2 vira 1×1: cabe");
    }

    [Test]
    public void TwoByTwo_CrossesAOneWideGap()
    {
        var g = WallWithGap(1);
        Tuning.Get().squeezeEnabled = true;
        Assert.IsNotNull(g.GetMoveRoute(new Vector2Int(19, 5), new Vector2Int(19, 20), 2));
        Assert.AreEqual(1, g.MoveGaps(new Vector2Int(19, 5), new Vector2Int(19, 20), 2));
    }

    [Test]
    public void OneByOne_NeverSqueezes_AndPaysNothing()
    {
        var g = WallWithGap(1);
        Tuning.Get().squeezeEnabled = true;
        Assert.AreEqual(0, g.MoveGaps(new Vector2Int(20, 5), new Vector2Int(20, 20), 1));
        Assert.AreEqual(SqueezeRule.FitFull, g.MoveFit(new Vector2Int(20, 12), 1));
        Assert.AreEqual(SqueezeRule.FitNo, g.MoveFit(new Vector2Int(5, 12), 1), "dentro do muro não cabe nem 1×1");
    }

    [Test]
    public void SqueezedAnchor_IsAPassThrough_NeverADestination()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = true;
        Assert.IsNull(g.GetMoveRoute(new Vector2Int(19, 5), new Vector2Int(19, 12), 4), "parar espremido não vale");
        var reach = g.GetMoveDistances(new Vector2Int(19, 8), 12, 4);
        Assert.IsFalse(reach.ContainsKey(new Vector2Int(19, 12)), "âncora espremida não é destino");
        Assert.IsTrue(reach.ContainsKey(new Vector2Int(19, 17)), "mas o outro lado do vão é alcançável");
    }

    [Test]
    public void StrictRoute_StaysStrict()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = true;
        Assert.IsNull(g.GetRoute(new Vector2Int(19, 5), new Vector2Int(19, 20), 4), "GetRoute (esquiva, guarda, dash) não espreme");
    }

    [Test]
    public void ARealCliff_IsNotSqueezable()
    {
        var map = MapData.CreateEmpty(30, 30);
        for (int x = 0; x < 30; x++) for (int y = 10; y < 30; y++) map.heights[map.Flat(x, y)] = 5;   // degrau de 5 > maxStepClimb
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = 30; _grid.height = 30;
        _grid.Build();
        Tuning.Get().squeezeEnabled = true;
        Assert.AreEqual(SqueezeRule.FitNo, _grid.MoveFit(new Vector2Int(10, 8), 4), "meio corpo no alto e meio embaixo: penhasco, não vão");
    }

    [Test]
    public void ReachDistances_GoThroughTheGap_WhenOn()
    {
        var g = WallWithGap(3);
        Tuning.Get().squeezeEnabled = false;
        var off = g.GetReachableAnchorDistances(new Vector2Int(19, 8), 12, 4);
        Assert.IsFalse(off.ContainsKey(new Vector2Int(19, 17)));
        Tuning.Get().squeezeEnabled = true;
        var on = g.GetReachableAnchorDistances(new Vector2Int(19, 8), 12, 4);
        Assert.IsTrue(on.ContainsKey(new Vector2Int(19, 17)));
    }

    [Test]
    public void GapCount_TwoSeparateGapsCostTwo()
    {
        var route = new List<Vector2Int> { new Vector2Int(0, 1), new Vector2Int(0, 2), new Vector2Int(0, 3), new Vector2Int(0, 4), new Vector2Int(0, 5) };
        var sq = new HashSet<Vector2Int> { new Vector2Int(0, 1), new Vector2Int(0, 2), new Vector2Int(0, 4) };
        Assert.AreEqual(2, SqueezeRule.CountGaps(route, sq.Contains));
        Assert.AreEqual(1, SqueezeRule.CountGaps(route.GetRange(0, 3), sq.Contains));
        Assert.AreEqual(4, SqueezeRule.MoveTicks(2, 2));
    }

    [Test]
    public void PathFit_WithNoSqueezedCells_EqualsThePlainPath()
    {
        var rnd = new System.Random(7);
        for (int t = 0; t < 40; t++)
        {
            var blocked = new bool[16, 16];
            for (int i = 0; i < 40; i++) blocked[rnd.Next(16), rnd.Next(16)] = true;
            blocked[1, 1] = false; blocked[14, 14] = false;
            System.Func<Vector2Int, bool> ok = a => a.x >= 0 && a.y >= 0 && a.x < 16 && a.y < 16 && !blocked[a.x, a.y];
            var plain = ReachSearch.Path(new Vector2Int(1, 1), new Vector2Int(14, 14), ok, (a, b) => true);
            var fit = ReachSearch.PathFit(new Vector2Int(1, 1), new Vector2Int(14, 14), a => ok(a) ? 1 : 0, (a, ca, b, cb) => true);
            Assert.AreEqual(plain == null, fit == null, $"caso {t}");
            if (plain != null) CollectionAssert.AreEqual(plain, fit, $"caso {t}: mesma rota");
        }
    }
}
