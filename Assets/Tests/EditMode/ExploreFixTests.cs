// ExploreFixTests.cs — correções da revisão das PRs 139-142 (2026-12-27): mira da exploração, borda do mapa, Rastro de fogo e objetos no estado.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class ExploreFixTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field;

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); SpellResolver.NoDodge = false; _field = new SpellField(); }
    [TearDown]
    public void TearDown()
    {
        UnitRegistry.Clear(); SpellField.Current = null; foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear();
        DropGrid();
    }
    private void DropGrid() { if (_grid != null) Object.DestroyImmediate(_grid.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig); }
    private void Map(System.Action<MapData> more = null)
    {
        var map = MapData.CreateEmpty(40, 40); more?.Invoke(map); _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = 40; _grid.height = 40; _grid.Build();
    }
    private Unit Put(string name, Vector2Int at, Team team)
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = "IronSword"; u.stats = new UnitStatBlock { STR = 6, VIT = 6, DEX = 6, AGI = 3, INT = 6, WIS = 6 }.ToAttributeStats();
        u.Init(_grid, at, Color.white, CharacterSpriteCatalog.Default); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u); return u;
    }

    [Test]
    public void SpellTarget_AndSpellClicked_AreInverse([Values(1, 2, 3, 4, 6)] int fp, [Values(false, true)] bool moves)
    {
        var cell = new Vector2Int(17, 9);
        Assert.AreEqual(cell, ExploreRules.SpellClicked(ExploreRules.SpellTarget(cell, fp, moves), fp, moves));
    }

    private const PlacementSync.DescentChoice Down = PlacementSync.DescentChoice.Descend, Camp = PlacementSync.DescentChoice.Rest,
        Back = PlacementSync.DescentChoice.Retreat, Waiting = PlacementSync.DescentChoice.None;

    [Test]
    public void DescentVote_WaitsForEveryonePresent_AndTheMajorityDecides()
    {
        Assert.AreEqual(Waiting, ExploreRules.DescentTally(new[] { Back, Waiting }), "falta um presente");
        Assert.AreEqual(Waiting, ExploreRules.DescentTally(new PlacementSync.DescentChoice[0]), "ninguém presente: nada se decide");
        Assert.AreEqual(Back, ExploreRules.DescentTally(new[] { Back }), "quem ficou decide sozinho");
        Assert.AreEqual(Back, ExploreRules.DescentTally(new[] { Back, Back, Down }));
        Assert.AreEqual(Camp, ExploreRules.DescentTally(new[] { Camp, Back }), "empate: acampar antes de recuar");
        Assert.AreEqual(Down, ExploreRules.DescentTally(new[] { Down, Back }), "empate: descer antes de tudo");
        Assert.AreEqual(Down, ExploreRules.DescentTally(new[] { Down, Camp, Back }));
    }

    [Test]
    public void DashClickedOnTheEdge_AimsInsideTheMap()
    {
        Assert.AreEqual(new Vector2Int(0, 0), ExploreRules.Clamp(ExploreRules.SpellTarget(new Vector2Int(0, 0), 4, true), 4, 40, 40));
        Assert.AreEqual(new Vector2Int(36, 4), ExploreRules.Clamp(ExploreRules.SpellTarget(new Vector2Int(39, 5), 4, true), 4, 40, 40));
        Assert.AreEqual(new Vector2Int(10, 12), ExploreRules.Clamp(new Vector2Int(10, 12), 4, 40, 40), "no meio do mapa nada muda");
    }

    [Test]
    public void FireTrail_StaysInTheMiddleOfTheExplosion()
    {
        Map(); var me = Put("maga", new Vector2Int(8, 10), Team.Player); int fp = me.stats.Footprint;
        var tile = new Vector2Int(18, 10); var center = tile + new Vector2Int(fp / 2, fp / 2);
        var ps = new PlannedSpell { SpellId = "Explosion", Boosts = SpellBoosts.WithLevel(0, SpellBoost.Element, 1), TargetTile = tile };
        SpellResolver.Resolve(me, ps, _units, _grid, _field);
        var trail = _field.Zones.Single(z => z.Name == "Rastro de fogo");
        Assert.AreEqual(center, trail.Cells.Single(), "a lava fica no centro da explosão, não na âncora do alvo");

        me.ownerId = BeastAI.OwnerId; me.aiTier = 1;   // o simulador só segue o plano dado de quem é fera
        var s = SimState.Capture(new List<Unit> { me }, null, 1, 1);
        var plan = new SimPlan().Begin(s, 0, s.Units[0].Posture);
        Assert.IsTrue(plan.CanAddSpell(ps.SpellId, ps.Boosts, -1, tile), "preparação: sem Mana para a magia no simulador");
        plan.AddSpell(ps.SpellId, ps.Boosts, -1, tile);
        var run = SimExecutor.Start(s, new[] { plan }, OpponentPolicySet.Default(s));
        SimZone lava = default; bool found = false;
        while (!found && run.Step())
            for (int i = 0; i < s.Field.Count; i++) if (s.Field.Zones[i].Kind == SpellEffect.ZoneLava) { lava = s.Field.Zones[i]; found = true; break; }
        Assert.IsTrue(found, "o simulador também deixa o rastro");
        Assert.AreEqual(center, new Vector2Int(lava.X0, lava.Y0), "simulador igual ao jogo");
    }

    [Test]
    public void HostState_CarriesTheMapObjects_EvenBeforeTheMapGrows()
    {
        var at = new Vector2Int(20, 20);
        Map(m => m.props.Add(new PropPlacement("Fern", at.x, at.y)));
        Assume.That(_grid.PropAt(at.x, at.y), Is.Not.Null);
        _grid.HitCells(new HashSet<Vector2Int> { at }, 1, elements: new[] { SpellElement.Fire });   // a samambaia queima sem virar bloco ferido
        Assert.IsNull(_grid.PropAt(at.x, at.y));
        var state = BattleSnapshot.Capture(_units, _grid, _field);
        Assert.IsTrue(state.hasProps);

        DropGrid(); Map(m => m.props.Add(new PropPlacement("Fern", at.x, at.y)));   // quem reconecta: mapa do começo
        BattleSnapshot.Apply(state, _units, _grid, _field);
        Assert.IsNull(_grid.PropAt(at.x, at.y), "a samambaia queimada não volta em quem reconecta");
    }
}
