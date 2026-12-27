// BusyBeastTests.cs: a fera usa o round inteiro (Marcus, 2026-12-27: "a IA ficou parada porque fez algumas coisas no último round" e "planejou somente 2 ações invés de 4").
// Ocupada com o que veio do round anterior, ela planeja o resto; livre ou ocupada, nenhuma ação sobra; e o erro proposital da IA fraca nunca é ficar esperando.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class BusyBeastTests
{
    private readonly List<Unit> _units = new List<Unit>();
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);
    private static readonly string[] Book = { "StoneSkin", "MagicShield", "Leap", "Fury", "Ember", "Balm", "StoneShard", "Gust" };

    [SetUp] public void SetUp() { TestKit.LoadTuning(); UnitRegistry.Clear(); SpellField.Current = null; RuntimeMultiplayerSession.IsMultiplayer = false; }
    [TearDown] public void TearDown() { Clear(); SpellField.Current = null; BattleRng.Reset(); }
    private void Clear() { foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear(); UnitRegistry.Clear(); }

    private Unit Put(string name, Vector2Int at, uint id, bool beast, int tier = 1, params string[] book)
    {
        var u = TestKit.Unit(name, at, 4); u.team = beast ? Team.Enemy : Team.Player; if (beast) { u.ownerId = BeastAI.OwnerId; u.teamId = BeastAI.TeamId; u.aiTier = tier; u.aiRole = (int)BeastRole.Brute; u.grimoire = new List<string>(book); u.stats.STR = 7; u.stats.VIT = 6; } else u.teamId = 0;
        u.currentHP = u.stats.MaxHP; u.currentMana = u.stats.MaxMana; u.currentStamina = u.stats.MaxStamina; UnitRegistry.Register(id, u); _units.Add(u); return u;
    }
    private static QueuedAction Shield(int left) => new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "MagicShield" }, Duration = 2, Elapsed = 2 - left, Paid = left < 2 };
    private static SimPlan Think(List<Unit> units, int round, int seed, int tier, int budget, int mistakes = -1)
    {
        var cfg = AiConfig.From(Tuning.Get(), tier, false); cfg.NodeBudget = budget; if (mistakes >= 0) cfg.MistakePermille = mistakes; var ai = new AiDirector(SimState.Capture(units, null, round, seed), cfg); ai.RunSync(); return ai.Result.FirstOrDefault();
    }
    private static void Full(SimPlan p, string what)
    {
        int cap = Tuning.Get().maxQueueTicks; Assert.IsNotNull(p, what); string said = string.Join(", ", Enumerable.Range(0, p.Count).Select(i => p.Actions[i].Type + " " + p.Actions[i].Ticks)); Assert.GreaterOrEqual(p.StartTicks + p.TicksUsed, cap, $"{what}: sobrou ação ({p.StartTicks} do round anterior; {said})");
        Assert.Greater(p.Count, 0, what); Assert.AreNotEqual(ActionType.Wait, p.Actions[p.Count - 1].Type, $"{what}: esperando no fim ({said})");
    }

    [Test]
    public void ShieldLeftFromTheLastRound_ItPlansTheOtherThreeActions()
    {
        var foe = Put("Fera", V(12, 26), 2, true, 1, Book); var me = Put("Personagem 4", V(34, 26), 1, false); foe.queue.Add(Shield(1)); foe.BeginPlanning(); Assert.AreEqual(1, foe.carriedTicks); Assert.IsTrue(foe.IsBusy); Assert.IsTrue(BeastAI.IsSmartPlanned(foe));
        var p = Think(_units, 3, 7, 1, 230); Full(p, "partida do Marcus"); Assert.AreEqual(1, p.StartTicks); var w = PlanMaterializer.ToWire(p, foe); Assert.IsTrue(PlanMaterializer.Validate(w, foe, out string why), why); Assert.AreEqual(p.Count, w.sequence.Count);
        // Quem tem a visão vê a ação que veio de antes e as novas, uma depois da outra.
        var d = PlanMaterializer.ToLockedDraft(w, foe); Assert.AreEqual(0, d.StartTick); Assert.IsTrue(d.Blocks[0].Carried); Assert.AreEqual("MagicShield", d.Blocks[0].SpellId); Assert.AreEqual(1, d.Blocks[0].Ticks); Assert.AreEqual(1 + p.Count, d.Blocks.Count); Assert.GreaterOrEqual(d.Blocks.Sum(b => b.Ticks), 4);
        var steps = GhostSteps.From(d, foe, _units); Assert.AreEqual("Escudo mágico", steps[0].Name); Assert.AreEqual(1, steps[1].Tick0); var live = PlanMaterializer.ToDraft(p, SimState.Capture(_units, null, 3, 7), false); Assert.IsTrue(live.Blocks[0].Carried); Assert.AreEqual(d.Blocks.Count, live.Blocks.Count);
        // O plano entra depois da fila.
        UnitPlanWire.ApplyToUnit(w, foe); foe.BuildQueueFromPlan(); Assert.AreEqual("MagicShield", foe.queue[0].Spell.SpellId); Assert.AreEqual(1, foe.queue[0].Remaining); Assert.AreEqual(1 + p.Count, foe.queue.Count);
    }

    [Test]
    public void WhatTheOldQueueStillOwes_IsNotSpentTwice()
    {
        var foe = Put("Fera", V(12, 26), 2, true, 1, Book); Put("Alvo", V(24, 26), 1, false); foe.currentStamina = 2; var def = SpellCatalog.Get("MagicShield"); int mana = foe.currentMana, sta = foe.currentStamina; Assert.Greater(def.ManaPart + def.StaminaPart, 0);
        foe.queue.Add(new QueuedAction { Type = ActionType.Attack, Attack = new PlannedAttack { Mode = AttackMode.Tile, TargetTile = V(16, 26) }, Duration = 2, Elapsed = 1 }); foe.queue.Add(Shield(2)); foe.BeginPlanning(); Assert.AreEqual(3, foe.carriedTicks);
        SimPlan Start() { var s = SimState.Capture(_units, null, 1, 1); return new SimPlan().Begin(s, s.IndexOf(2), foe.posture); } var p = Start(); Assert.AreEqual(mana - def.ManaPart, p.ProjMana); Assert.AreEqual(sta - def.StaminaPart, p.ProjSta); foe.queue[1].Paid = true; p = Start(); Assert.AreEqual((mana, sta), (p.ProjMana, p.ProjSta), "já paga: nada a descontar");
    }

    /// <summary>Situações ao acaso, em todas as camadas da IA: longe, perto, ferida, sem Mana, sem Stamina, livre ou ocupada. Nenhuma ação sobra, o plano é legal e o mesmo estado dá o mesmo plano.</summary>
    [Test]
    public void NoActionIsEverLeft([Values(1, 2, 3, 4, 5)] int tier)
    {
        var r = new System.Random(900 + tier); int busy = 0; for (int k = 0; k < 24; k++)
        {
            Clear(); var foe = Put("Fera", V(20, 20), 2, true, tier, Book.OrderBy(_ => r.Next()).Take(r.Next(0, 7)).ToArray()); foe.posture = (Posture)r.Next(1, 7); int far = r.Next(3) == 0 ? 45 : 14; Put("Alvo", V(20 + r.Next(-far, far + 1), 20 + (r.Next(2) == 0 ? -1 : 1) * r.Next(5, far + 1)), 1, false);
            if (r.Next(2) == 0) Put("Outro", V(20 + r.Next(5, 20), 20 + r.Next(5, 20)), 3, false); foe.currentHP = r.Next(1, foe.stats.MaxHP + 1); foe.currentMana = r.Next(0, foe.stats.MaxMana + 1); foe.currentStamina = r.Next(0, foe.stats.MaxStamina + 1);
            switch (r.Next(5))
            {
                case 0: foe.queue.Add(Shield(1)); break; case 1: foe.queue.Add(new QueuedAction { Type = ActionType.Move, Dest = V(23, 20), Duration = 2, Elapsed = r.Next(0, 2) }); break;
                case 2: foe.queue.Add(new QueuedAction { Type = ActionType.Wait, IsReaction = true, Duration = 1 }); foe.queue.Add(new QueuedAction { Type = ActionType.Attack, Attack = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = _units[1] }, Duration = 2, Elapsed = r.Next(0, 2) }); break;
            }
            foe.BeginPlanning(); if (foe.IsBusy) busy++; string what = $"camada {tier}, caso {k}, {(foe.IsBusy ? "ocupada" : "livre")}, vida {foe.currentHP}, Mana {foe.currentMana}, Stamina {foe.currentStamina}, alvo {_units[1].anchor}"; if (!BeastAI.IsSmartPlanned(foe)) continue;
            var p = Think(_units, k, 50 + k, tier, 60, k % 2 == 0 ? 1000 : 0); Full(p, what); Assert.AreEqual(p.ComputeHash(), Think(_units, k, 50 + k, tier, 60, k % 2 == 0 ? 1000 : 0).ComputeHash(), what); var w = PlanMaterializer.ToWire(p, foe); Assert.IsTrue(PlanMaterializer.Validate(w, foe, out string why), what + ": " + why); Assert.AreEqual(p.Count, w.sequence.Count, what + ": o materializador cortou");
        }
        Assert.Greater(busy, 5);
    }

    /// <summary>Marcus: trocar uma ação por Esperar "não deveria existir". Com o erro sempre ligado, muda o plano, nunca o tanto que ela faz.</summary>
    [Test]
    public void TheWeakAiMistake_NeverWaits()
    {
        int other = 0; for (int seed = 0; seed < 40; seed++)
        {
            Clear(); var foe = Put("Fera", V(20, 20), 2, true, 1, Book); Put("Alvo", V(34, 24), 1, false); foe.currentMana = 1; foe.currentStamina = 1; foe.BeginPlanning(); var p = Think(_units, 1, seed, 1, 120, 1000); Full(p, "semente " + seed); for (int i = 0; i < p.Count; i++) Assert.AreNotEqual(ActionType.Wait, p.Actions[i].Type, "semente " + seed); if (p.Note != null) other++;
        }
        Assert.Greater(other, 0, "o outro erro (segundo melhor plano) continua");
    }

    [Test]
    public void ABreathStillInProgress_DoesNotPayThePowerStrike_AndAHumanIsNotChargedTwice()
    {
        var foe = Put("Fera", V(12, 26), 2, true, 1, Book); var me = Put("Alvo", V(17, 26), 1, false); foe.currentStamina = 0; foe.queue.Add(new QueuedAction { Type = ActionType.Breathe, Duration = 2, Elapsed = 1 }); foe.BeginPlanning(); var s = SimState.Capture(_units, null, 1, 1); var p = new SimPlan().Begin(s, s.IndexOf(2), foe.posture);
        Assert.Greater(p.ProjSta, 0, "o Respirar entra depois"); Assert.IsFalse(p.CanAddAttack(AttackMode.Unit, s.IndexOf(1), true, false), "mas o golpe forte é cobrado no começo do round"); Assert.IsTrue(p.CanAddAttack(AttackMode.Unit, s.IndexOf(1), false, false));
        me.queue.Add(new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "Ember", TargetUnit = foe, TargetTile = foe.anchor }, Duration = 1 }); me.BeginPlanning(); s = SimState.Capture(_units, null, 1, 1); Assert.AreEqual(me.currentMana, new SimPlan().Begin(s, s.IndexOf(1), me.posture).ProjMana, "a magia trazida do jogador está no plano dele, e é lá que ela paga");
    }

    /// <summary>Duas feras no mesmo corredor: a segunda não pode ir para o lugar da primeira, e nem por isso passa o round longe.</summary>
    [Test]
    public void TwoBeasts_BothComeClose_WithoutSharingAPlace([Values(3, 11, 27)] int seed)
    {
        var a = Put("A", V(40, 20), 2, true, 1, Book); var b = Put("B", V(41, 25), 3, true, 1, Book); var me = Put("Alvo", V(12, 21), 1, false); a.BeginPlanning(); b.BeginPlanning(); var cfg = AiConfig.From(Tuning.Get(), 1, false); cfg.NodeBudget = 60; var s = SimState.Capture(_units, null, 1, seed); var ai = new AiDirector(s, cfg); ai.RunSync(); Assert.AreEqual(2, ai.Result.Count);
        foreach (var p in ai.Result) { Full(p, "fera " + p.UnitId); var u = UnitRegistry.Get(p.UnitId); Assert.Less(GridManager.FootprintGap(p.ProjAnchor, 4, me.anchor, 4), GridManager.FootprintGap(u.anchor, 4, me.anchor, 4) - 5, "chegou perto"); }
        Assert.IsFalse(SimRules.Overlap(ai.Result[0].ProjAnchor, 4, ai.Result[1].ProjAnchor, 4), "cada uma no seu lugar");
    }

    [Test]
    public void CutByTheDeadline_StillFillsTheRound()
    {
        var foe = Put("Fera", V(20, 20), 2, true, 1, Book); Put("Alvo", V(60, 20), 1, false); foe.queue.Add(Shield(1)); foe.BeginPlanning(); var ai = new AiDirector(SimState.Capture(_units, null, 1, 1), AiConfig.From(Tuning.Get(), 1, false)); ai.ForceFinish(); Full(ai.Result[0], "sem tempo para buscar");
        Clear(); foe = Put("Fera", V(20, 20), 2, true, 1, Book); foe.BeginPlanning(); ai = new AiDirector(SimState.Capture(_units, null, 1, 1), AiConfig.From(Tuning.Get(), 1, false)); ai.RunSync(); Full(ai.Result[0], "sem inimigo no mapa");
    }
}
