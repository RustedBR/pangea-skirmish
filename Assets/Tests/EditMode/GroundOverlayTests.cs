// GroundOverlayTests.cs — o desenho do chão sobrevive a uma recompilação com o jogo em Play (2026-12-20).
// O Editor.log tinha 959 mil NullReferenceException em GroundOverlay.LateUpdate: recompilar em Play zera os campos que não
// são serializados (_layers, _material, _grid) e o componente continua vivo, estourando a cada quadro.

using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class GroundOverlayTests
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

    private GroundOverlay MakeOverlay()
    {
        var map = MapData.CreateEmpty(24, 24);
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = map.width; _grid.height = map.height;
        _grid.Build();
        return GroundOverlay.For(_grid);
    }

    /// <summary>O que a recompilação em Play faz: os campos privados não serializados voltam a null.</summary>
    private static void SimulateDomainReload(GroundOverlay o)
    {
        var f = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (var name in new[] { "_layers", "_material", "_grid" })
            typeof(GroundOverlay).GetField(name, f).SetValue(o, null);
    }

    private static void LateUpdateOf(GroundOverlay o) =>
        typeof(GroundOverlay).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(o, null);

    [Test]
    public void LateUpdate_AfterAReload_RebuildsInsteadOfThrowing()
    {
        var o = MakeOverlay();
        SimulateDomainReload(o);
        Assert.DoesNotThrow(() => LateUpdateOf(o), "o quadro seguinte à recompilação não pode estourar");
        o.SetRegion(OverlayLayer.Zone, new List<Vector2Int> { new Vector2Int(3, 3), new Vector2Int(4, 3) }, Color.green, Color.white);
        Assert.AreEqual(2, o.CellCount(OverlayLayer.Zone), "e o desenho volta a funcionar");
    }

    [Test]
    public void EveryEntryPoint_AfterAReload_IsSafe()
    {
        var o = MakeOverlay();
        SimulateDomainReload(o);
        Assert.DoesNotThrow(() => o.Clear(OverlayLayer.Plan));
        SimulateDomainReload(o);
        Assert.DoesNotThrow(() => o.ClearAll());
        SimulateDomainReload(o);
        Assert.DoesNotThrow(() => o.AddFootprint(OverlayLayer.Preview, new Vector2Int(5, 5), 3, Color.red, Color.white));
        SimulateDomainReload(o);
        Assert.DoesNotThrow(() => o.Rebuild());
        SimulateDomainReload(o);
        Assert.AreEqual(0, o.CellCount(OverlayLayer.Highlight));
    }

    [Test]
    public void DestroyedGrid_DoesNotThrow()
    {
        var o = MakeOverlay();
        o.transform.SetParent(null, false);   // sem GridManager pai, como num objeto solto
        SimulateDomainReload(o);
        Assert.DoesNotThrow(() => LateUpdateOf(o));
        Assert.DoesNotThrow(() => o.Clear(OverlayLayer.Zone));
        Object.DestroyImmediate(o.gameObject);
    }

    // ------------------------------------------------------------------ células bloqueadas (2026-12-20)

    private GroundOverlay MakeOverlayWithTree()
    {
        var map = MapData.CreateEmpty(30, 30);
        map.props.Add(new PropPlacement("GiantTree", 10, 10));
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = map.width; _grid.height = map.height;
        _grid.Build();
        return GroundOverlay.For(_grid);
    }

    private static List<Vector2Int> Rect(int x0, int y0, int x1, int y1)
    {
        var l = new List<Vector2Int>();
        for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) l.Add(new Vector2Int(x, y));
        return l;
    }

    [Test]
    public void Blocked_PaintsTheTreeNextToTheZone_AndClearsWithIt()
    {
        var o = MakeOverlayWithTree();
        Assert.AreEqual(0, o.CellCount(OverlayLayer.Blocked));
        o.SetRegion(OverlayLayer.Zone, Rect(5, 8, 9, 13), Color.green, Color.white);
        Assert.Greater(o.CellCount(OverlayLayer.Blocked), 0, "a árvore encosta na zona");
        Assert.AreEqual(5 * 6, o.CellCount(OverlayLayer.Zone), "a zona não muda");
        o.Clear(OverlayLayer.Zone);
        Assert.AreEqual(0, o.CellCount(OverlayLayer.Blocked));
    }

    [Test]
    public void Blocked_NeverOverlapsTheZone_AndFarTreesAreNotPainted()
    {
        var o = MakeOverlayWithTree();
        o.SetRegion(OverlayLayer.Zone, Rect(10, 10, 13, 13), Color.green, Color.white);   // zona em cima da própria árvore
        Assert.AreEqual(0, o.CellCount(OverlayLayer.Blocked), "célula da zona nunca é bloqueio");
        o.SetRegion(OverlayLayer.Zone, Rect(0, 0, 2, 2), Color.green, Color.white);
        Assert.AreEqual(0, o.CellCount(OverlayLayer.Blocked), "árvore longe da zona não é pintada");
    }

    [Test]
    public void Blocked_Refreshes_WhenTheTreeFalls()
    {
        var o = MakeOverlayWithTree();
        o.SetRegion(OverlayLayer.Zone, Rect(5, 8, 9, 13), Color.green, Color.white);
        int before = o.CellCount(OverlayLayer.Blocked);
        Assert.Greater(before, 0);
        _grid.Hit(new Vector2Int(11, 11), 999);
        Assert.AreEqual(0, o.CellCount(OverlayLayer.Blocked), "sem árvore, sem bloqueio pintado");
    }
}
