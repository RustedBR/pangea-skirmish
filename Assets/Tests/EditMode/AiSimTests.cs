// AiSimTests.cs — paridade do simulador da IA com as regras reais (2026-12-06, WP-B).
// Roda no Test Runner (EditMode). Unidades soltas, sem cena e sem grade (grid null = tabuleiro plano).

using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class AiSimTests
{
    private GameTuning _t;
    private readonly List<Unit> _made = new List<Unit>();

    [SetUp]
    public void SetUp()
    {
        _t = TestKit.LoadTuning();
        UnitRegistry.Clear();
        SpellField.Current = null;
        RuntimeMultiplayerSession.IsMultiplayer = false;
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var u in _made) if (u != null) Object.DestroyImmediate(u.gameObject);
        _made.Clear();
        UnitRegistry.Clear();
        SpellField.Current = null;
        BattleRng.Reset();
    }

    private Unit Make(string name, Vector2Int at, Team team, uint id, bool beast = false, int fp = 3, float agi = 5, float intel = 5)
    {
        var u = TestKit.Unit(name, at, fp, agi, intel);
        u.team = team;
        if (beast) { u.ownerId = BeastAI.OwnerId; u.aiTier = 1; }
        UnitRegistry.Register(id, u);
        _made.Add(u);
        return u;
    }

    private static WeaponDef WideMelee()
    {
        foreach (var w in WeaponCatalog.All())
            if (w != null && w.shape != AttackShapeKind.Single && w.KindRange <= 1 && AttackShape.CellCount(w) > 1) return w;
        return null;
    }

    // ------------------------------------------------------------------ formas e prévia

    [Test]
    public void ShapeTable_MatchesAttackShapeCells()
    {
        var weapons = new List<WeaponDef> { null };
        weapons.AddRange(WeaponCatalog.All());
        var froms = new[] { new Vector2Int(10, 10), new Vector2Int(3, 17), new Vector2Int(20, 4) };
        var aims = new[] { new Vector2Int(10, 10), new Vector2Int(14, 11), new Vector2Int(5, 5), new Vector2Int(12, 18), new Vector2Int(10, 2) };
        foreach (var w in weapons)
        {
            var table = ShapeTable.Of(w);
            foreach (var f in froms)
                foreach (var a in aims)
                    for (int v = 0; v < 2; v++)
                    {
                        var real = new HashSet<Vector2Int>(AttackShape.Cells(w, f, a, v == 1));
                        var sim = new HashSet<Vector2Int>();
                        foreach (var o in table.For(f, a, v == 1)) sim.Add(a + o);
                        Assert.IsTrue(real.SetEquals(sim), $"{(w != null ? w.id : "desarmado")} de {f} em {a} v={v}");
                    }
        }
    }

    [Test]
    public void PreviewDamage_MatchesAttackResolverPreview()
    {
        var w = WideMelee();
        Assume.That(w, Is.Not.Null, "catálogo sem arma corpo a corpo larga");
        var att = Make("A", new Vector2Int(10, 10), Team.Player, 1, fp: 4);
        att.weaponId = w.id; WeaponDef.ApplyTo(att.stats, w, _t);
        var t1 = Make("T1", new Vector2Int(14, 10), Team.Enemy, 2, fp: 3);
        var t2 = Make("T2", new Vector2Int(14, 13), Team.Enemy, 3, fp: 5);
        var all = new List<Unit> { att, t1, t2 };
        var s = SimState.Capture(all, null, 1, 7);
        var c = s.Consts;
        var aims = new[] { AttackShape.Center(t1.anchor, t1.stats.Footprint), new Vector2Int(14, 12), AttackShape.Center(t2.anchor, t2.stats.Footprint) };
        foreach (var aim in aims)
            foreach (bool free in new[] { false, true })
            {
                var real = AttackResolver.Preview(att, att.anchor, aim, free, all);
                var su = s.Units[s.IndexOf(1)];
                var offs = su.Info.Shape.For(SimRules.Center(su.Anchor, su.Fp), aim, false);
                int found = 0;
                for (int i = 0; i < s.Count; i++)
                {
                    var x = s.Units[i];
                    if (!s.Shared.Hostile(i, su.Info.Index)) continue;
                    int tiles = ShapeTable.TilesOn(offs, aim, x.Anchor, x.Fp);
                    if (tiles <= 0) continue;
                    tiles = su.S.Curve.Count(SimRules.EffectiveTiles(su.Info.ShapeTiles, x.Fp, tiles));
                    int dmg = SimRules.PreviewDamage(c, su.S.Curve.PerTile(tiles), free, tiles, x.S.PhysDef);
                    var r = real.Find(e => e.unit == s.Shared.SourceUnits[i]);
                    Assert.IsNotNull(r.unit, $"{x.Info.Name} na forma do simulador mas não na prévia real");
                    Assert.AreEqual(r.tiles, tiles, "tiles");
                    Assert.AreEqual(r.damage, dmg, "dano");
                    found++;
                }
                Assert.AreEqual(real.Count, found, $"mesmo número de atingidos (mira {aim}, livre {free})");
            }
    }

    // ------------------------------------------------------------------ golpe esperado × AttackResolver

    [Test]
    public void ExpectHit_MatchesAttackResolverMonteCarlo()
    {
        var w = WideMelee();
        var att = Make("A", new Vector2Int(10, 10), Team.Player, 1, fp: 4, agi: 3);
        if (w != null) { att.weaponId = w.id; WeaponDef.ApplyTo(att.stats, w, _t); }
        att.stats.DEX = 6;
        var tgt = Make("T", new Vector2Int(14, 10), Team.Enemy, 2, fp: 3, agi: 6);
        tgt.stats.VIT = 30; tgt.currentHP = tgt.stats.MaxHP;
        var all = new List<Unit> { att, tgt };
        var aim = AttackShape.Center(tgt.anchor, tgt.stats.Footprint);
        var cells = AttackShape.Cells(w, AttackShape.Center(att.anchor, att.stats.Footprint), aim, false);
        int tiles = AttackResolver.EffectiveTiles(att, tgt, AttackShape.TilesOn(cells, tgt.anchor, tgt.stats.Footprint));
        Assume.That(tiles, Is.GreaterThan(0));

        var si = new StrikeIn
        {
            Tiles = tiles, PerTile = att.stats.DamagePerTile, HitChance = att.EffectiveHitChance, CritChance = att.stats.CritChance,
            PerfectTiles = SimRules.PerfectDodgeTiles(tgt.stats.AGI, tgt.stats.DEX, tiles), DodgeFrac = AttackResolver.DodgeFrac(tgt),
            DodgeChance = tgt.stats.DodgeChance, PhysReduction = tgt.stats.PhysicalReduction, Variance = AttributeStats.Formulas.damageVariance,
            CritMul = AttributeStats.Formulas.critDamageMul, Fix = tgt.stats.PhysicalDefense, Floor = _t.minDamageFloor,
        };
        var o = SimRules.ExpectHit(si);

        BattleRng.Seed(12345);
        const int N = 20000;
        long sum = 0; int hits = 0;
        var atk = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = tgt };
        for (int i = 0; i < N; i++)
        {
            tgt.currentHP = tgt.stats.MaxHP;
            tgt.anchor = new Vector2Int(14, 10);
            AttackResolver.ResolveAttack(att, atk, all);
            int d = tgt.stats.MaxHP - tgt.currentHP;
            sum += d; if (d > 0) hits++;
        }
        double mean = sum / (double)N;
        double exp = o.ExpCenti / 100.0;
        Assert.AreEqual(mean, exp, Mathf.Max(0.25f, (float)(mean * 0.03)), $"média real {mean:0.000} × esperada {exp:0.000}");
        Assert.AreEqual(hits * 1000.0 / N, o.PDamage, 25.0, "chance de causar dano (‰)");
    }

    // ------------------------------------------------------------------ magias, ticks e postura

    [Test]
    public void SpellAmountAndReach_MatchSpellResolver()
    {
        var u = Make("C", new Vector2Int(5, 5), Team.Player, 1, intel: 7);
        var foe = Make("F", new Vector2Int(9, 5), Team.Enemy, 2);
        foreach (var id in new[] { "Ember", "Balm", "ArcaneFlame", "WindStep", "Magma", "Explosion" })
            foreach (int boosts in new[] { 0, SpellBoosts.WithLevel(0, SpellBoost.Power, 1), SpellBoosts.WithLevel(0, SpellBoost.Range, 1) })
                foreach (int mana in new[] { u.stats.MaxMana, 0 })
                {
                    u.currentMana = mana;
                    var s = SimState.Capture(new List<Unit> { u, foe }, null, 1, 1);
                    var su = s.Units[s.IndexOf(1)];
                    var tile = new PlannedSpell { SpellId = id, TargetTile = new Vector2Int(8, 8), Boosts = boosts };
                    var locked = new PlannedSpell { SpellId = id, TargetUnit = foe, Boosts = boosts };
                    var def = tile.Def;
                    Assume.That(def, Is.Not.Null, id);
                    Assert.AreEqual(SpellResolver.AmountFor(u, tile), SimRules.SpellAmountFor(s.Consts, su.Info, su.S, def, false), $"{id} tile");
                    Assert.AreEqual(SpellResolver.AmountFor(u, locked), SimRules.SpellAmountFor(s.Consts, su.Info, su.S, def, true), $"{id} travada");
                    Assert.AreEqual(SpellResolver.Reach(u, def), SimRules.SpellReach(s.Consts, su, s.Field, def), $"{id} alcance (mana {mana})");
                    Assert.AreEqual(SpellResolver.AreaRadius(def), SimRules.AreaRadius(s.Consts, def), $"{id} raio");
                    Assert.AreEqual(SpellResolver.DurationTicks(def), SimRules.DurationTicks(s.Consts, def), $"{id} duração");
                    Assert.AreEqual(SpellResolver.TickDamage(def), SimRules.TickDamage(s.Consts, def), $"{id} dano por tick");
                }
    }

    [Test]
    public void ActionTicksAndInitiative_MatchTickRulesPerPosture()
    {
        var u = Make("U", new Vector2Int(5, 5), Team.Player, 1);
        u.stats.DEX = Mathf.Max(1, _t.dexPointsPerTick) * 2 - 1;   // perto do degrau: a postura Focada muda a duração
        var s = SimState.Capture(new List<Unit> { u }, null, 1, 1);
        var info = s.Units[0].Info;
        var spell = SpellCatalog.Get("Ember");
        foreach (var p in PostureRules.All)
        {
            u.SetPosture(p);
            var ps = info.P[(int)p];
            Assert.AreEqual(TickRules.Duration(u, ActionType.Spell, false, spell), SimRules.ActionTicks(s.Consts, info, ps, ActionType.Spell, false, spell), $"magia {p}");
            Assert.AreEqual(TickRules.Duration(u, ActionType.Concentrate, false), SimRules.ActionTicks(s.Consts, info, ps, ActionType.Concentrate, false, null), $"concentrar {p}");
            Assert.AreEqual(TickRules.Duration(u, ActionType.Attack, true), SimRules.ActionTicks(s.Consts, info, ps, ActionType.Attack, true, null), $"golpe poderoso {p}");
            Assert.AreEqual(TickRules.Duration(u, ActionType.Move, false), SimRules.ActionTicks(s.Consts, info, ps, ActionType.Move, false, null), $"andar {p}");
            Assert.AreEqual(u.stats.Initiative, ps.IniMod, 1, $"iniciativa {p} (arredondamento por parte)");
            Assert.AreEqual(u.stats.MaxHP, ps.MaxHp, $"vida máx {p}");
            Assert.AreEqual(SpellResolver.InterruptThreshold(u), ps.InterruptThreshold, $"limite de interrupção {p}");
        }
    }

    [Test]
    public void ApplyPosture_MatchesUnitSetPosture()
    {
        var u = Make("U", new Vector2Int(5, 5), Team.Player, 1);
        u.currentHP = Mathf.Max(1, u.stats.MaxHP - 4); u.currentMana = Mathf.Max(0, u.stats.MaxMana - 1); u.currentStamina = Mathf.Max(0, u.stats.MaxStamina - 2);
        var s = SimState.Capture(new List<Unit> { u }, null, 1, 1);
        var su = s.Units[0];
        var seq = new[] { Posture.Defensive, Posture.Aggressive, Posture.Serene, Posture.Concentrated, Posture.Agile, Posture.Focused, Posture.Neutral, Posture.Defensive };
        foreach (var p in seq)
        {
            SimPlan.PostureValues(su, p, out int pm, out int pst, out int php);
            u.SetPosture(p);
            su.ApplyPosture(p);
            Assert.AreEqual(u.currentHP * 100, su.Hp, $"HP em {p}");
            Assert.AreEqual(u.currentMana, su.Mana, $"Mana em {p}");
            Assert.AreEqual(u.currentStamina, su.Sta, $"Stamina em {p}");
            Assert.AreEqual(php, su.Hp, "projeção do plano = aplicação");
            Assert.AreEqual(pm, su.Mana); Assert.AreEqual(pst, su.Sta);
            Assert.AreEqual(u.stats.MaxStamina, su.S.MaxSta, $"Stamina máx em {p}");
        }
    }

    // ------------------------------------------------------------------ regras de campo no executor

    private static SimPlan WaitPlan(SimState s, uint id, int ticks)
    {
        int i = s.IndexOf(id);
        var p = new SimPlan().Begin(s, i, s.Units[i].Posture);
        p.AddWait(ticks);
        return p;
    }

    [Test]
    public void Lava_HurtsAlliesNotCaster_IgnoresMagicDefense()
    {
        var caster = Make("Caster", new Vector2Int(5, 5), Team.Enemy, 1, beast: true);
        var ally = Make("Ally", new Vector2Int(9, 5), Team.Enemy, 2, beast: true);
        ally.stats.WIS = 40;   // Defesa mágica alta: a lava ignora
        var s = SimState.Capture(new List<Unit> { caster, ally }, null, 1, 1);
        Assume.That(s.Units[1].S.MagDef, Is.GreaterThan(3));
        s.Field.Add(new SimZone { Kind = SpellEffect.ZoneLava, X0 = 0, Y0 = 0, X1 = 20, Y1 = 20, TicksLeft = 99, TickDamage = 3, CasterIdx = 0 });
        int seg = s.Consts.TicksPerRound;
        var plans = new[] { WaitPlan(s, 1, seg), WaitPlan(s, 2, seg) };
        var run = SimExecutor.Start(s, plans, OpponentPolicySet.Default(s));
        run.RunToEnd();
        Assert.AreEqual(s.Units[0].HpStart, s.Units[0].Hp, "a lava não fere quem a fez");
        Assert.AreEqual(3 * seg * 100, s.Units[1].HpStart - s.Units[1].Hp, "aliado leva o dano cheio por tick, sem Defesa mágica");
    }

    [Test]
    public void Burning_IgnoresMagicDefense()
    {
        var u = Make("U", new Vector2Int(5, 5), Team.Enemy, 1, beast: true);
        u.stats.WIS = 40;
        var s = SimState.Capture(new List<Unit> { u }, null, 1, 1);
        s.Units[0].BurnTicks = 2; s.Units[0].BurnDmg = 3;
        var run = SimExecutor.Start(s, new[] { WaitPlan(s, 1, s.Consts.TicksPerRound) }, OpponentPolicySet.Default(s));
        run.RunToEnd();
        Assert.AreEqual(600, s.Units[0].HpStart - s.Units[0].Hp, "Queimando: 2 ticks × 3, sem Defesa mágica");
    }

    [Test]
    public void Balm_FollowsTargetBody_CasterHealedOnlyInsideArea()
    {
        var caster = Make("Caster", new Vector2Int(5, 5), Team.Enemy, 1, beast: true, intel: 8);
        var ally = Make("Ally", new Vector2Int(11, 5), Team.Enemy, 2, beast: true, agi: 9);
        caster.currentHP = caster.stats.MaxHP - 8; ally.currentHP = ally.stats.MaxHP - 8;
        caster.currentMana = caster.stats.MaxMana;
        var s = SimState.Capture(new List<Unit> { caster, ally }, null, 1, 1);
        var balm = SpellCatalog.Get("Balm");
        Assume.That(balm, Is.Not.Null);
        Assume.That(s.Units[0].Mana, Is.GreaterThanOrEqualTo(balm.ManaPart), "Mana para o Bálsamo");
        int radius = SimRules.AreaRadius(s.Consts, balm);
        int reach = SimRules.SpellReach(s.Consts, s.Units[0], s.Field, balm);
        // o aliado anda 1 passo antes (age primeiro), ainda ao alcance; o centro segue o corpo dele
        var moved = new Vector2Int(11, 6);
        Assume.That(SimRules.Gap(caster.anchor, caster.stats.Footprint, moved, ally.stats.Footprint), Is.LessThanOrEqualTo(reach));
        var center = SimRules.Center(moved, ally.stats.Footprint);
        Assume.That(SimRules.Gap(caster.anchor, caster.stats.Footprint, center, 1), Is.GreaterThan(radius), "quem conjura fica fora da área");
        var pa = new SimPlan().Begin(s, 1, s.Units[1].Posture); pa.AddMove(moved);
        var pc = new SimPlan().Begin(s, 0, s.Units[0].Posture); pc.AddSpell("Balm", 0, 1, ally.anchor);
        var order = new[] { 1, 0 };
        var run = SimExecutor.Start(s, new[] { pc, pa }, OpponentPolicySet.Default(s), order);
        run.RunToEnd();
        Assert.AreEqual(moved, s.Units[1].Anchor, "o aliado andou");
        Assert.Greater(s.Units[1].Hp, s.Units[1].HpStart, "o Bálsamo seguiu o corpo do aliado");
        Assert.AreEqual(s.Units[0].HpStart, s.Units[0].Hp, "quem conjura fora da área não se cura");
    }

    [Test]
    public void Balm_CasterInsideAreaIsHealed()
    {
        var caster = Make("Caster", new Vector2Int(5, 5), Team.Enemy, 1, beast: true, intel: 8);
        var ally = Make("Ally", new Vector2Int(8, 5), Team.Enemy, 2, beast: true);
        caster.currentHP = caster.stats.MaxHP - 8; ally.currentHP = ally.stats.MaxHP - 8;
        var s = SimState.Capture(new List<Unit> { caster, ally }, null, 1, 1);
        var balm = SpellCatalog.Get("Balm");
        var center = SimRules.Center(ally.anchor, ally.stats.Footprint);
        Assume.That(SimRules.Gap(caster.anchor, caster.stats.Footprint, center, 1), Is.LessThanOrEqualTo(SimRules.AreaRadius(s.Consts, balm)));
        var pc = new SimPlan().Begin(s, 0, s.Units[0].Posture); pc.AddSpell("Balm", 0, 1, ally.anchor);
        var run = SimExecutor.Start(s, new[] { pc, WaitPlan(s, 2, 1) }, OpponentPolicySet.Default(s));
        run.RunToEnd();
        Assert.Greater(s.Units[0].Hp, s.Units[0].HpStart, "dentro da área, quem conjura também se cura");
        Assert.Greater(s.Units[1].Hp, s.Units[1].HpStart);
    }

    [Test]
    public void ElementalCast_ProvokesOpportunityStrike()
    {
        var beast = Make("Beast", new Vector2Int(5, 5), Team.Enemy, 1, beast: true, intel: 8);
        var human = Make("Human", new Vector2Int(8, 5), Team.Player, 2);
        beast.currentMana = beast.stats.MaxMana;
        var s = SimState.Capture(new List<Unit> { beast, human }, null, 1, 1);
        var ws = SpellCatalog.Get("WindStep");
        Assume.That(ws, Is.Not.Null);
        Assume.That(s.Units[0].Mana, Is.GreaterThanOrEqualTo(ws.ManaPart));
        var p = new SimPlan().Begin(s, 0, s.Units[0].Posture);
        Assume.That(p.CanAddSpell("WindStep", 0, -1, new Vector2Int(5, 9)), Is.True);
        p.AddSpell("WindStep", 0, -1, new Vector2Int(5, 9));
        var opp = OpponentPolicySet.Default(s); opp.ByIndex[1] = OpponentArchetype.Holder;
        var run = SimExecutor.Start(s, new[] { p }, opp, new[] { 0, 1 });
        run.RunToEnd();
        Assert.AreEqual(1, s.Units[1].AccReactions, "o humano gastou a reação no golpe de oportunidade");
    }

    // ------------------------------------------------------------------ justiça e determinismo

    [Test]
    public void Capture_IgnoresHiddenPlanTail()
    {
        var beast = Make("Beast", new Vector2Int(5, 5), Team.Enemy, 1, beast: true);
        var human = Make("Human", new Vector2Int(12, 5), Team.Player, 2);
        // prefixo carregado (visível) + cauda nova (oculta)
        human.plannedPath.Add(new Vector2Int(11, 5));
        human.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = 0, Carried = true, CarriedElapsed = 0, CarriedDuration = 1 });
        human.plannedPath.Add(new Vector2Int(10, 5));
        human.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = 1 });
        human.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = beast });
        human.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = 0, IsBonus = true });
        human.queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = 1, IsReaction = true });
        human.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = new Vector2Int(1, 1), Duration = 1 });
        var units = new List<Unit> { beast, human };
        int h1 = SimState.Capture(units, null, 3, 9).ContentHash();

        // lixo só na cauda não carregada e no que não é visível
        human.plannedPath[1] = new Vector2Int(99, -7);
        human.plannedAttacks[0] = new PlannedAttack { Mode = AttackMode.Tile, TargetTile = new Vector2Int(-50, 77), Vertical = true };
        human.actionSequence[1] = new ScheduledAction { Type = ActionType.Spell, Index = 4, IsAimed = true };
        human.actionSequence.Add(new ScheduledAction { Type = ActionType.Concentrate });
        human.plannedSpells.Add(new PlannedSpell { SpellId = "Magma", TargetTile = new Vector2Int(3, 3) });
        human.plannedPosture = Posture.Concentrated;
        human.plannedAnchor = new Vector2Int(42, 42);
        human.queue[1] = new QueuedAction { Type = ActionType.Attack, Duration = 3, Attack = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = beast } };
        int h2 = SimState.Capture(units, null, 3, 9).ContentHash();
        Assert.AreEqual(h1, h2, "a captura não pode ler a cauda oculta do plano humano");

        // mudar o prefixo carregado (visível) muda a captura
        human.plannedPath[0] = new Vector2Int(11, 6);
        Assert.AreNotEqual(h1, SimState.Capture(units, null, 3, 9).ContentHash(), "o prefixo carregado é visível");
    }

    [Test]
    public void RunRound_IsDeterministic_AndLeavesStateUntouched()
    {
        var b1 = Make("B1", new Vector2Int(5, 5), Team.Enemy, 1, beast: true);
        var b2 = Make("B2", new Vector2Int(5, 10), Team.Enemy, 2, beast: true);
        var h1 = Make("H1", new Vector2Int(12, 6), Team.Player, 3);
        var h2 = Make("H2", new Vector2Int(13, 11), Team.Player, 4, agi: 8);
        var s = SimState.Capture(new List<Unit> { b1, b2, h1, h2 }, null, 1, 1);
        int before = s.ContentHash();
        var p1 = new SimPlan().Begin(s, 0, Posture.Aggressive);
        var r = s.Shared.Terrain.Reachable(s.Units[0].Anchor, p1.ProjMoveStep(), s.Units[0].Fp);
        Vector2Int best = s.Units[0].Anchor;
        foreach (var a in r) if (a.x > best.x) best = a;
        if (p1.CanAddMove(best)) p1.AddMove(best);
        if (p1.CanAddAttack(AttackMode.Unit, 2, false, false)) p1.AddAttack(AttackMode.Unit, 2, default, false, false, false);
        var p2 = new SimPlan().Begin(s, 1, Posture.Defensive); p2.AddWait(2);
        var plans = new[] { p1, p2 };
        var opp = OpponentPolicySet.Default(s);
        var o1 = new SimOutcome(); var o2 = new SimOutcome();
        SimExecutor.RunRound(s, plans, opp, o1);
        SimExecutor.RunRound(s, plans, opp, o2);
        Assert.AreEqual(before, s.ContentHash(), "RunRound não muda o estado de entrada");
        for (int i = 0; i < s.Count; i++)
        {
            Assert.AreEqual(o1.HpEnd[i], o2.HpEnd[i]); Assert.AreEqual(o1.DmgTaken[i], o2.DmgTaken[i]);
            Assert.AreEqual(o1.EndAnchor[i], o2.EndAnchor[i]); Assert.AreEqual(o1.DeathPermille[i], o2.DeathPermille[i]);
        }
        Assert.AreEqual(1000, o1.TotalWeight);
        Assert.AreEqual(plans[0].ComputeHash(), plans[0].ComputeHash());
    }

    [Test]
    public void PrefixClone_ContinuesLikeTheOriginal()
    {
        var b1 = Make("B1", new Vector2Int(5, 5), Team.Enemy, 1, beast: true);
        var h1 = Make("H1", new Vector2Int(11, 5), Team.Player, 2);
        var s = SimState.Capture(new List<Unit> { b1, h1 }, null, 1, 1);
        var p = new SimPlan().Begin(s, 0, s.Units[0].Posture);
        p.AddWait(1);
        if (p.CanAddAttack(AttackMode.Unit, 1, false, false)) p.AddAttack(AttackMode.Unit, 1, default, false, false, false);
        var opp = OpponentPolicySet.Default(s);
        var a = s.Clone(null);
        var run = SimExecutor.Start(a, new[] { p }, opp, new[] { 0, 1 });
        Assume.That(run.RunUntilActionStart(1, 1), Is.True);
        var pool = new SimPool();
        var snap = a.Clone(pool);
        run.RunToEnd();
        var run2 = new SimRun { S = snap, Opp = opp };
        run2.RunToEnd();
        Assert.AreEqual(a.ContentHash(), snap.ContentHash(), "clone de prefixo termina igual");
    }

    [Test]
    public void InitBeforePermille_IsSymmetric()
    {
        Assert.AreEqual(1000, SimRules.InitBeforePermille(5, 5, true) + SimRules.InitBeforePermille(5, 5, false), 1);
        Assert.AreEqual(1000, SimRules.InitBeforePermille(8, 3, true) + SimRules.InitBeforePermille(3, 8, false), 1);
        Assert.Greater(SimRules.InitBeforePermille(8, 3, false), 500);
        Assert.AreEqual(1000, SimRules.InitBeforePermille(30, 0, false));
    }

    // ------------------------------------------------------------------ Bloquear e Interpor (RoundManager.cs:2585/2598)

    [Test]
    public void Block_AbsorbsAll_PushesAttackerThreeCellsAndDoesNotInterrupt()
    {
        // Bloqueio que segura o golpe inteiro: o atacante é empurrado 3 células e NÃO perde a ação (só anda a fila 1 ação).
        var beast = Make("Beast", new Vector2Int(5, 5), Team.Enemy, 1, beast: true);
        beast.stats.DEX = 30;   // acerto por cima de 50% (o simulador decide o golpe em P ≥ 50%)
        var human = Make("Human", new Vector2Int(8, 5), Team.Player, 2, agi: 1);   // encostado: garra de alcance 0
        human.stats.VIT = 60;   // Bloquear (VIT × blockFlatPerVIT) absorve o golpe inteiro
        var s = SimState.Capture(new List<Unit> { beast, human }, null, 1, 1);
        var pa = new SimPlan().Begin(s, 0, Posture.Aggressive);
        Assume.That(pa.CanAddAttack(AttackMode.Unit, 1, false, false), "ataque legal");
        pa.AddAttack(AttackMode.Unit, 1, default, false, false, false);
        var ph = new SimPlan().Begin(s, 1, s.Units[1].Posture);
        ph.DefaultReaction = ReactionKind.Block;
        ph.AddWait(s.Consts.TicksPerRound);
        var opp = OpponentPolicySet.Default(s);
        opp.ByIndex[1] = OpponentArchetype.Holder;   // o humano só defende: sem política de ataque
        var run = SimExecutor.Start(s, new[] { pa, ph }, opp);
        run.RunToEnd();
        Assert.AreEqual(new Vector2Int(2, 5), s.Units[0].Anchor, "atacante empurrado 3 células para longe do bloqueador");
        Assert.AreEqual(0, s.Units[0].AccInterrupts, "a ação do atacante não é interrompida");
    }

    [Test]
    public void Interpose_HitPushesProtectedThreeCells_AttackerRecoilsOneOnContact()
    {
        // Interpor que conecta: o protegido vai 3 células para longe do atacante; o atacante recua 1 se encostar no protetor.
        // Com unitsOverlapInAction ligado (padrão), o protetor pode parar em cima do atacante (GridManager.cs:1315) e o recuo
        // deixa de ser "1 célula de contato". O teste fixa a flag desligada, para medir só o recuo de contato.
        var tuning = Tuning.Get();
        bool prevOverlap = tuning.unitsOverlapInAction;
        tuning.unitsOverlapInAction = false;
        try {
        var beast = Make("Beast", new Vector2Int(2, 5), Team.Enemy, 1, beast: true);
        beast.stats.DEX = 30;   // acerto por cima de 50%
        var prot = Make("Prot", new Vector2Int(5, 5), Team.Player, 2, agi: 1);   // encostado no atacante
        var guard = Make("Guard", new Vector2Int(5, 10), Team.Player, 3, agi: 1); // precisa andar até o protegido
        prot.currentHP = prot.stats.MaxHP / 3;   // Interpor só protege aliado ferido (SimReactions.PickHuman)
        var s = SimState.Capture(new List<Unit> { beast, prot, guard }, null, 1, 1);
        var pa = new SimPlan().Begin(s, 0, Posture.Aggressive);
        Assume.That(pa.CanAddAttack(AttackMode.Unit, 1, false, false), "ataque legal");
        pa.AddAttack(AttackMode.Unit, 1, default, false, false, false);
        var pp = new SimPlan().Begin(s, 1, s.Units[1].Posture);
        pp.AddWait(s.Consts.TicksPerRound);
        var pg = new SimPlan().Begin(s, 2, s.Units[2].Posture);
        pg.AddWait(s.Consts.TicksPerRound);
        var opp = OpponentPolicySet.Default(s);
        opp.ByIndex[1] = OpponentArchetype.Holder;   // protegido e protetor só esperam
        opp.ByIndex[2] = OpponentArchetype.Holder;
        var run = SimExecutor.Start(s, new[] { pa, pp, pg }, opp);
        run.RunToEnd();
        Assert.Less(s.Units[2].Hp, s.Units[2].HpStart, "o protetor leva o golpe no lugar do protegido");
        Assert.AreEqual(new Vector2Int(8, 5), s.Units[1].Anchor, "protegido empurrado 3 células para longe do atacante");
        int recoil = System.Math.Max(System.Math.Abs(s.Units[0].Anchor.x - 2), System.Math.Abs(s.Units[0].Anchor.y - 5));
        Assert.AreEqual(1, recoil, "atacante recua 1 célula ao encostar no protetor");
        } finally { tuning.unitsOverlapInAction = prevOverlap; }
    }

    // ------------------------------------------------------------------ Rajada: força pela INT (SpellResolver.PushTilesFor)

    [TestCase(7, 1)]
    [TestCase(8, 2)]
    [TestCase(16, 3)]
    public void Gust_PushesByIntLikeTheGame(int intel, int cells)
    {
        // Rajada empurra 1, 2 ou 3 células conforme a INT de quem conjura (limiares 8 e 16). Jogo e simulador usam a mesma regra.
        var caster = Make("Caster", new Vector2Int(5, 5), Team.Enemy, 1, beast: true, fp: 1, intel: intel);
        var target = Make("Alvo", new Vector2Int(8, 5), Team.Player, 2, fp: 1, agi: 1);   // 2 células: fora do alcance corpo a corpo dele
        target.remainingReactions = 0;   // reação do round já gasta: o alvo não esquiva nem bloqueia, então o empurrão é o único movimento
        target.stats.VIT = 60;                   // HP máximo alto: o dano da Rajada com INT 16 não pode matar o alvo antes do empurrão
        target.currentHP = target.stats.MaxHP;   // começa com HP cheio
        var s = SimState.Capture(new List<Unit> { caster, target }, null, 1, 1);
        var pc = new SimPlan().Begin(s, 0, s.Units[0].Posture);
        Assume.That(pc.CanAddSpell("Gust", 0, 1, target.anchor), "magia legal");
        pc.AddSpell("Gust", 0, 1, target.anchor);
        pc.AddWait(s.Consts.TicksPerRound);   // o resto do round parado: a política não age depois da magia
        var pt = new SimPlan().Begin(s, 1, s.Units[1].Posture);
        pt.AddWait(s.Consts.TicksPerRound);   // o alvo espera o round inteiro; senão a política o faz andar sozinho
        var opp = OpponentPolicySet.Default(s);
        opp.ByIndex[0] = OpponentArchetype.Holder;
        opp.ByIndex[1] = OpponentArchetype.Holder;
        var run = SimExecutor.Start(s, new[] { pc, pt }, opp);
        run.RunToEnd();
        Assert.AreEqual(new Vector2Int(8 + cells, 5), s.Units[1].Anchor, $"INT {intel}: empurrado {cells} célula(s) para longe do conjurador");
    }

    // ------------------------------------------------------------------ Barreira física: segura o golpe, não empurra

    [Test]
    public void PhysBarrier_AbsorbsAll_DoesNotPushAttacker()
    {
        // Só o Bloquear empurra o atacante (AttackResolver.cs:469). Barreira física que segura o golpe inteiro (AbsorbedAll,
        // AttackResolver.cs:483) não marca BlockedBy: o atacante fica onde está e o alvo não perde HP.
        var beast = Make("Beast", new Vector2Int(5, 5), Team.Enemy, 1, beast: true);
        beast.stats.DEX = 30;   // acerto por cima de 50% (o simulador decide o golpe em P ≥ 50%)
        var human = Make("Human", new Vector2Int(8, 5), Team.Player, 2, agi: 1);   // encostado: garra de alcance 0
        human.physBarrier = 60;          // absorve o golpe inteiro
        human.remainingReactions = 0;    // sem Bloquear nem Esquivar: só a barreira age
        beast.remainingReactions = 0;    // o atacante também não esquiva o que o alvo fizer depois: o teste mede só o empurrão
        var s = SimState.Capture(new List<Unit> { beast, human }, null, 1, 1);
        var pa = new SimPlan().Begin(s, 0, Posture.Aggressive);
        Assume.That(pa.CanAddAttack(AttackMode.Unit, 1, false, false), "ataque legal");
        pa.AddAttack(AttackMode.Unit, 1, default, false, false, false);
        var ph = new SimPlan().Begin(s, 1, s.Units[1].Posture);
        ph.AddWait(s.Consts.TicksPerRound);
        var opp = OpponentPolicySet.Default(s);
        opp.ByIndex[1] = OpponentArchetype.Holder;
        var run = SimExecutor.Start(s, new[] { pa, ph }, opp);
        run.RunToEnd();
        Assert.AreEqual(s.Units[1].HpStart, s.Units[1].Hp, "a barreira absorveu o golpe inteiro");
        Assert.AreEqual(new Vector2Int(5, 5), s.Units[0].Anchor, "barreira não empurra o atacante");
    }
}
