// AiSearchTests.cs — comportamento do cérebro da IA (2026-12-06, WP-D): busca, coordenação, diretor, materializador,
// política de reação. EditMode, unidades soltas, sem cena e sem grade (tabuleiro plano). Orçamentos reduzidos para o
// teste ser rápido; tudo determinístico (sem prazo: RunSync).

using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class AiSearchTests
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

    private Unit Human(string name, Vector2Int at, uint id, float str = 5, float vit = 5)
    {
        var u = TestKit.Unit(name, at, 3);
        u.team = Team.Player;
        u.stats.STR = str; u.stats.VIT = vit;
        u.currentHP = u.stats.MaxHP; u.currentStamina = u.stats.MaxStamina; u.currentMana = u.stats.MaxMana;
        UnitRegistry.Register(id, u);
        _made.Add(u);
        return u;
    }

    private Unit Beast(string name, Vector2Int at, uint id, BeastRole role, int tier, params string[] grimoire)
    {
        var u = TestKit.Unit(name, at, 3);
        u.team = Team.Enemy;
        u.ownerId = BeastAI.OwnerId;
        u.aiTier = tier;
        u.aiRole = (int)role;
        u.grimoire = new List<string>(grimoire);
        if (role == BeastRole.Caster || role == BeastRole.Support) { u.stats.INT = 7; u.stats.WIS = 8; }
        else { u.stats.STR = 7; u.stats.VIT = 6; }
        u.currentHP = u.stats.MaxHP; u.currentStamina = u.stats.MaxStamina; u.currentMana = u.stats.MaxMana;
        UnitRegistry.Register(id, u);
        _made.Add(u);
        return u;
    }

    private AiConfig Cfg(int tier, int budget = 400)
    {
        var c = AiConfig.From(_t, tier, false);
        c.NodeBudget = budget;
        return c;
    }

    private static SimPlan PlanFor(IReadOnlyList<SimPlan> res, uint id)
    {
        foreach (var p in res) if (p.UnitId == id) return p;
        return null;
    }

    private static bool Has(SimPlan p, System.Func<SimAction, bool> f)
    {
        for (int i = 0; i < p.Count; i++) if (f(p.Actions[i])) return true;
        return false;
    }

    private static IReadOnlyList<SimPlan> Solve(SimState s, AiConfig cfg)
    {
        var ai = new AiDirector(s, cfg);
        ai.RunSync();
        Assert.IsTrue(ai.Done);
        return ai.Result;
    }

    // ------------------------------------------------------------------ determinismo e contrato

    [Test]
    public void SameState_SamePlans()
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 3, "StoneSkin", "Leap", "Fury", "Ember");
        Beast("B2", new Vector2Int(5, 10), 2, BeastRole.Caster, 3, "Ember", "WaterJet", "StoneShard", "MagicShield");
        Human("H1", new Vector2Int(13, 6), 3);
        Human("H2", new Vector2Int(14, 11), 4, str: 7);
        var units = new List<Unit>(_made);
        var r1 = Solve(SimState.Capture(units, null, 2, 99), Cfg(3, 300));
        var r2 = Solve(SimState.Capture(units, null, 2, 99), Cfg(3, 300));
        Assert.AreEqual(r1.Count, r2.Count);
        Assert.AreEqual(2, r1.Count);
        for (int i = 0; i < r1.Count; i++)
        {
            Assert.AreEqual(r1[i].UnitId, r2[i].UnitId);
            Assert.AreEqual(r1[i].ComputeHash(), r2[i].ComputeHash(), "mesmo estado + semente → mesmo plano");
        }
    }

    [Test]
    public void EveryPlan_SetsActivePostureAndReaction()
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 2, "StoneSkin", "Leap", "Fury", "Ember");
        Beast("B2", new Vector2Int(5, 10), 2, BeastRole.Support, 2, "Balm", "StoneSkin", "MagicShield", "WaterJet");
        Human("H1", new Vector2Int(12, 7), 3);
        var res = Solve(SimState.Capture(new List<Unit>(_made), null, 1, 5), Cfg(2, 300));
        Assert.AreEqual(2, res.Count);
        foreach (var p in res)
        {
            Assert.AreNotEqual(Posture.Neutral, p.Posture, "sempre uma postura ativa");
            Assert.IsTrue(p.DefaultReaction == ReactionKind.Dodge || p.DefaultReaction == ReactionKind.Block, "reação padrão explícita");
        }
    }

    // ------------------------------------------------------------------ sobrevivência

    [Test]
    public void LowHpBeast_RetreatsOrHeals_InsteadOfAttacking()
    {
        var b = Beast("B", new Vector2Int(5, 5), 1, BeastRole.Brute, 3, "Balm", "Leap", "StoneSkin");
        b.currentHP = Mathf.Max(1, b.stats.MaxHP * 15 / 100);
        Human("H", new Vector2Int(8, 5), 2, str: 12);
        var res = Solve(SimState.Capture(new List<Unit>(_made), null, 1, 3), Cfg(3, 500));
        var p = PlanFor(res, 1);
        Assert.IsNotNull(p);
        Assert.Greater(p.Count, 0, "não fica parada apanhando");
        Assert.AreNotEqual(ActionType.Attack, p.Actions[0].Type, "com 15% de vida não troca golpes primeiro");
        Assert.IsTrue(Has(p, a => a.Type == ActionType.Move || (a.Type == ActionType.Spell && (a.SpellId == "Balm" || a.SpellId == "Leap" || a.SpellId == "StoneSkin"))),
            "recua, pula ou se cura/protege");
    }

    [Test]
    public void Support_HealsWoundedAlly_AndAllyStaysInArea()
    {
        var sup = Beast("Sup", new Vector2Int(5, 5), 1, BeastRole.Support, 3, "Balm", "StoneSkin", "MagicShield", "WaterJet");
        var ally = Beast("Ally", new Vector2Int(8, 5), 2, BeastRole.Brute, 3, "StoneSkin", "Fury");
        ally.currentHP = Mathf.Max(1, ally.stats.MaxHP * 30 / 100);
        Human("H", new Vector2Int(30, 30), 3);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 11);
        var res = Solve(s, Cfg(3, 500));
        var p = PlanFor(res, 1);
        Assert.IsNotNull(p);
        Assert.IsTrue(Has(p, a => a.Type == ActionType.Spell && a.SpellId == "Balm" && a.TargetId == 2), "Bálsamo na aliada ferida");
        // o plano conjunto cura a aliada de verdade (ela não sai da área/alcance)
        var o = new SimOutcome();
        var plans = new SimPlan[res.Count];
        for (int i = 0; i < res.Count; i++) plans[i] = res[i];
        SimExecutor.RunRound(s, plans, OpponentPolicySet.Default(s), o);
        Assert.Greater(o.Heal[s.IndexOf(2)], 0, "a aliada recebe a cura no plano conjunto");
    }

    // ------------------------------------------------------------------ coordenação

    [Test]
    public void TwoBeasts_FocusTheSameKillableTarget()
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 3);
        Beast("B2", new Vector2Int(5, 9), 2, BeastRole.Brute, 3);
        Human("Weak", new Vector2Int(8, 7), 3);
        Human("Strong", new Vector2Int(8, 3), 4, vit: 9);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 21);
        // vida do fraco: mais do que uma fera tira sozinha, menos do que as duas juntas
        int weak = s.IndexOf(3), b1 = s.IndexOf(1);
        var solo = new SimPlan().Begin(s, b1, Posture.Aggressive);
        for (int k = 0; k < 4 && solo.CanAddAttack(AttackMode.Unit, weak, false, false); k++) solo.AddAttack(AttackMode.Unit, weak, s.Units[weak].Anchor, false, false, false);
        var o = new SimOutcome();
        var opp = OpponentPolicySet.Default(s); opp.ByIndex[weak] = OpponentArchetype.Holder; opp.ByIndex[s.IndexOf(4)] = OpponentArchetype.Holder;
        SimExecutor.RunRound(s, new[] { solo }, opp, o, 1);
        long one = o.DmgFromBeasts[weak];
        Assume.That(one, Is.GreaterThan(0), "a fera alcança o alvo");
        s.Units[weak].Hp = (int)Mathf.Max(100, one * 3 / 2);
        var res = Solve(s, Cfg(3, 600));
        uint t1 = FirstAttackTarget(PlanFor(res, 1)), t2 = FirstAttackTarget(PlanFor(res, 2));
        Assert.AreEqual(3u, t1, "B1 foca o alvo abatível");
        Assert.AreEqual(3u, t2, "B2 foca o mesmo alvo");
    }

    private static uint FirstAttackTarget(SimPlan p)
    {
        if (p == null) return 0;
        for (int i = 0; i < p.Count; i++)
            if (p.Actions[i].Type == ActionType.Attack || (p.Actions[i].Type == ActionType.Spell && p.Actions[i].Def != null && p.Actions[i].Def.effect == SpellEffect.Damage))
                return p.Actions[i].TargetId;
        return 0;
    }

    [Test]
    public void NoBeast_WalksIntoAllyLava_OrBlocksAlly()
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 3);
        Beast("B2", new Vector2Int(5, 9), 2, BeastRole.Brute, 3);
        Human("H", new Vector2Int(22, 7), 3);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 4);
        // lava da B2 numa faixa no caminho (fere aliadas, não quem fez)
        var lava = new SimZone { Kind = SpellEffect.ZoneLava, X0 = 10, Y0 = 0, X1 = 12, Y1 = 6, TicksLeft = 99, TickDamage = 3, CasterIdx = s.IndexOf(2) };
        s.Field.Add(lava);
        var res = Solve(s, Cfg(3, 500));
        var p1 = PlanFor(res, 1);
        var p2 = PlanFor(res, 2);
        Assert.IsNotNull(p1); Assert.IsNotNull(p2);
        int fp = s.Units[0].Fp;
        for (int i = 0; i < p1.Count; i++)
        {
            var a = p1.Actions[i];
            if (a.Type != ActionType.Move) continue;
            Assert.IsFalse(lava.Touches(a.Dest, fp), $"B1 não pisa na lava da aliada ({a.Dest})");
        }
        // reservas: as paradas finais não se sobrepõem e nenhuma andada termina no corpo final da outra
        var e1 = EndAnchor(s, p1, 0); var e2 = EndAnchor(s, p2, 1);
        Assert.IsFalse(SimRules.Overlap(e1, fp, e2, fp), "corpos finais não se sobrepõem");
        foreach (var (p, other) in new[] { (p1, e2), (p2, e1) })
            for (int i = 0; i < p.Count; i++)
                if (p.Actions[i].Type == ActionType.Move)
                    Assert.IsFalse(SimRules.Overlap(p.Actions[i].Dest, fp, other, fp), "andada não termina em cima da aliada");
    }

    private static Vector2Int EndAnchor(SimState s, SimPlan p, int idx)
    {
        var at = s.Units[idx].Anchor;
        for (int i = 0; i < p.Count; i++)
        {
            var a = p.Actions[i];
            if (a.Type == ActionType.Move) at = a.Dest;
            else if (a.Type == ActionType.Spell && a.Def != null && (a.Def.effect == SpellEffect.Leap || a.Def.effect == SpellEffect.Teleport)) at = a.Dest;   // Dest = onde o corpo para (o Dash pode parar antes do ponto mirado)
        }
        return at;
    }

    [Test]
    public void Caster_DoesNotCastElementalInsideMeleeReach()
    {
        Beast("C", new Vector2Int(5, 5), 1, BeastRole.Caster, 3, "Ember", "WaterJet", "StoneShard", "Leap");
        var h = Human("H", new Vector2Int(8, 5), 2, str: 9);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 8);
        var res = Solve(s, Cfg(3, 500));
        var p = PlanFor(res, 1);
        Assert.IsNotNull(p);
        var at = s.Units[0].Anchor; int fp = s.Units[0].Fp;
        int hi = s.IndexOf(2);
        int reach = s.Units[hi].AttackRange(s.Consts);
        Assume.That(SimRules.Gap(at, fp, s.Units[hi].Anchor, s.Units[hi].Fp), Is.LessThanOrEqualTo(reach), "começa no alcance corpo a corpo");
        for (int i = 0; i < p.Count; i++)
        {
            var a = p.Actions[i];
            if (a.Type == ActionType.Move) at = a.Dest;
            else if (a.Type == ActionType.Spell && a.Def != null)
            {
                if (a.Def.effect == SpellEffect.Leap || a.Def.effect == SpellEffect.Teleport) { at = a.TargetTile; continue; }
                if (!a.Def.IsPhysical)
                    Assert.Greater(SimRules.Gap(at, fp, s.Units[hi].Anchor, s.Units[hi].Fp), reach, $"{a.SpellId} conjurada no alcance corpo a corpo");
            }
        }
    }

    [TestCase(false, "MagicShield")]   // inimigo de força: nada de escudo mágico
    [TestCase(true, "StoneSkin")]      // inimigo de mente: nada de defesa física
    public void Shield_FollowsEnemyAttributes(bool caster, string wrong)
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 3, "StoneSkin", "MagicShield");
        var h = Human("H1", new Vector2Int(9, 5), 2, str: caster ? 1 : 10);
        if (caster) { h.stats.INT = 12; h.stats.WIS = 12; h.stats.AGI = 1; h.currentHP = h.stats.MaxHP; h.currentMana = h.stats.MaxMana; }
        var st = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        var res = Solve(st, Cfg(3, 600));
        Assert.IsFalse(Has(PlanFor(res, 1), a => a.Type == ActionType.Spell && a.SpellId == wrong), "não levanta " + wrong);
    }

    [Test]
    public void Target_PrefersTheCasterByItsSheet()
    {
        Beast("B1", new Vector2Int(5, 7), 1, BeastRole.Brute, 3, "Fury");
        Human("Brute", new Vector2Int(8, 10), 2, str: 8);
        var mage = Human("Mage", new Vector2Int(8, 4), 3, str: 1);
        mage.stats.INT = 10; mage.stats.WIS = 8; mage.currentHP = mage.stats.MaxHP; mage.currentMana = 0;   // sem Mana o modelo não prevê fuga: sobra só a escolha pela ficha
        mage.grimoire = new List<string> { "Ember" };   // conjurador = tem magia de dano e mente acima da força
        var st = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        var res = Solve(st, Cfg(3, 600));
        var plan = PlanFor(res, 1);
        var dump = "";
        for (int i = 0; i < plan.Count; i++) dump += $"{plan.Actions[i].Type} alvo={plan.Actions[i].TargetId} magia={plan.Actions[i].SpellId}; ";
        Assert.AreEqual(3u, FirstAttackTarget(plan), "ataca quem conjura: " + dump);
    }

    [Test]
    public void ShareBoost_ChosenWhenAlliesAreNear()
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 2, "StoneSkin", "Fury");
        // 2026-12-06: aliadas encostadas (Gap 1) — Compartilhar 1 alcança Gap ≤ 1 (antes o teste dependia do erro de contar Gap ≤ 2)
        Beast("B2", new Vector2Int(8, 5), 2, BeastRole.Skirmisher, 2, "Flow");
        Beast("B3", new Vector2Int(5, 8), 3, BeastRole.Caster, 2, "Ember");
        Human("H1", new Vector2Int(14, 5), 4, str: 10);
        Human("H2", new Vector2Int(14, 10), 5, str: 10);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        // o gerador oferece Compartilhar (aliadas a ≤ 1 célula da B1)
        var cfg = Cfg(2, 700);
        var planner = new TeamPlanner(s, cfg);
        planner.SeedBaselines();
        var cands = new List<Cand>();
        var p0 = new SimPlan().Begin(s, 0, Posture.Defensive);
        planner.Gen.Generate(p0, 0, cands, 64);
        Assert.IsTrue(cands.Exists(c => c.Kind == CandKind.Spell && SpellBoosts.Level(c.Boosts, SpellBoost.Share) > 0), "Compartilhar gerado com aliadas perto");
        // e a busca escolhe um buff compartilhado em algum plano do time
        var res = Solve(s, cfg);
        bool shared = false;
        foreach (var p in res) shared |= Has(p, a => a.Type == ActionType.Spell && SpellBoosts.Level(a.Boosts, SpellBoost.Share) > 0);
        Assert.IsTrue(shared, "buff compartilhado escolhido");
    }

    [Test]
    public void ShareLevel_MatchesAllyGap()
    {
        // Aliada a Gap 2: Compartilhar 1 não alcança ninguém (não gera); Compartilhar 2 alcança (gera, se o tier deixa).
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Support, 5, "StoneSkin");
        Beast("B2", new Vector2Int(9, 5), 2, BeastRole.Brute, 5, "Fury");
        Human("H1", new Vector2Int(14, 5), 3, str: 10);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        Assume.That(SimRules.Gap(s.Units[0].Anchor, s.Units[0].Fp, s.Units[1].Anchor, s.Units[1].Fp), Is.EqualTo(2));
        var planner = new TeamPlanner(s, Cfg(5, 200));
        var cands = new List<Cand>();
        var p0 = new SimPlan().Begin(s, 0, Posture.Defensive);
        planner.Gen.Generate(p0, 0, cands, 64);
        Assert.IsFalse(cands.Exists(c => c.Kind == CandKind.Spell && SpellBoosts.Level(c.Boosts, SpellBoost.Share) == 1), "Compartilhar 1 sem receptor não é gerado");
    }

    [Test]
    public void Guard_BruteInFront_MovesToCellBetweenHurtSupportAndEnemy()
    {
        // Interpor no planejamento (2026-12-13): Bruto inteiro ao lado de uma Suporte ferida. A célula entre ela e o
        // inimigo (encostada na Suporte, mais perto do humano) entra nas andadas geradas.
        // A Suporte é a alvo mais perto do humano (ele ataca ela); o Bruto está atrás, com alcance até a frente dela.
        var bruto = Beast("B1", new Vector2Int(1, 5), 1, BeastRole.Brute, 5);
        var supp = Beast("B2", new Vector2Int(6, 5), 2, BeastRole.Support, 5);
        supp.currentHP = supp.stats.MaxHP / 2;
        Human("H1", new Vector2Int(12, 5), 3, str: 10);   // perto o bastante para atacar a Suporte nesta rodada
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        // célula de guarda: encostada na Suporte (coluna 9, de frente para ela; a diagonal também conta) e do lado do humano
        static bool IsGuard(Vector2Int d) => d.x == 9 && d.y >= 2 && d.y <= 8;
        var planner = new TeamPlanner(s, Cfg(5, 200));
        planner.SeedBaselines();
        var cands = new List<Cand>();
        var p0 = new SimPlan().Begin(s, 0, Posture.Aggressive);
        planner.Gen.Generate(p0, 0, cands, 64);
        Assert.IsTrue(cands.Exists(c => c.Kind == CandKind.Move && IsGuard(c.Dest)),
            "a célula de guarda (encostada na Suporte, do lado do inimigo) entra nas andadas");
        // e a busca leva o Bruto até ela em algum plano do time
        var res = Solve(s, Cfg(5, 200));
        bool guarded = false;
        foreach (var p in res) guarded |= Has(p, a => a.Type == ActionType.Move && IsGuard(a.Dest));
        Assert.IsTrue(guarded, "a busca escolhe a célula de guarda em algum plano");
    }

    [Test]
    public void Leap_GeneratesRangeAndImpactCombo_ToLandOnFarTarget()
    {
        // 2026-12-08: o Salto virou Dash (avanço reto que empurra). O Impacto dá dano no bloqueador.
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 5, "Leap");
        Human("H1", new Vector2Int(30, 5), 2);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        var planner = new TeamPlanner(s, Cfg(5, 200));
        planner.SeedBaselines();
        var cands = new List<Cand>();
        var p0 = new SimPlan().Begin(s, 0, Posture.Aggressive);
        planner.Gen.Generate(p0, 0, cands, 128);
        var leaps = cands.FindAll(c => c.Kind == CandKind.Spell && c.SpellId == "Leap");
        Assert.IsNotEmpty(leaps, "dash gerado");
        Assert.IsTrue(leaps.Exists(c => SpellBoosts.Level(c.Boosts, SpellBoost.Impact) > 0), "Dash com Impacto gerado");
    }

    [Test]
    public void Brute_NeverCastsIntScalingDamage()
    {
        // 2026-12-06 (Marcus): feras preferiam magias de INT; o Bruto usa físicas.
        var b = Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 3, "Ember", "WaterJet", "StoneShard", "Fury", "StoneSkin");
        b.stats.INT = 9; b.currentMana = b.stats.MaxMana;
        Human("H1", new Vector2Int(9, 5), 2);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 6);
        var planner = new TeamPlanner(s, Cfg(3, 200));
        planner.SeedBaselines();
        var cands = new List<Cand>();
        planner.Gen.Generate(new SimPlan().Begin(s, 0, Posture.Aggressive), 0, cands, 128);
        Assert.IsFalse(cands.Exists(c => c.Kind == CandKind.Spell && (c.SpellId == "Ember" || c.SpellId == "WaterJet" || c.SpellId == "StoneShard")),
            "Bruto não gera magia de dano que escala com INT");
    }

    [Test]
    public void FullHpBrute_EvenTrade_Attacks()
    {
        Beast("B", new Vector2Int(5, 5), 1, BeastRole.Brute, 2, "StoneSkin");
        Human("H", new Vector2Int(8, 5), 2);
        var res = Solve(SimState.Capture(new List<Unit>(_made), null, 1, 2), Cfg(2, 400));
        var p = PlanFor(res, 1);
        Assert.IsTrue(Has(p, a => a.Type == ActionType.Attack), "troca equilibrada e vida cheia: ataca (sem tartaruga)");
    }

    // ------------------------------------------------------------------ erros propositais

    [Test]
    public void TierOneMistakes_AreReproducible_AndRespectDeathCap()
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 1, "StoneSkin", "Leap", "Fury", "Ember");
        Beast("B2", new Vector2Int(5, 10), 2, BeastRole.Caster, 1, "Ember", "WaterJet", "StoneShard", "MagicShield");
        Human("H1", new Vector2Int(11, 6), 3);
        Human("H2", new Vector2Int(12, 11), 4);
        var units = new List<Unit>(_made);
        var cfg = Cfg(1, 300); cfg.MistakePermille = 1000;
        var d1 = new AiDirector(SimState.Capture(units, null, 4, 1234), cfg); d1.RunSync();
        var d2 = new AiDirector(SimState.Capture(units, null, 4, 1234), cfg); d2.RunSync();
        Assert.AreEqual(d1.Result.Count, d2.Result.Count);
        for (int i = 0; i < d1.Result.Count; i++)
        {
            Assert.AreEqual(d1.Result[i].ComputeHash(), d2.Result[i].ComputeHash(), "erro reproduzível pela semente");
            Assert.AreEqual(d1.Result[i].Note, d2.Result[i].Note);
            Assert.AreNotEqual(Posture.Neutral, d1.Result[i].Posture, "o erro nunca tira a postura");
        }
        int cap = _t.aiMistakeMaxDeathPct * 10;
        var planner = d1.Planner;
        for (int k = 0; k < planner.Beasts.Count; k++)
        {
            var res = PlanFor(d1.Result, planner.State.Units[planner.Beasts[k]].Info.Id);
            if (res == null || res.Note != "erro: alternativa") continue;
            // a alternativa escolhida tem morte própria abaixo do teto (ou o melhor já estava acima e nada mudou)
            var o = new SimOutcome();
            var plans = new SimPlan[d1.Result.Count];
            for (int i = 0; i < plans.Length; i++) plans[i] = d1.Result[i];
            SimExecutor.RunRound(planner.State, plans, planner.Opp.Variants(false)[0].Set, o, 1);
            Assert.LessOrEqual(planner.Eval.DeathOf(o, planner.Beasts[k]), cap + 100, "erro não escolhe plano suicida");
        }
        Assert.AreEqual(TeamPlanner.MistakeSeed(1, 2, 3), TeamPlanner.MistakeSeed(1, 2, 3));
        Assert.AreNotEqual(TeamPlanner.MistakeSeed(1, 2, 3), TeamPlanner.MistakeSeed(1, 3, 3));
    }

    // ------------------------------------------------------------------ materializador

    [Test]
    public void MaterializedWires_AreValid()
    {
        var b1 = Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 3, "StoneSkin", "Leap", "Fury", "Ember");
        var b2 = Beast("B2", new Vector2Int(5, 10), 2, BeastRole.Support, 3, "Balm", "StoneSkin", "MagicShield", "WaterJet");
        b2.currentHP = b2.stats.MaxHP / 2;
        Human("H1", new Vector2Int(11, 6), 3);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 77);
        var res = Solve(s, Cfg(3, 400));
        foreach (var p in res)
        {
            var unit = UnitRegistry.Get(p.UnitId);
            var w = PlanMaterializer.ToWire(p, unit);
            Assert.IsTrue(w.hostAi && w.aiPlanned);
            Assert.AreEqual((int)p.Posture, w.posture);
            Assert.AreEqual((int)p.DefaultReaction, w.defaultReaction);
            Assert.AreEqual((int)p.ReactionMode, w.reactionMode);
            Assert.IsTrue(PlanMaterializer.Validate(w, unit, out var why), why);
            var locked = PlanMaterializer.ToLockedDraft(w, unit);
            Assert.IsTrue(locked.Locked);
            Assert.AreEqual(w.sequence.Count, locked.Blocks.Count);
        }
    }

    [Test]
    public void Builder_ChargesBonusStaminaUpfront_LikeTheGame()
    {
        // 2026-12-06: o jogo cobra a Stamina do golpe poderoso no COMEÇO do round. Respirar antes não paga o bônus.
        var b = Beast("B", new Vector2Int(5, 5), 1, BeastRole.Brute, 3, "StoneSkin");
        b.currentStamina = 0;
        Human("H", new Vector2Int(7, 5), 2);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 1);
        int bi = s.IndexOf(1), hi = s.IndexOf(2);
        var p = new SimPlan().Begin(s, bi, b.posture);
        Assume.That(p.ProjSta, Is.EqualTo(0));
        Assume.That(p.CanAddBreathe(), Is.True);
        p.AddBreathe();
        Assert.IsFalse(p.CanAddAttack(AttackMode.Unit, hi, true, false), "Respirar não paga bônus cobrado no começo");
        Assert.IsTrue(p.CanAddAttack(AttackMode.Unit, hi, false, false), "golpe normal continua legal");
    }

    [Test]
    public void SearchPlans_SurviveMaterialization_WithoutCuts()
    {
        // Pouca Stamina/Mana: todo plano emitido pela busca tem de passar inteiro pelo materializador (sem corte).
        var b1 = Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 3, "StoneSkin", "Fury", "Leap");
        var b2 = Beast("B2", new Vector2Int(5, 8), 2, BeastRole.Skirmisher, 3, "Fury", "Ember");
        var b3 = Beast("B3", new Vector2Int(4, 11), 3, BeastRole.Caster, 3, "Ember", "Balm", "MagicShield");
        b1.currentStamina = 0; b2.currentStamina = 1; b3.currentMana = 1; b3.currentStamina = 1;
        Human("H1", new Vector2Int(8, 6), 4);
        Human("H2", new Vector2Int(9, 9), 5);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 5);
        var res = Solve(s, Cfg(3, 400));
        foreach (var p in res)
        {
            var unit = UnitRegistry.Get(p.UnitId);
            var w = PlanMaterializer.ToWire(p, unit);
            Assert.IsTrue(PlanMaterializer.Validate(w, unit, out var why), why);
            int atk = 0, spl = 0;
            for (int i = 0; i < p.Count; i++)
            {
                if (p.Actions[i].Type == ActionType.Attack) atk++;
                else if (p.Actions[i].Type == ActionType.Spell) spl++;
            }
            Assert.AreEqual(atk, w.attacks.Count, $"{unit.unitName}: ataques cortados pelo materializador");
            Assert.AreEqual(spl, w.spells.Count, $"{unit.unitName}: magias cortadas pelo materializador");
        }
    }

    [Test]
    public void Wire_KeepsSpellPaidByPlannedPostureGain()
    {
        // Conjuradora com 0 de Mana planeja Serena (+WIS → +Mana máxima, o ganho entra no atual) e Brasa: a magia fica.
        var c = Beast("C", new Vector2Int(5, 5), 1, BeastRole.Caster, 3, "Ember");
        c.currentMana = 0;
        Human("H", new Vector2Int(9, 5), 2);
        var s = SimState.Capture(new List<Unit>(_made), null, 1, 1);
        var p = new SimPlan().Begin(s, 0, Posture.Serene);
        Assume.That(p.ProjMana, Is.GreaterThanOrEqualTo(1), "Serena dá Mana suficiente");
        Assume.That(p.CanAddSpell("Ember", 0, 1, s.Units[1].Anchor), Is.True);
        p.AddSpell("Ember", 0, 1, s.Units[1].Anchor);
        var w = PlanMaterializer.ToWire(p, c);
        Assert.AreEqual(1, w.spells.Count, "a magia paga pelo ganho da postura fica no wire");
        Assert.IsTrue(PlanMaterializer.Validate(w, c, out var why), why);
        // sem o ganho (postura atual) o mesmo plano é cortado
        var p2 = new SimPlan().Begin(s, 0, c.posture);
        p2.Actions[0] = p.Actions[0]; p2.Count = 1;
        var w2 = PlanMaterializer.ToWire(p2, c);
        Assert.AreEqual(0, w2.sequence.Count, "sem Mana a cauda ilegal sai");
    }

    // ------------------------------------------------------------------ diretor

    [Test]
    public void ForceFinish_AfterOneSlice_ReturnsBaselineForAllBeasts()
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 5, "StoneSkin", "Leap", "Fury", "Ember");
        Beast("B2", new Vector2Int(5, 10), 2, BeastRole.Caster, 5, "Ember", "WaterJet", "StoneShard", "MagicShield");
        Beast("B3", new Vector2Int(5, 15), 3, BeastRole.Support, 5, "Balm", "StoneSkin");
        Human("H1", new Vector2Int(12, 6), 4);
        var cfg = AiConfig.From(_t, 5, false);   // orçamento cheio: não termina numa fatia
        var ai = new AiDirector(SimState.Capture(new List<Unit>(_made), null, 3, 5), cfg);
        var snaps = new List<(List<PlanDraft> d, bool locked)>();
        ai.Snapshot += (d, l) => snaps.Add((d, l));
        var run = ai.Run();
        run.MoveNext();   // 1ª fatia: baseline de todas garantido
        Assert.IsTrue(ai.Planner.BaselineDone);
        ai.ForceFinish();
        Assert.IsTrue(ai.Done);
        Assert.AreEqual(3, ai.Result.Count, "toda fera tem plano");
        foreach (var p in ai.Result) Assert.AreNotEqual(Posture.Neutral, p.Posture);
        Assert.IsTrue(snaps.Count > 0 && snaps[snaps.Count - 1].locked, "foto final travada");
        var last = snaps[snaps.Count - 1].d;
        Assert.AreEqual(3, last.Count);
        int maxRev = 0;
        for (int i = 0; i < snaps.Count - 1; i++) foreach (var d in snaps[i].d) maxRev = Mathf.Max(maxRev, d.Rev);
        foreach (var d in last) { Assert.IsTrue(d.Locked); Assert.AreEqual(3, d.RoundNum); Assert.Greater(d.Rev, maxRev, "rev travada = máx + 1"); }
        ai.ForceFinish();   // idempotente
        Assert.AreEqual(3, ai.Result.Count);
    }

    [Test]
    public void Cancel_ClearsResult()
    {
        Beast("B1", new Vector2Int(5, 5), 1, BeastRole.Brute, 2);
        Human("H1", new Vector2Int(12, 6), 2);
        var ai = new AiDirector(SimState.Capture(new List<Unit>(_made), null, 1, 5), Cfg(2, 200));
        var run = ai.Run();
        run.MoveNext();
        ai.Cancel();
        Assert.IsFalse(run.MoveNext());
        Assert.AreEqual(0, ai.Result.Count);
    }

    // ------------------------------------------------------------------ reação

    [Test]
    public void ReactionPolicy_ProtectsCast_AndRespectsReserve()
    {
        var view = new ReactorView { Hp = 20, MaxHp = 20, Sta = 6, AGI = 6, VIT = 4, Mode = BeastReactionMode.ProtectCast, CastInProgress = true, Reserve = 2, HitAgainCost = 1 };
        int defMask = SimReactions.Bit(ReactionKind.Dodge) | SimReactions.Bit(ReactionKind.Block);
        Assert.AreEqual(ReactionKind.None, BeastReactionPolicy.PickPure(view, defMask, default, (int)BeastRole.Caster, 0, 1, 1), "protege a conjuração");
        view.ExpectedIncoming = 25;
        Assert.AreNotEqual(ReactionKind.None, BeastReactionPolicy.PickPure(view, defMask, default, (int)BeastRole.Caster, 0, 1, 1), "golpe letal: reage mesmo conjurando");
        var tired = new ReactorView { Hp = 20, MaxHp = 20, Sta = 2, AGI = 6, VIT = 4, Reserve = 2, HitAgainCost = 1 };
        Assert.AreEqual(ReactionKind.None, BeastReactionPolicy.PickPure(tired, defMask, default, (int)BeastRole.Brute, 0, 1, 1), "não gasta a reserva com HP alto");
        var guard = new ReactorView { Hp = 20, MaxHp = 20, Sta = 6, AGI = 4, VIT = 6, Reserve = 2 };
        var hurtCaster = new ProtectView { Valid = true, Hp = 10, MaxHp = 20 };
        Assert.AreEqual(ReactionKind.Intercept, BeastReactionPolicy.PickPure(guard, SimReactions.Bit(ReactionKind.Intercept), hurtCaster, (int)BeastRole.Brute, (int)BeastRole.Caster, 1, 1), "Bruto interpõe pela conjuradora");
        // determinístico
        Assert.AreEqual(BeastReactionPolicy.PickPure(view, defMask, default, 2, 0, 1, 1), BeastReactionPolicy.PickPure(view, defMask, default, 2, 0, 1, 1));
    }

    [Test]
    public void ReactionPolicy_SimAndGameAgree()
    {
        // 2026-12-06: a simulação e o jogo decidem a reação de uma fera esperta com a MESMA regra (mesma vista/máscara).
        var b = Beast("B", new Vector2Int(5, 5), 1, BeastRole.Brute, 3);
        var c = Beast("C", new Vector2Int(6, 5), 2, BeastRole.Caster, 3);
        Human("H", new Vector2Int(8, 5), 3);
        var kinds = new[] { ReactionKind.Dodge, ReactionKind.Block, ReactionKind.CounterAttack, ReactionKind.HitAgain, ReactionKind.Intercept };
        var modes = new[] { BeastReactionMode.Default, BeastReactionMode.Aggressive, BeastReactionMode.Defensive, BeastReactionMode.ProtectCast };
        int[] stas = { 0, 2, b.stats.MaxStamina };
        int[] hps = { b.stats.MaxHP, b.stats.MaxHP / 2, Mathf.Max(1, b.stats.MaxHP / 5) };
        c.currentHP = c.stats.MaxHP / 2;
        foreach (var mode in modes)
        foreach (var def in new[] { ReactionKind.None, ReactionKind.Dodge, ReactionKind.Block })
        foreach (int sta in stas)
        foreach (int hp in hps)
        {
            b.reactionMode = mode; b.defaultReaction = def; b.currentStamina = sta; b.currentHP = hp;
            var s = SimState.Capture(new List<Unit>(_made), null, 1, 1);
            int bi = s.IndexOf(1), ci = s.IndexOf(2);
            for (int m = 1; m < 1 << kinds.Length; m++)
            {
                var opts = new List<ReactionKind>();
                int mask = 0;
                for (int k = 0; k < kinds.Length; k++) if ((m & (1 << k)) != 0) { opts.Add(kinds[k]); mask |= SimReactions.Bit(kinds[k]); }
                bool icpt = opts.Contains(ReactionKind.Intercept);
                var game = BeastReactionPolicy.Pick(b, opts, icpt ? c : null);
                // o simulador recebe o dano esperado real, mas a regra da fera esperta o ignora (o jogo não o sabe)
                var sim = SimReactions.Pick(s, bi, mask, icpt ? ci : -1, 100000);
                Assert.AreEqual(game, sim, $"modo {mode}, padrão {def}, Sta {sta}, HP {hp}, opções {string.Join(",", opts)}");
            }
        }
    }

    [Test]
    public void ReactionPolicy_LegacyBeastKeepsOldRule()
    {
        var b = Beast("B", new Vector2Int(5, 5), 1, BeastRole.Brute, 0);
        b.stats.AGI = 3; b.stats.VIT = 8;
        var opts = new List<ReactionKind> { ReactionKind.Dodge, ReactionKind.Block };
        Assert.AreEqual(ReactionKind.Block, BeastReactionPolicy.Pick(b, opts, null));
        Assert.AreEqual(ReactionKind.CounterAttack, BeastReactionPolicy.Pick(b, new List<ReactionKind> { ReactionKind.CounterAttack, ReactionKind.Dodge }, null));
        Assert.AreEqual(ReactionKind.None, BeastReactionPolicy.Pick(b, new List<ReactionKind>(), null));
    }
}
