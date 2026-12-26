// WalkRouteTests.cs — o melhor caminho de uma andada, o ritmo próprio de cada corpo e a IA de multidão (2026-12-25).

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class WalkRouteTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>();

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); }

    [TearDown]
    public void TearDown()
    {
        UnitRegistry.Clear();
        foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject);
        _units.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    private void Map(params PropPlacement[] props)
    {
        var map = MapData.CreateEmpty(40, 40); foreach (var p in props) map.props.Add(p);
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = 40; _grid.height = 40; _grid.Build();
    }

    private Unit Put(string name, Vector2Int at, Team team, string weapon = "IronSword")
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = weapon;
        u.stats = new UnitStatBlock { STR = 3, VIT = 3, DEX = 3, AGI = 3, INT = 2, WIS = 2 }.ToAttributeStats();
        u.Init(_grid, at, Color.white, CharacterSpriteCatalog.Default); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u);
        return u;
    }

    private List<(Unit, Vector2Int)> Others(Unit me) => _units.Where(o => o != me).Select(o => (o, o.anchor)).ToList();

    [Test]
    public void GoesAroundABody_InsteadOfThroughIt()
    {
        Map();
        var me = Put("eu", new Vector2Int(10, 20), Team.Player); Put("amigo", new Vector2Int(16, 20), Team.Player);
        var to = new Vector2Int(23, 20); var others = Others(me);
        var r = WalkRoute.Best(me, me.anchor, to, 16, _grid, others);
        Assert.IsNotNull(r); Assert.AreEqual(to, r[r.Count - 1]); Assert.LessOrEqual(r.Count, 16);
        var prev = me.anchor;
        foreach (var c in r) { Assert.IsTrue(WalkRoute.Fits(me, c, me.anchor, others), $"passa por dentro em {c}"); Assert.AreEqual(1, ReachSearch.Chebyshev(prev, c)); prev = c; }
    }

    [Test]
    public void NeverTakesMoreStepsThanTheAction()
    {
        Map();
        var me = Put("eu", new Vector2Int(10, 20), Team.Player);
        for (int y = 8; y <= 32; y += 4) Put("muro" + y, new Vector2Int(16, y), Team.Player);
        var r = WalkRoute.Best(me, me.anchor, new Vector2Int(23, 20), 13, _grid, Others(me));
        Assert.IsNotNull(r); Assert.AreEqual(13, r.Count, "sem desvio que caiba: o mais curto, e para no contato");
    }

    [Test]
    public void TakenDestination_EndsAtTheNearestFreeSpot()
    {
        Map();
        var me = Put("eu", new Vector2Int(6, 20), Team.Player); var there = Put("amigo", new Vector2Int(18, 20), Team.Player); var others = Others(me);
        var r = WalkRoute.Nearest(me, me.anchor, there.anchor, 4, 14, _grid, others);
        Assert.IsNotNull(r); var end = r[r.Count - 1];
        Assert.IsTrue(WalkRoute.Fits(me, end, me.anchor, others)); Assert.LessOrEqual(ReachSearch.Chebyshev(end, there.anchor), 3); Assert.LessOrEqual(r.Count, 14);
    }

    [Test]
    public void AvoidsBrushingAnEnemysReach()
    {
        Map();
        var me = Put("eu", new Vector2Int(6, 20), Team.Player); var foe = Put("rival", new Vector2Int(14, 25), Team.Enemy);
        int range = foe.OpportunityRange; Assert.IsTrue(foe.CanReact(ReactionKind.CounterAttack), "o rival pode golpear");
        var r = WalkRoute.Best(me, me.anchor, new Vector2Int(22, 20), 18, _grid, Others(me));
        Assert.IsNotNull(r);
        foreach (var c in r) Assert.Greater(GridManager.FootprintGap(c, 4, foe.anchor, 4), range, $"entrou no alcance em {c}");
    }

    [Test]
    public void DoesNotSqueeze_WhenAWideWayFits()
    {
        // Duas árvores com um vão de 3 casas entre elas: o corpo 4×4 só passa espremido; por fora há espaço.
        Map(new PropPlacement("GiantTree", 18, 14), new PropPlacement("GiantTree", 18, 21));
        var me = Put("eu", new Vector2Int(12, 18), Team.Player); var to = new Vector2Int(24, 18);
        var narrow = _grid.GetMoveRoute(me.anchor, to, 4);
        Assert.IsTrue(narrow.Any(c => _grid.IsSqueezedAnchor(c, 4)), "o mais curto se espreme");
        var r = WalkRoute.Best(me, me.anchor, to, 20, _grid, Others(me));
        Assert.IsNotNull(r); Assert.IsFalse(r.Any(c => _grid.IsSqueezedAnchor(c, 4)));
        Assert.AreEqual(1, _grid.MoveGaps(me.anchor, to, 4)); Assert.AreEqual(0, _grid.MoveGaps(me.anchor, to, 4, 20), "por fora não custa ação");
        Assert.IsNull(WalkRoute.Best(me, me.anchor, to, 12, _grid, Others(me)), "sem passos para contornar: quem chama se espreme");
        var sim = new SimTerrain(_grid); Assert.AreEqual(1, sim.MoveGaps(me.anchor, to, 4)); Assert.AreEqual(0, sim.MoveGaps(me.anchor, to, 4, 20)); Assert.AreEqual(_grid.MoveGaps(me.anchor, to, 4, 12), sim.MoveGaps(me.anchor, to, 4, 12), "jogo e simulador cobram igual");
    }

    [Test]
    public void GrazingARock_WalksAround_WithoutAnExtraAction()
    {
        // O caso do print (2026-12-25): o caminho apertado cabe no movimento e o largo passa dele por 1 ou 2 casas.
        Map(new PropPlacement("GiantTree", 18, 14), new PropPlacement("GiantTree", 18, 21));
        var me = Put("eu", new Vector2Int(12, 18), Team.Player); var to = new Vector2Int(24, 18); var sim = new SimTerrain(_grid);
        int wide = _grid.GetRoute(me.anchor, to, 4, 40).Count, step = wide - 2;
        Assert.GreaterOrEqual(step, 12, "o destino está ao alcance"); Assert.AreEqual(1, _grid.MoveGaps(me.anchor, to, 4), "o mais curto se espreme");
        Assert.AreEqual(0, _grid.MoveGaps(me.anchor, to, 4, step), "contorna sem custar outra ação"); Assert.AreEqual(0, sim.MoveGaps(me.anchor, to, 4, step), "o simulador cobra igual");
        var r = WalkRoute.Best(me, me.anchor, to, WalkRoute.Limit(step, 4), _grid, Others(me));
        Assert.AreEqual(wide, r.Count); Assert.IsFalse(r.Any(c => _grid.IsSqueezedAnchor(c, 4)));
        Assert.AreEqual(19, WalkRoute.Limit(15, 4)); Assert.AreEqual(1, WalkRoute.Limit(1, 4), "na lama não há folga");
    }

    [Test]
    public void Arrow_StopsAtTheTree_AndTheHomingOneGoesAround()
    {
        Map(new PropPlacement("GiantTree", 18, 18), new PropPlacement("Stump", 18, 30));
        var me = Put("arqueira", new Vector2Int(8, 18), Team.Player, "LongBow"); var foe = Put("rival", new Vector2Int(26, 18), Team.Enemy);
        var atk = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = foe, TargetTile = foe.anchor };
        var (stop, curved) = AttackResolver.ShotStop(me, atk, _units); Assert.IsTrue(stop.HasValue); Assert.IsFalse(curved); Assert.AreEqual("GiantTree", _grid.PropAt(stop.Value.x, stop.Value.y).id, "o desenho para no que a regra segura");
        int life = foe.currentHP; string log = AttackResolver.ResolveAttack(me, atk, _units); Assert.AreEqual(life, foe.currentHP, log); StringAssert.Contains("parou", log);
        me.curveReady = true; Assert.IsTrue(AttackResolver.ShotStop(me, atk, _units).curved, "Teleguiado: passa ao lado");
        me.curveReady = false; me.anchor = new Vector2Int(8, 30); foe.anchor = new Vector2Int(26, 30); Assert.IsFalse(AttackResolver.ShotStop(me, atk, _units).stop.HasValue, "toco é baixo: o tiro passa por cima");
        me.anchor = new Vector2Int(8, 18); foe.anchor = new Vector2Int(26, 18);
        var ps = new PlannedSpell { SpellId = "Ember", TargetUnit = foe, TargetTile = foe.anchor }; Assert.AreEqual((stop.Value, 1), SpellResolver.VisualAim(me, ps), "a magia também para no tronco");
        // Teleguiado vale também para magia à distância (2026-12-26): contorna a árvore, acerta e gasta a carga.
        me.stats.INT = 30; life = foe.currentHP; string held = string.Join(" ", SpellResolver.Resolve(me, ps, _units, _grid, null)); Assert.AreEqual(life, foe.currentHP, held);
        me.curveReady = true; Assert.IsTrue(SpellResolver.Homes(me, ps)); Assert.AreEqual((foe.anchor, 4), SpellResolver.VisualAim(me, ps), "teleguiada: o desenho vai até o alvo");
        string hit = string.Join(" ", SpellResolver.Resolve(me, ps, _units, _grid, null)); Assert.Less(foe.currentHP, life, hit); Assert.IsFalse(me.curveReady, "gastou o Teleguiado");
        // O re-lançamento e o re-tiro voltam do ponto do erro: a árvore entre os dois não segura.
        var again = ps; again.TargetUnit = null; again.TargetTile = foe.anchor; foe.currentHP = life = 900; SpellResolver.NoDodge = true;
        try { hit = string.Join(" ", SpellResolver.Resolve(me, again, _units, _grid, null)); } finally { SpellResolver.NoDodge = false; }
        Assert.Less(foe.currentHP, life, hit); life = foe.currentHP; me.stats.DEX = 30; me.teleguiadoOrigin = foe.anchor;
        log = AttackResolver.ResolveHitAgain(me, foe.anchor + new Vector2Int(1, 1), _units); Assert.Less(foe.currentHP, life, log);
    }

    [Test]
    public void HomingArrow_HeadsTheWrongWay_ThenTurnsToTheTarget()
    {
        Vector3 from = Vector3.zero, wrong = new Vector3(10, 0, 0), via = new Vector3(12, 0, 4.5f), to = new Vector3(20, 0, 0);
        Assert.Less((ActionFx.HomingPoint(from, wrong, via, to, 0f) - from).magnitude, 1e-3f); Assert.Less((ActionFx.HomingPoint(from, wrong, via, to, 1f) - to).magnitude, 1e-3f, "chega no alvo");
        Assert.Less(Mathf.Abs(ActionFx.HomingPoint(from, wrong, via, to, 0.25f).z), 1.2f, "começa indo para o lugar errado"); Assert.Greater(ActionFx.HomingPoint(from, wrong, via, to, 0.7f).z, 3.5f, "e contorna");
        var prev = from; for (int i = 1; i <= 100; i++) { var p = ActionFx.HomingPoint(from, wrong, via, to, i / 100f); Assert.Less((p - prev).magnitude, 1f, "sem saltos"); prev = p; }
        Assert.AreEqual(0.1f, RoundManager.SlowFor(0.13f, 1f), 1e-3f); Assert.AreEqual(0.15f, RoundManager.SlowFor(5f, 0.15f), 1e-3f, "nunca acelera quem já está lento");
    }

    [Test]
    public void NestedRoutines_DoNotWasteFrames()
    {
        System.Collections.IEnumerator Empty() { yield break; }
        System.Collections.IEnumerator Inner() { yield return Empty(); yield return null; yield return Empty(); }
        System.Collections.IEnumerator Outer() { for (int i = 0; i < 50; i++) yield return Empty(); yield return Inner(); yield return new WaitForSecondsRealtime(0f); }
        var f = Flow.Smooth(Outer()); int frames = 0; object last = null; while (f.MoveNext()) { frames++; last = f.Current; }
        Assert.AreEqual(2, frames, "só esperam o null e o WaitForSecondsRealtime"); Assert.IsInstanceOf<WaitForSecondsRealtime>(last);
    }

    private static List<(int at, int who, int cell)> Order(List<Walker> ws, float total) { WalkClock.SetPace(ws, total); return WalkClock.Order(ws); }

    [Test]
    public void EachBodyKeepsItsOwnPace_InOneFixedOrder()
    {
        Map();
        var a = Put("rápido", new Vector2Int(5, 5), Team.Player); var b = Put("lento", new Vector2Int(5, 15), Team.Player);
        var fast = WalkClock.Make(a, a.anchor, new Vector2Int(15, 5)); fast.Dur = 1.2f;
        var slow = WalkClock.Make(b, b.anchor, new Vector2Int(15, 15)); slow.Dur = 4f;
        var o = Order(new List<Walker> { fast, slow }, 4f);
        Assert.AreEqual(20, o.Count); Assert.AreEqual(1140, o.Last(e => e.who == 0).at, "o rápido chega no tempo dele"); Assert.AreEqual(3800, o.Last(e => e.who == 1).at);
        for (int i = 1; i < o.Count; i++) Assert.LessOrEqual(o[i - 1].at, o[i].at);
        CollectionAssert.AreEqual(Enumerable.Range(0, 10), o.Where(e => e.who == 1).Select(e => e.cell));
        fast.ChainedOut = true; WalkClock.SetPace(new List<Walker> { fast, slow }, 4f);
        Assert.IsFalse(fast.Unbraked, "sobra tempo demais: para e espera, não corre no lugar");
        slow.Dur = 1.5f; WalkClock.SetPace(new List<Walker> { fast, slow }, 1.5f);
        Assert.IsTrue(fast.Unbraked, "quase junto: estica um pouco e emenda na próxima");
    }
}
