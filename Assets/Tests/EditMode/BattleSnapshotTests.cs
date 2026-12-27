// BattleSnapshotTests.cs — o estado que o anfitrião manda (reconexão, correção automática e o botão de ressincronizar, 2026-12-27): vai inteiro, chega
// igual numa batalha diferente, não muda quem já está igual, e avisa quem criar um campo de regra e esquecer de levar.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using Object = UnityEngine.Object;

public class BattleSnapshotTests
{
    private GridManager _grid; private readonly List<Unit> _units = new List<Unit>(); private SpellField _field;
    private const int W = 40, H = 36;
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning(); UnitRegistry.Clear(); SpellResolver.DropPending(); AttackResolver.DropPending();
        SpellResolver.WallBlocks.Clear(); SpellResolver.NextWallId = 0; _field = new SpellField(); SpellField.Current = _field;
    }

    [TearDown] public void TearDown() { Raze(); SpellField.Current = null; UnitRegistry.Clear(); }

    private void Raze()
    {
        _field.Clear(); SpellResolver.WallBlocks.Clear(); SpellResolver.NextWallId = 0;
        foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject);
        _units.Clear(); UnitRegistry.Clear();
        if (_grid != null) Object.DestroyImmediate(_grid.gameObject);
        var rig = GameObject.Find("GridRig"); if (rig != null) Object.DestroyImmediate(rig);
    }

    /// <summary>Mapa com três árvores e uma parede do gerador (blocos 3×3), longe da borda.</summary>
    private void Map()
    {
        var m = MapData.CreateEmpty(W, H); for (int i = 0; i < m.heights.Length; i++) m.heights[i] = 3;
        m.props.Add(new PropPlacement("GiantTree", 28, 6)); m.props.Add(new PropPlacement("GiantTree", 28, 14)); m.props.Add(new PropPlacement("GiantTree", 28, 22));
        m.wallCells = new bool[W * H]; m.rampCells = new bool[W * H]; m.generated = true; m.genSeed = 1;
        for (int x = 18; x < 24; x++) for (int y = 27; y < 30; y++) { int f = m.Flat(x, y); m.heights[f] = 13; m.wallCells[f] = true; }
        _grid = new GameObject("g").AddComponent<GridManager>(); _grid.sourceMap = m; _grid.width = W; _grid.height = H; _grid.Build();
    }

    private Unit Put(string name, Vector2Int at, uint id, int fp = 3, bool beast = false)
    {
        var u = new GameObject(name).AddComponent<Unit>(); u.unitName = name; u.team = beast ? Team.Enemy : Team.Player; u.weaponId = "IronSword";
        u.ownerId = beast ? BeastAI.OwnerId : id; u.teamId = beast ? BeastAI.TeamId : 0;
        u.stats = new UnitStatBlock { STR = 6, VIT = 6, DEX = 6, AGI = 5, INT = 7, WIS = 6, Footprint = fp }.ToAttributeStats();
        u.Init(_grid, at, Color.white, ""); UnitRegistry.Register(id, u); _units.Add(u);
        return u;
    }

    private static readonly Vector2Int[] Spots = { V(3, 3), V(9, 4), V(15, 3), V(4, 12), V(11, 13), V(17, 12), V(4, 20), V(11, 20), V(17, 19), V(34, 10), V(34, 20), V(9, 29) };

    private static StateSnapshot Wire(StateSnapshot s) => JsonUtility.FromJson<StateSnapshot>(JsonUtility.ToJson(s));
    private StateSnapshot Take() => BattleSnapshot.Capture(_units, _grid, _field);
    private string Text() => JsonUtility.ToJson(Take(), true);
    private int SimHash() => SimState.Capture(_units, _grid, 1, 1).ContentHash();
    private ulong Terrain() => _grid.MixTerrainHash(14695981039346656037UL, 1099511628211UL);
    private ulong Lockstep() => (ulong)typeof(UnitStateEntry).Assembly.GetType("PangeaSkirmish.LockstepBattleSync").GetMethod("ComputeStateHash").Invoke(null, new object[] { _units, _grid });

    // ------------------------------------------------------------------ uma batalha com tudo ligado, ao acaso

    private static readonly string[] SpellIds = { "Rampart", "WindStep", "Fireball", "StoneShard", "Dash" };

    private QueuedAction RandomAction(System.Random r)
    {
        var target = _units[r.Next(_units.Count)];
        var q = new QueuedAction { Duration = r.Next(2, 6), LostTicks = r.Next(3), PushedAtTick = r.Next(-1, 40), IsBonus = r.Next(2) == 0, IsAimed = r.Next(2) == 0 };
        q.Elapsed = r.Next(0, q.Duration);
        switch (r.Next(6))
        {
            case 0: q.Type = ActionType.Move; q.Dest = Spots[r.Next(Spots.Length)]; break;
            case 1: q.Type = ActionType.Attack; q.Attack = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = target, TargetTile = target.anchor, Vertical = r.Next(2) == 0, Clamped = r.Next(2) == 0 }; break;
            case 2: q.Type = ActionType.Attack; q.Attack = new PlannedAttack { Mode = AttackMode.Tile, TargetTile = V(r.Next(W), r.Next(H)), Vertical = r.Next(2) == 0 }; break;
            case 3:
                q.Type = ActionType.Spell; q.Paid = r.Next(2) == 0; q.DamageTaken = r.Next(9); q.Interrupted = r.Next(4) == 0;
                q.Spell = new PlannedSpell { SpellId = SpellCatalog.All().ElementAt(r.Next(SpellCatalog.All().Count())).id, Boosts = SpellBoosts.WithLevel(0, SpellBoost.Power, r.Next(3)), TargetUnit = r.Next(2) == 0 ? target : null, TargetTile = V(r.Next(W), r.Next(H)) };
                if (r.Next(2) == 0) q.Spell.PlanEnd = V(r.Next(W), r.Next(H));
                if (r.Next(2) == 0) { q.Spell.Pieces = new List<Vector2Int> { V(3, 5), V(7, 5) }; q.Spell.WallAct = r.Next(4); q.Spell.WallId = r.Next(4); q.Spell.WallDir = r.Next(4); }
                break;
            case 4: q.Type = ActionType.UseItem; q.ItemId = "pot:heal"; break;
            default: q.Type = ActionType.Wait; q.IsReaction = r.Next(2) == 0; q.IsLost = !q.IsReaction; break;
        }
        return q;
    }

    /// <summary>Sorteia tudo o que a regra guarda entre um round e outro. Quase todos vivos; terreno, paredes e zonas também mudam.</summary>
    private void Shuffle(int seed)
    {
        var r = new System.Random(seed);
        foreach (var z in _field.Zones.Where(z => z.Kind != SpellEffect.Barrier).ToList()) _field.Remove(z);
        SpellResolver.DropWalls(_grid, _field, new List<SpellResolver.WallBlockData>(SpellResolver.WallBlocks), WallEnd.Silent);
        var spots = Spots.OrderBy(_ => r.Next()).ToList(); int k = 0;
        foreach (var u in _units)
        {
            bool wasDead = u.IsDead; u.DropRoundState();
            u.anchor = spots[k++]; u.spawnAnchor = spots[r.Next(spots.Count)];
            u.SetPostureSilently((Posture)r.Next(7)); u.plannedPosture = (Posture)r.Next(7); u.defaultReaction = (ReactionKind)r.Next(4); u.reactionMode = (BeastReactionMode)r.Next(2);
            u.stats.STR += r.Next(-1, 2); u.stats.VIT = 4 + r.Next(6);
            u.currentHP = r.Next(8) == 0 ? 0 : r.Next(1, u.stats.MaxHP + 1); u.currentMana = r.Next(u.stats.MaxMana + 1); u.currentStamina = r.Next(u.stats.MaxStamina + 1);
            u.physDamageTaken = r.Next(20); u.magicDamageTaken = r.Next(20); u.remainingReactions = r.Next(2); u.foresightPlans = r.Next(3); u.provokeImmuneTick = r.Next(-1, 50); u.swingVertical = r.Next(2) == 0;
            u.furyReady = r.Next(4); u.furyCharges = r.Next(3); u.furyBurn = r.Next(2) == 0; u.trueAimCrit = r.Next(2) * 0.35f; u.curveReady = r.Next(2) == 0; u.curveCharges = r.Next(3); u.curveRicochet = r.Next(2) == 0;
            u.stoneSkinRounds = r.Next(3); u.physBarrier = r.Next(12); u.stoneSkinMult = 1f + r.Next(3) * 0.3f; u.thornsDamage = r.Next(4); u.magicShieldRounds = r.Next(3); u.magicBarrier = r.Next(12); u.magicShieldMult = 1f + r.Next(3) * 0.1f; u.shieldAbsorb = r.Next(2) == 0;
            u.perfectDodges = r.Next(3); u.perfectRounds = r.Next(3); u.flowDodgeBonus = r.Next(3); u.flowRounds = r.Next(2); u.burningTicks = r.Next(5); u.burningDamage = r.Next(5); u.soakedRounds = r.Next(3); u.foresightRounds = r.Next(3);
            u.foresightReactions = r.Next(2); u.hasteRounds = r.Next(3); u.hasteStep = 3 * r.Next(3); u.freshBuffs = (Unit.RoundBuff)r.Next(128);
            u.statusEffects.Clear(); if (r.Next(2) == 0) u.statusEffects.Add(new StatusEffect { Kind = StatusEffectKind.AttrBuff, Element = SpellElement.Earth, VitBonus = r.Next(4), RoundsLeft = r.Next(1, 4) });
            u.backpack.Clear(); for (int i = r.Next(3); i > 0; i--) u.backpack.Add("pot:heal");
            if (!u.IsDead) for (int i = r.Next(4); i > 0; i--) u.queue.Add(RandomAction(r));
            u.SyncLife(wasDead);
        }
        _units.RemoveAll(u => u == null);
        if (r.Next(2) == 0) _grid.Hit(V(28, 6), r.Next(1, 29));
        if (r.Next(3) == 0) _grid.Hit(V(28, 14), 100000);
        if (r.Next(3) == 0) _grid.Hit(V(28, 22), 3, new[] { SpellElement.Fire });
        if (r.Next(3) == 0) _grid.Hit(V(18, 27), r.Next(2) == 0 ? 5 : 100000);
        var caster = _units.FirstOrDefault(u => !u.IsDead) ?? _units[0];
        void Zone(int i) => _field.Add(MakeZone(r, i), _grid);
        for (int i = r.Next(3); i > 0; i--) Zone(i);
        if (r.Next(2) == 0)
        {
            int id = ++SpellResolver.NextWallId; var bs = new List<SpellResolver.WallBlockData>();
            foreach (int x in new[] { 8, 12, 16 }.Take(r.Next(1, 4))) bs.Add(new SpellResolver.WallBlockData { x = x, y = 23, hp = r.Next(5, 40), hpMax = 40, height = 8 + r.Next(3), wallId = id, caster = UnitRegistry.GetId(caster), roundsLeft = r.Next(1, 4), spikes = r.Next(3) });
            SpellResolver.RaiseWalls(_grid, _field, bs, caster);
        }
        for (int i = r.Next(3); i > 0; i--) Zone(10 + i);   // depois da Muralha: a ordem das zonas se mistura
        SpellResolver.NextWallId += r.Next(3);
        foreach (var u in _units) u.SnapToAnchor();
    }

    private SpellZone MakeZone(System.Random r, int i)
    {
        var kinds = new[] { SpellEffect.ZoneLava, SpellEffect.ZoneMud, SpellEffect.ZoneSteam, SpellEffect.ZoneSandstorm };
        var z = new SpellZone { Kind = kinds[r.Next(4)], TicksLeft = r.Next(1, 12), TickDamage = r.Next(6), Caster = r.Next(4) == 0 ? null : _units[r.Next(_units.Count)], Name = "Zona" + i };
        int x = r.Next(2, W - 6), y = r.Next(2, H - 6), side = r.Next(1, 5);
        for (int dx = 0; dx < side; dx++) for (int dy = 0; dy < side; dy++) z.Cells.Add(V(x + dx, y + dy));
        return z;
    }

    private void Battle() { Map(); Put("maga", Spots[0], 1); Put("tanque", Spots[1], 2, 4); Put("arqueira", Spots[2], 3); Put("fera", Spots[3], 4, 2, beast: true); }

    // ------------------------------------------------------------------ ida e volta

    [Test]
    public void EverythingTravels_ToABattleThatIsDifferent()
    {
        Battle(); Shuffle(7);
        var maga = _units[0]; maga.currentHP = Mathf.Max(5, maga.currentHP);
        maga.queue.Clear(); maga.queue.Add(new QueuedAction { Type = ActionType.Spell, Duration = 4, Elapsed = 2, Paid = true, DamageTaken = 3, Spell = new PlannedSpell { SpellId = "StoneShard", Boosts = SpellBoosts.WithLevel(0, SpellBoost.Element, 1), TargetUnit = _units[3], TargetTile = _units[3].anchor } });
        MapExpansion.ExpandIfNeeded(_grid, _units, null);
        var fields = typeof(Unit).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !NotCarried.ContainsKey(f.Name) && !Cleared.Contains(f.Name)).ToList();
        var was = _units.ToDictionary(UnitRegistry.GetId, u => fields.ToDictionary(f => f.Name, f => Show(f.GetValue(u))));
        string text = Text(); int sim = SimHash(); ulong terrain = Terrain(), lockstep = Lockstep(); var snap = Wire(Take());
        Raze();

        // Outra batalha: posições, vida, paredes e zonas trocadas, um corpo a mais, um a menos, o mapa do tamanho do começo e uma árvore caída só aqui.
        Map(); Put("maga", Spots[5], 1); Put("arqueira", Spots[6], 3); Put("fera", Spots[7], 4, 2, beast: true); Put("intruso", Spots[8], 9);
        Shuffle(1234); _grid.Hit(V(28, 6), 100000);
        var report = BattleSnapshot.Apply(snap, _units, _grid, _field, e => { var u = Put("tanque", V(e.anchorX, e.anchorY), e.unitId, 4); _units.Remove(u); return u; }, u => { UnitRegistry.Unregister(u); Object.DestroyImmediate(u.gameObject); });

        Assert.AreEqual(text, Text(), "o estado inteiro"); Assert.AreEqual(sim, SimHash(), "o que o simulador lê"); Assert.AreEqual(terrain, Terrain(), "terreno e Muralha"); Assert.AreEqual(lockstep, Lockstep(), "hash do round");
        foreach (var u in _units) foreach (var f in fields) Assert.AreEqual(was[UnitRegistry.GetId(u)][f.Name], Show(f.GetValue(u)), $"{u.unitName}.{f.Name}");
        Assert.AreEqual(4, _units.Count); Assert.IsNull(UnitRegistry.Get(9), "o que sobrava saiu"); Assert.Greater(report.Count, 4); StringAssert.Contains("FALTAVA", report.Text.ToString()); StringAssert.Contains("SOBRANDO", report.Text.ToString());
        Assert.AreSame(UnitRegistry.Get(4), UnitRegistry.Get(1).queue[0].Spell.TargetUnit, "a magia da fila mira o corpo desta máquina");
        foreach (var u in _units) if (!u.IsDead) Assert.AreEqual(0f, (u.transform.position - u.WorldOf(u.anchor)).magnitude, 1e-3f, $"{u.unitName}: corpo onde a regra diz");
    }

    [Test]
    public void ManyBattles_ArriveTheSame_AndTwiceChangesNothing()
    {
        Battle();
        for (int i = 0; i < 120; i++)
        {
            Shuffle(i * 2); string text = Text(); int sim = SimHash(); ulong terrain = Terrain(); var snap = Wire(Take());
            Shuffle(i * 2 + 1);
            BattleSnapshot.Apply(snap, _units, _grid, _field);
            Assert.AreEqual(text, Text(), $"sorteio {i}"); Assert.AreEqual(sim, SimHash(), $"simulador, sorteio {i}"); Assert.AreEqual(terrain, Terrain(), $"terreno, sorteio {i}");
            var again = BattleSnapshot.Apply(Wire(snap), _units, _grid, _field);
            Assert.AreEqual(0, again.Count, $"sorteio {i}, segunda vez:\n{again.Text}"); Assert.AreEqual(text, Text(), $"segunda vez, sorteio {i}");
        }
    }

    [Test]
    public void SomeoneAlreadyEqual_KeepsTheSameWallsAndZones()
    {
        Battle(); Shuffle(3); _field.Add(MakeZone(new System.Random(1), 0), _grid);
        SpellResolver.RaiseWalls(_grid, _field, new List<SpellResolver.WallBlockData> { new SpellResolver.WallBlockData { x = 12, y = 30, hp = 9, hpMax = 20, height = 9, wallId = 77, caster = 1, roundsLeft = 2 } }, _units[0]);
        var zones = _field.Zones.ToList(); var walls = SpellResolver.WallBlocks.ToList(); int version = _grid.TerrainVersion;
        var r = BattleSnapshot.Apply(Wire(Take()), _units, _grid, _field);
        Assert.AreEqual(0, r.Count, r.Text.ToString()); CollectionAssert.AreEqual(zones, _field.Zones, "as mesmas zonas, sem redesenhar"); CollectionAssert.AreEqual(walls, SpellResolver.WallBlocks); Assert.AreEqual(version, _grid.TerrainVersion, "o terreno nem foi tocado");
    }

    [Test]
    public void EachDifference_IsCountedAndNamed()
    {
        Battle(); foreach (var u in _units) { u.furyReady = 0f; }
        _field.Add(new SpellZone { Kind = SpellEffect.ZoneLava, TicksLeft = 6, TickDamage = 3, Name = "Lava", Cells = { V(5, 5) } }, _grid);
        var snap = Wire(Take()); string D(System.Action change) { change(); return BattleSnapshot.Apply(Wire(snap), _units, _grid, _field) is var r && r.Count == 1 ? r.Text.ToString() : $"{r.Count}: {r.Text}"; }
        StringAssert.Contains("Escudo físico", D(() => { _units[0].physBarrier = 5; _units[0].stoneSkinRounds = 2; })); StringAssert.Contains("fila", D(() => _units[1].queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(9, 9), Duration = 1 })));
        StringAssert.Contains("zonas", D(() => _field.Zones[0].TicksLeft = 2)); Assert.AreEqual(6, _field.Zones[0].TicksLeft); StringAssert.Contains("zonas", D(() => _field.Clear())); Assert.AreEqual(1, _field.Zones.Count);
        StringAssert.Contains("terreno", D(() => _grid.Hit(V(28, 6), 4))); StringAssert.Contains("mapa refeito", D(() => _grid.Hit(V(28, 6), 100000))); Assert.IsNotNull(_grid.PropAt(28, 6), "a árvore que só tinha caído aqui voltou");
        StringAssert.Contains("Olho certeiro", D(() => _units[2].trueAimCrit = 0.3f)); StringAssert.Contains("atributos", D(() => _units[2].stats.STR += 1f)); StringAssert.Contains("outros campos", D(() => _units[2].provokeImmuneTick = 9));
        StringAssert.Contains("Muralha", D(() => SpellResolver.RaiseWalls(_grid, _field, new List<SpellResolver.WallBlockData> { new SpellResolver.WallBlockData { x = 12, y = 23, hp = 9, hpMax = 20, height = 9, wallId = 5, roundsLeft = 2 } }, null)));
        Assert.AreEqual(0, SpellResolver.WallBlocks.Count); Assert.AreEqual(3, _grid.GetHeight(12, 23), "o chão voltou"); Assert.AreEqual(1, _field.Zones.Count);
    }

    [Test]
    public void Life_FollowsTheHost_BothWays()
    {
        Battle(); var u = _units[0]; var alive = Wire(Take());
        u.queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = 2 }); u.currentHP = 0; u.SyncLife(false); var dead = Wire(Take());
        Assert.AreEqual(0, u.queue.Count, "quem caiu não tem fila"); BattleSnapshot.Apply(alive, _units, _grid, _field); Assert.IsFalse(u.IsDead); Assert.IsTrue(u.gameObject.activeSelf); Assert.AreNotEqual("death", u.Model3D != null ? u.Model3D.CurrentAction : "");
        BattleSnapshot.Apply(dead, _units, _grid, _field); Assert.IsTrue(u.IsDead);
    }

    [Test]
    public void Map_ThatGrewDifferentHere_IsRebuilt()
    {
        Battle(); var small = Wire(Take()); _units[0].anchor = V(30, 1); MapExpansion.ExpandIfNeeded(_grid, _units, null); Assert.Greater(_grid.height, H, "o do anfitrião cresceu"); var host = Wire(Take()); string text = Text(); int w = _grid.width, h = _grid.height;
        // Daqui para o começo, e daí crescendo para outro lado.
        BattleSnapshot.Apply(small, _units, _grid, _field); Assert.AreEqual((W, H), (_grid.width, _grid.height)); _units[0].anchor = V(1, 16); MapExpansion.ExpandIfNeeded(_grid, _units, null); Assert.Greater(_grid.width, W);
        var r = BattleSnapshot.Apply(host, _units, _grid, _field); Assert.AreEqual((w, h), (_grid.width, _grid.height)); Assert.AreEqual(text, Text()); StringAssert.Contains("refeito", r.Text.ToString()); Assert.IsNotNull(_grid.PropAt(28, 6 + h - H), "os objetos foram junto");
    }

    // ------------------------------------------------------------------ a fila que atravessou o round

    [Test]
    public void CarriedActions_KeepTheirTargetAndProgress_AfterPlanning()
    {
        Battle(); var maga = _units[0]; var foe = _units[3];
        maga.queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = 1, IsLost = true });
        maga.queue.Add(new QueuedAction { Type = ActionType.Spell, Duration = 5, Elapsed = 2, Paid = true, Spell = new PlannedSpell { SpellId = "StoneShard", Boosts = SpellBoosts.WithLevel(0, SpellBoost.Element, 1), TargetUnit = foe, TargetTile = foe.anchor } });
        maga.queue.Add(new QueuedAction { Type = ActionType.Attack, Duration = 1, Attack = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = foe, Vertical = true } });
        var snap = Wire(Take()); maga.BeginPlanning(); int sim = SimHash(); string planned = JsonUtility.ToJson(UnitPlanWire.FromUnit(maga)); int ticks = maga.carriedTicks;
        Shuffle(99); BattleSnapshot.Apply(snap, _units, _grid, _field); maga.BeginPlanning();
        Assert.AreEqual(sim, SimHash()); Assert.AreEqual(planned, JsonUtility.ToJson(UnitPlanWire.FromUnit(maga))); Assert.AreEqual(ticks, maga.carriedTicks);
        Assert.IsTrue(maga.actionSequence[0].Carried); Assert.AreEqual((2, true), (maga.actionSequence[0].CarriedElapsed, maga.actionSequence[0].CarriedPaid)); Assert.AreSame(foe, maga.plannedSpells[0].TargetUnit); Assert.AreSame(foe, maga.plannedAttacks[0].TargetUnit); Assert.IsTrue(maga.plannedAttacks[0].Vertical);
    }

    [Test]
    public void HostState_IsTheOneFromTheStartOfPlanning_NotWhatHeIsPlanning()
    {
        Battle(); var me = _units[0]; me.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(6, 6), Duration = 2, Elapsed = 1 }); me.plannedPosture = Posture.Agile;
        string before = JsonUtility.ToJson(UnitStateEntry.From(me)); me.BeginPlanning(); Assert.AreEqual(before, JsonUtility.ToJson(UnitStateEntry.From(me)), "abrir o planejamento não muda o estado");
        PlanEditor.RemoveAt(me, 0); me.plannedPosture = Posture.Defensive; me.swingVertical = true; me.defaultReaction = ReactionKind.Block; Assert.AreEqual(0, me.actionSequence.Count);
        Assert.AreEqual(before, JsonUtility.ToJson(UnitStateEntry.From(me)), "nem o que ele mexe no plano: isso é segredo dele");
        me.RewindPlan(); Assert.AreEqual(1, me.actionSequence.Count, "sem plano no envelope, vale o começo do planejamento"); Assert.IsTrue(me.actionSequence[0].Carried); Assert.AreEqual((Posture.Agile, false), (me.plannedPosture, me.swingVertical)); Assert.AreEqual(before, JsonUtility.ToJson(UnitStateEntry.From(me)));
        me.ClosePlanning(); me.BuildQueueFromPlan(); Assert.AreEqual((ActionType.Move, 1), (me.queue[0].Type, me.queue[0].Elapsed)); Assert.IsNull(me.PlanStart);
    }

    // ------------------------------------------------------------------ o plano por cima do estado novo

    private static void AddMove(Unit u, Vector2Int to) { u.plannedPath.Add(to); u.plannedMoveCount++; u.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = u.plannedPath.Count - 1 }); u.RecomputePlannedAnchor(); u.RecomputeTickBudget(); }
    private static void AddAttack(Unit u, Unit t) { u.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = t }); u.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = u.plannedAttacks.Count - 1 }); u.RecomputeTickBudget(); }
    private static void AddPotion(Unit u) { u.plannedItems.Add("pot:heal"); u.actionSequence.Add(new ScheduledAction { Type = ActionType.UseItem, Index = u.plannedItems.Count - 1 }); u.RecomputeTickBudget(); }

    /// <summary>O que o RoundManager faz: guarda o plano, copia o estado, abre o planejamento e devolve o plano.</summary>
    private int Rebase(Unit me, StateSnapshot host)
    {
        var plan = UnitPlanWire.FromUnit(me); var carried = QueuedWire.FromQueue(me.CarriedQueue); var stash = new List<(string, ScheduledAction)>(me.carriedStash);
        BattleSnapshot.Apply(host, _units, _grid, _field); foreach (var u in _units) if (!u.IsDead) u.BeginPlanning();
        return PlanRebase.Restore(me, plan, carried, stash);
    }
    private static string Plan(Unit u) => string.Join(" ", u.actionSequence.Select(a => (a.Carried ? "h" : "") + a.Type));

    [Test]
    public void Plan_ComesBackWhole_WhenNothingChanged()
    {
        Battle(); var me = _units[0]; me.queue.Add(new QueuedAction { Type = ActionType.Concentrate, Duration = 2, Elapsed = 1 }); var host = Wire(Take());
        me.BeginPlanning(); AddMove(me, V(6, 6)); AddAttack(me, _units[3]); PlanEditor.Move(me, 2, 1); me.plannedPosture = Posture.Agile; string was = JsonUtility.ToJson(UnitPlanWire.FromUnit(me));
        Assert.AreEqual(0, Rebase(me, host)); Assert.AreEqual(was, JsonUtility.ToJson(UnitPlanWire.FromUnit(me)));
        PlanEditor.RemoveAt(me, 0); was = JsonUtility.ToJson(UnitPlanWire.FromUnit(me)); Assert.AreEqual(1, me.carriedStash.Count); Rebase(me, host); Assert.AreEqual(was, JsonUtility.ToJson(UnitPlanWire.FromUnit(me)), "a herdada que ele tirou continua fora"); Assert.AreEqual(1, me.carriedStash.Count, "e com o progresso guardado");
    }

    [Test]
    public void Plan_LosesOnlyWhatCannotExist()
    {
        Battle(); var me = _units[0]; me.backpack.Add("pot:heal"); me.BeginPlanning(); AddAttack(me, _units[3]); AddMove(me, V(5, 5)); AddPotion(me); AddAttack(me, _units[2]);
        // No anfitrião a fera já morreu, a poção já foi bebida, e uma ação atravessou o round.
        var host = Wire(Take()); var fera = host.entries.Find(e => e.unitId == 4); fera.hp = 0; fera.isDead = true; var mine = host.entries.Find(e => e.unitId == 1); mine.bag.Clear();
        mine.queue.Add(QueuedWire.From(new QueuedAction { Type = ActionType.Concentrate, Duration = 2, Elapsed = 1 })); host = Wire(host);
        Assert.AreEqual(2, Rebase(me, host)); Assert.AreEqual("hConcentrate Move Attack", Plan(me)); Assert.AreSame(_units[2], me.plannedAttacks[me.actionSequence[2].Index].TargetUnit); Assert.AreEqual(V(5, 5), me.plannedAnchor); Assert.IsTrue(me.PlanStartsInRound());
    }

    [Test]
    public void Plan_ThatNoLongerFits_LosesTheLastOnes()
    {
        Battle(); var me = _units[0]; int cap = Tuning.Get().maxQueueTicks; me.BeginPlanning(); for (int i = 0; i < cap; i++) { me.actionSequence.Add(new ScheduledAction { Type = ActionType.Wait }); me.RecomputeTickBudget(); }
        var host = Wire(Take()); host.entries.Find(e => e.unitId == 1).queue.Add(QueuedWire.From(new QueuedAction { Type = ActionType.Move, Dest = V(5, 5), Duration = 1 })); int lost = Rebase(me, Wire(host));
        Assert.Greater(lost, 0); Assert.IsTrue(me.actionSequence[0].Carried); Assert.IsTrue(me.PlanStartsInRound()); Assert.GreaterOrEqual(me.PlannedTicks(), cap - 1, "tirou só o que não cabia");
        // Uma fila herdada que toma o round inteiro: não há o que planejar, e nada quebra.
        var full = Wire(Take()); full.entries.Find(e => e.unitId == 1).queue.Add(QueuedWire.From(new QueuedAction { Type = ActionType.Wait, Duration = cap, IsLost = true })); full.entries.Find(e => e.unitId == 1).queue.Reverse(); Rebase(me, Wire(full)); Assert.IsFalse(me.CanPlanThisRound);
    }

    // ------------------------------------------------------------------ quem criar um campo tem de decidir

    /// <summary>Campos do Unit que ficam de fora do estado, e por quê. Um campo novo tem de ser levado (UnitStateEntry) ou entrar aqui ou em Cleared.</summary>
    private static readonly Dictionary<string, string> NotCarried = new Dictionary<string, string>
    {
        ["unitName"] = "vem do personagem ao criar a unidade e não muda na luta", ["definitionId"] = "idem", ["modelId"] = "idem", ["grimoire"] = "idem", ["aiTier"] = "idem", ["aiRole"] = "idem",
        ["team"] = "em rede é só a cor na tela de cada um", ["armyColor"] = "cor, e só no cenário dos exércitos", ["isPlayerCharacter"] = "é minha? cada máquina responde pela dela (RoundManager.TakeHostState)",
        ["tutorialSafe"] = "tutorial não tem rede", ["tutorialAlly"] = "idem", ["rolledInitiative"] = "ninguém lê",
        ["lastWalkTick"] = "desenho da andada", ["lastWalkRan"] = "desenho da andada",
        ["plannedAnchor"] = "o plano vazio recalcula: onde a fila deixa", ["plannedBonusAnchor"] = "idem", ["remainingAP"] = "conta do plano vazio", ["remainingBAP"] = "idem",
    };

    /// <summary>Vivem só dentro do round em andamento ou do plano desta máquina: não vão, e quem recebe tem de ficar com eles zerados.</summary>
    private static readonly HashSet<string> Cleared = new HashSet<string>
    {
        "plannedMoveCount", "plannedPath", "plannedItems", "plannedAttacks", "plannedSpells", "actionSequence", "plannedConcentrations", "hasPlannedBonus", "reservedMana", "carriedTicks", "carriedStash", "hostPlanned",
        "bonusDamageThisAttack", "aimBonusThisAttack", "dodgeReactBonus", "blockFlat", "dodgeReactTiles", "counterInterrupted", "autoDodgeExtraTiles", "perfectDodged", "teleguiadoOrigin", "enteredReach",
        "pendingMoveThisTick", "moveCancelledThisTick", "pendingLeapThisTick", "pendingMoveDest", "initiativeRoll", "initiativeRank", "initiativeWaiting", "initiativeRevealed", "initiativeRevealTime",
    };

    private static object Sample(Type t, int i, Unit foe)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t == typeof(bool)) return true; if (t == typeof(int)) return 3 + i % 40; if (t == typeof(uint)) return (uint)(3 + i % 40); if (t == typeof(ulong)) return (ulong)(3 + i % 40); if (t == typeof(float)) return 1.25f + i % 40; if (t == typeof(string)) return "x" + i;
        if (t.IsEnum) return Enum.GetValues(t).GetValue(Enum.GetValues(t).Length - 1); if (t == typeof(Vector2Int)) return V(2 + i % 20, 5); if (t == typeof(Unit)) return foe; if (t == typeof(Color)) return Color.red;
        if (t == typeof(PlannedAttack) || t == typeof(PlannedSpell) || t == typeof(ScheduledAction) || t == typeof(QueuedAction) || t == typeof(StatusEffect) || t == typeof(AttributeStats)) return Filled(t, i, foe);
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) { var l = (IList)Activator.CreateInstance(t); l.Add(Sample(t.GetGenericArguments()[0], i, foe)); return l; }
        if (t == typeof(HashSet<Unit>)) return new HashSet<Unit> { foe };
        if (t == typeof((string, ScheduledAction))) return ("k", new ScheduledAction { Carried = true });
        throw new Exception($"BattleSnapshotTests: não sei sortear um {t}. Ensine aqui e decida se o campo novo vai no estado.");
    }
    private static object Filled(Type t, int i, Unit foe)
    {
        object o = Activator.CreateInstance(t); int k = 0;
        foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) f.SetValue(o, Sample(f.FieldType, i + ++k, foe));
        return o;
    }
    private static void Fill(object o, string name, FieldInfo f, int i, Unit foe)
    {
        object v = Sample(f.FieldType, i, foe);
        if (!f.IsInitOnly) { f.SetValue(o, v); return; }
        if (f.GetValue(o) is IList l) { l.Clear(); foreach (var x in (IEnumerable)v) l.Add(x); } else if (f.GetValue(o) is HashSet<Unit> h) h.Add(foe); else Assert.Fail($"{name}.{f.Name}: não sei preencher");
    }

    /// <summary>Qualquer valor em texto, entrando nos campos. Unidade vira o id.</summary>
    private static string Show(object v, HashSet<string> skip = null)
    {
        if (v == null) return "nada"; if (v is Unit u) return "unidade " + UnitRegistry.GetId(u); if (v is string || v.GetType().IsPrimitive || v.GetType().IsEnum || v is Vector2Int || v is Color) return v is float x ? x.ToString("R") : v.ToString();
        if (v is IEnumerable l) return "[" + string.Join(", ", l.Cast<object>().Select(o => Show(o, skip))) + "]";
        return "{" + string.Join(", ", v.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => skip == null || !skip.Contains(f.Name)).Select(f => f.Name + "=" + Show(f.GetValue(v), skip))) + "}";
    }

    [Test]
    public void EveryRuleFieldOfUnit_IsCarried_ClearedOrExplained()
    {
        var foe = TestKit.Unit("alvo"); var host = TestKit.Unit("anfitrião"); var here = TestKit.Unit("aqui"); var clean = TestKit.Unit("limpa"); foreach (var u in new[] { foe, host, here, clean }) _units.Add(u);
        UnitRegistry.Register(1, host); UnitRegistry.Register(2, foe);
        var skip = new HashSet<string> { "Seen" };   // PlannedSpell.Seen: o aviso da mira, fica na máquina de quem mirou
        int i = 0; foreach (var f in typeof(Unit).GetFields(BindingFlags.Public | BindingFlags.Instance)) { i++; Fill(host, "Unit", f, i, foe); if (Cleared.Contains(f.Name)) Fill(here, "Unit", f, i, foe); }
        host.currentHP = 7; host.weaponId = "WoodenStaff";
        JsonUtility.FromJson<UnitStateEntry>(JsonUtility.ToJson(UnitStateEntry.From(host))).ApplyTo(here); clean.ResetPlan();
        var bad = new List<string>();
        foreach (var f in typeof(Unit).GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            if (NotCarried.ContainsKey(f.Name)) continue;
            string want = Show(f.GetValue(Cleared.Contains(f.Name) ? clean : host), skip), got = Show(f.GetValue(here), skip);
            if (want != got) bad.Add($"{f.Name}: {(Cleared.Contains(f.Name) ? "devia zerar" : "não chegou")} ({want} / {got})");
        }
        Assert.IsEmpty(bad, "Campo do Unit fora do estado do anfitrião. Leve em UnitStateEntry (From e ApplyTo), ou diga aqui por que não precisa:\n" + string.Join("\n", bad));
        foreach (var n in NotCarried.Keys.Concat(Cleared)) Assert.IsNotNull(typeof(Unit).GetField(n), $"a lista cita {n}, que não existe mais");
        CollectionAssert.AreEqual(host.ItemBonus, here.ItemBonus);
    }

    [Test]
    public void EveryFieldOfTheQueueZonesAndWalls_IsCarried()
    {
        var foe = TestKit.Unit("alvo"); _units.Add(foe); UnitRegistry.Register(2, foe); var seen = new HashSet<string> { "Seen" };
        var q = (QueuedAction)Filled(typeof(QueuedAction), 1, foe); Assert.AreEqual(Show(q, seen), Show(JsonUtility.FromJson<QueuedWire>(JsonUtility.ToJson(QueuedWire.From(q))).ToAction(), seen), "fila"); Assert.AreEqual(Show(q), Show(q.Clone())); Assert.AreNotSame(q.Spell.Pieces, q.Clone().Spell.Pieces);
        var drawn = new HashSet<string> { "Visuals", "OnBroken" };   // desenho, e quem derruba a parede (RaiseWalls liga de novo)
        var z = new SpellZone(); int i = 0; foreach (var f in typeof(SpellZone).GetFields(BindingFlags.Public | BindingFlags.Instance)) if (!drawn.Contains(f.Name)) Fill(z, "SpellZone", f, ++i, foe);
        Assert.AreEqual(Show(z, drawn), Show(JsonUtility.FromJson<ZoneWire>(JsonUtility.ToJson(ZoneWire.From(z, -1))).ToZone(), drawn), "zona");
        var local = new HashSet<string> { "heat", "zone", "grid", "field" };   // a marca de quente é do round; os outros são ligações desta máquina
        var w = new SpellResolver.WallBlockData(); foreach (var f in typeof(SpellResolver.WallBlockData).GetFields(BindingFlags.Public | BindingFlags.Instance)) if (!local.Contains(f.Name)) Fill(w, "WallBlockData", f, ++i, foe);
        Assert.AreEqual(Show(w, local), Show(JsonUtility.FromJson<SpellResolver.WallBlockData>(JsonUtility.ToJson(w.Clone())), local), "Muralha");
        var a = (ScheduledAction)Filled(typeof(ScheduledAction), 1, foe); Assert.IsTrue(a.Carried);   // o plano herdado sai da fila (BeginPlanning), não viaja aqui
    }
}
