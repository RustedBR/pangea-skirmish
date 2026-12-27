using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PangeaSkirmish
{
    public enum PlanMode { Idle, MovePicking, AttackUnitPicking, QuickStepPicking, SpellTilePicking }

    /// <summary>
    /// Controla o planejamento do jogador (fase de planning).
    /// Cada PA pode ser gasto em Mover (encadeado, com ghost por waypoint) ou Atacar.
    /// Ghosts brancos marcam cada waypoint; o cursor mostra o próximo destino possível.
    /// </summary>
    public partial class PlanningController : MonoBehaviour
    {
        private GridManager _grid;
        private Camera _cam;
        private List<Unit> _allUnits;
        private Unit _controlled;
        private BattleHUD _hud;
        private GroundOverlay _overlay;   // desenho no chão: área de Andar/Dash, alcance do inimigo e prévia
        private PlanFieldMarks _marks;    // linha tracejada e etiqueta da prévia (criado no SetHUD)
        private Dictionary<Vector2Int, int> _reachDist;   // passos até cada destino da andada armada

        private List<Vector2Int> _reachable        = new List<Vector2Int>();
        private List<Vector2Int> _attackable       = new List<Vector2Int>();
        private List<Unit>       _targetableEnemies = new List<Unit>();
        private PlanMode _mode  = PlanMode.Idle;
        private bool     _active;
        private Unit     _lastTargetedUnit = null; // rastreia unidade em destaque p/ limpar após sair do hover

        // Em Idle, hover num inimigo mostra o alcance dele (GroundOverlay).
        private Unit  _rangeHoverUnit;

        /// <summary>True quando o clique do mouse está reservado para escolher destino/alvo.</summary>
        public bool IsPicking => _active && _mode != PlanMode.Idle;
        /// <summary>Há uma ação escolhida esperando o alvo? O ✓ do celular só aparece nesse caso.</summary>
        public static bool ArmedForTouch { get; private set; }
        /// <summary>Quem está mirando um golpe (Atacar unidade): a placa do inimigo sob o mouse mostra a prévia do dano.</summary>
        public static Unit AimingAttacker { get; private set; }
        /// <summary>Unidade que este cliente comanda enquanto o planejamento está aberto. As placas dos inimigos
        /// leem daqui quem é "você" para o aviso de ameaça (etapa 11); fora do planejamento fica nulo.</summary>
        public static Unit ControlledUnit { get; private set; }
        private void OnDestroy()
        {
            if (AimingAttacker == _controlled) AimingAttacker = null;
            if (ControlledUnit == _controlled) ControlledUnit = null;
        }
        /// <summary>Jogador no meio de montar a jogada (intenção armada ou prévia na tela): o relógio de decisão pausa.</summary>
        /// <summary>Planejamento aberto (Sandbox: o Esc fora dele é do menu da sala).</summary>
        public bool IsActive => _active;
        /// <summary>Quadro em que o planejamento já usou o Esc (o menu da Sandbox não abre junto).</summary>
        public int BackHandledFrame { get; private set; } = -1;
        public bool IsEngaged => _active && _controlled != null &&
            (_controlled.actionSequence.Count > 0 || _mode != PlanMode.Idle);

        public void Setup(GridManager grid, Camera cam, List<Unit> allUnits)
        {
            _grid     = grid;
            _cam      = cam;
            _allUnits = allUnits;
            _overlay  = GroundOverlay.For(grid);
        }

        public void SetHUD(BattleHUD hud) { _hud = hud; }

        private PlanFieldMarks Marks
        {
            get
            {
                if (_marks == null && _hud != null && _hud.FieldMarksHost != null)
                    _marks = PlanFieldMarks.Create(gameObject, _hud.FieldMarksHost, _cam, _grid);
                return _marks;
            }
        }

        // ── Modo Intenção (GDD-016 §6) ──
        // ── Modo Livre: cada clique ACRESCENTA um passo (GDD-016 §6) ──
        private int _retargetIdx = -1;      // índice (na sequência) do bloco de andar cujo destino será trocado
        /// <summary>Pedido de confirmação do plano (Enter, Espaço ou segundo clique no mesmo alvo).</summary>
        public System.Action OnConfirmRequested;

        private void OnEnable()  => GridManager.OnViewOrientationChanged += OnViewOrientationChanged;
        private void OnDisable() => GridManager.OnViewOrientationChanged -= OnViewOrientationChanged;

        /// <summary>
        /// Girar a vista reindexa o grid: o chão e os chips se reprojetam sozinhos,
        /// mas a silhueta final precisa ser posta de novo.
        /// </summary>
        private void OnViewOrientationChanged(int _)
        {
            if (!_active) return;
            RedrawPlan();
        }

        /// <summary>Tutorial: põe um bloco de Esperar na fila (mesmo efeito do botão Esperar).</summary>
        public bool TutorialAddWait()
        {
            if (!_active || _controlled == null) return false;   // planejador ainda não ativo (cena acabou de carregar)
            OnWaitClick();
            return true;
        }

        /// <summary>Tutorial: põe uma andada até o tile na fila (mesmo efeito de Andar + clicar no tile).</summary>
        public bool TutorialAddMove(Vector2Int dest)
        {
            if (!_active || _controlled == null) return false;
            OnMoveClick();
            CommitMove(dest);
            return true;
        }

        /// <summary>Modo atual de planejamento (gates do tutorial leem se o jogador armou Andar/Atacar).</summary>
        public PlanMode Mode => _mode;

        public void Begin(Unit controlled)
        {
            _controlled = controlled;
            _active     = controlled != null && !controlled.IsDead;
            ControlledUnit = _active ? controlled : null;
            if (!_active) return;

            _mode = PlanMode.Idle;
            _controlled.SetSelected(true);
            foreach (var u in _allUnits) u.SetAttackMarked(false); // limpa marcas de alvo do round anterior

            _hud.SetActionBarVisible(true, controlled);
            _hud.BindMove(OnMoveClick);
            _hud.BindAttackUnit(OnAttackUnitClick);
            _hud.BindPowerStrike(OnPowerStrikeClick);
            _hud.BindQuickStep(OnQuickStepClick);
            _hud.BindConcentrate(OnConcentrateClick);
            _hud.BindIncrement(OnIncrementClick);
            _hud.BindAim(OnAimClick);
            _hud.BindUndo(OnUndoClick);
            _hud.BindClear(OnClearClick);
            _hud.OnSeqChipToggled = OnSeqChipToggled;
            _hud.OnIncrementPick = OnBlockAction;
            _hud.OnSpellCast = OnSpellCast;
            _hud.OnPostureSet = SetPosture;
            _hud.OnTouchPlace = Place;
            _hud.OnTouchCancel = () => { CancelPending(); if (AimingWall && WallPending) ShowWallInHand(); };
            _hud.OnPhoneDisarm = () => { if (!_active) return; FlushPendingWall(); SetMode(PlanMode.Idle); };
            _hud.OnPlanStepHover = i => _barHover = i;
            _hud.OnPlanStepMove = (from, to) => { if (_active && _controlled != null) SwapAction(from, to); };
            _hud.OnSwingToggle = () => { if (_active && _mode == PlanMode.AttackUnitPicking) { ToggleSwing(); RefreshDock(); } else if (_active && AimingWall) NextWallMode(); };
            _hud.SetSpellMenuUnit(_controlled);
            _hud.SetActionBarItems(BuildActionBar());
            SyncButtonStates();
            ClearOverlay();
            RedrawPlan();   // depois do ClearOverlay: o que veio do round anterior já aparece
        }

        public void End()
        {
            FlushPendingWall();   // confirmar sem Esc não perde a Muralha que estava sendo montada (2026-11-30)
            ArmedForTouch = false;
            _hasPending = false; _placeRequested = false;
            if (_hud != null) _hud.SetTouchBar(null, false);
            ClearProjection();
            _active = false;
            _mode   = PlanMode.Idle;
            ControlledUnit = null;
            if (_hud != null) _hud.HidePrompt();
            if (_controlled != null) _controlled.SetSelected(false);
            if (_lastTargetedUnit != null) _lastTargetedUnit.SetTargeted(false);
            _lastTargetedUnit = null;
            foreach (var u in _allUnits) u.SetAttackMarked(false); // limpa marcas de alvo confirmadas
            ClearOverlay();
            _grid.ClearHighlight();
            _hud.SetActionBarVisible(false);
            _hud.HideActionSequence();
        }

        // ------------------------------------------------------------------ BOTÕES

        private void OnMoveClick()
        {
            if (!_active || _controlled == null) return;

            if (_mode == PlanMode.MovePicking)
            {
                // cancela o pick atual sem consumir PA
                SetMode(PlanMode.Idle);
                return;
            }

            FlushPendingWall();   // blocos na mão ocupam ações: entram na fila antes da conta
            if (_controlled.CanFit(ActionType.Move))
            {
                EnterMovePicking();
                return;
            }

            _hud.ShowPlanNote($"A fila está cheia: são {Tuning.Get().maxQueueTicks} ações por round.");
        }

        private void OnAttackUnitClick()
        {
            if (!_active || _controlled == null) return;

            // Repetir a tecla desarma (o giro é o R, o chip da doca ou o ↻ da barra de toque).
            if (_mode == PlanMode.AttackUnitPicking)
            {
                SetMode(PlanMode.Idle);
                return;
            }

            FlushPendingWall();
            if (_controlled.CanFit(ActionType.Attack))
            {
                EnterAttackUnitPicking();
                return;
            }
        }

        private void OnPowerStrikeClick()
        {
            if (!_active || _controlled == null) return;

            // Verificar se há um ataque selecionado
            int idx = _hud.SelectedSeqIndex;
            if (idx < 0 || idx >= _controlled.actionSequence.Count)
            {
                Debug.Log("Selecione um ataque planejado para usar Golpe Poderoso");
                return;
            }

            var action = _controlled.actionSequence[idx];
            if (action.Type != ActionType.Attack)
            {
                Debug.Log("Golpe Poderoso só funciona em ataques");
                return;
            }

            // Toggle: aplicar ou remover bônus
            if (action.IsBonus)
            {
                // Remover bônus: devolve PAB
                _controlled.actionSequence[idx] = new ScheduledAction
                {
                    Type = action.Type,
                    Index = action.Index,
                    IsBonus = false,
                    IsAimed = action.IsAimed,
                    BonusStep = action.BonusStep
                };
            }
            else
            {
                // Aplicar bônus: gasta PAB
                if (_controlled.remainingBAP < Tuning.Get().staminaPowerStrike)
                {
                    _hud.LogAction($"<color=#6f6a5e>x</color> {_controlled.unitName}: Stamina insuficiente para Golpe Poderoso", _controlled);
                    _hud.ShowPlanNote("Stamina insuficiente para o Golpe poderoso");
                    return;
                }
                // O golpe pode crescer para o próximo round (↷), desde que as ações depois dele ainda comecem neste.
                var trial = new List<ScheduledAction>(_controlled.actionSequence);
                trial[idx] = new ScheduledAction { Type = action.Type, Index = action.Index, IsBonus = true, IsAimed = action.IsAimed, BonusStep = action.BonusStep };
                if (!_controlled.PlanStartsInRound(trial))
                {
                    _hud.LogAction($"<color=#6f6a5e>x</color> {_controlled.unitName}: o Golpe poderoso empurraria a próxima ação para fora do round", _controlled);
                    _hud.ShowPlanNote("O Golpe poderoso (+1 ação) empurraria a ação seguinte para o próximo round: desfaça uma ação ou use Mirar");
                    return;
                }
                _controlled.actionSequence[idx] = new ScheduledAction
                {
                    Type = action.Type,
                    Index = action.Index,
                    IsBonus = true,
                    IsAimed = action.IsAimed,
                    BonusStep = action.BonusStep
                };
            }

            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            RedrawPlan();
            SyncButtonStates();
            _hud.ShowMainMenu(); // ação bônus concluída → volta ao menu inicial
        }

        private void OnQuickStepClick()
        {
            if (!_active || _controlled == null) return;

            // Verificar se há um movimento selecionado
            int idx = _hud.SelectedSeqIndex;
            if (idx < 0 || idx >= _controlled.actionSequence.Count)
            {
                Debug.Log("Selecione um movimento planejado para usar Passo Rápido");
                return;
            }

            var action = _controlled.actionSequence[idx];
            if (action.Type != ActionType.Move)
            {
                Debug.Log("Passo Rápido só funciona em movimentos");
                return;
            }

            // Toggle: em SP, o PLANEJAMENTO só reserva/devolve o PAB — o DESTINO do passo
            // extra é escolhido na FASE DE AÇÃO (RoundManager.DoBonusStep, clique ao vivo).
            // Em MP isso NÃO é mais possível: DoBonusStep sempre usa o destino PRÉ-decidido
            // (senão o clique ao vivo diverge entre as máquinas — ver commit c7b7f39), então
            // o destino precisa ser escolhido JÁ AQUI, no planejamento, antes de confirmar.
            if (action.IsBonus)
            {
                action.IsBonus = false;
                _controlled.actionSequence[idx] = action;
                _controlled.hasPlannedBonus = false;
                RedrawPlan();
                SyncButtonStates();
                _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
                return;
            }

            if (_controlled.remainingBAP <= 0)
            {
                Debug.Log("PAB insuficiente para Passo Rápido");
                return;
            }

            if (RuntimeMultiplayerSession.IsMultiplayer)
            {
                _quickStepActionIndex = idx;
                EnterQuickStepPicking();
                return;
            }

            action.IsBonus = true;
            _controlled.actionSequence[idx] = action;

            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            RedrawPlan();
            SyncButtonStates();
            _hud.ShowMainMenu(); // ação bônus concluída → volta ao menu inicial
        }

        // ---- Passo Rápido em MP: destino escolhido AGORA (não ao vivo na ação) --------
        private int _quickStepActionIndex = -1;
        private List<Vector2Int> _quickStepReachable = new List<Vector2Int>();

        private void EnterQuickStepPicking()
        {
            var dest = _controlled.plannedAnchor; // destino final do movimento já planejado
            int fp = _controlled.stats.Footprint;
            var blockers = new List<Unit>();
            foreach (var u in _allUnits)
                if (u != _controlled && !u.IsDead) blockers.Add(u);

            _quickStepReachable = _grid.GetReachableAnchors(dest, 1, fp, blockers);
            _quickStepReachable.RemoveAll(a => a == dest);

            _hud.ShowPrompt("Passo extra: clique num tile ao lado do destino");
            SetMode(PlanMode.QuickStepPicking);
            _grid.ClearHighlight();
            _overlay.SetRegion(OverlayLayer.Zone, PlanGeometry.FootprintUnion(_quickStepReachable, fp),
                               Tuning.Get().moveFillColor, Tuning.Get().planMoveEdgeColor);
        }

        private void CommitQuickStep(Vector2Int anchor)
        {
            if (!_quickStepReachable.Contains(anchor)) return;
            if (_quickStepActionIndex < 0 || _quickStepActionIndex >= _controlled.actionSequence.Count) return;

            _controlled.plannedBonusAnchor = anchor;
            _controlled.hasPlannedBonus = true;

            var action = _controlled.actionSequence[_quickStepActionIndex];
            action.IsBonus = true;
            _controlled.actionSequence[_quickStepActionIndex] = action;
            _quickStepActionIndex = -1;

            _hud.HidePrompt();
            SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            RedrawPlan();
            SyncButtonStates();
            _hud.ShowMainMenu();
        }

        private void OnConcentrateClick()
        {
            if (!_active || _controlled == null) return;

            // Concentração agora é um CONTADOR: cada clique adiciona uma (gasta 1 PAB),
            // até acabar o PAB ou a mana projetada encher. Cancela via Desfazer/Limpar.
            // Concentrar é da Mente: custa tempo, não Stamina.
            if (!_controlled.CanFit(ActionType.Concentrate))
            {
                _hud.LogAction($"<color=#6f6a5e>x</color> {_controlled.unitName}: sem tempo na fila para concentrar", _controlled);
                return;
            }
            // 2026-11-29: desconta a Mana das magias já planejadas (antes, com Mana cheia no começo do
            // turno não dava para planejar Concentrar depois de uma magia).
            int projectedMana = _controlled.PlanStartMana - _controlled.PlannedManaCost() + _controlled.plannedConcentrations * _controlled.stats.ConcentrateMana;
            if (projectedMana >= _controlled.PlanMaxMana)
            {
                _hud.LogAction($"{_controlled.unitName} mana ja cheia", _controlled);
                return;
            }
            _controlled.plannedConcentrations++;
            _controlled.actionSequence.Add(new ScheduledAction
            {
                Type = ActionType.Concentrate, Index = 0, IsBonus = false, BonusStep = Vector2Int.zero
            });
            _hud.LogAction($"{_controlled.unitName} planejou concentrar ({_controlled.plannedConcentrations})", _controlled);

            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RedrawPlan();
            _hud.ShowMainMenu(); // ação bônus concluída → volta ao menu inicial
        }

        // ------------------------------------------------------------------ BARRA DE AÇÕES (GDD-020 §9)

        public static string ReactionName(ReactionKind k)
        {
            switch (k)
            {
                case ReactionKind.Dodge:         return "Esquivar";
                case ReactionKind.Block:         return "Bloquear";
                case ReactionKind.CounterAttack: return "Contra-atacar";
                case ReactionKind.Intercept:     return "Interpor";
                case ReactionKind.HitAgain:      return "Hit Again";
                default:                         return "Nenhuma";
            }
        }

        /// <summary>Gira o golpe 90° (R ou botão da barra): vale para os próximos ataques planejados.</summary>
        private void ToggleSwing()
        {
            _controlled.swingVertical = !_controlled.swingVertical;
            BattleFeedback.Status(_controlled, _controlled.swingVertical ? "Golpe vertical" : "Golpe horizontal", new Color(1f, 0.86f, 0.40f));
        }

        private List<BattleHUD.ActionBarItem> BuildActionBar()
        {
            var T = Tuning.Get();
            string Ticks(ActionType t) { int d = TickRules.Duration(_controlled, t, false); return $"{d} {(d == 1 ? "ação" : "ações")}"; }
            var w = WeaponCatalog.Get(_controlled.weaponId);
            var items = new List<BattleHUD.ActionBarItem>
            {
                // Andar (2026-11-14): no toque, a ação vem primeiro — arma o movimento e um toque no tile já põe na fila.
                new BattleHUD.ActionBarItem { Id = "move", Glyph = "➜", Icon = "act_move", Key = "1", Name = "Andar",
                    Tip = () => $"Mostra até onde você anda; toque ou clique no tile de destino. {Ticks(ActionType.Move)}." +
                                (_grid != null && _grid.SqueezeOn && _controlled.stats.Footprint >= 2 ? " Passar por um vão apertado (corpo de N cabe em N−1) custa +1 ação por vão." : ""),
                    Enabled = () => _controlled.CanFit(ActionType.Move),
                    Active = () => _mode == PlanMode.MovePicking,
                    OnClick = _ => OnMoveClick() },
                new BattleHUD.ActionBarItem { Id = "attack", Glyph = "⚔", Icon = "act_attack", Key = "2", Name = "Atacar",
                    Tip = () => $"Clique num inimigo: a forma da arma ({AttackShape.Describe(WeaponCatalog.Get(_controlled.weaponId))}) centraliza nele. " +
                                $"Dano comum: ~{_controlled.stats.PhysicalDamage} num alvo inteiro. {Ticks(ActionType.Attack)}.",
                    Enabled = () => _controlled.CanFit(ActionType.Attack),
                    Active = () => _mode == PlanMode.AttackUnitPicking,
                    OnClick = _ => OnAttackUnitClick() },
                // Mirar livre saiu do planejamento (2026-11-29): virou a reação Hit Again.
                new BattleHUD.ActionBarItem { Id = "spell", Glyph = "◈", Icon = "act_spell", Key = "3", Name = "Magia",
                    Tip = () => $"Abre o catálogo. Física: metade Mana, metade Stamina. Elemental: Mana. Mana {_controlled.AvailableMana}, Stamina {_controlled.remainingBAP}.",
                    Active = () => _hud.SpellDrawerOpen || _mode == PlanMode.SpellTilePicking,
                    OnClick = _ => OnSpellClick() },
                null,
                new BattleHUD.ActionBarItem { Id = "concentrate", Glyph = "✦", Icon = "act_concentrate", Key = "4", Name = "Concentrar",
                    Tip = () => $"Parado, recupera <b>+{_controlled.stats.ConcentrateMana} Mana</b>. {Ticks(ActionType.Concentrate)}. Shift: até encher a fila ou a Mana.",
                    Enabled = () => _controlled.CanFit(ActionType.Concentrate),
                    Badge = () => _controlled.plannedConcentrations > 0 ? "×" + _controlled.plannedConcentrations : $"{_controlled.ProjectedManaEnd}/{_controlled.PlanMaxMana}",
                    OnClick = fill => AddRepeat(OnConcentrateClick, ActionType.Concentrate, fill) },
                new BattleHUD.ActionBarItem { Id = "breathe", Glyph = "❂", Icon = "act_breathe", Key = "5", Name = "Respirar",
                    Tip = () => $"Parado, recupera <b>+{T.breatheStamina} Stamina</b>. {Ticks(ActionType.Breathe)}. Shift: até encher a fila ou a Stamina.",
                    Enabled = () => _controlled.CanFit(ActionType.Breathe),
                    Badge = () => { int n = CountPlanned(ActionType.Breathe); return n > 0 ? "×" + n : $"{_controlled.ProjectedStaminaEnd}/{_controlled.PlanMaxStamina}"; },
                    OnClick = fill => AddRepeat(OnBreatheClick, ActionType.Breathe, fill) },
                new BattleHUD.ActionBarItem { Id = "item", Glyph = "⬢", Icon = "act_potion", Key = "6", Name = "Poção",
                    Tip = () => $"Bebe uma poção da mochila: recupera na hora em que a ação termina. {Ticks(ActionType.UseItem)}.",
                    Enabled = () => _controlled.CanFit(ActionType.UseItem) && FreePotions().Count > 0,
                    Badge = () => { int n = FreePotions().Count; return n > 0 ? "×" + n : ""; },
                    OnClick = _ => OnUseItemClick() },
                new BattleHUD.ActionBarItem { Id = "wait", Glyph = "…", Icon = "act_wait", Key = "7", Name = "Esperar",
                    Tip = () => $"Passa {Ticks(ActionType.Wait)} sem agir (a Stamina e a Mana seguem voltando). Shift: até o próximo ponto de decisão.",
                    Enabled = () => _controlled.CanFit(ActionType.Wait),
                    Badge = () => { int n = CountPlanned(ActionType.Wait); return n > 0 ? "×" + n : ""; },
                    OnClick = fill => AddRepeat(OnWaitClick, ActionType.Wait, fill) },
                // Reação padrão saiu (2026-11-29): reações v2 não têm reação padrão.
            };
            // Esperar saiu da barra por enquanto (2026-11-30); o tutorial ainda usa nas lições de tick/Interpor.
            if (!TutorialHud.Active) items.RemoveAll(i => i != null && i.Id == "wait");
            else items.RemoveAll(i => i != null && i.Id == "item");   // tutorial: Esperar fica com a tecla 7
            // Tutorial (GDD-027): só as ações da lição atual aparecem e funcionam.
            if (TutorialHud.Active && TutorialHud.Actions != null)
            {
                items.RemoveAll(it => it != null && !TutorialHud.Actions.Contains(it.Id));
                items.RemoveAll(it => it == null); // sem separadores de grupo vazios no tutorial
            }
            return items;
        }

        /// <summary>Tutorial (GDD-027): reconstrói a barra de ações com o foco atual (filtra por lição).</summary>
        public void RebuildActionBar()
        {
            if (_active && _hud != null) _hud.SetActionBarItems(BuildActionBar());
        }

        private static string ReactionIcon(ReactionKind k)
        {
            switch (k)
            {
                case ReactionKind.Dodge:         return "dodge";
                case ReactionKind.Block:         return "def";
                case ReactionKind.CounterAttack: return "dmg";
                case ReactionKind.Intercept:     return "intercept";
                case ReactionKind.HitAgain:       return "eye";
                default:                         return "r_none";
            }
        }

        /// <summary>Postura do plano (lista do cartão da unidade): vale para o round inteiro que está sendo planejado.</summary>
        public void SetPosture(Posture posture)
        {
            if (!_active || _controlled == null || _controlled.plannedPosture == posture) return;
            if (TutorialHud.Active && TutorialHud.Actions != null && !TutorialHud.Actions.Contains("posture")) return;
            _controlled.plannedPosture = posture;
            _hud.LogAction($"{_controlled.unitName}: postura {PostureRules.Name(posture)} ({PostureRules.Effect(posture)})", _controlled);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);   // Mana/Stamina do plano mudam com a postura
            RedrawPlan();   // a postura muda Mana/Stamina e aparece no rascunho (Visão arcana)
        }

        private int CountPlanned(ActionType t)
        {
            int n = 0;
            foreach (var a in _controlled.actionSequence) if (a.Type == t) n++;
            return n;
        }

        /// <summary>Clique = 1 vez; Shift = repete até não caber mais (fila ou recurso cheio).</summary>
        private void AddRepeat(System.Action add, ActionType t, bool fill)
        {
            int guard = 0;
            do
            {
                int before = _controlled.actionSequence.Count;
                add();
                if (_controlled.actionSequence.Count == before) break;
            } while (fill && _controlled.CanFit(t) && ++guard < 32);
            _hud.RefreshActionBar();
        }

        /// <summary>Poções da mochila que ainda não estão no plano deste round.</summary>
        private List<string> FreePotions()
        {
            var free = new List<string>();
            if (_controlled == null) return free;
            var left = new List<string>(_controlled.plannedItems);
            foreach (var id in _controlled.backpack)
            {
                if (!Loot.IsPotion(id)) continue;
                if (left.Remove(id)) continue;
                free.Add(id);
            }
            return free;
        }

        private void OnUseItemClick()
        {
            if (!_active || _controlled == null) return;
            if (!_controlled.CanFit(ActionType.UseItem))
            { _hud.LogAction($"<color=#6f6a5e>x</color> {_controlled.unitName}: sem tempo na fila para a poção", _controlled); return; }
            var kinds = new List<string>();
            foreach (var id in FreePotions()) if (!kinds.Contains(id)) kinds.Add(id);
            if (kinds.Count == 0) { _hud.ShowPlanNote("Nenhuma poção na mochila."); return; }
            if (kinds.Count == 1) { PlanPotion(kinds[0]); return; }
            var opts = new List<(string, System.Action)>();
            foreach (var k in kinds) { var kk = k; opts.Add(($"{Loot.NameOf(kk)}  <size=12>{Loot.EffectText(kk)}</size>", () => { _hud.HideReactionMenu(); PlanPotion(kk); })); }
            opts.Add(("Cancelar", () => _hud.HideReactionMenu()));
            _hud.ShowChoiceTitled("POÇÃO", "Qual poção beber?", opts.ToArray());
        }

        private void PlanPotion(string id)
        {
            _controlled.plannedItems.Add(id);
            _controlled.actionSequence.Add(new ScheduledAction { Type = ActionType.UseItem, Index = _controlled.plannedItems.Count - 1 });
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            _hud.LogAction($"⬢ {_controlled.unitName} planejou <b>{Loot.NameOf(id)}</b>", _controlled);
            SyncButtonStates();
            RedrawPlan();
            _hud.RefreshActionBar();
        }

        private void OnBreatheClick()
        {
            if (!_active || _controlled == null) return;
            if (!_controlled.CanFit(ActionType.Breathe))
            { _hud.LogAction($"<color=#6f6a5e>x</color> {_controlled.unitName}: sem tempo na fila para respirar", _controlled); return; }
            int projected = _controlled.PlanStartStamina - _controlled.PlannedStaminaCost() + CountPlanned(ActionType.Breathe) * Tuning.Get().breatheStamina;
            if (projected >= _controlled.PlanMaxStamina)
            { _hud.LogAction($"{_controlled.unitName}: Stamina já cheia", _controlled); return; }
            _controlled.actionSequence.Add(new ScheduledAction { Type = ActionType.Breathe, Index = 0, IsBonus = false, BonusStep = Vector2Int.zero });
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RedrawPlan();
        }

        private void OnWaitClick()
        {
            if (!_active || _controlled == null) return;
            if (!_controlled.CanFit(ActionType.Wait)) return;
            _controlled.actionSequence.Add(new ScheduledAction { Type = ActionType.Wait, Index = 0, IsBonus = false, BonusStep = Vector2Int.zero });
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RedrawPlan();
        }

        private void OnIncrementClick()
        {
            if (!_active || _controlled == null) return;

            int idx = _hud.SelectedSeqIndex;
            if (idx < 0 || idx >= _controlled.actionSequence.Count)
            {
                Debug.Log("Selecione uma ação na sequência para incrementar");
                return;
            }

            var action = _controlled.actionSequence[idx];
            if (action.IsBonus)
            {
                // Remover bônus: devolve PAB
                action.IsBonus = false;
                _controlled.actionSequence[idx] = action;
            }
            else
            {
                // Aplicar bônus: gasta PAB
                var probe = action; probe.IsBonus = true;
                if (_controlled.remainingBAP < TickRules.StaminaCost(_controlled, probe))
                {
                    _hud.LogAction($"<color=#6f6a5e>x</color> {_controlled.unitName}: Stamina insuficiente", _controlled);
                    return;
                }
                action.IsBonus = true;
                _controlled.actionSequence[idx] = action;
            }

            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            RedrawPlan();
            SyncButtonStates();
            _hud.ShowMainMenu(); // ação bônus concluída → volta ao menu inicial
        }

        private void OnAimClick()
        {
            if (!_active || _controlled == null) return;

            int idx = _hud.SelectedSeqIndex;
            if (idx < 0 || idx >= _controlled.actionSequence.Count)
            {
                Debug.Log("Selecione um ataque planejado para usar Mirar");
                return;
            }

            var action = _controlled.actionSequence[idx];
            if (action.Type != ActionType.Attack)
            {
                Debug.Log("Mirar só funciona em ataques");
                return;
            }

            if (action.IsAimed)
            {
                // Remover mira: devolve PAB
                _controlled.actionSequence[idx] = new ScheduledAction
                {
                    Type = action.Type,
                    Index = action.Index,
                    IsBonus = action.IsBonus,
                    IsAimed = false,
                    BonusStep = action.BonusStep
                };
            }
            else
            {
                // Aplicar mira: gasta PAB
                if (_controlled.remainingBAP < Tuning.Get().staminaAim)
                {
                    _hud.ShowPlanNote("Stamina insuficiente para Mirar");
                    return;
                }
                _controlled.actionSequence[idx] = new ScheduledAction
                {
                    Type = action.Type,
                    Index = action.Index,
                    IsBonus = action.IsBonus,
                    IsAimed = true,
                    BonusStep = action.BonusStep
                };
            }

            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            RedrawPlan();
            SyncButtonStates();
            _hud.ShowMainMenu(); // ação bônus concluída → volta ao menu inicial
        }

        // ------------------------------------------------------------------ PICKING: MOVIMENTO

        // ------------------------------------------------------------------ RANGE PREVIEW

        // GDD-020 §5: o alcance de ataque é só um CONTORNO vermelho, a partir da posição
        // PLANEJADA (o fantasma), não da atual. A área de andada é do GroundOverlay.
        /// <summary>Células em que quem estiver é alcançado por um golpe de <paramref name="u"/>, com o terreno alto.</summary>
        private HashSet<Vector2Int> ReachCells(Unit u)
        {
            var from = u.anchor; int fp = u.stats.Footprint, range = u.EffectiveAttackRange; bool ranged = u.IsRanged; int side = range + (ranged ? HighGround.MaxSteps : 0);
            var set = new HashSet<Vector2Int>();
            for (int x = from.x - side; x < from.x + fp + side; x++)
                for (int y = from.y - side; y < from.y + fp + side; y++)
                {
                    var c = new Vector2Int(x, y);
                    if (!_grid.IsAnchorInBounds(c, 1)) continue;
                    if (GridManager.FootprintGap(from, fp, c, 1) <= HighGround.Range(range, ranged, HighGround.Levels(_grid, from, fp, c, 1))) set.Add(c);
                }
            return set;
        }


        /// <summary>Em Idle, hover em inimigo mostra o range DELE em vermelho.</summary>
        private void UpdateEnemyRangeHover()
        {
            if (_controlled == null) return;
            var hovered = HitUnitWithCollider();
            bool isEnemy = hovered != null && !hovered.IsDead && hovered.team != _controlled.team;
            if (isEnemy)
            {
                if (_rangeHoverUnit != hovered)
                {
                    _rangeHoverUnit = hovered;
                    ShowEnemyRange(hovered);
                }
            }
            else if (_rangeHoverUnit != null)
            {
                ClearEnemyRange();
            }
        }

        /// <summary>Alcance do inimigo como região na camada Targets.</summary>
        private void ShowEnemyRange(Unit enemy)
        {
            var fill = Tuning.Get().enemyRangeColor;
            var edge = fill;
            fill.a *= 0.4f;
            edge.a = Mathf.Max(0.55f, edge.a);
            _overlay.SetRegion(OverlayLayer.Targets,
                ReachCells(enemy), fill, edge);
        }

        private void ClearEnemyRange()
        {
            _rangeHoverUnit = null;
            if (_overlay != null) _overlay.Clear(OverlayLayer.Targets);
        }

        private void ClearOverlay()
        {
            _rangeHoverUnit = null;
            if (_overlay != null) _overlay.ClearAll();
            if (_marks != null) _marks.Hide();
        }

        private void EnterMovePicking()
        {
            _grid.ClearHighlight();   // destaque de uma mira de magia anterior
            SetMode(PlanMode.MovePicking);
            // Depois do SetMode: sair da mira da Muralha muda o plano e, com ele, de onde a andada parte.
            RefreshMoveZone();
        }

        /// <summary>Recalcula os destinos a partir da posição planejada e pinta a área de Andar (união das pegadas).</summary>
        /// <summary>De onde a andada armada parte: o fim do plano, ou antes do bloco cujo destino está sendo trocado.</summary>
        private Vector2Int MoveOrigin => _retargetIdx >= 0 ? PositionBefore(_retargetIdx) : _controlled.plannedAnchor;

        /// <summary>O campo previsto depois das Muralhas da fila (até o passo que está sendo trocado, se for o caso); null sem nenhuma.</summary>
        private System.IDisposable Ahead() => PlanSimulator.Ahead(_controlled, _retargetIdx);

        private void RefreshMoveZone()
        {
            using var ahead = Ahead();
            int fp = _controlled.stats.Footprint;
            _reachDist = _grid.GetReachableAnchorDistances(MoveOrigin, _controlled.PlannedMoveStep(_retargetIdx, MoveOrigin),   // com a Pressa que está na fila
                             fp, BlockerUnits(_controlled));
            _reachable = new List<Vector2Int>(_reachDist.Keys);
            _overlay.SetRegion(OverlayLayer.Zone, PlanGeometry.FootprintUnion(_reachable, fp),
                               Tuning.Get().moveFillColor, Tuning.Get().planMoveEdgeColor);
        }

        private void CommitMove(Vector2Int dest)
        {
            _controlled.plannedPath.Add(dest);
            _controlled.plannedAnchor = dest;
            _controlled.actionSequence.Add(new ScheduledAction
                { Type = ActionType.Move, Index = _controlled.plannedMoveCount, IsBonus = false, BonusStep = Vector2Int.zero });
            _controlled.plannedMoveCount++;

            SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RedrawPlan();
        }

        // ------------------------------------------------------------------ PICKING: ATAQUE UNIDADE

        private void EnterAttackUnitPicking()
        {
            _targetableEnemies.Clear();
            foreach (var u in _allUnits)
                if (!u.IsDead && u.team != _controlled.team)
                    _targetableEnemies.Add(u);

            // A mira destaca o FOOTPRINT do alvo sob o cursor (SetTargeted) e a forma real do golpe.
            SetMode(PlanMode.AttackUnitPicking);
            // 2026-12-05: a mira aceita SEMPRE uma célula livre ao alcance (mira livre, sem alvo): inimigo ou chão.
            RefreshAttackAim();
            _hud.ShowPlanNote(CurveFreeAim() ? "Curva: clique num inimigo ou numa célula livre (mira livre). R gira o golpe."
                                             : "Clique num inimigo ou num tile da faixa vermelha (mira livre). R gira o golpe.");
        }

        /// <summary>Faixa de ataque (células miráveis) e pegada de cada inimigo, a partir da posição planejada.</summary>
        private void RefreshAttackAim()
        {
            using var ahead = Ahead();
            var from = _controlled.plannedAnchor; int fp = _controlled.stats.Footprint;
            int reach = _controlled.EffectiveAttackRange; bool ranged = _controlled.IsRanged;
            // Terreno alto (2026-12-27): cada célula com o alcance até ela; a arma à distância cresce de cima, a espada encolhe em outro patamar.
            // Obstáculo que cai (árvore, rocha, crista) também é mirável (2026-12-24, Marcus: "não é possível atacar obstáculos").
            _attackable = new List<Vector2Int>(PlanGeometry.RangeBand(from, fp, ranged ? reach + HighGround.MaxSteps : reach,
                c => IsAimableCell(c) && GridManager.FootprintGap(from, fp, c, 1) <= HighGround.Range(reach, ranged, HighGround.AimLevels(_grid, from, fp, c))));
            var T = Tuning.Get();
            _overlay.SetRegion(OverlayLayer.Zone, _attackable, T.planAttackFillColor, T.planAttackEdgeColor);
            _overlay.Clear(OverlayLayer.Targets); var where = WhereAhead();   // depois das Rajadas da fila
            foreach (var u in _targetableEnemies)
            {
                if (u == null || u.IsDead) continue; var at = where(u);
                bool inRange = GridManager.FootprintGap(from, fp, at, u.stats.Footprint) <= _controlled.RangeTo(from, at, u.stats.Footprint);
                _overlay.AddFootprint(OverlayLayer.Targets, at, u.stats.Footprint,
                    inRange ? T.planTargetInColor : T.planTargetOutColor,
                    inRange ? Color.white : T.planWarnColor, !inRange);
            }
        }

        /// <summary>Hover da mira de ataque: forma real do golpe, etiqueta no chão e clique.</summary>
        private void UpdateAttackPreview()
        {
            if (AimOverUI()) { HoverTarget(null); ShowAttackIdle(); return; }

            var from = _controlled.plannedAnchor; int fp = _controlled.stats.Footprint;
            var weapon = WeaponCatalog.Get(_controlled.weaponId);
            var bodies = PlanSimulator.BodiesAhead(_controlled, _allUnits, out int me); bool ranged = _controlled.IsRanged;
            bool Caught(int i) => AttackResolver.Catches(_controlled, from, bodies[i].Anchor, bodies[i].Size, 0, ranged);

            var hovered = AimUnit();
            if (hovered != null && !hovered.IsDead && hovered.team != _controlled.team)
            {
                HoverTarget(hovered);
                int idx = 0;
                foreach (var u in _allUnits)
                {
                    if (u == null || u.IsDead) continue;
                    if (u == hovered) break;
                    idx++;
                }
                var at = bodies[idx].Anchor; int size = hovered.stats.Footprint;
                var p = PlanPreview.AttackUnit(weapon, from, fp, _controlled.RangeTo(from, at, size), _controlled.swingVertical,
                                               bodies, me, idx, _controlled.stats.ShapeTiles, AttackResolver.ClampAim(_controlled, from, AttackShape.Center(at, size)), Caught);
                p.Label += HighGround.Note(ranged, HighGround.Levels(_grid, from, fp, at, size), !p.Clamped);
                DrawAttackShape(p);
                if (!AimClicked) return;
                CommitAttackUnit(hovered);
                var keys = Keyboard.current;
                if (keys != null && keys.shiftKey.isPressed)
                    while (_controlled.CanFit(ActionType.Attack)) CommitAttackUnit(hovered);
                if (!p.Good) WarnAttack(p);
                else if (p.Clamped) _hud.ShowPlanNote($"{hovered.unitName} está fora do alcance: o golpe sai no campo, no alcance máximo, na direção dele (sem bônus de mira livre).");
                return;
            }

            HoverTarget(null);
            var cell = AimCell();
            if (!cell.HasValue) { ShowAttackIdle(); return; }

            if (_attackable.Contains(cell.Value))
            {
                var p = PlanPreview.Attack(weapon, from, fp, cell.Value, _controlled.swingVertical, false,
                                           bodies, me, _controlled.stats.ShapeTiles, Caught);
                if (p.Enemies.Count > 0) { var b = bodies[p.Enemies[0].Index]; p.Label += HighGround.Note(ranged, HighGround.Levels(_grid, from, fp, b.Anchor, b.Size)); }
                // Golpe que só pega obstáculo: forma vermelha e etiqueta com o que racha, sem aviso de "golpe no vazio".
                string blockLabel = p.EnemyTiles == 0 && p.AllyTiles == 0 ? BlockLabel(p.Cells) : null;
                bool onBlock = blockLabel != null;
                if (onBlock) p.Label = blockLabel;
                DrawAttackShape(p, onBlock);
                if (!AimClicked) return;
                CommitAttackTile(cell.Value);
                if (!p.Good && !onBlock) WarnAttack(p);
                return;
            }

            // Fora da faixa (ou no próprio corpo): célula vermelha e recusa.
            var bad = Tuning.Get().planInvalidColor;
            _overlay.Clear(OverlayLayer.Preview);
            AddPreviewFoot(cell.Value, 1, bad, 0.5f);
            bool fixedBlock = _grid.IsBlockedCell(cell.Value) && !_grid.TryBlockAt(cell.Value, out _);
            string why = fixedBlock ? "Esse obstáculo não cai" : PlanPreview.OutOfBandLabel + HighGround.Note(ranged, HighGround.AimLevels(_grid, from, fp, cell.Value), false);
            Marks?.ShowTag(cell.Value, 1, why, PlanFieldMarks.TagKind.Bad);
            if (AimClicked)
                _hud.ShowPlanNote(fixedBlock ? "Esse obstáculo não cai (parede da borda ou objeto fixo): mire num inimigo, no chão ou numa árvore, rocha ou crista."
                                             : $"{PlanPreview.OutOfBandLabel}: clique no inimigo ou num tile da faixa vermelha.");
        }

        /// <summary>Realce vermelho na unidade sob o cursor (null = nenhuma).</summary>
        private void HoverTarget(Unit target)
        {
            if (_lastTargetedUnit == target) return;
            if (_lastTargetedUnit != null) _lastTargetedUnit.SetTargeted(false);
            if (target != null) target.SetTargeted(true);
            _lastTargetedUnit = target;
        }

        /// <summary>Nada sob a mira: só a etiqueta de alcance no inimigo mais perto.</summary>
        private void ShowAttackIdle()
        {
            ClearPreview();
            var from = _controlled.plannedAnchor; int fp = _controlled.stats.Footprint;
            Unit near = null; int best = int.MaxValue; var where = WhereAhead();
            foreach (var u in _targetableEnemies)
            {
                if (u == null || u.IsDead) continue;
                int g = GridManager.FootprintGap(from, fp, where(u), u.stats.Footprint);
                if (g < best) { best = g; near = u; }
            }
            int reach = near != null ? _controlled.RangeTo(from, where(near), near.stats.Footprint) : 0;
            if (near != null)
                Marks?.ShowTag(where(near), near.stats.Footprint, PlanPreview.TargetRangeLabel(best, reach),
                               best <= reach ? PlanFieldMarks.TagKind.Bad : PlanFieldMarks.TagKind.Warn);
        }

        /// <summary>Forma do golpe no chão (vermelha; âmbar se não pega inimigo ou pega aliado) e a etiqueta embaixo dela.</summary>
        private void DrawAttackShape(AttackPreview p, bool onBlock = false)
        {
            var T = Tuning.Get();
            bool good = p.Good || onBlock;
            var color = good ? T.planShapeGoodColor : T.planShapeWarnColor;
            var edge = color; edge.a = 0.85f;
            var cells = new List<Vector2Int>();
            Vector2Int min = p.Aim, max = p.Aim;
            foreach (var c in p.Cells)
            {
                if (!IsAimableCell(c)) continue;
                cells.Add(c);
                min = Vector2Int.Min(min, c); max = Vector2Int.Max(max, c);
            }
            _overlay.Clear(OverlayLayer.Preview);
            _overlay.AddCells(OverlayLayer.Preview, cells, color, edge);
            // A etiqueta vai na frente do quadrado que envolve a forma, para não cobrir o golpe.
            int size = Mathf.Max(max.x - min.x, max.y - min.y) + 1;
            var anchor = new Vector2Int((min.x + max.x + 1 - size) / 2, (min.y + max.y + 1 - size) / 2);
            Marks?.ShowTag(anchor, size, p.Label + PlanPreview.SwingSuffix(p.Vertical),
                           good ? PlanFieldMarks.TagKind.Bad : PlanFieldMarks.TagKind.Warn);
        }

        /// <summary>Célula onde a mira pode cair: chão livre ou bloco que cai (árvore, rocha, crista; 2026-12-24).</summary>
        private bool IsAimableCell(Vector2Int c) =>
            _grid.IsAnchorInBounds(c, 1) || (_grid.IsCellDrawn(c) && _grid.TryBlockAt(c, out _));

        /// <summary>"Racha a árvore (12/20)" para os blocos que a forma do golpe cobre; null se não cobre nenhum.</summary>
        private string BlockLabel(List<Vector2Int> cells)
        {
            if (cells == null) return null;
            var seen = new HashSet<BlockId>(); var parts = new List<string>();
            foreach (var c in cells)
            {
                if (!_grid.TryBlockAt(c, out var id) || !seen.Add(id)) continue;
                if (_grid.BlockInfo(c, out string label, out int hp, out int max)) parts.Add($"{label} ({hp}/{max})");
            }
            if (parts.Count == 0) return null;
            return "Racha " + (parts.Count == 1 ? parts[0] : string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " e " + parts[parts.Count - 1]);
        }

        private void WarnAttack(AttackPreview p) =>
            _hud.ShowPlanNote($"Posto na fila, mas atenção: {char.ToLowerInvariant(p.Label[0])}{p.Label.Substring(1)}.");

        /// <summary>A Curva está pronta agora ou já está na fila antes deste ataque?</summary>
        private bool CurveFreeAim()
        {
            if (_controlled == null) return false;
            if (_controlled.curveReady) return true;
            foreach (var ps in _controlled.plannedSpells)
            {
                var d = ps.Def;
                if (d != null && d.effect == SpellEffect.PrepCurve) return true;
            }
            return false;
        }

        private void CommitAttackUnit(Unit target)
        {
            if (target == null || target.IsDead) return;

            var atk = new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = target, Vertical = _controlled.swingVertical };
            _controlled.plannedAttacks.Add(atk);

            _controlled.actionSequence.Add(new ScheduledAction
            {
                Type = ActionType.Attack,
                Index = _controlled.plannedAttacks.Count - 1,
                IsBonus = false,
                BonusStep = Vector2Int.zero
            });

            SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RedrawPlan();
        }

        // ------------------------------------------------------------------ PICKING: ATAQUE TILE

        private void CommitAttackTile(Vector2Int anchor)
        {
            if (!_attackable.Contains(anchor)) return;

            var atk = new PlannedAttack { Mode = AttackMode.Tile, TargetTile = anchor, Vertical = _controlled.swingVertical };   // célula mirada
            _controlled.plannedAttacks.Add(atk);

            _controlled.actionSequence.Add(new ScheduledAction
            {
                Type = ActionType.Attack,
                Index = _controlled.plannedAttacks.Count - 1,
                IsBonus = false,
                BonusStep = Vector2Int.zero
            });

            SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RedrawPlan();
        }

        // Passo Rápido não tem picking no planejamento: o destino do passo é escolhido na
        // fase de ação (ver RoundManager.DoBonusStep). Aqui só reserva o PAB (OnQuickStepClick).

        // ------------------------------------------------------------------ CANCEL / UNDO

        private void OnUndoClick()
        {
            if (!_active || _controlled == null) return;
            if (AimingWall && WallPending) { if (_wallPick != 0) _wallPick = 0; else _wallPieces.RemoveAt(_wallPieces.Count - 1); ClearPreview(); RefreshDock(); return; }   // desfaz o último bloco, não a fila
            if (_controlled.actionSequence.Count == 0) return;

            var last = _controlled.actionSequence[_controlled.actionSequence.Count - 1];
            if (last.Type == ActionType.Spell && _mode == PlanMode.SpellTilePicking) { _pendingSpell = null; SetMode(PlanMode.Idle); }
            PlanEditor.RemoveAt(_controlled, _controlled.actionSequence.Count - 1);
            if (_mode == PlanMode.MovePicking) SetMode(PlanMode.Idle);
            RedrawPlan();
            RefreshArmedArea();
        }

        private void OnClearClick()
        {
            if (!_active || _controlled == null) return;
            // O teste de "plano vazio" olhava só andar/atacar/concentrar: com um plano só de magia,
            // Limpar não fazia nada. A sequência é a fonte da verdade.
            if (_controlled.actionSequence.Count == 0 && _controlled.plannedSpells.Count == 0
                && _controlled.plannedMoveCount == 0 && _controlled.plannedAttacks.Count == 0 && _controlled.plannedConcentrations == 0
                && _controlled.plannedItems.Count == 0) return;

            PlanEditor.Clear(_controlled);
            _pendingSpell = null;
            _grid.ClearHighlight();
            if (_mode != PlanMode.Idle) SetMode(PlanMode.Idle);
            RedrawPlan();
        }

        /// <summary>Toggle BAP direto no chip da sequência.</summary>
        private void OnSeqChipToggled(int index)
        {
            if (!_active || _controlled == null) return;
            if (index < 0 || index >= _controlled.actionSequence.Count) return;

            var action = _controlled.actionSequence[index];
            _hud.SelectSeqIndex(index);
            _hud.OnSeqChipToggled = null; // evita loop

            if (action.Type == ActionType.Attack)
                OnPowerStrikeClick();
            else if (action.Type == ActionType.Move)
                OnQuickStepClick();

            _hud.OnSeqChipToggled = OnSeqChipToggled;
        }

        // ------------------------------------------------------------------ PONTEIRO

        /// <summary>O Esc tem dono aqui (janela aberta ou algo armado)? O menu da Sandbox não abre junto.</summary>
        public bool ConsumesBack => IsPicking || (_hud != null && _hud.HasOpenPopup);

        /// <summary>Esc, nesta ordem: fecha a janela, desarma o que estiver armado; sem nada disso, quem responde é o menu do jogo. Não desfaz.</summary>
        private void HandleBack()
        {
            if (_hud.CloseOpenPopup()) { BackHandledFrame = Time.frameCount; return; }
            if (_hasPending) { CancelPending(); BackHandledFrame = Time.frameCount; return; }
            if (_mode == PlanMode.Idle) return;   // nada armado: o Esc é do menu do jogo (SandboxController)
            BackHandledFrame = Time.frameCount;
            if (_mode == PlanMode.SpellTilePicking)
            {
                if (_wallPick != 0) { _wallPick = 0; ClearPreview(); RefreshDock(); return; }   // empurrar: Esc só desfaz a escolha da parede
                if (_wallPieces.Count > 0) { FinishWall(); return; }   // Muralha: Esc fecha com os blocos já escolhidos
                _pendingSpell = null; ClearPreview();
            }
            else { _quickStepActionIndex = -1; _hud.HidePrompt(); }
            SetMode(PlanMode.Idle);
        }

        /// <summary>Teclas que valem em qualquer modo. true = o quadro já foi usado.</summary>
        private bool HandlePlanKeys()
        {
            // Tutorial (anexo §2.6): com um card de feedback aberto, Espaço/Enter são do card — não do plano.
            bool card = TutorialHud.Active && TutorialHud.BlockPlanInput;
            if (card && _mode == PlanMode.Idle) return false;
            if (_hud.HandleActionBarKeys()) return true;
            var kb = Keyboard.current;
            if (card || kb == null) return false;

            // R gira o golpe 90° (2026-11-30): horizontal ↔ vertical; vale para os próximos ataques planejados.
            if (kb.rKey.wasPressedThisFrame && (_mode == PlanMode.Idle || _mode == PlanMode.AttackUnitPicking)) { ToggleSwing(); RefreshDock(); }
            else if (kb.rKey.wasPressedThisFrame && AimingWall) NextWallMode();   // Muralha: formato, ou empurrar por explodir
            if (kb.backspaceKey.wasPressedThisFrame && (_controlled.actionSequence.Count > 0 || (AimingWall && WallPending)) && TutorialHud.AllowsRound("undo"))
            { OnUndoClick(); return true; }
            if (!kb.enterKey.wasPressedThisFrame && !kb.numpadEnterKey.wasPressedThisFrame && !kb.spaceKey.wasPressedThisFrame)
                return false;
            if (AimingWall && _wallPieces.Count > 0) { FinishWall(); return true; }   // com blocos na mão, Enter só termina a parede; o próximo confirma o round
            // Confirmar: desarma e fecha o round.
            FlushPendingWall();
            _pendingSpell = null;
            if (_mode != PlanMode.Idle) SetMode(PlanMode.Idle);
            if (_controlled.actionSequence.Count > 0 && TutorialHud.AllowsRound("confirm")) OnConfirmRequested?.Invoke();
            return true;
        }

        /// <summary>Nada entra na fila sem ação armada: o clique no campo diz o que fazer.</summary>
        private void WarnIdleClick()
        {
            if (!PointerInput.ClickThisFrame || PointerOverUI()) return;
            if (TutorialHud.Active && TutorialHud.BlockPlanInput) return;
            var unit = HitUnitWithCollider();
            if (unit != null && !unit.IsDead && unit.IsHostileTo(_controlled))
            {
                if (TutorialHud.Allows("attack")) _hud.ShowPlanNote("Arme Atacar (2) e clique no inimigo.");
            }
            else if (unit == null && HitCell().HasValue && TutorialHud.Allows("move"))
                _hud.ShowPlanNote("Escolha uma ação na doca (1 a 6).");
        }

        private bool PointerOverUI()
        {
            // O EventSystem UGUI não enxerga UI Toolkit. Usa o picking real do painel
            // do BattleHUD (fix 2026-11-10: clique em botões da HUD vazava pro grid,
            // impedindo confirmar intenções pelo botão).
            return _hud != null && _hud.IsPointerOverUI();
        }

        private bool CanReachFrom(Vector2Int from, Vector2Int to, int step)
        {
            // Espremer: a andada planejada atravessa vãos (a lista antiga é estrita e só serve à resolução e à IA antiga).
            return to == from || _grid.GetReachableAnchorDistances(from, step, _controlled.stats.Footprint,
                                                                   BlockerUnits(_controlled)).ContainsKey(to);
        }

        // ---------------------------------------------------------------- MAGIA (GDD-019)
        private SpellDef _pendingSpell;

        /// <summary>Botão Magia (tecla 3): desarma o que estiver armado e abre ou fecha a gaveta.</summary>
        private void OnSpellClick()
        {
            if (_mode != PlanMode.Idle)
            {
                if (_mode == PlanMode.SpellTilePicking) FlushPendingWall();
                _pendingSpell = null; _quickStepActionIndex = -1;
                SetMode(PlanMode.Idle);
            }
            _hud.ToggleSpellMenu();
        }

        private void OnSpellCast(string spellId, int flags)
        {
            if (!_active || _controlled == null) return;
            var s = SpellCatalog.Get(spellId);
            if (s == null) { Debug.LogWarning($"[Plano] magia desconhecida: {spellId}"); return; }
            ContinueSpellPick(SpellBoosts.Apply(s, flags));
        }

        /// <summary>Segue com a magia (já com incrementos): sem alvo entra direto; com alvo abre a mira.</summary>
        private void ContinueSpellPick(SpellDef s)
        {
            if (!_active || _controlled == null || s == null) return;
            if (!_controlled.CanFitSpell(s, out string why))
            {
                Debug.Log($"[Plano] {_controlled.unitName} não pode conjurar {s.id}: {why} (ticks livres {_controlled.remainingAP}, Mana {_controlled.AvailableMana}, Stamina {_controlled.remainingBAP})");
                _hud.ShowPlanNote($"{s.displayName}: {why}"); return;
            }
            if (s.effect != SpellEffect.Leap && (s.range < 0 || s.range == 0))
            {
                AppendSpell(s, null, _controlled.plannedAnchor);
                return;
            }
            _pendingSpell = s;
            EnterSpellTilePicking(s);
            _hud.ShowPlanNote($"{s.displayName}: escolha o {(s.effect == SpellEffect.Leap || s.effect == SpellEffect.Teleport ? "destino" : "alvo")} (alcance {SpellResolver.Reach(_controlled, s, _controlled.PlannedMoveStep(-1, _controlled.plannedAnchor))}{(s.area > 0 ? $", área {s.area}" : "")}). Esc cancela.");
        }

        private void EnterSpellTilePicking(SpellDef s)
        {
            ResetWallAim();
            SetMode(PlanMode.SpellTilePicking);
            RefreshSpellZone();
        }

        /// <summary>Recalcula os alvos da magia armada a partir da posição planejada e repinta a área.</summary>
        private void RefreshSpellZone()
        {
            using var ahead = Ahead(); var s = _pendingSpell;
            var from = _controlled.plannedAnchor;
            _attackable.Clear();
            int fp = _controlled.stats.Footprint;
            int reach = SpellResolver.Reach(_controlled, s, _controlled.PlannedMoveStep(-1, from));
            if (s.effect == SpellEffect.Barrier)
            {   // Muralha: o cursor é o meio de um bloco 4×4, sem bônus de terreno alto (a regra não usa)
                _spellObjects.Clear(); int w = SpellResolver.WallSize;
                for (int x = from.x - reach - w; x <= from.x + fp + reach; x++) for (int y = from.y - reach - w; y <= from.y + fp + reach; y++)
                { var p = new Vector2Int(x, y); if (GridManager.FootprintGap(from, fp, p, w) <= reach) _attackable.Add(p); }
                ShowSpellZone(s, from, fp); return;
            }
            bool high = SpellResolver.UsesHeight(s); int budget = reach + fp + (high ? HighGround.MaxSteps : 0);   // folga para o bônus de terreno alto
            for (int dx = -budget; dx <= budget; dx++)
            for (int dy = -budget; dy <= budget; dy++)
            {
                var a = new Vector2Int(from.x + dx, from.y + dy);
                if (!_grid.IsAnchorInBounds(a, fp)) continue;
                // Terreno alto (2026-12-27): +1 célula por patamar acima do ponto mirado, −1 abaixo, só em magia à distância.
                if (GridManager.FootprintGap(from, fp, a, fp) <= HighGround.Range(reach, true, high ? HighGround.Levels(_grid, from, fp, a, fp) : 0)) _attackable.Add(a);
            }
            // Objetos que a magia alcança (2026-12-26): aqui a mira é a célula do objeto, não um corpo que caiba no lugar. Ela bate na face de cá:
            // com uma célula ao alcance, vale o objeto inteiro.
            _spellObjects.Clear();
            if (SpellResolver.CanAimObject(s))
                for (int x = from.x - budget; x < from.x + fp + budget; x++)
                for (int y = from.y - budget; y < from.y + fp + budget; y++)
                {
                    var c = new Vector2Int(x, y);
                    if (_spellObjects.Contains(c) || !_grid.IsCellDrawn(c) || !_grid.TryBlockAt(c, out var block) || GridManager.FootprintGap(from, fp, c, 1) > HighGround.Range(reach, true, HighGround.AimLevels(_grid, from, fp, c))) continue;
                    _spellObjects.UnionWith(_grid.BlockCells(block));
                }
            // Deslocamento (Dash, Passo do vento): área como a de Andar, em roxo. As outras magias, destaque por célula.
            if (MovesCaster(s))
            {
                // Dash e Passo do vento medem pelo deslocamento do corpo (Chebyshev do anchor), não pela folga entre pegadas:
                // a zona é exatamente o que a prévia sob o cursor aceita. Dash: só onde o corpo chega inteiro (DashRule).
                _attackable.Clear();
                var bodies = PlanSimulator.BodiesAhead(_controlled, _allUnits, out int me);   // depois das Rajadas e Ondas da fila
                bool dash = s.effect == SpellEffect.Leap;
                // O Passo do vento cai no chão ou inteiro em cima de Muralha, crista ou objeto (2026-12-27); o Dash desliza onde já está.
                System.Func<Vector2Int, bool> inB = a => dash ? _grid.Stands(a, fp) : _grid.LandFits(a, fp);
                System.Func<Vector2Int, bool> dashFree = a => _grid.Stands(a, fp) && !_grid.TopBars(from, a, fp);
                var heightAt = (System.Func<Vector2Int, int>)(a => _grid.AvgHeight(a, fp));
                int climb = Tuning.Get().maxStepClimb;
                for (int dx = -reach; dx <= reach; dx++)
                for (int dy = -reach; dy <= reach; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var a = new Vector2Int(from.x + dx, from.y + dy);
                    if (!inB(a)) continue;
                    var pv = dash ? PlanPreview.Dash(from, a, fp, reach, bodies, me, dashFree, heightAt, climb)
                                  : PlanPreview.Teleport(s.displayName, from, a, fp, reach, bodies, me, inB, t => _grid.OnTop(t, fp));
                    if (pv.State == DashPreviewState.Ok || (dash && pv.State == DashPreviewState.Shove && pv.End == a)) _attackable.Add(a);
                }
                _grid.ClearHighlight();
                _overlay.SetRegion(OverlayLayer.Zone, PlanGeometry.FootprintUnion(_attackable, fp),
                                   Tuning.Get().planDashFillColor, Tuning.Get().planDashEdgeColor);
                // Em cima de cada objeto em que o corpo cabe, a mancha no topo: a do chão fica escondida dentro dele.
                var tops = new Dictionary<PropPlacement, List<Vector2Int>>();
                foreach (var a in _attackable) if (_grid.PerchOf(a, fp) is PropPlacement on) { if (!tops.TryGetValue(on, out var l)) tops[on] = l = new List<Vector2Int>(); l.Add(a); }
                foreach (var kv in tops) _overlay.AddCells(OverlayLayer.Zone, PlanGeometry.FootprintUnion(kv.Value, fp), Tuning.Get().planDashFillColor, Tuning.Get().planDashEdgeColor, false, _grid.BodyLift(kv.Value[0], fp));
            }
            else ShowSpellZone(s, from, fp);
        }

        private void CommitSpellTile(Vector2Int anchor, Unit aimedUnit = null)
        {
            var s = _pendingSpell;
            if (s == null) return;
            if (s.effect == SpellEffect.Barrier) return;   // a Muralha tem mira própria (PlanningController.Wall)
            Unit target = aimedUnit;
            if (target == null)
            {
                if (!_attackable.Contains(anchor)) return;
                foreach (var o in _allUnits)
                    if (o != null && !o.IsDead && o != _controlled && GridManager.FootprintsOverlap(o.anchor, o.stats.Footprint, anchor, _controlled.stats.Footprint)) { target = o; break; }
            }
            var there = target != null ? WhereAhead()(target) : default;   // antes de entrar na fila: a própria Rajada já o levaria embora
            // Dash e Passo do vento têm o próprio caminho (CommitMoveSpell), com a prévia.
            AppendSpell(s, target, anchor);
            _pendingSpell = null;
            SetMode(PlanMode.Idle);
            // 2026-12-01 (log do feedback #71): mirar numa unidade fora do alcance vale, mas a magia só acerta quem
            // estiver no ponto mais perto dela na hora de sair. Avisa em vez de deixar a Mana ir sem o jogador saber.
            if (target != null && s.range > 0 && !MovesCaster(s) && s.area == 0 && FarNote(s, _controlled.plannedAnchor, there, target) is string note) _hud.ShowPlanNote(note);
        }

        private void AppendSpell(SpellDef s, Unit target, Vector2Int tile, List<Vector2Int> pieces = null,
                                 Vector2Int? planEnd = null, int wallAct = 0, int wallId = 0, int wallDir = 0)
        {
            var ps = new PlannedSpell { SpellId = s.id, Boosts = s.boosts, TargetUnit = target, TargetTile = tile, Pieces = pieces, PlanEnd = planEnd, WallAct = wallAct, WallId = wallId, WallDir = wallDir };
            _controlled.plannedSpells.Add(ps);
            _controlled.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = _controlled.plannedSpells.Count - 1 });
            _controlled.RecomputePlannedAnchor();   // Salto/Passo do vento: o resto do plano parte do destino
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            _hud.LogAction($"✦ {_controlled.unitName} planejou <b>{ps.Name}</b> [{s.MontageText()}]{(target != null ? " em " + target.unitName : "")}", _controlled);
            SyncButtonStates();
            RedrawPlan();
        }

        private void RecomputePlannedAnchor() => _controlled.RecomputePlannedAnchor();   // conta Salto/Passo do vento

        private Vector2Int PositionBefore(int seqIdx)
        {
            if (PlanSimulator.HasWall(_controlled, seqIdx)) return PlanSimulator.EndOf(_controlled, seqIdx);
            var pos = _controlled.PlanStartAnchor;
            for (int i = 0; i < seqIdx && i < _controlled.actionSequence.Count; i++)
            {
                var a = _controlled.actionSequence[i];
                if (a.Type == ActionType.Move && a.Index < _controlled.plannedPath.Count) pos = _controlled.plannedPath[a.Index];
                else if (a.Type == ActionType.Spell && a.Index < _controlled.plannedSpells.Count)
                {
                    var dst = Unit.SpellMoveDest(_controlled.plannedSpells[a.Index]);
                    if (dst.HasValue) pos = dst.Value;
                }
            }
            return pos;
        }

        private void RetargetMove(int seqIdx, Vector2Int c)
        {
            _retargetIdx = -1;
            if (seqIdx < 0 || seqIdx >= _controlled.actionSequence.Count) return;
            var a = _controlled.actionSequence[seqIdx];
            if (a.Type != ActionType.Move || a.Index >= _controlled.plannedPath.Count) return;
            var from = PositionBefore(seqIdx); int walk = _controlled.PlannedMoveStep(seqIdx, from); if (!CanReachFrom(from, c, walk))
            { _hud.ShowPlanNote($"Longe demais: uma andada cobre até {walk} tiles"); return; }
            _controlled.plannedPath[a.Index] = c;
            RecomputePlannedAnchor();
            RedrawPlan();
        }

        private void RemoveAction(int seqIdx)
        {
            if (_retargetIdx >= 0) SetMode(PlanMode.Idle);
            if (!PlanEditor.RemoveAt(_controlled, seqIdx)) return;
            _hud.SelectSeqIndex(-1);
            RedrawPlan();
            RefreshArmedArea();
        }

        private void SwapAction(int i, int j)
        {
            if (i < 0 || j < 0 || i >= _controlled.actionSequence.Count || j >= _controlled.actionSequence.Count) return;
            if (_retargetIdx >= 0) SetMode(PlanMode.Idle);
            if (!PlanEditor.Move(_controlled, i, j))
            {
                _hud.ShowPlanNote("Assim uma ação começaria depois do fim do round: só a última pode atravessar a linha");
                return;
            }
            RedrawPlan();
            RefreshArmedArea();
        }

        /// <summary>Ações do menu de um bloco do plano (códigos em BattleHUD.BlockKind).</summary>
        private void OnBlockAction(int idx, int kind)
        {
            if (!_active || _controlled == null || idx < 0 || idx >= _controlled.actionSequence.Count) return;
            switch (kind)
            {
                case 0: _hud.SelectSeqIndex(idx); OnPowerStrikeClick(); break;
                case 1: _hud.SelectSeqIndex(idx); OnAimClick(); break;
                case 10: SwapAction(idx, idx - 1); break;
                case 11: SwapAction(idx, idx + 1); break;
                case 12: RemoveAction(idx); break;
                case 13:
                    if (!TutorialHud.Allows("move")) break;
                    FlushPendingWall(); _retargetIdx = idx;
                    EnterMovePicking();
                    _hud.ShowPlanNote("Clique no tile do novo destino (Esc cancela)");
                    break;
            }
        }

        /// <summary>O plano mudou: o que está armado parte da nova posição planejada.</summary>
        private void RefreshArmedArea()
        {
            if (_mode == PlanMode.MovePicking) { RefreshMoveZone(); return; }
            if (_mode == PlanMode.SpellTilePicking && _pendingSpell != null) { RefreshSpellZone(); return; }
            _overlay.Clear(OverlayLayer.Zone);
            if (_mode == PlanMode.AttackUnitPicking) RefreshAttackAim();
        }

        // ------------------------------------------------------------------ MODE

        private void SetMode(PlanMode mode)
        {
            _hasPending = false; _placeRequested = false; _pendingUnit = null;   // trocar de ação descarta a prévia do toque
            // Saiu da mira da Muralha por qualquer caminho (outra ação, confirmar): os blocos escolhidos entram no plano.
            if (_mode == PlanMode.SpellTilePicking && mode != PlanMode.SpellTilePicking) FlushPendingWall();
            // Ao sair da mira de unidade (cancelar, confirmar ou trocar de modo),
            // limpa o realce vermelho da unidade que estava sob o cursor.
            if (mode != PlanMode.AttackUnitPicking && _lastTargetedUnit != null)
            {
                _lastTargetedUnit.SetTargeted(false);
                _lastTargetedUnit = null;
            }
            _mode = mode;
            if (mode != PlanMode.Idle && _hud != null) _hud.CloseSpellDrawer();   // armar outra ação fecha a gaveta
            if (mode != PlanMode.MovePicking) _retargetIdx = -1;
            ClearPreview();      // o hover do modo novo redesenha no próximo quadro
            if (mode != PlanMode.MovePicking && mode != PlanMode.SpellTilePicking && mode != PlanMode.QuickStepPicking)
                _overlay.Clear(OverlayLayer.Zone);
            ClearEnemyRange();   // o hover redesenha no próximo quadro
            if (mode == PlanMode.Idle)
            {
                _grid.ClearHighlight();  // limpa o tint de picking (movimento/tile)
                _hud.HidePrompt();
                _hud.ShowMainMenu();
            }
            SyncButtonStates();
        }

        // Depuração do picking (F9): ponto vermelho onde o raio do mouse toca o chão + log da célula/âncora.
        private GameObject _pickDot; private bool _pickDebug;
        private void UpdatePickDebug()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f9Key.wasPressedThisFrame)
            {
                _pickDebug = !_pickDebug;
                if (!_pickDebug && _pickDot != null) Destroy(_pickDot);
                Debug.Log("[Picking] depuração " + (_pickDebug ? "LIGADA" : "desligada"));
            }
            if (!_pickDebug || _cam == null || _grid == null) return;
            if (_pickDot == null)
            {
                _pickDot = new GameObject("PickDot");
                var sr = _pickDot.AddComponent<SpriteRenderer>();
                sr.sprite = GhostSprite(); sr.color = Color.red; sr.sortingOrder = 6000;
                _pickDot.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                _pickDot.transform.localScale = new Vector3(0.12f, 0.24f, 1f);
            }
            if (_grid.ScreenToGround(_cam, PointerInput.Position, out var w))
            {
                _pickDot.transform.position = w + Vector3.up * 0.05f;
                if (Keyboard.current.f10Key.wasPressedThisFrame)
                {
                    var c = _grid.WorldToCell(w); var a = HitAnchor();
                    Debug.Log($"[Picking] mouse={PointerInput.Position} mundo={w} célula={c} âncora={a} fp={_controlled?.stats.Footprint} orient={_grid.ViewOrientation} offset={_grid.positionOffset} cam={_cam.transform.position}/{_cam.transform.eulerAngles} ortho={_cam.orthographic}/{_cam.orthographicSize}");
                }
            }
        }

        private void Update()
        {
            DraftStream.Tick();   // 2026-12-06: envio atrasado do rascunho local (limite de frequência)
            UpdatePickDebug();
            // Ação armada (andar, atacar, mirar, magia): no toque, UM toque no alvo já confirma (2026-11-14).
            // Celular (2026-11-15): com ação armada, o toque no alvo mostra a prévia e o ✓ confirma.
            ArmedForTouch = _active && _mode != PlanMode.Idle;
            AimingAttacker = _active && _mode == PlanMode.AttackUnitPicking ? _controlled : null;
            RefreshTouchBar();
            if (!_active || !PointerInput.Available) return;
            // Com o menu do jogo aberto, o mapa não recebe nada.
            if (SandboxLauncher.MenuOpen) return;
            
            if (PointerInput.BackThisFrame) { HandleBack(); return; }
            if (HandlePlanKeys()) return;
            UpdateStepHover();
            UpdateTouchAim();
            using var ahead = Ahead();   // com Muralha na fila, as miras leem o campo como ele vai estar

            // Sem nada armado o clique no campo só avisa; hover em inimigo revela o alcance dele.
            if (_mode == PlanMode.Idle) { UpdateEnemyRangeHover(); WarnIdleClick(); }

            if (_mode == PlanMode.MovePicking)
            {
                UpdateMovePreview();
            }
            else if (_mode == PlanMode.AttackUnitPicking)
            {
                UpdateAttackPreview();
            }
            else if (_mode == PlanMode.SpellTilePicking && _pendingSpell != null && _pendingSpell.effect == SpellEffect.Barrier)
            {
                UpdateWallAim();
            }
            else if (_mode == PlanMode.SpellTilePicking && MovesCaster(_pendingSpell))
            {
                UpdateMoveSpellPreview();
            }
            else if (_mode == PlanMode.SpellTilePicking)
            {
                UpdateSpellPreview();
            }
            else if (_mode == PlanMode.QuickStepPicking)
            {
                UpdateQuickStepPreview();
            }
            _placeRequested = false;   // o ✓ vale por um frame
        }

        // ------------------------------------------------------------------ PRÉVIA NO CHÃO (spec §2)

        private static bool MovesCaster(SpellDef s) =>
            s != null && (s.effect == SpellEffect.Leap || s.effect == SpellEffect.Teleport);

        private void ClearPreview()
        {
            if (_overlay != null) _overlay.Clear(OverlayLayer.Preview);
            if (_marks != null) _marks.Hide();
        }

        /// <summary>Pegada N×N na camada de prévia; <paramref name="fillAlpha"/> em cima da cor do contorno.</summary>
        private void AddPreviewFoot(Vector2Int anchor, int fp, Color color, float fillAlpha, bool dashed = false)
        {
            var fill = color; fill.a = fillAlpha;
            _overlay.AddFootprint(OverlayLayer.Preview, anchor, fp, fill, color, dashed);
        }

        /// <summary>Prévia da andada até <paramref name="to"/>, com os corpos onde a fila os deixa (trocando um passo, só o que vem antes dele conta).</summary>
        private MovePreview MoveAim(Vector2Int from, Vector2Int to, int walk)
        {
            int fp = _controlled.stats.Footprint; var bodies = PlanSimulator.BodiesAhead(_controlled, _allUnits, out int me, _retargetIdx);
            return PlanPreview.Move(from, to, fp, walk, _reachDist, bodies, me,
                        (i, a) => { bool other = i >= 0 && i < bodies.Count && i != me; int n = other ? bodies[i].Size : fp; return _grid.Stands(a, n) && !_grid.TopBars(other ? bodies[i].Anchor : to, a, n); },
                        Tuning.Get().overlapPushMaxPasses, a => _grid.Stands(a, fp));
        }

        /// <summary>Rota da prévia sob o cursor (refeita quando a casa muda, ou a cada meio segundo).</summary>
        private List<Vector2Int> _previewRoute; private Vector2Int _previewFrom, _previewTo; private float _previewUntil;
        private void UpdateMovePreview()
        {
            if (AimOverUI()) { ClearPreview(); return; }
            var target = MoveTargetAnchor();
            if (!target.HasValue) { ClearPreview(); return; }

            var from = MoveOrigin;
            var to = target.Value;
            int fp = _controlled.stats.Footprint, walk = _controlled.PlannedMoveStep(_retargetIdx, from);
            var p = MoveAim(from, to, walk);

            var T = Tuning.Get();
            bool over = p.State == MovePreviewState.Over;
            var color = !p.CanCommit ? T.planInvalidColor : over ? T.planWarnColor : T.planPreviewOkColor;
            _overlay.Clear(OverlayLayer.Preview);
            AddPreviewFoot(to, fp, color, T.planPreviewFillAlpha);
            if (over && p.SepSteps > 0) AddPreviewFoot(p.SepAnchor, fp, T.planWarnColor, T.planPreviewFillAlpha * 0.4f, true);
            // Espremer: o trecho em que o corpo passa apertado sai tracejado, e o rótulo avisa o custo (+1 ação por vão).
            if (_previewFrom != from || _previewTo != to || Time.unscaledTime > _previewUntil)
            { _previewFrom = from; _previewTo = to; _previewUntil = Time.unscaledTime + 0.5f; _previewRoute = p.CanCommit ? WalkRoute.Preview(_controlled, from, to, _allUnits, _grid, walk, WhereAhead(_retargetIdx)) : null; }
            var tight = _grid.SqueezedOn(from, fp);
            string squeezeNote = p.CanCommit && _previewRoute != null && _previewRoute.Count > p.Dist && !_previewRoute.Exists(a => tight(a)) ? " · contorna" : "";
            var route = _previewRoute;
            if (p.CanCommit && _grid.OnTop(from, fp) && !_grid.OnTop(to, fp)) squeezeNote = " · desce";
            if (p.CanCommit && fp >= 2 && _grid.SqueezeOn)
            {
                int gaps = route != null ? SqueezeRule.CountGaps(route, tight) : 0;
                if (gaps > 0)
                {
                    squeezeNote = $" · espreme: +{gaps} ação{(gaps == 1 ? "" : "ões")}";
                    var sq = T.planSqueezeColor; var sqFill = sq; sqFill.a = 0.18f;
                    foreach (var c in route) if (tight(c) && _grid.SqueezedBody(c, fp, out var sb)) _overlay.AddFootprint(OverlayLayer.Preview, sb, fp - 1, sqFill, sq, true);
                }
            }
            if (Marks != null)
            {
                if (p.CanCommit) Marks.ShowLine(from, to, fp, color, route); else Marks.HideLine();
                Marks.ShowTag(to, fp, p.Label + squeezeNote, !p.CanCommit ? PlanFieldMarks.TagKind.Bad
                              : over ? PlanFieldMarks.TagKind.Warn : PlanFieldMarks.TagKind.Ok);
            }

            if (!AimClicked) return;
            if (!p.CanCommit) { _hud.ShowPlanNote(p.Label); return; }
            int retarget = _retargetIdx;
            if (retarget >= 0) { SetMode(PlanMode.Idle); RetargetMove(retarget, to); }
            else CommitMove(to);
            if (over) _hud.ShowPlanNote($"Posto em cima de {p.OverName}: no próximo planejamento vocês se afastam.");
        }

        /// <summary>Destino de Dash/Passo do vento sob o cursor: o corpo de uma unidade mira o centro dela.</summary>
        private Vector2Int? MoveSpellTargetAnchor()
        {
            var over = AimUnit();
            if (over != null && over != _controlled && !over.IsDead)
            {
                int fp = _controlled.stats.Footprint, ofp = over.stats.Footprint;
                var centered = new Vector2Int(over.anchor.x + (ofp - fp) / 2, over.anchor.y + (ofp - fp) / 2);
                if (_attackable.Contains(centered)) return centered;
            }
            if (_pendingSpell != null && _pendingSpell.effect == SpellEffect.Teleport && TopUnderCursor(_controlled.stats.Footprint, _attackable) is Vector2Int top) return top;
            return AimAnchor();
        }

        /// <summary>
        /// O lugar no alto (objeto, Muralha, crista) que o ponteiro mostra, entre os de <paramref name="among"/>. O raio do chão passa por dentro dos
        /// objetos e cai atrás deles; aqui vale o topo desenhado. O de centro mais perto da célula ganha (empate: x e y).
        /// </summary>
        private Vector2Int? TopUnderCursor(int fp, List<Vector2Int> among)
        {
            if (_cam == null || (TouchAim && !_hasPending)) return null;
            Vector2 screen = TouchAim ? (Vector2)_cam.WorldToScreenPoint(_pendingWorld) : PointerInput.Position;
            var cell = _grid.PropTopUnder(_cam, screen, fp) ?? AimCell(); if (!cell.HasValue) return null;
            Vector2Int? best = null; int near = int.MaxValue; var mid = cell.Value * 2 + Vector2Int.one;
            foreach (var a in among)
            {
                if (!GridManager.InFootprint(a, fp, cell.Value) || !_grid.OnTop(a, fp)) continue;
                int d = ReachSearch.Chebyshev(a * 2 + new Vector2Int(fp, fp), mid);
                if (d < near || (d == near && (a.x < best.Value.x || (a.x == best.Value.x && a.y < best.Value.y)))) { near = d; best = a; }
            }
            return best;
        }

        /// <summary>Onde o corpo vai ficar, se for no alto de algo: " · em cima do pedregulho".</summary>
        private string TopNote(Vector2Int a, int fp) =>
            _grid.PerchOf(a, fp) is PropPlacement on ? " · em cima d" + PropCatalog.Get(on.id).TheLabel : _grid.WallUnder(a, fp) > 0 ? " · em cima da Muralha" : _grid.LeavesTop(a, fp) ? " · no alto da parede" : "";

        /// <summary>Prévia do Dash ou do Passo do vento mirado em <paramref name="aim"/>: os corpos onde a fila os deixa e, no pouso, quem a Onda leva.</summary>
        private DashPreview MoveSpellAim(SpellDef s, Vector2Int from, Vector2Int aim, out List<PlanBody> bodies, out List<PushMove> wave)
        {
            int fp = _controlled.stats.Footprint, reach = SpellResolver.Reach(_controlled, s, _controlled.PlannedMoveStep(-1, from)); wave = null;
            bodies = PlanSimulator.BodiesAhead(_controlled, _allUnits, out int me);
            using (Ahead())   // as Muralhas que a própria fila já vai ter erguido
            {
                // O Dash para onde o jogo para (DashRule, 2026-12-20): corpo, Muralha e degrau maior que maxStepClimb
                // (parede de terreno). O Passo do vento atravessa e cai onde couber inteiro, também no alto das coisas (WindRule.Landing).
                if (s.effect == SpellEffect.Leap) return PlanPreview.Dash(from, aim, fp, reach, bodies, me, a => _grid.Stands(a, fp) && !_grid.TopBars(from, a, fp), a => _grid.AvgHeight(a, fp), Tuning.Get().maxStepClimb);
                var p = PlanPreview.Teleport(s.displayName, from, aim, fp, reach, bodies, me, a => _grid.LandFits(a, fp), a => _grid.OnTop(a, fp));
                if (p.CanCommit) { wave = PlanSimulator.Wave(s, _controlled, p.End, bodies, me); p.Label += TopNote(p.End, fp) + PlanSimulator.WaveNote(_controlled, wave, bodies); }
                return p;
            }
        }

        private void UpdateMoveSpellPreview()
        {
            if (AimOverUI()) { ClearPreview(); return; }
            var target = MoveSpellTargetAnchor();
            if (!target.HasValue) { ClearPreview(); return; }

            var s = _pendingSpell;
            var from = _controlled.plannedAnchor;
            var aim = target.Value;
            int fp = _controlled.stats.Footprint;
            var p = MoveSpellAim(s, from, aim, out var bodies, out var wave);

            var T = Tuning.Get();
            bool warn = p.State == DashPreviewState.Short || p.State == DashPreviewState.Shove;
            var color = !p.CanCommit ? T.planInvalidColor : warn ? T.planWarnColor : T.planPreviewOkColor;
            var at = p.CanCommit ? p.End : aim;
            _overlay.Clear(OverlayLayer.Preview);
            AddPreviewFoot(at, fp, color, T.planPreviewFillAlpha);
            if (p.CanCommit && p.End != aim) AddPreviewFoot(aim, fp, T.planWarnColor, 0f, true);   // onde o mouse está
            if (wave != null) { SpellColors(s, out _, out var air); foreach (var m in wave) DrawPush(OverlayLayer.Preview, m, air); }
            if (p.State == DashPreviewState.Shove)
                AddPreviewFoot(bodies[p.BlockerIndex].Anchor, bodies[p.BlockerIndex].Size, T.planInvalidColor, T.planPreviewFillAlpha);
            if (Marks != null)
            {
                if (p.CanCommit && p.End != from) Marks.ShowLine(from, p.End, fp, color); else Marks.HideLine();
                Marks.ShowTag(at, fp, p.Label, !p.CanCommit ? PlanFieldMarks.TagKind.Bad
                              : warn ? PlanFieldMarks.TagKind.Warn : PlanFieldMarks.TagKind.Ok);
            }

            if (!AimClicked) return;
            if (!p.CanCommit) { _hud.ShowPlanNote($"{s.displayName}: {p.Label}"); return; }
            CommitMoveSpell(s, p);
        }

        /// <summary>Põe Dash/Passo do vento na fila: o alvo é o ponto mirado; PlanEnd, onde você para.</summary>
        private void CommitMoveSpell(SpellDef s, DashPreview p)
        {
            Debug.Log($"[Plano] {s.id}: de {_controlled.plannedAnchor} mira {p.Aim}, para em {p.End} ({p.State})");
            AppendSpell(s, null, p.Aim, null, p.End == p.Aim ? (Vector2Int?)null : p.End);
            _pendingSpell = null;
            SetMode(PlanMode.Idle);
        }

        private void UpdateQuickStepPreview()
        {
            if (AimOverUI()) { ClearPreview(); return; }
            var target = AimAnchor();
            if (!target.HasValue) { ClearPreview(); return; }

            var from = _controlled.plannedAnchor;
            var to = target.Value;
            int fp = _controlled.stats.Footprint;
            bool ok = _quickStepReachable.Contains(to);
            var T = Tuning.Get();
            var color = ok ? T.planPreviewOkColor : T.planInvalidColor;
            _overlay.Clear(OverlayLayer.Preview);
            AddPreviewFoot(to, fp, color, T.planPreviewFillAlpha);
            if (Marks != null)
            {
                if (ok) Marks.ShowLine(from, to, fp, color); else Marks.HideLine();
                Marks.ShowTag(to, fp, ok ? "Passo extra: 1 célula" : "O passo extra é só ao lado do destino",
                              ok ? PlanFieldMarks.TagKind.Ok : PlanFieldMarks.TagKind.Bad);
            }
            if (AimClicked && ok) CommitQuickStep(to);
        }

        // ------------------------------------------------------------------ SYNC UI

        /// <summary>O que R troca com a ação armada (giro do golpe, formato da Muralha), ou null.</summary>
        private string TurnText() => _mode == PlanMode.AttackUnitPicking ? (_controlled != null && _controlled.swingVertical ? "Golpe vertical · girar (R)" : "Golpe horizontal · girar (R)") : AimingWall ? WallModeText() : null;

        /// <summary>Linha de status e chips da doca, conforme o que está armado.</summary>
        private void RefreshDock()
        {
            if (_hud == null || _controlled == null) return;
            int step = (_retargetIdx >= 0 ? _retargetIdx : _controlled.actionSequence.Count) + 1;
            bool warn = false;
            string text;
            switch (_mode)
            {
                case PlanMode.MovePicking:
                    text = _retargetIdx >= 0 ? $"Mudar o destino do passo {step}: clique no novo tile."
                         : $"Andar armado (passo {step}): a área azul parte de onde você estará. Clique no chão.";
                    break;
                case PlanMode.AttackUnitPicking:
                    text = $"Atacar armado (passo {step}): clique no inimigo ou num tile da faixa vermelha.";
                    break;
                case PlanMode.SpellTilePicking:
                    text = AimingWall ? WallStatus(step) : $"{_pendingSpell?.displayName ?? "Magia"} armada (passo {step}): clique no alvo.";
                    break;
                case PlanMode.QuickStepPicking:
                    text = "Passo rápido: clique no destino.";
                    break;
                default:
                    warn = _planSteps.Exists(s => !string.IsNullOrEmpty(s.Warning));
                    text = warn ? "Há passos com aviso (em laranja). O motivo está embaixo da fila."
                         : _controlled.actionSequence.Count == 0 ? "Escolha uma ação (1 a 6). Nada entra na fila sem uma ação armada."
                         : "Passe o mouse num bloco para ver o passo no campo; arraste para mudar a ordem. Enter confirma.";
                    break;
            }
            if (TouchAim && _mode != PlanMode.Idle) text = text.Replace("clique", "toque") + (AimingWall && _wallForm != WallAct.Ring && !_overOwnWall && _wallPick == 0 ? " ✓ põe o bloco." : " ✓ põe na fila.");
            _hud.SetPlanStatus(text, warn);
            _hud.SetDockChips(TurnText(), _mode == PlanMode.Idle ? null : AimingWall && _wallPick != 0 ? "Esc volta" : AimingWall && _wallPieces.Count > 0 ? "Esc termina" : "Esc cancela");
        }

        private void SyncButtonStates()
        {
            if (_controlled == null) return;
            _controlled.RecomputeTickBudget();
            _hud.RefreshActionBar();
            RefreshDock();
            bool hasSequence = _controlled.actionSequence.Count > 0;
            _hud.SetMoveState(
                canAdd:    _controlled.CanFit(ActionType.Move),
                count:     _controlled.plannedMoveCount,
                isPicking: _mode == PlanMode.MovePicking);
            _hud.SetAttackUnitState(
                canAdd:    _controlled.CanFit(ActionType.Attack),
                count:     _controlled.plannedAttacks.Count,
                isPicking: _mode == PlanMode.AttackUnitPicking);
            _hud.SetConcentrateState(
                canAdd:    _controlled.CanFit(ActionType.Concentrate)
                           && (_controlled.PlanStartMana - _controlled.PlannedManaCost() + _controlled.plannedConcentrations * _controlled.stats.ConcentrateMana) < _controlled.PlanMaxMana,
                isPicking: false);
            _hud.SetIncrementState(
                canAdd:    _controlled.remainingBAP > 0 && hasSequence,
                isPicking: false);
            _hud.SetAimState(
                canAdd:    _controlled.remainingBAP > 0 && hasSequence);
        }

        // ------------------------------------------------------------------ MARCADORES DE CÉLULA (mira de magia e F9)

        private static Sprite _ghostSprite;
        private static Sprite GhostSprite()
        {
            if (_ghostSprite != null) return _ghostSprite;
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float dx = Mathf.Abs(x - 32) / 32f;
                float dy = Mathf.Abs(y - 32) / 16f;
                tex.SetPixel(x, y, (dx + dy) <= 1f ? Color.white : Color.clear);
            }
            tex.Apply();
            _ghostSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 32);
            return _ghostSprite;
        }

        // ------------------------------------------------------------------ HELPERS

        private Unit HitUnitWithCollider()
        {
            if (!PointerInput.Available || _cam == null) return null;
            Vector2 screen = PointerInput.Position;
            // Migração XY→XZ: raycast 3D do mouse contra as unidades (colliders 3D).
            var u = Unit.PickAtWorld(_cam, screen);
            // No picking de ataque só inimigos vivos do time oposto são alvos.
            if (u != null && !u.IsDead && _controlled != null && u.team != _controlled.team)
                return u;
            return null;
        }

        private Vector2Int? HitCell()
        {
            if (_cam == null) return null;
            Vector2 screen = PointerInput.Position;
            // Migração XY→XZ (2026-07-20): raycast no plano y=0 (ScreenToGround),
            // NÃO ScreenToWorldPoint (2D, plano Z=0 que não existe mais).
            Vector3 world;
            if (!_grid.ScreenToGround(_cam, screen, out world)) return null;
            return _grid.WorldToCell(world);
        }

        private Vector2Int? HitAnchor()
        {
            if (_cam == null || !_grid.ScreenToGround(_cam, PointerInput.Position, out var world)) return null;
            return AnchorAt(world);
        }

        private Vector2Int AnchorAt(Vector3 world)
        {
            // O cursor fica no CENTRO do footprint. Pela coordenada contínua: com corpo par (4x4) o centro cai
            // num canto entre células, e arredondar a célula antes deslocava a pegada meia célula.
            int fp = _controlled != null ? _controlled.stats.Footprint : AttributeStats.DefaultFootprint;
            var c = _grid.WorldToCellContinuous(world);
            float half = (fp - 1) * 0.5f;
            return new Vector2Int(Mathf.FloorToInt(c.x - half + 0.5f), Mathf.FloorToInt(c.y - half + 0.5f));
        }

        /// <summary>
        /// Destino do Andar sob o cursor. GDD-029: dá para terminar em cima de outra unidade, mas o raio do
        /// mouse atravessa o corpo dela e cai no chão atrás (fora do alcance). Apontar para o corpo de uma
        /// unidade mira o centro dela: o footprint de quem anda fica centralizado sobre o da outra.
        /// </summary>
        private Vector2Int? MoveTargetAnchor()
        {
            var over = AimUnit();
            if (over != null && over != _controlled && !over.IsDead && Tuning.Get().unitsOverlapInAction)
            {
                int fp = _controlled.stats.Footprint, ofp = over.stats.Footprint;
                var centered = new Vector2Int(over.anchor.x + (ofp - fp) / 2, over.anchor.y + (ofp - fp) / 2);
                if (_reachable.Contains(centered)) return centered;
            }
            if (_grid.PerchOf(MoveOrigin, _controlled.stats.Footprint) != null && TopUnderCursor(_controlled.stats.Footprint, _reachable) is Vector2Int top) return top;   // andar em cima do tronco em que se está
            return AimAnchor();
        }

        private List<Unit> BlockerUnits(Unit self)
        {
            var list = new List<Unit>();
            foreach (var u in _allUnits)
                if (u != self && !u.IsDead) list.Add(u);
            return list;
        }

    }
}
