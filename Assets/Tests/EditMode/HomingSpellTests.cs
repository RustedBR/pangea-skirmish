using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>
/// Teleguiado com magias (2026-12-27, Marcus: "Teleguiado com magias não está funcionando"): o erro com uma carga abre o re-lançamento a partir de
/// onde a magia caiu, cada carga sai uma vez só, e a mira escolhe quem a magia afeta.
/// </summary>
public class HomingSpellTests
{
    private GridManager _grid;
    private readonly List<Unit> _units = new List<Unit>();
    private SpellField _field;
    private const int W = 56, H = 48;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning(); UnitRegistry.Clear(); SpellResolver.NoDodge = false; SpellResolver.DeferPushes = false;
        SpellResolver.WallBlocks.Clear(); SpellResolver.NextWallId = 0; _field = new SpellField(); SpellField.Current = _field;
    }

    [TearDown]
    public void TearDown()
    {
        SpellResolver.WallBlocks.Clear(); SpellResolver.PendingPushes.Clear(); UnitRegistry.Clear(); SpellField.Current = null;
        foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject);
        _units.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    private void Map(params PropPlacement[] props)
    {
        var map = MapData.CreateEmpty(W, H);
        for (int i = 0; i < map.heights.Length; i++) map.heights[i] = 3;
        map.props.AddRange(props);
        _grid = new GameObject("g").AddComponent<GridManager>();
        _grid.sourceMap = map; _grid.width = W; _grid.height = H; _grid.Build();
    }

    private Unit Put(string name, Vector2Int at, Team team, int intel = 6, int fp = 4, string weapon = "IronSword")
    {
        var u = new GameObject(name).AddComponent<Unit>();
        u.unitName = name; u.team = team; u.weaponId = weapon;
        u.stats = new UnitStatBlock { STR = 6, VIT = 6, DEX = 6, AGI = 3, INT = intel, WIS = 0, Footprint = fp }.ToAttributeStats();
        u.Init(_grid, at, Color.white, "");
        UnitRegistry.Register((uint)_units.Count + 1, u);
        _units.Add(u); u.currentHP = u.stats.MaxHP;
        return u;
    }

    private string Cast(Unit me, PlannedSpell ps) => string.Join("\n", SpellResolver.Resolve(me, ps, _units, _grid, _field));

    // uma carga só, magia de dano mirada num inimigo que está fora do alcance: é erro e deve guardar o ponto para refazer.
    [Test]
    public void TeleguiadoDeUmaCarga_ErroForaDoAlcance_GuardaPontoParaRefazer()
    {
        Map();
        var me = Put("maga", new Vector2Int(10, 10), Team.Player);
        var foe = Put("longe", new Vector2Int(40, 10), Team.Enemy);
        me.curveReady = true;   // uma carga (curveCharges = 0)
        var log = Cast(me, new PlannedSpell { SpellId = "Ember", TargetTile = foe.anchor, TargetUnit = foe });
        Assert.IsTrue(me.teleguiadoOrigin.HasValue, "o erro do Teleguiado deve guardar o ponto para o re-lançamento. log: " + log);
        // O ponto é onde a magia caiu (no limite do alcance), não onde o alvo está: senão refazer acertaria a qualquer distância.
        int fell = GridManager.FootprintGap(me.anchor, 4, me.teleguiadoOrigin.Value, 1), away = GridManager.FootprintGap(me.anchor, 4, foe.anchor, 4);
        Assert.Less(fell, away, "caiu antes do alvo"); Assert.LessOrEqual(fell, SpellResolver.ReachTo(me, SpellCatalog.Get("Ember"), foe) + 1, "dentro do alcance da magia");
        StringAssert.Contains("pode refazer", log); Assert.IsFalse(me.curveReady, "a carga foi gasta");
    }

    // com Eco, o re-lançamento que também erra não gasta a carga seguinte.
    [Test]
    public void RelançamentoQueErra_NaoGastaACargaSeguinte()
    {
        Map(); var me = Put("maga", new Vector2Int(10, 10), Team.Player); me.curveReady = true; me.curveCharges = 1;
        Cast(me, new PlannedSpell { SpellId = "Ember", TargetTile = new Vector2Int(18, 10) });
        Assert.IsTrue(me.curveReady); Assert.AreEqual(0, me.curveCharges, "o erro gastou uma");
        SpellResolver.NoDodge = true; try { Cast(me, new PlannedSpell { SpellId = "Ember", TargetTile = new Vector2Int(18, 20) }); } finally { SpellResolver.NoDodge = false; }
        Assert.IsTrue(me.curveReady, "a segunda carga continua");
    }

    // magia mirada no chão e esquivada por inteiro gasta a carga uma vez só.
    [Test]
    public void EsquivaDeMagiaNoChao_GastaACarga()
    {
        Map(); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var foe = Put("rival", new Vector2Int(18, 10), Team.Enemy);
        foe.stats.AGI = 40; foe.perfectDodges = 1; me.curveReady = true;
        var log = Cast(me, new PlannedSpell { SpellId = "Ember", TargetTile = foe.anchor });
        StringAssert.Contains("esquivou", log); Assert.IsTrue(me.teleguiadoOrigin.HasValue, log); Assert.IsFalse(me.curveReady, "gastou a carga");
    }

    // dois corpos no mesmo quadrado da mira: dano trava no inimigo, cura no aliado, em qualquer ordem da lista.
    [Test]
    public void MiraEntreAliadoEInimigo_EscolhePeloEfeito()
    {
        Map(); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var ally = Put("aliado", new Vector2Int(20, 10), Team.Player); var foe = Put("rival", new Vector2Int(24, 10), Team.Enemy);
        var tile = new Vector2Int(22, 10); Unit Pick(string id, params Unit[] order) => SpellResolver.UnderAim(SpellCatalog.Get(id), me, order, tile, 4);
        Assert.AreEqual(foe, Pick("Ember", me, ally, foe)); Assert.AreEqual(foe, Pick("Ember", foe, ally));
        Assert.AreEqual(ally, Pick("Balm", foe, ally)); Assert.AreEqual(ally, Pick("Ember", ally), "sem inimigo, vale quem está lá");
    }

    // sem clique, o re-lançamento volta no alvo; a área sai centrada na célula escolhida.
    [Test]
    public void MiraDoRelançamento_VoltaNoAlvo_ECentraNoCursor()
    {
        Map(); var me = Put("maga", new Vector2Int(10, 10), Team.Player); var foe = Put("rival", new Vector2Int(24, 10), Team.Enemy);
        const System.Reflection.BindingFlags S = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var aim = typeof(RoundManager).GetMethod("SpellAgainAim", S); var with = typeof(RoundManager).GetMethod("WithTarget", S);
        var locked = new PlannedSpell { SpellId = "Ember", TargetTile = foe.anchor, TargetUnit = foe };
        Assert.AreEqual(AttackShape.Center(foe.anchor, 4), (Vector2Int)aim.Invoke(null, new object[] { me, locked, new Vector2Int(20, 11) }));
        var cell = new Vector2Int(25, 12); var again = (PlannedSpell)with.Invoke(null, new object[] { me, new PlannedSpell { SpellId = "Explosion", TargetUnit = foe }, cell });
        Assert.AreEqual(cell, SpellResolver.AimCenter(me, again), "o meio da área e a célula clicada"); Assert.IsNull(again.TargetUnit);
    }

    // duas cargas (Eco 1), mesma situação: o erro guarda o ponto. 
    [Test]
    public void Controle_TeleguiadoComDuasCargas_ErroGuardaPonto()
    {
        Map();
        var me = Put("maga", new Vector2Int(10, 10), Team.Player);
        var foe = Put("longe", new Vector2Int(40, 10), Team.Enemy);
        me.curveReady = true; me.curveCharges = 1;
        var log = Cast(me, new PlannedSpell { SpellId = "Ember", TargetTile = foe.anchor, TargetUnit = foe });
        Assert.IsTrue(me.teleguiadoOrigin.HasValue, "controle com duas cargas. log: " + log);
    }

    // mirada no chão atrás de uma árvore: sem Teleguiado para nela; com ele contorna, acerta quem está lá e gasta a carga.
    [Test]
    public void MagiaNoChao_ContornaAArvore_EGastaACarga()
    {
        Map(new PropPlacement("GiantTree", 18, 18));
        var me = Put("maga", new Vector2Int(8, 18), Team.Player, 30); var foe = Put("rival", new Vector2Int(26, 18), Team.Enemy); foe.currentHP = 900;
        var ground = new PlannedSpell { SpellId = "Ember", TargetTile = foe.anchor };
        var trunk = SpellResolver.StopCell(me, ground, _grid); Assert.IsTrue(trunk.HasValue, "a árvore está no caminho");
        me.curveReady = true; Assert.IsFalse(SpellResolver.Homes(me, new PlannedSpell { SpellId = "Ember", TargetTile = trunk.Value - new Vector2Int(2, 2) }), "mirada na própria árvore ela não desvia");
        Assert.IsTrue(SpellResolver.Homes(me, ground)); Assert.AreEqual((foe.anchor, 4), SpellResolver.VisualAim(me, ground), "o desenho vai até o chão mirado");
        string log = Cast(me, ground); Assert.Less(foe.currentHP, 900, log); Assert.IsFalse(me.curveReady, "gastou a carga"); Assert.IsFalse(me.teleguiadoOrigin.HasValue, "acertou: nada a refazer");
        Assert.IsTrue(SpellResolver.StopCell(me, ground, _grid).HasValue, "a árvore continua de pé: a magia passou por fora");
        int life = foe.currentHP; log = Cast(me, ground); Assert.AreEqual(life, foe.currentHP, "sem carga a árvore segura: " + log);
    }

    // a prévia segue a mesma conta, e a segunda magia da fila já não é teleguiada.
    [Test]
    public void PreviaNoChao_ContornaSoComCarga()
    {
        Map(new PropPlacement("GiantTree", 18, 18));
        var me = Put("maga", new Vector2Int(8, 18), Team.Player, 30); var foe = Put("rival", new Vector2Int(26, 18), Team.Enemy);
        var bodies = PlanSimulator.BodiesAhead(me, _units, out int at); var def = SpellCatalog.Get("Ember");
        Assert.IsTrue(PlanSimulator.SpellAim(def, me, me.anchor, foe.anchor, -1, bodies, at, false).Held); Assert.IsFalse(PlanSimulator.SpellAim(def, me, me.anchor, foe.anchor, -1, bodies, at, true).Held);
    }
}
