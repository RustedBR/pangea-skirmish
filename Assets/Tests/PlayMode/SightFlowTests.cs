using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>Visão arcana na batalha de verdade (2026-12-27): quem tem a visão vê os fantasmas no planejamento e no round, quem não tem não vê nada, e o round termina igual com e sem eles.</summary>
public class SightFlowTests
{
    private const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    private Battlefield _b;
    private IEnumerator Build() { LogAssert.ignoreFailingMessages = true; _b = new Battlefield(); yield return _b.Build(64); RuntimeMultiplayerSession.IsMultiplayer = false; }
    [TearDown]
    public void TearDown() { var g = GameObject.Find("FantasmasDoPlano"); if (g != null) Object.DestroyImmediate(g); Battlefield.Clean(); RuntimeMultiplayerSession.IsMultiplayer = false; Tuning.Get().visionShowsPlanning = Tuning.Get().visionRevealsAllQueues = true; }
    private void Phase(RoundPhase p) => typeof(RoundManager).GetField("_phase", F).SetValue(_b.Round, p);
    private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
    private static int Plans => PlanGhosts.Any ? PlanGhosts.I.Plans : 0;
    private (Unit hero, Unit foe) Two()
    {
        var hero = _b.Add("Maga", Team.Player, new Vector2Int(20, 30), "ArcaneStaff", 0); var foe = _b.Add("Fera", Team.Enemy, new Vector2Int(44, 30), "IronSword", 1); foreach (var u in _b.Units) { u.stats.VIT = 60; u.currentHP = u.stats.MaxHP; u.remainingReactions = 0; } return (hero, foe);
    }
    private static PlanDraft Draft(Unit u, Unit target, int rev, params Vector2Int[] stops)
    {
        var d = new PlanDraft { UnitId = UnitRegistry.GetId(u), RoundNum = 1, Rev = rev, Source = DraftSource.HumanDraft, Locked = false, ConfidencePct = 100, Blocks = stops.Select(s => new DraftBlock { Type = ActionType.Move, Ticks = 1, Dest = s, Tiles = 6 }).ToList() };
        d.Blocks.Add(new DraftBlock { Type = ActionType.Attack, Ticks = 1, TargetUnitId = UnitRegistry.GetId(target) }); d.AssignIds(); return d;
    }

    [UnityTest]
    public IEnumerator Planning_OnlyWhoHasTheSight_SeesTheGhosts()
    {
        yield return Build(); var (hero, foe) = Two(); yield return Frames(2); _b.Hud.TimelinePlanning = true; _b.Hud.UpdateTimeline(0, _b.Units, u => u == hero); Phase(RoundPhase.Planning); _b.Hud.SetDraftPlan(foe, Draft(foe, hero, 1, new Vector2Int(36, 30), new Vector2Int(28, 30)));
        yield return Frames(6); Assert.AreEqual(0, Plans, "sem a visão, nada"); Assert.IsNull(GameObject.Find("FantasmaParado")); foe.foresightPlans = 1; yield return Frames(6); Assert.AreEqual(0, Plans, "a visão do inimigo não é minha");
        hero.foresightPlans = 1; yield return Frames(6); Assert.AreEqual(1, Plans); Assert.AreEqual(1, PlanGhosts.I.Standing); Assert.IsNotNull(GameObject.Find("FantasmaDoPlano"), "o fantasma que encena"); var hud = _b.Hud.FieldMarksHost; Assert.IsNotNull(UnityEngine.UIElements.UQueryExtensions.Q(hud, "fantasmas"), "selos na tela");
        Tuning.Get().visionShowsPlanning = false; yield return Frames(3); Assert.AreEqual(0, Plans, "a sala desligou a visão no planejamento"); Tuning.Get().visionShowsPlanning = true; yield return Frames(6); Assert.AreEqual(1, Plans);
        var at = GameObject.Find("FantasmaParado").transform.position; var cells = GroundOverlay.For(_b.Grid).CellCount(OverlayLayer.Vision); Assert.Greater(cells, 0); GroundOverlay.For(_b.Grid).ClearAll(); Assert.AreEqual(cells, GroundOverlay.For(_b.Grid).CellCount(OverlayLayer.Vision), "confirmar o plano não apaga o que a visão mostra");
        int turn = _b.Grid.ViewOrientation; _b.Grid.SetViewOrientation(turn + 90); yield return Frames(8); Assert.AreEqual(1, Plans, "a vista girou: refeito"); var now = GameObject.Find("FantasmaParado").transform; Assert.Less((now.position - _b.Grid.AnchorToWorldCenter(new Vector2Int(28, 30), foe.stats.Footprint)).magnitude, 0.05f); Assert.Greater((now.position - at).magnitude, 1f); Assert.Greater(now.up.y, 0.999f, "em pé"); _b.Grid.SetViewOrientation(turn); yield return Frames(8);
        for (int r = 2; r < 30; r++) { _b.Hud.SetDraftPlan(foe, Draft(foe, hero, r, new Vector2Int(36, 24 + r % 9))); yield return null; } yield return new WaitForSecondsRealtime(1.2f); Assert.AreEqual(1, Plans); Assert.LessOrEqual(Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Count(x => x.transform.root.name == "FantasmaParado"), 60, "os antigos somem"); Assert.AreEqual(1, Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Count(t => t.name == "FantasmaDoPlano"));
        hero.foresightPlans = 0; yield return new WaitForSecondsRealtime(0.6f); Assert.AreEqual(0, Plans); Assert.IsNull(GameObject.Find("FantasmaParado")); Assert.IsNull(GameObject.Find("FantasmaDoPlano"));
    }

