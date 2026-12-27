// HighGroundTests.cs: terreno alto no jogo inteiro (Marcus, 2026-12-26): alcance e dano com sinal, a forma da arma, objetos do pé ao topo, magias, golpe de
// oportunidade, a fera embaixo da parede, a prévia e o simulador da IA com o mesmo resultado do jogo.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class HighGroundTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field; private StatFormulas _f;
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);
    private const int W = 60, H = 40;

    [SetUp]
    public void SetUp()
    {
        var t = TestKit.LoadTuning(); UnitRegistry.Clear(); RuntimeMultiplayerSession.IsMultiplayer = false; SpellResolver.NoDodge = false; SpellResolver.DeferPushes = false; SpellResolver.WallBlocks.Clear(); SpellResolver.NextWallId = 0;
        _field = new SpellField(); SpellField.Current = _field; BattleRng.Seed(7);
        _f = JsonUtility.FromJson<StatFormulas>(JsonUtility.ToJson(t.statFormulas)); _f.baseHitChance = 1f; _f.critPerDEX = 0f; _f.damageVariance = 0f; _f.dodgePerAGI = 0f; _f.armorPerVIT = 0f; _f.magicResistPerWIS = 0; AttributeStats.Formulas = _f;   // sem sorte nem defesa: o que muda é só a altura
    }

    [TearDown]
    public void TearDown()
    {
        TestKit.LoadTuning(); SpellResolver.WallBlocks.Clear(); SpellResolver.PendingPushes.Clear(); UnitRegistry.Clear(); SpellField.Current = null; BattleRng.Reset(); AttackResolver.AimLock = null; Clear();
    }

    private void Clear()
    {
        foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear(); if (_grid != null) Object.DestroyImmediate(_grid.gameObject); var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    private void Map(System.Func<int, int, int> height = null, params PropPlacement[] props)
    {
        var map = MapData.CreateEmpty(W, H); for (int x = 0; x < W; x++) for (int y = 0; y < H; y++) map.heights[map.Flat(x, y)] = height != null ? height(x, y) : 3; map.props.AddRange(props);
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = W; _grid.height = H; _grid.Build();
    }
    /// <summary>Baixada (0), plano (3), plataforma (6) e mesa (9), lado a lado.</summary>
    private static int Shelves(int x, int y) => 3 * (x / 15);

    private Unit Put(string name, Vector2Int at, Team team, string weapon = "IronSword", int intel = 6, int fp = 4, int vit = 60)
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = team; u.weaponId = weapon; u.stats = new UnitStatBlock { STR = 6, VIT = vit, DEX = 6, AGI = 3, INT = intel, WIS = 6, Footprint = fp }.ToAttributeStats();
        u.Init(_grid, at, Color.white, ""); UnitRegistry.Register((uint)_units.Count + 1, u); _units.Add(u); u.currentHP = u.stats.MaxHP; u.currentMana = u.stats.MaxMana; u.currentStamina = u.stats.MaxStamina; u.stats.ArmorPhys = u.stats.ArmorMag = 0; u.remainingReactions = 0; return u;
    }
    private void Raise(Unit me, params Vector2Int[] at) => SpellResolver.Resolve(me, new PlannedSpell { SpellId = "Rampart", TargetTile = at[0], WallAct = (int)WallAct.Pillars, Pieces = at.ToList() }, _units, _grid, _field);
    private static int Gap(Unit a, Unit b) => GridManager.FootprintGap(a.anchor, a.stats.Footprint, b.anchor, b.stats.Footprint);
    private int Strike(Unit me, PlannedAttack atk, Unit foe) { int hp = foe.currentHP; me.swingVertical = atk.Vertical; AttackResolver.ResolveAttack(me, AttackResolver.ClampIfOutOfRange(me, atk), _units); int got = hp - foe.currentHP; foe.currentHP = foe.stats.MaxHP; return got; }
    private static PlannedAttack At(Unit t) => new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = t, TargetTile = t.anchor };
    private static PlannedAttack At(Vector2Int c) => new PlannedAttack { Mode = AttackMode.Tile, TargetTile = c };
    private SimState Sim() => SimState.Capture(_units, _grid, 1, 1);

    // ------------------------------------------------------------------ contas

    [Test]
    public void Levels_AreSymmetric_AndTwoLevelsAreNothing()
    {
        for (int a = -20; a <= 20; a++) for (int b = -20; b <= 20; b++) Assert.AreEqual(-HighGround.Levels(b, a), HighGround.Levels(a, b));
        Assert.AreEqual(0, HighGround.Levels(5, 3)); Assert.AreEqual(0, HighGround.Levels(3, 5)); Assert.AreEqual(1, HighGround.Levels(6, 3)); Assert.AreEqual(-1, HighGround.Levels(3, 6)); Assert.AreEqual(3, HighGround.Levels(12, 3));
        Assert.GreaterOrEqual(HighGround.MaxSteps, HighGround.Levels(9 + 10, 0), "Muralha de INT alta sobre a mesa contra a baixada");
    }

    [Test]
    public void Tables_OfReachAndDamage()
    {
        int[] Row(int reach) => Enumerable.Range(0, 4).Select(s => HighGround.Range(reach, false, s)).ToArray();
        CollectionAssert.AreEqual(new[] { 6, 4, 2, 1 }, Row(6)); CollectionAssert.AreEqual(new[] { 7, 5, 3, 1 }, Row(7)); CollectionAssert.AreEqual(new[] { 8, 6, 4, 2 }, Row(8));
        for (int r = 1; r <= 10; r++) for (int s = 0; s <= 6; s++) { Assert.AreEqual(Mathf.Max(1, r - 2 * s), HighGround.Range(r, false, s)); Assert.AreEqual(HighGround.Range(r, false, s), HighGround.Range(r, false, -s), "o corpo a corpo perde igual dos dois lados"); }
        for (int s = -6; s <= 6; s++) Assert.AreEqual(26 + s, HighGround.Range(26, true, s)); Assert.AreEqual(1, HighGround.Range(2, true, -6), "nunca menos de 1");
        Assert.AreEqual(0, HighGround.Damage(0, -3)); Assert.AreEqual(1, HighGround.Damage(1, -3)); Assert.AreEqual(2, HighGround.Damage(5, -3)); Assert.AreEqual(7, HighGround.Damage(5, 2)); Assert.AreEqual(5, HighGround.Damage(5, 0));
        Assert.AreEqual("", HighGround.Note(true, 0)); Assert.AreEqual(" · 2 patamares abaixo: −2 de dano, −4 de alcance", HighGround.Note(false, -2)); Assert.AreEqual(" · 1 patamar acima: +1 de alcance", HighGround.Note(true, 1, false));
    }

    [Test]
    public void Weapons_ReachByTheirKind_AndADulledMindStillCounts()
    {
        Map(Shelves); var sword = Put("espada", V(48, 10), Team.Player); var bow = Put("arco", V(48, 20), Team.Player, "LongBow"); int b = bow.EffectiveAttackRange;
        Vector2Int low = V(4, 10), plain = V(18, 10), shelf = V(33, 10), mesa = V(48, 10);
        Assert.AreEqual(7, sword.RangeTo(mesa, V(48, 2), 4)); Assert.AreEqual(5, sword.RangeTo(mesa, shelf, 4)); Assert.AreEqual(3, sword.RangeTo(mesa, plain, 4)); Assert.AreEqual(1, sword.RangeTo(mesa, low, 4)); Assert.AreEqual(1, sword.RangeTo(low, mesa, 4)); Assert.AreEqual(5, sword.RangeTo(low, plain, 4));
        Assert.AreEqual(b + 3, bow.RangeTo(mesa, low, 4)); Assert.AreEqual(b - 3, bow.RangeTo(low, mesa, 4)); Assert.AreEqual(b, bow.RangeTo(low, V(4, 30), 4));
        bow.currentMana = 0; Assert.IsTrue(bow.IsDulled); int d = bow.EffectiveAttackRange; Assert.Less(d, b); Assert.AreEqual(d - 3, bow.RangeTo(low, mesa, 4), "embotado primeiro, altura depois");
        Assert.AreEqual(Mathf.Max(1, sword.OpportunityRange - 2), sword.OpportunityRangeTo(shelf, 4)); Assert.AreEqual(sword.OpportunityRange, sword.OpportunityRangeTo(V(48, 20), 4));
    }

    // ------------------------------------------------------------------ golpe

    [Test]
    public void Damage_ShiftsOnePerStep_WithAnyWeapon([Values("IronSword", "LongBow")] string weapon)
    {
        Map(Shelves); var me = Put("eu", V(4, 10), Team.Player, weapon); var foe = Put("alvo", V(4, 20), Team.Enemy, vit: 1); foe.stats.VIT = 0; me.stats.DEX = me.stats.STR = 20;
        int Hit(Vector2Int a, Vector2Int b) { me.TeleportTo(a); foe.TeleportTo(b); return Raw(me, foe); }
        int flat = Hit(V(4, 10), V(4, 14)); Assert.Greater(flat, 4);
        foreach (int x in new[] { 11, 26, 41 })   // colado no degrau, nos dois sentidos
        { Assert.AreEqual(flat - 1, Hit(V(x, 10), V(x + 4, 10)), $"de baixo em x {x}"); Assert.AreEqual(flat + 1, Hit(V(x + 4, 10), V(x, 10)), $"de cima em x {x}"); }
    }
    /// <summary>Dano de um golpe no alvo, sem deixar a vida acabar.</summary>
    private int Raw(Unit me, Unit foe) { foe.currentHP = 9999; int hp = foe.currentHP; AttackResolver.ResolveAttack(me, At(foe), _units); return hp - foe.currentHP; }

    [Test]
    public void Damage_FromBelow_IsNeverLessThanOne_ButABlockStillHoldsEverything()
    {
        Map((x, y) => x >= 20 ? 12 : 3); var me = Put("eu", V(16, 10), Team.Player); var foe = Put("alvo", V(20, 10), Team.Enemy, vit: 0); me.stats.STR = 0; me.stats.WeaponDamage = 1; me.stats.TileBonus = 0;
        Assert.AreEqual(-3, HighGround.Levels(me, foe)); Assert.AreEqual(1, Raw(me, foe)); foe.blockFlat = 50; Assert.AreEqual(0, Raw(me, foe));
    }

    /// <summary>1.3.1: quem estava na casa ganha pela altura perdia o tiro, porque a conferência da hora do golpe media sem ela.</summary>
    [Test]
    public void HighArcher_ShotInTheExtraBand_ReallyLands()
    {
        Map((x, y) => x < 12 ? 9 : 3); var bow = Put("arco", V(4, 10), Team.Player, "LongBow"); var foe = Put("alvo", V(20, 10), Team.Enemy); int r = bow.EffectiveAttackRange; foe.TeleportTo(V(4 + 3 + r + 1, 10));
        Assert.AreEqual(r + 1, Gap(bow, foe)); Assert.IsFalse(AttackResolver.ClampIfOutOfRange(bow, At(foe)).Clamped); Assert.IsTrue(AttackResolver.WillHit(bow, At(foe), _units)); Assert.Greater(Strike(bow, At(foe), foe), 0); Assert.AreSame(foe, AttackResolver.FindTargetInRange(bow, _units));
        foe.TeleportTo(V(4 + 3 + r + 5, 10)); Assert.IsTrue(AttackResolver.ClampIfOutOfRange(bow, At(foe)).Clamped); Assert.IsNull(AttackResolver.FindTargetInRange(bow, _units)); Assert.AreEqual(0, Strike(bow, At(foe), foe));
    }

    /// <summary>1.3.3: o ponto cortado era medido de novo com outra altura e o golpe sumia. Vale também para objeto, crista e Muralha no caminho.</summary>
    [Test]
    public void ClampedAim_IsAlwaysAccepted([Values("IronSword", "LongBow")] string weapon)
    {
        Map(Shelves, new PropPlacement("MossBoulder", 20, 10), new PropPlacement("GiantTree", 36, 22), new PropPlacement("Stump", 50, 10)); var mage = Put("maga", V(22, 30), Team.Player, intel: 12); Raise(mage, V(26, 20), V(26, 24)); Assert.AreEqual(2, SpellResolver.WallBlocks.Count);
        var me = Put("eu", V(4, 10), Team.Player, weapon); var T = new SimTerrain(_grid); int r = me.EffectiveAttackRange, cut = 0;
        foreach (var from in new[] { V(4, 10), V(18, 14), V(33, 18), V(48, 14), V(26, 20), V(20, 10) })
        {
            Assert.IsTrue(_grid.Stands(from, 4), $"{from}");
            for (int x = 0; x < W; x += 2) for (int y = 0; y < H; y += 2)
            {
                var q = AttackResolver.ClampAim(me, from, V(x, y)); int g = GridManager.FootprintGap(from, 4, q, 1); if (q != V(x, y)) cut++;
                Assert.LessOrEqual(g, me.AimRangeTo(from, q), $"de {from} para ({x},{y}) caiu em {q}"); Assert.AreEqual(q, T.ClampAim(from, 4, r, me.IsRanged, V(x, y)));
            }
        }
        Assert.Greater(cut, 0);
    }

    [Test]
    public void Blade_DoesNotClipWhoIsOnTheLedge()
    {
        foreach (int high in new[] { 9, 3 })
        {
            Map((x, y) => x >= 22 ? high : 3); var me = Put("eu", V(12, 10), Team.Player, "IronAxe"); var foe = Put("alvo", V(22, 10), Team.Enemy); Assert.AreEqual(7, Gap(me, foe)); int tried = 0;
            for (int x = 17; x <= 21; x++)
            {
                var aim = At(V(x, 12)); if (AttackShape.TilesOn(AttackResolver.CellsFor(me, aim.TargetTile), foe.anchor, 4) <= 0) continue; tried++; bool pre = AttackResolver.Preview(me, me.anchor, aim.TargetTile, true, _units).Count > 0;
                Assert.AreEqual(high == 3, pre, $"prévia em {x}, alto {high}"); Assert.AreEqual(high == 3, Strike(me, aim, foe) > 0, $"golpe em {x}, alto {high}"); Assert.AreEqual(high == 3, AttackResolver.WillHit(me, aim, _units));
            }
            Assert.Greater(tried, 0); if (high == 9) { me.TeleportTo(V(16, 10)); Assert.Greater(Strike(me, At(foe), foe), 0, "a 3 casas, com 2 patamares, alcança"); }
            Clear();
        }
    }

    [TestCase(0, 8)] [TestCase(8, 9)] [TestCase(16, 10)]
    public void Wall_IsHitFromItsFoot_AtFullReach_ButNotWhoIsOnIt(int intel, int height)
    {
        Map(); var mage = Put("maga", V(24, 20), Team.Enemy, intel: intel); Raise(mage, V(24, 20)); var b = SpellResolver.WallBlocks.Single(); Assert.AreEqual(3 + height, _grid.GetHeight(24, 20)); Assert.AreEqual(4, _grid.WallUnder(mage.anchor, 4) / 4);
        var me = Put("eu", V(14, 20), Team.Player); Assert.AreEqual(7, me.AimRangeTo(me.anchor, V(24, 21)), "do pé, alcance cheio"); Assert.AreEqual(height >= 9 ? 1 : 3, me.RangeTo(me.anchor, mage)); Assert.AreEqual(7, mage.AimRangeTo(mage.anchor, V(26, 21)), "do alto dela também");
        int hp = b.hp, life = mage.currentHP; Assert.AreEqual(7, GridManager.FootprintGap(me.anchor, 4, V(24, 21), 1)); Assert.AreEqual(0, Strike(me, At(V(24, 21)), mage), "quem está em cima não leva"); Assert.AreEqual(life, mage.currentHP); Assert.Less(b.hp, hp, "a parede leva");
        me.TeleportTo(V(20, 20)); Assert.Greater(Strike(me, At(mage), mage), 0, "colado sempre alcança");
    }

    [Test]
    public void OnAProp_TheTopIsTheLevel()
    {
        Map(null, new PropPlacement("MossBoulder", 20, 10), new PropPlacement("Stump", 34, 10)); var me = Put("eu", V(20, 10), Team.Player); var foe = Put("alvo", V(27, 10), Team.Enemy); Assert.AreEqual(2, HighGround.Levels(me, foe)); Assert.AreEqual(-2, HighGround.Levels(foe, me)); Assert.AreEqual(3, me.RangeTo(me.anchor, foe));
        Assert.AreEqual(7, foe.AimRangeTo(foe.anchor, V(22, 11)), "quem bate no pedregulho mira nele do pé ao topo"); me.TeleportTo(V(34, 10)); Assert.AreEqual(1, HighGround.Levels(me, foe)); Assert.AreEqual(HighGround.Levels(me, foe), Sim().Shared.Terrain.HighLevels(me.anchor, 4, foe.anchor, 4));
    }

    [Test]
    public void HitAgain_OnTheLedge_WithReachOne_Lands()
    {
        Map((x, y) => x >= 20 ? 12 : 3); var me = Put("eu", V(16, 10), Team.Player); var foe = Put("alvo", V(20, 10), Team.Enemy); var mid = AttackShape.Center(foe.anchor, 4); Assert.AreEqual(1, me.RangeTo(me.anchor, foe)); Assert.AreEqual(3, GridManager.FootprintGap(me.anchor, 4, mid, 1));
        Assert.IsTrue(AttackResolver.CanAim(me, mid, _units)); int hp = foe.currentHP; AttackResolver.ResolveHitAgain(me, mid, _units); Assert.Less(foe.currentHP, hp); foe.TeleportTo(V(24, 10)); Assert.IsFalse(AttackResolver.CanAim(me, AttackShape.Center(foe.anchor, 4), _units));
    }

    /// <summary>Golpe em célula que derruba o que sustenta o alvo: patamar e caminho são os de antes da queda, como no simulador. O arco atira por cima da outra Muralha porque ele estava no alto.</summary>
    [Test]
    public void TileStrike_ThatBringsTheWallDown_CountsFromWhereHeWas([Values("IronSword", "LongBow")] string weapon)
    {
        bool bow = weapon == "LongBow"; Map(); var foe = Put("alvo", V(28, 12), Team.Enemy, intel: 17); Raise(foe, V(28, 16)); if (bow) Raise(foe, V(20, 16)); foe.TeleportTo(V(28, 16)); Assert.AreEqual(16, _grid.WallUnder(foe.anchor, 4)); _grid.WallAt(28, 16).hp = _grid.WallAt(28, 16).zone.Hp = 1; var me = Put("eu", V(bow ? 12 : 24, 16), Team.Player, weapon); me.stats.STR = me.stats.DEX = 14; int blocks = SpellResolver.WallBlocks.Count;
        var aim = V(30, 18); Assert.IsTrue(AttackResolver.WillHit(me, At(aim), _units)); var s = Sim(); var p = new SimPlan().Begin(s, 1, s.Units[1].Posture); p.AddAttack(AttackMode.Tile, -1, aim, false, false, false); var idle = new SimPlan().Begin(s, 0, s.Units[0].Posture); idle.AddWait(1); var opp = OpponentPolicySet.Default(s); opp.FixedPlans[1] = p; opp.FixedPlans[0] = idle; var o = new SimOutcome(); SimExecutor.RunRound(s, null, opp, o, 1);
        string log = AttackResolver.ResolveAttack(me, At(aim), _units); Assert.AreEqual(blocks - 1, SpellResolver.WallBlocks.Count, log); Assert.AreEqual(V(28, 16), foe.anchor); Assert.Greater(foe.physDamageTaken, 0, log); Assert.AreEqual(foe.physDamageTaken * 100, o.DmgTaken[0], 1, log);
    }

    // ------------------------------------------------------------------ magias

    [Test]
    public void Spells_AimedFromFar_FeelTheHeight_TheOthersDoNot()
    {
        Map(Shelves); var me = Put("maga", V(33, 10), Team.Player, "WoodenStaff", 10); var foe = Put("alvo", V(18, 10), Team.Enemy, vit: 1); var s = SpellCatalog.Get("Ember"); int r = SpellResolver.Reach(me, s);
        int Hurt(Vector2Int a, Vector2Int b) { me.TeleportTo(a); foe.TeleportTo(b); foe.currentHP = 9999; SpellResolver.Resolve(me, new PlannedSpell { SpellId = "Ember", TargetUnit = foe, TargetTile = foe.anchor }, _units, _grid, _field); return 9999 - foe.currentHP; }
        Assert.AreEqual(r + 1, SpellResolver.ReachTo(me, s, V(33, 10), V(18, 10), 4)); Assert.AreEqual(r - 2, SpellResolver.ReachTo(me, s, V(4, 10), V(33, 10), 4)); int flat = Hurt(V(33, 10), V(33, 16)); Assert.Greater(flat, 4); Assert.AreEqual(flat + 1, Hurt(V(30, 10), V(24, 10))); Assert.AreEqual(flat - 1, Hurt(V(24, 10), V(30, 10)));
        foreach (var id in new[] { "Rampart", "Leap", "WindStep" }) { var d = SpellCatalog.Get(id); Assert.IsFalse(SpellResolver.UsesHeight(d), id); Assert.AreEqual(SpellResolver.Reach(me, d), SpellResolver.ReachTo(me, d, V(4, 10), V(48, 10), 4), id); }
        var balm = SpellCatalog.Get("Balm"); Assert.IsTrue(SpellResolver.UsesHeight(balm)); me.TeleportTo(V(4, 10)); foe.TeleportTo(V(48, 10)); var c = AttackShape.Center(foe.anchor, 4); var q = SpellResolver.ClampToReach(me, balm, c); Assert.AreNotEqual(c, q); Assert.LessOrEqual(GridManager.FootprintGap(me.anchor, 4, q, 1), SpellResolver.AimReachTo(me, balm, me.anchor, q));
    }

    [Test]
    public void LavaTick_IsTheSameOnAnyLevel()
    {
        Map(Shelves); var me = Put("maga", V(33, 10), Team.Player, "WoodenStaff", 10); var foe = Put("alvo", V(24, 10), Team.Enemy); int Tick(Vector2Int a) { me.TeleportTo(a); _field = new SpellField(); SpellField.Current = _field; SpellResolver.Resolve(me, new PlannedSpell { SpellId = "Magma", TargetUnit = foe, TargetTile = foe.anchor }, _units, _grid, _field); int hp = foe.currentHP; SpellResolver.TickEffects(_units, _field); int got = hp - foe.currentHP; foe.currentHP = foe.stats.MaxHP; foe.burningTicks = 0; foreach (var z in _field.Zones) foreach (var g in z.Visuals) Object.DestroyImmediate(g); return got; }
        int flat = Tick(V(18, 10)); Assert.Greater(flat, 0); Assert.AreEqual(flat, Tick(V(31, 10))); Assert.AreEqual(flat, Tick(V(10, 10)));
    }

    // ------------------------------------------------------------------ golpe de oportunidade

    [Test]
    public void Opportunity_LeavingByClimbing_Provokes_ComingCloserNever()
    {
        // Rampa de 3 a 6 em x 24..27: quem sobe se afastando cruza o alcance (9 no plano, 7 com 1 patamar) antes.
        Map((x, y) => x < 24 ? 3 : x < 27 ? 3 + (x - 23) : 6); var foe = Put("fera", V(12, 10), Team.Enemy, "WoodenSword"); var me = Put("eu", V(20, 10), Team.Player); Assert.AreEqual(9, foe.OpportunityRange);
        bool Out(Vector2Int a, Vector2Int b) => HighGround.Leaves(GridManager.FootprintGap(a, 4, foe.anchor, 4), foe.OpportunityRangeTo(a, 4), GridManager.FootprintGap(b, 4, foe.anchor, 4), foe.OpportunityRangeTo(b, 4));
        int left = -1; for (int x = 16; x < 32; x++) if (Out(V(x, 10), V(x + 1, 10))) { Assert.AreEqual(-1, left, "sai uma vez só"); left = x; } Assert.AreEqual(-1, HighGround.Levels(foe.Grid, foe.anchor, 4, V(left + 1, 10), 4)); Assert.Less(GridManager.FootprintGap(V(left + 1, 10), 4, foe.anchor, 4), 10, "no plano ainda estaria ao alcance");
        for (int x = 32; x > 16; x--) Assert.IsFalse(Out(V(x, 10), V(x - 1, 10)), "aproximar nunca provoca"); Assert.IsFalse(HighGround.Leaves(1, 1, 1, 1)); Assert.IsFalse(HighGround.Leaves(9, 9, 8, 7), "mais perto, mesmo com o alcance dele encolhendo"); Assert.IsTrue(HighGround.Leaves(1, 1, 2, 1));
        // O simulador para a andada no mesmo lugar.
        foe.ownerId = BeastAI.OwnerId; foe.remainingReactions = 1; me.TeleportTo(V(left - 1, 10)); var s = Sim(); var walk = new SimPlan().Begin(s, 1, s.Units[1].Posture); Assert.IsTrue(walk.CanAddMove(V(left + 3, 10))); walk.AddMove(V(left + 3, 10)); var opp = OpponentPolicySet.Default(s); opp.FixedPlans[1] = walk;
        var idle = new SimPlan().Begin(s, 0, s.Units[0].Posture); idle.AddWait(1); var o = new SimOutcome(); SimExecutor.RunRound(s, new[] { idle }, opp, o, 1); Assert.Greater(o.AooTaken[1], 0, "golpe na borda");
    }

    // ------------------------------------------------------------------ simulador igual ao jogo

    [Test]
    public void Simulator_MatchesTheGame([Values(1, 2, 3, 4, 5, 6)] int seed)
    {
        var rnd = new System.Random(seed * 7919); Map((x, y) => Shelves(x, y) + (x / 5 + y / 5 + seed) % 2, new PropPlacement("MossBoulder", 20, 10), new PropPlacement("Stump", 35, 25), new PropPlacement("GiantTree", 50, 30), new PropPlacement("MossBoulder", 5, 30));
        var mage = Put("maga", V(20, 30), Team.Enemy, "WoodenStaff", 5 * seed); Raise(mage, V(24, 18), V(28, 18), V(40, 6)); mage.TeleportTo(V(24, 18));
        string[] arms = { "IronSword", "IronAxe", "Hatchet", "WoodenSword", "LongBow", "WoodenStaff" }; var me = Put("eu", V(8, 10), Team.Player, arms[seed - 1], 4 + seed); if (seed % 2 == 1) me.offhandId = "Scepter"; var foe = Put("alvo", V(20, 10), Team.Enemy);
        Vector2Int Spot(Vector2Int near, int far) { for (;;) { var a = V(near.x + rnd.Next(-far, far + 1), near.y + rnd.Next(-far, far + 1)); if (_grid.Stands(a, 4) && _units.All(u => !GridManager.FootprintsOverlap(u.anchor, 4, a, 4))) return a; } }
        var spells = new[] { "Ember", "Explosion", "Gust", "Balm", "Rampart", "WindStep" }; int hits = 0, uneven = 0;
        for (int k = 0; k < 60; k++)
        {
            me.TeleportTo(k % 7 == 0 && _units.All(u => u == me || !GridManager.FootprintsOverlap(u.anchor, 4, V(20, 10), 4)) ? V(20, 10) : Spot(V(30, 20), 28)); foe.TeleportTo(Spot(me.anchor, me.IsRanged ? 26 : 9)); mage.TeleportTo(Spot(foe.anchor, 6)); foreach (var u in _units) u.currentHP = u.stats.MaxHP; me.swingVertical = rnd.Next(2) == 0;
            var s = Sim(); var T = s.Shared.Terrain; var c = s.Consts; var a = s.Units[1]; string at = $"semente {seed}, caso {k}: {me.anchor} → {foe.anchor}, outra {mage.anchor}"; if (HighGround.Levels(me, foe) != 0) uneven++;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (i != j)
            {
                Assert.AreEqual(_units[i].RangeTo(_units[i].anchor, _units[j]), s.Units[i].RangeTo(c, T, s.Units[j]), at); Assert.AreEqual(_units[i].OpportunityRangeTo(_units[j].anchor, 4), s.Units[i].OppRangeTo(c, T, _units[j].anchor, 4), at);
                foreach (var id in spells) { var d = SpellCatalog.Get(id); Assert.AreEqual(SpellResolver.ReachTo(_units[i], d, _units[j]), SimRules.SpellReachTo(c, s.Units[i], s.Field, T, d, _units[i].anchor, _units[j].anchor, 4), at + " " + id); }
            }
            var cell = V(foe.anchor.x + rnd.Next(-3, 7), foe.anchor.y + rnd.Next(-3, 7)); Assert.AreEqual(me.AimRangeTo(me.anchor, cell), a.AimRangeFrom(c, T, me.anchor, cell), at); Assert.AreEqual(AttackResolver.ClampAim(me, cell), T.ClampAim(me.anchor, 4, a.AttackRange(c), !a.Info.Melee, cell), at);
            // Um golpe no alvo ou numa célula, ou uma magia: a mesma vida no fim.
            bool cast = k % 4 == 3, tile = k % 2 == 1; string spell = k % 8 == 3 ? "Ember" : "Explosion"; if (cast && !me.IsRanged) { me.currentMana = me.stats.MaxMana; s = Sim(); }
            var p = new SimPlan().Begin(s, 1, s.Units[1].Posture); if (cast) { if (!p.CanAddSpell(spell, 0, 2, foe.anchor)) continue; p.AddSpell(spell, 0, 2, foe.anchor); } else p.AddAttack(tile ? AttackMode.Tile : AttackMode.Unit, tile ? -1 : 2, tile ? cell : foe.anchor, me.swingVertical, false, false);
            var opp = OpponentPolicySet.Default(s); opp.FixedPlans[1] = p; foreach (int i in new[] { 0, 2 }) { var idle = new SimPlan().Begin(s, i, s.Units[i].Posture); idle.AddWait(1); opp.FixedPlans[i] = idle; } var o = new SimOutcome(); SimExecutor.RunRound(s, null, opp, o, 1);
            string log = cast ? string.Join("\n", SpellResolver.Resolve(me, new PlannedSpell { SpellId = spell, TargetUnit = foe, TargetTile = foe.anchor }, _units, _grid, _field)) : AttackResolver.ResolveAttack(me, AttackResolver.ClampIfOutOfRange(me, new PlannedAttack { Mode = tile ? AttackMode.Tile : AttackMode.Unit, TargetUnit = tile ? null : foe, TargetTile = tile ? cell : foe.anchor, Vertical = me.swingVertical }), _units);
            foreach (int i in new[] { 0, 2 }) { int lost = _units[i].physDamageTaken + _units[i].magicDamageTaken; Assert.AreEqual(lost * 100, o.DmgTaken[i] - (cast ? Burn(o, i, lost) : 0), 1, $"{at} {(cast ? spell : tile ? $"célula {cell}" : "unidade")} em {_units[i].unitName} (patamares {HighGround.Levels(me, _units[i])})\n{log}"); if (lost > 0) hits++; }
            foreach (var u in _units) { u.physDamageTaken = u.magicDamageTaken = 0; u.burningTicks = 0; u.queue.Clear(); } _field.ClearTimed();
        }
        Assert.Greater(hits, 5, "o sorteio acerta alguém"); Assert.Greater(uneven, 10, "e em patamares diferentes");
        long Burn(SimOutcome o, int i, int lost) => o.DmgTaken[i] - lost * 100 is long more && lost > 0 && more > 0 && more % 100 == 0 ? more : 0;   // o fogo do resto do round, que aqui não corre
    }

    [Test]
    public void Beast_SwitchesTarget_InTheSimulatorToo()
    {
        Map((x, y) => x >= 24 ? 12 : 3); var beast = Put("fera", V(16, 10), Team.Enemy, "Claws"); beast.ownerId = BeastAI.OwnerId; var up = Put("no alto", V(24, 10), Team.Player); var near = Put("perto", V(16, 18), Team.Player); Assert.Greater(Gap(beast, up), beast.RangeTo(beast.anchor, up)); Assert.LessOrEqual(Gap(beast, near), beast.RangeTo(beast.anchor, near));
        var s = Sim(); var p = new SimPlan().Begin(s, 0, s.Units[0].Posture); p.AddAttack(AttackMode.Unit, 1, up.anchor, false, false, false); var opp = OpponentPolicySet.Default(s); for (int i = 1; i < 3; i++) { var idle = new SimPlan().Begin(s, i, s.Units[i].Posture); idle.AddWait(1); opp.FixedPlans[i] = idle; }
        var o = new SimOutcome(); SimExecutor.RunRound(s, new[] { p }, opp, o, 1); Assert.AreEqual(0, o.DmgTaken[1]); Assert.Greater(o.DmgTaken[2], 0, "como RoundManager.RetargetAi");
    }

    /// <summary>O Dash da IA conta a altura: com o herói 3 patamares acima e a 4 casas, a garra não alcança, então o Dash serve para colar (no plano ela golpeia).</summary>
    [Test]
    public void AiDash_AsksTheReachFromEachPlace([Values(3, 12)] int high)
    {
        Map((x, y) => x >= 24 ? high : 3); var beast = Put("fera", V(17, 10), Team.Enemy, "Claws"); beast.ownerId = BeastAI.OwnerId; var hero = Put("herói", V(24, 10), Team.Player); Assert.AreEqual(4, Gap(beast, hero));
        beast.queue.Add(new QueuedAction { Type = ActionType.Spell, Duration = 1, Spell = new PlannedSpell { SpellId = "Leap", TargetTile = V(20, 10) } });
        Assert.AreEqual(high == 3 ? DashUse.Strike : DashUse.Keep, AiDash.Apply(beast, _units, _grid, _field, 4, out _));
    }

    // ------------------------------------------------------------------ a fera embaixo da parede

    /// <summary>Um bloco: ela cola no herói pelo chão e golpeia. Dois de largura com ele no meio: sem caminho, bate na parede. Nunca fica em círculos nem golpeia o ar.</summary>
    [Test]
    public void Beast_UnderTheWall_StrikesOrBreaksIt([Values("soldado", "investida", "diretor")] string brain, [Values(false, true)] bool thick)
    {
        Map(); var hero = Put("herói", thick ? V(30, 18) : V(28, 16), Team.Player, intel: 17); var blocks = thick ? new[] { V(28, 16), V(32, 16), V(28, 20), V(32, 20) } : new[] { V(28, 16) }; Raise(hero, blocks); hero.TeleportTo(thick ? V(30, 18) : V(28, 16)); Assert.AreEqual(blocks.Length, SpellResolver.WallBlocks.Count); Assert.AreEqual(16, _grid.WallUnder(hero.anchor, 4));
        var beast = Put("fera", V(8, 17), Team.Enemy, "Claws"); beast.ownerId = BeastAI.OwnerId; beast.aiTier = 3; beast.aiRole = (int)BeastRole.Brute; beast.grimoire = new List<string> { "StoneSkin" }; foreach (var b in SpellResolver.WallBlocks) b.hp = b.zone.Hp = 500; int wall = SpellResolver.WallBlocks.Sum(b => b.hp);
        int struck = 0, cracked = 0; var stops = new List<Vector2Int> { beast.anchor }; string log = "";
        for (int round = 0; round < 6; round++)
        {
            beast.ResetPlan(); beast.currentStamina = beast.stats.MaxStamina; beast.currentMana = beast.stats.MaxMana; var moves = new List<Vector2Int>(); var hits = new List<(Vector2Int from, PlannedAttack atk)>(); var at = beast.anchor;
            if (brain == "diretor")
            {
                var cfg = AiConfig.From(Tuning.Get(), 3, false); cfg.NodeBudget = 400; var ai = new AiDirector(Sim(), cfg); ai.RunSync(); SimPlan plan = null; foreach (var p in ai.Result) if (p.UnitId == 2) plan = p; Assert.IsNotNull(plan);
                for (int i = 0; i < plan.Count; i++) { var a = plan.Actions[i]; if (a.Type == ActionType.Move) moves.Add(at = a.Dest); else if (a.Type == ActionType.Attack) hits.Add((at, a.Mode == AttackMode.Unit ? At(hero) : At(a.TargetTile))); }
            }
            else
            {
                if (brain == "soldado") SoldierAI.Plan(beast, _units, _grid, 4); else IntentBuilder.BeastCharge(beast, hero, _units, _grid, false, false);
                foreach (var a in beast.actionSequence) if (a.Type == ActionType.Move) moves.Add(at = beast.plannedPath[a.Index]); else if (a.Type == ActionType.Attack) hits.Add((at, beast.plannedAttacks[a.Index]));
            }
            log += $"\nround {round}: anda {string.Join(" ", moves)} golpes {string.Join(" ", hits.Select(h => $"{h.atk.Mode} {h.atk.TargetTile} de {h.from}"))}";
            foreach (var m in moves) { Assert.IsFalse(stops.Contains(m), "voltou a uma parada" + log); stops.Add(m); }
            foreach (var (from, atk) in hits) { beast.TeleportTo(from); if (atk.Mode == AttackMode.Unit) { if (AttackResolver.WillHit(beast, atk, _units)) struck++; else if (brain != "diretor") Assert.Fail("golpe no ar" + log); } int before = SpellResolver.WallBlocks.Sum(b => b.hp); Strike(beast, atk, hero); if (SpellResolver.WallBlocks.Sum(b => b.hp) < before) cracked++; }
            beast.TeleportTo(at);
        }
        if (thick) { Assert.Greater(cracked, 0, "bate na parede" + log); Assert.Less(SpellResolver.WallBlocks.Sum(b => b.hp), wall); } else Assert.Greater(struck, 0, "golpeia o herói" + log);
    }

    /// <summary>Crista 13×6 (a da planta Duas Margens) no nível 13, com 3 de chão em volta.</summary>
    private void RidgeMap(params PropPlacement[] props)
    {
        var map = MapData.CreateEmpty(W, H); map.wallCells = new bool[W * H]; map.rampCells = new bool[W * H]; map.generated = true; map.genSeed = 1; map.props.AddRange(props);
        for (int x = 0; x < W; x++) for (int y = 0; y < H; y++) { int f = map.Flat(x, y); bool up = props.Length == 0 && x >= 24 && x < 37 && y >= 15 && y < 21; map.heights[f] = up ? 13 : 3; map.wallCells[f] = up; }
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = map; _grid.width = W; _grid.height = H; _grid.Build();
    }
    private Unit Claws(Vector2Int at, int tier = 3)
    {
        var b = Put("fera", at, Team.Enemy, "Claws"); b.ownerId = BeastAI.OwnerId; b.aiTier = tier; b.aiRole = (int)BeastRole.Brute; b.grimoire = new List<string> { "StoneSkin" }; b.stats.STR = 9; return b;
    }
    /// <summary>O que um cérebro planeja num round: as paradas e os golpes, com o lugar de cada um.</summary>
    private void Think(string brain, Unit beast, Unit hero, List<Vector2Int> moves, List<(Vector2Int from, PlannedAttack atk)> hits)
    {
        beast.ResetPlan(); beast.currentStamina = beast.stats.MaxStamina; beast.currentMana = beast.stats.MaxMana; var at = beast.anchor;
        if (brain.StartsWith("diretor"))
        {
            var cfg = AiConfig.From(Tuning.Get(), int.Parse(brain.Substring(7)), false); cfg.NodeBudget = 400; var ai = new AiDirector(Sim(), cfg); ai.RunSync(); SimPlan plan = null; uint id = UnitRegistry.GetId(beast); foreach (var p in ai.Result) if (p.UnitId == id) plan = p; Assert.IsNotNull(plan);
            for (int i = 0; i < plan.Count; i++) { var a = plan.Actions[i]; if (a.Type == ActionType.Move) moves.Add(at = a.Dest); else if (a.Type == ActionType.Attack) hits.Add((at, a.Mode == AttackMode.Unit ? At(_units[a.TargetIdx]) : At(a.TargetTile))); } return;
        }
        if (brain == "soldado") SoldierAI.Plan(beast, _units, _grid, 4); else BeastAI.Plan(beast, _units, _grid);
        foreach (var a in beast.actionSequence) if (a.Type == ActionType.Move) moves.Add(at = beast.plannedPath[a.Index]); else if (a.Type == ActionType.Attack) hits.Add((at, beast.plannedAttacks[a.Index]));
    }
    private int Stone() { int hp = 0; var seen = new HashSet<BlockId>(); for (int x = 0; x < W; x++) for (int y = 0; y < H; y++) if (_grid.TryBlockAt(V(x, y), out var id) && seen.Add(id) && _grid.BlockInfo(V(x, y), out _, out int h, out _)) hp += h; return hp; }

    /// <summary>Herói no meio de uma crista larga (ou pequeno, no meio da árvore oca, contra uma arma curta): do chão a arma não chega. A fera racha o que o sustenta até ele descer, e então o golpeia. Nenhum golpe sai no ar.</summary>
    [Test]
    public void Beast_UnderTheRidge_BreaksIt_AndNeverHitsTheAir([Values("soldado", "investida", "diretor1", "diretor3", "diretor4")] string brain, [Values("crista", "árvore")] string what)
    {
        bool tree = what == "árvore"; if (tree) RidgeMap(new PropPlacement("HollowTree", 28, 16)); else RidgeMap(); var hero = Put("herói", tree ? V(29, 17) : V(28, 16), Team.Player, fp: tree ? 3 : 4); Assert.IsTrue(_grid.LeavesTop(hero.anchor, hero.stats.Footprint)); var beast = Claws(V(8, 17), brain.StartsWith("diretor") ? int.Parse(brain.Substring(7)) : 3); if (tree) beast.stats.AttackRange = 4;
        Assert.IsTrue(new SimTerrain(_grid).Perched(hero.anchor, hero.stats.Footprint, 4, beast.EffectiveAttackRange, false), $"de nenhum lugar do chão a arma chega ({beast.EffectiveAttackRange})"); int stone = Stone(), struck = 0, cracked = 0; string log = "";
        for (int round = 0; round < 10 && struck == 0; round++)
        {
            var moves = new List<Vector2Int>(); var hits = new List<(Vector2Int from, PlannedAttack atk)>(); Think(brain, beast, hero, moves, hits); log += $"\nround {round}, herói em {hero.anchor} ({_grid.FeetLevel(hero.anchor, hero.stats.Footprint)}): anda {string.Join(" ", moves)} golpes {string.Join(" ", hits.Select(h => $"{h.atk.Mode} {h.atk.TargetTile} de {h.from}"))}";
            foreach (var (from, atk) in hits) { beast.TeleportTo(from); int before = Stone(); bool lands = AttackResolver.WillHit(beast, atk, _units); Strike(beast, atk, hero); int gone = before - Stone(); if (gone > 0) cracked++; if (lands) struck++; Assert.IsTrue(lands || gone > 0, "golpe no ar" + log); }
            if (moves.Count > 0) beast.TeleportTo(moves[moves.Count - 1]); Assert.IsTrue(round == 0 || hits.Count > 0, "round parado" + log);
        }
        TestContext.WriteLine(log); Assert.Greater(cracked, 0, log); Assert.Less(Stone(), stone); Assert.Greater(struck, 0, "no fim ele desce e apanha" + log);
    }

    /// <summary>De qualquer lugar da crista em que o herói fica fora do alcance, do pé dela há um bloco que se mira e que cai.</summary>
    [Test]
    public void EveryPerch_HasSomethingToBreak_FromTheFoot([Values(3, 4)] int fp)
    {
        RidgeMap(); var beast = Claws(V(8, 17)); var hero = Put("herói", V(28, 16), Team.Player, fp: fp); var T = new SimTerrain(_grid); int perched = 0;
        for (int x = 24; x <= 37 - fp; x++) for (int y = 15; y <= 21 - fp; y++)
        {
            hero.TeleportTo(V(x, y)); Assert.IsTrue(_grid.LeavesTop(hero.anchor, fp)); if (!T.Perched(hero.anchor, fp, 4, 7, false)) continue; perched++; int feet = 0;
            for (int ax = 14; ax < 44; ax++) for (int ay = 5; ay < 28; ay++)
            {
                var a = V(ax, ay); if (T.GoalDist(a, hero.anchor, fp, 4) != 0 || _grid.OnTop(a, 4) || !_grid.IsAnchorInBounds(a, 4)) continue; feet++; beast.TeleportTo(a);
                Assert.IsTrue(IntentBuilder.PerchAim(beast, a, hero, _grid, null, out var q), $"herói em {hero.anchor}, fera em {a}"); Assert.LessOrEqual(GridManager.FootprintGap(a, 4, q, 1), beast.AimRangeTo(a, q)); Assert.IsTrue(_grid.TryBlockAt(q, out _));
                var s = Sim(); Assert.IsTrue(s.Shared.Terrain.BreakAim(0, a, s.Units[0], s.Units[0].S.DamagePerTile, 7, hero.anchor, fp, null, null, out var q2)); Assert.AreEqual(q, q2, "a IA e a investida miram a mesma célula");
            }
            Assert.Greater(feet, 0);
        }
        Assert.Greater(perched, 5);
    }

    private void Round(System.Action<RoundManager> run)
    {
        var go = new GameObject("rm"); go.SetActive(false); var rm = go.AddComponent<RoundManager>(); var hud = new GameObject("hud"); hud.SetActive(false); const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        try { typeof(RoundManager).GetField("_hud", F).SetValue(rm, hud.AddComponent<BattleHUD>()); typeof(RoundManager).GetField("_grid", F).SetValue(rm, _grid); typeof(RoundManager).GetField("_units", F).SetValue(rm, _units); run(rm); } finally { Object.DestroyImmediate(go); Object.DestroyImmediate(hud); }
    }
    private PlannedAttack Retarget(Unit u, PlannedAttack atk)
    {
        var l = new List<(Unit u, PlannedAttack atk, bool incr, bool aimed)> { (u, atk, false, false) }; Round(rm => typeof(RoundManager).GetMethod("RetargetAi", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(rm, new object[] { l })); return l[0].atk;
    }

    /// <summary>Na hora do golpe: quem subiu na crista perde o apoio em vez de a fera bater no ar; o bloco mirado que já caiu vira golpe em quem estiver ao alcance. O simulador tira a mesma vida da crista.</summary>
    [Test]
    public void Beast_AtTheMomentOfTheStrike_NeverHitsTheAir()
    {
        RidgeMap(); var hero = Put("herói", V(28, 16), Team.Player); var near = Put("perto", V(50, 30), Team.Player); var beast = Claws(V(28, 11)); Assert.Greater(Gap(beast, hero), beast.RangeTo(beast.anchor, hero));
        SimOutcome InSim(PlannedAttack a, int times = 1) { var s = Sim(); var p = new SimPlan().Begin(s, 2, s.Units[2].Posture); for (int k = 0; k < times; k++) p.AddAttack(a.Mode, a.TargetUnit != null ? _units.IndexOf(a.TargetUnit) : -1, a.TargetTile, false, false, false); var opp = OpponentPolicySet.Default(s); for (int i = 0; i < 2; i++) { var idle = new SimPlan().Begin(s, i, s.Units[i].Posture); idle.AddWait(1); opp.FixedPlans[i] = idle; } var o = new SimOutcome(); SimExecutor.RunRound(s, new[] { p }, opp, o, 1); return o; }
        var up = Retarget(beast, At(hero)); Assert.AreEqual(AttackMode.Tile, up.Mode); Assert.IsTrue(_grid.TryBlockAt(up.TargetTile, out _)); var sim = InSim(At(hero)); int before = Stone(); Strike(beast, up, hero); Assert.Greater(before - Stone(), 0); Assert.AreEqual(before - Stone(), sim.TopCut, "simulador");
        var same = Retarget(beast, up); Assert.AreEqual((AttackMode.Tile, up.TargetTile), (same.Mode, same.TargetTile), "ainda há o que rachar"); _grid.Hit(up.TargetTile, 999); hero.TeleportTo(V(50, 20)); near.TeleportTo(V(22, 11)); var swap = Retarget(beast, up); Assert.AreEqual((AttackMode.Unit, near), (swap.Mode, swap.TargetUnit), "o bloco caiu: vai em quem está perto"); Assert.Greater(InSim(up).DmgTaken[1], 0);
        near.TeleportTo(V(50, 30)); hero.TeleportTo(V(33, 16)); var next = Retarget(beast, up); Assert.AreEqual(AttackMode.Tile, next.Mode); Assert.AreNotEqual(up.TargetTile, next.TargetTile, "e, sem ninguém, no bloco seguinte");
        _grid.Hit(next.TargetTile, GridManager.RidgeHp - 1); sim = InSim(next, 2); for (int k = 0; k < 2; k++) { before = Stone(); int got = Strike(beast, Retarget(beast, next), hero); Assert.Greater(got + before - Stone(), 0, $"golpe {k}: o primeiro derruba (faltava 1), o segundo vai em outro bloco ou nele, se desceu"); } Assert.Greater(sim.TopCut, 5, "no simulador, em que ele não desce, no bloco seguinte");
    }

    /// <summary>Com outro inimigo que dá para alcançar, a fera vai nele e deixa a crista em paz, mesmo que o do alto esteja mais perto, seja conjurador e tenha menos vida.</summary>
    [Test]
    public void Beast_UnderTheRidge_GoesForWhoItCanReach([Values("soldado", "investida", "diretor1", "diretor3", "diretor4")] string brain)
    {
        RidgeMap(); var hero = Put("herói", V(28, 16), Team.Player, "WoodenStaff", 14, vit: 1); var near = Put("perto", V(12, 28), Team.Player); var beast = Claws(V(18, 17), brain.StartsWith("diretor") ? int.Parse(brain.Substring(7)) : 3); int stone = Stone(), struck = 0; string log = "";
        for (int round = 0; round < 3; round++)
        {
            var moves = new List<Vector2Int>(); var hits = new List<(Vector2Int from, PlannedAttack atk)>(); Think(brain, beast, hero, moves, hits); log += $"\nround {round}: anda {string.Join(" ", moves)} golpes {string.Join(" ", hits.Select(h => $"{h.atk.Mode} {(h.atk.TargetUnit != null ? h.atk.TargetUnit.unitName : "célula")} {h.atk.TargetTile} de {h.from}"))}";
            foreach (var (from, atk) in hits) { beast.TeleportTo(from); if (AttackResolver.WillHit(beast, atk, _units)) struck++; else Assert.Fail("golpe no ar" + log); Assert.AreSame(near, atk.TargetUnit, log); Strike(beast, atk, near); } if (moves.Count > 0) beast.TeleportTo(moves[moves.Count - 1]);
        }
        Assert.Greater(struck, 0, log); Assert.AreEqual(stone, Stone(), log);
    }

    /// <summary>Anel de quem tem INT 8 (3 patamares): a mira na parede vale do pé, então a fera presa ainda a quebra.</summary>
    [Test]
    public void Beast_InATallRing_StillBreaksOut()
    {
        Map(); var me = Put("maga", V(4, 20), Team.Player, intel: 8); var foe = Put("fera", V(24, 20), Team.Enemy, "Claws"); foe.ownerId = BeastAI.OwnerId; foe.aiTier = 3; foe.aiRole = (int)BeastRole.Brute; foe.grimoire = new List<string> { "StoneSkin" };
        SpellResolver.Resolve(me, new PlannedSpell { SpellId = "Rampart", WallAct = (int)WallAct.Ring, TargetTile = foe.anchor, TargetUnit = foe }, _units, _grid, _field); Assert.AreEqual(8, SpellResolver.WallBlocks.Count); Assert.AreEqual(12, _grid.GetHeight(20, 20)); Assert.IsTrue(CandidateGen.Caged(Sim(), 1, foe.anchor));
        var cfg = AiConfig.From(Tuning.Get(), 3, false); cfg.NodeBudget = 400; var ai = new AiDirector(Sim(), cfg); ai.RunSync(); SimPlan plan = null; foreach (var p in ai.Result) if (p.UnitId == 2) plan = p; Assert.IsNotNull(plan);
        bool hits = false; for (int i = 0; i < plan.Count; i++) { var a = plan.Actions[i]; hits |= a.Type == ActionType.Attack && a.Mode == AttackMode.Tile && _grid.WallAt(a.TargetTile) != null && GridManager.FootprintGap(foe.anchor, 4, a.TargetTile, 1) <= foe.AimRangeTo(foe.anchor, a.TargetTile); } Assert.IsTrue(hits);
    }

    // ------------------------------------------------------------------ prévia

    [Test]
    public void Preview_SaysTheReason_AndOnFlatGroundNothingChanges()
    {
        Map((x, y) => x >= 24 ? 9 : 3); var me = Put("eu", V(14, 10), Team.Player); var foe = Put("Fera", V(24, 10), Team.Enemy); var low = Put("Rato", V(14, 24), Team.Enemy);
        void Plan(PlannedAttack a) { me.ResetPlan(); me.plannedAttacks.Add(a); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = 0 }); }
        Assert.AreEqual(7, Gap(me, foe)); Plan(At(foe)); var s = PlanSimulator.Run(me, _units)[0]; Assert.AreEqual("Fera fora do alcance daqui: o golpe não sai · 2 patamares abaixo: −4 de alcance", s.Warning); Assert.IsTrue(s.Blocked); Assert.AreEqual(AttackResolver.ClampAim(me, AttackShape.Center(foe.anchor, 4)), s.Aim);
        Plan(At(V(24, 11))); Assert.AreEqual("Mira fora do alcance daqui: o golpe não sai · 2 patamares abaixo: −4 de alcance", PlanSimulator.Run(me, _units)[0].Warning);
        Plan(At(low)); Assert.AreEqual("Rato fora do alcance daqui: o golpe não sai", PlanSimulator.Run(me, _units)[0].Warning); me.TeleportTo(V(20, 10)); Plan(At(foe)); Assert.IsNull(PlanSimulator.Run(me, _units)[0].Warning, "ao alcance não há aviso");
        var bodies = PlanPreview.Bodies(_units, me, out int mine); var p = PlanSimulator.SpellAim(SpellCatalog.Get("Ember"), me, me.anchor, foe.anchor, 1, bodies, mine, false); StringAssert.EndsWith(" · 2 patamares abaixo: −2 de dano, −2 de alcance", p.Label); me.TeleportTo(V(14, 18)); p = PlanSimulator.SpellAim(SpellCatalog.Get("Ember"), me, me.anchor, low.anchor, 2, bodies, mine, false); Assert.AreEqual("Pega Rato e deixa queimando", p.Label);
    }

    /// <summary>A rota de Andar não vê ameaça onde o golpe de oportunidade não chega mais: de um patamar acima a machadinha só alcança quem está colado.</summary>
    [Test]
    public void WalkRoute_CountsTheThreatWithTheHeight()
    {
        foreach (int high in new[] { 3, 6 })
        {
            Map((x, y) => y >= 14 ? high : 3); var foe = Put("fera", V(24, 8), Team.Enemy, "Hatchet"); foe.remainingReactions = 1; foe.currentStamina = foe.stats.MaxStamina; var me = Put("eu", V(20, 14), Team.Player); Assert.AreEqual(high == 3 ? 3 : 1, foe.OpportunityRangeTo(V(24, 14), 4));
            var way = WalkRoute.Best(me, V(20, 14), V(29, 14), 9, _grid, _units.Select(u => (u, u.anchor)).ToList()); Assert.IsNotNull(way); Assert.AreEqual(V(29, 14), way[way.Count - 1]); if (high == 6) foreach (var a in way) Assert.AreEqual(14, a.y, "reto: ninguém a alcança lá em cima");
            Clear();
        }
    }
}
