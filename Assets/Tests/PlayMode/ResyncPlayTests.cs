using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

/// <summary>
/// Ressincronia numa partida de verdade com host local (2026-12-27). O anfitrião é real; do outro cliente só existe o id (o estado que iria pela rede
/// cai em <see cref="LockstepBattleSync.StateSink"/>). O lado de quem recebe roda na própria máquina do anfitrião, com um estado adiantado um round.
/// </summary>
public class ResyncPlayTests
{
    private const ulong Other = 77, Stuck = 78;
    private NetBootstrap _boot; private RoundManager _rm; private LockstepBattleSync _sync;
    private readonly List<(ulong[] to, StateSnapshot s)> _sent = new List<(ulong[], StateSnapshot)>();
    private int _plannings; private readonly List<string> _log = new List<string>();

    private static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);
    private static IEnumerator WaitFor(System.Func<bool> cond, float seconds, string what)
    {
        float t = seconds; while (!cond() && t > 0f) { t -= Time.unscaledDeltaTime; yield return null; }
        Assert.IsTrue(cond(), "esperava: " + what);
    }
    private static IEnumerator Real(float seconds) { for (float t = seconds; t > 0f; t -= Time.unscaledDeltaTime) yield return null; }
    private void OnLog(string msg, string stack, LogType type) { _log.Add(msg); if (msg.StartsWith("[MP] Planejamento")) _plannings++; }

    private IEnumerator Battle()
    {
        LogAssert.ignoreFailingMessages = true; ProfileBackup.Take();
        var tuning = Resources.Load<GameTuning>("GameTuning"); RuntimeTuning.Active = tuning; AttributeStats.Formulas = tuning.statFormulas;
        PlayerProfile.ResetForTests(true); PlayerProfile.SetName("Anfitrião");
        var preset = new CharacterPreset { presetName = "Escudeiro", weaponId = "IronSword", modelId = "Tank", level = 1, stats = new UnitStatBlock { STR = 3, VIT = 3, DEX = 3, AGI = 2, INT = 2, WIS = 2, Footprint = 2, AttackRange = 4 } };
        Assert.GreaterOrEqual(PlayerProfile.Put(-1, preset), 0); RuntimeMultiplayerSession.PlayerName = PlayerProfile.Name;
        _boot = NetBootstrap.EnsureExists(); _boot.HostLoopback();
        yield return WaitFor(() => RoomManager.Instance != null && PlacementSync.Instance != null, 5f, "rede de pé");
        var room = RoomManager.Instance; room.SetConfigServerRpc(new RoomConfigNet { GameMode = GameModes.Coop, AttributeBudget = PlayerProfile.AttributeBudget, PlanningTime = 60f, MaxPlayers = 4 }); yield return null;
        room.SubmitCharacterServerRpc(JsonUtility.ToJson(preset)); yield return WaitFor(() => room.Slots.Count > 0 && room.Slots[0].ReadyChar, 3f, "personagem aceito");
        room.AdvancePhaseServerRpc(); yield return WaitFor(() => SceneManager.GetActiveScene().name == "Battle" && Object.FindFirstObjectByType<GridManager>() != null, 15f, "cena de batalha");
        var ps = PlacementSync.Instance; yield return WaitFor(() => Field<List<Vector2Int>>(ps, "_myZoneHighlights").Count > 0, 5f, "zona");
        foreach (var c in Field<List<Vector2Int>>(ps, "_myZoneHighlights").ToList()) { if (UnitRegistry.AllUnits.Any()) break; ps.PlaceUnitServerRpc(c.x, c.y); }
        yield return WaitFor(() => UnitRegistry.AllUnits.Count(u => u != null) >= 2, 8f, "jogador e fera");
        _rm = Object.FindFirstObjectByType<RoundManager>(); yield return WaitFor(() => _rm.Phase == RoundPhase.Planning && LockstepBattleSync.Instance != null, 15f, "planejamento do 1º round");
        _sync = LockstepBattleSync.Instance; _sent.Clear(); _log.Clear(); _plannings = 0;
        LockstepBattleSync.StateSink = (to, s) => _sent.Add((to, JsonUtility.FromJson<StateSnapshot>(JsonUtility.ToJson(s)))); LockstepBattleSync.ReachableOverride = id => true;
        Application.logMessageReceived += OnLog;
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        Application.logMessageReceived -= OnLog; LockstepBattleSync.StateSink = null; LockstepBattleSync.ReachableOverride = null; SlowMotion.Reset();
        if (_boot != null) _boot.Shutdown(); ProfileBackup.Restore(); DayNight.Reset(); yield return null;
        var empty = SceneManager.CreateScene("ResyncEmpty" + Time.frameCount); SceneManager.SetActiveScene(empty);
        if (SceneManager.GetSceneByName("Battle").isLoaded) yield return SceneManager.UnloadSceneAsync("Battle");
        foreach (var o in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None)) Object.Destroy(o.gameObject);
        foreach (var o in Object.FindObjectsByType<MobileHUD>(FindObjectsSortMode.None)) Object.Destroy(o.gameObject);
        if (NetBootstrap.Instance != null) Object.Destroy(NetBootstrap.Instance.gameObject); _boot = null; yield return null;
    }

    private static string Units(StateSnapshot s) => JsonUtility.ToJson(new StateSnapshot { entries = s.entries, zones = s.zones, walls = s.walls, terrainBlocks = s.terrainBlocks, growths = s.growths, battleRound = s.battleRound, globalTick = s.globalTick, reactSeq = s.reactSeq });
    /// <summary>Um lugar a <paramref name="n"/> casas daqui, aonde dá para andar.</summary>
    private Vector2Int Step(Unit u, Vector2Int from, int n)
    {
        foreach (var d in new[] { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down, new Vector2Int(1, 1), new Vector2Int(-1, 1), new Vector2Int(1, -1), new Vector2Int(-1, -1) })
            if (_rm.Grid.Stands(from + d * n, u.stats.Footprint) && _rm.Grid.GetMoveRoute(from, from + d * n, u.stats.Footprint) != null) return from + d * n;
        Assert.Fail($"sem lugar para andar perto de {from}"); return from;
    }
    private Unit Mine => UnitRegistry.AllUnits.First(u => u != null && u.isPlayerCharacter);

    [UnityTest]
    public IEnumerator Host_AnswersNowInPlanning_AndAfterTheRoundInTheMiddleOfIt()
    {
        yield return Battle();
        // Planejando: na hora, só para quem pediu. O que ele está planejando não vai.
        Mine.plannedPosture = Posture.Agile;
        Assert.AreEqual(ResyncDesk.Answer.Now, _sync.HostAsked(Other, SyncReason.Asked)); Assert.AreEqual(1, _sent.Count); CollectionAssert.AreEqual(new[] { Other }, _sent[0].to);
        var s = _sent[0].s; Assert.AreEqual((HostStage.Planning, 0, 1, true), ((HostStage)s.stage, s.roundNum, s.battleRound, s.collecting)); Assert.Greater(s.timeLeft, 40f); Assert.AreEqual(UnitRegistry.AllUnits.Count(u => u != null), s.entries.Count);
        Assert.AreEqual((int)Posture.Neutral, s.entries.Find(e => e.unitId == UnitRegistry.GetId(Mine)).plannedPosture, "a postura que ele escolheu agora é segredo"); Assert.IsFalse(string.IsNullOrEmpty(s.entries[0].presetJson), "dá para recriar quem falta");
        Assert.AreEqual(ResyncDesk.Answer.Ignore, _sync.HostAsked(Other, SyncReason.Asked), "não se deixa inundar"); Assert.AreEqual(1, _sent.Count); Assert.AreEqual(RoundPhase.Planning, _rm.Phase, "o anfitrião nem percebe"); _sent.Clear();

        // No meio do round: guarda, e responde uma vez no planejamento seguinte.
        _rm.ConfirmPlan(); yield return WaitFor(() => _rm.Phase == RoundPhase.Resolving, 20f, "round rodando");
        Assert.AreEqual(ResyncDesk.Answer.Later, _sync.HostAsked(Stuck, SyncReason.Asked)); int planned = _plannings;
        while (_rm.Phase != RoundPhase.Planning) { Assert.IsEmpty(_sent, "nada sai no meio de uma ação"); yield return null; }
        Assert.AreEqual(1, _sent.Count); s = _sent[0].s; CollectionAssert.AreEqual(new[] { Stuck }, _sent[0].to); Assert.AreEqual((HostStage.Planning, 1, 2), ((HostStage)s.stage, s.roundNum, s.battleRound));
        Assert.AreEqual(Units(_sync.CaptureState(SyncReason.Asked)), Units(s), "é o estado do planejamento em que ele está"); Assert.AreEqual(planned + 1, _plannings); yield return Real(1f); Assert.AreEqual(1, _sent.Count); Assert.AreEqual(planned + 1, _plannings, "um planejamento só");
    }

    [UnityTest]
    public IEnumerator Host_StopsWaitingForAStuckPlayer_WhenHeAsks()
    {
        yield return Battle();
        // Um segundo jogador que nunca manda o hash: antes disto o anfitrião esperava para sempre.
        var beast = UnitRegistry.AllUnits.First(BeastAI.Controls); string preset = _sync.CaptureState(SyncReason.Asked).entries.Find(e => e.unitId == UnitRegistry.GetId(Mine)).presetJson;
        var spot = _rm.Grid.NearestFreeAnchor(Mine.anchor + new Vector2Int(6, 6), 2); var friend = (Unit)typeof(PlacementSync).GetMethod("CreateUnitLocally", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(PlacementSync.Instance, new object[] { 50u, Stuck, 0, preset, spot.x, spot.y }); friend.BeginPlanning(); Assert.IsNotNull(beast);
        _rm.ConfirmPlan(); yield return WaitFor(() => Field<int>(_sync, "_hostDoneRound") == 1, 60f, "o anfitrião terminou o round");
        yield return Real(2f); Assert.AreNotEqual(RoundPhase.Planning, _rm.Phase, "espera o hash do outro"); Assert.IsEmpty(_sent);
        Assert.AreEqual(ResyncDesk.Answer.Later, _sync.HostAsked(Stuck, SyncReason.Asked)); yield return WaitFor(() => _rm.Phase == RoundPhase.Planning, 10f, "o round fechou sem ele");
        Assert.AreEqual(1, _sent.Count); Assert.AreEqual(1, _sent[0].s.roundNum); Assert.IsNotNull(_sent[0].s.entries.Find(e => e.unitId == 50)); Assert.AreEqual(1, _plannings);
        // E quem cai no meio também não prende ninguém.
        _sent.Clear(); LockstepBattleSync.ReachableOverride = null; _rm.ConfirmPlan(); yield return WaitFor(() => _rm.Phase == RoundPhase.Resolving, 25f, "2º round"); yield return WaitFor(() => _rm.Phase == RoundPhase.Planning, 60f, "3º planejamento, sem esperar quem não está conectado");
    }

    [UnityTest]
    public IEnumerator Receiver_InTheMiddleOfTheRound_CutsItAndPlansOnce()
    {
        yield return Battle();
        var mine = Mine; var planner = Field<PlanningController>(_rm, "_planner"); var home = mine.anchor;
        var near = Step(mine, home, 3); planner.TutorialAddMove(near); planner.TutorialAddMove(home); Assert.AreEqual(2, mine.actionSequence.Count);
        // O anfitrião "já está" no planejamento seguinte: efeitos, zona e uma ação que atravessou o round, tudo diferente daqui.
        var host = JsonUtility.FromJson<StateSnapshot>(JsonUtility.ToJson(_sync.CaptureState(SyncReason.Asked))); var stale = JsonUtility.FromJson<StateSnapshot>(JsonUtility.ToJson(host));
        host.roundNum = 1; host.battleRound = 2; host.globalTick = 8; host.reactSeq = 5; host.timeLeft = 21f; host.submitted.Clear();
        var e = host.entries.Find(x => x.unitId == UnitRegistry.GetId(mine)); var at = Step(mine, home, 1); e.hp -= 3; e.anchorX = at.x; e.anchorY = at.y; e.physBarrier = 6; e.stoneSkinRounds = 2; e.furyReady = 2f;
        e.queue.Add(QueuedWire.From(new QueuedAction { Type = ActionType.Move, Dest = near, Duration = 3, Elapsed = 1 })); host.zones.Add(new ZoneWire { kind = (int)SpellEffect.ZoneLava, ticksLeft = 5, tickDamage = 2, name = "Lava", cells = new List<int> { 20, 20, 21, 20 } });

        _rm.ConfirmPlan(); yield return WaitFor(() => _rm.Phase != RoundPhase.Planning && mine.anchor != home, 40f, "a andada começou"); _plannings = 0;
        SlowMotion.Begin(0.2f); SpellResolver.DeferPushes = true; SpellResolver.PendingPushes.Add(new SpellResolver.PushOrder { Unit = mine, From = mine.anchor, To = mine.anchor }); AttackResolver.PendingAutoDodges.Add((mine, mine));
        _sync.TakeState(stale); Assert.AreNotEqual(RoundPhase.Planning, _rm.Phase, "estado de um round que já passou não vale");
        _sync.TakeState(host);

        Assert.AreEqual(RoundPhase.Planning, _rm.Phase); Assert.AreEqual(1f, Time.timeScale); Assert.IsFalse(SpellResolver.DeferPushes); Assert.IsEmpty(SpellResolver.PendingPushes); Assert.IsEmpty(AttackResolver.PendingAutoDodges);
        Assert.IsFalse(_rm.NotReadyForRound); Assert.IsFalse(RoundManager.CascadeInProgress); Assert.AreEqual((2, 8, 5), (_rm.RoundNumber, RoundManager.CurrentGlobalTick, Field<int>(_rm, "_reactSeq"))); Assert.AreEqual(21f, Field<float>(_rm, "_timer"), 0.5f, "o tempo que resta ao anfitrião");
        Assert.AreEqual(at, mine.anchor); Assert.AreEqual((6, 2, 2f), (mine.physBarrier, mine.stoneSkinRounds, mine.furyReady)); Assert.AreEqual(1, SpellField.Current.Zones.Count); Assert.IsTrue(mine.actionSequence.Count == 1 && mine.actionSequence[0].Carried, "a ação que atravessou o round já está no plano, editável");
        Assert.AreEqual(0f, (mine.transform.position - mine.WorldOf(mine.anchor)).magnitude, 1e-3f);
        Assert.IsTrue(_log.Any(l => l.Contains("diferença(s) em relação ao host")));

        // Nada do round cortado continua por baixo.
        string now = Units(_sync.CaptureState(SyncReason.Asked)); yield return Real(5f);
        Assert.AreEqual(RoundPhase.Planning, _rm.Phase); Assert.AreEqual(8, RoundManager.CurrentGlobalTick, "nenhum tick do round velho"); Assert.AreEqual(now, Units(_sync.CaptureState(SyncReason.Asked))); Assert.AreEqual(1, _plannings, "um planejamento só"); Assert.AreEqual(0f, (mine.transform.position - mine.WorldOf(mine.anchor)).magnitude, 1e-3f, "o corpo não foi puxado de volta");
        Assert.AreEqual(1, _sync.CurrentRound); Assert.AreNotEqual(1, Field<int>(_sync, "_hostDoneRound"), "o round cortado não manda hash");
        // Aviso repetido do round que já passou, e o round seguinte rodando inteiro.
        _rm.ProceedToNextRoundMp(1); yield return Real(2f); Assert.AreEqual(1, _plannings); Assert.AreEqual(RoundPhase.Planning, _rm.Phase);
        _rm.ConfirmPlan(); yield return WaitFor(() => _rm.Phase == RoundPhase.Resolving, 25f, "round seguinte"); yield return WaitFor(() => _rm.Phase == RoundPhase.Planning, 60f, "e o planejamento depois dele"); Assert.AreEqual(2, _plannings); Assert.AreEqual(3, _rm.RoundNumber);
    }

    [UnityTest]
    public IEnumerator Receiver_Planning_KeepsHisPlan_AndHisConfirmation()
    {
        yield return Battle();
        var mine = Mine; var planner = Field<PlanningController>(_rm, "_planner"); var hud = Field<BattleHUD>(_rm, "_hud"); planner.TutorialAddMove(Step(mine, mine.anchor, 3)); planner.TutorialAddWait(); string plan = JsonUtility.ToJson(UnitPlanWire.FromUnit(mine)); yield return Real(1f);
        float timer = Field<float>(_rm, "_timer"); var same = JsonUtility.FromJson<StateSnapshot>(JsonUtility.ToJson(_sync.CaptureState(SyncReason.Asked))); same.submitted.Clear();
        _sync.TakeState(same); Assert.AreEqual(plan, JsonUtility.ToJson(UnitPlanWire.FromUnit(mine)), "o plano continua na tela"); Assert.AreEqual(timer, Field<float>(_rm, "_timer"), 0.2f, "sem ganhar nem perder tempo"); Assert.IsTrue(Field<bool>(planner, "_active")); Assert.IsTrue(_log.Any(l => l.Contains("igual ao local")));
        var hurt = JsonUtility.FromJson<StateSnapshot>(JsonUtility.ToJson(same)); hurt.entries.Find(e => e.unitId == UnitRegistry.GetId(mine)).hp -= 2; int hp = mine.currentHP; _sync.TakeState(hurt); Assert.AreEqual(hp - 2, mine.currentHP); Assert.AreEqual(plan, JsonUtility.ToJson(UnitPlanWire.FromUnit(mine)));

        _rm.ConfirmPlan(); Assert.IsTrue(Field<bool>(_rm, "_waitingLockstep")); hurt.submitted.Add(0); _sync.TakeState(hurt);
        Assert.IsTrue(Field<bool>(_rm, "_waitingLockstep"), "continua confirmado"); Assert.IsFalse(Field<bool>(planner, "_active"), "o planejador não reabre sozinho"); Assert.AreEqual(plan, JsonUtility.ToJson(UnitPlanWire.FromUnit(mine)));
        _rm.UndoConfirm(); Assert.IsTrue(Field<bool>(planner, "_active"), "mas dá para desfazer"); Assert.AreEqual(2, mine.actionSequence.Count); Assert.IsNotNull(hud);
    }

    private static object Do(object o, string name, params object[] args) => o.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Invoke(o, args);
    private StateSnapshot Copy(SyncReason why = SyncReason.Asked) => JsonUtility.FromJson<StateSnapshot>(JsonUtility.ToJson(_sync.CaptureState(why)));
    private void KillBeasts() { foreach (var u in UnitRegistry.AllUnits.Where(u => u != null && BeastAI.Controls(u)).ToList()) u.TakeDamage(u.currentHP + 1); }
    private static bool Shown(VisualElement e) => e != null && e.panel != null && e.resolvedStyle.display == DisplayStyle.Flex;

    /// <summary>Camada vencida: a tela DESCANSO usa o painel da reação. A ressincronia a fechava, e o voto daquele jogador não vinha mais.</summary>
    [UnityTest]
    public IEnumerator Receiver_AfterTheLayer_KeepsHisScreen_AndTheRewardComesOnce()
    {
        yield return Battle(); KillBeasts(); yield return null; int gold = PlayerProfile.Gold; Do(_rm, "LayerCleared"); yield return Real(0.5f); Assert.AreEqual(HostStage.BetweenLayers, _rm.Stage); int paid = PlayerProfile.Gold; Assert.GreaterOrEqual(paid, gold);
        _rm.OnRested(_rm.Layer); yield return null; yield return null; var hud = Field<BattleHUD>(_rm, "_hud"); var menu = Field<VisualElement>(hud, "_reactionMenu"); Assert.IsTrue(Shown(menu), "tela DESCANSO aberta");
        _sync.TakeState(Copy()); yield return null; yield return null; Assert.IsTrue(Shown(menu), "e continua aberta depois da ressincronia"); Assert.AreEqual(HostStage.BetweenLayers, _rm.Stage);
        // Aqui deu fim de jogo e lá a camada foi vencida: abre a mesma tela de lá, sem pagar de novo.
        var won = Copy(); Do(_rm, "GameOver", "Derrota!"); typeof(RoundManager).GetField("_awaitingDescent", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_rm, false); Assert.AreEqual(HostStage.Over, _rm.Stage); _sync.TakeState(won); yield return null; Assert.AreEqual(HostStage.BetweenLayers, _rm.Stage); Assert.AreEqual(paid, PlayerProfile.Gold, "a recompensa da camada sai uma vez");
    }

    /// <summary>Caiu e voltou com o grupo votando a descida: entra na votação. Antes esperava um planejamento que só viria depois do voto dele.</summary>
    [UnityTest]
    public IEnumerator Rejoin_WhileTheGroupVotes_EntersTheVote()
    {
        yield return Battle(); KillBeasts(); yield return null; var s = Copy(SyncReason.Rejoin); s.stage = (int)HostStage.BetweenLayers; int gold = PlayerProfile.Gold; _rm.JoinInProgress(); yield return null; Assert.IsTrue(_rm.NotReadyForRound);
        _sync.TakeState(s); yield return null; Assert.AreEqual(HostStage.BetweenLayers, _rm.Stage); Assert.IsFalse(_rm.NotReadyForRound); Assert.IsTrue(Field<bool>(_rm, "_invVisible") || Field<bool>(_rm, "_rollsVisible") || Field<bool>(_rm, "_exploring"), "com o baú, o inventário ou a barra do pós-batalha (2026-12-27) na tela, onde se vota"); Assert.AreEqual(gold, PlayerProfile.Gold, "quem voltou não recebe duas vezes");
    }

    /// <summary>O plano confirmado que o anfitrião não recebeu vai de novo; e o aviso de próximo round que chega cedo espera a vez.</summary>
    [UnityTest]
    public IEnumerator Confirmed_ButLostOnTheWay_IsSentAgain_AndEarlyAdvancesWait()
    {
        yield return Battle(); Field<PlanningController>(_rm, "_planner").TutorialAddWait(); _rm.ConfirmPlan(); var got = Field<System.Collections.IDictionary>(_sync, "_receivedPlans"); yield return WaitFor(() => got.Count == 1, 3f, "plano recebido"); var s = Copy(); s.collecting = true; s.submitted.Clear(); got.Clear();
        _sync.TakeState(s); yield return null; Assert.AreEqual(1, got.Count, "foi de novo"); Assert.IsTrue(Field<bool>(_rm, "_waitingLockstep")); _sync.TakeState(s); yield return null; Assert.AreEqual(1, got.Count);
        yield return WaitFor(() => _rm.Phase == RoundPhase.Resolving, 25f, "round rodando"); _plannings = 0; _rm.ProceedToNextRoundMp(1); _rm.ProceedToNextRoundMp(1); Assert.AreEqual(RoundPhase.Resolving, _rm.Phase, "não corta o round no meio"); yield return WaitFor(() => _rm.Phase == RoundPhase.Planning, 60f, "2º planejamento"); yield return Real(2f);
        Assert.AreEqual(1, _plannings, "um planejamento só"); Assert.AreEqual(2, _rm.RoundNumber); Assert.AreEqual(0, Field<Queue<int>>(_rm, "_advances").Count);
    }

    [UnityTest]
    public IEnumerator Menu_HasTheButton_AndClosesWithANotice()
    {
        yield return Battle();
        var menu = SandboxController.Instance; Assert.IsNotNull(menu); menu.Toggle(); yield return null;
        List<Button> Buttons() => menu.GetComponents<UIDocument>().SelectMany(d => d.rootVisualElement.Query<Button>().ToList()).ToList();
        CollectionAssert.AreEqual(new[] { "Continuar", "Ressincronizar todos", "Sair da partida" }, Buttons().Select(b => b.text)); foreach (var b in Buttons()) Assert.Greater(b.worldBound.height, 10f);
        var go = Buttons()[1]; using (var ev = new NavigationSubmitEvent { target = go }) go.SendEvent(ev); yield return null; yield return null;
        Assert.IsFalse(menu.IsMenuOpen, "o clique fecha o menu"); Assert.IsTrue(Field<string>(Field<BattleHUD>(_rm, "_hud"), "_planNote").Contains("Não há outro jogador"), "e avisa na tela");
    }

    /// <summary>Celular: o Voltar é o Esc. Planejando ele sumia por causa do Desfazer da doca, e não havia como abrir o menu da partida.</summary>
    [UnityTest]
    public IEnumerator Phone_CanOpenTheMenu_WhilePlanning()
    {
        var phone = MobileHUD.Create(false); yield return Battle(); var menu = SandboxController.Instance; for (int i = 0; i < 15; i++) yield return null;
        var back = phone.GetComponent<UIDocument>().rootVisualElement.Q<Button>("mobile-back"); Assert.AreEqual(DisplayStyle.Flex, back.resolvedStyle.display, "Voltar aparece durante o planejamento");
        PointerInput.RequestBack(); yield return null; yield return null; Assert.IsTrue(menu.IsMenuOpen, "e abre o menu");
        // O texto do cliente é o mais comprido: tem de caber no botão, no PC e no celular.
        var panel = Resources.Load<PanelSettings>(PangeaSkirmish.UI.PangeaScreen.PanelSettingsResource); var keep = panel.referenceResolution;
        try
        {
            foreach (var res in new[] { new Vector2Int(1920, 1080), MobileHUD.MobileReference })
            {
                panel.referenceResolution = res; for (int i = 0; i < 4; i++) yield return null;
                var b = menu.GetComponents<UIDocument>().SelectMany(d => d.rootVisualElement.Query<Button>().ToList()).First(x => x.text.StartsWith("Ressincronizar"));
                float need = b.MeasureTextSize("Ressincronizar com o anfitrião", 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x; Debug.Log($"[ResyncPlayTests] {res}: texto {need:0}, botão {b.contentRect.width:0}, fonte {b.resolvedStyle.fontSize}"); Assert.LessOrEqual(need, b.contentRect.width, $"texto do botão em {res}");
            }
        }
        finally { panel.referenceResolution = keep; }
    }
}
