using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// A batalha desta máquina recebendo o estado do anfitrião (2026-12-27): corta o que estiver rodando, copia tudo e entra onde ele está. O que
    /// fazer com cada estado é decidido na <see cref="ResyncRules"/>; o que vem nele, no <see cref="BattleSnapshot"/>.
    /// </summary>
    public partial class RoundManager
    {
        /// <summary>A execução do round está rodando nesta máquina.</summary>
        private bool _acting;
        /// <summary>Entre o aviso de que o round fechou e o planejamento aberto (pausa, faixa do round, corpos deslizando).</summary>
        private bool _starting;
        /// <summary>Entrou com a partida rodando: espera o estado do anfitrião para abrir o primeiro planejamento.</summary>
        private bool _waitingHost;
        private bool _inBattle;
        /// <summary>O último round que já deu lugar ao seguinte aqui, e os avisos que chegaram com um round ainda rodando.</summary>
        private int _advancedAfter; private readonly Queue<int> _advances = new Queue<int>();
        // O que a janela de reação deixa no campo: cortada no meio, ninguém mais limparia.
        private List<BattleLabel> _spotLabels;
        private readonly List<List<GameObject>> _reactMarks = new List<List<GameObject>>();

        /// <summary>A batalha já começou nesta máquina.</summary>
        public bool InBattle => _inBattle;
        /// <summary>Um envelope de round tem de esperar o planejamento abrir aqui.</summary>
        public bool NotReadyForRound => _acting || _starting || _waitingHost;

        /// <summary>Onde esta máquina está (o anfitrião só manda o estado planejando, ou com o round resolvido).</summary>
        public HostStage Stage => _phase == RoundPhase.GameOver ? HostStage.Over : _awaitingDescent ? HostStage.BetweenLayers
                                : _phase == RoundPhase.Planning ? HostStage.Planning : HostStage.Round;

        /// <summary>Aviso curto na tela e no histórico.</summary>
        public void ShowNotice(string text)
        {
            if (_hud == null) return;
            _hud.ShowPlanNote(text);
            _hud.LogAction($"<color=#2456a8>»</color> {text}");
        }

        /// <summary>Os contadores do round que vão junto do estado.</summary>
        public void StampState(StateSnapshot s)
        {
            s.stage = (int)Stage; s.battleRound = _round; s.globalTick = _globalTick; s.layer = Layer;
            s.reactSeq = _reactSeq; s.windowSeq = _windowSeq;
        }

        /// <summary>
        /// Entrou com a partida rodando (voltou de uma queda, ou veio assistir): não planeja em cima do mapa do começo. O planejamento abre quando o
        /// estado do anfitrião chegar, na hora se ele está planejando ou assim que o round de agora acabar.
        /// </summary>
        public void JoinInProgress()
        {
            _inBattle = true; _waitingHost = true;
            _phase = RoundPhase.Resolving;
            _hud.SetTimerVisible(false); _hud.SetConfirmVisible(false);
            _hud.SetPhase("ENTRANDO NA PARTIDA");
            _hud.ShowWaitingForPlacement();
            _hud.SetWaitingText("Entrando na partida: ela aparece aqui assim que este round acabar...");
        }

        public ResyncRules.Take DecideState(StateSnapshot s, int round) =>
            ResyncRules.Decide(s.roundNum, (HostStage)s.stage, round, _phase == RoundPhase.Planning && !_starting, _waitingLockstep && !_closedBeforeConfirm);

        /// <summary>Copia o estado do anfitrião (<paramref name="align"/> faz a cópia) e põe esta máquina onde ele está.</summary>
        /// <param name="lost">Ações do plano local que não cabem mais no estado novo.</param>
        public SnapshotReport TakeHostState(StateSnapshot s, ResyncRules.Take take, System.Func<SnapshotReport> align, out int lost)
        {
            lost = 0;
            var stage = (HostStage)s.stage;
            bool confirmed = take == ResyncRules.Take.KeepConfirmed, keep = confirmed || take == ResyncRules.Take.KeepPlan;

            // 1) O plano que está na tela, com os blocos de Muralha que ainda estavam na mão.
            _planner?.End();
            var me = keep ? LocalPlanningUnit() : null;
            UnitPlanWire plan = null; List<QueuedWire> carried = null; List<(string, ScheduledAction)> stash = null; bool swing = false;
            if (me != null) { plan = UnitPlanWire.FromUnit(me); carried = QueuedWire.FromQueue(me.CarriedQueue); stash = new List<(string, ScheduledAction)>(me.carriedStash); swing = me.swingVertical; }
            float timer = _timer, paused = _pauseUsed;

            // 2) Nada desta máquina continua rodando por baixo do estado novo.
            CutLocalAction();
            PlacementSync.Instance?.AlignWithHost(s.layer, s.stash, stage == HostStage.Planning);

            // 3) O estado.
            var report = align();
            // Fora da exploração o destino das ações cortadas não vale mais: fechar o pós-batalha não pode puxar ninguém para ele.
            if (stage != HostStage.BetweenLayers) _exploreLastDest.Clear();
            _round = s.battleRound; _globalTick = s.globalTick; CurrentGlobalTick = _globalTick;
            Layer = s.layer;
            if (s.clock >= 0f) DayNight.SetHour(s.clock);
            else if (DayNight.Current != s.hour) DayNight.Set(s.hour);
            _reactSeq = _reactClosedSeq = s.reactSeq; _windowSeq = _windowClosedSeq = s.windowSeq;
            foreach (var u in _units) if (u != null) u.isPlayerCharacter = IsLocalUnit(u);
            _playerUnit = LocalPlanningUnit() ?? _playerUnit;
            if (_grid != null) UnitCollisionBridge.SyncAll(_grid);
            _hud.RefreshUnitInfo(); RedrawSight();

            // 4) Onde o anfitrião está.
            bool endedHere = _phase == RoundPhase.GameOver || _awaitingDescent || _choosingSpawn;
            if (stage != HostStage.Planning)
            {
                if (stage == HostStage.Round) { if (endedHere) BackToBattle(); _phase = RoundPhase.Resolving; }   // o próximo round vem no aviso logo atrás
                else EndLikeHost(stage, (SyncReason)s.reason == SyncReason.Rejoin);
                // Camada vencida: cada um vai direto ao fim da ação cortada, onde o anfitrião também vai parar.
                if (stage == HostStage.BetweenLayers) { AdoptExplore(s); PlacementSync.Instance?.AdoptVotes(s); SettleExplore(); if (_grid != null) UnitCollisionBridge.SyncAll(_grid); }
                LogTimeline();
                return report;
            }
            if (endedHere) BackToBattle();
            _advancedAfter = Mathf.Max(_advancedAfter, s.roundNum);
            OpenPlanning();
            // Quem já planejava segue no próprio relógio; quem entra agora tem o que resta ao anfitrião.
            if (keep) { _timer = timer; _pauseUsed = paused; }
            else { _timer = Mathf.Max(UndoConfirmMinSeconds, s.timeLeft); StartCoroutine(PlanningCameraIntro(LocalPlanningUnit())); }
            _hud.SetTimer(Mathf.Max(0f, _timer));

            var now = LocalPlanningUnit();
            if (plan != null && now != null && now.CanPlanThisRound)
            {
                now.swingVertical = swing;
                if (confirmed) { UnitPlanWire.ApplyToUnit(plan, now); now.RecomputeTickBudget(); DraftStream.FlushNow(now); }   // é o que o anfitrião tem: nada sai dele aqui
                else { lost = PlanRebase.Restore(now, plan, carried, stash); _planner?.Begin(now); }
            }
            if (confirmed)
            {
                _planner?.End();
                _hud.SetTimerVisible(false); _hud.SetConfirmVisible(false);
                ShowConfirmed();
                // O plano saiu daqui com o anfitrião ainda virando o round e ele o recusou: sem mandar de novo, o round rodava com o meu vazio.
                if (s.collecting && LockstepBattleSync.Instance != null && !LockstepBattleSync.Instance.IsLocalSubmitted) LockstepBattleSync.Instance.OnPlanningComplete(again: true);
            }
            else if (s.collecting && LockstepBattleSync.Instance != null && LockstepBattleSync.Instance.IsLocalSubmitted)
                LockstepBattleSync.Instance.RetractPlan();   // o anfitrião guarda um plano que aqui não vale mais (desfeito a caminho): sai, e o de agora entra
            if (!s.collecting) OnCollectionClosed(false);   // ele já fechou a coleta: o envelope vem logo atrás
            RefreshWaitingNames();
            LockstepBattleSync.Instance?.RunHeldRound();
            return report;
        }

        /// <summary>
        /// Corta a execução do round nesta máquina: rotinas, câmera lenta e câmera de ação, janela de reação, e tudo o que uma ação pela metade deixa
        /// pendente. Depois disto só resta o estado, que vem do anfitrião.
        /// </summary>
        private void CutLocalAction()
        {
            bool moving = _acting || _starting || _exploreWalkers.Count > 0;
            StopAllCoroutines();
            _acting = _starting = _waitingHost = false; _advances.Clear();
            // As rotinas da exploração morreram junto: sem esquecê-las, a unidade não começaria mais nenhuma ação aqui.
            _exploreWalkers.Clear(); _exploreRuns.Clear(); DropAllHands(); _myCurrent = null; _exploreResolving = 0;
            _exploreHealed.Clear();   // o estado que chega manda na vida: um aviso de descanso depois dele tem de curar de novo

            SlowMotion.Reset();
            Music(MusicState.ReacaoFim);
            _camCtrl?.EndActionCam();
            _camActor = null; _lastFrameSize = -1f;

            if (!_awaitingDescent) { _hud.HideReactionMenu(); _hud.HidePrompt(); }   // na camada vencida esse mesmo painel é a tela DESCANSO: fechada, ninguém a reabre e o voto dele não vem
            _hud.UpdateBonusTimer(0f);
            EndSpotlight(_spotLabels); _spotLabels = null;
            foreach (var m in _reactMarks) ActionFx.ClearMarks(m);
            _reactMarks.Clear();
            _curReactSeq = 0; _curReactLocalChooser = false;
            _reactChoices.Clear(); _reactTimedOut.Clear(); _pendingIncrements.Clear();
            if (ActionFx.LastFire != null) ActionFx.LastFire.Hold = false;   // a magia parada no ar esperando a escolha termina o voo

            SpellResolver.DropPending(); AttackResolver.DropPending();
            _pendingDodges.Clear(); _waitingAttacks.Clear();
            _walkRoutes.Clear(); _pushable.Clear(); _bumps.Clear(); _provokedThisTick.Clear();
            _initOrder.Clear(); _ownTicks.Clear(); _released.Clear();
            _cascadeRound = false; CascadeInProgress = false; _tickHeadsAdvanced = false; _together = false;
            _reactionAttacker = _interceptedBy = _interceptFor = _pendingCounter = _hitAgainTarget = _lastReactor = null;
            _lastCounterHit = false; _reactionApplied = false; _lastApplied = ReactionKind.None;
            _hitAgainAim = _hitAgainEmptyAim = null; _reAimSpell = null;

            if (moving) foreach (var u in _units) if (u != null) u.StopAction();
        }

        /// <summary>
        /// A luta acabou no anfitrião: esta máquina abre a mesma tela. Já está nela, não mexe. O mesmo estado dá o mesmo resultado, e a recompensa sai uma vez por camada.
        /// </summary>
        /// <param name="rejoin">Voltou de uma queda: pode ter recebido a recompensa antes dela, então entra sem.</param>
        private void EndLikeHost(HostStage stage, bool rejoin)
        {
            if (stage == HostStage.Over ? _phase == RoundPhase.GameOver : _awaitingDescent) return;
            BackToBattle(); _phase = RoundPhase.Resolving; if (rejoin) _awardedLayer = Layer; bool won = GameModes.IsCoop && CountAliveTeams(out int side) == 1 && side != BeastAI.TeamId;
            if (stage == HostStage.BetweenLayers) { _hud.HideWaitingForPlacement(); if (won || !MpBattleDecided()) LayerCleared(); return; }
            if (rejoin) GameOver("A partida acabou."); else if (won) EndDescent(Layer); else if (!MpBattleDecided()) GameOver("A partida acabou.");   // vencida e no fim = o grupo recuou
        }

        /// <summary>A batalha tinha acabado só aqui (fim de jogo, ou camada vencida): fecha essas telas.</summary>
        private void BackToBattle()
        {
            _hud.HideEndScreen();
            EndExplore();   // pós-batalha que só esta máquina via: fecha (LayerCleared abre de novo se o host ainda está nele)
            _awaitingDescent = _choosingSpawn = false;
            _lootView = LootView.Closed;
            _invVisible = false; _hud.HideInventory();
            _hud.HideReactionMenu();
        }
    }
}