    private PlanningController Plan(Unit hero)
    {
        var p = new GameObject("Planner").AddComponent<PlanningController>(); p.Setup(_b.Grid, _b.Cam, _b.Units); p.SetHUD(_b.Hud); p.Begin(hero); _b.Hud.SetActionBarVisible(true, hero); _b.Hud.ClearDraftPlans(); _b.Hud.TimelinePlanning = true; _b.Hud.UpdateTimeline(8, _b.Units, u => u == hero); Phase(RoundPhase.Planning); return p;
    }
    private string BarText() => string.Join("|", UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.Label>(_b.Hud.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement).ToList().Where(l => l.panel != null && l.worldBound.width > 0f).Select(l => l.text));

    /// <summary>Partida do Marcus (2026-12-27): no round em que a fera termina uma magia do round anterior ela não manda rascunho, e a visão não mostrava nada.</summary>
    [UnityTest]
    public IEnumerator Planning_ABusyBeast_ShowsWhatItWillFinish()
    {
        yield return Build(); var (hero, foe) = Two(); foe.ownerId = BeastAI.OwnerId; foe.aiTier = 1; yield return Frames(2); foe.queue.Add(new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "MagicShield", TargetTile = foe.anchor }, Duration = 2, Elapsed = 1 }); var p = Plan(hero);
        yield return Frames(8); Assert.AreEqual(0, Plans, "sem a visão, nada"); hero.foresightPlans = 1; _b.Hud.UpdateTimeline(8, _b.Units, u => u == hero); yield return Frames(8);
        Assert.AreEqual(1, Plans, "o que ela já começou"); Assert.IsNotNull(GameObject.Find("FantasmaDoPlano"), "encenando em cima dela"); Assert.IsTrue(PlanGhosts.I.Labels().Any(l => l.text.Contains("Escudo mágico")));
        // Chega o rascunho dela: a ação de antes na frente (↷) e as novas depois, na barra e no campo.
        foe.BeginPlanning(); foe.plannedPath.Add(foe.anchor - new Vector2Int(6, 0)); var d = new PlanDraft { UnitId = UnitRegistry.GetId(foe), RoundNum = 1, Rev = 1, Source = DraftSource.AiThinking, Locked = true, ConfidencePct = 100 }; d.AddCarried(foe); d.Blocks.Add(new DraftBlock { Type = ActionType.Move, Ticks = 1, Dest = foe.anchor - new Vector2Int(6, 0), Tiles = 6 }); d.Blocks.Add(new DraftBlock { Type = ActionType.Attack, Ticks = 2, TargetUnitId = UnitRegistry.GetId(hero) }); d.AssignIds(); _b.Hud.SetDraftPlan(foe, d);
        yield return Frames(8); var said = PlanGhosts.I.Labels().Select(l => l.text).ToList(); Assert.IsTrue(said.Contains("1 · Escudo mágico") && said.Contains("2 · Andar 6") && said.Contains("3-4 · Atacar"), string.Join(" | ", said)); StringAssert.DoesNotContain("|?|", BarText()); _b.Hud.ClearDraftPlans();
        foe.queue.Clear(); yield return Frames(8); Assert.AreEqual(0, Plans); Object.Destroy(p.gameObject);
    }

    /// <summary>Ocupada, ela termina o que trouxe e segue com o plano do host no mesmo round; sem plano, só termina.</summary>
    [UnityTest]
    public IEnumerator Round_ABusyBeast_FinishesAndThenFollowsTheNewPlan()
    {
        foreach (bool planned in new[] { true, false })
        {
            yield return Build(); var (hero, foe) = Two(); foe.ownerId = BeastAI.OwnerId; foe.teamId = BeastAI.TeamId; foe.aiTier = 1; yield return Frames(2); foe.queue.Add(new QueuedAction { Type = ActionType.Spell, Spell = new PlannedSpell { SpellId = "MagicShield", TargetTile = foe.anchor }, Duration = 2, Elapsed = 1, Paid = true }); Battlefield.Begin(hero); Battlefield.Begin(foe); Battlefield.Wait(hero, 4);
            var from = foe.anchor; int step = foe.stats.MoveStep; var s = SimState.Capture(_b.Units, _b.Grid, 1, 5); var p = new SimPlan().Begin(s, 1, foe.posture); Assert.AreEqual(1, p.StartTicks); var to = from - new Vector2Int(step, 0); Assert.IsTrue(p.CanAddMove(to)); p.AddMove(to); p.AddConcentrate(); p.ComputeHash();
            if (planned) { var w = PlanMaterializer.ToWire(p, foe); LockstepBattleSync.ApplyEnvelope(new RoundPlansWire { roundNum = 1, plans = new List<UnitPlanWire> { w } }, out int ai); Assert.AreEqual(1, ai); Assert.IsTrue(foe.hostPlanned); }
            foe.currentMana = 1; yield return _b.Step(); Assert.Greater(foe.magicBarrier, 0, "o escudo saiu"); Assert.AreEqual(planned ? to : from, foe.anchor); if (planned) Assert.Greater(foe.currentMana, 1, "e concentrou depois de andar");
            Battlefield.Clean(); yield return null;
        }
    }

    /// <summary>O cartão se refaz a cada 0,15 s; o símbolo cru aparecia por uns quadros antes de virar desenho, e ficava piscando (vídeo do Marcus, 2026-12-27).</summary>
    [UnityTest]
    public IEnumerator Hud_NeverShowsARawSymbol_WhileTheCardRefreshes()
    {
        yield return Build(); var (hero, foe) = Two(); yield return Frames(2); var p = Plan(hero); hero.plannedSpells.Add(new PlannedSpell { SpellId = "Ember", TargetUnit = foe, TargetTile = foe.anchor }); hero.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = 0 }); hero.RecomputeTickBudget(); yield return Frames(12);
        var root = _b.Hud.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement; var card = UnityEngine.UIElements.UQueryExtensions.Q(root, "unit-card"); var raw = new HashSet<string>(); int seen = 0, arrows = 0;
        var eye = new GameObject("olho").AddComponent<AirFlowEye>(); eye.Late = () => { foreach (var t in UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.TextElement>(card).ToList()) { if (string.IsNullOrEmpty(t.text)) continue; if (t.text != TextIcons.Apply(t.text)) raw.Add(t.text); } var mana = UnityEngine.UIElements.UQueryExtensions.Q(card, "uc-mana"); var said = string.Join(" ", UnityEngine.UIElements.UQueryExtensions.Query<UnityEngine.UIElements.Label>(mana).ToList().Select(l => l.text)); if (said.StartsWith($"Mana  {hero.currentMana}") && said.Contains($"{hero.currentMana - 1} / ")) arrows++; if (arrows > 0) seen++; };
        yield return new WaitForSecondsRealtime(1.2f); Object.Destroy(eye.gameObject); Assert.Greater(seen, 20); Assert.AreEqual(seen, arrows, "a Mana mostra agora e depois em todo quadro"); Assert.IsEmpty(raw, string.Join(" | ", raw)); Object.Destroy(p.gameObject);
    }

    [UnityTest]
    public IEnumerator Round_TheGhostIsOneActionAhead_AndTheResultIsTheSame()
    {
        var ends = new List<string>(); foreach (int mode in new[] { 0, 1, 2 })
        {
            bool sight = mode == 1; Tuning.Get().visionRevealsAllQueues = mode != 2;   // 2 = tem a visão, mas a sala não mostra as filas no round
            yield return Build(); var (hero, foe) = Two(); yield return Frames(2); _b.Hud.UpdateTimeline(0, _b.Units, u => u == hero); _b.Round.InitiativeOverride = u => u == foe ? 100 : 0; if (mode > 0) hero.foresightRounds = 2; BattleRng.Seed(99);
            Battlefield.Begin(hero); Battlefield.Begin(foe); int step = foe.stats.MoveStep; Battlefield.Move(foe, foe.anchor - new Vector2Int(step, 0)); Battlefield.Move(foe, foe.anchor - new Vector2Int(2 * step, 0)); Battlefield.Wait(hero, 2); int most = 0, seen = 0, early = 0; Vector2Int first = foe.anchor; bool done = false; IEnumerator Go() { yield return _b.Step(); done = true; } _b.Round.StartCoroutine(Go());
            for (float end = Time.realtimeSinceStartup + 60f; !done && Time.realtimeSinceStartup < end;) { yield return null; int n = Plans; most = Mathf.Max(most, n); if (n > 0) { seen++; if (foe.anchor == first) early++; } }
            Assert.IsTrue(done, "o round acabou"); if (sight) { Assert.AreEqual(1, most); Assert.Greater(seen, 3); Assert.Greater(early, 0, "o fantasma já está no destino antes do corpo sair"); } else Assert.AreEqual(0, most, "sem a visão, nenhum fantasma no round"); Assert.AreNotEqual(first, foe.anchor);
            ends.Add($"{foe.anchor} {foe.currentHP} {foe.currentMana} {foe.currentStamina} | {hero.anchor} {hero.currentHP} {hero.currentStamina} | {BattleRng.Next(0, 1000000)}"); var g = GameObject.Find("FantasmasDoPlano"); if (g != null) Object.DestroyImmediate(g); Battlefield.Clean(); yield return null;
        }
        Assert.AreEqual(ends[0], ends[1], "ver o plano não muda o round"); Assert.AreEqual(ends[0], ends[2]);
    }
}
