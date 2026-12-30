using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PangeaSkirmish
{
    /// <summary>
    /// Semi-turno por TICKS (GDD-014). Cada "round" é um PONTO DE DECISÃO:
    /// só as unidades livres (fila vazia) planejam; depois a simulação avança tick a tick
    /// até a próxima unidade ficar livre. Ações resolvem no ÚLTIMO tick da sua duração;
    /// tudo que termina no mesmo tick resolve junto (movimento, depois ataques).
    /// Unidades ocupadas carregam a fila para o próximo ponto de decisão.
    /// </summary>
    public partial class RoundManager : MonoBehaviour
    {
        /// <summary>Duração do deslize de qualquer empurrão (segundos): a distância é a da magia, o tempo é o mesmo.</summary>
        const float PushDuration = 0.12f;
        /// <summary>A Rajada leva longe: segundos por casa (6 casas em 0,12 s seria um teleporte).</summary>
        const float PushCell = 0.045f;


        public float planningTime = 60f;
        public float zoomSize = 5.0f;      // tamanho ortográfico durante o "pequeno zoom"
        // Zoom do enquadramento automático e demais ritmos extras: GameTuning (Tuning.Get()).

        [Header("Ritmo das ações (pausas para acompanhar)")]
        public float camMoveDuration   = 0.45f; // duração-alvo dos movimentos de câmera
        public float preActionPause     = 0.35f; // antes de cada ação resolver
        public float postActionPause    = 0.55f; // depois de cada ação resolver
        public float initiativeHold      = 1.1f;  // tempo mostrando as rolagens de iniciativa
        public float slotPause           = 0.3f;  // entre slots de ação
        public float bonusConfirmTime    = 3f;    // tempo do prompt de confirmar incremento de ataque
        public float bonusStepTime       = 5f;    // tempo de escolher o passo extra (incr. de movimento)

        private GridManager _grid;
        public GridManager Grid => _grid;
        private PlanningController _planner;
        private BattleHUD _hud;
        private Canvas _canvas;
        private Camera _cam;
        private CameraController _camCtrl;
        private List<Unit> _units;

        /// <summary>Vitória: quem ficou de pé comemora (só os corpos com as animações do Tripo).</summary>
        private void CelebrateSurvivors()
        {
            if (_units == null) return;
            foreach (var u in _units)
                if (u != null && !u.IsDead && u.Model3D != null) u.Model3D.PlayVictory();
        }
        private Unit _playerUnit;
        private ScreenFlash _screenFlash;
        private TileEffectManager _tileFx;
        /// <summary>Zonas de magia da batalha (GDD-019). Exposto em SpellField.Current para o AttackResolver.</summary>
        private readonly SpellField _spellField = new SpellField();

        // ---- Lockstep MP (Fase 6) ----
        private bool _waitingLockstep; // true enquanto aguarda ExecuteRoundClientRpc
        /// <summary>2026-12-06: o host fechou a coleta (pode estar esperando a IA das feras): Desfazer não vale mais.</summary>
        private bool _collectionClosed;

        private RoundPhase _phase = RoundPhase.Resolving;
        /// <summary>Só HUD (aviso de atraso por reação): o avanço das filas deste tick já aconteceu?</summary>
        private bool _tickHeadsAdvanced;
        private float _timer;
        private int _round;
        private bool _gracePeriodUsed;
        private float _pauseUsed;   // segundos de relógio pausados neste ponto de decisão
        /// <summary>Tick global da batalha (GDD-014). Status/tiles/reações renovam a cada ticksPerRound.</summary>
        private int _globalTick;
        /// <summary>Tick global atual (marcas da barra de ticks). Igual em toda máquina do lockstep.</summary>
        public static int CurrentGlobalTick { get; private set; }

        // ---- Coop: Descida ao Inferno (GDD-015 §3) ----
        /// <summary>Camada atual da descida (1 = superfície).</summary>
        public int Layer { get; private set; } = 1;
        /// <summary>Número do round atual (sobe quando um round termina de resolver). Gates do tutorial.</summary>
        public int RoundNumber => _round;
        /// <summary>Reações aplicadas na batalha (tutorial: o jogador reagiu de verdade).</summary>
        public int ReactionsApplied { get; private set; }
        /// <summary>Quantos Interpor foram aplicados (LastReaction é zerado a cada nova pergunta de reação, então não serve).</summary>
        public int InterceptsApplied { get; private set; }
        /// <summary>Última reação aplicada e quem reagiu (gates/feedback do tutorial).</summary>
        public ReactionKind LastReaction => _lastApplied;
        public Unit LastReactor => _lastReactor;
        /// <summary>O grupo já descansou nesta camada (tutorial, Cap. 9).</summary>
        public bool RestedThisLayer => _restedThisLayer;
        private bool _awaitingDescent;   // camada vencida, esperando "descer ou recuar"
        private bool _choosingSpawn;     // descendo: o mapa novo já está na tela e o grupo escolhe onde nascer
        public const string DeepestLayerKey = "pangea.coop.deepestLayer";

        // pose-base da câmera (alvo do overview entre rounds)
        private float _camBaseSize;

        /// <summary>
        /// Centro do mapa para o overview de fim de round.
        /// Fix (2026-07-29): era cacheado uma vez no Setup. Como a rotação de vista
        /// é reindexação lógica, a posição física do centro muda a cada Q/E e o
        /// valor cacheado ficava obsoleto — a câmera mirava um ponto deslocado.
        /// Calculado no uso, e sobre o centro REAL (width-1)/2, que é o ponto fixo
        /// da permutação, em vez de width/2 truncado.
        /// </summary>
        private Vector3 CamBaseCenter =>
            _grid != null ? _grid.WorldCenter : new Vector3(0f, 0f, 10f);


        public RoundPhase Phase => _phase;

        /// <summary>Troca de estado para a música dinâmica (só apresentação: não entra na simulação).</summary>
        public static event System.Action<MusicState> OnMusicState;
        private static void Music(MusicState s) => OnMusicState?.Invoke(s);

        private void OnDestroy()
        {
            Music(MusicState.ReacaoFim);
            _spellField.Clear();
            if (SpellField.Current == _spellField) SpellField.Current = null;
            DayNight.ClearVisuals();   // o escuro da exploração não vai para o menu
            SlowMotion.Reset();   // sair da batalha no meio de uma câmera lenta (reação, câmera de ação) não pode levar a lentidão ao menu
        }

        public void Setup(GridManager grid, PlanningController planner, BattleHUD hud,
                          Camera cam, CameraController camCtrl, List<Unit> units, Unit playerUnit,
                          TileEffectManager tileFx = null)
        {
            _grid = grid;
            _spellField.Clear();
            SpellField.Current = _spellField;
            SpellResolver.WallBlocks.Clear(); SpellResolver.NextWallId = 0;   // mapa novo: sem muralhas de partida anterior
            BattleFeedback.Cam = cam;
            // Reinício rápido a qualquer momento pelo painel de LOG (F8), só para o anfitrião.
            GameLog.RestartAction = CanRestart ? (System.Action)RequestRestart : null;
            GameLog.RestartLabel = "Reiniciar partida (anfitrião)";
            Debug.Log($"[RoundManager] Setup: {units?.Count ?? 0} unidade(s), multiplayer={RuntimeMultiplayerSession.IsMultiplayer}, host={RuntimeMultiplayerSession.IsHost}, modo={RuntimeMultiplayerSession.CurrentConfig?.gameMode}");
            _planner = planner;
            _hud = hud;
            _hud.OnLeaveEarly = LeaveEarly;
            _cam = cam;
            _camCtrl = camCtrl;
            _units = units;
            _playerUnit = playerUnit;
            _tileFx = tileFx;
            _camBaseSize = cam.orthographicSize;
            _planner.SetHUD(hud);
            _planner.OnConfirmRequested = ConfirmPlan;
            _hud.BindConfirm(ConfirmPlan);
            _hud.BindUndoConfirm(UndoConfirm);
            // Registro idempotente: evita handler duplicado se Setup rodar 2x
            // (causaria rótulo de dano em duplicata no MP).
            Unit.OnDamageTaken -= SpawnDamageLabel;
            Unit.OnDamageTaken += SpawnDamageLabel;
            // Visão arcana ao vivo (2026-12-06): rascunhos/pensamento recebidos vão para a barra de ticks.
            DraftStream.Reset();
            DraftStream.Changed -= OnDraftChanged;
            DraftStream.Changed += OnDraftChanged;
            _screenFlash = ScreenFlash.Create(hud.Document);
            DayNight.Reset();   // GDD-024: toda partida começa de dia

            // Indicador de modo câmera
            if (_camCtrl != null)
            {
                _camCtrl.OnModeChanged += mode => _hud.SetCameraMode(mode);
                _hud.SetCameraMode(_camCtrl.Mode);
            }

            // Clique numa linha do log: apenas inspeciona (não mexe na câmera), em qualquer fase.
            _hud.OnLogLineClicked = unit =>
            {
                if (unit != null && !unit.IsDead) _hud.ShowUnitInfo(unit);
            };
        }

        private void OnDisable()
        {
            Unit.OnDamageTaken -= SpawnDamageLabel;
            DraftStream.Changed -= OnDraftChanged;
        }

        /// <summary>Rascunho (IA pensando ou outro jogador) entrou no buffer: mostra na barra. Só exibição.</summary>
        private void OnDraftChanged(PlanDraft d)
        {
            if (d == null || _hud == null) return;
            _hud.SetDraftPlan(UnitRegistry.Get(d.UnitId), d);
        }

        /// <summary>Round sendo planejado (o mesmo número que o host usa nos rascunhos). 0 fora do MP.</summary>
        private static int PlannedRoundNum() =>
            LockstepBattleSync.Instance != null ? LockstepBattleSync.Instance.CurrentRound + 1 : 0;

        /// <summary>
        /// MP (todas as máquinas): o host fechou a coleta. O plano enviado é o que vale (some o Desfazer) e, se a IA
        /// das feras ainda pensa, o texto de espera ganha "Inimigos pensando…" (RefreshWaitingNames).
        /// </summary>
        public void OnCollectionClosed(bool aiThinking)
        {
            _collectionClosed = true;
            if (_hud == null) return;
            _hud.SetUndoConfirmVisible(false);
            // 2026-12-06: quem ainda estava planejando (não confirmou, ou o Desfazer correu à frente deste aviso e o
            // host o ignorou) não edita mais: o envelope vai usar o que o host já tem. Sem isto o jogador editava por
            // até ~4 s (espera da IA) e via as mudanças descartadas sem explicação.
            if (_phase == RoundPhase.Planning && !_waitingLockstep && RuntimeMultiplayerSession.IsMultiplayer && !TutorialSession.Active)
            {
                _planner?.End();
                _waitingLockstep = true;
                _closedBeforeConfirm = true;
                _hud.SetTimerVisible(false);
                _hud.SetTimerWarning(false);
                _hud.SetConfirmVisible(false);
                _hud.SetPhase(PlateText("FECHADO"));
                _hud.ShowWaitingForPlacement();
            }
            _hud.SetAiThinking(aiThinking);
            RefreshWaitingNames();
        }

        /// <summary>A coleta fechou com o planejador local ainda aberto (texto de espera explica o que vale).</summary>
        private bool _closedBeforeConfirm;

        private void SpawnDamageLabel(Unit unit, int damage, bool isCritical)
        {
            if (_cam == null || unit == null) return;
            BattleLabel.CreateDamage(_cam, unit.HeadWorld, damage, isCritical);
            // Label animates and self-destructs

            // Flash de tela quando o JOGADOR toma dano crítico
            if (isCritical && unit == _playerUnit)
            {
                var t = RuntimeTuning.Active ?? Resources.Load<GameTuning>("GameTuning");
                _screenFlash?.FlashRed(t.flashDurationCrit, t.flashIntensityCrit);
            }
        }

        public void Begin() { _inBattle = true; _awardedLayer = -1; StartCoroutine(StartRound()); }

        private IEnumerator StartRound()
        {
            _starting = true;
            _round++;
            CombatTimeline.RoundStart(_round);   // log de tempos (2026-12-19)
            // GDD-029: quem terminou a ação sobreposto se empurra para fora, e o mapa cresce no lado
            // de que alguém chegou perto da borda — sempre aqui, na entrada do planejamento.
            if (_grid != null && Tuning.Get().unitsOverlapInAction)
            {
                var pushed = new List<(Unit u, Vector2Int from)>();
                OverlapResolver.ResolveUnits(_grid, _units, (u, from, to) =>
                {
                    pushed.Add((u, from));
                    _hud.LogAction($"<> {u.unitName} empurrado", u);
                }, snap: false);
                // Deslize visível antes do planejamento (todos ao mesmo tempo, 2× a velocidade de uma andada).
                int sliding = 0;
                foreach (var (u, from) in pushed)
                {
                    sliding++;
                    StartCoroutine(SlidePushed(u, from, () => sliding--));
                }
                while (sliding > 0) yield return null;
            }
            if (_grid != null) MapExpansion.ExpandIfNeeded(_grid, _units, _tileFx, _round);   // 2026-12-27: só o 1º round respeita a entrada
            // GDD-028: sincroniza a colisão real (unidades vivas + muralhas) no início de cada round.
            if (_grid != null) UnitCollisionBridge.SyncAll(_grid);
            // Reações renovam por "round de ticks" (ver AdvanceGlobalTick), não por ponto de decisão.
            if (_round == 1) foreach (var u in _units) if (!u.IsDead) u.ResetReactionsForRound();
            AudioManager.I?.Play(AudioManager.I.sfxRound);
            DashFx.Light = _units.Count > 16;   // batalha dos exércitos: efeitos e passos reduzidos
            if (_round == 1) Music(MusicState.Intro);
            _hud.SetPhase(PlateText("PLANEJANDO"));
            _hud.SetTimerVisible(false);
            _hud.SetConfirmVisible(false);
            LogTimeline();
            yield return new WaitForSeconds(Tuning.Get().roundBannerHold);
            // 2026-12-20 (Marcus): antes de começar a planejar, um pequeno zoom e giro no personagem do jogador.
            // No MP a câmera vai enquanto o planejamento já abre (não atrasa a coleta); no SP ela chega antes.
            if (RuntimeMultiplayerSession.IsMultiplayer) StartCoroutine(PlanningCameraIntro(LocalPlanningUnit()));
            else yield return PlanningCameraIntro(LocalPlanningUnit());
            EnterPlanning();
        }

        /// <summary>Unidade que o jogador local controla (SP: a do jogador; MP: a do dono local).</summary>
        private Unit LocalPlanningUnit()
        {
            if (!RuntimeMultiplayerSession.IsMultiplayer) return _playerUnit;
            ulong localId = Unity.Netcode.NetworkManager.Singleton != null
                ? Unity.Netcode.NetworkManager.Singleton.LocalClientId
                : RuntimeMultiplayerSession.LocalClientId;
            foreach (var u in _units) if (u != null && !u.IsDead && u.ownerId == localId) return u;
            return null;
        }

        private int _planningYawFlip = 1;

        /// <summary>
        /// Câmera de entrada do planejamento (2026-12-20, Marcus): a câmera começava longe demais. Dá um
        /// pequeno zoom (zoomSize) no personagem do jogador e um leve giro (planningCamYaw), espera assentar
        /// e volta o giro ao alinhado — o planejamento abre com o personagem em quadro.
        /// </summary>
        private IEnumerator PlanningCameraIntro(Unit u)
        {
            var T = Tuning.Get();
            if (_camCtrl == null || u == null || u.IsDead || !T.planningCamEnabled || TutorialSession.Active) yield break;
            if (_camCtrl.Mode == CameraMode.Manual) yield break;
            float side = _planningYawFlip; _planningYawFlip = -_planningYawFlip;
            _camCtrl.ActionFocus(u.transform.position, T.zoomSize, T.planningCamYaw * side);
            int gen = _camCtrl.FocusGen;
            if (_camCtrl.ActionSettled) { _camCtrl.LevelActionCam(gen); yield break; }
            float waited = 0f;
            while (!_camCtrl.ActionSettled && waited < T.actionCamMaxWait) { waited += Time.unscaledDeltaTime; yield return null; }
            _camCtrl.LevelActionCam(gen);   // se a ação já começou nesse meio-tempo, a geração mudou e isto não mexe
        }

        /// <summary>
        /// Linha do tempo no log (GDD-014 §7): suas unidades mostram a fila inteira;
        /// as dos outros só "livre" ou "ocupada" (informação incompleta).
        /// </summary>
        private void LogTimeline()
        {
            ulong localId = RuntimeMultiplayerSession.IsMultiplayer && Unity.Netcode.NetworkManager.Singleton != null
                ? Unity.Netcode.NetworkManager.Singleton.LocalClientId : 0;
            _hud.TimelinePlanning = _phase == RoundPhase.Planning;   // a régua do round começa no 1º tick ao planejar
            _hud.UpdateTimeline(_globalTick, _units, u =>
                RuntimeMultiplayerSession.IsMultiplayer ? u.ownerId == localId : u == _playerUnit);
        }

        /// <summary>Uma linha por unidade com a fila comprometida, recursos e posição. Só para o log.</summary>
        private void LogQueues()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"[Fila] tick {_globalTick} rodada {_round}:");
            foreach (var u in _units)
            {
                if (u == null) continue;
                sb.Append($"\n  {u.unitName}{(u.IsDead ? " (morto)" : "")} @({u.anchor.x},{u.anchor.y}) HP {u.currentHP}/{u.stats.MaxHP} Est {u.currentStamina} Mana {u.currentMana}: ");
                if (u.queue.Count == 0) { sb.Append("—"); continue; }
                for (int i = 0; i < u.queue.Count; i++)
                {
                    var q = u.queue[i];
                    if (i > 0) sb.Append(", ");
                    sb.Append(ActionShort(q.Type));
                    if (q.Type == ActionType.Spell) sb.Append($"[{q.Spell.SpellId}→({q.Spell.TargetTile.x},{q.Spell.TargetTile.y}){(q.Spell.TargetUnit != null ? " " + q.Spell.TargetUnit.unitName : "")}]");
                    else if (q.Type == ActionType.Move) sb.Append($"→({q.Dest.x},{q.Dest.y})");
                    else if (q.Type == ActionType.Attack && q.Attack.TargetUnit != null) sb.Append($"→{q.Attack.TargetUnit.unitName}");
                    sb.Append($" {q.Elapsed}/{q.Duration}");
                }
            }
            Debug.Log(sb.ToString());
        }

        private static string ActionShort(ActionType t) =>
            t == ActionType.Move ? "Mov" : t == ActionType.Attack ? "Atq" : t == ActionType.Concentrate ? "Con" : t == ActionType.Spell ? "Mag" : "Esp";

        /// <summary>Foco automático suave: pede o alvo ao CameraController e espera assentar.</summary>
        private IEnumerator FocusCamera(Vector3 center, float size, float duration)
        {
            if (_camCtrl != null)
            {
                var T = Tuning.Get();
                _camCtrl.FocusOn(center, size);
                yield return _camCtrl.WaitUntilSettled(Mathf.Max(duration, T.camSettleMinDuration) + T.camSettleExtra);
            }
            else yield return null;
        }

        /// <summary>Calcula o zoom necessário para mostrar todas as posições dadas.</summary>
        private float CalcZoomForPositions(Vector3[] positions, float padding = -1f)
        {
            if (padding < 0f) padding = Tuning.Get().autoFramePadding;
            if (positions == null || positions.Length == 0) return zoomSize;
            if (positions.Length == 1) return zoomSize;

            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            // Extensão na TELA: profundidade (Z) aparece pela metade e altura (Y) quase inteira.
            float sinP = Mathf.Sin(World3D.CamPitch * Mathf.Deg2Rad), cosP = Mathf.Cos(World3D.CamPitch * Mathf.Deg2Rad);
            foreach (var p in positions)
            {
                float sy = p.z * sinP + p.y * cosP;
                if (p.x < minX) minX = p.x;
                if (p.x > maxX) maxX = p.x;
                if (sy < minY) minY = sy;
                if (sy > maxY) maxY = sy;
            }

            float width  = (maxX - minX) + padding * 2f;
            float height = (maxY - minY) + padding * 2f;
            float aspect = (float)Screen.width / Mathf.Max(1, Screen.height);

            // Para câmera ortográfica: size controla metade da altura visível
            float requiredHeight = height;
            float requiredWidth  = width / aspect;
            float required = Mathf.Max(requiredHeight, requiredWidth) * 0.5f;

            var T = Tuning.Get();
            return Mathf.Clamp(required, T.autoFrameZoomMin, T.autoFrameZoomMax);
        }

        /// <summary>Foca na área de um ataque (atacante + alvo), respeitando modo Auto.</summary>
        private IEnumerator FocusOnAttackArea(Unit attacker, Unit target, float duration)
        {
            if (_camCtrl == null) yield break;
            if (_camCtrl.Mode == CameraMode.Manual) yield break;

            Vector3 atkPos = attacker.transform.position;
            Vector3 tgtPos = target != null && !target.IsDead ? target.transform.position : atkPos;
            Vector3 center = (atkPos + tgtPos) * 0.5f;
            float size = CalcZoomForPositions(new[] { atkPos, tgtPos });

            _camCtrl.FocusOnArea(center, size);
            yield return _camCtrl.WaitUntilSettled(duration + Tuning.Get().attackFocusSettleExtra);
        }

        /// <summary>Plano = "Esperar" até encher o round (tutorial: fera passiva e aliado de treino).</summary>
        private static void FillWaits(Unit u)
        {
            u.actionSequence.Clear(); u.plannedMoveCount = 0; u.RecomputeTickBudget();
            while (u.CanFit(ActionType.Wait))
            {
                u.actionSequence.Add(new ScheduledAction { Type = ActionType.Wait });
                u.RecomputeTickBudget();
            }
        }

        // -------------------- FASE DE PLANEJAMENTO --------------------
        private void EnterPlanning()
        {
            OpenPlanning();
            if (RuntimeMultiplayerSession.IsMultiplayer) LockstepBattleSync.Instance?.RunHeldRound();   // o envelope deste round chegou antes de esta máquina abrir o planejamento
        }

        private void OpenPlanning()
        {
            _starting = _waitingHost = false;
            _phase = RoundPhase.Planning;
            Music(MusicState.Planejamento);
            _gracePeriodUsed = false;
            _pauseUsed = 0f;
            _waitingLockstep = false;
            _hud.HideWaitingForPlacement();
            RefreshWaitingNames();

            // Todos planejam juntos (2026-11-14): quem tem ação atravessando o round mantém a fila
            // e planeja só os ticks que sobram depois dela.
            foreach (var u in _units)
                if (!u.IsDead) u.BeginPlanning();
            // 2026-12-06: plano do host vale só um round (marcado de novo pelo envelope, em toda máquina).
            // reactionMode também: intenção do host do round passado não vale para uma fera que cair no legado.
            foreach (var u in _units) { u.hostPlanned = false; u.reactionMode = BeastReactionMode.Default; }
            _collectionClosed = false;
            _closedBeforeConfirm = false;
            _hud.SetAiThinking(false);
            // Rascunhos de rounds anteriores saem; os deste round que chegaram antes (host mais rápido) ficam.
            int plannedRound = PlannedRoundNum();
            DraftStream.Clear(plannedRound);
            _hud.ClearDraftPlans();
            LogTimeline();   // barra de ticks no modo planejamento (só HUD; não mexe na simulação)
            if (RuntimeMultiplayerSession.IsMultiplayer)
                foreach (var d in new List<PlanDraft>(DraftStream.Drafts.Values))
                    if (d.RoundNum == plannedRound) _hud.SetDraftPlan(UnitRegistry.Get(d.UnitId), d);
            float decisionTime = Tuning.Get().decisionTime;

            // Tutorial (GDD-027 §8): sem timer de decisão — o jogador planeja no ritmo dele.
            // O director controla o avanço das lições; o round só resolve quando ConfirmPlan.
            if (TutorialSession.Active)
            {
                _hud.SetPhase("Tutorial — planeje e confirme");
                _hud.SetTimerVisible(false);
                _hud.SetTimerWarning(false);
                _timer = float.PositiveInfinity;
                if (_playerUnit != null && !_playerUnit.IsDead)
                {
                    _planner.Begin(_playerUnit);
                    _hud.ShowUnitInfo(_playerUnit);
                    _hud.SetConfirmVisible(true);
                }
                return;
            }

            if (RuntimeMultiplayerSession.IsMultiplayer)
            {
                // MP: planningTime da config; ordenar unidades por unitId para determinismo
                _units.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
                float cfgTime = RuntimeMultiplayerSession.CurrentConfig.planningTime;
                planningTime = cfgTime > 0f ? cfgTime : decisionTime;

                _hud.SetPhase(PlateText("PLANEJANDO"));

                // Habilita controle apenas da unidade do jogador local.
                // Usa o id direto do NGO (RuntimeMultiplayerSession pode ter sido capturado
                // cedo demais no cliente).
                ulong localId = Unity.Netcode.NetworkManager.Singleton != null
                    ? Unity.Netcode.NetworkManager.Singleton.LocalClientId
                    : RuntimeMultiplayerSession.LocalClientId;
                Unit controlled = null;
                foreach (var u in _units)
                    if (!u.IsDead && u.ownerId == localId)
                    { controlled = u; break; }
                Debug.Log($"[MP] Planejamento: localId={localId}, controlando '{(controlled != null ? controlled.unitName : "NENHUMA")}'");

                if (controlled != null && !controlled.IsDead && !controlled.CanPlanThisRound)
                {
                    // Ocupada: não decide neste ponto — confirma sozinha (pequeno atraso para o
                    // host já ter aberto a janela de coleta).
                    _hud.SetTimerVisible(false);
                    _hud.SetConfirmVisible(false);                    _timer = planningTime;
                    StartCoroutine(AutoConfirmBusy());
                }
                else if (controlled != null && !controlled.IsDead)
                {
                    _timer = planningTime;
                    _hud.SetTimerVisible(true);
                    _hud.SetTimerWarning(false);
                    _planner.Begin(controlled);
                    _hud.SetConfirmVisible(true);
                }
                else
                {
                    // Jogador local morto: auto-submit plano vazio
                    _hud.SetTimerVisible(false);
                    _hud.SetConfirmVisible(false);
                    _hud.LogAction(RuntimeMultiplayerSession.IsSpectator
                        ? "<color=#6f6a5e>Você está assistindo a partida.</color>"
                        : "<color=#a82c2c>Sua unidade foi eliminada — round automático.</color>");
                    _timer = planningTime; // ainda aguarda timer para sincronizar
                }

                // Host inicia coleta (mesma classe de bug: se Instance ainda for null aqui,
                // a coleta nunca começa e os planos submetidos são rejeitados o round todo).
                if (LockstepBattleSync.Instance != null && LockstepBattleSync.Instance.IsServer)
                {
                    BeginLockstepCollection();
                }
                else if (Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsServer)
                {
                    Debug.LogWarning("[MP] (host) LockstepBattleSync.Instance NULL ao entrar em Planning — aguardando antes de iniciar a coleta.");
                    StartCoroutine(BeginCollectionWhenReady());
                }
                return;
            }

            _hud.SetPhase(PlateText("PLANEJANDO"));
#if UNITY_EDITOR
            BattleScenario.StartThinking(this, _units, _grid, _round);
#endif
            planningTime = SandboxRules ? SandboxLauncher.RoundSeconds : decisionTime;   // Sandbox: 30 s por round

            // Jogador morto ou ocupado: pula direto para a simulação de ticks
            if (_playerUnit != null && !_playerUnit.IsDead && !_playerUnit.CanPlanThisRound)
            {
                _hud.SetTimerVisible(false);
                _hud.SetConfirmVisible(false);
                StartCoroutine(Flow.Smooth(ActionRoutine()));
                return;
            }
            if (_playerUnit == null || _playerUnit.IsDead)
            {
                _hud.SetTimerVisible(false);
                _hud.SetConfirmVisible(false);
                if (!ArmyScenario.Running) _hud.LogAction("<color=#a82c2c>Guerreiro eliminado — rodada automática.</color>");
                StartCoroutine(Flow.Smooth(ActionRoutine()));
                return;
            }

            _timer = planningTime;
            _hud.SetTimerVisible(true);
            _hud.SetTimerWarning(false);
            _planner.Begin(_playerUnit);
            _hud.SetConfirmVisible(true);
        }

        private const float UndoConfirmMinSeconds = 3f;

        /// <summary>Regras da sala Sandbox (30 s, sem fim). O cenário "Batalha grande" roda nela, mas joga para valer.</summary>
        private static bool SandboxRules => SandboxLauncher.Active && !BattleScenario.Running && !ArmyScenario.Running;

        private string PlateText(string state) => $"ROUND {_round}  ·  {state}";

        private void Update()
        {
            HandleInspectClick();
            DayNightUpdate();   // relógio e visual do dia e noite (RoundManager.DayNight)

            if (_exploring) { ExploreUpdate(); return; }   // pós-batalha em tempo real (RoundManager.Explore)
            if (_phase != RoundPhase.Planning) return;
            // Tutorial: o relógio de decisão fica desligado (GDD-027 §8).
            if (TutorialSession.Active) return;
            // Pausa o relógio enquanto o jogador monta a jogada, até o teto por ponto de decisão.
            // Sandbox: o round passa a cada 30 s cravados (sem pausa nem tempo extra).
            float pauseBudget = SandboxRules ? 0f : Tuning.Get().planningPauseBudget;
            if (_planner != null && _planner.IsEngaged && _pauseUsed < pauseBudget && !_waitingLockstep)
            {
                _pauseUsed += Time.deltaTime;
                _hud.SetTimer(Mathf.Max(0f, _timer));
                _hud.SetTimerPaused(true);
                return;
            }
            _timer -= Time.deltaTime;
            _hud.SetTimerPaused(false);
            _hud.SetTimer(Mathf.Max(0f, _timer));

            if (_timer <= 0f)
            {
                // Grace period só em SP (MP usa auto-submit via ConfirmPlan)
                if (!RuntimeMultiplayerSession.IsMultiplayer && !SandboxRules
                    && !_gracePeriodUsed
                    && _playerUnit != null && !_playerUnit.IsDead
                    && _playerUnit.remainingAP > 0)
                {
                    _gracePeriodUsed = true;
                    float grace = Tuning.Get().planningGraceSeconds;
                    _timer = grace;
                    _hud.SetTimerWarning(true);
                    AudioManager.I?.Play(AudioManager.I.sfxTimerWarning);
                    _hud.Log($"⚠ Tempo esgotado — {grace:0.#}s extras para gastar PA restantes!");
                }
                else
                {
                    _hud.SetTimerWarning(false);
                    ConfirmPlan();
                }
            }
        }

        /// <summary>
        /// Inspeção global: clicar numa unidade no mapa mostra sua info em qualquer fase,
        /// sem mexer na câmera. Não dispara durante picking de planejamento, prompts de
        /// bônus, ou quando o cursor está sobre a UI.
        /// </summary>
        private void HandleInspectClick()
        {
            // Botão direito no mapa, sem arrastar, fecha a inspeção (2026-11-14).
            if (PointerInput.RightClickThisFrame && !PointerOverUI()) { _hud?.HideUnitInfo(); return; }
            if (!PointerInput.Available || !PointerInput.ClickThisFrame) return;
            if (_planner != null && _planner.IsPicking) return; // o planner usa o clique
            if (_hud != null && _hud.IsPromptVisible) return;    // escolha de passo bônus
            if (PointerOverUI()) return;

            var u = UnitUnderMouse();
            if (u != null) _hud.ShowUnitInfo(u);
            else if (_hud != null) _hud.HideUnitInfo();
        }

        private bool PointerOverUI()
        {
            // UI Toolkit não é enxergado pelo EventSystem UGUI (fix 2026-11-10).
            return _hud != null && _hud.IsPointerOverUI();
        }

        private Unit UnitUnderMouse()
        {
            if (_cam == null || !PointerInput.Available) return null;
            Vector2 screen = PointerInput.Position;
            var world = RaycastGround(screen);
            // Seleção por collider 3D (migração XY→XZ): raycast do mouse contra as unidades.
            return Unit.PickAtWorld(_cam, screen);
        }

        private IEnumerator AutoConfirmBusy()
        {
            yield return new WaitForSeconds(0.25f);
            if (_phase == RoundPhase.Planning) ConfirmPlan();
        }

        /// <summary>
        /// Tutorial (GDD-027): o director reposiciona o elenco e reabre o planejamento sem
        /// resolver o round. Cancela qualquer rotina em andamento (banner, resolução) para o
        /// jogador voltar a planejar imediatamente.
        /// </summary>
        public void TutorialReplan()
        {
            if (!TutorialSession.Active) return;
            StopAllCoroutines();
            Music(MusicState.ReacaoFim);
            SlowMotion.Reset();   // a rotina cancelada podia estar numa câmera lenta (reação, câmera de ação) e não volta sozinha
            _camCtrl?.EndActionCam();
            _phase = RoundPhase.Planning;
            _planner?.End();
            EnterPlanning();
        }

        public void ConfirmPlan()
        {
            if (_phase != RoundPhase.Planning) return;
            if (_waitingLockstep) return; // já confirmou, aguardando host
            // 2026-12-06: coleta já fechada (host esperando a IA): um plano novo seria ignorado ("FORA da janela").
            if (_collectionClosed && RuntimeMultiplayerSession.IsMultiplayer && !TutorialSession.Active) return;
            AudioManager.I?.Play(AudioManager.I.sfxUIConfirm);
            _planner.End();
            _hud.SetTimerVisible(false);
            _hud.SetConfirmVisible(false);

            if (RuntimeMultiplayerSession.IsMultiplayer)
            {
                ShowConfirmed();
                if (LockstepBattleSync.Instance != null)
                {
                    LockstepBattleSync.Instance.OnPlanningComplete();
                }
                else
                {
                    // BUG conhecido de desync: se o objeto ainda não tiver replicado neste
                    // instante, o antigo "?." descartava a chamada em silêncio — o plano
                    // NUNCA era enviado, o host esperava o timeout e resolvia o round sem
                    // as ações deste jogador (dessincroniza o estado visível/HP/posição).
                    Debug.LogWarning("[MP] LockstepBattleSync.Instance NULL ao confirmar plano — aguardando aparecer antes de enviar.");
                    StartCoroutine(SendPlanWhenReady());
                }
                return;
            }

            StartCoroutine(Flow.Smooth(ActionRoutine()));
        }

        /// <summary>Plano confirmado: a tela espera os outros.</summary>
        private void ShowConfirmed()
        {
            _waitingLockstep = true;
            _hud.SetPhase(PlateText("CONFIRMADO"));
            // 2026-12-05: ainda dá para desfazer a confirmação nesta janela (o host espera
            // alguns segundos antes de fechar a coleta).
            _hud.ShowWaitingForPlacement();
            RefreshWaitingNames();
            _hud.SetUndoConfirmVisible(!_collectionClosed);   // coleta já fechada: nada a desfazer
        }

        /// <summary>
        /// Desfaz a confirmação do plano enquanto o round não começou (MP). O host tira o plano da
        /// coleta e espera a re-confirmação; inclusive quando todos já tinham confirmado (há uma
        /// janela curta de ~2,5 s antes de o host rodar o round).
        /// </summary>
        public void UndoConfirm()
        {
            if (_phase != RoundPhase.Planning || !_waitingLockstep) return;
            if (!RuntimeMultiplayerSession.IsMultiplayer) return;
            // 2026-12-06: coleta já fechada (host esperando a IA): o plano enviado vai rodar; não reabre o planejador.
            if (_collectionClosed) { _hud.SetUndoConfirmVisible(false); return; }
            var sync = LockstepBattleSync.Instance;
            if (sync != null) sync.RetractPlan();

            _waitingLockstep = false;
            // Desfez com o relógio zerado: sem uma folga o quadro seguinte confirmaria de novo. Curta, para o
            // host (planningTime + folga) ainda receber o plano.
            _timer = Mathf.Max(_timer, UndoConfirmMinSeconds);
            _hud.HideWaitingForPlacement();
            _hud.SetPhase(PlateText("PLANEJANDO"));
            _hud.SetTimerVisible(true);
            _hud.SetConfirmVisible(true);
            if (_playerUnit != null && !_playerUnit.IsDead) _planner.Begin(_playerUnit);
            _hud.LogAction("<color=#8f5a0c>↶</color> Confirmação desfeita — o plano voltou para edição.");
        }

        private void BeginLockstepCollection()
        {
            // Conta só jogadores AINDA VIVOS (com pelo menos uma unidade viva).
            // Jogadores já eliminados não devem travar a fase de planejamento.
            int players = LockstepBattleSync.Instance != null
                ? LockstepBattleSync.Instance.AlivePlayerCount()
                : (RoomManager.Instance != null
                    ? RoomManager.Instance.Slots.Count
                    : (Unity.Netcode.NetworkManager.Singleton != null ? Unity.Netcode.NetworkManager.Singleton.ConnectedClientsIds.Count : 1));
            LockstepBattleSync.Instance.BeginCollection(Mathf.Max(1, players));
        }

        private IEnumerator BeginCollectionWhenReady()
        {
            float t = 8f;
            while (LockstepBattleSync.Instance == null && t > 0f)
            {
                t -= Time.deltaTime;
                yield return null;
            }
            if (LockstepBattleSync.Instance != null)
                BeginLockstepCollection();
            else
                Debug.LogError("[MP] (host) LockstepBattleSync.Instance NUNCA apareceu (timeout 8s) — round travado, nenhum plano será coletado.");
        }

        /// <summary>Espera o LockstepBattleSync replicar no cliente antes de enviar o
        /// plano confirmado — evita que o "?." silencioso descarte a submissão.</summary>
        private IEnumerator SendPlanWhenReady()
        {
            float t = 8f;
            while (LockstepBattleSync.Instance == null && t > 0f)
            {
                t -= Time.deltaTime;
                yield return null;
            }
            if (LockstepBattleSync.Instance != null)
            {
                LockstepBattleSync.Instance.OnPlanningComplete();
            }
            else
            {
                Debug.LogError("[MP] LockstepBattleSync.Instance NUNCA apareceu (timeout 8s) — plano deste jogador foi PERDIDO neste round.");
            }
        }

        // -------------------- FASE DE AÇÃO (slot a slot) --------------------

        private IEnumerator ActionRoutine()
        {
            var T = Tuning.Get();
            // Sai de Planning já aqui: enquanto a fase ficava em Planning até o primeiro
            // movimento/ataque, o timer de decisão podia zerar e reenviar o plano.
            _phase = RoundPhase.Resolving;
            CombatTimeline.ActionStart();
            _hud.TimelinePlanning = false;
            // Visão arcana no planejamento (2026-12-06): uma fase de planejamento a menos, em toda máquina, uma vez.
            foreach (var u in _units) if (u.foresightPlans > 0) u.foresightPlans--;
            foreach (var u in _units) u.ClosePlanning();

#if UNITY_EDITOR
            yield return BattleScenario.ApplyPlans(_units, _grid);
            LeapScenario.BeforeCommit(_units);   // cenário de depuração do Salto (só editor)
            DefenseScenario.BeforeCommit(_units);   // cenário de depuração de Interpor/Bloquear/Esquiva (só editor)
#endif
            // 1) Unidades livres comprometem o plano na fila (plano vazio = Esperar).
            //    Ordem por unitId: mesma em todas as máquinas (lockstep).
            //    As feras (Coop) planejam aqui, em toda máquina, com o mesmo estado (GDD-015 §4).
            foreach (var u in _units)
            {
                if (u.IsDead) continue;
                if (u.tutorialAlly)
                {
                    // Aliado de treino (tutorial, Cap. 4): espera o round inteiro, sem decidir nada.
                    if (u.IsBusy) continue;
                    FillWaits(u);
                }
                else if (BeastAI.Controls(u))
                {
                    // Fera com ação que veio do round anterior: termina ela e segue com o plano novo, que entra depois na fila (2026-12-27). Sem plano do host, só termina.
                    if (u.IsBusy && !(u.hostPlanned && u.carriedTicks > 0)) continue;
                    if (TutorialHud.Active && TutorialHud.BeastIdle)
                        FillWaits(u);                // tutorial (anexo §2.10): antes das reações a fera só espera o round inteiro
                    // 2026-12-06: fera esperta com plano do host (envelope) NÃO replaneja; sem plano (tutorial, tier 0,
                    // falha da busca) segue o legado — determinístico em toda máquina.
                    else if (!u.hostPlanned) BeastAI.Plan(u, _units, _grid);
                }
                else if (u.IsBusy && u.carriedTicks <= 0) continue;   // ocupada sem ter passado pelo planejamento: segue na fila
                u.BuildQueueFromPlan();
                u.carriedTicks = 0;                  // a fila agora é uma só
            }
            // Diagnóstico (vai para o painel de LOG): a fila de cada unidade neste ponto de decisão.
            LogQueues();

            // 2) Próximo ponto de decisão = menor fila restante entre os vivos.
            // Round fechado (2026-11-13): todo mundo planeja o round inteiro e ele termina junto,
            // sempre ticksPerRound ticks, sem parar no meio para decidir.
            int segment = Mathf.Max(1, T.ticksPerRound);

            var burstMoves = new Dictionary<Unit, int>();
            _waitingAttacks.Clear();

            // Iniciativa em cascata (2026-12-05): todos rolam antes do round; o 1º age sozinho; o 2º começa quando o 1º termina;
            // cada seguinte entra quando o anterior cumpriu 2 ações do round.
            yield return RollRoundInitiative();
            Music(MusicState.Acoes);

            for (int t = 0; ; t++)
            {
                if (t >= segment && CascadeAllDone(segment)) break;
                if (t > segment * (_units.Count + 4)) { Debug.LogWarning("[Iniciativa] cascata passou do limite de ticks"); break; }
                UpdateCascadeRelease(segment);
                if (ArmyScenario.Running)   // batalha dos exércitos: cada soldado revê o resto da fila a cada ação (2026-12-25)
                    foreach (var u in _units) SoldierAI.Replan(u, _units, _grid, segment - (_ownTicks.TryGetValue(u, out var own) ? own : 0));
                _tickStart = Time.time;
                CombatTimeline.Tick();
                _hud.SetPhase(PlateText("RESOLVENDO"));

                // Avança a ação da frente de cada fila; coleta as que TERMINAM neste tick.
                var movesThisSlot   = new List<(Unit u, Vector2Int dest, bool incr)>();
                var attacksThisSlot = new List<(Unit u, PlannedAttack atk, bool incr, bool aimed)>();
                var spellsThisSlot  = new List<(Unit u, PlannedSpell sp)>();
                _provokedThisTick.Clear();
                bool didOther = false;        // concentrou, respirou ou bebeu: tem aviso na tela para ler
                _tickHeadsAdvanced = false;   // só HUD: a reação antes do avanço ainda conta este tick na fila
                // A magia paga Mana/Stamina no tick em que começa (2026-11-14): Concentrar/Respirar antes
                // dela já contam. Sem recurso na hora (ex.: drenado), a magia falha e sai da fila.
                foreach (var u in _units)
                {
                    if (u.IsDead || !CascadeActive(u, segment)) continue;
                    // A frente da fila pode mudar aqui (magia sem recurso, Dash da IA que não serve mais): confere a seguinte também.
                    // Antes, a magia que vinha depois de uma que falhou saía de graça (2026-12-25).
                    while (u.queue.Count > 0)
                    {
                        var q = u.queue[0];
                        if (q.Type != ActionType.Spell || q.Elapsed > 0 || q.Paid) break;
                        var d = q.Spell.Def;
                        if (d != null && d.effect == SpellEffect.Leap && BeastAI.Controls(u) && !CheckAiDash(u, segment - (_ownTicks.TryGetValue(u, out var spent) ? spent : 0))) continue;
                        if (d != null && (u.currentMana < d.ManaPart || u.currentStamina < d.StaminaPart))
                        {
                            _hud.LogAction($"<color=#a82c2c>✕</color> {u.unitName}: sem recurso para <b>{d.displayName}</b> (Mana {u.currentMana}/{d.ManaPart}, Stamina {u.currentStamina}/{d.StaminaPart})", u);
                            u.queue.RemoveAt(0);
                            continue;
                        }
                        if (d != null) { u.currentMana -= d.ManaPart; u.currentStamina -= d.StaminaPart; }
                        q.Paid = true;
                        break;
                    }
                }
                // Conjurar dentro do alcance de um inimigo provoca o golpe de oportunidade (GDD-020 §8).
                // EXCETO magias FÍSICAS (2026-11-14, regra do Marcus): conjurar uma magia física é ataque,
                // não conjuração — não provoca oportunidade.
                var castStarts = new List<Unit>();
                foreach (var u in _units)
                    if (!u.IsDead && u.queue.Count > 0 && CascadeActive(u, segment) && u.queue[0].Type == ActionType.Spell && u.queue[0].Elapsed == 0
                        && (u.queue[0].Spell.Def == null || !u.queue[0].Spell.Def.IsPhysical))
                        castStarts.Add(u);
                foreach (var cu in castStarts)
                {
                    yield return Provoke(cu, "começou a conjurar", null);
                    if (cu.counterInterrupted && cu.queue.Count > 0 && cu.queue[0].Type == ActionType.Spell)
                    {
                        // 2026-12-01 (Marcus): o acerto não corta mais a magia — ela começa 1 tick depois.
                        cu.counterInterrupted = false;
                        var q0 = cu.queue[0];
                        string nm = q0.Spell.Def != null ? q0.Spell.Def.displayName : q0.Spell.SpellId;
                        _hud.LogAction($"<color=#8f5a0c>↷</color> {cu.unitName}: <b>{nm}</b> atrasada 1 ação pelo golpe de oportunidade", cu);
                        BattleFeedback.Status(cu, "Atrasado", new Color(1f, 0.70f, 0.35f));
                        cu.DelayOneTick(_globalTick);
                        cu.provokeImmuneTick = _globalTick + 1;
                    }
                }
                _tickHeadsAdvanced = true;    // daqui em diante a fila já não inclui este tick
                var tickers = new List<Unit>();
                foreach (var u in _units)
                {
                    if (u.IsDead || u.queue.Count == 0 || !CascadeActive(u, segment)) continue;
                    tickers.Add(u);
                    var head = u.queue[0];
                    head.Elapsed++;
                    if (head.Elapsed < head.Duration) continue;
                    u.queue.RemoveAt(0);
                    switch (head.Type)
                    {
                        case ActionType.Move:   movesThisSlot.Add((u, head.Dest, head.IsBonus)); break;
                        case ActionType.Attack: attacksThisSlot.Add((u, head.Attack, head.IsBonus, head.IsAimed)); break;
                        case ActionType.Concentrate:
                            didOther = true;
                            // Concentrar dá Mana imediata, além da regeneração por tick (GDD-019 §4).
                            int regen = u.stats.ConcentrateMana;
                            u.GainMana(regen);
                            if (u.plannedConcentrations > 0) u.plannedConcentrations--;
                            _hud.LogAction($"✦ {u.unitName} concentrou +{regen} Mana", u);
                            break;
                        case ActionType.Breathe:
                            didOther = true;
                            // Respirar: espelho do Concentrar para o Corpo (GDD-020 §9).
                            int breath = Mathf.Max(0, Tuning.Get().breatheStamina);
                            u.GainStamina(breath);
                            BattleFeedback.Status(u, $"+{breath} Stamina", new Color(1f, 0.86f, 0.40f));
                            _hud.LogAction($"❂ {u.unitName} respirou +{breath} Stamina", u);
                            break;
                        case ActionType.Spell:
                            spellsThisSlot.Add((u, head.Spell)); u.pendingLeapThisTick = Unit.SpellMoveDest(head.Spell).HasValue;
                            break;
                        case ActionType.UseItem:
                        {
                            didOther = true;
                            // Poção (2026-11-30): sai da mochila e faz efeito no fim do tick; sem poção, nada.
                            int bi = head.ItemId != null ? u.backpack.IndexOf(head.ItemId) : -1;
                            if (bi < 0) { _hud.LogAction($"<color=#6f6a5e>x</color> {u.unitName}: a poção não está mais na mochila", u); break; }
                            u.backpack.RemoveAt(bi);
                            Loot.ApplyEffect(u, head.ItemId);
                            BattleFeedback.Status(u, Loot.NameOf(head.ItemId), new Color(0.50f, 0.79f, 0.48f));
                            _hud.LogAction($"⬢ {u.unitName} bebeu <b>{Loot.NameOf(head.ItemId)}</b>", u);
                            _hud.RefreshUnitInfo();
                            break;
                        }
                    }
                }

                foreach (var tu in tickers) _ownTicks[tu] = (_ownTicks.TryGetValue(tu, out var ot) ? ot : 0) + 1;
                // Cabeçalho do tick no histórico: cada ação fica sob o tick em que realmente acontece.
                bool anyAction = movesThisSlot.Count > 0 || attacksThisSlot.Count > 0 || spellsThisSlot.Count > 0;
                if (anyAction) _hud.LogRound(_globalTick);

                // Muralha bloqueia movimento: quem não tem rota até o destino desviando das células dela fica parado
                // (GDD-019 §3.2). Com obstáculos e altura, a rota é recalculada (BFS) em vez da linha reta.
                // A conta é feita na hora de cada andada (2026-12-26): uma magia deste tick pode abrir ou fechar o caminho antes dela.
                bool Walled((Unit u, Vector2Int dest, bool incr) m)
                {
                    bool blocked = RouteBlockedByBarrier(m.u, m.dest);
                    if (blocked) { m.u.pendingMoveThisTick = false; _hud.LogAction($"<color=#6f6a5e>x</color> {m.u.unitName}: a Muralha bloqueia o caminho", m.u); }
                    return blocked;
                }

                // Um enquadramento por tick, cobrindo todos que agem.
                if (anyAction)
                {
                    var actors = new List<Vector3>();
                    foreach (var sp in spellsThisSlot) actors.Add(sp.u.transform.position);
                    foreach (var m in movesThisSlot) { actors.Add(m.u.transform.position); actors.Add(_grid.AnchorToWorldCenter(m.dest, m.u.stats.Footprint)); }
                    foreach (var a in attacksThisSlot)
                    {
                        actors.Add(a.u.transform.position);
                        if (a.atk.TargetUnit != null && !a.atk.TargetUnit.IsDead) actors.Add(a.atk.TargetUnit.transform.position);
                    }
                    var playing = new List<Unit>();
                    foreach (var sp in spellsThisSlot) if (!playing.Contains(sp.u)) playing.Add(sp.u);
                    foreach (var m in movesThisSlot) if (!playing.Contains(m.u)) playing.Add(m.u);
                    foreach (var a in attacksThisSlot) if (!playing.Contains(a.u)) playing.Add(a.u);
                    yield return FrameGroup(actors, playing);
                }

                // Fuga por AGI (2026-11-14): a andada de quem tem MAIS AGI que todos os inimigos que golpeiam
                // ou conjuram neste tick resolve ANTES deles (escapa). As outras ficam depois (magias → ataques → andadas).
                var earlyMoves = SplitEarlyMoves(movesThisSlot, attacksThisSlot.ConvertAll(x => x.u), spellsThisSlot.ConvertAll(x => x.u));
                earlyMoves.RemoveAll(m => Walled(m));
                if (earlyMoves.Count > 0)
                {
                    foreach (var m in earlyMoves) _hud.LogAction($"<color=#2456a8>»</color> {m.u.unitName} é mais ágil: sai antes do golpe", m.u);
                    CombatTimeline.Step("andar", "Andada (antes)", TimelineNames(earlyMoves.ConvertAll(m => m.u)), _globalTick);
                    if (earlyMoves.Count > 0) yield return ActionCam(earlyMoves[0].u, null, false, wait: false);
                    yield return ResolveMovementSlot(earlyMoves);
                    CombatTimeline.EndGroup("andar");
                }
                foreach (var u in _units) { u.pendingMoveThisTick = false; u.moveCancelledThisTick = false; }
                foreach (var m in movesThisSlot) { m.u.pendingMoveThisTick = true; m.u.pendingMoveDest = m.dest; }
                // Magias que terminam neste tick (GDD-019) resolvem ANTES das andadas do mesmo tick
                // (2026-11-14): quem ia sair do lugar toma o dano onde estava, e o visual bate com o dano. Ordem por unitId, como o resto do lockstep.
                bool anySpellFx = false;
                foreach (var (su, sp) in spellsThisSlot)
                {
                    su.pendingLeapThisTick = false;
                    if (su.IsDead) continue;
                    CombatTimeline.Step("magia", "Magia: " + sp.SpellId, su.unitName, _globalTick);
                    yield return ActionCamForSpell(su, sp);
                    // Visual primeiro (lê posições de antes do efeito); o Salto anima de onde saiu.
                    var castFrom = su.transform.position;
                    var castFromCell = su.anchor;
                    Debug.Log($"[Magia] {su.unitName} resolve {sp.SpellId} em ({sp.TargetTile.x},{sp.TargetTile.y}) alvo={(sp.TargetUnit != null ? sp.TargetUnit.unitName : "—")} de ({su.anchor.x},{su.anchor.y})");
                    // O visual nunca pode impedir a regra de resolver: se falhar, registra e segue.
                    DashFx.Light = _units.Count > 16;
                    try { ActionFx.MarkSpell(_grid, su, sp, _units); ActionFx.PlaySpell(su, sp, _grid, _units); }
                    catch (System.Exception ex) { Debug.LogError($"[Magia] falha no VISUAL de {sp.SpellId}: {ex}"); }
                    if (ActionFx.CurvingSpell != null) yield return WatchHomingSpell(su, sp.TargetUnit);
                    // Esquivar também vale contra magia (Bloquear não, GDD-020 §8).
                    List<Vector2Int> spellCells = null;
                    if (sp.Def != null && sp.Def.area > 0)
                    {
                        spellCells = SpellResolver.PreviewCells(su, sp);   // mesmo centro da resolução
                    }
                    if (ActionFx.LastFire != null) ActionFx.LastFire.Hold = true;   // quem pode esquivar decide antes de o fogo chegar
                    foreach (var tgt in SpellResolver.DamageTargets(su, sp, _units))
                        if (tgt.CanReact(ReactionKind.Dodge))
                        {
                            _reactionAttacker = su;
                            yield return React(tgt, new List<ReactionKind> { ReactionKind.Dodge }, su, spellCells);
                        }
                    var fire = ActionFx.LastFire; Coroutine fireSlow = null; if (fire != null) fire.Hold = false;
                    if (fire != null && !DashFx.Light) yield return WaitFire(su, sp, fire);   // o dano cai quando o fogo chega
                    List<string> spellLines;
                    SpellResolver.DeferPushes = true;   // os empurrões desta magia são animados abaixo
                    try { spellLines = SpellResolver.Resolve(su, sp, _units, _grid, _spellField); }
                    catch (System.Exception ex)
                    {
                        Debug.LogError($"[Magia] falha ao RESOLVER {sp.SpellId} de {su.unitName}: {ex}");
                        spellLines = new List<string> { $"<color=#a82c2c>✕</color> {su.unitName}: {sp.SpellId} falhou (ver LOG)" };
                    }
                    foreach (var line in spellLines)
                        _hud.LogAction(line, su);
                    if (fire != null && UnitModel3D.TryFire(sp.Def, out var fireKind))
                    {
                        if (fireKind == FireKind.Step) yield return SkyLand(su, sp, fire);   // a regra já levou o corpo; ele ainda está caindo
                        else yield return FireHit(fireKind, DashFx.FireGrow(SpellResolver.AreaRadius(sp.Def), sp.Def.BoostLevel(SpellBoost.Power), sp.Def.BoostLevel(SpellBoost.Range)), fireKind == FireKind.Jet && sp.Def.BoostLevel(SpellBoost.Element) > 0);
                        if (fireKind == FireKind.Tide && fire.Drains && !DashFx.Light) yield return new WaitForSeconds(TideHome);   // a Mana ainda está voltando para quem conjurou
                        if (fireKind == FireKind.Wall && !DashFx.Light) yield return new WaitForSeconds(Mathf.Clamp(DashFx.Runner.WallBusy, 0f, 1f));   // a parede ainda está subindo ou deslizando, com gente em cima
                        if (fireKind == FireKind.Burst && !DashFx.Light) fireSlow = StartCoroutine(SlowTail(TackleSlowSeconds, TackleSlowScale));   // a mesma câmera lenta da trombada
                    }
                    bool prepared = sp.Def != null && su.Model3D != null && !su.IsDead && UnitModel3D.TryPrep(sp.Def.effect, out _);
                    if (prepared) yield return PlayPrepBeat(su, sp.Def.effect);
                    yield return PlayPendingDodges();   // o dano da magia entrou: agora quem esquivou anda
                    // Primeiro o empurrão, depois a esquiva perfeita (2026-12-27), como o simulador: antes o empurrão devolvia o corpo a onde ele estava e a esquiva se perdia. O Dash anima o seu em PlayDash.
                    if (SpellResolver.PendingPushes.Count > 0 && sp.Def != null && sp.Def.effect != SpellEffect.Leap) yield return PlayPendingPushes();
                    yield return PlayAutoDodges();      // 2026-12-06: quem esquivou desta magia anda antes do Hit Again (o que sobrou aqui é só deles)
                    // 2026-12-04 (Teleguiado para magias): se a magia caiu num ponto vazio, o jogador refaz a mira de reação.
                    // O re-lançamento é de graça (a Mana já foi paga) e precisa estar dentro de DEX+INT do ponto do erro.
                    if (su.teleguiadoOrigin.HasValue && !su.IsDead && su.CanReact(ReactionKind.HitAgain))
                    {
                        var spOrigin = su.teleguiadoOrigin.Value;
                        Unit spTrig = su;
                        foreach (var o in _units) if (o != null && !o.IsDead && o != su && o.anchor == spOrigin) { spTrig = o; break; }
                        _reactionAttacker = null; _hitAgainTarget = null;
                        _hitAgainEmptyAim = SpellAgainAim(su, sp, spOrigin);   // sem clique (fera, tempo esgotado) ela volta no alvo. Antes ia para a célula (0,0)
                        _reAimSpell = sp; _reAimOrigin = spOrigin;   // a mira mostra a área da magia já na escolha
                        yield return React(su, new List<ReactionKind> { ReactionKind.HitAgain }, spTrig);
                        _reAimSpell = null;
                        if (_lastApplied == ReactionKind.HitAgain && !su.IsDead)
                        {
                            var spAim = _hitAgainAim ?? HitAgainFallback();
                            int spReach = Mathf.Max(1, Mathf.RoundToInt(su.stats.DEX + su.stats.INT));
                            if (GridManager.FootprintGap(spOrigin, 1, spAim, 1) <= spReach)
                            {
                                var ps2 = WithTarget(su, sp, spAim);
                                // Mira com a forma da magia (2026-12-04): a área que ela vai cobrir, não só uma célula.
                                ActionFx.GroundFlash(_grid, SpellResolver.PreviewCells(su, ps2), ElementInfo.Color(ps2.Def != null ? ps2.Def.PrimaryElement : SpellElement.Air), 0.8f, 0.6f);
                                yield return FlyBack(su, "SpellOrb", spOrigin, spAim, ElementInfo.Color(ps2.Def != null ? ps2.Def.PrimaryElement : SpellElement.Air));
                                if (UnitModel3D.TryFire(ps2.Def, out var fk2) && su.Model3D != null)
                                {
                                    SpellResolver.NoDodge = true;   // o desenho cai onde a regra vai cair
                                    try { ActionFx.FireSize(su, ps2, _grid, out var ft, out float fm, out float fr, out float fg, out _);
                                    DashFx.Runner.FireImpact(fk2, ft, ft - su.transform.position, su.Model3D.ModelScale, fm, fr, fg, fk2 == FireKind.Jet ? ps2.Def.BoostLevel(SpellBoost.Element) : 0); }
                                    finally { SpellResolver.NoDodge = false; }
                                }
                                List<string> relaunch;
                                SpellResolver.NoDodge = true;
                                try { relaunch = SpellResolver.Resolve(su, ps2, _units, _grid, _spellField); }
                                catch (System.Exception ex) { Debug.LogError($"[Teleguiado] {ex}"); relaunch = new List<string>(); }
                                finally { SpellResolver.NoDodge = false; }
                                foreach (var line in relaunch) _hud.LogAction("<color=#2456a8>◎ Re-lançamento</color> " + line, su);
                                yield return PlayPendingDodges();
                            }
                            else _hud.LogAction($"<color=#6f6a5e>x</color> {su.unitName}: re-lançamento fora de alcance (DEX+INT)", su);
                        }
                        _hitAgainAim = _hitAgainEmptyAim = null;
                    }
                    su.teleguiadoOrigin = null;   // o Teleguiado vale só para esta magia
                    var sdef = sp.Def;
                    var dashHit = SpellResolver.DashHit; SpellResolver.DashHit = null;
                    if (sdef != null && sdef.effect == SpellEffect.Leap && su.Model3D != null && !su.IsDead && (su.anchor != castFromCell || dashHit != null))
                        yield return PlayDash(su, castFromCell, su.anchor, dashHit);
                    // O dano do Impacto é regra: vale mesmo sem animação, e nunca sobra para o Dash seguinte.
                    foreach (var line in SpellResolver.TakePendingImpact()) _hud.LogAction(line, su);
                    SpellResolver.DeferPushes = false;
                    if (SpellResolver.PendingPushes.Count > 0) yield return PlayPendingPushes();   // empurrões de magias (o Dash já animou o seu)
                    if (fireSlow != null) yield return fireSlow;   // o tempo volta ao normal antes da próxima ação
                    if (fire != null && !DashFx.Light) yield return new WaitForSeconds(FireBeat);
                    if ((!prepared && fire == null) || DashFx.Light) anySpellFx = true;   // o gesto da magia física já deu o tempo dela
                }
                CombatTimeline.EndGroup("magia");
                if (anySpellFx)
                {
                    CombatTimeline.Step("pausa", "Pausa depois das magias", "", _globalTick);
                    yield return new WaitForSeconds(Tuning.Get().spellFxPause);
                    CombatTimeline.EndGroup("pausa");
                }

                // Ataques também resolvem ANTES das andadas do mesmo tick (2026-11-14), como magias e reações:
                // ordem do tick = magias → ataques → andadas. Quem ia sair toma o golpe onde estava.
                if (attacksThisSlot.Count > 0)
                {
                    RetargetAi(attacksThisSlot);
                    CombatTimeline.Step("golpe", "Golpe", TimelineNames(attacksThisSlot.ConvertAll(a => a.u)), _globalTick);
                    yield return ActionCamForAttack(attacksThisSlot[0].u, attacksThisSlot[0].atk);
                    yield return ResolveAttackSlot(attacksThisSlot);
                    CombatTimeline.EndGroup("golpe");
                }

                movesThisSlot.RemoveAll(m => m.u.moveCancelledThisTick || m.u.IsDead);   // Lasca de pedra / morreu na magia ou no golpe
                // Empurrado neste mesmo tick: a andada de agora segue o deslocamento do empurrão (SpellResolver.ShiftQueuedMoves desloca o
                // pendingMoveDest). 2026-12-20: antes lia o Dest do PRÓXIMO Move da fila, e com dois Moves seguidos o primeiro andava
                // para o destino do segundo (parado quando ele passava do alcance de uma andada: a fera nunca saía do lugar).
                for (int mi = 0; mi < movesThisSlot.Count; mi++)
                {
                    var mv = movesThisSlot[mi];
                    if (mv.u.pendingMoveDest != mv.dest)
                        movesThisSlot[mi] = (mv.u, mv.u.pendingMoveDest, mv.incr);
                }
                movesThisSlot.RemoveAll(m => Walled(m));   // já com a parede que subiu, andou ou explodiu neste tick
                var beforeAnchor = new Dictionary<Unit, Vector2Int>();
                if (movesThisSlot.Count > 0)
                {
                    foreach (var (u, _, _) in movesThisSlot)
                        beforeAnchor[u] = u.anchor;
                    CombatTimeline.Step("andar", "Andada", TimelineNames(movesThisSlot.ConvertAll(m => m.u)), _globalTick);
                    yield return ActionCam(movesThisSlot[0].u, null, false, wait: false);
                    yield return ResolveMovementSlot(movesThisSlot);
                    CombatTimeline.EndGroup("andar");
                }
                // A marca de "andada neste tick" vale só até aqui: um empurrão fora do tick (entrada do planejamento) não pode
                // usar o destino de uma andada que já acabou como ponto de partida da fila.
                foreach (var (u, _, _) in movesThisSlot) u.pendingMoveThisTick = false;

                foreach (var (u, _, _) in movesThisSlot)
                {
                    if (u.IsDead) continue;
                    if (!beforeAnchor.TryGetValue(u, out var before)) continue;
                    int moved = Mathf.Abs(u.anchor.x - before.x) + Mathf.Abs(u.anchor.y - before.y);
                    if (moved <= 0) continue;
                    if (!burstMoves.ContainsKey(u)) burstMoves[u] = 0;
                    burstMoves[u] += moved;
                }
                // Fecha o log de avanço quando a próxima ação da fila não é movimento.
                foreach (var u in new List<Unit>(burstMoves.Keys))
                {
                    bool willMoveNext = u.queue.Count > 0 && u.queue[0].Type == ActionType.Move;
                    if (willMoveNext && (t < segment - 1 || _cascadeRound)) continue;
                    int tiles = burstMoves[u];                    burstMoves.Remove(u);
                }



                yield return PlayPendingDodges();   // garantia: nenhuma esquiva fica sem andar na tela
                // Esquiva perfeita (2026-12-04): as esquivas automáticas deste tick andam agora, entre os ticks.
                yield return PlayAutoDodges();
                // 2026-12-05: a esquiva automática muda a posição lógica dentro de DodgeMove, e o corpo só anda
                // com PlayPendingDodges. Sem este passo, a regra ficava no novo lugar e o corpo parado (desalinhado).
                yield return PlayPendingDodges();
                yield return AdvanceGlobalTick();
                // Cascata (2026-12-05): depois dos ticksPerRound globais, só quem ainda age continua a contar escudos/DoT
                // (as zonas seguem só nos primeiros ticks), senão a duração dos últimos da fila nunca andava.
                if (t < segment) foreach (var line in SpellResolver.TickEffects(_units, _spellField)) _hud.LogAction(line, null);
                else if (_cascadeRound) foreach (var line in SpellResolver.TickEffects(_units, _spellField, cu3 => CascadeActive(cu3, segment), false)) _hud.LogAction(line, null);   // zonas/DoT contam só ticksPerRound por round, como antes

                // Interrupção (GDD-019 §9.3; 2026-11-30): corta SÓ a ação atingida. O que faltava dela vira tempo
                // perdido e o resto da fila segue no lugar. A Mana da magia já foi gasta.
                bool interrupted = false;
                foreach (var u in _units)
                {
                    if (u.counterInterrupted)
                    {
                        // 2026-12-01 (Marcus): golpe de oportunidade que acertou (andando) não corta mais nada:
                        // a fila anda 1 tick para trás e tudo acontece depois.
                        if (!u.IsDead && u.queue.Count > 0)
                        {
                            _hud.LogAction($"<color=#8f5a0c>↷</color> {u.unitName}: o golpe de oportunidade atrasou a fila 1 ação", u);
                            BattleFeedback.Status(u, "Atrasado", new Color(1f, 0.70f, 0.35f));
                            u.DelayOneTick(_globalTick);
                            interrupted = true;
                        }
                        u.counterInterrupted = false;
                        continue;
                    }
                    if (u.IsDead || u.queue.Count == 0 || !u.queue[0].Interrupted) continue;
                    var q = u.queue[0];
                    string nm = q.Spell.Def != null ? q.Spell.Def.displayName : q.Spell.SpellId;
                    _hud.LogAction($"<color=#a82c2c>✕</color> {u.unitName}: <b>{nm}</b> interrompida ({q.DamageTaken} ≥ {SpellResolver.InterruptThreshold(u)}). Mana gasta.", u);
                    BattleFeedback.Interrupted(u, q.DamageTaken, SpellResolver.InterruptThreshold(u));
                    CutCurrentAction(u);
                    interrupted = true;
                }
                // Ataque à espera (2026-11-29): planejado no round, sai no fim do primeiro tick em que o alvo está no alcance.
                if (_waitingAttacks.Count > 0)
                {
                    _waitingAttacks.RemoveAll(w => w.u.IsDead || w.atk.TargetUnit == null || w.atk.TargetUnit.IsDead);
                    var ready = _waitingAttacks.FindAll(w => WillAttackHit(w.u, w.atk));
                    if (ready.Count > 0)
                    {
                        _waitingAttacks.RemoveAll(w => ready.Contains(w));
                        foreach (var w in ready) _hud.LogAction($"<color=#2456a8>⚔</color> {w.u.unitName}: {w.atk.TargetUnit.unitName} entrou no alcance — golpe planejado sai agora", w.u);
                        CombatTimeline.Step("golpe", "Golpe (alvo entrou no alcance)", TimelineNames(ready.ConvertAll(a => a.u)), _globalTick);
                        yield return ActionCamForAttack(ready[0].u, ready[0].atk);
                        yield return ResolveAttackSlot(ready);
                        CombatTimeline.EndGroup("golpe");
                    }
                }
                // A andada seguinte que o corpo esperava não veio (reação, golpe de oportunidade, atraso, morte):
                // sai da pose de caminhada agora, não daqui a 0,7 s.
                foreach (var hu in _units)
                    if (hu.HoldingWalkPose && !(hu.queue.Count > 0 && hu.queue[0].Type == ActionType.Move && hu.queue[0].Remaining <= 1))
                        hu.ReleaseWalkPose();
                LogTimeline();
                // Fluxo contínuo (2026-11-29): sem janela de Golpe Poderoso/Mirar entre ticks (só no planejamento).
                // Tick de duração fixa: se tudo acabou antes, completa o tempo; animações longas seguem no próximo.
                CombatTimeline.Step("espera", "Espera do tick", "", _globalTick);
                // Ninguém fez nada visível (só preparo): passa rápido, para uma ação emendar na outra (2026-12-24).
                float hold = anyAction || didOther || _provokedThisTick.Count > 0 ? Tuning.Get().tickDuration : Mathf.Min(Tuning.Get().tickDuration, QuietTick);
                while (Time.time - _tickStart < hold) yield return null;
                CombatTimeline.EndGroup("espera");

                if (!CheckAnyFactionAlive()) break;

                // Só andou (sem golpe, magia nem reação): não há o que "respirar" — o corpo segue direto para o
                // próximo tick de andada em vez de parar 0,1 s entre eles.
                bool onlyWalked = attacksThisSlot.Count == 0 && spellsThisSlot.Count == 0 && _provokedThisTick.Count == 0;
                if (anyAction && !onlyWalked)
                    if (slotPause > 0f) yield return new WaitForSeconds(slotPause);
            }

            // Cascata acabou: efeitos de fim de round uma vez só e o relógio volta a alinhar com ticksPerRound.
            _cascadeRound = false; CascadeInProgress = false;
            foreach (var cu2 in _units) { cu2.initiativeRoll = -1; cu2.initiativeRank = -1; cu2.initiativeWaiting = false; cu2.initiativeRevealed = false; }
            {
                int perR = Mathf.Max(1, T.ticksPerRound);
                int tickBefore = _globalTick;
                _globalTick = ((_globalTick + perR - 1) / perR) * perR; CurrentGlobalTick = _globalTick;
                // A imunidade a provocação "do próximo tick" não se perde no salto do relógio.
                foreach (var cu4 in _units) if (cu4.provokeImmuneTick >= tickBefore) cu4.provokeImmuneTick = _globalTick;
                yield return RoundEndEffects();
            }

            // Fim do round: ataque à espera que nunca alcançou o alvo é perdido (a Stamina extra volta).
            foreach (var w in _waitingAttacks)
            {
                if (w.u.IsDead) continue;
                string alvo = w.atk.TargetUnit != null ? w.atk.TargetUnit.unitName : "alvo";
                _hud.LogAction($"<color=#6f6a5e>x</color> {w.u.unitName}: {alvo} não entrou no alcance neste round — ataque perdido", w.u);
                if (w.incr) w.u.GainStamina(Tuning.Get().staminaPowerStrike);
                if (w.aimed) w.u.GainStamina(Tuning.Get().staminaAim);
            }
            _waitingAttacks.Clear();

            // Passo bônus da IA (SP) / QUALQUER unidade (MP): valida e executa o destino
            // pré-planejado contra posições atuais. Em MP nunca pula por "u == _playerUnit"
            // — essa comparação é local a cada máquina (mesmo motivo do DoBonusStep acima).
            foreach (var u in _units)
            {
                bool skipAsLocalPlayer = !RuntimeMultiplayerSession.IsMultiplayer && u == _playerUnit;
                if (u.IsDead || !u.hasPlannedBonus || skipAsLocalPlayer) continue;
                int fp = u.stats.Footprint;
                var blockers = new List<Unit>();
                foreach (var other in _units)
                    if (other != u && !other.IsDead) blockers.Add(other);
                var reachable = _grid.GetReachableAnchors(u.anchor, 1, fp, blockers);
                reachable.RemoveAll(a => a == u.anchor);
                if (reachable.Contains(u.plannedBonusAnchor))
                    yield return u.MoveToDestination(u.plannedBonusAnchor);
                else
                    _hud.LogAction($"<color=#6f6a5e>~</color> {u.unitName}: passo extra bloqueado", u);
                u.hasPlannedBonus = false;
            }

            CombatTimeline.RoundEnd();   // log de tempos do round (2026-12-19)
            _camCtrl?.EndActionCam();
            SlowMotion.Reset();   // o round seguinte começa sempre na velocidade normal, mesmo se uma rotina morreu no meio

            // ---- Win condition (SP / MP-TDM / MP-FFA) ----
            if (RuntimeMultiplayerSession.IsMultiplayer)
            {
                if (MpBattleDecided()) yield break;
            }
            else
            {
                if (ArmyScenario.Running)
                {
                    int left = ArmyScenario.AliveArmies(_units, out int survivor);
                    if (left <= 1) { GameOver(left == 0 ? "Empate! Todos eliminados." : $"Vitória! {ArmyScenario.ArmyName(survivor)} venceram a batalha."); yield break; }
                }
                else if (!AnyAlive(Team.Player)) { GameOver("Derrota! Inimigos venceram."); yield break; }
                // Sandbox: não há inimigos, então "sem inimigos vivos" não é vitória — segue para o próximo round.
                else if (!AnyAlive(Team.Enemy) && !SandboxRules) { GameOver("Vitória! Todos os inimigos eliminados."); yield break; }
            }

            if (RuntimeMultiplayerSession.IsMultiplayer)
            {
                // BARREIRA DE SINCRONIZAÇÃO — antes, ActionRoutine() chamava StartRound() do
                // PRÓXIMO round aqui mesmo, ANTES de ActionRoutineMp sequer calcular/reportar
                // o hash do round ATUAL. Cada cliente avançava pro planejamento seguinte assim
                // que terminava sua própria execução local, SEM esperar os demais — se um lado
                // processasse mais rápido (ex.: sem passo bônus) e o jogador confirmasse
                // rapidamente o plano seguinte, a submissão chegava ao host antes do outro
                // jogador sequer ter entrado naquele round (exatamente o "host confirma e o
                // jogo ignora que ainda tem gente planejando" relatado). Em MP, quem decide
                // quando avançar é ActionRoutineMp -> LockstepBattleSync, DEPOIS que TODOS os
                // clientes reportarem hash (ver LockstepBattleSync.ReportHashServerRpc).
                yield break;
            }

            yield return new WaitForSeconds(Tuning.Get().roundEndPause);
            yield return StartRound();
        }

        /// <summary>Em rede: a luta acabou com quem está vivo agora? Mostra o fim (ou a camada vencida) e devolve true.</summary>
        private bool MpBattleDecided()
        {
            if (SandboxMatch.Active)
            {
                if (!SandboxMatch.Decide(this, _units, out bool cleared, out string over)) return false;
                if (cleared) LayerCleared(); else GameOver(over);
                return true;
            }
            if (GameModes.IsCoop)
            {
                int alive = CountAliveTeams(out int survivingTeam);
                if (alive == 0) { AwardCoop(cleared: false); GameOver($"Derrota! Ninguém saiu vivo do node {Layer}."); return true; }
                if (alive > 1) return false;
                if (survivingTeam == BeastAI.TeamId) { AwardCoop(cleared: false); GameOver($"Derrota! As feras venceram no node {Layer}."); }
                else LayerCleared();
                return true;
            }
            if (GameModes.IsTeamBased) // PvP Times
            {
                int alive = CountAliveTeams(out int survivingTeam);
                if (alive == 0) GameOver("Empate! Todos eliminados.");
                else if (alive == 1) GameOver($"Time {survivingTeam} venceu!");
                return alive <= 1;
            }
            int owners = CountAliveOwners(out ulong survivingOwner); // FFA
            if (owners == 0) GameOver("Empate! Todos eliminados.");
            else if (owners == 1) GameOver($"Vitória! {GetPlayerName(survivingOwner)} venceu!");
            return owners <= 1;
        }

        // -------------------- COOP: DESCIDA --------------------

        /// <summary>Camada vencida: registra a marca de profundidade e pede a decisão ao anfitrião.</summary>
        private void LayerCleared()
        {
            _phase = RoundPhase.Resolving;
            _awaitingDescent = true;
            Music(MusicState.FimDeBatalha);
            _spellField.ClearTimed();   // a luta acabou no meio da rodada: lava/lama/vapor não ficam pintadas no chão
            LockstepBattleSync.Instance?.OnBattleFlowReset();   // 2026-12-06: nenhuma busca da IA atravessa a troca de camada
            _hud.SetTimerVisible(false);
            _hud.SetConfirmVisible(false);
            AudioManager.I?.Play(AudioManager.I.sfxVictory);
            CelebrateSurvivors();

            if (Layer > PlayerPrefs.GetInt(DeepestLayerKey, 0))
            {
                PlayerPrefs.SetInt(DeepestLayerKey, Layer);
                PlayerPrefs.Save();
            }
            _hud.SetPhase($"Node {Layer} vencido");
            AwardCoop(cleared: true);
            _hud.Log($"<color=#227446>✦ Node {Layer} vencido.</color> Avançar tem peso; recuar não tem nenhum.");

            // Loot (GDD-024 etapa B): o host gera drops + baú e manda para todos.
            if (RuntimeMultiplayerSession.IsHost && PlacementSync.Instance != null) PlacementSync.Instance.HostGenerateLoot(Layer);

            // 2026-12-27 (Marcus): o pós-batalha é em tempo real. O grupo anda livre pelo mapa (duas ações cada, todos juntos);
            // o baú fica no mapa, e o inventário e a votação de descer ficam na barra (RoundManager.Explore, PlacementSync.Explore).
            if (RuntimeMultiplayerSession.IsHost && PlacementSync.Instance != null) PlacementSync.Instance.HostBeginExplore(Layer);
            EnterExplore();

            // 2026-11-30 (Marcus): sem cartas. Baú (votação) → mapa → Descer.
            if (LocalPlayerUnit() != null && PlacementSync.Instance != null) { ShowLootMenu(); return; }
            ShowDescentChoice();
        }

        // ── Progressão (GDD-024): XP e dinheiro vão para o personagem do perfil desta máquina ──
        public const int XpPerBeast = 5, XpPerLayer = 15, GoldPerBeast = 3;

        /// <summary>Recompensa da camada: cada fera abatida dá XP e dinheiro × camada; vencer dá XP × camada.
        /// Linear na camada, como o custo do nível (PlayerProfile.XpToNext).</summary>
        public static (int xp, int gold) CoopReward(int layer, int beastsKilled, bool cleared)
        {
            int l = Mathf.Max(1, layer);
            return (beastsKilled * XpPerBeast * l + (cleared ? XpPerLayer * l : 0), beastsKilled * GoldPerBeast * l);
        }

        private int _awardedLayer = -1;
        private void AwardCoop(bool cleared)
        {
            if (!GameModes.IsCoop || _awardedLayer == Layer || SandboxMatch.Active) return;   // uma vez por camada, mesmo se a ressincronia trocar o fim dela
            _awardedLayer = Layer;
            int killed = 0;
            foreach (var u in _units) if (BeastAI.Controls(u) && u.IsDead) killed++;
            var (xp, gold) = CoopReward(Layer, killed, cleared);
            // Pote do grupo (2026-11-30, Marcus): moedas de todas as feras divididas igual entre os jogadores.
            int players = 0; foreach (var u in _units) if (!BeastAI.Controls(u)) players++;
            gold = Mathf.CeilToInt(gold / (float)Mathf.Max(1, players));
            var p = PlayerProfile.Selected;
            if (p == null || (xp <= 0 && gold <= 0)) return;
            int ups = PlayerProfile.AddXp(p, xp);
            PlayerProfile.AddGold(gold);
            PlayerProfile.Save();
            _hud.Log($"<color=#8f5a0c>★</color> {p.presetName}: +{xp} XP, +{gold} moedas ({killed} fera{(killed == 1 ? "" : "s")})" +
                     (ups > 0 ? $" — <b>subiu para o nível {p.level}!</b> +{ups * PlayerProfile.PointsPerLevel} pontos para distribuir no perfil" : ""));
        }

        /// <summary>Vitória na descida (2026-12-01): o equipamento e a mochila do meu personagem voltam para o perfil.</summary>
        private void KeepLoadout()
        {
            var u = LocalPlayerUnit(); var p = PlayerProfile.Selected;
            if (u == null || p == null || u.IsDead) return;
            p.weaponId = u.weaponId; p.offhandId = u.offhandId; p.headId = u.headId; p.torsoId = u.torsoId; p.legsId = u.legsId;
            p.backpack = new System.Collections.Generic.List<string>(u.backpack);
            PlayerProfile.Save();
            _hud.Log($"<color=#8f5a0c>★</color> {p.presetName} guardou o equipamento e a mochila ({u.backpack.Count}/{Unit.BackpackSize}).");
        }

        /// <summary>Uma carta foi aplicada (aqui ou em outra máquina): avisa no histórico e atualiza a ficha.</summary>
        public void OnCardApplied(Unit u, string what)
        {
            _hud.LogAction($"<color=#8f5a0c>★</color> {u.unitName} pegou <b>{what}</b>", u);
            _hud.RefreshUnitInfo();
        }

        // ── Itens do grupo (GDD-024 etapa B): pegar (troca com o que usava), vender, deixar ──
        private enum LootView { Closed, List, Item, Mine }
        private LootView _lootView = LootView.Closed;
        private int _lootIndex;

        private Unit LocalPlayerUnit()
        {
            foreach (var u in _units) if (!BeastAI.Controls(u) && IsLocalUnit(u)) return u;
            return null;
        }

        /// <summary>Baú mudou (aqui ou em outra máquina): registra e redesenha o menu aberto.</summary>
        public void OnLootChanged(Unit who, string what)
        {
            if (who != null) _hud.LogAction($"<color=#8f5a0c>⬢</color> {who.unitName} {what}", who);
            else _hud.Log($"<color=#8f5a0c>⬢</color> {what}");
            _hud.RefreshUnitInfo();
            var ps = PlacementSync.Instance;
            if (_invVisible) ShowInventory();
        }

        private void ShowLootMenu()
        {
            if (_exploring) { RefreshExplore(); return; }   // pós-batalha: o inventário abre pela barra (I) ou no baú do mapa
            ShowLootMenu(LootView.List);
        }

        // ── Inventário (2026-11-30): mochila + baú do grupo + descida por votação, num painel só ──
        private int _invTab;      // 0 = mochila, 1 = baú do grupo
        private int _invSel = -1;
        private int _invEqSel = -1;   // item EQUIPADO selecionado (clique na coluna Equipado)
        private bool _invVisible;

        private void ShowLootMenu(LootView view) => ShowInventory();

        public void OnDescentVotesChanged() { if (_invVisible) ShowInventory(); RefreshExplore(); }

        private static BattleHUD.InvItem InvItemOf(ItemDef it) => it == null ? null : new BattleHUD.InvItem
        {
            Name = it.displayName, Rarity = RarityLabel(it.rarity), RarityColor = RarityColor(it.rarity),
            Slot = Equipment.SlotName(it.slot, it.isShield),
        };
        /// <summary>Qualquer prêmio do baú (equipamento, arma com raridade, atributo, consumível).</summary>
        private static BattleHUD.InvItem InvItemOfId(string id)
        {
            if (string.IsNullOrEmpty(id) || (!Loot.IsBagItem(id) && !Loot.AppliesOnWin(id))) return null;
            var r = (Rarity)Loot.RarityIndex(id);
            return new BattleHUD.InvItem { Icon = LootIcon(id), Name = Loot.NameOf(id), Rarity = RarityLabel(r), Slot = Loot.KindLabel(id), RarityColor = RarityColor(r) };
        }

        /// <summary>Texto de detalhe com a comparação ao que a unidade usa (cores claras para o painel escuro).</summary>
        private static string DetailsOf(Unit mine, string id)
        {
            var it = ItemCatalog.Get(id);
            if (it != null) return Loot.Details(it, ItemCatalog.Get(Loot.Current(mine, it.slot))).Replace("#227446", "#7fc97a").Replace("#a82c2c", "#e89a7a");
            var w = Loot.BagWeapon(id);
            if (w != null) return WeaponDetails(w, WeaponCatalog.Get(mine.weaponId));
            return Loot.EffectText(id);
        }

        /// <summary>Descrição do item que está equipado (clique na coluna Equipado).</summary>
        private static string EquippedDetails(string id)
        {
            var it = ItemCatalog.Get(id);
            if (it != null) return it.Summary();
            var w = WeaponCatalog.Get(id);
            if (w != null) return WeaponLine(w);
            return Loot.EffectText(id);
        }

        private static string WeaponLine(WeaponDef x)
            => $"{(x.damage > 0 ? $"Dano {x.damage} · " : "")}{(x.range > 0 ? $"alcance {x.range} · " : "")}{x.attackTicks} {(x.attackTicks == 1 ? "ação" : "ações")} · {(Equipment.IsTwoHanded(x) ? "2 mãos" : "1 mão")} · forma {AttackShape.Describe(x)}";

        private static string WeaponDetails(WeaponDef w, WeaponDef cur)
        {
            string Line(WeaponDef x) => WeaponLine(x);
            string s = Line(w);
            if (cur == null) return s + "\n<size=12>Você está desarmado.</size>";
            if (cur.id == w.id) return s + "\n<size=12>Igual ao que você já usa.</size>";
            s += $"\n<size=12>No lugar de {cur.displayName}: {Line(cur)}</size>";
            if (Equipment.IsTwoHanded(w)) s += "\n<color=#e89a7a>Ocupa as duas mãos: o que estiver na esquerda vai para a mochila.</color>";
            return s;
        }

        private static string RarityLabel(Rarity r) => r == Rarity.Epic ? "Épico" : r == Rarity.Rare ? "Raro" : "Comum";
        private static Color RarityColor(Rarity r) => r == Rarity.Epic ? new Color32(0xc3, 0x8b, 0xf0, 255)
                                                    : r == Rarity.Rare ? new Color32(0x5a, 0xa9, 0xe6, 255) : new Color32(0x8d, 0x86, 0x76, 255);

        private void ShowInventory()
        {
            var ps = PlacementSync.Instance;
            var mine = LocalPlayerUnit();
            if (ps == null || mine == null || !_awaitingDescent) { _invVisible = false; _hud.HideInventory(); return; }
            _invVisible = true; _lootView = LootView.List;
            _hud.HideReactionMenu();
            uint id = UnitRegistry.GetId(mine);
            if (_exploring && _invTab == 1) { ShowChest(ps, mine, id); RefreshExplore(); return; }
            if (_exploring) _invTab = 0;
            var v = new BattleHUD.InventoryView
            {
                Title = "Inventário",
                Sub = $"{mine.unitName} · <color=#f2b544>{PlayerProfile.Gold} moedas</color> · itens valem só nesta expedição",
            };
            var eqSlots = new[] { ItemSlot.Head, ItemSlot.Torso, ItemSlot.Legs, ItemSlot.RightHand, ItemSlot.LeftHand };
            foreach (var slot in eqSlots)
            {
                string cid = Loot.Current(mine, slot);
                string label = Equipment.SlotName(slot) + (slot == ItemSlot.RightHand && Equipment.IsTwoHanded(cid) ? " (2 mãos)" : "");
                v.Equipped.Add((label, InvItemOfId(cid)));
            }
            if (_invEqSel >= eqSlots.Length || (_invEqSel >= 0 && string.IsNullOrEmpty(Loot.Current(mine, eqSlots[_invEqSel])))) _invEqSel = -1;

            var list = _invTab == 0 ? mine.backpack : ps.Stash;
            if (_invSel >= list.Count) _invSel = -1;
            v.GridTitle = $"Mochila ({mine.backpack.Count}/{Unit.BackpackSize})";
            // Na exploração o baú é o do mapa, com tela própria: aqui fica só o que é seu.
            if (!_exploring) v.Tabs.Add(new BattleHUD.InvButton { Label = $"Mochila ({mine.backpack.Count}/{Unit.BackpackSize})", On = _invTab == 0, Act = () => { _invTab = 0; _invSel = -1; _invEqSel = -1; ShowInventory(); } });
            if (!_exploring) v.Tabs.Add(new BattleHUD.InvButton { Label = $"Baú do grupo ({ps.Stash.Count})", On = _invTab == 1, Act = () => { _invTab = 1; _invSel = -1; _invEqSel = -1; ShowInventory(); } });
            v.GridSub = _invTab == 0 ? "Escolha um item para comparar, equipar, vender ou dar."
                                     : "As recompensas do node e o que alguém largou. Qualquer um pode pegar.";
            v.GridSize = _invTab == 0 ? Unit.BackpackSize : Mathf.Max(4, ps.Stash.Count);
            foreach (var itemId in list) v.Grid.Add(InvItemOfId(itemId) ?? new BattleHUD.InvItem { Name = itemId, RarityColor = Color.gray });
            v.Selected = _invSel;
            v.Select = i => { _invSel = i; _invEqSel = -1; ShowInventory(); };
            // Clique na coluna Equipado (2026-12-05, Marcus): mostra o que o item em uso faz.
            v.EquippedSelected = _invEqSel;
            v.SelectEquipped = i => { _invEqSel = i; _invSel = -1; ShowInventory(); };

            if (_invEqSel >= 0)
            {
                // Item já equipado: descreve o que ele faz (não há "no lugar de" — ele É o atual).
                string eqId = Loot.Current(mine, eqSlots[_invEqSel]);
                var rr = (Rarity)Loot.RarityIndex(eqId);
                v.DetailTitle = Loot.NameOf(eqId);
                v.DetailRarity = $"EQUIPADO · {RarityLabel(rr).ToUpperInvariant()} · {Loot.KindLabel(eqId)}";
                v.DetailColor = RarityColor(rr);
                v.DetailText = EquippedDetails(eqId);
                if (Loot.IsBagItem(eqId))
                {
                    int slotAt = (int)eqSlots[_invEqSel]; bool room = Loot.BagHasRoom(mine);
                    v.Actions.Add(new BattleHUD.InvButton { Label = room ? "Guardar na mochila" : "Mochila cheia", Enabled = room, On = true,
                        Act = () => { _invEqSel = -1; ps.InvServerRpc(id, (int)PlacementSync.InvAction.Unequip, slotAt, eqId, 0); } });
                }
            }
            else if (_invSel >= 0)
            {
                int idx = _invSel; string itemId = list[idx];
                var rr = (Rarity)Loot.RarityIndex(itemId);
                v.DetailTitle = Loot.NameOf(itemId);
                v.DetailRarity = $"{RarityLabel(rr).ToUpperInvariant()} · {Loot.KindLabel(itemId)}";
                v.DetailColor = RarityColor(rr);
                v.DetailText = DetailsOf(mine, itemId).Replace("<size=12>", "<size=15>");
                if (_invTab == 0)
                {
                    if (Loot.IsPotion(itemId))
                        v.Actions.Add(new BattleHUD.InvButton { Label = "Usar agora", On = true, Enabled = !mine.IsDead,
                            Act = () => { ps.InvServerRpc(id, (int)PlacementSync.InvAction.Use, idx, itemId, 0); _invSel = -1; } });
                    else
                    {
                        bool can = Loot.CanEquipId(mine, itemId, out string why);
                        v.Actions.Add(new BattleHUD.InvButton { Label = can ? "Equipar" : $"Não equipa: {why}", Enabled = can, On = can,
                            Act = () => { ps.InvServerRpc(id, (int)PlacementSync.InvAction.Equip, idx, itemId, 0); _invSel = -1; } });
                    }
                    v.Actions.Add(new BattleHUD.InvButton { Label = $"Vender +{Loot.SellPrice(itemId)}",
                        Act = () => { ps.InvServerRpc(id, (int)PlacementSync.InvAction.Sell, idx, itemId, 0); _invSel = -1; } });
                    if (!_exploring) v.Actions.Add(new BattleHUD.InvButton { Label = "Largar no baú",
                        Act = () => { ps.InvServerRpc(id, (int)PlacementSync.InvAction.Drop, idx, itemId, 0); _invSel = -1; } });
                    foreach (var ally in _units)
                    {
                        if (ally == mine || BeastAI.Controls(ally)) continue;
                        uint aid = UnitRegistry.GetId(ally);
                        v.Actions.Add(new BattleHUD.InvButton { Label = $"Dar a {ally.unitName}", Enabled = Loot.BagHasRoom(ally),
                            Act = () => { ps.InvServerRpc(id, (int)PlacementSync.InvAction.Give, idx, itemId, aid); _invSel = -1; } });
                    }
                }
                else
                {
                    v.Actions.Add(new BattleHUD.InvButton { Label = Loot.AppliesOnWin(itemId) ? "Usar em mim" : Loot.BagHasRoom(mine) ? "Pegar para a mochila" : "Mochila cheia",
                        Enabled = Loot.AppliesOnWin(itemId) ? !mine.IsDead : Loot.BagHasRoom(mine), On = true,
                        Act = () => { ps.InvServerRpc(id, (int)PlacementSync.InvAction.Take, idx, itemId, 0); _invSel = -1; } });
                }
            }

            // Descida por votação: cada um escolhe; quando todos escolheram, a maioria decide (a mesma da barra do pós-batalha).
            if (!_exploring) v.Status = FillDescentVote(ps, id, v.Descent);
            if (_exploring) { v.Close = CloseInventoryToMap; v.Side = true; }   // exploração: de lado, sem travar o mapa
            _hud.ShowInventory(v);
            RefreshExplore();   // o botão da barra vira "Fechar inventário"
        }

        /// <summary>O baú aberto no mapa: pegar e largar, com o que cada item muda em você.</summary>
        private void ShowChest(PlacementSync ps, Unit mine, uint id)
        {
            var v = new BattleHUD.ChestView { Sub = "Quem pegar primeiro leva", BagTitle = $"Sua mochila ({mine.backpack.Count}/{Unit.BackpackSize})", Close = CloseInventoryToMap };
            if (_invSel >= ps.Stash.Count) _invSel = -1;
            BattleHUD.ChestRow Row(string item, int at, bool bag)
            {
                int key = bag ? -10 - at : at;   // uma linha aberta por vez, de um lado ou do outro
                return new BattleHUD.ChestRow
                {
                    Item = InvItemOfId(item) ?? new BattleHUD.InvItem { Name = item, Icon = "act_bag", RarityColor = Color.gray },
                    Kind = $"{RarityLabel((Rarity)Loot.RarityIndex(item))} · {Loot.KindLabel(item)}", Details = DetailsOf(mine, item).Replace("<size=12>", "<size=15>"), Open = _invSel == key,
                    Pick = () => { _invSel = _invSel == key ? -1 : key; ShowInventory(); },
                };
            }
            for (int i = 0; i < ps.Stash.Count; i++)
            {
                int at = i; string item = ps.Stash[i]; bool use = Loot.AppliesOnWin(item), ok = use ? !mine.IsDead : Loot.BagHasRoom(mine); var row = Row(item, i, false);
                row.Move = new BattleHUD.InvButton { Label = use ? "Usar" : ok ? "Pegar" : "Cheia", Enabled = ok, On = true, Act = () => { _invSel = -1; ps.InvServerRpc(id, (int)PlacementSync.InvAction.Take, at, item, 0); } };
                v.Chest.Add(row);
            }
            for (int i = 0; i < mine.backpack.Count; i++)
            {
                int at = i; string item = mine.backpack[i]; var row = Row(item, i, true);
                row.Move = new BattleHUD.InvButton { Label = "Largar", Act = () => { _invSel = -1; ps.InvServerRpc(id, (int)PlacementSync.InvAction.Drop, at, item, 0); } };
                v.Bag.Add(row);
            }
            _hud.ShowChest(v);
        }

        /// <summary>Ícone de um prêmio: a parte do corpo, a arma, a poção ou o atributo.</summary>
        private static string LootIcon(string id)
        {
            if (Loot.IsPotion(id)) return "act_potion";
            if (Loot.AppliesOnWin(id)) { string k = id.Split(':')[1].ToLowerInvariant(); return Loot.IsAttr(id) ? k : k == "mana" ? "mana" : k == "stamina" ? "stamina" : "hp"; }
            var it = ItemCatalog.Get(id); if (it != null && it.isShield) return "shield";
            var s = Loot.SlotOf(id); return s == ItemSlot.Head ? "helm" : s == ItemSlot.Torso ? "chest" : s == ItemSlot.Legs ? "boots" : "act_attack";
        }

        private static string DescentName(PlacementSync.DescentChoice c) =>
            c == PlacementSync.DescentChoice.Descend ? "Avançar" : c == PlacementSync.DescentChoice.Rest ? "Acampar" : c == PlacementSync.DescentChoice.Retreat ? "Recuar" : "—";

        // ── Descanso (2026-11-14): cada um soma os pontos de nível na ficha, na unidade e no perfil ──
        private bool _restedThisLayer;

        /// <summary>Quem reconecta depois de o grupo acampar: o estado do anfitrião diz que já foi.</summary>
        public void AdoptRested() => _restedThisLayer = true;

        /// <summary>Todas as máquinas: o grupo descansou. Abre a ficha DESCANSO de quem joga aqui.</summary>
        public void OnRested(int layer)
        {
            _restedThisLayer = true;
            _lootView = LootView.Closed;
            _invVisible = false; _hud.HideInventory();
            _hud.Log($"<color=#227446>☾ Descanso.</color> Vida e Mana cheias, caídos de pé. Passaram {ExploreRules.RestHours} horas: agora é {DayNight.Label(DayNight.Hour)}.");
            _hud.RefreshUnitInfo();
            RefreshExplore();   // sem o botão Descansar e com quem estava caído de pé
            ShowRestMenu();
        }

        private static float StatOf(UnitStatBlock s, Attr a) => a switch
        {
            Attr.STR => s.STR, Attr.VIT => s.VIT, Attr.DEX => s.DEX, Attr.AGI => s.AGI, Attr.INT => s.INT, _ => s.WIS
        };

        private static void AddStat(UnitStatBlock s, Attr a)
        {
            switch (a)
            {
                case Attr.STR: s.STR++; break; case Attr.VIT: s.VIT++; break; case Attr.DEX: s.DEX++; break;
                case Attr.AGI: s.AGI++; break; case Attr.INT: s.INT++; break; default: s.WIS++; break;
            }
        }

        private void ShowRestMenu()
        {
            var mine = LocalPlayerUnit();
            var p = PlayerProfile.Selected;
            var ps = PlacementSync.Instance;
            if (mine == null || p == null || ps == null) { ShowDescentChoice(); return; }
            int free = PlayerProfile.BudgetFor(p) - PlayerProfile.Points(p);
            var opts = new List<(string, System.Action)>();
            if (free > 0)
                foreach (Attr a in System.Enum.GetValues(typeof(Attr)))
                {
                    var attr = a;
                    if (StatOf(p.stats, attr) >= CharacterConfig.AttrMax) continue;
                    opts.Add(($"+1 {attr}  <size=12>(agora {StatOf(p.stats, attr):0})</size>", () =>
                    {
                        AddStat(p.stats, attr);       // perfil: o ponto fica no personagem
                        PlayerProfile.Save();
                        ps.RestAttrServerRpc(UnitRegistry.GetId(mine), (int)attr);   // unidade: vale já na próxima camada
                        ShowRestMenu();
                    }));
                }
            opts.Add(("<b>Pronto</b>", () => ShowDescentChoice()));
            _hud.ShowChoiceTitled("DESCANSO",
                $"{p.presetName} · nível {PlayerProfile.Level(p)} · XP {p.xp}/{PlayerProfile.XpToNext(PlayerProfile.Level(p))}\n" +
                (free > 0 ? $"<color=#8f5a0c>{free} ponto{(free == 1 ? "" : "s")} para somar</color>" : "Sem pontos novos para somar."),
                opts.ToArray());
        }

        /// <summary>2026-11-30: a escolha de descer fica no rodapé do inventário (votação do grupo).</summary>
        private void ShowDescentChoice()
        {
            if (LocalPlayerUnit() != null && PlacementSync.Instance != null)
            {
                // Pós-batalha em tempo real: fecha a ficha DESCANSO e volta ao mapa; a votação está na barra.
                if (_exploring) { _hud.HideReactionMenu(); RefreshExplore(); return; }
                ShowInventory(); return;
            }
            _hud.ShowChoice($"Node {Layer} vencido. Aguardando o grupo decidir...");
        }

        /// <summary>Todas as máquinas: fecha as telas da camada vencida; o mapa novo entra e cada um escolhe a entrada (PlacementSync).</summary>
        public void EnterLayerPlacement(int layer)
        {
            EndExplore();   // o pós-batalha acaba: ninguém anda mais no mapa velho
            LockstepBattleSync.Instance?.OnBattleFlowReset();
            Layer = layer;
            _awaitingDescent = false; _choosingSpawn = true; _waitingHost = false;
            _lootView = LootView.Closed;
            _invVisible = false; _hud.HideInventory();
            _hud.HideReactionMenu();
            _hud.SetPhase($"Node {layer}: escolha onde nascer");
        }

        /// <summary>Quem reconecta no meio da descida: em que camada o grupo está.</summary>
        public void SetLayer(int layer) => Layer = layer;

        /// <summary>Todas as máquinas: a próxima camada começa (unidades já preparadas e feras criadas).</summary>
        public void BeginNextLayer(int layer)
        {
            EndExplore();
            LockstepBattleSync.Instance?.OnBattleFlowReset();
            DraftStream.Reset();
            Layer = layer;
            _awaitingDescent = false; _choosingSpawn = false;
            _spellField.ClearTimed();   // garantia: camada nova começa sem zona da anterior
            _lootView = LootView.Closed;
            _restedThisLayer = false;
            _invVisible = false; _hud.HideInventory();
            _hud.HideReactionMenu();
            _hud.Log($"<color=#a4541a>▶ Node {Layer}</color> — o Inferno está mais perto. {DayNight.Label(DayNight.Hour)}.");
            StartCoroutine(StartRound());
        }

        /// <summary>Todas as máquinas: o grupo recuou; a descida termina em vitória.</summary>
        public void EndDescent(int layersCleared)
        {
            EndExplore();
            _awaitingDescent = false;
            KeepLoadout();
            _invVisible = false; _hud.HideInventory();
            _hud.HideReactionMenu();
            GameOver($"Vitória! O grupo recuou depois de vencer {layersCleared} node{(layersCleared > 1 ? "s" : "")}.");
        }

        // -------------------- JANELA DE INCREMENTO ENTRE TICKS --------------------
        private int _windowSeq;                 // janelas que ESTA máquina já abriu
        private int _windowClosedSeq;           // maior janela que o host já fechou
        private readonly List<(int seq, uint unit, int kind)> _pendingIncrements = new List<(int, uint, int)>();

        /// <summary>Há alguma unidade de jogador com a próxima ação elegível? (estado igual em toda máquina)</summary>
        private bool AnyIncrementEligible()
        {
            foreach (var u in _units)
            {
                if (u.IsDead || BeastAI.Controls(u)) continue;
                if (u.CanIncrementNext(0) || u.CanIncrementNext(1)) return true;
            }
            return false;
        }

        public void BufferIncrement(int seq, uint unitId, int kind) => _pendingIncrements.Add((seq, unitId, kind));

        public void OnIncrementWindowClosed(int seq) { if (seq > _windowClosedSeq) _windowClosedSeq = seq; }

        private bool IsLocalUnit(Unit u)
        {
            if (!RuntimeMultiplayerSession.IsMultiplayer) return u == _playerUnit;
            ulong localId = Unity.Netcode.NetworkManager.Singleton != null
                ? Unity.Netcode.NetworkManager.Singleton.LocalClientId : RuntimeMultiplayerSession.LocalClientId;
            return u.ownerId == localId;
        }

        /// <summary>
        /// Entre dois ticks, o dono pode incrementar a PRÓXIMA ação (1 = golpe poderoso, 2 = mirar).
        /// O host fecha a janela para todos; os incrementos chegam em buffer e só são aplicados, na
        /// mesma ordem, quando a janela fecha — assim nenhuma máquina muda a fila no meio de um tick.
        /// </summary>
        private IEnumerator IncrementWindow()
        {
            var sync = LockstepBattleSync.Instance;
            if (sync == null || !AnyIncrementEligible()) yield break;

            int seq = ++_windowSeq;
            float seconds = Mathf.Max(0.5f, Tuning.Get().reactionChoiceTime);   // mesmo tempo da reação (2026-11-13)
            if (Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsServer)
            {
                var eligible = new List<uint>();
                foreach (var u in _units)
                    if (!u.IsDead && !BeastAI.Controls(u) && (u.CanIncrementNext(0) || u.CanIncrementNext(1))) eligible.Add(UnitRegistry.GetId(u));
                sync.HostOpenIncrementWindow(seq, seconds, eligible);
            }

            // Quem tem unidade elegível vê o aviso.
            Unit mine = null;
            foreach (var u in _units) if (!u.IsDead && IsLocalUnit(u) && (u.CanIncrementNext(0) || u.CanIncrementNext(1))) { mine = u; break; }
            float shown = 0f;
            // Janela no estilo da reação (2026-11-13): mostra quanto o golpe dá agora e com cada
            // incremento; um clique escolhe e fecha. Antes era clicar no bloco e apertar 1/2.
            bool picked = false;
            void Submit(params int[] kinds)
            {
                if (picked) return; picked = true;
                foreach (var k in kinds)
                    if (mine.CanIncrementNext(k))
                    {
                        sync.SubmitIncrementServerRpc(UnitRegistry.GetId(mine), k);
                        _hud.LogAction($"◆ {mine.unitName}: {(k == 0 ? "golpe poderoso" : "mira")} pedido", mine);
                    }
                _hud.HideReactionMenu();
                sync.IncrementDoneServerRpc(UnitRegistry.GetId(mine));
            }
            if (mine != null)
            {
                var q = mine.queue[0];
                var T = Tuning.Get();
                int aimBonus = Mathf.RoundToInt(mine.stats.DEX * T.aimDexMultiplier);
                int Dmg(bool power, bool aim) => AttackResolver.PowerDamage(mine, power, aim ? aimBonus : 0);
                int now = Dmg(q.IsBonus, q.IsAimed);
                string tgt = q.Attack.TargetUnit != null ? $" em {q.Attack.TargetUnit.unitName}" : "";
                var opts = new List<(string, System.Action)>();
                bool canP = mine.CanIncrementNext(0), canA = mine.CanIncrementNext(1);
                string Cost(int st, bool tick) => $"<size=12><color=#6b4a1e>{st} Stamina{(tick ? " · +1 ação" : "")}</color></size>";
                if (canP) opts.Add(($"<b>Golpe poderoso</b>   ~{now} → <b>~{Dmg(true, q.IsAimed)}</b> de dano\n{Cost(Unit.IncrementCost(0), true)}", () => Submit(0)));
                if (canA) opts.Add(($"<b>Mirar</b>   ~{now} → <b>~{Dmg(q.IsBonus, true)}</b> de dano (+{aimBonus} da DEX)\n{Cost(Unit.IncrementCost(1), false)}", () => Submit(1)));
                if (canP && canA && mine.currentStamina >= Unit.IncrementCost(0) + Unit.IncrementCost(1))
                    opts.Add(($"<b>Os dois</b>   ~{now} → <b>~{Dmg(true, true)}</b> de dano\n{Cost(Unit.IncrementCost(0) + Unit.IncrementCost(1), true)}", () => Submit(0, 1)));
                opts.Add(("Não incrementar", () => Submit()));
                _hud.ShowChoiceTitled("INCREMENTAR", $"{mine.unitName} vai atacar{tgt}: ~{now} de dano.\n<size=12><color=#5f6072>Stamina {mine.currentStamina}</color></size>", opts.ToArray());
            }

            float guard = seconds + 6f;     // trava de segurança caso o fechamento nunca chegue
            while (_windowClosedSeq < seq && guard > 0f)
            {
                guard -= Time.deltaTime; shown += Time.deltaTime;
                if (mine != null && !picked) _hud.UpdateBonusTimer(Mathf.Max(0f, seconds - shown));
                yield return null;
            }
            if (mine != null && !picked) _hud.HideReactionMenu();
            _hud.UpdateBonusTimer(0f);

            // Aplica, na ordem de chegada (igual em todas as máquinas), o que valeu para esta janela.
            for (int i = 0; i < _pendingIncrements.Count; i++)
            {
                var p = _pendingIncrements[i];
                if (p.seq != seq) continue;
                var u = UnitRegistry.Get(p.unit);
                if (u != null && u.TryIncrementNext(p.kind))
                    _hud.LogAction($"◆ {u.unitName}: {(p.kind == 0 ? "golpe poderoso" : "mira")}", u);
            }
            _pendingIncrements.RemoveAll(p => p.seq <= seq);
            LogTimeline();
        }

        // ---------------- Iniciativa em cascata (2026-12-05) ----------------
        /// <summary>Só para testes: fixa a rolagem de iniciativa de cada unidade (maior age primeiro).</summary>
        public System.Func<Unit, int> InitiativeOverride;   // de instância (2026-12-06): não vaza entre partidas/testes
        private bool _cascadeRound;
        // Leitura para a barra de ações (HUD): cascata em andamento, tick em que começou e quantas ações cada unidade já cumpriu.
        public static bool CascadeInProgress { get; private set; }
        public static int CascadeStartTick { get; private set; }
        private static Dictionary<Unit, int> _cascadeOwnRef;
        public static int OwnTicksOf(Unit u) => _cascadeOwnRef != null && _cascadeOwnRef.TryGetValue(u, out var n) ? n : 0;
        private List<Unit> _initOrder = new List<Unit>();
        private readonly Dictionary<Unit, int> _ownTicks = new Dictionary<Unit, int>();
        private readonly HashSet<Unit> _released = new HashSet<Unit>();

        private IEnumerator RollRoundInitiative()
        {
            _cascadeRound = true; _ownTicks.Clear(); _released.Clear(); _initOrder.Clear();
            CascadeInProgress = true; CascadeStartTick = _globalTick; _cascadeOwnRef = _ownTicks;
            var live = _units.FindAll(u => u != null && !u.IsDead);
            live.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));   // mesma ordem de rolagem em toda máquina
            var totals = new Dictionary<Unit, int>();
            foreach (var u in live) { int r = RollInitiative(u, quiet: true).total; totals[u] = InitiativeOverride != null ? InitiativeOverride(u) : r; }
            live.Sort((a, b) =>
            {
                int c = totals[b].CompareTo(totals[a]);
                return c != 0 ? c : UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b));
            });
            _initOrder = live;
            for (int i = 0; i < live.Count; i++)
            {
                live[i].initiativeRoll = totals[live[i]]; live[i].initiativeRank = i; live[i].initiativeWaiting = i > 0;
            }
            if (ArmyScenario.Running)
            {
                // Multidão: ninguém espera a vez nem ganha zoom na rolagem; a ordem ainda decide quem golpeia primeiro no tick.
                foreach (var u in live) { _released.Add(u); u.initiativeWaiting = false; u.initiativeRevealed = true; }
                yield break;
            }
            var sb = new System.Text.StringBuilder("Iniciativa:");
            for (int i = 0; i < live.Count; i++) sb.Append($" {i + 1}º {live[i].unitName} ({totals[live[i]]})");
            _hud.LogAction($"<color=#2456a8>◎</color> {sb}", null);
            if (live.Count > 1) { Music(MusicState.Iniciativa); yield return InitiativeReveal(live, totals); }
            else foreach (var u in live) u.initiativeRevealed = true;
        }

        /// <summary>
        /// Rolagem de iniciativa na tela (2026-12-05): zoom out mostrando todos com os números girando (3 a 6 s);
        /// depois um zoom em cada unidade, na ordem, 0,7 s, onde o número para e mostra a posição.
        /// 2026-12-25 (Marcus): isso levava 10 s com 4 pessoas, em todo round. Fica só no 1º round da batalha ou da camada; nos outros a câmera
        /// mostra todos e os números param um atrás do outro (<see cref="InitiativeTimes"/>).
        /// </summary>
        private IEnumerator InitiativeReveal(List<Unit> order, Dictionary<Unit, int> totals)
        {
            foreach (var u in order) u.initiativeRevealed = false;
            bool intro = _introLayer.HasValue ? _introLayer.Value != Layer : _round <= 1;   // quem reconecta no meio não repete a apresentação
            _introLayer = Layer; _camActor = null;   // a câmera sai de quem agiu por último
            var time = InitiativeTimes(order.Count, intro);
            var T = Tuning.Get();
            bool cam = _camCtrl != null && _camCtrl.Mode != CameraMode.Manual;
            bool dyn = cam && T.actionCamEnabled;
            int gen = _camCtrl != null ? _camCtrl.FocusGen : 0;
            Vector3 previous = Vector3.zero;
            if (cam)
            {
                var all = new List<Vector3>();
                foreach (var u in order) all.Add(u.transform.position);
                var c = Vector3.zero; foreach (var v in all) c += v; c /= all.Count;
                float overviewSize = Mathf.Max(CalcZoomForPositions(all.ToArray(), 4f), T.tickFrameMinSize);
                if (dyn)
                {
                    // 2026-12-20 (Marcus): a rolagem de iniciativa usa a mesma câmera dinâmica das ações
                    // (enquadramento suave com giro leve, esperando chegar antes de revelar cada número).
                    float side = _camYawFlip; _camYawFlip = -_camYawFlip;
                    _camCtrl.ActionFocus(c, overviewSize, T.actionCamYaw * side);
                    gen = _camCtrl.FocusGen;
                }
                else _camCtrl.FocusOnArea(c, overviewSize);
                _lastFrameSize = -1f;   // o primeiro tick reenquadra de verdade
                previous = c;
            }
            AudioManager.I?.Play(AudioManager.I.sfxDice);
            _hud.SetPhase("Rolando iniciativa…");
            yield return new WaitForSeconds(time.spin);
            for (int i = 0; i < order.Count; i++)
            {
                var u = order[i];
                bool autoNow = intro && cam && _camCtrl != null && _camCtrl.Mode != CameraMode.Manual;
                if (dyn && autoNow)
                {
                    var pos = u.transform.position;
                    float unitSize = Mathf.Max(CalcZoomForPositions(new[] { pos }, 3.5f), T.tickFrameMinSize);
                    float side = Mathf.Sign((pos - previous).x == 0f ? 1f : (pos - previous).x);
                    if (side == 0f) side = 1f;
                    _camCtrl.ActionFollow(u.transform, null, unitSize, true, T.actionCamYaw * side);
                    gen = _camCtrl.FocusGen;
                    previous = pos;
                    // Espera a câmera chegar (em tempo real) antes de parar o número; o giro termina durante a revelação.
                    float waited = 0f;
                    while (!_camCtrl.ActionFramed && waited < T.actionCamMaxWait && _camCtrl.Mode != CameraMode.Manual)
                    { waited += Time.unscaledDeltaTime; yield return null; }
                }
                else if (intro && cam && _camCtrl != null && _camCtrl.Mode != CameraMode.Manual)
                {
                    var pos = u.transform.position;
                    _camCtrl.FocusOnArea(pos, Mathf.Max(CalcZoomForPositions(new[] { pos }, 3.5f), T.tickFrameMinSize));
                }
                u.initiativeRevealed = true; u.initiativeRevealTime = Time.time;
                _hud.SetPhase($"Iniciativa: {u.unitName} — {i + 1}º ({totals[u]})");
                var col = i == 0 ? new Color(1f, 0.82f, 0.30f) : i == 1 ? new Color(0.80f, 0.84f, 0.90f) : i == 2 ? new Color(0.80f, 0.55f, 0.32f) : new Color(0.62f, 0.62f, 0.62f);
                BattleFeedback.Status(u, $"{i + 1}º · {totals[u]}" + (i == 0 ? "  AGE PRIMEIRO" : ""), col);
                AudioManager.I?.Play(AudioManager.I.sfxDice);
                yield return new WaitForSeconds(time.step);
            }
            if (!intro) _hud.SetPhase($"Iniciativa: {order[0].unitName} age primeiro");
            if (time.hold > 0f) yield return new WaitForSeconds(time.hold);
            if (dyn) _camCtrl?.LevelActionCam(gen);   // volta o giro ao alinhado, mantendo o foco na última
        }

        /// <summary>Camada em que a apresentação completa da iniciativa já passou (null = nenhuma ainda).</summary>
        private int? _introLayer;

        /// <summary>Segundos da rolagem: números girando, intervalo entre uma parada e outra, e o tempo de ler o resultado. Na curta, cerca de 2 s com qualquer número de pessoas.</summary>
        public static (float spin, float step, float hold) InitiativeTimes(int count, bool intro) =>
            intro ? (Mathf.Clamp(1.5f + 0.35f * count, 1.5f, 5f), 1.3f, 0f) : (0.6f, Mathf.Min(0.25f, 1f / Mathf.Max(1, count)), 0.5f);

        private static bool IsFinished(Unit u, int segment, Dictionary<Unit, int> own) =>
            u == null || u.IsDead || u.queue.Count == 0 || (own.TryGetValue(u, out var n) && n >= segment);

        /// <summary>Libera o próximo da ordem: o 2º quando o 1º termina; os demais quando o anterior cumpriu 2 ações.</summary>
        private void UpdateCascadeRelease(int segment)
        {
            // Quem surgiu depois da rolagem (chamado/nascido no meio do round) rola ao aparecer e entra no FIM da fila (2026-12-06).
            if (_cascadeRound)
            {
                var late = _units.FindAll(x => x != null && !x.IsDead && !_initOrder.Contains(x));
                late.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
                foreach (var lu in late)
                {
                    int roll = InitiativeOverride != null ? InitiativeOverride(lu) : RollInitiative(lu, quiet: true).total;
                    lu.initiativeRoll = roll; lu.initiativeRank = _initOrder.Count; lu.initiativeWaiting = true; lu.initiativeRevealed = true;
                    _initOrder.Add(lu);
                    _hud.LogAction($"<color=#2456a8>◎</color> {lu.unitName} entra no fim da fila de iniciativa ({_initOrder.Count}º)", lu);
                }
            }
            for (int i = 0; i < _initOrder.Count; i++)
            {
                var u = _initOrder[i];
                if (_released.Contains(u)) continue;
                bool ok;
                if (i == 0) ok = true;
                else
                {
                    var pred = _initOrder[i - 1];
                    if (!_released.Contains(pred)) break;
                    ok = (_ownTicks.TryGetValue(pred, out var n) && n >= 2) || IsFinished(pred, segment, _ownTicks);   // todos entram após 2 ações do anterior (2026-12-05)
                }
                if (!ok) break;
                _released.Add(u); u.initiativeWaiting = false;
            }
        }

        /// <summary>Esta unidade avança a fila neste tick? (liberada e ainda dentro do seu round)</summary>
        private bool CascadeActive(Unit u, int segment)
        {
            if (!_cascadeRound || !_initOrder.Contains(u)) return true;
            return _released.Contains(u) && !(_ownTicks.TryGetValue(u, out var n) && n >= segment);
        }

        private bool CascadeAllDone(int segment)
        {
            foreach (var u in _units) if (!IsFinished(u, segment, _ownTicks)) return false;
            return true;
        }

        /// <summary>Avança o relógio global. A cada ticksPerRound: status, efeitos de tile e reações.</summary>
        private IEnumerator AdvanceGlobalTick()
        {
            _globalTick++;
            CurrentGlobalTick = _globalTick;
            VisualAudit.Snapshot($"tick {_globalTick}", _units, _grid);   // onde estão o modelo 3D, o chão, as flechas e as magias
            if (_cascadeRound) yield break;   // na cascata o fim de round roda uma vez, depois do último tick
            int per = Mathf.Max(1, Tuning.Get().ticksPerRound);
            if (_globalTick % per != 0) yield break;
            yield return RoundEndEffects();
        }

        /// <summary>Fim de round: Stamina/Mana, status, reações e efeitos de tile.</summary>
        private IEnumerator RoundEndEffects()
        {
            foreach (var u in _units)
                if (!u.IsDead)
                {
                    // Reações v2 (2026-11-29): Stamina e Mana voltam de uma vez no fim do round, mesmo total
                    // de antes (um ponto a cada N ticks, com o bônus de AGI/WIS no N).
                    // 2026-11-30 (Marcus): sem regeneração passiva — só Concentrar/Respirar (e o descanso entre camadas).
                    if (Tuning.Get().passiveRegen)
                    {
                        u.GainStamina(u.stats.StaminaPerRound);
                        if (u.stats.MaxMana > 0) u.GainMana(u.stats.ManaPerRound);
                    }
                    StatusEffectSystem.TickEndOfRound(u.statusEffects);
                    u.EndRoundBuffs();   // escudos, Esquiva perfeita, Visão arcana, Encharcado (2026-12-25)
                    u.ResetReactionsForRound();
                }
            if (_grid != null)
                foreach (var r in _grid.BurnTick()) _hud?.LogAction(GridManager.Describe(r, "O fogo"));
            foreach (var line in SpellResolver.EndRoundWalls(_units, _grid, _spellField)) _hud?.LogAction(line);
            if (_tileFx != null) yield return _tileFx.EndOfRoundTick(_units, null);
        }

        /// <summary>Enquadra um grupo de posições (respeita câmera Manual).</summary>
        private Vector3 _lastFrameCenter; private float _lastFrameSize = -1f;
        private IEnumerator FrameGroup(List<Vector3> positions, List<Unit> playing)
        {
            if (_camCtrl == null || _camCtrl.Mode == CameraMode.Manual) yield break;
            if (Tuning.Get().actionCamEnabled) yield break;   // a câmera de ação enquadra cada ação (sem vai-e-vem por tick)
            // 2026-12-07 (Marcus): segue quem está jogando agora (na cascata, começa só com o 1º da iniciativa), com
            // folga em volta e sempre com pelo menos duas unidades no quadro.
            var all = new List<Vector3>(positions);
            int shown = playing.Count;
            foreach (var u in _units)
                if (!u.IsDead && !playing.Contains(u) && positions.Contains(u.transform.position)) shown++;   // alvos
            if (shown < 2 && playing.Count > 0)
            {
                Unit near = null; float best = float.MaxValue;
                foreach (var u in _units)
                {
                    if (u.IsDead || u == playing[0]) continue;
                    float d = (u.transform.position - playing[0].transform.position).sqrMagnitude;
                    if (u.IsHostileTo(playing[0])) d *= 0.25f;   // prefere mostrar um inimigo
                    if (d < best) { best = d; near = u; }
                }
                if (near != null) all.Add(near.transform.position);
            }
            if (all.Count == 0) yield break;
            Vector3 c = Vector3.zero;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var p in all)
            {
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }
            c = new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f);
            float size = Mathf.Max(CalcZoomForPositions(all.ToArray(), 6f), Tuning.Get().tickFrameMinSize);
            // Item 2 (2026-11-16): se a câmera já cobre este alvo (mesmo centro+tamanho de um
            // tick anterior), pula o reframe e o WaitUntilSettled — evita "enquadra a cada tick"
            // que era um dos maiores custos de tempo do combate. Só enquadra quando muda.
            // 2026-12-04 (feedback #81: "a câmera dinâmica é horrível, vive se perdendo e dando muito zoom"): com o
            // grupo andando, o centro e o zoom mudavam a cada tick e a câmera corria atrás. Agora só reenquadra quando o
            // centro sai de uma faixa perto do meio da tela OU o zoom muda de verdade (histerese).
            if (_lastFrameSize > 0f
                && Mathf.Abs(c.x - _lastFrameCenter.x) < 0.25f * _lastFrameSize
                && Mathf.Abs(c.z - _lastFrameCenter.z) < 0.25f * _lastFrameSize
                && Mathf.Abs(size - _lastFrameSize) < 0.2f * _lastFrameSize)
                yield break;
            _lastFrameCenter = c; _lastFrameSize = size;
            _camCtrl.FocusOnArea(c, size);   // fluxo contínuo: a câmera desliza, a ação não espera ela parar
        }

        /// <summary>Chamado pelo LockstepBattleSync quando TODOS os clientes confirmaram o
        /// hash do round (ou o host decidiu resync) — só então o próximo round começa.</summary>
        /// <param name="afterRound">O round que fechou (0 = sem número).</param>
        public void ProceedToNextRoundMp(int afterRound = 0)
        {
            if (!RuntimeMultiplayerSession.IsMultiplayer) return;
            // Batalha encerrada ou camada vencida: quem decide o próximo passo é a descida.
            if (_phase == RoundPhase.GameOver || _awaitingDescent || _choosingSpawn) return;
            if (_waitingHost) return;   // entrou no meio: quem abre o planejamento é o estado do anfitrião
            if (afterRound > 0 && afterRound <= _advancedAfter) return;   // este round já deu lugar ao seguinte aqui
            // O anfitrião não espera quem só assiste, quem já caiu nem quem pediu a ressincronia: com o round ainda rodando aqui, o aviso fica para o fim dele.
            // Atrasado mais de um round (aba parada), os avisos chegam em rajada: cada um espera a vez dele, um por round terminado aqui.
            if (_acting || _starting) { _advances.Enqueue(afterRound); return; }
            _advancedAfter = Mathf.Max(_advancedAfter, afterRound); while (_advances.Count > 0 && _advances.Peek() <= _advancedAfter) _advances.Dequeue();   // repetidos
            _starting = true;
            StartCoroutine(NextRoundAfterPause());
        }

        /// <summary>Preparo do dash no lugar, antes de disparar (s).</summary>
        public const float DashWind = 0.2f;
        /// <summary>Tempo de voo do dash (s): relâmpago, mas ainda dá para ver o caminho num dash comprido.</summary>
        public static float DashFly(int cells) => cells <= 0 ? 0f : Mathf.Clamp(0.10f + 0.013f * cells, 0.14f, 0.55f);

        /// <summary>
        /// Dash "passo relâmpago" (2026-12-25, escolhas do Marcus): afunda e gira o pé, some num risco e reaparece em guarda; se bateu
        /// em alguém, trombada de ombro, tremor e uma pausa curtinha, e o inimigo sai deslizando. A regra já resolveu tudo: aqui só anda o corpo.
        /// </summary>
        private IEnumerator PlayDash(Unit su, Vector2Int from, Vector2Int landing, Unit hit)
        {
            int cells = Mathf.Max(Mathf.Abs(landing.x - from.x), Mathf.Abs(landing.y - from.y));
            su.DashTo(from);   // a regra já está no destino; a âncora volta à origem para a animação andar
            Vector3 dir = cells > 0 ? su.WorldOf(landing) - su.WorldOf(from) : hit != null ? hit.transform.position - su.transform.position : Vector3.zero;
            bool own = su.Model3D.HasDash;
            // Encostado no inimigo (0 casas): o corpo arma e bate no lugar. Sem clipe próprio (só o escudo na mão): corre no tempo antigo.
            float fly = !own ? Mathf.Clamp(0.25f + 0.08f * cells, 0.3f, 0.9f) + 0.15f : cells > 0 ? DashFly(cells) : hit != null ? 0.08f : 0f;
            DashFx.Light = _units.Count > 16;
            if (own)
            {
                if (cells == 0) su.FaceToward(dir);   // sem andada ninguém vira o corpo: depois da trombada ele voltava a dar as costas
                su.Model3D.PlayDash(dir, DashWind, fly, hit != null, su.WorldOf(landing));
                yield return new WaitForSeconds(DashWind);
                if (su.IsDead) { su.DashTo(landing); yield break; }
            }
            if (cells > 0)
            {
                if (!own) su.Model3D.SetRunGait(true);
                else if (!DashFx.Light) _camCtrl?.Kick(0.10f, fly + 0.25f);
                var walk = WalkClock.Make(su, from, landing);
                walk.HardStop = hit != null;   // não freia antes do contato
                yield return WalkClock.Run(new List<Walker> { walk }, fly);
            }
            else if (own && fly > 0f) yield return new WaitForSeconds(fly);
            foreach (var line in SpellResolver.TakePendingImpact()) _hud.LogAction(line, su);   // Impacto: dano no contato
            Coroutine slow = null;
            if (hit != null)
            {
                _camCtrl?.Shake(0.22f, DashFx.Light ? 0.12f : 0.30f);
                if (own && !DashFx.Light) { yield return HitStop(0.07f); slow = StartCoroutine(SlowTail(TackleSlowSeconds, TackleSlowScale)); }
            }
            yield return PlayPendingPushes(own ? su : null);
            if (slow != null) yield return slow;   // o tempo volta ao normal antes da próxima ação
        }

        /// <summary>Espera o gesto da magia física passar do auge; no estouro da Fúria e na batida do metal, tremor e uma pausa curtinha. Na batalha dos exércitos não segura nada.</summary>
        private IEnumerator PlayPrepBeat(Unit su, SpellEffect fx)
        {
            DashFx.Light = _units.Count > 16;
            if (DashFx.Light) yield break;   // a pausa do fim do tick vale para todas juntas
            UnitModel3D.TryPrep(fx, out var kind);
            float at = UnitModel3D.PrepContact(kind); bool hits = kind == PrepKind.Fury || kind == PrepKind.Stone || kind == PrepKind.Magic;
            yield return new WaitForSeconds(at);
            if (hits)
            {
                bool fury = kind == PrepKind.Fury;
                _camCtrl?.Shake(fury ? 0.40f : 0.18f, fury ? 0.32f : 0.18f);
                if (fury) _camCtrl?.Kick(0.08f, 0.45f);
                yield return HitStop(0.05f);
            }
            yield return new WaitForSeconds(UnitModel3D.PrepBeat(kind) - at);
        }

        /// <summary>Quanto a batalha espera depois de uma magia de fogo acertar, para o estouro ser lido.</summary>
        private const float FireBeat = 0.18f;
        /// <summary>Maré mental: do agarrão até a Mana chegar na mão de quem conjurou.</summary>
        private const float TideHome = 0.45f;

        /// <summary>Espera a magia de fogo chegar (o gesto já está tocando). No Teleguiado com cobertura, a câmera vai com ela.</summary>
        private IEnumerator WaitFire(Unit su, PlannedSpell sp, DashFx.Cast fire)
        {
            float limit = Time.time + 2.5f;
            if (fire.Head != null && !_together)
            {
                while (!fire.Flying && !fire.Landed && Time.time < limit) yield return null;   // o relógio é o da magia: ela já andou enquanto alguém escolhia
                if (SpellResolver.StopCell(su, sp, _grid).HasValue && ActionFx.FollowFire()) yield return WatchHomingSpell(su, sp.TargetUnit, fire);
            }
            while (!fire.Landed && Time.time < limit) yield return null;
        }

        /// <summary>
        /// Passo do vento: espera o corpo tocar o chão (com limite de tempo) e só aí vêm o tremor, a pausa curtinha e o aviso da Pressa. Os empurrões da
        /// Onda saem depois daqui. Na batalha dos exércitos não segura nada.
        /// </summary>
        private IEnumerator SkyLand(Unit su, PlannedSpell sp, DashFx.Cast fall)
        {
            if (!DashFx.Light)
            {
                float limit = Time.time + 1.5f; while (fall.Clock < DashFx.SkyDown && !su.IsDead && Time.time < limit) yield return null;
                _camCtrl?.Shake(0.42f, WindRule.WaveOf(sp.Def) > 0 ? 0.44f : 0.34f); yield return HitStop(0.06f);
            }
            if (WindRule.HasteOf(sp.Def) > 0 && su.hasteRounds > 0 && !su.IsDead) BattleFeedback.Status(su, $"Pressa +{su.hasteStep}", ElementInfo.Color(SpellElement.Air));
        }

        /// <summary>O peso do fogo: tremor, abertura da câmera e a pausa curtinha, maiores com o tamanho da magia. O Vapor só dá um toque.</summary>
        private IEnumerator FireHit(FireKind kind, float grow, bool surge = false)
        {
            float power = kind == FireKind.Burst ? 0.55f : kind == FireKind.Magma ? 0.38f : kind == FireKind.Boil ? 0.12f : kind == FireKind.Jet ? (surge ? 0.42f : 0.24f) : kind == FireKind.Mire ? 0.24f : kind == FireKind.Tide ? 0.16f : kind == FireKind.Sand ? 0.10f : kind == FireKind.Wall ? 0.46f : 0.30f;
            if (kind == FireKind.Cure || kind == FireKind.Step) yield break;   // cura não tem peso: só luz e som. O pouso do Passo do vento cuida do dele
            if (DashFx.Light) { if (kind == FireKind.Burst || kind == FireKind.Magma) _camCtrl?.Shake(0.22f, 0.12f); yield break; }
            _camCtrl?.Shake(Mathf.Min(0.60f, 0.30f + 0.12f * grow), power * grow);
            if (kind == FireKind.Burst || kind == FireKind.Snap || surge) _camCtrl?.Kick((kind == FireKind.Burst ? 0.10f : surge ? 0.07f : 0.05f) * grow, 0.45f);
            if (kind != FireKind.Boil) yield return HitStop(0.06f);
        }

        /// <summary>Câmera lenta da trombada (2026-12-26, Marcus: "Sim, mais longa"): segundos de relógio real e velocidade no começo.</summary>
        public const float TackleSlowSeconds = 0.5f, TackleSlowScale = 0.25f;

        /// <summary>O jogo anda devagar por <paramref name="seconds"/> s de relógio real e acelera de volta no fim.</summary>
        private IEnumerator SlowTail(float seconds, float scale)
        {
            if (seconds <= 0f || _together) yield break;
            var slow = SlowMotion.Begin(scale);
            for (float e = 0f; e < seconds; e += Time.unscaledDeltaTime)
            {
                float k = Mathf.Clamp01((e / seconds - 0.55f) / 0.45f);
                SlowMotion.Set(slow, Mathf.Lerp(scale, 1f, k * k));
                yield return null;
            }
            SlowMotion.End(slow);
        }

        /// <summary>Pausa curtinha no contato: o jogo quase para por <paramref name="seconds"/> s de relógio real.</summary>
        private IEnumerator HitStop(float seconds)
        {
            if (seconds <= 0f || _together) yield break;
            var slow = SlowMotion.Begin(0.05f);
            for (float e = 0f; e < seconds; e += Time.unscaledDeltaTime) yield return null;
            SlowMotion.End(slow);
        }

        /// <summary>
        /// Anima os empurrões pendentes (Dash e magias), todos com o mesmo deslize: o alvo sai do lugar e desliza
        /// a distância da magia (fraco 1, médio 2, forte 3 células). Se quem empurra estava encostado, ele entra
        /// ~3/4 de célula no alvo ao empurrar, como na colisão da fase de ação.
        /// </summary>
        /// <param name="tackler">Quem deu a trombada do dash: o clipe dele já entra no alvo, sem o avanço de sempre.</param>
        private IEnumerator PlayPendingPushes(Unit tackler = null)
        {
            var orders = SpellResolver.TakePendingPushes();
            var walkers = new List<Walker>();
            var lunges = new List<Coroutine>();
            float total = PushDuration; bool slams = false;
            foreach (var o in orders)
            {
                if (o.Unit == null || o.Unit.IsDead) continue;
                Walker w = null;
                if (o.From != o.To)
                {
                    o.Unit.DashTo(o.From);
                    w = WalkClock.Make(o.Unit, o.From, o.To, o.Path);
                    w.Pushed = true;
                    if (o.Path != null) { w.Dur = Mathf.Max(PushDuration, PushCell * o.Path.Count); w.HardStop = o.Hurt > 0; total = Mathf.Max(total, w.Dur); }   // cada um no próprio tempo: quem anda menos para antes, e os corpos se encontram na hora do choque
                    walkers.Add(w);
                }
                if (o.StruckHurt > 0) { slams = true; StartCoroutine(SlamOnContact(o, w)); }
                if (o.Lunge && o.Pusher != null && !o.Pusher.IsDead && o.Pusher != tackler)
                {
                    Vector3 dirWorld = o.Pusher.WorldOf(o.Pusher.anchor + o.Dir) - o.Pusher.WorldOf(o.Pusher.anchor);
                    lunges.Add(StartCoroutine(o.Pusher.ImpactLunge(dirWorld * 0.75f, PushDuration)));
                }
            }
            if (walkers.Count > 0) yield return WalkClock.Run(walkers, total);
            // Empurrão adiado: a andada que a unidade ainda tem na fila segue o deslocamento, como no empurrão imediato
            // (SpellResolver.Shove → ShiftQueuedMoves). Sem isso ela anda até o destino antigo, 1+ célula a mais.
            foreach (var o in orders)
                if (o.Unit != null && !o.Unit.IsDead) SpellResolver.ShiftQueuedMoves(o.Unit, o.From, _grid);
            // A batida é regra e vale depois de todos pararem (SpellResolver.Blow): quem morre dela morre na parede, não antes de voar.
            int worst = 0;
            foreach (var o in orders)
            {
                foreach (var line in SpellResolver.Land(o)) _hud.LogAction(line, o.Pusher);
                worst = Mathf.Max(worst, o.StruckHurt);
            }
            if (slams)
            {
                if (DashFx.Light) _camCtrl?.Shake(0.22f, 0.12f);
                else { _camCtrl?.Shake(0.22f, Mathf.Min(0.40f, 0.12f + 0.04f * worst)); yield return HitStop(0.05f); }
            }
            foreach (var c in lunges) yield return c;
        }

        /// <summary>A pancada desenhada, na hora em que este corpo para: poeira e folhas na frente do peito, e quem foi atingido balança junto. Só desenho.</summary>
        private IEnumerator SlamOnContact(SpellResolver.PushOrder o, Walker w)
        {
            while (w != null && !w.Ended && o.Unit != null && !o.Unit.IsDead) yield return null;
            var u = o.Unit; if (u == null) yield break;
            float s = u.Model3D != null ? u.Model3D.ModelScale : 1f; Vector3 body = u.WorldOf(o.To), step = u.WorldOf(o.To + o.Dir) - body; step.y = 0f;
            DashFx.Runner.Slam(body + step.normalized * (step.magnitude / Mathf.Max(1, ReachSearch.Chebyshev(Vector2Int.zero, o.Dir)) * u.stats.Footprint * 0.5f) + Vector3.up * s * 0.48f, step, s, o.StruckHurt, body.y);
            if (u.Model3D != null) u.Model3D.PlayHit();
            if (o.Struck != null && !o.Struck.IsDead && o.Struck.Model3D != null) o.Struck.Model3D.PlayHit();
        }

        private IEnumerator SlidePushed(Unit u, Vector2Int from, System.Action onDone)
        {
            if (u != null) { u.SetPushedVisual(true); yield return u.AnimateMoveFrom(from, 2f); }
            if (u != null) u.SetPushedVisual(false);
            onDone?.Invoke();
        }

        private IEnumerator NextRoundAfterPause()
        {
            yield return new WaitForSeconds(Tuning.Get().roundEndPause);
            yield return StartRound();
        }

        /// <summary>Resolve um slot de movimento: sem colisão = simultâneo; com colisão = iniciativa decide.
        /// Após cada movimento com IsBonus, executa o passo extra se válido.</summary>
        /// <summary>Texto de espera do plano: quem falta pelo nome do personagem (2026-12-05). Atualiza quando alguém envia.</summary>
        public void RefreshWaitingNames()
        {
            if (_hud == null) return;
            if (!_waitingLockstep)
            {
                // Planejando: mostra quem ainda não confirmou (só PvP/coop com mais de um jogador).
                if (_phase == RoundPhase.Planning && RuntimeMultiplayerSession.IsMultiplayer && LockstepBattleSync.Instance != null)
                {
                    var falta = LockstepBattleSync.Instance.MissingCharacterNames(true);
                    // 2026-12-06: "Inimigos pensando…" (IA do host depois do fechamento) também aqui, para quem não confirmou.
                    _hud.SetPlanProgress(_hud.AppendAiThinking(falta.Count > 0 ? "Faltam confirmar: " + string.Join(", ", falta) : ""));
                }
                else _hud.SetPlanProgress("");
                return;
            }
            _hud.SetPlanProgress("");
            if (_closedBeforeConfirm)
            {
                bool sent = LockstepBattleSync.Instance != null && LockstepBattleSync.Instance.IsLocalSubmitted;
                _hud.SetWaitingText(_hud.AppendAiThinking(sent
                    ? "O round já fechou — vale o plano enviado."
                    : "O round já fechou — sem plano confirmado a tempo."));
                return;
            }
            var missing = LockstepBattleSync.Instance != null ? LockstepBattleSync.Instance.MissingCharacterNames() : new List<string>();
            _hud.SetWaitingText(_hud.AppendAiThinking(missing.Count > 0
                ? $"Plano confirmado. Aguardando: <b>{string.Join("</b>, <b>", missing)}</b>"
                : "Plano confirmado. Aguardando o round começar..."));
        }

        private float _tickStart;

        /// <summary>Último ponto da reta from→dest em que o corpo não entra mais de 1/3 (do menor) em ninguém.</summary>
        /// <summary>
        /// Contato de corpos na ação (2026-11-30): quanto um corpo pode entrar no outro depende do tamanho.
        /// Mesmo tamanho: até 1/3. Menor entrando no maior: o limite encolhe na razão menor/maior (um Tiny
        /// mal encosta num Medium). Maior entrando no menor: empurra o menor para fora, na direção da
        /// andada, se houver espaço; sem espaço, para como antes. Empurrados vão em <paramref name="pushes"/>.
        /// </summary>
        private Vector2Int LimitOverlap(Unit u, Vector2Int from, Vector2Int dest, List<(Unit u, Vector2Int a)> others,
                                        bool canPush, Dictionary<Unit, Vector2Int> pushes)
        {
            int fp = u.stats.Footprint;
            bool Fits(Unit who, Vector2Int at, Vector2Int prev, List<(Unit u, Vector2Int a)> list) => WalkRoute.Fits(who, at, prev, list);
            int maxSteps = Mathf.Max(1, u.EffectiveMoveStep), wide = WalkRoute.Limit(maxSteps, fp), reached = -1;
            // O melhor caminho (WalkRoute, 2026-12-25): contorna quem está parado e o alcance dos inimigos; só se espreme sem outro jeito.
            var route = WalkRoute.Best(u, from, dest, wide, _grid, others, null, canPush ? o => o.stats.Footprint < fp : (System.Func<Unit, bool>)null)
                        ?? RouteAvoidingBarrier(from, dest, fp, maxSteps);
            // A IA não para encostada em quem está no caminho: vai até a casa livre de onde falta menos (2026-12-25). O jogador vai para onde mirou.
            List<Vector2Int> Closer(Vector2Int than) => !BeastAI.Controls(u) ? null
                : WalkRoute.Closest(from, dest, than, maxSteps, wide, a => _grid.Stands(a, fp) && !_grid.TopBars(from, a, fp), a => Fits(u, a, from, others), _grid.CanStepBetween);
            if (route == null || route.Count == 0)
            {
                var away = Closer(from);
                if (away == null) return from;
                _walkRoutes[u] = away; return away[away.Count - 1];
            }
            var best = from;
            var prev = from;
            for (int i = 0; i < route.Count; i++)
            {
                var p = route[i];
                var dir = new Vector2Int(System.Math.Sign(p.x - prev.x), System.Math.Sign(p.y - prev.y));
                // O maior empurra quem é menor e está parado neste tick.
                if (canPush && _grid.IsAnchorInBounds(p, fp))   // vão e beira da Muralha são só passagem: não empurra ninguém por onde não para
                    for (int k = 0; k < others.Count; k++)
                    {
                        var (o, oa) = others[k];
                        if (o == u || o.stats.Footprint >= fp || !pushes.ContainsKey(o) && !_pushable.Contains(o)) continue;
                        int ofp = o.stats.Footprint;
                        if (!GridManager.FootprintsOverlap(p, fp, oa, ofp)) continue;
                        var to = oa;
                        for (int n = 0; n < fp + ofp && GridManager.FootprintsOverlap(p, fp, to, ofp); n++) to += dir;
                        if (to == oa || !_grid.IsAnchorInBounds(to, ofp)) continue;
                        var rest = new List<(Unit u, Vector2Int a)>(others); rest[k] = (o, to); rest.Add((u, p));
                        if (!Fits(o, to, oa, rest)) continue;
                        others[k] = (o, to); pushes[o] = to;
                        if (!_bumps.ContainsKey(u)) _bumps[u] = (i + 1, dir);   // primeiro contato: a entrada da fera acontece aqui
                    }
                if (!Fits(u, p, from, others)) break;
                if (_grid.Stands(p, fp)) { best = p; reached = i; }   // só para num encaixe inteiro (vão e beira do alto são só passagem)
                prev = p;
            }
            if (best != dest && !_bumps.ContainsKey(u))
            {   // destino ocupado: gasta o resto do movimento até o lugar livre mais perto dele, em vez de encostar e parar
                var near = BeastAI.Controls(u) ? Closer(best) : WalkRoute.Nearest(u, from, dest, ReachSearch.Chebyshev(best, dest), maxSteps, _grid, others);
                if (near != null)
                {   // o mesmo lugar pelo melhor caminho (sem passar pelo alcance de um inimigo à toa)
                    if (BeastAI.Controls(u)) near = WalkRoute.Best(u, from, near[near.Count - 1], wide, _grid, others) ?? near;
                    _walkRoutes[u] = near; return near[near.Count - 1];
                }
            }
            _walkRoutes[u] = reached >= 0 ? route.GetRange(0, reached + 1) : new List<Vector2Int>();
            return best;
        }
        /// <summary>A rota escolhida por LimitOverlap para a andada deste tick, já cortada onde o corpo para.</summary>
        private readonly Dictionary<Unit, List<Vector2Int>> _walkRoutes = new Dictionary<Unit, List<Vector2Int>>();
        private readonly HashSet<Unit> _pushable = new HashSet<Unit>();
        /// <summary>Contato da colisão por unidade que empurra: passo em que empurrou e direção (para o Bump da andada).</summary>
        private readonly Dictionary<Unit, (int step, Vector2Int dir)> _bumps = new Dictionary<Unit, (int step, Vector2Int dir)>();

        /// <summary>0..1..0 em volta do contato (d = progresso − contato): sobe em 0,12 do caminho, desce em 0,12.</summary>
        private static float EntryEnvelope(float d)
        {
            const float span = 0.12f;
            if (d <= -span || d >= span) return 0f;
            return d < 0f ? 1f - Mathf.Abs(d) / span : 1f - d / span;
        }

        private IEnumerator ResolveMovementSlot(List<(Unit u, Vector2Int dest, bool incr)> moves)
        {
            _phase = RoundPhase.ActionMovement;
            _hud.SetPhase(PlateText("MOVIMENTO"));

            var startAnchors = new Dictionary<Unit, Vector2Int>();
            foreach (var (u, _, _) in moves)
                startAnchors[u] = u.anchor;
            var pushedWalkers = new List<Walker>(); var pushedBy = new Dictionary<Unit, Unit>();

            // Posições já ocupadas por quem NÃO se move neste slot
            var occupied = new List<(Vector2Int anchor, int fp)>();
            foreach (var u in _units)
            {
                if (u.IsDead) continue;
                if (!moves.Exists(m => m.u == u)) occupied.Add((u.anchor, u.stats.Footprint));
            }

            // Detecta colisão entre os que se movem. GDD-029: com sobreposição na ação ligada,
            // ninguém é bloqueado aqui; o empurrão acontece na entrada do planejamento.
            bool hasCollision = false;
            if (!Tuning.Get().unitsOverlapInAction)
            foreach (var (u, dest, _) in moves)
            {
                foreach (var (oAnchor, ofp) in occupied)
                {
                    if (GridManager.FootprintsOverlap(dest, u.stats.Footprint, oAnchor, ofp))
                    { hasCollision = true; break; }
                }
                if (hasCollision) break;
            }
            if (!hasCollision && !Tuning.Get().unitsOverlapInAction)
            {
                for (int i = 0; i < moves.Count && !hasCollision; i++)
                for (int j = i + 1; j < moves.Count; j++)
                {
                    if (GridManager.FootprintsOverlap(moves[i].dest, moves[i].u.stats.Footprint,
                                                      moves[j].dest, moves[j].u.stats.Footprint))
                    { hasCollision = true; break; }
                }
            }

            var toMove = new List<(Unit u, Vector2Int dest, bool hasBonus)>();
            foreach (var (u, dest, incr) in moves)
                toMove.Add((u, dest, incr));

            if (hasCollision)
            {
                // Rola iniciativa fresca para cada um (decomposta) — guardada para exibir e ordenar
                var rolls  = new Dictionary<Unit, int>();
                var decomp = new Dictionary<Unit, (int d20, int agi, int dex, int total)>();
                foreach (var (u, _, _) in moves)
                {
                    var ini = RollInitiative(u);
                    rolls[u]  = ini.total;
                    decomp[u] = (ini.d20, ini.agiPart, ini.dexPart, ini.total);
                }
                // Determina vencedor e mostra disputa visual
                Unit moveWinner = null;
                int  topMoveRoll = int.MinValue;
                foreach (var kv in rolls) if (kv.Value > topMoveRoll) { topMoveRoll = kv.Value; moveWinner = kv.Key; }
                var moveContestants = moves.ConvertAll(m =>
                    (m.u, decomp[m.u].d20, decomp[m.u].agi, decomp[m.u].dex, decomp[m.u].total));
                yield return ShowInitiativeContest(moveContestants, moveWinner, "Colisão de movimento");

                toMove.Sort((a, b) => rolls[b.u].CompareTo(rolls[a.u]));

                var finalMoves = new List<(Unit u, Vector2Int dest, bool hasBonus)>();
                foreach (var (u, dest, hasBonus) in toMove)
                {
                    bool conflict = false;
                    foreach (var (oAnchor, ofp) in occupied)
                    {
                        if (GridManager.FootprintsOverlap(dest, u.stats.Footprint, oAnchor, ofp))
                        { conflict = true; break; }
                    }

                    if (!conflict)
                    {
                        occupied.Add((dest, u.stats.Footprint));
                        finalMoves.Add((u, dest, hasBonus));
                    }
                    else
                    {
                        var partial = FindPartialDestination(u, dest, occupied);
                        if (partial != u.anchor)
                        {
                            occupied.Add((partial, u.stats.Footprint));
                            finalMoves.Add((u, partial, hasBonus));
                            _hud.LogAction($"! {u.unitName} avanca parcialmente", u);
                        }
                        else
                        {
                            _hud.LogAction($"x {u.unitName} bloqueado", u);
                        }
                    }
                }
                toMove = finalMoves;
            }

            // Limite de sobreposição na ação (2026-11-29): um corpo pode entrar no outro no máximo 1/3 do
            // tamanho do MENOR. A andada para no último ponto da reta que respeita isso. Ordem por id
            // (determinística); quem já andou conta na posição final.
            if (Tuning.Get().unitsOverlapInAction)
            {
                toMove.Sort((x, y) => UnitRegistry.GetId(x.u).CompareTo(UnitRegistry.GetId(y.u)));
                var placed = new List<(Unit u, Vector2Int a)>();
                foreach (var o in _units) if (!o.IsDead && !toMove.Exists(m => m.u == o)) placed.Add((o, o.anchor));
                _pushable.Clear(); _walkRoutes.Clear();
                foreach (var (o, _) in placed) _pushable.Add(o);
                var pushes = new Dictionary<Unit, Vector2Int>();
                _bumps.Clear();
                for (int i = 0; i < toMove.Count; i++)
                {
                    var (u, dest, bonus) = toMove[i];
                    // 2026-12-04 (Marcus: "feras grandes empurram as unidades pequenas e causa desconexão do planejado"):
                    // sem empurrão no tick, a grande para no contato e a pequena fica onde o plano a deixou.
                    var limited = LimitOverlap(u, u.anchor, dest, placed, Tuning.Get().pushStandingInAction, pushes);
                    foreach (var kv in pushes) if (!pushedBy.ContainsKey(kv.Key)) pushedBy[kv.Key] = u;
                    if (limited != dest) _hud.LogAction($"<color=#6f6a5e>▣</color> {u.unitName} encosta e para", u);
                    toMove[i] = (u, limited, bonus);
                    placed.Add((u, limited));
                }
                toMove.RemoveAll(m => m.dest == m.u.anchor);
                // Empurrão visível: o menor anda junto com a andada do maior (no mesmo relógio, abaixo).
                foreach (var kv in pushes)
                {
                    var pu = kv.Key;
                    if (pu.anchor == kv.Value || pu.IsDead) continue;
                    _hud.LogAction($"<> {pu.unitName} empurrado", pu);
                    var pw = WalkClock.Make(pu, pu.anchor, kv.Value); pw.Pushed = true;
                    pushedWalkers.Add(pw);
                }
            }

            // 1) Andadas simultâneas, CÉLULA A CÉLULA (2026-12-03, Marcus: "quero que o anchor ande junto com a
            //    representação para o player"). O anchor, o chão pintado e o modelo trocam de célula juntos; o
            //    golpe de oportunidade sai na borda do alcance (BorderStrike), com o corpo onde a regra está.
            //    A rota é o caminho real da BFS (obstáculos, paredes, altura e rampas), não a linha reta.
            var walkers = new List<Walker>();
            float walkDur = 0.05f;
            foreach (var (u, dest, incr) in toMove)
            {
                if (u.IsDead || dest == u.anchor) continue;
                var route = _walkRoutes.TryGetValue(u, out var chosen) && chosen.Count > 0 && chosen[chosen.Count - 1] == dest ? chosen : RouteAvoidingBarrier(u.anchor, dest, u.stats.Footprint, Mathf.Max(1, u.EffectiveMoveStep));
                if (_grid != null && route == null)
                {
                    _hud.LogAction($"<color=#6f6a5e>x</color> {u.unitName}: sem rota até o destino", u);
                    continue;
                }
                var w = WalkClock.Make(u, u.anchor, dest, route); w.Incr = incr;
                float sqDur = SqueezeWalkTimes(u, w);
                // Entrada no contato (colisão, como na fase de ação): o corpo de quem empurra entra ~3/4 de célula
                // no alvo no passo em que empurrou, e volta logo depois. Só pose: a âncora anda como sempre.
                if (_bumps.TryGetValue(u, out var bump))
                {
                    int cells = route != null ? route.Count : Mathf.Max(Mathf.Abs(dest.x - u.anchor.x), Mathf.Abs(dest.y - u.anchor.y));
                    if (cells > 0 && bump.step <= cells)
                    {
                        float c = bump.step / (float)cells;
                        Vector3 push = u.WorldOf(u.anchor + bump.dir) - u.WorldOf(u.anchor);
                        w.Bump = k => push * 0.75f * EntryEnvelope(k - c);
                    }
                }
                walkers.Add(w);
                int tiles = route != null ? route.Count : Mathf.Max(Mathf.Abs(dest.x - u.anchor.x), Mathf.Abs(dest.y - u.anchor.y));
                // Várias ações de andar seguidas são UMA caminhada (2026-12-24): se o trajeto todo é corrida, corre do começo ao fim.
                bool linkedIn = u.lastWalkTick == _globalTick - 1; int ahead = 0; var leg = dest;
                foreach (var nq in u.queue) { if (nq.Type != ActionType.Move) break; ahead += Mathf.Max(Mathf.Abs(nq.Dest.x - leg.x), Mathf.Abs(nq.Dest.y - leg.y)); leg = nq.Dest; }
                bool linked = linkedIn || ahead > 0, run = Unit.IsRun(tiles + ahead) || (linkedIn && u.lastWalkRan);
                w.Dur = sqDur > 0f ? sqDur : run && linked ? u.LinkedRunDuration(tiles) : u.WalkDuration(tiles);
                walkDur = Mathf.Max(walkDur, w.Dur);
                u.lastWalkRan = run;
                if (u.Model3D != null)
                {   // Espremendo: passo lento sempre (não corre), do começo ao fim da andada.
                    bool squeezing = false;
                    if (route != null && u.stats.Footprint >= 2 && _grid.SqueezeOn)
                    { var tight = _grid.SqueezedOn(u.anchor, u.stats.Footprint); foreach (var rc in route) if (tight(rc)) { squeezing = true; break; } }
                    u.Model3D.SetRunGait(!squeezing && run);
                }
            }
            foreach (var pw in pushedWalkers)   // o empurrado desliza no ritmo de quem empurra
            { var by = pushedBy.TryGetValue(pw.U, out var pu2) ? walkers.Find(w => w.U == pu2) : null; if (by != null) pw.Dur = by.Dur; }
            walkers.AddRange(pushedWalkers);
            walkers.Sort((a, b) => UnitRegistry.GetId(a.U).CompareTo(UnitRegistry.GetId(b.U)));
            // Andada em sequência (2026-12-03: "anda-para-anda-para"): o corpo não acelera nem freia entre ticks seguidos.
            foreach (var w in walkers)
            {
                if (w.Pushed) continue;
                w.ChainedIn = w.U.lastWalkTick == _globalTick - 1;
                // 2026-12-04 (Marcus: "os dois"): a velocidade segue entre os ticks também perto de inimigo. Se uma reação
                // cortar a andada, quem para desacelera curto (Unit.EndWalk), em vez de frear a cada tick.
                w.ChainedOut = w.U.queue.Count > 0 && w.U.queue[0].Type == ActionType.Move && w.U.queue[0].Remaining <= 1;
            }
            // Golpe de oportunidade (2026-12-03, Marcus): vale em qualquer ponto entre o alcance mínimo e a borda.
            //  • andada que fica TODA dentro do alcance de alguém: o golpe aparece na hora, com o corpo ainda parado;
            //  • andada que SAI do alcance: o golpe aparece na borda (BorderStrike, durante a andada);
            //  • andada que começa fora do alcance (aproximação): não provoca.
            var stoppedAtBorder = new HashSet<Unit>();
            foreach (var w in walkers.ToArray())
            {
                var su = w.U;
                if (w.Pushed || su == null || su.IsDead || su.provokeImmuneTick == _globalTick || _provokedThisTick.Contains(su)) continue;
                var staying = CounterCandidates(su, su.anchor, null).FindAll(e => PathStaysInReach(w, e));
                if (staying.Count == 0) continue;
                yield return Provoke(su, "agiu no alcance", null, null, staying);
                if (su.IsDead || !su.counterInterrupted) continue;
                su.counterInterrupted = false;
                int dly = Mathf.Max(1, TickRules.Duration(su, ActionType.Move, w.Incr));
                su.DelayAction(new QueuedAction { Type = ActionType.Move, Dest = w.Dest, IsBonus = w.Incr, Duration = dly, Elapsed = dly - 1 }, _globalTick);
                su.provokeImmuneTick = _globalTick + 1;
                _hud.LogAction($"<color=#8f5a0c>↷</color> {su.unitName}: a andada atrasou 1 ação pelo golpe de oportunidade", su);
                BattleFeedback.Status(su, "Atrasado", new Color(1f, 0.70f, 0.35f));
                w.Stopped = true; stoppedAtBorder.Add(su);
            }
            walkers.RemoveAll(w => w.Stopped || w.U == null || w.U.IsDead);
            yield return WalkClock.Run(walkers, walkDur, BorderStrike);
            foreach (var w in walkers) SettleOnFullAnchor(w);   // parou dentro de um vão: recua para o último encaixe inteiro
            foreach (var w in walkers) if (!w.Pushed && w.U != null) w.U.lastWalkTick = w.Unbraked ? _globalTick : int.MinValue;

            foreach (var w in walkers) if (w.Stopped) stoppedAtBorder.Add(w.U);

            // Tile effects: unidades atravessaram tiles (fogo, orbe, vento)
            foreach (var (u, _, _) in toMove)
                if (!u.IsDead && startAnchors.TryGetValue(u, out var start) && _tileFx != null)
                    yield return _tileFx.OnUnitMoved(u, start, null);

            // 2) Passo Rápido: o jogador escolhe o destino do passo AGORA (fase de ação),
            //    depois do movimento. Sequencial (um de cada vez).
            foreach (var (u, _, hasBonus) in toMove)
                if (hasBonus && !u.IsDead && !stoppedAtBorder.Contains(u))   // parou na borda: o passo vem com o resto da andada
                {
                    yield return DoBonusStep(u);
                    if (_tileFx != null)
                        yield return _tileFx.OnUnitMoved(u, startAnchors.TryGetValue(u, out var s) ? s : u.anchor, null);
                }
        }

        /// <summary>
        /// Encontra o tile mais próximo do destino no caminho de <c>u.anchor</c> → <c>dest</c>
        /// que não colida com nenhuma posição já ocupada. Retorna <c>u.anchor</c> se não há nenhum tile livre.
        /// </summary>
        private Vector2Int FindPartialDestination(Unit u, Vector2Int dest,
            List<(Vector2Int anchor, int fp)> occupied)
        {
            var from = u.anchor;
            int fp   = u.stats.Footprint;
            if (from == dest) return from;
            int budget = u.EffectiveMoveStep;
            if (budget <= 0) return from;
            var route = RouteAvoidingBarrier(from, dest, fp, budget);
            if (route == null || route.Count == 0) return from;

            Vector2Int best = from;
            foreach (var candidate in route)
            {
                bool free = true;
                foreach (var (oAnchor, ofp) in occupied)
                {
                    if (GridManager.FootprintsOverlap(candidate, fp, oAnchor, ofp))
                    { free = false; break; }
                }

                if (!free) break;
                if (_grid.Stands(candidate, fp)) best = candidate;   // só para num encaixe inteiro
            }

            return best;
        }

        /// <summary>Decompõe a rolagem de iniciativa em d20 + AGI + DEX.</summary>
        private (int d20, int agiPart, int dexPart, int total) RollInitiative(Unit u, bool quiet = false)
        {
            int d20 = BattleRng.Next(1, 21);
            int agiPart = Mathf.RoundToInt(u.stats.AGI * AttributeStats.Formulas.iniPerAGI);
            int dexPart = Mathf.RoundToInt(u.stats.DEX * AttributeStats.Formulas.iniPerDEX);
            int total = d20 + agiPart + dexPart;
            // Desempate determinístico por unitId em MP; em SP unitId = 0 então é neutro
            // (unitId é tiebreaker apenas quando totais são iguais, resolvido na ordenação)
            if (!quiet) AudioManager.I?.Play(AudioManager.I.sfxDice);
            return (d20, agiPart, dexPart, total);
        }

        /// <summary>
        /// Zoom para enquadrar os disputantes, mostra a rolagem decomposta acima de cada um,
        /// colapsando no resultado final.
        /// </summary>
        private IEnumerator ShowInitiativeContest(
            List<(Unit u, int d20, int agi, int dex, int total)> contestants, Unit winner, string context)
        {
            // GDD-014: só o resultado, sem animação de disputa nem pausas.
            if (contestants.Count < 2 || winner == null) yield break;
        }

        /// <summary>Resolve um slot de ataque: rola iniciativa fresca, executa em ordem desc.</summary>
        private readonly List<(Unit u, PlannedAttack atk, bool incr, bool aimed)> _waitingAttacks = new List<(Unit, PlannedAttack, bool, bool)>();

        private IEnumerator ResolveAttackSlot(List<(Unit u, PlannedAttack atk, bool incr, bool aimed)> attacks)
        {
            _phase = RoundPhase.ActionAttack;
            _hud.SetPhase(PlateText("ATAQUE"));

            // Alvo fora do alcance (2026-12-05): o golpe sai no campo, no alcance máximo na direção dele (sem bônus de mira livre).
            for (int ci = 0; ci < attacks.Count; ci++)
            {
                var ca = attacks[ci];
                var conv = AttackResolver.ClampIfOutOfRange(ca.u, ca.atk);
                if (conv.Clamped)
                {
                    attacks[ci] = (ca.u, conv, ca.incr, ca.aimed);
                    _hud.LogAction($"<color=#2456a8>➤</color> {ca.u.unitName}: {ca.atk.TargetUnit.unitName} fora de alcance — golpe sai no campo, no alcance máximo{HighGround.Note(ca.u.IsRanged, HighGround.Levels(ca.u, ca.atk.TargetUnit), false)}", ca.u);
                }
            }

            var rolls  = new Dictionary<Unit, int>();
            var decomp = new Dictionary<Unit, (int d20, int agi, int dex, int total)>();
            foreach (var (u, _, _, _) in attacks)
            {
                var ini = RollInitiative(u);
                rolls[u]  = ini.total;
                decomp[u] = (ini.d20, ini.agiPart, ini.dexPart, ini.total);
            }

            if (attacks.Count > 1)
            {
                Unit atkWinner = null;
                int  topAtkRoll = int.MinValue;
                foreach (var kv in rolls) if (kv.Value > topAtkRoll) { topAtkRoll = kv.Value; atkWinner = kv.Key; }
                var atkContestants = attacks.ConvertAll(a =>
                    (a.u, decomp[a.u].d20, decomp[a.u].agi, decomp[a.u].dex, decomp[a.u].total));
                yield return ShowInitiativeContest(atkContestants, atkWinner, "Ataques simultâneos");
            }

            var sorted = new List<(Unit u, PlannedAttack atk, bool incr, bool aimed)>(attacks);
            // Empate desfeito por unitId: List.Sort é instável e o lockstep precisa da mesma ordem.
            sorted.Sort((a, b) =>
            {
                int c = rolls[b.u].CompareTo(rolls[a.u]);
                return c != 0 ? c : UnitRegistry.GetId(a.u).CompareTo(UnitRegistry.GetId(b.u));
            });

            // GDD-014: todas as animações do tick tocam JUNTAS; o dano resolve em seguida,
            // em ordem de iniciativa (determinístico), com a reação sim/não de cada alvo.
            var slot = new StrikeSlot { Start = Time.time };   // impacto do golpe = attackImpactAt da animação (2026-11-29)
            foreach (var (u, atk, incr, aimed) in sorted)
            {
                if (u.IsDead) continue;
                bool willHit = WillAttackHit(u, atk);
                slot.WillHit[u] = willHit;
                if (atk.Mode == AttackMode.Unit && !willHit) continue;
                // 2026-12-01 (Marcus): quem vai provocar ao atirar só puxa o arco DEPOIS do golpe de oportunidade —
                // a flecha não sai na tela se a regra atrasar o tiro.
                if (IsHoming(u, atk)) { slot.Homing[u] = atk.TargetUnit.anchor; continue; }   // teleguiada: sai depois das reações, já sabendo para onde o alvo fugiu
                if (WillProvokeShot(u)) { slot.Deferred.Add(u); continue; }
                StartAttackAnim(u, atk, incr);
                slot.AnimStart[u] = slot.Start;
            }
            // Reação no começo do golpe (2026-11-29): a animação segue tocando (em câmera lenta durante
            // a escolha) e as reações/dano resolvem já; não espera a animação acabar.

            // Golpes que não envolvem as mesmas pessoas saem ao mesmo tempo (2026-12-25); os outros esperam, em ordem de iniciativa.
            yield return RunStrikes(sorted, slot);
            yield return Recover(slot.AnimStart);
            if (postActionPause > 0f) yield return new WaitForSeconds(postActionPause);
        }

        /// <summary>O que os golpes de uma mesma ação dividem: quem acerta, quando a animação de cada um começou e quem só puxa o arco depois.</summary>
        private class StrikeSlot
        {
            public readonly Dictionary<Unit, bool> WillHit = new Dictionary<Unit, bool>();
            public readonly Dictionary<Unit, float> AnimStart = new Dictionary<Unit, float>();
            public readonly HashSet<Unit> Deferred = new HashSet<Unit>();
            public readonly Dictionary<Unit, Vector2Int> Homing = new Dictionary<Unit, Vector2Int>();   // flecha teleguiada → onde o alvo estava
            public float Start;
        }

        /// <summary>Um golpe inteiro: oportunidade, reações, impacto, empurrões e Hit Again.</summary>
        private IEnumerator StrikeOne(StrikeSlot slot, Unit u, PlannedAttack atk, bool incr, bool aimed)
        {
            if (u.IsDead || !slot.WillHit.TryGetValue(u, out bool willHit)) yield break;

            // Ataque a UNIDADE sem alcance: perdido. O PAB do Golpe Poderoso/Mirar volta.
            if (atk.Mode == AttackMode.Unit && !willHit && atk.TargetUnit != null && !atk.TargetUnit.IsDead)
            {
                // Fora de alcance agora: espera o alvo entrar no alcance até o fim do round.
                _waitingAttacks.Add((u, atk, incr, aimed));
                _hud.LogAction($"<color=#6f6a5e>…</color> {u.unitName}: {atk.TargetUnit.unitName} fora de alcance — o golpe espera até o fim do round", u);
                yield break;
            }
            if (atk.Mode == AttackMode.Unit && !willHit)
            {
                string alvo = atk.TargetUnit != null ? atk.TargetUnit.unitName : "alvo";
                AudioManager.I?.PlayAtPoint(AudioManager.I.sfxMiss, u.transform.position);
                BattleLabel.CreateMiss(_cam, u.HeadWorld);
                _hud.LogAction($"<color=#6f6a5e>x</color> {u.unitName}: {alvo} fora de alcance — ataque perdido", u);
                // Ataque perdido devolve a Stamina do golpe poderoso / mirar.
                if (incr) u.GainStamina(Tuning.Get().staminaPowerStrike);
                if (aimed) u.GainStamina(Tuning.Get().staminaAim);
                _hud.RefreshUnitInfo();
                yield break;
            }

            Unit attackTarget = (atk.Mode == AttackMode.Unit && atk.TargetUnit != null && !atk.TargetUnit.IsDead)
                ? atk.TargetUnit : null;

            // ── Reações de quem está na forma do golpe (GDD-020 §8) ──
            u.swingVertical = atk.Vertical;   // a forma sai na orientação planejada (R)
            var atkEff = atk;
            _reactionAttacker = u;
            Vector2Int aimCell;
            if (atk.Mode == AttackMode.Tile) aimCell = atk.TargetTile;
            else
            {
                var aimUnit = attackTarget ?? (atk.Mode == AttackMode.Auto ? AttackResolver.FindTargetInRange(u, _units) : null);
                aimCell = aimUnit != null ? AttackShape.Center(aimUnit.anchor, aimUnit.stats.Footprint)
                                          : AttackShape.Center(u.anchor, u.stats.Footprint);
            }
            var inShape = AttackResolver.Preview(u, u.anchor, aimCell, atk.Mode == AttackMode.Tile && !atk.Clamped, _units, attackTarget);
            var shapeCells = AttackResolver.CellsFor(u, aimCell);

            // Tiro à distância perto de um inimigo corpo a corpo provoca o golpe de oportunidade.
            // 2026-11-30 (Marcus): só ARMA à distância provoca ao atirar; golpe corpo a corpo não (mesmo com alcance longo).
            // 2026-12-01 (Marcus): se acertar, o tiro NÃO é cancelado — atrasa 1 tick (no fim do round, sai no
            // começo do próximo). A ação volta à frente da fila com só o último tick faltando.
            bool rangedShot = !CanCounterWith(u) && inShape.Count > 0;
            if (rangedShot)
            {
                yield return Provoke(u, "atirou", null);
                if (u.IsDead) yield break;
                if (u.counterInterrupted)
                {
                    u.counterInterrupted = false;
                    int d = Mathf.Max(1, TickRules.Duration(u, ActionType.Attack, incr));
                    u.DelayAction(new QueuedAction { Type = ActionType.Attack, Attack = atk, IsBonus = incr, IsAimed = aimed,
                                                     Duration = d, Elapsed = d - 1, Paid = true }, _globalTick);
                    u.provokeImmuneTick = _globalTick + 1;
                    _hud.LogAction($"<color=#8f5a0c>↷</color> {u.unitName}: o golpe de oportunidade atrasou o tiro 1 ação", u);
                    BattleFeedback.Status(u, "Tiro atrasado", new Color(1f, 0.70f, 0.35f));
                    yield break;
                }
            }
            if (slot.Deferred.Contains(u))
            {
                // O tiro vai sair: agora sim o arco puxa e a flecha voa; o impacto conta a partir daqui.
                StartAttackAnim(u, atk, incr);
                slot.AnimStart[u] = Time.time;
            }

            if (incr && willHit) u.bonusDamageThisAttack = true;
            u.aimBonusThisAttack = aimed;

            // Interpor (2026-11-13): qualquer aliado que chegue colado ao atingido com até duas andadas.
            Unit guardUnit = null, guarded = null;
            foreach (var (hitU, _, _) in inShape)
            {
                var gs = FindInterceptors(hitU, u);
                if (gs.Count == 0) continue;
                _interceptedBy = null;
                _interceptFor = hitU;
                var gl = new List<(Unit, List<ReactionKind>)>();
                foreach (var g in gs) gl.Add((g, new List<ReactionKind> { ReactionKind.Intercept }));
                yield return AskReaction(gl, u);
                var who = _lastReactor;
                if (_lastApplied == ReactionKind.Intercept && who != null)
                {
                    AttackResolver.GuardedFrom = hitU.anchor;
                    yield return MoveToGuard(who, hitU, u);
                    yield return AfterReaction(who, ReactionKind.Intercept, u, null);
                }
                if (_interceptedBy != null)
                {
                    guardUnit = _interceptedBy; guarded = hitU; _interceptedBy = null;
                    _hud.LogAction($"<color=#8f5a0c>🛡</color> {guardUnit.unitName}: interpôs-se por {hitU.unitName}!", guardUnit);
                    break;
                }
            }
            // Interpor (2026-11-30): o protegido fica atrás do protetor — não defende nem esquiva.
            // Esquiva perfeita: sai antes do golpe; Bloquear só aparece para quem continuou dentro da forma.
            foreach (var (hitU, _, _) in inShape)
                if (hitU != guarded && hitU != guardUnit) PerfectPreDodge(hitU, u, shapeCells);
            yield return PlayDodgesBeforeImpact(shapeCells);
            foreach (var (hitU, _, _) in inShape)
                if (hitU != guarded && !hitU.IsDead && hitU.CanReact() && !EscapedPerfectly(hitU, shapeCells))
                    yield return React(hitU, DefenseOptions(hitU, u), u, shapeCells);
            if (guardUnit != null && !guardUnit.IsDead && guardUnit.CanReact())
                yield return React(guardUnit, DefenseOptions(guardUnit, u), u, shapeCells);

            Unit homingAt = null; Vector2Int homingFrom = default;
            if (slot.Homing.TryGetValue(u, out homingFrom) && attackTarget != null)
            {
                homingAt = attackTarget;
                StartHoming(u, atk, incr, attackTarget, homingFrom);
                slot.AnimStart[u] = Time.time;
            }

            // Golpe visível (2026-11-29): a forma acende no chão até o dano sair; o dano espera o
            // meio da animação, tem um instante de câmera lenta no impacto e uma pausa curta depois.
            var Tv = Tuning.Get();
            var swingMarks = ActionFx.HoldMarks(_grid, shapeCells, new Color(0.95f, 0.25f, 0.20f, 0.55f));
            // Esquiva visível (2026-11-29): quem esquivou pula para fora ANTES do impacto; os sub-tiles do
            // corpo que saíram da forma piscam azul, os que ficaram são os que o golpe pega.
            yield return PlayDodgesBeforeImpact(shapeCells);
            float impactAt = Mathf.Max(0f, Tv.attackAnimDuration * Tv.attackImpactAt);
            float swingAt = slot.AnimStart.TryGetValue(u, out var st0) ? st0 : slot.Start;
            if (homingAt != null) yield return WatchHoming(u, homingAt, swingAt, impactAt);
            else while (Time.time - swingAt < impactAt) yield return null;
            yield return SlowBeat(Tv.attackImpactSlowMo);
            if (incr && willHit) AudioManager.I?.PlayNamed("sfx_critical", AudioManager.I.sfxCritical);   // golpe poderoso: no acerto, não na preparação

            // O golpe fica nos tiles de onde foi mirado: quem esquivou para fora da forma escapa.
            AttackResolver.AimLock = aimCell;
            string log = AttackResolver.ResolveAttack(u, atkEff, _units, guardUnit, guarded);
            AttackResolver.AimLock = null;
            AttackResolver.GuardedFrom = null;
            foreach (var o in _units) o.perfectDodged = false;
            // Interpor no golpe que conecta (2026-12-09, Marcus): o protetor continua entre os dois. O protegido é
            // empurrado MUITO (3 células) para longe do atacante, e o atacante, se o golpe for corpo a corpo, leva
            // um pouco (1 célula) para longe do protetor: direções opostas. O empurrão para nas unidades.
            if (guardUnit != null && guarded != null && !guardUnit.IsDead && !guarded.IsDead && !u.IsDead
                && AttackResolver.Last.Hit.Contains(guardUnit))
            {
                SpellResolver.DeferPushes = true;
                SpellResolver.PushAway(guarded, u, SpellResolver.PushStrong, guardUnit, _units, _grid, _spellField);
                // Recuo do atacante (1 célula) só quando o golpe encosta no protetor (corpo a corpo). Usa o contato real
                // com o protetor, não AttackResolver.Last.Ranged (que mede a distância até o alvo mirado, o protegido).
                bool contactWithGuard = GridManager.FootprintGap(u.anchor, u.stats.Footprint, guardUnit.anchor, guardUnit.stats.Footprint) <= 1;
                if (contactWithGuard) SpellResolver.PushAway(u, guardUnit, SpellResolver.PushWeak, guardUnit, _units, _grid, _spellField);
                SpellResolver.DeferPushes = false;
                yield return PlayPendingPushes();
            }
            // Bloqueio que segurou o golpe inteiro (2026-12-09, Marcus): o atacante é empurrado 3 células pelo
            // bloqueador e NÃO perde a ação; a fila dele anda 1 ação para frente, como uma reação.
            var blockedBy = AttackResolver.Last.BlockedBy;
            if (blockedBy != null && !blockedBy.IsDead && !u.IsDead)
            {
                SpellResolver.DeferPushes = true;
                SpellResolver.PushAway(u, blockedBy, SpellResolver.PushStrong, blockedBy, _units, _grid, _spellField);
                SpellResolver.DeferPushes = false;
                _hud.LogAction($"<color=#8f5a0c>🛡</color> {blockedBy.unitName} segurou o golpe: {u.unitName} é empurrado e a fila anda 1 ação", u);
                u.ReactionPushQueue();
                yield return PlayPendingPushes();
            }

            // Reação Hit Again (2026-11-29): o SEU golpe deixou alguém escapar (errou/esquivou) →
            // você mira de novo, tile a tile, e o golpe sai com bônus de mira livre e sem errar.
            // 2026-12-06 (Marcus): o Hit Again só abre depois de todo mundo se mover/desviar.
            // (só quem errou/esquivou espera; os demais andam no fim do golpe)
            var missed = AttackResolver.Last.Missed;
            if (missed != null && missed.Count > 0)
            {
                var escaped = new HashSet<Unit>(missed);
                yield return PlayPendingDodges(escaped);
                yield return PlayAutoDodges(escaped);
            }
            bool emptyMiss = AttackResolver.Last.EmptyMissAim.HasValue;
            if (((missed != null && missed.Count > 0) || emptyMiss) && !u.IsDead && u.CanReact(ReactionKind.HitAgain))
            {
                var miss = emptyMiss ? u : missed[0];
                _hitAgainEmptyAim = emptyMiss ? AttackResolver.Last.EmptyMissAim : null;
                if (log != null) { _hud.LogAction(log, u); log = null; }
                _reactionAttacker = miss; _hitAgainTarget = emptyMiss ? null : miss;
                yield return React(u, new List<ReactionKind> { ReactionKind.HitAgain }, miss);
                if (_lastApplied == ReactionKind.HitAgain && !u.IsDead)
                {
                    var hitAim = _hitAgainAim ?? HitAgainFallback();
                    ActionFx.GroundFlash(_grid, AttackResolver.CellsFor(u, hitAim), new Color(0.33f, 0.80f, 1f), 0.8f, 0.6f);
                    // 2026-12-04 (Teleguiado): a flecha do re-tiro sai do ponto onde a primeira errou, não do arqueiro.
                    var teleFrom = u.teleguiadoOrigin;
                    if (teleFrom.HasValue && u.Model3D != null)
                    {
                        yield return FlyBack(u, "Arrow", teleFrom.Value, hitAim, ElementInfo.Color(SpellElement.Air));   // a flecha volta, e o dano entra quando ela chega
                    }
                    log = AttackResolver.ResolveHitAgain(u, hitAim, _units);
                }
                _hitAgainTarget = null; _hitAgainAim = null; _hitAgainEmptyAim = null;
                u.teleguiadoOrigin = null;   // o Teleguiado vale só para o re-tiro deste tiro
            }
            if (log != null)
            {
                _hud.LogAction(log, u);
                _hud.RefreshUnitInfo();
                var Tfx = Tuning.Get();
                if (incr && willHit)
                    _camCtrl?.Shake(Tfx.shakeDurationCrit, Tfx.shakeMagnitudeCrit);
                else if (willHit)
                    _camCtrl?.Shake(Tfx.shakeDurationNormal, Tfx.shakeMagnitudeNormal);
            }
            yield return PlayPendingDodges();   // o dano entrou: agora quem esquivou anda
            if (Tv.attackImpactPause > 0f) yield return new WaitForSecondsRealtime(Tv.attackImpactPause);
            ActionFx.ClearMarks(swingMarks);
        }

        /// <summary>
        /// Uma ação emenda na outra (2026-12-25, Marcus): o dano já entrou, e a volta do golpe toca enquanto o jogo segue. Só espera quem
        /// golpeou e vai agir de novo na ação seguinte, até a arma ter voltado o bastante (attackRecoverAt) para o próximo gesto sair dela.
        /// </summary>
        private IEnumerator Recover(Dictionary<Unit, float> animStart)
        {
            var T = Tuning.Get(); float until = 0f;
            foreach (var kv in animStart)
            {
                var u = kv.Key;
                if (u == null || u.IsDead || u.queue.Count == 0) continue;
                var q = u.queue[0];
                if (q.Type == ActionType.Wait || q.Remaining > 1 || !CascadeActive(u, Mathf.Max(1, T.ticksPerRound))) continue;
                until = Mathf.Max(until, kv.Value + T.attackAnimDuration * T.attackRecoverAt);
            }
            while (Time.time < until) yield return null;
        }

        /// <summary>O Dash da IA ainda serve? Confere na hora, antes de cobrar (AiDash). false = ele saiu da frente da fila (virou golpe, andada ou nada).</summary>
        private bool CheckAiDash(Unit u, int ticksLeft)
        {
            if (TutorialHud.Active || TutorialSession.Active) return true;
            var use = AiDash.Apply(u, _units, _grid, _spellField, ticksLeft, out var foe);
            string who = foe != null ? foe.unitName : "";
            if (use == DashUse.Strike) _hud.LogAction($"<color=#2456a8>➤</color> {u.unitName} já alcança {who}: golpeia em vez do Dash", u);
            else if (use == DashUse.Aim) _hud.LogAction($"<color=#2456a8>➤</color> {u.unitName} acerta a mira do Dash: {who}", u);
            else if (use == DashUse.Walk) _hud.LogAction($"<color=#2456a8>➤</color> {u.unitName} troca o Dash por uma andada", u);
            else if (use == DashUse.Skip) _hud.LogAction($"<color=#6f6a5e>x</color> {u.unitName} desiste do Dash", u);
            return use == DashUse.Keep || use == DashUse.Aim;
        }

        /// <summary>
        /// Alvo da IA fugiu do alcance ou caiu antes do golpe (2026-12-25): se outro inimigo está no alcance, com o caminho livre, o golpe
        /// vai nele em vez de sair no vazio. Só unidades da IA; o jogador escolhe os próprios alvos. Determinístico: o mais perto, empate por id.
        /// 2026-12-27: vale também para o golpe em célula cujo bloco já caiu; e, sem outro ao alcance, quem está no alto de uma crista ou objeto perde o apoio
        /// (<see cref="GridManager.BreakAim"/>) em vez de a fera golpear o ar embaixo dele.
        /// </summary>
        private void RetargetAi(List<(Unit u, PlannedAttack atk, bool incr, bool aimed)> attacks)
        {
            for (int i = 0; i < attacks.Count; i++)
            {
                var (u, atk, incr, aimed) = attacks[i];
                bool tile = atk.Mode == AttackMode.Tile;
                if ((atk.Mode != AttackMode.Unit && !tile) || u.IsDead || !BeastAI.Controls(u) || TutorialHud.Active || TutorialSession.Active) continue;
                if (tile && GridManager.FootprintGap(u.anchor, u.stats.Footprint, atk.TargetTile, 1) <= u.AimRangeTo(u.anchor, atk.TargetTile) && (_grid.TryBlockAt(atk.TargetTile, out _) || WillAttackHit(u, atk))) continue;   // ainda há o que rachar ali, ou alguém
                if (atk.TargetUnit != null && !atk.TargetUnit.IsDead && WillAttackHit(u, atk) &&
                    (GridManager.FootprintGap(u.anchor, u.stats.Footprint, atk.TargetUnit.anchor, atk.TargetUnit.stats.Footprint) <= 1 || !ShotLine.Blocked(_grid, u.anchor, u.stats.Footprint, atk.TargetUnit.anchor, atk.TargetUnit.stats.Footprint).HasValue)) continue;   // alvo atrás de parede não conta: troca por quem dá para acertar
                Unit best = null, above = null; int bestGap = int.MaxValue, aboveGap = int.MaxValue; uint bestId = uint.MaxValue, aboveId = uint.MaxValue; int fp = u.stats.Footprint;
                foreach (var o in _units)
                {
                    if (o == u || o.IsDead || !o.IsHostileTo(u)) continue;
                    int g = GridManager.FootprintGap(u.anchor, fp, o.anchor, o.stats.Footprint); uint id = UnitRegistry.GetId(o);
                    if ((g < aboveGap || (g == aboveGap && id < aboveId)) && _grid.LeavesTop(o.anchor, o.stats.Footprint)) { above = o; aboveGap = g; aboveId = id; }
                    if (g > bestGap || (g == bestGap && id >= bestId) || g > u.RangeTo(u.anchor, o)) continue;
                    if (g > 1 && ShotLine.Blocked(_grid, u.anchor, fp, o.anchor, o.stats.Footprint).HasValue) continue;
                    best = o; bestGap = g; bestId = id;
                }
                if (best == null)
                {
                    if (above == null || !IntentBuilder.PerchAim(u, u.anchor, above, _grid, null, out var stone)) continue;
                    atk.Mode = AttackMode.Tile; atk.TargetUnit = null; atk.TargetTile = stone; atk.Vertical = false; attacks[i] = (u, atk, incr, aimed); continue;
                }
                atk.Mode = AttackMode.Unit; atk.TargetUnit = best; atk.TargetTile = best.anchor; attacks[i] = (u, atk, incr, aimed);
                _hud.LogAction($"<color=#2456a8>➤</color> {u.unitName} troca de alvo: {best.unitName}", u);
            }
        }

        /// <summary>Começa a animação do golpe (marca na grade, rótulo e o golpe/flecha).</summary>
        private void StartAttackAnim(Unit u, PlannedAttack atk, bool incr)
        {
            BattleLabel.CreateAttack(_cam, u.HeadWorld, u.unitName);
            ActionFx.MarkAttack(_grid, u, atk);      // onde na grade o golpe acontece
            // A flecha voa até onde a regra diz: para na cobertura (2026-12-25). Com o Teleguiado ela faz a curva: RoundManager.Homing.cs.
            var aim = AttackAimPos(u, atk); var (stop, curved) = AttackResolver.ShotStop(u, atk, _units);
            if (stop.HasValue && !curved && !CanCounterWith(u)) aim = _grid.AnchorToWorldCenter(stop.Value, 1);
            StartCoroutine(u.PlayAttackAnim(aim, incr));
        }

        /// <summary>Este tiro vai provocar golpe de oportunidade? (arma à distância e um inimigo corpo a corpo que alcança)</summary>
        private bool WillProvokeShot(Unit u)
        {
            if (u == null || u.IsDead || CanCounterWith(u)) return false;
            if (u.provokeImmuneTick == _globalTick || _provokedThisTick.Contains(u)) return false;
            return CounterCandidates(u, u.anchor, null).Count > 0;
        }

        private Vector3 AttackAimPos(Unit u, PlannedAttack atk)
        {
            if (atk.Mode == AttackMode.Tile)
                return _grid.CellToWorld(atk.TargetTile) + _grid.positionOffset;
            if (atk.TargetUnit != null && !atk.TargetUnit.IsDead)
                return atk.TargetUnit.transform.position;
            var nearest = AttackResolver.FindTargetInRange(u, _units);
            return nearest != null ? nearest.transform.position : u.transform.position;
        }

        /// <summary>Defesa preferida das feras: AGI ≥ VIT → Esquivar; senão Bloquear.</summary>
        private ReactionKind PickDefense(Unit u, Unit attacker) =>
            u.stats.AGI >= u.stats.VIT ? ReactionKind.Dodge : ReactionKind.Block;
        private Unit _reactionAttacker;
        private Unit _interceptedBy;

        /// <summary>Opções de defesa contra arma: Esquivar e Bloquear, as que a Stamina paga.</summary>
        private List<ReactionKind> DefenseOptions(Unit u, Unit attacker)
        {
            var list = new List<ReactionKind>();
            if (!u.perfectDodged && u.CanReact(ReactionKind.Dodge)) list.Add(ReactionKind.Dodge);
            if (u.CanReact(ReactionKind.Block)) list.Add(ReactionKind.Block);
            return list;
        }

        // ── Golpe de oportunidade (GDD-020 §8) ──
        private readonly HashSet<Unit> _provokedThisTick = new HashSet<Unit>();
        private bool _lastCounterHit;
        private Unit _pendingCounter;   // quem aceitou o golpe de oportunidade; Provoke resolve depois do Bloquear

        /// <summary>
        /// <paramref name="provoker"/> andou, reagiu ou começou a conjurar no alcance de inimigos.
        /// Um golpe por provocador por tick; só o inimigo de maior DEX (empate: menor id) golpeia.
        /// Se acertar, o provocador fica marcado como interrompido (o passo/magia/reação não segue).
        /// <paramref name="fromAnchor"/>: posição antes do passo (andar), ou a atual (null).
        /// </summary>
        private IEnumerator Provoke(Unit provoker, string why, Vector2Int? fromAnchor, Unit exclude = null, List<Unit> only = null)
        {
            if (provoker == null || provoker.IsDead || _provokedThisTick.Contains(provoker)) yield break;
            // A ação que um golpe de oportunidade já atrasou não provoca de novo no tick em que sai (2026-12-01).
            if (provoker.provokeImmuneTick == _globalTick) yield break;
            var at = fromAnchor ?? provoker.anchor;
            var cands = CounterCandidates(provoker, at, exclude);
            if (only != null) cands.RemoveAll(c => !only.Contains(c));
            if (cands.Count == 0) yield break;
            cands.Sort((a, b) => a.stats.DEX != b.stats.DEX ? b.stats.DEX.CompareTo(a.stats.DEX) : UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            // 2026-11-30 (Marcus): só o inimigo de maior DEX recebe a janela (empate: menor id).
            cands.RemoveRange(1, cands.Count - 1);
            _provokedThisTick.Add(provoker);
            _hud.LogAction($"<color=#2456a8>↯</color> {provoker.unitName} {why} perto de {cands[0].unitName}: oportunidade!", cands[0]);
            _lastCounterHit = false;
            var savedAttacker = _reactionAttacker;
            _reactionAttacker = provoker;
            var list = new List<(Unit, List<ReactionKind>)>();
            foreach (var c in cands) list.Add((c, new List<ReactionKind> { ReactionKind.CounterAttack }));
            _pendingCounter = null;
            yield return AskReaction(list, provoker);
            var striker = _pendingCounter; _pendingCounter = null;
            if (striker != null && !striker.IsDead && !provoker.IsDead)
            {
                // 2026-12-05 (Marcus): o provocador também pode Esquivar do contra-ataque (além de Bloquear). A esquiva
                // anda o corpo para fora da forma do golpe antes do impacto, como num ataque comum.
                var oppAim = AttackShape.Center(provoker.anchor, provoker.stats.Footprint);   // guardada antes de esquivar (vale para a Esquiva perfeita)
                var oppCells0 = AttackResolver.CellsFor(striker, oppAim);
                PerfectPreDodge(provoker, striker, oppCells0);
                yield return PlayDodgesBeforeImpact(oppCells0);
                var defs = DefenseOptions(provoker, striker);
                if (defs.Count > 0 && !EscapedPerfectly(provoker, oppCells0))
                {
                    _reactionAttacker = striker;
                    yield return AskReaction(new List<(Unit, List<ReactionKind>)> { (provoker, defs) }, striker);
                    var appliedDef = _lastApplied; var reactorDef = _lastReactor;
                    yield return AfterReaction(reactorDef, appliedDef, striker, oppCells0);
                }
                // 2026-11-30: o golpe tem animação como um ataque normal — a forma acende, o dano sai no impacto.
                var Ta = Tuning.Get();
                var oppMarks = ActionFx.HoldMarks(_grid, oppCells0, new Color(0.95f, 0.25f, 0.20f, 0.55f));
                float swingStart = Time.time;
                StartCoroutine(striker.PlayAttackAnim(provoker.transform.position, counter: true));   // o fim do golpe toca enquanto a andada segue (2026-12-25)
                float oppImpact = Mathf.Max(0f, Ta.attackAnimDuration * Ta.attackImpactAt);
                while (Time.time - swingStart < oppImpact) yield return null;
                yield return PlayDodgesBeforeImpact(oppCells0);
                yield return SlowBeat(Ta.attackImpactSlowMo);
                string log = AttackResolver.ResolveOpportunityStrike(striker, provoker, _units, provoker.perfectDodged ? oppAim : (Vector2Int?)null);
                provoker.perfectDodged = false;
                _lastCounterHit = AttackResolver.Last.AnyHit;
                if (log != null) { _hud.LogAction(log, striker); _hud.RefreshUnitInfo(); }
                if (Ta.attackImpactPause > 0f) yield return new WaitForSecondsRealtime(Ta.attackImpactPause);
                ActionFx.ClearMarks(oppMarks);
            }
            _reactionAttacker = savedAttacker;
            // Acertou: corta SÓ a ação deste tick; o resto da fila segue.
            if (_lastCounterHit && !provoker.IsDead) provoker.counterInterrupted = true;
        }

        /// <summary>
        /// Quem pode dar o golpe de oportunidade em <paramref name="provoker"/> parado em <paramref name="at"/>:
        /// inimigo vivo, com arma corpo a corpo, reação e Stamina, e alcance até ele (2026-11-13).
        /// </summary>
        private List<Unit> CounterCandidates(Unit provoker, Vector2Int at, Unit exclude)
        {
            var cands = new List<Unit>();
            foreach (var e in _units)
            {
                if (e == provoker || e == exclude || e.IsDead || !e.IsHostileTo(provoker) || !e.CanReact(ReactionKind.CounterAttack)) continue;
                if (!CanCounterWith(e)) continue;
                if (GridManager.FootprintGap(at, provoker.stats.Footprint, e.anchor, e.stats.Footprint) > e.OpportunityRangeTo(at, provoker.stats.Footprint)) continue;
                cands.Add(e);
            }
            return cands;
        }

        /// <summary>Contra-atacar só com arma corpo a corpo (alcance da arma ≤ counterMaxRange).</summary>
        /// <summary>2026-11-29: golpe de oportunidade só com arma corpo a corpo (arma de alcance > 1 não contra-ataca).</summary>
        public static bool CanCounterWith(Unit u)
        {
            if (u == null) return false;
            var w = WeaponCatalog.Get(u.weaponId);
            return w == null || w.KindRange <= 1;   // 2026-12-02: a raridade não tira a arma do corpo a corpo
        }

        /// <summary>Reação + o golpe de oportunidade que reagir no alcance de um inimigo provoca.</summary>
        private IEnumerator React(Unit reactor, List<ReactionKind> options, Unit trigger, List<Vector2Int> dodgeCells = null)
        {
            CombatTimeline.Step("reacao", "Reação", reactor != null ? reactor.unitName : "", _globalTick);
            yield return AskReaction(new List<(Unit, List<ReactionKind>)> { (reactor, options) }, trigger);
            yield return AfterReaction(_lastReactor, _lastApplied, trigger, dodgeCells);
            CombatTimeline.EndGroup("reacao");
        }

        private int _camYawFlip = 1;

        /// <summary>
        /// Câmera de ação (2026-12-19, Marcus): enquadra quem vai agir (e o alvo, com close no golpe), com um giro leve
        /// para o lado da ação. Enquanto a câmera anda o mundo fica lento; a ação só começa quando ela chegou (ou no
        /// tempo máximo). Não mexe em regra nem em lockstep: é só visual e espera em tempo real.
        /// </summary>
        private Unit _camActor;
        private IEnumerator ActionCam(Unit actor, Unit target, bool closeUp, Vector3? impact = null, bool wait = true)
        {
            var T = Tuning.Get();
            if (_camCtrl == null || actor == null || actor.IsDead || !T.actionCamEnabled) yield break;
            Vector3 a = actor.transform.position;
            float size = T.actionCamSize, side;
            Unit followTarget = null;
            Vector3 point = default; bool hasPoint = false;
            if (target != null && target != actor && !target.IsDead)
            {
                var b = target.transform.position;
                size = Mathf.Max(size, Vector3.Distance(a, b) * 0.55f + 3f);
                side = Mathf.Sign((b - a).x == 0f ? 1f : (b - a).x);
                followTarget = target;
            }
            else if (impact.HasValue)
            {
                // 2026-12-20 (Marcus): golpe/magia mirados no campo — enquadra quem age E o ponto onde atinge.
                // Antes o close seguia só o corpo de quem age e o impacto caía fora da tela.
                point = impact.Value;
                size = Mathf.Max(size, Vector3.Distance(a, point) * 0.55f + 3f);
                side = Mathf.Sign((point - a).x == 0f ? 1f : (point - a).x);
                hasPoint = true;
            }
            else { if (_camActor != actor) _camYawFlip = -_camYawFlip; side = _camYawFlip; }   // o mesmo personagem de novo: não balança de lado
            _camActor = actor;
            // 2026-12-20 (Marcus): a câmera fica presa no corpo de quem age (e no alvo/ponto de impacto), não no ponto onde a ação começou.
            _camCtrl.ActionFollow(actor.transform, followTarget != null ? followTarget.transform : null, point, hasPoint, size, closeUp, T.actionCamYaw * side);
            // Andada (2026-12-24): a câmera acompanha andando junto. Parar o jogo para ela chegar congelava o corpo no meio da corrida.
            if (!wait || _camCtrl.ActionSettled) yield break;
            CombatTimeline.Step("camera", "Câmera", actor.unitName, _globalTick);
            var slow = SlowMotion.Begin(Mathf.Clamp(T.actionCamSlowMo, 0.05f, 1f));
            float waited = 0f;
            while (!_camCtrl.ActionSettled && waited < T.actionCamMaxWait) { waited += Time.unscaledDeltaTime; yield return null; }
            SlowMotion.End(slow);
            CombatTimeline.EndGroup("camera");
        }

        /// <summary>Centro em mundo da célula (a câmera só usa x/z).</summary>
        private Vector3 CellWorld(Vector2Int cell) => _grid.CellToWorld(cell) + _grid.positionOffset;

        /// <summary>
        /// 2026-12-25: a câmera não segura mais o golpe — ela chega durante o preparo (o impacto só vem na metade da animação).
        /// Câmera de ação de um golpe: segue quem age e onde o golpe atinge — a unidade-alvo, ou a célula mirada
        /// (mira livre e golpe cortado para o alcance máximo). 2026-12-20 (Marcus): o ataque ocorria fora da tela.
        /// </summary>
        private IEnumerator ActionCamForAttack(Unit actor, PlannedAttack atk)
        {
            var conv = AttackResolver.ClampIfOutOfRange(actor, atk);   // mesma conversão do ResolveAttackSlot, sem log
            if (conv.Mode == AttackMode.Unit && conv.TargetUnit != null && !conv.TargetUnit.IsDead)
                yield return ActionCam(actor, conv.TargetUnit, true, wait: false);
            else if (conv.Mode == AttackMode.Tile)
                yield return ActionCam(actor, null, true, CellWorld(conv.TargetTile), wait: false);
            else
            {
                var t = AttackResolver.FindTargetInRange(actor, _units);
                if (t != null) yield return ActionCam(actor, t, true, wait: false);
                else yield return ActionCam(actor, null, true, wait: false);
            }
        }

        /// <summary>Câmera de ação de uma magia: segue quem conjura e o alvo, ou o centro de onde a magia pega (mirada no campo).</summary>
        private IEnumerator ActionCamForSpell(Unit caster, PlannedSpell sp)
        {
            bool wait = _camActor != caster;   // a câmera já está em quem conjura: emenda sem parar (2026-12-25)
            if (sp.TargetUnit != caster && SpellResolver.LockedInReach(caster, sp))   // fugiu do alcance: mostra onde a magia cai
            {
                yield return ActionCam(caster, sp.TargetUnit, true, wait: wait);
                yield break;
            }
            var s = sp.Def;
            Vector2Int c;
            if (s != null && s.effect == SpellEffect.Barrier)
            {   // Muralha: o meio dos blocos que sobem, ou da parede usada de novo
                var at = WallPlan.Reuses(sp.WallAct) ? SpellResolver.CellsAt(SpellResolver.WallsOf(_grid, sp.WallId)) : WallPlan.PiecesOf(sp.WallAct, sp.Pieces, sp.TargetTile);
                c = Vector2Int.zero; foreach (var p in at) c += p; c = at.Count > 0 ? new Vector2Int(c.x / at.Count + SpellResolver.WallSize / 2, c.y / at.Count + SpellResolver.WallSize / 2) : caster.anchor;
            }
            else c = SpellResolver.AimCenter(caster, sp);
            if (s != null && s.effect == SpellEffect.Teleport && SpellResolver.WindLanding(caster, sp, _units, _grid) is Vector2Int land) c = land + new Vector2Int(caster.stats.Footprint / 2, caster.stats.Footprint / 2);   // onde ele cai de verdade
            yield return ActionCam(caster, null, false, CellWorld(c), wait);
        }

        /// <summary>Nomes para o log de tempos.</summary>
        private static string TimelineNames(List<Unit> us)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var u in us) { if (u == null) continue; if (sb.Length > 0) sb.Append(", "); sb.Append(u.unitName); }
            return sb.ToString();
        }

        /// <summary>O que vem depois de reagir: golpe de oportunidade de quem está perto, e a esquiva anda.</summary>
        private IEnumerator AfterReaction(Unit reactor, ReactionKind applied, Unit trigger, List<Vector2Int> dodgeCells)
        {
            if (reactor == null || applied == ReactionKind.None || applied == ReactionKind.CounterAttack || applied == ReactionKind.HitAgain) yield break;
            // Quem provocou a reação (o atacante) já está golpeando: não pune a própria vítima no mesmo tick.
            // 2026-11-30 (Marcus): reagir não provoca mais golpe de oportunidade.
            if (reactor.counterInterrupted)
            {
                // O golpe cortou a reação: ela não acontece (a Stamina já foi).
                reactor.counterInterrupted = false;
                reactor.dodgeReactTiles = 0; reactor.blockFlat = 0;
                if (applied == ReactionKind.Intercept) _interceptedBy = null;
                _hud.LogAction($"<color=#a82c2c>✕</color> {reactor.unitName}: a reação foi cortada", reactor);
                yield break;
            }
            if (applied == ReactionKind.Dodge && !reactor.IsDead)
                yield return DodgeMove(reactor, dodgeCells, trigger);
        }

        /// <summary>
        /// Esquivar (2026-11-13): sai andando 1 + AGI/5 tiles para o tile livre que deixa menos do corpo
        /// dentro da forma do golpe (empate: o mais perto). Sem forma (magia de alvo único), se afasta de
        /// quem lançou e a esquiva tira tiles pela AGI, como antes.
        /// </summary>
        private IEnumerator DodgeMove(Unit u, List<Vector2Int> cells, Unit from)
        {
            int n = DodgeMoveTiles(u) + u.autoDodgeExtraTiles;   // Esquiva perfeita: AGI+DEX somam à distância (2026-12-04)
            u.autoDodgeExtraTiles = 0;
            int fp = u.stats.Footprint;
            var blockers = new List<Unit>();
            foreach (var o in _units) if (o != u && !o.IsDead) blockers.Add(o);
            // Em cima da Muralha, de uma crista ou de um objeto a esquiva também pode pular para fora (os mesmos lugares da andada); no chão, tudo como antes.
            var reach = _grid.OnTop(u.anchor, fp) ? new List<Vector2Int>(_grid.GetReachableAnchorDistances(u.anchor, n, fp, blockers).Keys) : _grid.GetReachableAnchors(u.anchor, n, fp, blockers);
            if (!reach.Contains(u.anchor)) reach.Add(u.anchor);
            Vector2Int best = u.anchor; int bestIn = int.MaxValue, bestD = int.MaxValue, bestFar = int.MinValue;
            foreach (var a in reach)
            {
                int inside = cells != null ? AttackShape.TilesOn(cells, a, fp) : 0;
                int d = Mathf.Abs(a.x - u.anchor.x) + Mathf.Abs(a.y - u.anchor.y);
                int far = from != null ? GridManager.FootprintGap(a, fp, from.anchor, from.stats.Footprint) : 0;
                bool better = cells != null
                    ? (inside < bestIn || (inside == bestIn && (d < bestD || (d == bestD && (a.y < best.y || (a.y == best.y && a.x < best.x))))))
                    : (far > bestFar || (far == bestFar && (d < bestD || (d == bestD && (a.y < best.y || (a.y == best.y && a.x < best.x))))));
                if (better) { best = a; bestIn = inside; bestD = d; bestFar = far; }
            }
            // Nada tira menos do corpo da forma? Ainda assim pula: o mais longe de quem ataca (2026-11-29).
            if (best == u.anchor && from != null)
            {
                int bestFar2 = GridManager.FootprintGap(u.anchor, fp, from.anchor, from.stats.Footprint);
                foreach (var a in reach)
                {
                    int far = GridManager.FootprintGap(a, fp, from.anchor, from.stats.Footprint);
                    if (far > bestFar2 || (far == bestFar2 && best != u.anchor && (a.y < best.y || (a.y == best.y && a.x < best.x)))) { bestFar2 = far; best = a; }
                }
            }
            if (cells != null) u.dodgeReactTiles = 0;    // contra a forma, quem decide é onde ele parou
            if (best == u.anchor) yield break;
            _hud.LogAction($"<color=#2456a8>↯</color> {u.unitName} esquiva para ({best.x},{best.y})", u);
            // Dano primeiro (2026-11-14): a posição lógica muda já (o golpe é calculado de lá), mas o corpo
            // fica parado; depois do dano, PlayPendingDodges anima o passo 2× mais rápido.
            _pendingDodges.Add((u, u.anchor));
            u.anchor = best;
        }

        /// <summary>
        /// Esquiva perfeita contra arma: gasta uma carga e move o corpo ANTES do golpe, como o Esquivar.
        /// Anda até AGI+DEX (nunca menos que o Esquivar). O Olho certeiro não deixa; o Teleguiado erra e refaz o tiro (2026-12-07).
        /// </summary>
        private void PerfectPreDodge(Unit t, Unit attacker, List<Vector2Int> shape)
        {
            if (t == null || t.IsDead || t.perfectDodges <= 0 || !t.IsHostileTo(attacker)) return;
            if (attacker.trueAimCrit > 0f) return;
            t.perfectDodges--;
            t.perfectDodged = true;
            _hud.LogAction($"<color=#2456a8>↯</color> {t.unitName}: esquiva perfeita", t);
            BattleFeedback.Status(t, "Esquiva perfeita", ElementInfo.Color(SpellElement.Water));
            t.PlayReactionAnim(ReactionKind.Dodge);
            t.autoDodgeExtraTiles = Mathf.Max(0, Mathf.FloorToInt(t.stats.AGI + t.stats.DEX) - DodgeMoveTiles(t));
            StartDodgeMove(t, shape, attacker);
        }

        private void StartDodgeMove(Unit u, List<Vector2Int> cells, Unit from)
        {
            var move = DodgeMove(u, cells, from);
            while (move.MoveNext()) { }   // DodgeMove só muda a posição lógica; não espera quadro nenhum
        }

        private static bool EscapedPerfectly(Unit u, List<Vector2Int> shape) =>
            u.perfectDodged && AttackShape.TilesOn(shape, u.anchor, u.stats.Footprint) == 0;

        /// <summary>Esquiva perfeita: as esquivas automáticas pendentes andam agora (2026-12-04). Roda antes do Hit Again (2026-12-06).</summary>
        private IEnumerator PlayAutoDodges(ICollection<Unit> only = null)
        {
            for (int i = 0; i < AttackResolver.PendingAutoDodges.Count;)
            {
                var (dt, da) = AttackResolver.PendingAutoDodges[i];
                if (only != null && !only.Contains(dt)) { i++; continue; }
                AttackResolver.PendingAutoDodges.RemoveAt(i);
                if (dt == null || dt.IsDead) continue;
                _hud.LogAction($"<color=#2456a8>↯</color> {dt.unitName}: esquiva perfeita", dt);
                BattleFeedback.Status(dt, "Esquiva perfeita", ElementInfo.Color(SpellElement.Water));
                dt.autoDodgeExtraTiles = Mathf.RoundToInt((dt.stats.AGI + dt.stats.DEX) / 4f);   // 1 tile a cada 4 pontos de AGI+DEX
                yield return DodgeMove(dt, null, da);
            }
            yield return PlayPendingDodges(only);
        }

        /// <summary>Esquivas que já valeram no dano e ainda não andaram na tela.</summary>
        private readonly List<(Unit u, Vector2Int from)> _pendingDodges = new List<(Unit, Vector2Int)>();
        public const float DodgeAnimSpeed = 2f;

        /// <summary>Golpe físico: a esquiva anda antes do impacto e mostra a parte do corpo que saiu da forma.</summary>
        private IEnumerator PlayDodgesBeforeImpact(List<Vector2Int> shape)
        {
            if (_pendingDodges.Count == 0) yield break;
            var shapeSet = new HashSet<Vector2Int>(shape);
            foreach (var (u, from) in _pendingDodges)
            {
                if (u == null || u.IsDead) continue;
                var left = new List<Vector2Int>();
                int fp = u.stats.Footprint;
                foreach (var c in GridManager.FootprintCellsOf(from, fp))
                    if (shapeSet.Contains(c) && !GridManager.InFootprint(u.anchor, fp, c)) left.Add(c);
                ActionFx.GroundFlash(_grid, left, new Color(0.35f, 0.75f, 1f), 1.0f, 0.85f, _grid.BodyLift(from, fp));   // a regra já o tirou dali; o corpo ainda está
                BattleFeedback.Status(u, left.Count > 0 ? $"Esquivou {left.Count} sub-tile{(left.Count == 1 ? "" : "s")}" : "Esquivou", new Color(0.55f, 0.85f, 1f));
            }
            yield return PlayPendingDodges();
        }

        /// <summary>Depois do dano: quem esquivou anda até o tile novo, todos juntos, 2× mais rápido.</summary>
        private IEnumerator PlayPendingDodges(ICollection<Unit> only = null)
        {
            if (_pendingDodges.Count == 0) yield break;
            var list = new List<(Unit u, Vector2Int from)>();
            for (int i = 0; i < _pendingDodges.Count; i++)
                if (only == null || only.Contains(_pendingDodges[i].u)) list.Add(_pendingDodges[i]);
            if (list.Count == 0) yield break;
            if (only == null) _pendingDodges.Clear();
            else _pendingDodges.RemoveAll(d => only.Contains(d.u));
            // 2026-12-07 (Marcus): pequena câmera lenta até a esquiva terminar.
            var slow = _together ? null : SlowMotion.Begin(Mathf.Clamp(Tuning.Get().dodgeSlowMo, 0.01f, 1f));
            var running = new List<Coroutine>();
            foreach (var (u, from) in list)
                if (u != null && !u.IsDead) running.Add(u.StartCoroutine(u.AnimateMoveFrom(from, DodgeAnimSpeed)));
            foreach (var c in running) yield return c;
            SlowMotion.End(slow);
        }

        /// <summary>
        /// Tira de <paramref name="moves"/> e devolve as andadas que resolvem antes de magias e ataques do tick:
        /// quem anda tem AGI maior que a de TODOS os inimigos que atacam ou conjuram neste tick. Sem ameaça,
        /// a andada fica na ordem normal. Determinístico (só lê o estado), igual em toda máquina.
        /// </summary>
        public static List<(Unit u, Vector2Int dest, bool incr)> SplitEarlyMoves(
            List<(Unit u, Vector2Int dest, bool incr)> moves, List<Unit> attackers, List<Unit> casters)
        {
            var early = new List<(Unit u, Vector2Int dest, bool incr)>();
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                var mover = moves[i].u;
                float threat = float.MinValue; bool any = false;
                foreach (var list in new[] { attackers, casters })
                    foreach (var a in list)
                        if (a != null && !a.IsDead && a.IsHostileTo(mover)) { any = true; threat = Mathf.Max(threat, a.stats.AGI); }
                if (any && mover.stats.AGI > threat) { early.Insert(0, moves[i]); moves.RemoveAt(i); }
            }
            return early;
        }

        public static int DodgeMoveTiles(Unit u) =>
            // 2026-11-29: em sub-tiles (×3 — a fórmula era da escala de tile cheio e andava só 1 sub-tile).
            Mathf.Max(1, 1 + Mathf.FloorToInt(u.stats.AGI / Mathf.Max(1f, Tuning.Get().dodgeAgiPerMoveTile))
                         - u.stats.OverWeight + (Equipment.HasEffect(u, ItemEffect.LightFeet) ? 1 : 0) + (u.perfectRounds > 0 ? u.flowDodgeBonus : 0)) * 3;   // Correnteza (Esquiva perfeita ativa)

        private ReactionKind _lastApplied;
        private bool _reactionApplied;

        /// <summary>Prevê se o ataque vai causar dano (há alvo válido dentro do alcance).</summary>
        private bool WillAttackHit(Unit u, PlannedAttack atk) => AttackResolver.WillHit(u, atk, _units);


        private Vector2Int? HitAnchorFromMouse()
        {
            if (!PointerInput.Available) return null;
            Vector2 screen = PointerInput.Position;
            var world = RaycastGround(screen);
            var cell = _grid.WorldToCell(world);
            int fp = _playerUnit != null ? _playerUnit.stats.Footprint : AttributeStats.DefaultFootprint;
            int off = (fp - 1) / 2;   // cursor no centro do footprint (3x3 → -1; 1x1 → 0)
            return new Vector2Int(cell.x - off, cell.y - off);
        }

        private Vector3 RaycastGround(Vector2 screenPos)
        {
            // Migração XY→XZ (2026-07-20): raycast no plano y=0 (ScreenToGround),
            // NÃO ScreenToWorldPoint (2D, plano Z=0 que não existe mais).
            Vector3 world;
            if (!_grid.ScreenToGround(_cam, screenPos, out world)) world = Vector3.zero;
            return world;
        }

        /// <summary>
        /// Golpe de oportunidade na BORDA do alcance (2026-12-03, Marcus): antes de o anchor entrar em
        /// <paramref name="next"/>, se esse passo tira a unidade do alcance de um inimigo, o golpe sai com ela
        /// ainda na última célula dentro dele — o relógio da andada para durante a reação. Acertou: ela para ali e
        /// o resto da andada vai para o tick seguinte (não provoca de novo nele). Quem só se aproxima não provoca.
        /// </summary>
        /// <summary>
        /// Rota (BFS: corpo, prop, parede, altura/rampas) de <paramref name="from"/> até <paramref name="dest"/>
        /// desviando das células das Muralhas vivas. null = inalcançável dentro de <paramref name="maxSteps"/> (0 = sem limite).
        /// </summary>
        private List<Vector2Int> RouteAvoidingBarrier(Vector2Int from, Vector2Int dest, int fp, int maxSteps = 0, bool strict = false)
        {
            if (_grid == null) return null;
            return strict ? _grid.GetRoute(from, dest, fp, maxSteps) : _grid.GetMoveRoute(from, dest, fp, maxSteps);   // a Muralha já é terreno (GridManager.Walls)
        }

        private const float SqueezeMaxSeconds = 4f;
        /// <summary>
        /// Espremer (só desenho): as células normais andam no ritmo de sempre; cada célula do vão leva pelo menos
        /// WalkClock.SqueezeSlow vezes isso, e o tick extra de cada vão é gasto inteiro dentro dele. Devolve a duração
        /// total (0 = sem vão).
        /// </summary>
        private float SqueezeWalkTimes(Unit u, Walker w)
        {
            int fp = u.stats.Footprint;
            if (_grid == null || fp < 2 || !_grid.SqueezeOn || w.Cells == null || w.Cells.Count == 0) return 0f;
            int n = w.Cells.Count, nGap = 0;
            var sq = new bool[n]; var tight = _grid.SqueezedOn(w.From, fp);   // quem desce de um alto não está espremido
            for (int i = 0; i < n; i++)
            {
                sq[i] = tight(w.Cells[i]) || (i > 0 && tight(w.Cells[i - 1]));
                if (sq[i]) nGap++;
            }
            if (nGap == 0) return 0f;
            int gaps = SqueezeRule.CountGaps(w.Cells, tight);
            int nNormal = n - nGap;
            var T = Tuning.Get();
            float tN = nNormal > 0 ? u.WalkDuration(nNormal) / nNormal : Mathf.Max(0.05f, T.walkSecondsPerTile);
            float tG = Mathf.Max(WalkClock.SqueezeSlow * tN, Mathf.Max(1, gaps) * u.StepDuration() / nGap);
            w.SegTime = new float[n];
            float total = 0f;
            for (int i = 0; i < n; i++) { w.SegTime[i] = sq[i] ? tG : tN; total += w.SegTime[i]; }
            // Vão comprido chegava a 9 s (2026-12-25): a andada inteira cabe em SqueezeMaxSeconds, com as mesmas proporções.
            if (total > SqueezeMaxSeconds) { float f = SqueezeMaxSeconds / total; for (int i = 0; i < n; i++) w.SegTime[i] *= f; total = SqueezeMaxSeconds; }
            return total;
        }

        /// <summary>
        /// Espremer: um corpo só PARA num encaixe inteiro. Se o golpe de oportunidade (ou outro corte) o deixou dentro de um
        /// vão, ele volta ao último encaixe inteiro da rota (ou à partida). Espelho: SimExecutor.SettleFull.
        /// </summary>
        private void SettleOnFullAnchor(Walker w)
        {
            var u = w.U;
            if (u == null || u.IsDead || _grid == null || w.Pushed || w.AnchorOnly || w.Cells == null) return;
            int fp = u.stats.Footprint;
            if (_grid.Stands(u.anchor, fp)) return;
            int at = w.Cells.IndexOf(u.anchor);
            var to = w.From;
            for (int i = at - 1; i >= 0; i--)
                if (_grid.Stands(w.Cells[i], fp)) { to = w.Cells[i]; break; }
            u.TeleportTo(to);
            _hud.LogAction($"<color=#8f5a0c>↩</color> {u.unitName} não cabe onde parou: volta ao último ponto inteiro", u);
        }

        /// <summary>A rota (desviando da Muralha se preciso) até <paramref name="dest"/> não existe?</summary>
        private bool RouteBlockedByBarrier(Unit u, Vector2Int dest)
        {
            if (_grid == null || !_grid.AnyWall) return false;
            if (BeastAI.Controls(u)) return false;   // a fera não perde a ação: LimitOverlap a leva para mais perto
            return RouteAvoidingBarrier(u.anchor, dest, u.stats.Footprint, WalkRoute.Limit(Mathf.Max(1, u.EffectiveMoveStep), u.stats.Footprint)) == null;   // o mesmo limite da andada de verdade
        }

        /// <summary>A andada inteira (partida e todas as células) fica dentro da metade do alcance de <paramref name="e"/>.</summary>
        private bool PathStaysInReach(Walker w, Unit e)
        {
            // 2026-12-04 (Marcus: "deveria ser metade do alcance de ataque, está muito frequente"): o golpe na hora só
            // vale quando a andada inteira fica na METADE mais perto do alcance de ataque. Saindo do alcance inteiro,
            // continua valendo o golpe na borda (BorderStrike).
            // 2026-12-27: em cada célula vale o alcance até ELA, com o terreno alto.
            int fp = w.U.stats.Footprint;
            bool In(Vector2Int a) => GridManager.FootprintGap(a, fp, e.anchor, e.stats.Footprint) <= Mathf.Max(1, e.OpportunityRangeTo(a, fp) / 2);
            if (!In(w.From)) return false;
            foreach (var c in w.Cells) if (!In(c)) return false;
            return true;
        }

        private IEnumerator BorderStrike(Walker w, Vector2Int next)
        {
            if (w.Pushed) yield break;
            var u = w.U;
            if (u == null || u.IsDead || u.provokeImmuneTick == _globalTick || _provokedThisTick.Contains(u)) yield break;
            var here = CounterCandidates(u, u.anchor, null);
            if (here.Count == 0) yield break;
            int fp = u.stats.Footprint;
            var leaving = here.FindAll(e => HighGround.Leaves(GridManager.FootprintGap(u.anchor, fp, e.anchor, e.stats.Footprint), e.OpportunityRangeTo(u.anchor, fp),
                                                              GridManager.FootprintGap(next, fp, e.anchor, e.stats.Footprint), e.OpportunityRangeTo(next, fp)));
            if (leaving.Count == 0) yield break;
            u.SnapToAnchor();   // o golpe acerta o corpo onde a regra está (ele estava até meia célula à frente)
            yield return Provoke(u, "saiu do alcance", null, null, leaving);
            if (!u.counterInterrupted || u.IsDead) yield break;
            u.counterInterrupted = false;
            w.Stopped = true;
            int d = Mathf.Max(1, TickRules.Duration(u, ActionType.Move, w.Incr));
            u.DelayAction(new QueuedAction { Type = ActionType.Move, Dest = w.Dest, IsBonus = w.Incr, Duration = d, Elapsed = d - 1 }, _globalTick);
            u.provokeImmuneTick = _globalTick + 1;
            _hud.LogAction($"<color=#8f5a0c>↷</color> {u.unitName}: parou na borda do alcance — o resto da andada vai para o próxima ação", u);
            BattleFeedback.Status(u, "Atrasado", new Color(1f, 0.70f, 0.35f));
        }

        // ── REAÇÕES (Ações Bônus rework) ──
        // Estado da reação em espera (preenchido por WaitReaction, consumido pelo HUD/RPC).
        private ReactionKind _pendingReactionChoice = ReactionKind.None;
        private bool _reactionResolved;

        // ── Janela de reação sincronizada (2026-11-13) ──
        private int _reactSeq, _reactClosedSeq;
        private readonly HashSet<int> _reactTimedOut = new HashSet<int>();
        private readonly List<(int seq, uint unit, int kind)> _reactChoices = new List<(int, uint, int)>();
        private Unit _lastReactor;

        public void BufferReaction(int seq, uint unitId, int kind) => _reactChoices.Add((seq, unitId, kind));
        public void OnReactionWindowClosed(int seq, bool timedOut)
        {
            _reactClosedSeq = Mathf.Max(_reactClosedSeq, seq);
            if (timedOut) _reactTimedOut.Add(seq);
        }

        /// <summary>
        /// Pergunta a reação a quem pode reagir (uma ou várias unidades). Feras decidem sozinhas; no solo
        /// a janela é local; em rede o anfitrião abre e fecha a janela para todos e só vale a escolha que
        /// ele repassar — a primeira que chegar (contra-atacar/interpor com vários candidatos). Se o tempo
        /// acabar, vale a reação padrão marcada no plano. Resultado em _lastReactor/_lastApplied.
        /// </summary>
        private IEnumerator AskReaction(List<(Unit u, List<ReactionKind> opts)> cands, Unit trigger)
        {
            _lastApplied = ReactionKind.None; _lastReactor = null; _reactionApplied = false;
            _hitAgainAim = null;
            var list = new List<(Unit u, List<ReactionKind> opts)>();
            foreach (var (u, o) in cands)
            {
                if (u == null || u.IsDead || o == null) continue;
                var ok = o.FindAll(k => u.CanReact(k));          // só o que a Stamina e o limite do round pagam
                if (ok.Count > 0) list.Add((u, ok));
            }
            if (list.Count == 0) yield break;

            // Reações v2 (2026-11-29): deixa claro quem escolhe (chão branco + "ESCOLHE") e quem
            // é o alvo (vermelho se é inimigo de quem reage, azul se aliado + "ALVO").
            // Batalha dos exércitos: dezenas de reações por round. Sem janela nem destaque (piscavam a tela); fica o nome da reação (2026-12-25).
            bool crowd = ArmyScenario.Running;
            var spot = crowd ? null : ReactionSpotlight(list, trigger); _spotLabels = spot;
            var T = Tuning.Get();
            var slow = SlowMotion.Begin(Mathf.Clamp(T.reactionSlowMo, 0.01f, 1f));   // câmera lenta enquanto escolhe
            if (!crowd) Music(MusicState.ReacaoInicio);   // sem janela, a música não abafa

            // Tela de reação v3 (2026-11-29): a tela abre para TODOS. A IA "passa o mouse" pelas opções
            // e para na escolhida (igual em toda máquina: a escolha é determinística, o hover é só visual).
            // 2026-12-05: se uma unidade do jogador pode reagir, ela escolhe primeiro — antes a IA
            // (fera/aliado) podia interpor e consumir a janela sem o jogador ser perguntado.
            // A condição precisa ser IGUAL em todas as máquinas (o host abre a janela para todos).
            bool hasPlayerCand = list.Exists(e => !BeastAI.Controls(e.u)
                && (RuntimeMultiplayerSession.IsMultiplayer || e.u == _playerUnit));
            foreach (var (u, o) in list)
                if (!(hasPlayerCand && BeastAI.Controls(u))
                    && (BeastAI.Controls(u) || (!RuntimeMultiplayerSession.IsMultiplayer && u.team == Team.Enemy)))
                {
                    var k = AutoPickReaction(u, o);
                    // Hit Again da fera (2026-12-30): só se o re-golpe pega alguém. Antes a mira ia para o ponto vazio do erro, ou para onde o alvo
                    // já tinha saído, e a fera gastava a reação à toa. Sem mira boa, ela não reage. Determinístico: só estado de regra.
                    Vector2Int? autoAim = null;
                    if (k == ReactionKind.HitAgain) { autoAim = AutoHitAgainAim(u); if (!autoAim.HasValue) k = ReactionKind.None; }
                    if (!crowd)
                    {
                        float beat = Mathf.Max(0.5f, T.reactionAiBeat);
                        _hud.ShowReactionMenu(u, trigger, o, beat, null, interactive: false);
                        yield return AiHover(o, k, beat);
                        _hud.HideReactionMenu(); _hud.UpdateBonusTimer(0f);
                    }
                    SlowMotion.End(slow); Music(MusicState.ReacaoFim);
                    if (k == ReactionKind.HitAgain) _hitAgainAim = autoAim;
                    DoApply(u, k, trigger);
                    ShowReactionChoice(u, k);
                    EndSpotlight(spot);
                    yield break;
                }

            float time = Mathf.Max(1f, T.reactionChoiceTime);
            var sync = LockstepBattleSync.Instance;
            bool mp = RuntimeMultiplayerSession.IsMultiplayer && sync != null;

            if (RuntimeMultiplayerSession.IsMultiplayer && sync == null)
            {
                SlowMotion.End(slow); Music(MusicState.ReacaoFim); EndSpotlight(spot);
                yield break;   // rede sem a sincronização (testes, queda): sem janela, ninguém reage
            }
            if (!mp)
            {
                // Solo: a unidade do jogador escolhe (se houver), senão a primeira da lista.
                var entry = list.Find(e => IsLocalUnit(e.u));
                var (me, myOpts) = entry.u != null ? entry : list[0];
                ReactionKind pick = ReactionKind.None; bool done = false, aiming = false; int aimFrom = 0;
                _hud.ShowReactionMenu(me, trigger, myOpts, time, k =>
                {
                    if (k == ReactionKind.HitAgain) { aiming = true; aimFrom = Time.frameCount; _hud.ShowReactionAimHint(me); }
                    else { pick = k; done = true; }
                });
                var marks = new List<GameObject>(); Vector2Int? lastCell = null;
                float t = time;
                while (!done && t > 0f)
                {
                    t -= Time.unscaledDeltaTime; _hud.UpdateBonusTimer(t);
                    if (aiming && Time.frameCount > aimFrom && AimStep(me, marks, ref lastCell, out var clicked))
                    { pick = ReactionKind.HitAgain; _hitAgainAim = clicked; done = true; }
                    yield return null;
                }
                ActionFx.ClearMarks(marks);
                if (!done && aiming) { pick = ReactionKind.HitAgain; _hitAgainAim = HitAgainFallback(); }
                _hud.HideReactionMenu(); _hud.UpdateBonusTimer(0f);
                SlowMotion.End(slow); Music(MusicState.ReacaoFim);
                if (pick != ReactionKind.None) DoApply(me, pick, trigger);
                ShowReactionChoice(me, pick);
                EndSpotlight(spot);
                yield break;
            }

            int seq = ++_reactSeq;
            _curReactSeq = seq;
            if (Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsServer)
            {
                var ids = new List<uint>();
                foreach (var (u, _) in list) ids.Add(UnitRegistry.GetId(u));
                sync.HostOpenReactionWindow(seq, time, ids);
            }
            Unit mine = null; List<ReactionKind> mineOpts = null;
            // Feras nunca escolhem pela janela (decidem sozinhas quando não há humano candidato).
            foreach (var (u, o) in list) if (IsLocalUnit(u) && !BeastAI.Controls(u)) { mine = u; mineOpts = o; break; }
            _curReactLocalChooser = mine != null;
            bool picked = false, mAiming = false; int mAimFrom = 0;
            void Submit(ReactionKind k, Vector2Int? aim)
            {
                if (picked) return; picked = true;
                sync.SubmitReactionChoiceServerRpc(seq, UnitRegistry.GetId(mine), PackReaction(k, aim));
                _hud.HideReactionMenu();
            }
            if (mine != null)
                _hud.ShowReactionMenu(mine, trigger, mineOpts, time, k =>
                {
                    if (picked) return;
                    if (k == ReactionKind.HitAgain) { mAiming = true; mAimFrom = Time.frameCount; _hud.ShowReactionAimHint(mine); }
                    else Submit(k, null);
                }, interactive: true, onHover: i => sync.SubmitReactionHoverServerRpc(seq, UnitRegistry.GetId(mine), i));
            else
                _hud.ShowReactionMenu(list[0].u, trigger, list[0].opts, time, null, interactive: false);   // todos veem a tela
            var mMarks = new List<GameObject>(); Vector2Int? mLast = null; _reactMarks.Add(mMarks);
            float left = time, guard = time + 8f;
            while (_reactClosedSeq < seq && guard > 0f)
            {
                left -= Time.unscaledDeltaTime; guard -= Time.unscaledDeltaTime;
                _hud.UpdateBonusTimer(Mathf.Max(0f, left));
                if (mine != null && !picked && mAiming)
                {
                    if (Time.frameCount > mAimFrom && AimStep(mine, mMarks, ref mLast, out var clicked)) Submit(ReactionKind.HitAgain, clicked);
                    else if (left < 0.4f) Submit(ReactionKind.HitAgain, HitAgainFallback());   // tempo acabando: sai no alvo
                }
                yield return null;
            }
            ActionFx.ClearMarks(mMarks); _reactMarks.Remove(mMarks);
            _hud.HideReactionMenu(); _hud.UpdateBonusTimer(0f);
            SlowMotion.End(slow); Music(MusicState.ReacaoFim);
            _curReactSeq = 0; _curReactLocalChooser = false;

            // Aplica o que o anfitrião repassou (igual em todas as máquinas).
            int ci = _reactChoices.FindIndex(c => c.seq == seq);
            if (ci >= 0)
            {
                var c = _reactChoices[ci];
                var ru = UnitRegistry.Get(c.unit);
                var ck = UnpackReaction(c.kind, out var cAim);
                bool applied = false;
                foreach (var (u, o) in list)
                    if (u == ru && o.Contains(ck))
                    {
                        if (ck == ReactionKind.HitAgain) _hitAgainAim = cAim ?? HitAgainFallback();
                        DoApply(u, ck, trigger); ShowReactionChoice(u, ck); applied = true; break;
                    }
                if (!applied) ShowReactionChoice(list[0].u, ReactionKind.None);
            }
            else ShowReactionChoice(list[0].u, ReactionKind.None);   // tempo acabou: ninguém reage (sem reação padrão)
            EndSpotlight(spot);
            _reactChoices.RemoveAll(c => c.seq <= seq);
            _reactTimedOut.Remove(seq);
        }

        // ── Tela de reação v3 + Hit Again (2026-11-29) ──
        private int _curReactSeq; private bool _curReactLocalChooser;
        private Vector2Int? _hitAgainAim;   // célula escolhida para o Hit Again
        private Vector2Int? _hitAgainEmptyAim;
        private Unit _hitAgainTarget;       // quem escapou do golpe (mira padrão)

        /// <summary>Hover do jogador que escolhe, vindo da rede: destaca a opção para quem só assiste.</summary>
        public void OnReactionHover(int seq, uint unitId, int index)
        {
            if (seq == _curReactSeq && !_curReactLocalChooser) _hud.SetReactionHover(index);
        }

        /// <summary>
        /// Mira do Hit Again de quem não clica (fera ou inimigo da IA). Golpe: <see cref="AttackResolver.AutoHitAgainAim"/>. Re-lançamento de magia (Teleguiado):
        /// a mira de sempre (<see cref="SpellAgainAim"/>) se ela cabe em DEX+INT do ponto do erro e a área pega um inimigo; senão o meio ou a célula mais perto
        /// do corpo de outro inimigo que caiba, o mais perto do ponto do erro. null = não pega ninguém: a fera não reage.
        /// </summary>
        private Vector2Int? AutoHitAgainAim(Unit u)
        {
            if (u == null || u.IsDead) return null;
            if (!_reAimSpell.HasValue) return AttackResolver.AutoHitAgainAim(u, _hitAgainTarget, _units);
            var sp = _reAimSpell.Value; var origin = _reAimOrigin; int reach = Mathf.Max(1, Mathf.RoundToInt(u.stats.DEX + u.stats.INT));
            bool Lands(Vector2Int aim)
            {
                if (GridManager.FootprintGap(origin, 1, aim, 1) > reach) return false;
                var cells = SpellResolver.PreviewCells(u, WithTarget(u, sp, aim));
                foreach (var h in _units)
                    if (h != null && h != u && !h.IsDead && h.IsHostileTo(u))
                        foreach (var c in cells) if (GridManager.FootprintsOverlap(h.anchor, h.stats.Footprint, c, 1)) return true;
                return false;
            }
            if (_hitAgainEmptyAim is Vector2Int first && Lands(first)) return first;
            Vector2Int? best = null; int bestGap = int.MaxValue;
            var foes = _units.FindAll(h => h != null && h != u && !h.IsDead && h.IsHostileTo(u));
            foes.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            foreach (var h in foes)
            {
                int fp = h.stats.Footprint; var mid = AttackShape.Center(h.anchor, fp);
                var near = new Vector2Int(Mathf.Clamp(origin.x, h.anchor.x, h.anchor.x + fp - 1), Mathf.Clamp(origin.y, h.anchor.y, h.anchor.y + fp - 1));
                foreach (var aim in new[] { mid, near })
                {
                    int gap = GridManager.FootprintGap(origin, 1, aim, 1);
                    if (gap >= bestGap || !Lands(aim)) continue;
                    best = aim; bestGap = gap;
                }
            }
            return best;
        }

        private Vector2Int HitAgainFallback() =>
            _hitAgainEmptyAim.HasValue ? _hitAgainEmptyAim.Value : _hitAgainTarget != null ? AttackShape.Center(_hitAgainTarget.anchor, _hitAgainTarget.stats.Footprint) : Vector2Int.zero;

        // Tipo + célula num int só (PlanWire/RPC já levam int): bits 0-7 tipo, 8-19 x+1, 20-30 y+1.
        public static int PackReaction(ReactionKind k, Vector2Int? aim) =>
            aim.HasValue ? ((int)k | ((aim.Value.x + 1) & 0xFFF) << 8 | ((aim.Value.y + 1) & 0x7FF) << 20) : (int)k;
        public static ReactionKind UnpackReaction(int v, out Vector2Int? aim)
        {
            int x = (v >> 8) & 0xFFF, y = (v >> 20) & 0x7FF;
            aim = (x > 0 && y > 0) ? new Vector2Int(x - 1, y - 1) : (Vector2Int?)null;
            return (ReactionKind)(v & 0xFF);
        }

        /// <summary>Um quadro da mira do Hit Again: pinta a forma sob o cursor; true no clique válido.</summary>
        /// <summary>Re-lançamento de magia (Teleguiado, 2026-12-04): a mira usa a área da magia e o alcance DEX+INT do ponto do erro.</summary>
        /// A célula clicada é o MEIO da magia, como na mira do planejamento (2026-12-27): antes ela era o canto do corpo, e a área saía 2 células fora do cursor.
        private static PlannedSpell WithTarget(Unit u, PlannedSpell p, Vector2Int cell) { int h = u.stats.Footprint / 2; p.TargetTile = cell - new Vector2Int(h, h); p.TargetUnit = null; return p; }

        /// <summary>Mira do re-lançamento quando ninguém clica: o meio do alvo da magia, ou a célula do corpo dele mais perto do ponto do erro; sem alvo, o próprio ponto.</summary>
        private static Vector2Int SpellAgainAim(Unit u, PlannedSpell p, Vector2Int origin)
        {
            var t = p.TargetUnit;
            if (t == null || t.IsDead || !t.IsHostileTo(u)) return origin;
            int fp = t.stats.Footprint, reach = Mathf.Max(1, Mathf.RoundToInt(u.stats.DEX + u.stats.INT)); var mid = AttackShape.Center(t.anchor, fp);
            return GridManager.FootprintGap(origin, 1, mid, 1) <= reach ? mid
                : new Vector2Int(Mathf.Clamp(origin.x, t.anchor.x, t.anchor.x + fp - 1), Mathf.Clamp(origin.y, t.anchor.y, t.anchor.y + fp - 1));
        }
        private PlannedSpell? _reAimSpell;
        private Vector2Int _reAimOrigin;

        private bool AimStep(Unit u, List<GameObject> marks, ref Vector2Int? lastCell, out Vector2Int clicked)
        {
            clicked = default;
            if (!PointerInput.Available || !_grid.ScreenToGround(_cam, PointerInput.Position, out var w)) return false;
            var cell = _grid.WorldToCell(w);
            bool spellAim = _reAimSpell.HasValue;
            bool inRange = spellAim
                ? GridManager.FootprintGap(_reAimOrigin, 1, cell, 1) <= Mathf.Max(1, Mathf.RoundToInt(u.stats.DEX + u.stats.INT))
                : u.teleguiadoOrigin.HasValue
                    // Teleguiado: o re-tiro parte do ponto do erro, com alcance DEX+INT (igual a AttackResolver.ResolveHitAgain).
                    ? GridManager.FootprintGap(u.teleguiadoOrigin.Value, u.stats.Footprint, cell, 1) <= Mathf.Max(1, Mathf.RoundToInt(u.stats.DEX + u.stats.INT))
                    : AttackResolver.CanAim(u, cell, _units);
            if (lastCell != cell)
            {
                lastCell = cell;
                ActionFx.ClearMarks(marks);
                var hitCol = spellAim && _reAimSpell.Value.Def != null ? ElementInfo.Color(_reAimSpell.Value.Def.PrimaryElement) : new Color(0.33f, 0.80f, 1f);
                var col = inRange ? new Color(hitCol.r, hitCol.g, hitCol.b, 0.6f) : new Color(0.6f, 0.6f, 0.6f, 0.35f);
                var shape = spellAim
                    ? SpellResolver.PreviewCells(u, WithTarget(u, _reAimSpell.Value, cell))   // a área da magia (2026-12-04)
                    : AttackResolver.CellsFor(u, cell);
                marks.AddRange(ActionFx.HoldMarks(_grid, shape, col));
            }
            if (inRange && PointerInput.ClickThisFrame) { clicked = cell; return true; }
            return false;
        }

        /// <summary>Hover da IA: passa pelas opções e para na escolhida (só visual, tempo real).</summary>
        private IEnumerator AiHover(List<ReactionKind> opts, ReactionKind pick, float total)
        {
            int target = pick == ReactionKind.None ? opts.Count : Mathf.Max(0, opts.IndexOf(pick));
            int n = opts.Count + 1;
            float wander = total * 0.6f, e = 0f; int idx = 0;
            float step = Mathf.Clamp(wander / Mathf.Max(2, n + 1), 0.25f, 0.6f), next = 0f;
            while (e < total)
            {
                if (e < wander) { if (e >= next) { _hud.SetReactionHover(idx % n); idx++; next += step; } }
                else _hud.SetReactionHover(target);
                _hud.UpdateBonusTimer(total - e);
                e += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        // ── Destaque da janela de reação (2026-11-29) ──
        private List<BattleLabel> ReactionSpotlight(List<(Unit u, List<ReactionKind> opts)> list, Unit trigger)
        {
            var labels = new List<BattleLabel>();
            float dur = Mathf.Max(Tuning.Get().reactionChoiceTime, Tuning.Get().reactionAiBeat) + 0.5f;
            foreach (var (u, _) in list)
            {
                ActionFx.GroundFlash(_grid, FootprintCells(u), Color.white, dur, 0.55f);
                labels.Add(BattleLabel.CreateTag(_cam, u.HeadWorld + Vector3.up * 0.6f, "ESCOLHE", Color.black, new Color32(255, 255, 255, 230)));
            }
            if (trigger != null && !trigger.IsDead)
            {
                bool hostile = list.Count > 0 && trigger.IsHostileTo(list[0].u);
                var c = hostile ? new Color(1f, 0.25f, 0.22f) : new Color(0.30f, 0.55f, 1f);
                ActionFx.GroundFlash(_grid, FootprintCells(trigger), c, dur, 0.55f);
                labels.Add(BattleLabel.CreateTag(_cam, trigger.HeadWorld + Vector3.up * 0.6f, "ALVO", Color.white,
                    hostile ? new Color32(190, 40, 36, 230) : new Color32(40, 90, 200, 230)));
            }
            return labels;
        }

        private static List<Vector2Int> FootprintCells(Unit u)
        {
            var cells = new List<Vector2Int>();
            int fp = u.stats.Footprint;
            cells.AddRange(GridManager.FootprintCellsOf(u.anchor, fp));
            return cells;
        }

        private static void EndSpotlight(List<BattleLabel> labels)
        {
            if (labels == null) return;
            foreach (var l in labels) if (l != null) Destroy(l.gameObject);
        }

        private void ShowReactionChoice(Unit u, ReactionKind k)
        {
            if (u == null) return;
            string name = k == ReactionKind.None ? "Não reagiu" : ReactionLabel(k);
            BattleFeedback.Status(u, name, k == ReactionKind.None ? new Color(0.75f, 0.75f, 0.75f) : Color.white);
        }

        private static string ReactionLabel(ReactionKind k)
        {
            switch (k)
            {
                case ReactionKind.Dodge: return "Esquivar";
                case ReactionKind.Block: return "Bloquear";
                case ReactionKind.CounterAttack: return "Golpe de oportunidade";
                case ReactionKind.Intercept: return "Interpor";
                case ReactionKind.HitAgain: return "Hit Again";
                default: return k.ToString();
            }
        }

        /// <summary>Pausa curta em câmera lenta (tempo real), para a reação da IA ser vista.</summary>
        private IEnumerator SlowBeat(float seconds)
        {
            if (seconds <= 0f || _together) yield break;   // vários golpes ao mesmo tempo: a câmera lenta de um atrasaria os outros
            var slow = SlowMotion.Begin(Mathf.Clamp(Tuning.Get().reactionSlowMo, 0.01f, 1f));
            for (float e = 0f; e < seconds; e += Time.unscaledDeltaTime) yield return null;
            SlowMotion.End(slow);
        }


        private void DoApply(Unit u, ReactionKind k, Unit trigger)
        {
            if (k == ReactionKind.None) return;
            ApplyReaction(u, k, trigger);
            _lastReactor = u;
        }

        /// <summary>Compatibilidade: uma unidade só.</summary>
        private IEnumerator WaitReaction(Unit reactor, List<ReactionKind> options, Unit triggerTarget)
        {
            yield return AskReaction(new List<(Unit, List<ReactionKind>)> { (reactor, options) }, triggerTarget);
        }

        /// <summary>Escolha automática da IA (inimigo SP ou fallback MP).</summary>
        /// <summary>Bloquear (GDD-020 §8): soma à defesa fixa a dureza da arma/escudo + VIT × blockFlatPerVIT (0,75 no asset).</summary>
        public static int BlockAmount(Unit u)
        {
            var w = WeaponCatalog.Get(u.weaponId);
            var shield = ItemCatalog.Get(u.offhandId);
            int hard = (w != null ? w.blockHardness : 0) + (shield != null && shield.isShield ? shield.shieldHardness : 0);   // GDD-021 §2.3
            return Mathf.Max(1, Mathf.RoundToInt(u.stats.VIT * Tuning.Get().blockFlatPerVIT) + hard);
        }

        /// <summary>
        /// Interpor (2026-11-13; ajustado em 2026-12-05): qualquer aliado que alcance o protegido com
        /// ATÉ DUAS ANDADAS — ou que já esteja com o corpo encostado nele. Preferência: ocupar o lugar
        /// do protegido (ele recua); senão, ficar encostado do lado de onde vem o golpe.
        /// Ordem de escolha: mais vida primeiro, empate pelo menor id.
        /// </summary>
        private List<Unit> FindInterceptors(Unit target, Unit attacker)
        {
            var res = new List<Unit>();
            if (target == null || attacker == null) return res;
            foreach (var a in _units)
            {
                if (a == target || a == attacker || a.IsDead || a.IsHostileTo(target) || !a.CanReact(ReactionKind.Intercept)) continue;
                if (GuardPlan(a, target, attacker) == null) continue;
                res.Add(a);
            }
            res.Sort((x, y) => x.currentHP != y.currentHP ? y.currentHP.CompareTo(x.currentHP) : UnitRegistry.GetId(x).CompareTo(UnitRegistry.GetId(y)));
            return res;
        }

        /// <summary>
        /// Interpor (2026-11-30, Marcus): o protetor ocupa o lugar do protegido e o protegido recua para
        /// longe do atacante o necessário para o protetor caber entre os dois (os corpos podem se sobrepor
        /// numa linha). Devolve onde o protetor fica e para onde o protegido recua, ou null se não alcança.
        /// 2026-12-05: aceita até duas andadas e corpo já encostado.
        /// </summary>
        private (Vector2Int guardAt, Vector2Int targetTo)? GuardPlan(Unit g, Unit target, Unit attacker)
        {
            int fp = g.stats.Footprint, tfp = target.stats.Footprint;
            int budget = Mathf.Max(1, Mathf.RoundToInt(g.EffectiveMoveStep + g.stats.VIT));   // 2026-12-09: 1 andada + VIT de alcance

            var blockers = new List<Unit>();
            foreach (var o in _units) if (o != g && o != target && !o.IsDead) blockers.Add(o);
            var reachable = new List<Vector2Int>(_grid.GetReachableAnchors(g.anchor, budget, fp, blockers));
            if (!reachable.Contains(g.anchor)) reachable.Add(g.anchor);

            // 2026-12-09 (Marcus): o protetor fica ENTRE o atacante e o protegido, antes do golpe. Escolhe a célula
            // encostada no protegido e a mais perto do atacante (com a própria posição como opção).
            // Desempate: entre células igualmente perto (corpos encostados), a alinhada na linha entre atacante e
            // protegido (distância Manhattan entre âncoras) fica na frente.
            Vector2Int best = g.anchor; int bestDist = int.MaxValue, bestTie = int.MaxValue;
            foreach (var c in reachable)
            {
                if (GridManager.FootprintGap(c, fp, target.anchor, tfp) > 1) continue;
                int d = GridManager.FootprintGap(c, fp, attacker.anchor, attacker.stats.Footprint);
                int tie = Mathf.Abs(c.x - attacker.anchor.x) + Mathf.Abs(c.y - attacker.anchor.y);
                if (d < bestDist || (d == bestDist && tie < bestTie)) { bestDist = d; bestTie = tie; best = c; }
            }
            if (bestDist != int.MaxValue) return (best, target.anchor);
            return null;
        }

        private IEnumerator MoveToGuard(Unit g, Unit target, Unit attacker)
        {
            var plan = GuardPlan(g, target, attacker);
            if (!plan.HasValue) yield break;
            var (guardAt, _) = plan.Value;
            // 2026-12-09: o protetor fica encostado do lado do golpe; o protegido só é empurrado quando o golpe conecta.
            if (guardAt != g.anchor)
            {
                var route = RouteAvoidingBarrier(g.anchor, guardAt, g.stats.Footprint, Mathf.Max(1, Mathf.RoundToInt(g.EffectiveMoveStep + g.stats.VIT)), true);   // Interpor fica estrito
                if (route != null) yield return WalkClock.Run(new List<Walker> { WalkClock.Make(g, g.anchor, guardAt, route) }, g.StepDuration());
            }
        }

        /// <summary>Quem seria protegido no pedido de Interpor em andamento (decisão da IA).</summary>
        private Unit _interceptFor;

        /// <summary>2026-12-06: delega à BeastReactionPolicy (determinística, só estado replicado; tier 0 = regra antiga).</summary>
        private ReactionKind AutoPickReaction(Unit reactor, List<ReactionKind> options) =>
            BeastReactionPolicy.Pick(reactor, options, _interceptFor);

        /// <summary>
        /// Interrupção (2026-11-30): tira só a ação atual. O que faltava dela vira "tempo perdido" (espera marcada),
        /// assim o resto da fila fica no mesmo lugar. Se a ação cortada era um passo, as andadas seguidas dela
        /// também se perdem: o destino delas contava com esse passo. Determinístico (só o estado da fila).
        /// </summary>
        private static void CutCurrentAction(Unit u)
        {
            if (u.queue.Count == 0) return;
            var cut = u.queue[0];
            int lost = cut.Remaining;
            u.queue.RemoveAt(0);
            if (cut.Type == ActionType.Move)
                while (u.queue.Count > 0 && u.queue[0].Type == ActionType.Move) { lost += u.queue[0].Remaining; u.queue.RemoveAt(0); }
            if (lost > 0) u.queue.Insert(0, new QueuedAction { Type = ActionType.Wait, Duration = lost, IsLost = true });
        }

        /// <summary>Aplica o efeito da reação escolhida e consome o recurso.</summary>
        private void ApplyReaction(Unit reactor, ReactionKind kind, Unit triggerTarget)
        {
            if (kind == ReactionKind.None) return;
            // Em MP o RPC pode chegar de volta ao dono (que já aplicou no clique) — uma vez por espera.
            if (_reactionApplied) return;
            _reactionApplied = true;
            _lastApplied = kind;
            ReactionsApplied++;
            reactor.ConsumeReaction(kind);
            // Reagir custa 1 tick da fila (2026-11-13): a reação acontece na hora, no tick do gatilho;
            // a ação em andamento recomeça do zero, ou a fila anda 1 tick se nada estava em andamento.
            reactor.ReactionPushQueue();
            // Reação antes do avanço do tick: o bloco dela some no fim deste tick, então a barra é refeita agora para
            // a animação aparecer (só HUD). Depois do avanço, a barra do fim do tick já mostra a reação.
            if (!_tickHeadsAdvanced && _phase != RoundPhase.Planning)
            {
                _hud.PlayheadPhase = Mathf.Clamp01((Time.time - _tickStart) / Mathf.Max(0.05f, Tuning.Get().tickDuration));
                LogTimeline();
            }
            if (Tuning.Get().tickBarFlagRoundCrossing)
            {
                // Mostra o atraso (2026-11-15): se a fila agora passa do fim do round, o resto vai para o próximo.
                int R = Mathf.Max(1, Tuning.Get().ticksPerRound);
                int inRound = ((_globalTick % R) + R) % R;
                int leftInRound = R - inRound - (_tickHeadsAdvanced ? 1 : 0);
                bool crosses = reactor.QueueTicksRemaining > leftInRound;
                _hud.LogAction($"<color=#8f5a0c>↷</color> {reactor.unitName}: reagir atrasou a fila 1 ação" +
                               (crosses ? " — parte dela vai para o próximo round" : ""), reactor);
                _hud.SetRowEvent(reactor, crosses ? "↷ atrasou: vai p/ o próximo round" : "↷ atrasou 1 ação");
            }

            var T = Tuning.Get();
            switch (kind)
            {
                case ReactionKind.CounterAttack:
                    if (triggerTarget != null) _pendingCounter = reactor;   // o golpe sai em Provoke (depois do Bloquear)
                    break;
                case ReactionKind.Dodge:
                    reactor.dodgeReactTiles = 1;   // marca a reação; quantos tiles sai é decidido no golpe (fração da AGI)
                    reactor.PlayReactionAnim(ReactionKind.Dodge);
                    BattleFeedback.Status(reactor, $"Esquivar: até {DodgeMoveTiles(reactor)} tiles", new Color(0.55f, 0.85f, 1f));
                    _hud.LogAction($"<color=#2456a8>↯</color> {reactor.unitName}: Esquivar! anda até {DodgeMoveTiles(reactor)} tiles para fora do golpe (−{Unit.ReactionCost(kind)} Stamina)", reactor);
                    break;
                case ReactionKind.Block:
                    reactor.blockFlat = BlockAmount(reactor);
                    reactor.PlayReactionAnim(ReactionKind.Block);
                    BattleFeedback.Status(reactor, $"Escudo erguido ({reactor.blockFlat})", new Color(1f, 0.86f, 0.40f));
                    _hud.LogAction($"<color=#8f5a0c>🛡</color> {reactor.unitName}: Bloquear! defesa {reactor.blockFlat}; se absorver tudo, empurra o atacante 3 células (−{Unit.ReactionCost(kind)} Stamina)", reactor);
                    break;
                case ReactionKind.HitAgain:
                    BattleFeedback.Status(reactor, "Hit Again!", new Color(0.33f, 0.80f, 1f));
                    _hud.LogAction($"<color=#2456a8>◎</color> {reactor.unitName}: Hit Again! refaz o golpe na mira escolhida (−{Unit.ReactionCost(kind)} Stamina)", reactor);
                    break;
                case ReactionKind.Intercept:
                    _interceptedBy = reactor;    // o golpe divide os tiles do protegido com quem interpôs
                    InterceptsApplied++;
                    reactor.PlayReactionAnim(ReactionKind.Intercept);
                    BattleFeedback.Status(reactor, "Interpôs!", new Color(1f, 0.86f, 0.40f));
                    break;
            }
        }

        /// <summary>
        /// Passo Rápido na FASE DE AÇÃO: depois do movimento, o jogador escolhe um tile a 1 de
        /// distância do footprint (em volta) para onde dar o passo extra. Esc / tempo esgotado pula.
        /// Para IA, valida o destino pré-planejado (plannedBonusAnchor) contra posições atuais.
        /// </summary>
        private IEnumerator DoBonusStep(Unit u)
        {
            int fp = u.stats.Footprint;
            var blockers = new List<Unit>();
            foreach (var other in _units)
                if (other != u && !other.IsDead) blockers.Add(other);

            var reachable = _grid.GetReachableAnchors(u.anchor, 1, fp, blockers);
            reachable.RemoveAll(a => a == u.anchor);

            // IA (SP) OU QUALQUER unidade em MP: valida o passo bônus pré-planejado e executa
            // se ainda válido. Em MP, "u == _playerUnit" (linha abaixo) é FALSO/VERDADEIRO de
            // forma DIFERENTE em cada cliente (cada um só "é" _playerUnit na própria máquina)
            // — se não fosse pego aqui, a MESMA unidade seria tratada como pré-planejada numa
            // tela e como "espera clique ao vivo" na outra, causando: (a) timing divergente
            // entre as telas (uma espera input real, a outra não), (b) hasPlannedBonus NUNCA
            // resetado no ramo de clique ao vivo (mais abaixo) — vazando pros próximos rounds
            // e executando de novo sem o jogador ter planejado nada, e (c) posição final
            // diferente entre os dois lados (uma usa plannedBonusAnchor, a outra o clique ao
            // vivo, que pode divergir ou nunca ocorrer) — a causa raiz do desync de posição
            // reportado (ataque acerta em uma tela e erra na outra, HP diverge, etc).
            if (RuntimeMultiplayerSession.IsMultiplayer || u != _playerUnit)
            {
                if (!u.hasPlannedBonus) yield break;
                if (reachable.Contains(u.plannedBonusAnchor))
                    yield return u.MoveToDestination(u.plannedBonusAnchor);
                else
                    _hud.LogAction($"<color=#6f6a5e>~</color> {u.unitName}: passo extra bloqueado", u);
                u.hasPlannedBonus = false;
                yield break;
            }

            if (reachable.Count == 0)
            {
                _hud.LogAction($"<color=#6f6a5e>~</color> {u.unitName}: sem espaço para o passo extra", u);
                yield break;
            }

            yield return FocusCamera(u.transform.position, zoomSize, camMoveDuration);

            // Destaque dos tiles alcançáveis (mesma cor da seleção de movimento) + cursor losango.
            _grid.HighlightAnchors(reachable, _grid.highlightColor, true, ((_playerUnit != null ? _playerUnit.stats.Footprint : AttributeStats.DefaultFootprint) - 1) / 2);
            var ghost = BuildStepGhost(fp);
            _hud.ShowPrompt("Passo extra: clique num tile  •  Esc = pular");

            float timer = bonusStepTime;
            Vector2Int? chosen = null;
            bool skip = false;
            while (timer > 0f && chosen == null && !skip)
            {
                timer -= Time.deltaTime;
                _hud.UpdateBonusTimer(timer);

                var hover = HitAnchorFromMouse();
                if (hover.HasValue && reachable.Contains(hover.Value))
                {
                    ghost.transform.position = _grid.AnchorToWorldCenter(hover.Value, fp);
                    ghost.SetActive(true);
                }
                else ghost.SetActive(false);

                if (PointerInput.Available && PointerInput.ClickThisFrame)
                {
                    var h = HitAnchorFromMouse();
                    if (h.HasValue && reachable.Contains(h.Value)) chosen = h.Value;
                }
                if (PointerInput.BackThisFrame)
                    skip = true;

                yield return null;
            }

            _grid.ClearHighlight();
            if (ghost != null) Destroy(ghost);
            _hud.HidePrompt();
            _hud.UpdateBonusTimer(0f);

            if (chosen.HasValue)
            {
                AudioManager.I?.PlayNamed("sfx_dash", AudioManager.I.sfxDash);
                yield return u.MoveToDestination(chosen.Value);
                _hud.LogAction($"<color=#8f5a0c>*</color> {u.unitName}: passo extra", u);
            }
            else
            {
                _hud.LogAction($"<color=#6f6a5e>~</color> {u.unitName}: passo extra pulado", u);
            }
            // Faltava aqui (só o ramo "IA" acima resetava) — hasPlannedBonus ficava true
            // indefinidamente, vazando e re-executando em rounds seguintes.
            u.hasPlannedBonus = false;
        }

        private GameObject BuildStepGhost(int fp)
        {
            var ghost = new GameObject("StepGhost");
            var sr = ghost.AddComponent<SpriteRenderer>();
            sr.sprite = StepGhostSprite();
            sr.sortingOrder = 9000;
            float gs = fp * Tuning.Get().stepGhostScale; // mesma escala do footprint da unidade (alinha com o tile)
            ghost.transform.localScale = new Vector3(gs, gs * World3D.GroundStretch, 1f);
            // Fix (2026-07-20): marcador de chão, deitado no XZ (câmera reto de cima).
            ghost.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            ghost.SetActive(false);
            return ghost;
        }

        private static Sprite _stepGhostSprite;
        // Losango isométrico amarelo — MESMA forma/pivot do footprint da unidade, p/ alinhar ao tile.
        private static Sprite StepGhostSprite()
        {
            if (_stepGhostSprite != null) return _stepGhostSprite;
            const int W = 64, H = 32;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var col = Tuning.Get().stepGhostColor;
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float dx = Mathf.Abs(x - 32) / 32f;
                float dy = Mathf.Abs(y - 16) / 16f;
                bool inside = (dx + dy) <= 0.95f;
                tex.SetPixel(x, y, inside ? col : Color.clear);
            }
            tex.Apply();
            _stepGhostSprite = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 32);
            return _stepGhostSprite;
        }

        private string NearestUnitName(Unit self)
        {
            Unit best = null;
            int bestGap = int.MaxValue;
            foreach (var u in _units)
            {
                if (u == self || u.IsDead) continue;
                int gap = GridManager.FootprintGap(self.anchor, self.stats.Footprint,
                                                   u.anchor, u.stats.Footprint);
                if (gap < bestGap) { bestGap = gap; best = u; }
            }
            return best != null ? best.unitName : "---";
        }

        private Unit NearestEnemy(Unit self)
        {
            Unit best    = null;
            int  bestGap = int.MaxValue;
            foreach (var u in _units)
            {
                if (u == self || u.IsDead || !u.IsHostileTo(self)) continue;
                int gap = GridManager.FootprintGap(self.anchor, self.stats.Footprint,
                                                   u.anchor,   u.stats.Footprint);
                if (gap < bestGap) { bestGap = gap; best = u; }
            }
            return best;
        }


        private void GameOver(string message)
        {
            // Tutorial (GDD-027 §8): nunca há derrota/vitória — o elenco é imortal e o
            // director decide quando o tutorial termina.
            if (TutorialSession.Active)
            {
                Debug.Log("[Tutorial] GameOver suprimido: " + message);
                return;
            }
            // Sandbox: sem inimigos, a partida não acaba (sai pelo Esc → Sair da sala).
            if (SandboxRules) { Debug.Log("[Sandbox] GameOver suprimido: " + message); return; }
            EndExplore();
            _phase = RoundPhase.GameOver;
            Music(MusicState.FimDeBatalha);
            _spellField.ClearTimed();   // idem LayerCleared: nada de zona pintada sob a tela de fim
            LockstepBattleSync.Instance?.OnBattleFlowReset();   // 2026-12-06: para a busca da IA no fim da batalha
            DraftStream.Reset();
            bool victory = message.StartsWith("Vitória") || message.Contains("venceu");
            AudioManager.I?.Play(victory ? AudioManager.I.sfxVictory : AudioManager.I.sfxDefeat);
            if (victory) CelebrateSurvivors();
            _hud.SetPhase("Fim de jogo");
            _hud.ShowEndScreen(message);

            // Antes: todos eram derrubados para o menu depois de 5 s e precisavam recriar a sala,
            // refazer personagens e mapa. Agora a sala continua: o anfitrião escolhe "Jogar de
            // novo" (mesma sala, de volta ao posicionamento) e qualquer um pode sair para o menu.
            bool canRestart = CanRestart;
            _hud.SetEndActions(canRestart ? (System.Action)RequestRestart : null, LeaveToMenu,
                RuntimeMultiplayerSession.IsMultiplayer && !canRestart ? "Aguardando o anfitrião reiniciar…" : null);
        }

        /// <summary>Só o anfitrião reinicia (ele é o servidor que recarrega a cena para todos).</summary>
        private static bool CanRestart
        {
            get
            {
                var nm = Unity.Netcode.NetworkManager.Singleton;
                return nm != null && nm.IsServer;
            }
        }

        /// <summary>Reinício rápido da partida: mesma sala, de volta ao posicionamento.</summary>
        public void RequestRestart()
        {
            Debug.Log($"[RoundManager] RequestRestart (fase {_phase}, tick {_globalTick}, rodada {_round})");
            if (RoomManager.Instance != null) { RoomManager.Instance.RestartBattleServerRpc(); return; }
            var nm = Unity.Netcode.NetworkManager.Singleton;
            if (nm != null && nm.IsServer && nm.SceneManager != null)
                nm.SceneManager.LoadScene("Battle", UnityEngine.SceneManagement.LoadSceneMode.Single);
            else
                UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        }

        /// <summary>"Sair" no meio da partida (2026-12-01): com feedback, a tela abre e a saída vem quando ela fecha.</summary>
        public void LeaveEarly(bool feedback)
        {
            Debug.Log($"[RoundManager] saída antecipada na rodada {_round} (feedback={feedback})");
            if (!feedback) { LeaveToMenu(); return; }
            FeedbackScreen.Open(LeaveResult(), LeaveToMenu, LeaveResult);
        }

        /// <summary>
        /// Texto do "Resultado" do feedback. Lido de novo no envio: no coop o round continua
        /// rodando enquanto o formulário está aberto, então congelar o texto na abertura dava
        /// "rodada 9, camada 2" em partidas já na camada 3 (#86-#88).
        /// </summary>
        public string LeaveResult()
            => $"Saiu no meio da partida (rodada {_round}" + (GameModes.IsCoop ? $", node {Layer})" : ")");

        /// <summary>Sai da sala direito (encerra a rede) e volta ao menu.</summary>
        public void LeaveToMenu()
        {
            Debug.Log("[RoundManager] LeaveToMenu");
            // Saída voluntária: sem isto o NetBootstrap via a sessão pendente e tentava reconectar
            // sozinho (playtest 2026-11-30), voltando à Battle preso no posicionamento.
            RuntimeMultiplayerSession.ClearPendingSession();
            RuntimeMultiplayerSession.Reset();
            if (Unity.Netcode.NetworkManager.Singleton != null)
                Unity.Netcode.NetworkManager.Singleton.Shutdown();
            _ = LobbyService.LeaveAsync();
            UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
        }

        private static void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = BattleRng.Next(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        // ---- MP Lockstep API -----------------------------------------------

        /// <summary>
        /// Chamado pelo LockstepBattleSync após receber ExecuteRoundClientRpc.
        /// Semeia o RNG e executa a fase de ação já com planos injetados por PlanWire.
        /// </summary>
        public void RunActionPhaseMp(int seed)
        {
            if (!RuntimeMultiplayerSession.IsMultiplayer) return;
            _waitingLockstep = false;
            _planner?.End();   // se o jogador desfez a confirmação tarde demais, não planeja durante a ação
            _hud.SetAiThinking(false);
            // 2026-12-06: SetAiThinking pode ter reescrito "Faltam confirmar: …" (ainda em Planning, _submittedOnClient
            // já zerado) no cabeçalho da barra — durante a ação não falta ninguém.
            _hud.SetPlanProgress("");
            _closedBeforeConfirm = false;
            _hud.SetUndoConfirmVisible(false);
            _hud.HideWaitingForPlacement();
            BattleRng.Seed(seed);
            // O giro do golpe (R) que o jogador deixou armado sem atacar só existe na máquina dele, e o golpe de oportunidade lê o giro da unidade:
            // vale o do começo do planejamento, que é igual em todas.
            foreach (var u in _units) if (u != null && u.PlanStart != null) u.swingVertical = u.PlanStart.Swing;
            _acting = true;
            StartCoroutine(Flow.Smooth(ActionRoutineMp()));
        }

        private IEnumerator ActionRoutineMp()
        {
            yield return ActionRoutine();
            _acting = false;
            // Após a fase de ação, calcula e reporta hash
            if (LockstepBattleSync.Instance != null)
            {
                ulong hash = LockstepBattleSync.ComputeStateHash(_units, Grid);
                LockstepBattleSync.Instance.ReportRoundHash(hash);
            }
            while (_advances.Count > 0 && !_starting) ProceedToNextRoundMp(_advances.Dequeue());   // o anfitrião já tinha seguido: um aviso vale um round, os velhos caem na guarda
        }

        // ---- Win condition helpers (usadas pelo bloco 6.6) --------------------

        /// <summary>
        /// Retorna true se ainda existem 2+ facções vivas (a batalha continua).
        /// SP: 2 teams; MP-TDM: 2+ teamIds; MP-FFA: 2+ ownerIds.
        /// </summary>
        private const float QuietTick = 0.12f;

        private bool CheckAnyFactionAlive()
        {
            if (ArmyScenario.Running) return ArmyScenario.AliveArmies(_units, out _) >= 2;   // sem jogador: antes o round acabava na 1ª ação
            if (SandboxMatch.Active && SandboxMatch.Mode != SandboxMode.Coop) return _units.Exists(u => u != null && u.isPlayerCharacter && !u.IsDead);   // sozinho na sala o round também roda inteiro
            if (RuntimeMultiplayerSession.IsMultiplayer)
            {
                if (GameModes.IsTeamBased)
                    return CountAliveTeams(out _) >= 2;
                return CountAliveOwners(out _) >= 2;
            }
            if (SandboxRules) return AnyAlive(Team.Player);   // Sandbox: não há inimigos para vencer
            return AnyAlive(Team.Player) && AnyAlive(Team.Enemy);
        }

        /// <summary>Retorna true se há ao menos uma unidade viva com o team dado (SP).</summary>
        private bool AnyAlive(Team team)
        {
            foreach (var u in _units) if (u.team == team && !u.IsDead) return true;
            return false;
        }

        /// <summary>MP-TDM: retorna o número de teamIds com ao menos uma unidade viva.</summary>
        private int CountAliveTeams(out int survivingTeamId)
        {
            var alive = new HashSet<int>();
            survivingTeamId = -1;
            foreach (var u in _units)
                if (!u.IsDead) alive.Add(u.teamId);
            foreach (var id in alive) survivingTeamId = id;
            return alive.Count;
        }

        /// <summary>MP-FFA: retorna o número de ownerIds com ao menos uma unidade viva.</summary>
        private int CountAliveOwners(out ulong survivingOwnerId)
        {
            var alive = new HashSet<ulong>();
            survivingOwnerId = 0;
            foreach (var u in _units)
                if (!u.IsDead) alive.Add(u.ownerId);
            foreach (var id in alive) survivingOwnerId = id;
            return alive.Count;
        }

        private string GetPlayerName(ulong ownerId)
        {
            if (RoomManager.Instance == null) return $"Jogador({ownerId})";
            var slots = RoomManager.Instance.Slots;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i].ClientId == ownerId) return slots[i].PlayerName.ToString();
            return $"Jogador({ownerId})";
        }
    }
}
