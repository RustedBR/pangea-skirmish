// EarthRuleTests.cs — regras da Terra decididas pelo Marcus em 2026-12-26: Estilhaços, Espinhos, Tempestade de areia, Alcance e a fraqueza nova das cristas.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class EarthRuleTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); SpellResolver.NoDodge = false; _field = new SpellField(); }
    [TearDown]
    public void TearDown()
    {
        UnitRegistry.Clear(); SpellField.Current = null; foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }
    private void Map(System.Action<MapData> more = null)
    {
        var map = MapData.CreateEmpty(40, 40); more?.Invoke(map); _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = 40; _grid.height = 40; _grid.Build();
    }
    private Unit Put(string name, Vector2Int at, Team team, int intel = 6, string weapon = "IronSword")
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = weapon; u.stats = new UnitStatBlock { STR = 6, VIT = 6, DEX = 6, AGI = 3, INT = intel, WIS = 0 }.ToAttributeStats();
        u.Init(_grid, at, Color.white, CharacterSpriteCatalog.Default); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u); return u;
    }
    private static int Boost(SpellBoost b, int level) => SpellBoosts.WithLevel(0, b, level);

    [Test]
    public void Shards_JumpToWhoIsTouching_ForHalf_RoundedUp_AndOnlyTheTargetStops()
    {
        Map(); var me = Put("maga", new Vector2Int(8, 10), Team.Player); var foe = Put("alvo", new Vector2Int(16, 10), Team.Enemy); var near = Put("colado", new Vector2Int(16, 14), Team.Enemy); var far = Put("longe", new Vector2Int(16, 20), Team.Enemy); var friend = Put("amigo", new Vector2Int(20, 10), Team.Player);
        foreach (var u in _units) u.currentHP = u.stats.MaxHP; near.queue.Add(new QueuedAction { Type = ActionType.Move }); foe.queue.Add(new QueuedAction { Type = ActionType.Move }); int f = foe.currentHP, n = near.currentHP, l = far.currentHP, a = friend.currentHP;
        var ps = new PlannedSpell { SpellId = "StoneShard", Boosts = Boost(SpellBoost.Element, 1), TargetUnit = foe, TargetTile = foe.anchor }; Assert.AreEqual(0, ps.Def.area, "continua alvo único"); CollectionAssert.AreEqual(new[] { near }, SpellResolver.ShardNeighbours(me, ps.Def, foe, _units));
        string log = string.Join(" ", SpellResolver.Resolve(me, ps, _units, _grid, _field)); int hit = f - foe.currentHP; Assert.Greater(hit, 0, log); Assert.AreEqual((hit + 1) / 2, n - near.currentHP, log); Assert.AreEqual(l, far.currentHP); Assert.AreEqual(a, friend.currentHP, "o seu time não leva");
        Assert.AreEqual(0, foe.queue.Count, "o alvo perde o passo"); Assert.AreEqual(1, near.queue.Count, "o vizinho não");
        ps.Boosts = 0; n = near.currentHP; SpellResolver.Resolve(me, ps, _units, _grid, _field); Assert.AreEqual(n, near.currentHP, "sem o incremento, só o alvo");
    }

    [Test]
    public void Thorns_HurtWhoHitsUpClose_EvenWhenTheBarrierHoldsEverything()
    {
        Map(); var me = Put("tanque", new Vector2Int(14, 10), Team.Player); var foe = Put("fera", new Vector2Int(10, 10), Team.Enemy); var archer = Put("arqueiro", new Vector2Int(26, 10), Team.Enemy, 3, "ShortBow");
        me.stoneSkinRounds = 2; me.thornsDamage = 2; me.physBarrier = 999; int struck = 0, life = me.currentHP; BattleRng.Seed(11);
        for (int i = 0; i < 12; i++)
        {
            int before = foe.currentHP, wall = me.physBarrier; AttackResolver.ResolveAttack(foe, new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = me, TargetTile = me.anchor }, _units); bool landed = me.physBarrier < wall;
            Assert.AreEqual(landed ? 2 : 0, before - foe.currentHP, "leva só quando acerta"); if (landed) struck++; foe.currentHP = foe.stats.MaxHP;
        }
        Assert.Greater(struck, 0); Assert.AreEqual(life, me.currentHP, "a barreira segurou tudo");
        for (int i = 0; i < 6; i++) { int before = archer.currentHP; AttackResolver.ResolveAttack(archer, new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = me, TargetTile = me.anchor }, _units); Assert.AreEqual(before, archer.currentHP, "de longe, nada"); }
    }

    [Test]
    public void Sandstorm_MakesHalfOfEverythingMiss_ArrowOrSpell()
    {
        Map(); var me = Put("maga", new Vector2Int(6, 10), Team.Player); var foe = Put("alvo", new Vector2Int(24, 10), Team.Enemy); me.stats.INT = 30; SpellField.Current = _field; var z = new SpellZone { Kind = SpellEffect.ZoneSandstorm, TicksLeft = 99, Name = "areia" }; for (int x = 13; x < 18; x++) for (int y = 5; y < 18; y++) z.Cells.Add(new Vector2Int(x, y)); _field.Zones.Add(z);
        BattleRng.Seed(5); int miss = 0; const int N = 400; for (int i = 0; i < N; i++) { foe.currentHP = 9999; SpellResolver.Resolve(me, new PlannedSpell { SpellId = "ArcaneFlame", TargetUnit = foe, TargetTile = foe.anchor }, _units, _grid, _field); if (foe.currentHP == 9999) miss++; }
        Assert.That(miss, Is.InRange(N * 40 / 100, N * 60 / 100)); Assert.AreEqual(5000, SpellResolver.SandstormMiss); StringAssert.Contains("50%", SpellCatalog.Get("Sandstorm").description);
    }

    [Test]
    public void Range_AddsTwoCellsPerLevel_InTheGameAndInTheSimulator([Values("Ember", "WaterJet", "StoneShard", "Magma", "Sandstorm")] string id, [Values(1, 3)] int level)
    {
        Map(); var u = Put("maga", new Vector2Int(8, 10), Team.Player); var s = SpellCatalog.Get(id); var far = SpellBoosts.Apply(s, Boost(SpellBoost.Range, level)); Assert.AreEqual(SpellResolver.Reach(u, s) + 2 * level, SpellResolver.Reach(u, far)); Assert.AreEqual(2 * level, far.rangeCells); Assert.AreEqual(s.range, far.range);
        StringAssert.Contains("+2 células", SpellBoosts.Desc(s, SpellBoost.Range));
    }

    [Test]
    public void Stone_AirTriples_EarthMends_AndFireThenWaterCracks()
    {
        int heat = 0; Assert.AreEqual(9, BlockElements.Stone(3, new[] { SpellElement.Air }, ref heat)); Assert.AreEqual(-3, BlockElements.Stone(3, new[] { SpellElement.Earth }, ref heat)); Assert.AreEqual(3, BlockElements.Stone(3, null, ref heat)); Assert.AreEqual(0, heat);
        Assert.AreEqual(3, BlockElements.Stone(3, new[] { SpellElement.Fire }, ref heat)); Assert.AreEqual(1, heat); Assert.AreEqual(3, BlockElements.Stone(3, new[] { SpellElement.Fire }, ref heat), "fogo de novo não racha"); Assert.AreEqual(9, BlockElements.Stone(3, new[] { SpellElement.Water }, ref heat)); Assert.AreEqual(0, heat, "gastou o choque");
        Assert.AreEqual(3, BlockElements.Stone(3, new[] { SpellElement.Water }, ref heat)); Assert.AreEqual(9, BlockElements.Stone(3, new[] { SpellElement.Fire, SpellElement.Air }, ref heat)); Assert.AreEqual(3, BlockElements.Stone(3, new[] { SpellElement.Fire, SpellElement.Water }, ref heat), "vapor não é choque");
    }

    [Test]
    public void Ridge_RemembersTheHeat_UntilTheRoundEnds_AndTheHashSeesIt()
    {
        Map(m => { for (int i = 0; i < m.heights.Length; i++) m.heights[i] = 3; m.wallCells = new bool[1600]; m.rampCells = new bool[1600]; m.generated = true; m.genSeed = 1; for (int x = 15; x <= 17; x++) for (int y = 9; y <= 11; y++) { int f = m.Flat(x, y); m.heights[f] = 13; m.wallCells[f] = true; } });
        var c = new Vector2Int(15, 10); const ulong P = 1099511628211UL, O = 14695981039346656037UL; Assert.AreEqual(18, _grid.Hit(c, 2, new[] { SpellElement.Fire }).HpLeft); ulong hot = _grid.MixTerrainHash(O, P); Assert.AreEqual(6, _grid.GuessHits(new[] { c }, 2, new[] { SpellElement.Water })[0].Damage, "a mira já conta o choque"); Assert.AreEqual(hot, _grid.MixTerrainHash(O, P), "mirar não muda nada");
        _grid.BurnTick(); Assert.AreNotEqual(hot, _grid.MixTerrainHash(O, P)); Assert.AreEqual(16, _grid.Hit(c, 2, new[] { SpellElement.Water }).HpLeft, "esfriou no fim do round"); Assert.AreEqual(10, _grid.Hit(c, 2, new[] { SpellElement.Fire }).HpLeft);
    }
}
