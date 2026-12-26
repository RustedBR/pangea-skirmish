using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Regras do combate em vigor (2026-11-14): dano, defesa, esquiva, reações, ticks e magias.</summary>
public class CombatRulesTests
{
    private GameTuning _t;
    [SetUp] public void SetUp() => _t = TestKit.LoadTuning();

    // ── Dano ──
    [Test]
    public void Melee_ScalesWithStr_1To1()
    {
        var st = TestKit.Stats(str: 10, dex: 0);
        WeaponDef.ApplyTo(st, WeaponCatalog.Get("IronSword"), _t);
        Assert.IsTrue(st.strScalesDamage);
        Assert.AreEqual(1f, _t.statFormulas.dmgPctPerAttr, 1e-4f, "GDD-028 1:1: STR 1 ponto = +1 dano/tile (sem fração)");
        // 2026-11-29: o golpe CHEIO (forma inteira no alvo) vale arma + STR; o valor por tile é ele ÷ células da forma.
        // Conta nova: STR × k + bônus por tile (Espada de Ferro: 10×1 + 1×5 no teto).
        var iw = WeaponCatalog.Get("IronSword"); var cv = st.Curve;
        Assert.AreEqual(10f * iw.attrK + iw.tileBonus * iw.tileCap, cv.Total(cv.Count(99)), 0.01f);
    }

    [Test]
    public void Ranged_ScalesWithDex_1To1()
    {
        var st = TestKit.Stats(str: 0, dex: 10);
        WeaponDef.ApplyTo(st, WeaponCatalog.Get("LongBow"), _t);
        Assert.IsTrue(st.dexScalesDamage);
        Assert.AreEqual(1f, _t.statFormulas.dexDmgPctPerAttr, 1e-4f, "GDD-028 1:1: DEX 1 ponto = +1 dano/tile (sem fração)");
        var lb = WeaponCatalog.Get("LongBow"); var cv = st.Curve;
        Assert.AreEqual(10f * lb.attrK + lb.tileBonus * lb.tileCap, cv.Total(cv.Count(99)), 0.01f);   // DEX 10 × 3 + 5 = 35
    }

    [Test]
    public void Weapons_1To1_NoHandPenalty()
    {
        Assert.AreEqual(1f, _t.oneHandDamageMult, 1e-4f, "GDD-028: arma de uma mão sem penalidade");
        Assert.AreEqual(1f, _t.offhandDamageMult, 1e-4f, "GDD-028: mão esquerda sem penalidade");
    }

    [Test]
    public void Defense_GrowsWithVit_AndWis()
    {
        Assert.Greater(TestKit.Stats(vit: 12).PhysicalDefense, TestKit.Stats(vit: 2).PhysicalDefense);
        Assert.Greater(TestKit.Stats(wis: 12).MagicDefense, TestKit.Stats(wis: 2).MagicDefense);
    }

