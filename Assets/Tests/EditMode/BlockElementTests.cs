// BlockElementTests.cs — vida, fraqueza, cura e fogo nos objetos do cenário (2026-12-24, regra do Marcus).

using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class BlockElementTests
{
    private static readonly SpellElement[] Fire = { SpellElement.Fire }, Water = { SpellElement.Water }, Earth = { SpellElement.Earth }, Air = { SpellElement.Air }, Magic = { SpellElement.Magic };
    private const ulong P = 1099511628211UL, O = 14695981039346656037UL;

    [SetUp] public void SetUp() => TestKit.LoadTuning();

    [TearDown]
    public void TearDown()
    {
        foreach (var g in Object.FindObjectsByType<GridManager>(FindObjectsSortMode.None)) Object.DestroyImmediate(g.gameObject);
        var rig = GameObject.Find("GridRig");
        if (rig != null) Object.DestroyImmediate(rig);
    }

    private static GridManager With(params PropPlacement[] props)
    {
        var map = MapData.CreateEmpty(40, 40);
        map.props.AddRange(props);
        var g = new GameObject("g").AddComponent<GridManager>();
        g.sourceMap = map; g.width = 40; g.height = 40; g.Build();
        return g;
    }

    private static readonly Vector2Int At = new Vector2Int(10, 10);

    [TestCase("GiantTree", 30)] [TestCase("HollowTree", 40)] [TestCase("FallenLog", 20)] [TestCase("Stump", 18)] [TestCase("EdgeRoots", 16)]
    [TestCase("MossBoulder", 40)] [TestCase("MossRock", 28)] [TestCase("SmallRock", 10)]
    public void Life_IsHalfOfTheTable(string id, int hp) => Assert.AreEqual(hp, PropCatalog.Get(id).hp);

    [Test]
    public void Weakness_Triples_Resistance_Heals_TheRestIsNormal()
    {
        var g = With(new PropPlacement("GiantTree", 10, 10));
        Assert.AreEqual(30 - 2 * 3, g.Hit(At, 2, Fire).HpLeft, "fogo em madeira: triplo");
        var r = g.Hit(At, 4, Water);
        Assert.IsTrue(r.Cured); Assert.AreEqual(4, r.Healed); Assert.AreEqual(28, r.HpLeft, "água cura madeira");
        r = g.Hit(At, 50, Water);
        Assert.AreEqual(30, r.HpLeft, "não passa da vida cheia"); Assert.AreEqual(2, r.Healed);
        Assert.AreEqual(27, g.Hit(At, 3, Magic).HpLeft, "arcano: normal");
        Assert.AreEqual(24, g.Hit(At, 3).HpLeft, "arma: normal");
    }

    [Test]
    public void Stone_IsWeakToEarth_AndFireOrAirHealIt()
    {
        var g = With(new PropPlacement("MossBoulder", 10, 10));
        Assert.AreEqual(40 - 9, g.Hit(At, 3, Earth).HpLeft);
        Assert.AreEqual(33, g.Hit(At, 2, Air).HpLeft);
        var r = g.Hit(At, 2, Fire);
        Assert.AreEqual(35, r.HpLeft); Assert.IsFalse(r.Burning, "pedra não queima");
    }

    [Test]
    public void TwoElements_OneWeaknessIsEnough()
    {
        Assert.AreEqual(12, BlockElements.Signed(4, new[] { SpellElement.Water, SpellElement.Fire }, Fire, Water));
        Assert.AreEqual(-4, BlockElements.Signed(4, new[] { SpellElement.Water, SpellElement.Magic }, Fire, Water));
        Assert.AreEqual(3, BlockElements.Signed(0, Fire, Fire, Water), "mínimo 1, triplicado");
    }

    [Test]
    public void Wood_Burns3Rounds_ThenStops()
    {
        var g = With(new PropPlacement("GiantTree", 10, 10));
        Assert.IsTrue(g.Hit(At, 1, Fire).Burning);
        var left = new List<int>();
        for (int i = 0; i < 5; i++) foreach (var r in g.BurnTick()) left.Add(r.HpLeft);
        CollectionAssert.AreEqual(new[] { 24, 21, 18 }, left, "27 − 3 por round, três rounds");
    }

    [Test]
    public void Water_PutsTheFireOut_AndABurnedTreeOpensTheWay()
    {
        var g = With(new PropPlacement("GiantTree", 10, 10), new PropPlacement("FallenLog", 20, 20));
        g.Hit(At, 1, Fire); g.Hit(At, 1, Water);
        Assert.AreEqual(0, g.BurnTick().Count, "apagou");
        var log = new Vector2Int(21, 21);
        g.Hit(log, 5, Fire);   // 20 − 15 = 5
        g.BurnTick();          // 2
        var r = g.BurnTick();
        Assert.IsTrue(r[0].Destroyed); Assert.IsNull(g.PropAt(21, 21)); Assert.IsTrue(g.Collision.IsWalkable(21, 21));
        Assert.AreEqual(0, g.BurnTick().Count);
    }

    [Test]
    public void FireInAnArea_TakesTheFernAway_WaterDoesNot()
    {
        var g = With(new PropPlacement("Fern", 10, 10));
        var cells = new List<Vector2Int> { At };
        g.HitCells(cells, 5, true, Water); Assert.IsNotNull(g.PropAt(10, 10));
        g.HitCells(cells, 5, true, Fire); Assert.IsNull(g.PropAt(10, 10));
    }

    [Test]
    public void Fire_IsInTheHash_AndTravelsToAClient()
    {
        var host = With(new PropPlacement("GiantTree", 10, 10));
        host.Hit(At, 1, Fire);
        ulong burning = host.MixTerrainHash(O, P);
        var hp = host.DamagedBlocks(); var burn = hp.ConvertAll(k => new KeyValuePair<BlockId, int>(k.Key, host.BurnRoundsLeft(k.Key)));
        TearDown();
        var client = With(new PropPlacement("GiantTree", 10, 10));
        client.Hit(At, 3);   // mesma vida (27), sem fogo
        Assert.AreNotEqual(burning, client.MixTerrainHash(O, P), "o fogo muda o hash");
        client.ApplyBlockStates(hp); client.ApplyBurnStates(burn);
        Assert.AreEqual(burning, client.MixTerrainHash(O, P));
    }
}