    // ── Esquiva e reações ──
    [Test]
    public void Dodge_IsFractionOfTiles_CappedAt80Percent()
    {
        var u = TestKit.Unit(agi: 6);
        try
        {
            Assert.AreEqual(0.30f, AttackResolver.DodgeFrac(u), 1e-4f, "5% por AGI");
            u.stats.AGI = 30;
            Assert.AreEqual(0.80f, AttackResolver.DodgeFrac(u), 1e-4f, "teto 80% (2026-12-06)");
            Assert.AreEqual(5, AttackResolver.DodgeTilesFor(u, 6), "80% de 6 tiles, arredondado");
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void ReactionCosts_AndCounterStrength()
    {
        Assert.AreEqual(2, Unit.ReactionCost(ReactionKind.Dodge), "esquivar");
        Assert.AreEqual(1, Unit.ReactionCost(ReactionKind.Block), "bloquear");
        Assert.AreEqual(3, Unit.ReactionCost(ReactionKind.CounterAttack), "contra-atacar");
        Assert.AreEqual(1, Unit.ReactionCost(ReactionKind.HitAgain), "olho certeiro");
        Assert.AreEqual(1f, _t.aooDamageMult, 1e-4f, "GDD-028: contra-ataque com 100% do dano");
        Assert.AreEqual(0.60f, _t.trueAimCritBonus, 1e-4f);
    }

    // ── Magias ──
    [Test]
    public void SpellValues_1To1_AndFreeAimBonus()
    {
        Assert.AreEqual(1f, _t.spellValueMult, 1e-4f, "GDD-028 1:1: sem redução de 25% no valor das magias");
        var u = TestKit.Unit(intel: 6);
        try
        {
            var locked = new PlannedSpell { SpellId = "Ember", TargetUnit = u, TargetTile = u.anchor };
            var tile = new PlannedSpell { SpellId = "Ember", TargetTile = new Vector2Int(9, 9) };
            Assert.IsFalse(SpellResolver.IsFreeAim(locked));
            Assert.IsTrue(SpellResolver.IsFreeAim(tile), "magia de dano mirada num tile = mira livre");
            Assert.AreEqual(Mathf.RoundToInt(SpellResolver.Amount(u, tile.Def) * _t.freeAimDamageMult), SpellResolver.AmountFor(u, tile));
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void SpellDurations_AreInRounds()
    {
        foreach (var s in SpellCatalog.All())
            if (s.durationRounds > 0)
                Assert.AreEqual(s.durationRounds * _t.ticksPerRound, SpellResolver.DurationTicks(s), s.id);
        StringAssert.Contains("round", SpellResolver.DurationText(SpellCatalog.Get("Ember")));
    }

    [Test]
    public void PhysicalSpells_SplitCost_HalfStamina()
    {
        var leap = SpellCatalog.Get("Leap");
        Assert.AreEqual(leap.cost / 2, leap.StaminaPart);
        Assert.AreEqual(leap.cost - leap.cost / 2, leap.ManaPart);
        Assert.AreEqual(0, SpellCatalog.Get("Ember").StaminaPart, "elemental: só Mana");
    }

    [Test]
    public void PresetBag_SwapsKeepWhatTheCharacterOwns()
    {
        var p = new CharacterPreset { weaponId = "IronSword", offhandId = "WoodenShield", headId = "LeatherHelm", torsoId = "LeatherVest", legsId = "LeatherBoots", level = 4 };
        p.backpack = new System.Collections.Generic.List<string> { "IronHelm", "WoodenStaff", "pot:heal" };
        var old = PlayerProfile.Clone(p);
        Assert.IsTrue(Loot.Equip(p, 0, out _), "elmo da mochila");
        Assert.AreEqual("IronHelm", p.headId);
        Assert.AreEqual("LeatherHelm", p.backpack[0], "o antigo volta no mesmo lugar");
        int i = p.backpack.IndexOf("WoodenStaff");
        Assert.IsTrue(Loot.Equip(p, i, out _), "cajado de 2 mãos");
        Assert.AreEqual("", p.offhandId, "2 mãos tira o escudo");
        Assert.Contains("WoodenShield", p.backpack);
        Assert.Contains("IronSword", p.backpack);
        Assert.IsFalse(Loot.Equip(p, p.backpack.IndexOf("WoodenShield"), out _), "escudo não entra com arma de 2 mãos");
        Assert.IsFalse(Loot.Equip(p, p.backpack.IndexOf("pot:heal"), out _), "poção não equipa");
        Assert.IsFalse(Loot.Unequip(p, ItemSlot.RightHand, out _), "mão direita não esvazia");
        Assert.IsTrue(Loot.Unequip(p, ItemSlot.Legs, out _));
        Assert.IsTrue(PlayerProfile.SameOwned(old, p), "trocar com a mochila não cria nem some item");
        p.backpack.Add("ChainMail");
        Assert.IsFalse(PlayerProfile.SameOwned(old, p));
    }

    [Test]
    public void Boosts_CopyTheSpell_AndChargeByKind()
    {
        var ember = SpellCatalog.Get("Ember");
        int packed = SpellBoosts.WithLevel(SpellBoosts.WithLevel(0, SpellBoost.Power, 1), SpellBoost.Effect, 2);
        var b = SpellBoosts.Apply(ember, packed);
        Assert.AreNotSame(ember, b);
        Assert.AreEqual(ember.durationRounds + 2 * SpellBoosts.EffectRounds, b.durationRounds, "Duração nível 2");
        Assert.AreEqual(ember.StaminaPart, b.StaminaPart, "elemental: incremento não gasta Stamina");
        Assert.AreEqual(ember.ManaPart + SpellBoosts.Cost(ember, SpellBoost.Power) + 2 * SpellBoosts.Cost(ember, SpellBoost.Effect), b.ManaPart);
        Assert.AreEqual(0, ember.boostCost, "o catálogo não muda");
        var fury = SpellCatalog.Get("Fury");
        var fb = SpellBoosts.Apply(fury, SpellBoosts.WithLevel(0, SpellBoost.Power, 1));
        Assert.AreEqual(fury.ManaPart, fb.ManaPart, "física: incremento não gasta Mana");
        Assert.AreEqual(fury.StaminaPart + SpellBoosts.Cost(fury, SpellBoost.Power), fb.StaminaPart);
        Assert.IsTrue(SpellBoosts.Allowed(SpellCatalog.Get("Fury"), SpellBoost.Power), "físicas também incrementam");
        Assert.IsTrue(SpellBoosts.Allowed(SpellCatalog.Get("Leap"), SpellBoost.Range));
    }

    [Test]
    public void LockedSpell_CentersOnTarget_WithItsOwnSize()
    {
        var caster = TestKit.Unit("Maga");
        var beast = TestKit.Unit("Fera", new Vector2Int(10, 10), footprint: 1);
        try
        {
            var sp = new PlannedSpell { SpellId = "Ember", TargetTile = beast.anchor, TargetUnit = beast };
            Assert.AreEqual(beast.anchor, SpellResolver.AimCenter(caster, sp));
            CollectionAssert.AreEqual(new[] { beast.anchor }, SpellResolver.PreviewCells(caster, sp));
        }
        finally { Object.DestroyImmediate(caster.gameObject); Object.DestroyImmediate(beast.gameObject); }
    }

    // ── Planejamento ──
    [Test]
    public void Plan_CountsConcentrateAndCarriedAction()
    {
        var u = TestKit.Unit();
        try
        {
            u.currentMana = 0;
            u.BeginPlanning();
            u.actionSequence.Add(new ScheduledAction { Type = ActionType.Concentrate });
            u.RecomputeTickBudget();
            Assert.IsTrue(u.CanFitSpell(SpellCatalog.Get("Ember"), out string why), "Concentrar antes paga a Brasa: " + why);

            u.ResetPlan(); u.currentMana = u.stats.MaxMana;
            u.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = new Vector2Int(2, 6), Duration = 2, Elapsed = 1 });
            u.BeginPlanning();
            // 2026-11-30: o que veio do round anterior entra no PLANO (editável), não fica travado na fila.
            Assert.AreEqual(0, u.carriedTicks);
            Assert.AreEqual(1, u.actionSequence.Count);
            Assert.IsTrue(u.actionSequence[0].Carried);
            Assert.AreEqual(_t.maxQueueTicks - 1, u.remainingAP, "a ação carregada ocupa só o que falta dela");
            Assert.AreEqual(new Vector2Int(2, 6), u.plannedAnchor, "e o plano parte de onde ela termina");
            // Mantida, volta para a fila continuando de onde parou.
            u.BuildQueueFromPlan();
            Assert.AreEqual(1, u.queue.Count);
            Assert.AreEqual(ActionType.Move, u.queue[0].Type);
            Assert.GreaterOrEqual(u.queue[0].Remaining, 1, "nunca volta com zero ticks");
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void Carried_PowerStrike_IsNotChargedTwice_AndCostMarksStayLocked()
    {
        var u = TestKit.Unit();
        try
        {
            u.ResetPlan();
            u.queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = 1, IsReaction = true });
            u.queue.Add(new QueuedAction { Type = ActionType.Attack, IsBonus = true, Duration = 3, Elapsed = 0,
                                           Attack = new PlannedAttack { Mode = AttackMode.Tile, TargetTile = new Vector2Int(3, 3) } });
            u.BeginPlanning();
            Assert.AreEqual(1, u.carriedTicks, "a espera da reação é custo: fica na fila");
            Assert.AreEqual(1, u.actionSequence.Count);
            Assert.AreEqual(0, TickRules.StaminaCost(u.actionSequence[0]), "golpe poderoso já pago no round anterior");
            u.BuildQueueFromPlan();
            Assert.AreEqual(2, u.queue.Count, "espera da reação + ataque");
            int full = TickRules.Duration(u, ActionType.Attack, true);
            Assert.AreEqual(full, u.queue[1].Duration);
            u.queue.Clear(); u.queue.Add(new QueuedAction { Type = ActionType.Attack, IsBonus = true, Duration = full, Elapsed = full - 1,
                                           Attack = new PlannedAttack { Mode = AttackMode.Tile, TargetTile = new Vector2Int(3, 3) } });
            u.BeginPlanning();
            Assert.AreEqual(1, TickRules.Duration(u, u.actionSequence[0]), "mantido, só falta 1 tick dele");
            var removed = u.actionSequence[0]; removed.IsBonus = false; u.actionSequence[0] = removed;
            Assert.AreEqual(0, TickRules.StaminaCost(u.actionSequence[0]), "desligar não devolve Stamina");
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void PowerStrike_AlwaysAddsItsTick_WhateverTheDex()
    {
        var u = TestKit.Unit();
        try
        {
            foreach (float dex in new[] { 0f, 3f, 5f, 8f, 12f, 20f })
            {
                u.stats = TestKit.Stats(dex: dex);
                int normal = TickRules.Duration(u, ActionType.Attack, false);
                int power = TickRules.Duration(u, ActionType.Attack, true);
                Assert.AreEqual(normal + _t.ticksPowerStrikeExtra, power, $"DEX {dex}: o arredondamento da DEX não pode engolir o tick do golpe poderoso");
            }
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void LastAction_CanCrossIntoNextRound_ButNothingStartsAfterTheLine()
    {
        var u = TestKit.Unit();
        try
        {
            u.BeginPlanning();
            int cap = _t.maxQueueTicks;
            // Enche o round até sobrar 1 tick.
            while (u.remainingAP > 1) { u.actionSequence.Add(new ScheduledAction { Type = ActionType.Wait }); u.RecomputeTickBudget(); }
            Assert.AreEqual(1, u.remainingAP);
            Assert.IsTrue(u.CanFit(ActionType.Attack), "1 tick livre basta: o ataque começa neste round e termina no próximo");
            u.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = 0 });
            u.RecomputeTickBudget();
            Assert.LessOrEqual(u.remainingAP, 0);
            Assert.IsTrue(u.PlanStartsInRound(), "a última ação começa dentro do round");
            Assert.IsFalse(u.CanFit(ActionType.Wait), "depois de atravessar a linha não entra mais nada");

            var tooLate = new System.Collections.Generic.List<ScheduledAction>(u.actionSequence) { new ScheduledAction { Type = ActionType.Wait } };
            Assert.IsFalse(u.PlanStartsInRound(tooLate), "uma ação que começaria depois da linha é recusada");
            Assert.Greater(u.PlannedTicks() + u.carriedTicks, cap - 1);
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void AttackTicks_OneHand1_TwoHand2_LongBow3_DexDoesNotChange()
    {
        var u = TestKit.Unit();
        try
        {
            foreach (var w in WeaponCatalog.All())
                foreach (float dex in new[] { 0f, 10f, 25f })
                {
                    u.weaponId = w.id;
                    u.stats = TestKit.Stats(dex: dex);
                    WeaponDef.ApplyTo(u.stats, w, _t);
                    int expected = w.id == "LongBow" ? 3 : Equipment.IsTwoHanded(w) ? 2 : 1;
                    Assert.AreEqual(expected, TickRules.Duration(u, ActionType.Attack, false), $"{w.id} com DEX {dex}");
                }
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void Dex_ShortensSpellsAndConcentrate_InSteps_NeverBelowOne()
    {
        var u = TestKit.Unit();
        try
        {
            int step = _t.dexPointsPerTick;
            u.stats = TestKit.Stats(dex: step - 1);
            Assert.AreEqual(_t.ticksConcentrate, TickRules.Duration(u, ActionType.Concentrate, false), "abaixo do degrau não muda");
            u.stats = TestKit.Stats(dex: step);
            Assert.AreEqual(Mathf.Max(1, _t.ticksConcentrate - 1), TickRules.Duration(u, ActionType.Concentrate, false), "cada degrau tira 1 tick");
            u.stats = TestKit.Stats(dex: step * 20);
            Assert.AreEqual(1, TickRules.Duration(u, ActionType.Concentrate, false), "nunca abaixo de 1");
            Assert.AreEqual(_t.ticksMove, TickRules.Duration(u, ActionType.Move, false), "andar não escala com DEX");
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    // ── Bloqueio compartilhado entre mão principal e 2ª arma (AttackResolver.DefensePool) ──

    /// <summary>Um golpe com duas armas, contra um alvo com <paramref name="block"/> de Bloquear. Devolve o HP perdido.</summary>
    private int TwoWeaponDamage(int seed, int block, out string log)
    {
        // Alvo encostado: a principal (corpo) está no alcance. A 2ª arma mede até o PONTO da mira (centro do alvo):
        // com alcance base 1 + alcance da arma, o Scepter (alcance 20) alcança esse ponto.
        var att = TestKit.Unit("A", new Vector2Int(10, 10), 4, agi: 3);
        var tgt = TestKit.Unit("T", new Vector2Int(14, 10), 3, agi: 6);
        try
        {
            att.team = Team.Player; tgt.team = Team.Enemy;
            att.stats.STR = 20;
            att.weaponId = "IronSword"; WeaponDef.ApplyTo(att.stats, WeaponCatalog.Get("IronSword"), _t);
            att.offhandId = "Scepter";
            att.stats.DEX = 6;
            // HP de sobra (VIT 30) e armadura física zerada: a armadura comeria o golpe inteiro antes do Bloquear.
            tgt.stats.VIT = 300;   // a conta nova bate forte: HP de sobra para o total não ser cortado pela morte
            tgt.stats.ArmorPhys = -tgt.stats.PhysicalDefense;
            tgt.currentHP = tgt.stats.MaxHP;
            tgt.blockFlat = block;
            var all = new System.Collections.Generic.List<Unit> { att, tgt };
            BattleRng.Seed(seed);   // mesmas rolagens com e sem bloqueio: a diferença é só o bloqueio
            log = AttackResolver.ResolveAttack(att, new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = tgt }, all);
            return tgt.stats.MaxHP - tgt.currentHP;
        }
        finally { Object.DestroyImmediate(att.gameObject); Object.DestroyImmediate(tgt.gameObject); }
    }

    /// <summary>
    /// Bloquear é uma reserva só do ataque: a mão principal gasta primeiro e a 2ª arma recebe o resto. Com 1 de bloqueio
    /// e as duas armas acertando, o total de dano cai exatamente 1 (se cada arma ganhasse o seu, cairia 2). Também vale
    /// quando a principal erra (semente 4 pegou isso: antes o erro zerava o bloqueio e a 2ª arma passava sem ele).
    /// </summary>
    [Test]
    public void Block_IsSharedBetweenMainHandAndOffhand_NotSpentTwice()
    {
        Assume.That(Equipment.OffhandWeapon("Scepter") != null, "Scepter tem que ser uma 2ª arma válida (de uma mão)");
        int useful = 0;
        for (int seed = 1; seed <= 40; seed++)
        {
            int d0 = TwoWeaponDamage(seed, 0, out _);
            int d1 = TwoWeaponDamage(seed, 1, out var log1);
            if (d0 < 2) continue;   // errou ou quase nada: não prova nada
            StringAssert.Contains("2ª arma", log1, $"semente {seed}: a 2ª arma tinha que golpear nessa rodada");
            Assert.AreEqual(d0 - 1, d1, $"semente {seed}: 1 de bloqueio tira 1 do total, não 1 por arma");
            useful++;
        }
        Assert.GreaterOrEqual(useful, 5, "poucas rodadas úteis: o cenário não exercitou as duas armas");
    }
}
