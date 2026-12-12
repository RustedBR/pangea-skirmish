using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PangeaSkirmish
{
    public enum PlanMode { Idle, MovePicking, AttackUnitPicking, AttackTilePicking, QuickStepPicking, SpellTilePicking }

    /// <summary>
    /// Controla o planejamento do jogador (fase de planning).
    /// Cada PA pode ser gasto em Mover (encadeado, com ghost por waypoint) ou Atacar.
    /// Ghosts brancos marcam cada waypoint; o cursor mostra o próximo destino possível.
    /// </summary>
    public class PlanningController : MonoBehaviour
    {
        private GridManager _grid;
        private Camera _cam;
        private List<Unit> _allUnits;
        private Unit _controlled;
        private BattleHUD _hud;

        private List<Vector2Int> _reachable        = new List<Vector2Int>();
        private List<Vector2Int> _attackable       = new List<Vector2Int>();
        private List<Unit>       _targetableEnemies = new List<Unit>();
        private GameObject _cursorGhost;
        private readonly List<GameObject> _pathGhosts = new List<GameObject>();
        private readonly List<BattleLabel> _ghostLabels = new List<BattleLabel>();
        private PlanMode _mode  = PlanMode.Idle;
        private bool     _active;
        private Unit     _lastTargetedUnit = null; // rastreia unidade em destaque p/ limpar após sair do hover

        // Range preview (alcance destacado no grid). _baseRange é o range da unidade
        // controlada (mostrado em Idle e nos pickings de unidade); ao passar o mouse
        // num inimigo mostramos o range DELE em vermelho e restauramos o base ao sair.
        private bool  _hasBaseRange;
        private Unit  _rangeHoverUnit;
        private readonly List<GameObject> _rangeGhosts = new List<GameObject>(); // overlay de range (não tinge o tile)

        /// <summary>True quando o clique do mouse está reservado para escolher destino/alvo.</summary>
        public bool IsPicking => _active && _mode != PlanMode.Idle;
        /// <summary>Há uma ação escolhida esperando o alvo? O ✓ do celular só aparece nesse caso.</summary>
        public static bool ArmedForTouch { get; private set; }
        /// <summary>Quem está mirando um golpe (Atacar unidade): a placa do inimigo sob o mouse mostra a prévia do dano.</summary>
        public static Unit AimingAttacker { get; private set; }
        private void OnDestroy() { if (AimingAttacker == _controlled) AimingAttacker = null; }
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
        }

        public void SetHUD(BattleHUD hud) { _hud = hud; }

        // ── Modo Intenção (GDD-016 §6) ──
        // ── Modo Livre: cada clique ACRESCENTA um passo (GDD-016 §6) ──
        private int _retargetIdx = -1;      // índice (na sequência) do bloco de andar cujo destino será trocado
        private float _lastEnemyClickTime; private Unit _lastEnemyClicked;
        private Unit _previewUnit;            // alvo da prévia atual (segundo clique nele confirma)
        private Vector2Int? _previewCell;     // idem, para clique no chão
        /// <summary>Pedido de confirmação do plano (Enter, Espaço ou segundo clique no mesmo alvo).</summary>
        public System.Action OnConfirmRequested;

        private void OnEnable()  => GridManager.OnViewOrientationChanged += OnViewOrientationChanged;
        private void OnDisable() => GridManager.OnViewOrientationChanged -= OnViewOrientationChanged;

        /// <summary>
        /// Girar a vista reindexa o grid: os ghosts já se reposicionam sozinhos
        /// (GridAnchored), mas os rótulos numerados da sequência derivam da
        /// posição dos ghosts, então precisam ser recalculados depois deles.
        /// </summary>
        private void OnViewOrientationChanged(int _)
        {
            if (!_active) return;
            RefreshSequenceVisuals();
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
            if (!_active) return;

            _mode = PlanMode.Idle;
            _controlled.SetSelected(true);
            foreach (var u in _allUnits) u.SetAttackMarked(false); // limpa marcas de alvo do round anterior
            EnsureCursorGhost();
            _cursorGhost.SetActive(false);

            _hud.SetActionBarVisible(true, controlled);
            _hud.BindMove(OnMoveClick);
            _hud.BindAttackUnit(OnAttackUnitClick);
            _hud.BindAttackTile(OnAttackTileClick);
            _hud.BindPowerStrike(OnPowerStrikeClick);
            _hud.BindQuickStep(OnQuickStepClick);
            _hud.BindConcentrate(OnConcentrateClick);
            _hud.BindIncrement(OnIncrementClick);
            _hud.BindAim(OnAimClick);
            _hud.BindUndo(OnUndoClick);
            _hud.BindClear(OnClearClick);
            _hud.OnSeqChipToggled = OnSeqChipToggled;
            _hud.OnIncrementPick = OnBlockAction;
            _hud.OnSpellPick = OnSpellPick;
            _hud.OnSpellCast = OnSpellCast;
            _hud.SetSpellMenuUnit(_controlled);
            _previewUnit = null; _previewCell = null;
            _hud.SetActionBarItems(BuildActionBar());
            SyncButtonStates();
            RefreshSequenceVisuals();
            ShowSelfAttackRange(); // range visível assim que a unidade é selecionada
        }

        public void End()
        {
            FlushPendingWall();   // confirmar sem Esc não perde a Muralha que estava sendo montada (2026-11-30)
            ArmedForTouch = false;
            ClearProjection();
            _active = false;
            _mode   = PlanMode.Idle;
            if (_hud != null) _hud.HidePrompt();
            if (_controlled != null) _controlled.SetSelected(false);
            if (_lastTargetedUnit != null) _lastTargetedUnit.SetTargeted(false);
            _lastTargetedUnit = null;
            foreach (var u in _allUnits) u.SetAttackMarked(false); // limpa marcas de alvo confirmadas
            ClearBaseRange();
            _grid.ClearHighlight();
            HideCursorGhost();
            ClearPathGhosts();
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
                HideCursorGhost();
                return;
            }

            if (_controlled.CanFit(ActionType.Move))
            {
                EnterMovePicking();
                return;
            }

            // sem PA restante: cancela todos os movimentos e devolve os PA
            if (_controlled.plannedMoveCount > 0)
                CancelAllMoves();
        }

        private void OnAttackUnitClick()
        {
            if (!_active || _controlled == null) return;

            // Com a mira aberta, clicar em Atacar de novo gira o golpe (Esc cancela).
            if (_mode == PlanMode.AttackUnitPicking)
            {
                ToggleSwing();
                return;
            }

            if (_controlled.CanFit(ActionType.Attack))
            {
                EnterAttackUnitPicking();
                return;
            }
        }

        private void OnAttackTileClick()
        {
            if (!_active || _controlled == null) return;

            if (_mode == PlanMode.AttackTilePicking)
            {
                SetMode(PlanMode.Idle);
                return;
            }

            if (_controlled.CanFit(ActionType.Attack))
            {
                EnterAttackTilePicking();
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
            RefreshSequenceVisuals();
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
                RefreshSequenceVisuals();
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
            RefreshSequenceVisuals();
            SyncButtonStates();
            _hud.ShowMainMenu(); // ação bônus concluída → volta ao menu inicial
        }

        // ---- Passo Rápido em MP: destino escolhido AGORA (não ao vivo na ação) --------
        private int _quickStepActionIndex = -1;
        private List<Vector2Int> _quickStepReachable = new List<Vector2Int>();

        private void EnterQuickStepPicking()
        {
            ClearRangeGhosts();
            var dest = _controlled.plannedAnchor; // destino final do movimento já planejado
            int fp = _controlled.stats.Footprint;
            var blockers = new List<Unit>();
            foreach (var u in _allUnits)
                if (u != _controlled && !u.IsDead) blockers.Add(u);

            _quickStepReachable = _grid.GetReachableAnchors(dest, 1, fp, blockers);
            _quickStepReachable.RemoveAll(a => a == dest);

            _grid.HighlightAnchors(_quickStepReachable, ColTileTarget, true, (_controlled.stats.Footprint - 1) / 2);
            EnsureCursorGhost();
            SetCursorGhostColor(ColTileTarget);
            _hud.ShowPrompt("Passo extra: clique num tile ao lado do destino");
            SetMode(PlanMode.QuickStepPicking);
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

            HideCursorGhost();
            _hud.HidePrompt();
            SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            RefreshSequenceVisuals();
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
            RefreshSequenceVisuals();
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
            _cursorShapeKey = null;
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
                    Tip = () => $"Mostra até onde você anda; toque ou clique no tile de destino. {Ticks(ActionType.Move)}.",
                    Enabled = () => _controlled.CanFit(ActionType.Move),
                    Active = () => _mode == PlanMode.MovePicking,
                    OnClick = _ => OnMoveClick() },
                new BattleHUD.ActionBarItem { Id = "attack", Glyph = "⚔", Icon = "act_attack", Key = "2", Name = "Atacar (centralizado)",
                    Tip = () => $"Clique num inimigo: a forma da arma ({AttackShape.Describe(WeaponCatalog.Get(_controlled.weaponId))}) centraliza nele. " +
                                $"Dano comum: ~{_controlled.stats.PhysicalDamage} num alvo inteiro. {Ticks(ActionType.Attack)}.",
                    Enabled = () => _controlled.CanFit(ActionType.Attack),
                    Active = () => _mode == PlanMode.AttackUnitPicking,
                    // Giro do golpe (2026-11-30): mostrado aqui; clicar de novo com a mira aberta (ou R) gira 90°.
                    Badge = () => _controlled.swingVertical ? "Vertical" : "Horizontal",
                    OnClick = _ => OnAttackUnitClick() },
                // Mirar livre saiu do planejamento (2026-11-29): virou a reação Hit Again.
                new BattleHUD.ActionBarItem { Id = "spell", Glyph = "◈", Icon = "act_spell", Key = "3", Name = "Magia",
                    Tip = () => $"Abre o catálogo. Física: metade Mana, metade Stamina. Elemental: Mana. Mana {_controlled.AvailableMana}, Stamina {_controlled.remainingBAP}.",
                    OnClick = _ => _hud.ToggleSpellMenu() },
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
                new BattleHUD.ActionBarItem { Id = "item", Glyph = "⬢", Icon = "act_concentrate", Key = "7", Name = "Poção",
                    Tip = () => $"Bebe uma poção da mochila: recupera na hora em que a ação termina. {Ticks(ActionType.UseItem)}.",
                    Enabled = () => _controlled.CanFit(ActionType.UseItem) && FreePotions().Count > 0,
                    Badge = () => { int n = FreePotions().Count; return n > 0 ? "×" + n : ""; },
                    OnClick = _ => OnUseItemClick() },
                new BattleHUD.ActionBarItem { Id = "wait", Glyph = "…", Icon = "act_wait", Key = "7", Name = "Esperar",
                    Tip = () => $"Passa {Ticks(ActionType.Wait)} sem agir (a Stamina e a Mana seguem voltando). Shift: até o próximo ponto de decisão.",
                    Enabled = () => _controlled.CanFit(ActionType.Wait),
                    Badge = () => { int n = CountPlanned(ActionType.Wait); return n > 0 ? "×" + n : ""; },
                    OnClick = fill => AddRepeat(OnWaitClick, ActionType.Wait, fill) },
                null,
                new BattleHUD.ActionBarItem { Id = "posture", Key = "6", Name = "Postura",
                    Glyph = "○", GlyphFn = () => PostureRules.Glyph(_controlled.plannedPosture), IconFn = () => "p_" + _controlled.plannedPosture.ToString().ToLowerInvariant(),
                    Tip = () => PostureTip(),
                    Badge = () => PostureRules.Name(_controlled.plannedPosture),
                    Active = () => _controlled.plannedPosture != Posture.Neutral,
                    OnClick = back => CyclePosture(back ? -1 : +1) },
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

        private string PostureTip()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("Bônus de atributo com troca, vale a partir deste plano. Ganho de máximo (Vida, Mana, Stamina) entra também no atual; ao trocar, o atual só é cortado se passar do máximo. Shift volta.\n");
            foreach (var p in PostureRules.All)
            {
                bool cur = p == _controlled.plannedPosture;
                sb.Append(cur ? "<color=#8f5a0c>▶ " : "<color=#5f6072>   ").Append(PostureRules.Glyph(p)).Append(' ')
                  .Append(PostureRules.Name(p)).Append(": ").Append(PostureRules.Effect(p)).Append("</color>\n");
            }
            return sb.ToString().TrimEnd();
        }

        private void CyclePosture(int dir)
        {
            int i = System.Array.IndexOf(PostureRules.All, _controlled.plannedPosture);
            int n = PostureRules.All.Length;
            _controlled.plannedPosture = PostureRules.All[((i < 0 ? 0 : i) + dir + n) % n];
            _hud.LogAction($"{_controlled.unitName}: postura {PostureRules.Name(_controlled.plannedPosture)} ({PostureRules.Effect(_controlled.plannedPosture)})", _controlled);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);   // Mana/Stamina do plano mudam com a postura
            DraftStream.NotifyLocalPlanChanged(_controlled);   // 2026-12-06: postura aparece no rascunho (Visão arcana)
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
            RefreshSequenceVisuals();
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
            RefreshSequenceVisuals();
        }

        private void OnWaitClick()
        {
            if (!_active || _controlled == null) return;
            if (!_controlled.CanFit(ActionType.Wait)) return;
            _controlled.actionSequence.Add(new ScheduledAction { Type = ActionType.Wait, Index = 0, IsBonus = false, BonusStep = Vector2Int.zero });
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RefreshSequenceVisuals();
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
            RefreshSequenceVisuals();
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
            RefreshSequenceVisuals();
            SyncButtonStates();
            _hud.ShowMainMenu(); // ação bônus concluída → volta ao menu inicial
        }

        // ------------------------------------------------------------------ PICKING: MOVIMENTO

        // ------------------------------------------------------------------ RANGE PREVIEW

        /// <summary>Anchors dentro de 'range' (Chebyshev de footprint) a partir de 'from'.</summary>
        private List<Vector2Int> RangeAnchors(Vector2Int from, int fp, int range)
        {
            var list = new List<Vector2Int>();
            int budget = range + fp;
            for (int dx = -budget; dx <= budget; dx++)
            for (int dy = -budget; dy <= budget; dy++)
            {
                var a = new Vector2Int(from.x + dx, from.y + dy);
                if (a == from || !_grid.IsAnchorInBounds(a, fp)) continue;
                if (GridManager.FootprintGap(from, fp, a, fp) <= range)
                    list.Add(a);
            }
            return list;
        }

        // GDD-020 §5: o alcance de ataque é só um CONTORNO vermelho; a área de uma andada é
        // preenchida em azul. Tudo a partir da posição PLANEJADA (o fantasma), não da atual.
        private Vector2Int _baseFrom; private int _baseRangeVal; private Color _baseRangeColor; private bool _baseWithMove;

        private void SetBaseRange(Vector2Int from, int range, Color color, bool withMove)
        {
            _baseFrom = from; _baseRangeVal = range; _baseRangeColor = color; _baseWithMove = withMove;
            _hasBaseRange = true;
            _rangeHoverUnit = null;
            ShowRangeOverlay(from, _controlled.stats.Footprint, range, color, withMove ? _controlled : null);
        }

        private void ClearBaseRange()
        {
            _hasBaseRange = false;
            _rangeHoverUnit = null;
            ClearRangeGhosts();
        }

        private void RestoreBaseRange()
        {
            if (_hasBaseRange && _controlled != null) ShowRangeOverlay(_baseFrom, _controlled.stats.Footprint, _baseRangeVal, _baseRangeColor, _baseWithMove ? _controlled : null);
            else ClearRangeGhosts();
        }

        /// <summary>Células que uma unidade em <paramref name="from"/> alcança com um golpe.</summary>
        private HashSet<Vector2Int> ReachCells(Vector2Int from, int fp, int range)
        {
            var set = new HashSet<Vector2Int>();
            for (int x = from.x - range; x < from.x + fp + range; x++)
                for (int y = from.y - range; y < from.y + fp + range; y++)
                {
                    var c = new Vector2Int(x, y);
                    if (!_grid.IsAnchorInBounds(c, 1)) continue;
                    if (GridManager.FootprintGap(from, fp, c, 1) <= range) set.Add(c);
                }
            return set;
        }

        /// <summary>Contorno do alcance (só a borda) e, se <paramref name="mover"/>, a área de uma andada preenchida.</summary>
        private void ShowRangeOverlay(Vector2Int from, int fp, int range, Color outline, Unit mover)
        {
            ClearRangeGhosts();
            if (mover != null)
            {
                var moveCells = new HashSet<Vector2Int>();
                var reach = _grid.GetReachableAnchors(from, mover.EffectiveMoveStep, fp, BlockerUnits(mover));
                foreach (var a in reach)
                    for (int dx = 0; dx < fp; dx++)
                        for (int dy = 0; dy < fp; dy++) moveCells.Add(new Vector2Int(a.x + dx, a.y + dy));   // área de andada: quadrado
                var fill = Tuning.Get().moveFillColor;
                foreach (var c in moveCells) _rangeGhosts.Add(CreateCellGhost(c, fill));
            }
            var cells = ReachCells(from, fp, range);
            var edge = new Color(outline.r, outline.g, outline.b, Mathf.Max(0.55f, outline.a));
            foreach (var c in cells)
            {
                bool border = !cells.Contains(c + Vector2Int.up) || !cells.Contains(c + Vector2Int.down)
                           || !cells.Contains(c + Vector2Int.left) || !cells.Contains(c + Vector2Int.right);
                if (border) _rangeGhosts.Add(CreateCellGhost(c, edge));
            }
        }

        private void ClearRangeGhosts()
        {
            foreach (var g in _rangeGhosts) if (g != null) Destroy(g);
            _rangeGhosts.Clear();
        }

        private GameObject CreateCellGhost(Vector2Int cell, Color color)
        {
            var g = new GameObject("RangeGhost");
            var sr = g.AddComponent<SpriteRenderer>();
            sr.sprite = GhostSprite();
            sr.color = color;
            sr.sortingOrder = 4000; // acima dos tiles, abaixo dos ghosts de waypoint (5000)
            g.transform.localScale = new Vector3(1f, World3D.GroundStretch, 1f); // 1 tile, deitado
            // Fix (2026-07-20): marcador de chão, deitado no XZ como os tiles
            // (câmera reto de cima) — sem isso ficava de canto/invisível.
            g.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            // Fix (2026-07-29): preso à célula LÓGICA — Attach já posiciona. Sem
            // isso o anel de alcance ficava desenhado no slot da orientação antiga
            // ao girar a vista com Q/E durante o planejamento.
            GridAnchored.Attach(g, cell, 1);
            return g;
        }

        /// <summary>Range de ataque da unidade controlada, a partir da posição planejada.</summary>
        private void ShowSelfAttackRange()
        {
            if (_controlled == null) return;
            SetBaseRange(_controlled.plannedAnchor, _controlled.EffectiveAttackRange, Tuning.Get().attackOutlineColor,
                         withMove: _mode == PlanMode.Idle && _controlled.remainingAP >= TickRules.Duration(_controlled, ActionType.Move, false));
        }

        /// <summary>Nos modos Idle/mira-unidade: hover em inimigo mostra o range DELE em vermelho.</summary>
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
                    ShowRangeOverlay(hovered.anchor, hovered.stats.Footprint, hovered.EffectiveAttackRange, Tuning.Get().enemyRangeColor, null);
                }
            }
            else if (_rangeHoverUnit != null)
            {
                _rangeHoverUnit = null;
                RestoreBaseRange();
            }
        }

        private void EnterMovePicking()
        {
            ClearRangeGhosts(); // esconde o overlay de range durante o picking de movimento
            var from     = _controlled.plannedAnchor;
            var blockers = BlockerUnits(_controlled);
            _reachable   = _grid.GetReachableAnchors(from, _controlled.EffectiveMoveStep,
                               _controlled.stats.Footprint, blockers);
            _reachable.Add(from);

            _grid.HighlightAnchors(_reachable, (_controlled.stats.Footprint - 1) / 2);
            EnsureCursorGhost();
            SetCursorGhostColor(Tuning.Get().cursorGhostColor);   // a mira de magia anterior deixava o fantasma na cor dela
            SetMode(PlanMode.MovePicking);
        }

        private void CommitMove(Vector2Int dest)
        {
            _controlled.plannedPath.Add(dest);
            _controlled.plannedAnchor = dest;
            _controlled.actionSequence.Add(new ScheduledAction
                { Type = ActionType.Move, Index = _controlled.plannedMoveCount, IsBonus = false, BonusStep = Vector2Int.zero });
            _controlled.plannedMoveCount++;

            // ghost permanente no waypoint confirmado
            var pg = CreateGhostAt(dest, Tuning.Get().moveGhostColor);
            _pathGhosts.Add(pg);

            HideCursorGhost();
            SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RefreshSequenceVisuals();
        }

        private void CancelAllMoves()
        {
            _controlled.plannedMoveCount  = 0;
            _controlled.plannedAnchor     = _controlled.PlanStartAnchor;
            _controlled.plannedPath.Clear();
            // Devolve PAB dos movimentos bônus (Passo Rápido)
            foreach (var a in _controlled.actionSequence)
                if (a.Type == ActionType.Move && a.IsBonus)
            _controlled.actionSequence.RemoveAll(a => a.Type == ActionType.Move);
            _controlled.hasPlannedBonus = false;

            ClearPathGhosts();
            HideCursorGhost();
            _grid.ClearHighlight();
            SyncButtonStates();
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            RefreshSequenceVisuals();
        }

        // ------------------------------------------------------------------ PICKING: ATAQUE UNIDADE

        private static Color ColUnitTarget => Tuning.Get().unitTargetColor;

        private void EnterAttackUnitPicking()
        {
            _targetableEnemies.Clear();
            foreach (var u in _allUnits)
                if (!u.IsDead && u.team != _controlled.team)
                    _targetableEnemies.Add(u);

            // A mira destaca o FOOTPRINT do alvo sob o cursor (SetTargeted). Além disso
            // mostramos o range de ataque no grid para o jogador saber o alcance.
            SetMode(PlanMode.AttackUnitPicking);
            ShowSelfAttackRange();
            // 2026-12-05: a mira aceita SEMPRE uma célula livre ao alcance (mira livre, sem alvo): inimigo ou chão.
            _attackable.Clear();
            {
                var from = _controlled.plannedAnchor; int fp = _controlled.stats.Footprint;
                foreach (var c in ReachCells(from, fp, _controlled.EffectiveAttackRange))
                    if (!GridManager.FootprintsOverlap(from, fp, c, 1)) _attackable.Add(c);
                _hud.ShowPlanNote(CurveFreeAim() ? "Curva: clique num inimigo ou numa célula livre (mira livre)."
                                                 : "Clique num inimigo, ou numa célula ao alcance para golpear o chão (mira livre).");
            }
        }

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


            // Marca a UNIDADE como alvo (footprint + sprite vermelhos), em vez de um losango no tile.
            // Um marcador invisível sobre a unidade ancora o número da ordem (mantém o 1:1 com a sequência).
            target.SetAttackMarked(true);
            if (GridManager.FootprintGap(_controlled.plannedAnchor, _controlled.stats.Footprint, target.plannedAnchor, target.stats.Footprint) > _controlled.EffectiveAttackRange)
                _hud.ShowPlanNote($"{target.unitName} está fora do alcance: o golpe sai no campo, no alcance máximo, na direção dele (sem bônus de mira livre).");
            var marker = new GameObject("UnitAttackMarker");
            marker.transform.position = target.HeadWorld;
            _pathGhosts.Add(marker);

            HideCursorGhost();
            SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RefreshSequenceVisuals();
        }

        // ------------------------------------------------------------------ PICKING: ATAQUE TILE

        private static Color ColTileTarget => Tuning.Get().tileTargetColor; // ciano

        private void EnterAttackTilePicking()
        {
            // Mira livre: qualquer CÉLULA ao alcance (fora do próprio corpo).
            var from = _controlled.plannedAnchor;
            int fp = _controlled.stats.Footprint;
            _attackable.Clear();
            foreach (var c in ReachCells(from, fp, _controlled.EffectiveAttackRange))
                if (!GridManager.FootprintsOverlap(from, fp, c, 1)) _attackable.Add(c);
            SetMode(PlanMode.AttackTilePicking);
            SetBaseRange(from, _controlled.EffectiveAttackRange, Tuning.Get().attackOutlineColor, withMove: false);
        }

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

            // marcador invisível para o número da ordem (a forma aparece em RefreshPlannedShapes)
            var tileMarker = new GameObject("TileAttackMarker");
            tileMarker.transform.position = _grid.CellToWorld(anchor) + _grid.positionOffset + Vector3.up * 0.4f;
            _pathGhosts.Add(tileMarker);
            ClearCursorShape();

            HideCursorGhost();
            SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RefreshSequenceVisuals();
        }

        // Passo Rápido não tem picking no planejamento: o destino do passo é escolhido na
        // fase de ação (ver RoundManager.DoBonusStep). Aqui só reserva o PAB (OnQuickStepClick).

        // ------------------------------------------------------------------ CANCEL / UNDO

        private void OnUndoClick()
        {
            if (!_active || _controlled == null) return;
            if (_controlled.actionSequence.Count == 0) return;

            var last = _controlled.actionSequence[_controlled.actionSequence.Count - 1];

            if (last.Type == ActionType.Move)
            {
                _controlled.plannedPath.RemoveAt(_controlled.plannedPath.Count - 1);
                _controlled.plannedMoveCount--;
                _controlled.plannedAnchor = _controlled.plannedMoveCount > 0
                    ? _controlled.plannedPath[_controlled.plannedPath.Count - 1]
                    : _controlled.PlanStartAnchor;
                if (last.IsBonus)
                {
                    // Desfez o movimento com Passo Rápido — limpa o destino escolhido em
                    // EnterQuickStepPicking/CommitQuickStep (senão hasPlannedBonus ficaria
                    // true residual, vazando para o próximo round mesmo sem plano novo).
                    _controlled.hasPlannedBonus = false;
                }
            }
            else if (last.Type == ActionType.Attack)
            {
                _controlled.plannedAttacks.RemoveAt(_controlled.plannedAttacks.Count - 1);

                if (_pathGhosts.Count > 0)
                {
                    var lastGhost = _pathGhosts[_pathGhosts.Count - 1];
                    if (lastGhost != null) Destroy(lastGhost);
                    _pathGhosts.RemoveAt(_pathGhosts.Count - 1);
                }
            }
            else if (last.Type == ActionType.Concentrate)
            {
                if (_controlled.plannedConcentrations > 0) _controlled.plannedConcentrations--;
            }
            else if (last.Type == ActionType.UseItem) RemovePlannedItem(last.Index);
            else if (last.Type == ActionType.Spell)
            {
                // Desfazer tirava a magia da sequência mas a deixava em plannedSpells (e ia assim pelo
                // PlanWire). Remove das duas e reindexa as que vinham depois.
                if (last.Index >= 0 && last.Index < _controlled.plannedSpells.Count)
                {
                    _controlled.plannedSpells.RemoveAt(last.Index);
                    for (int i = 0; i < _controlled.actionSequence.Count; i++)
                        if (_controlled.actionSequence[i].Type == ActionType.Spell && _controlled.actionSequence[i].Index > last.Index)
                        { var x = _controlled.actionSequence[i]; x.Index--; _controlled.actionSequence[i] = x; }
                }
                if (_mode == PlanMode.SpellTilePicking) { _pendingSpell = null; SetMode(PlanMode.Idle); }
            }

            _controlled.actionSequence.RemoveAt(_controlled.actionSequence.Count - 1);
            _controlled.RecomputePlannedAnchor();   // desfazer um Salto volta a posição planejada

            if (_mode == PlanMode.MovePicking) SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            ClearGhostLabels();
            RefreshSequenceVisuals();
            if (_mode == PlanMode.Idle) ShowSelfAttackRange(); // range acompanha a posição planejada
        }

        private void OnClearClick()
        {
            if (!_active || _controlled == null) return;
            // O teste de "plano vazio" olhava só andar/atacar/concentrar: com um plano só de magia,
            // Limpar não fazia nada. A sequência é a fonte da verdade.
            if (_controlled.actionSequence.Count == 0 && _controlled.plannedSpells.Count == 0
                && _controlled.plannedMoveCount == 0 && _controlled.plannedAttacks.Count == 0 && _controlled.plannedConcentrations == 0) return;

            _controlled.plannedMoveCount = 0;
            _controlled.plannedAnchor = _controlled.PlanStartAnchor;
            _controlled.plannedPath.Clear();
            _controlled.plannedAttacks.Clear();
            _controlled.plannedSpells.Clear();
            _pendingSpell = null;
            _controlled.reservedMana = 0;
            _controlled.plannedConcentrations = 0;
            _controlled.actionSequence.Clear();
            _controlled.hasPlannedBonus = false;
            _controlled.bonusDamageThisAttack = false;

            ClearPathGhosts();
            HideCursorGhost();
            _grid.ClearHighlight();
            if (_mode != PlanMode.Idle) SetMode(PlanMode.Idle);
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RefreshSequenceVisuals();
            ShowSelfAttackRange(); // recomputa o range para a posição resetada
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

        // ------------------------------------------------------------------ MODO INTENÇÃO

        private bool PointerOverUI()
        {
            // O EventSystem UGUI não enxerga UI Toolkit. Usa o picking real do painel
            // do BattleHUD (fix 2026-11-10: clique em botões da HUD vazava pro grid,
            // impedindo confirmar intenções pelo botão).
            return _hud != null && _hud.IsPointerOverUI();
        }

        /// <summary>Teclas e cliques do Modo Intenção. Devolve true se consumiu o input do frame.</summary>
        private bool HandleIntentInput()
        {
            // Tutorial (anexo §2.6): com um card de feedback aberto, Espaço/Enter são do card — não do plano.
            if (TutorialHud.Active && TutorialHud.BlockPlanInput) return false;
            if (_hud.HandleActionBarKeys()) return true;
            var kb = Keyboard.current;
            if (kb != null)
            {
                // R gira o golpe 90° (2026-11-30): horizontal ↔ vertical; vale para os próximos ataques planejados.
                if (kb.rKey.wasPressedThisFrame) { ToggleSwing(); return true; }
                if (kb.backspaceKey.wasPressedThisFrame && _controlled.actionSequence.Count > 0 && TutorialHud.AllowsRound("undo")) { OnUndoClick(); return true; }
                bool confirmKey = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                               || kb.spaceKey.wasPressedThisFrame;
                if (confirmKey) FlushPendingWall();
                if (confirmKey && _controlled.actionSequence.Count > 0 && TutorialHud.AllowsRound("confirm")) { OnConfirmRequested?.Invoke(); return true; }
            }

            // Só o botão esquerdo: o direito já é o arrasto da câmera.
            bool left = PointerInput.ClickThisFrame;
            if (!left || PointerOverUI()) return false;

            bool shift = kb != null && kb.shiftKey.isPressed;
            bool ctrl  = kb != null && kb.ctrlKey.isPressed;

            var unit = HitUnitWithCollider();
            return FreeClick(unit, shift, ctrl);
        }

        // ------------------------------------------------------------------ MODO LIVRE

        private bool FreeClick(Unit unit, bool shift, bool ctrl)
        {
            if (unit != null && !unit.IsDead && unit.IsHostileTo(_controlled))
            {
                if (!TutorialHud.Allows("attack")) return false;   // tutorial: atacar só na lição de ataque
                bool dbl = _lastEnemyClicked == unit && Time.unscaledTime - _lastEnemyClickTime < 0.4f;
                _lastEnemyClicked = unit; _lastEnemyClickTime = Time.unscaledTime;
                FreeAppendAttack(unit, fill: dbl && !shift);
                return true;
            }
            var cell = HitAnchor();
            if (!cell.HasValue || !_grid.IsAnchorInBounds(cell.Value, _controlled.stats.Footprint)) return false;
            if (unit != null && unit != _controlled) return false;
            if (!TutorialHud.Allows("move")) return false;     // tutorial: andar só nas lições de movimento
            if (_retargetIdx >= 0) { RetargetMove(_retargetIdx, cell.Value); return true; }
            FreeAppendMove(cell.Value);
            return true;
        }

        private bool CanReachFrom(Vector2Int from, Vector2Int to)
        {
            var reach = _grid.GetReachableAnchors(from, _controlled.EffectiveMoveStep, _controlled.stats.Footprint, BlockerUnits(_controlled));
            return to == from || reach.Contains(to);
        }

        // ---------------------------------------------------------------- MAGIA (GDD-019)
        private SpellDef _pendingSpell;

        /// <summary>Jogador escolheu uma magia no menu da HUD: primeiro os incrementos (GDD-023),
        /// depois sem alvo → entra direto; com alvo → escolhe tile.</summary>
        private void OnSpellPick(string spellId)
        {
            if (!_active || _controlled == null) return;
            var s = SpellCatalog.Get(spellId);
            if (s == null) { Debug.LogWarning($"[Plano] magia desconhecida: {spellId}"); return; }
            if (!_controlled.CanFitSpell(s, out string why0))
            {
                _hud.ShowPlanNote($"{s.displayName}: {why0}"); return;
            }
            bool anyBoost = false;
            foreach (var b in SpellBoosts.All) if (SpellBoosts.Allowed(s, b)) { anyBoost = true; break; }
            if (anyBoost) ShowSpellBoostMenu(s, 0);
            else ContinueSpellPick(s);
        }

        /// <summary>Menu radial (2026-11-29): magia e incrementos já escolhidos no próprio menu.</summary>
        private void OnSpellCast(string spellId, int flags)
        {
            if (!_active || _controlled == null) return;
            var s = SpellCatalog.Get(spellId);
            if (s == null) { Debug.LogWarning($"[Plano] magia desconhecida: {spellId}"); return; }
            ContinueSpellPick(SpellBoosts.Apply(s, flags));
        }

        /// <summary>Menu de incrementos da magia: cada toque liga/desliga um incremento; "Conjurar" segue para o alvo.</summary>
        private void ShowSpellBoostMenu(SpellDef baseDef, int flags)
        {
            var cur = SpellBoosts.Apply(baseDef, flags);
            var opts = new List<(string, System.Action)>();
            foreach (var b in SpellBoosts.All)
            {
                if (!SpellBoosts.Allowed(baseDef, b)) continue;
                var bb = b;
                int lv = SpellBoosts.Level(flags, b), max = SpellBoosts.MaxLevel(baseDef, b);
                // Menu antigo (2026-12-01): cada toque sobe um nível; passou do máximo volta a 0.
                opts.Add(($"{(lv > 0 ? TextIcons.BoxOn : TextIcons.BoxOff)} {SpellBoosts.Icon(b)} {SpellBoosts.Label(baseDef, b)}  <size=12><color=#6b4a1e>nível {lv}/{max} · {SpellBoosts.Cost(baseDef, b)} {baseDef.BoostResource}/nível</color></size>", () =>
                {
                    int next = SpellBoosts.WithLevel(flags, bb, lv >= max ? 0 : lv + 1);
                    if (lv < max && !_controlled.CanFitSpell(SpellBoosts.Apply(baseDef, next), out string why))
                        _hud.ShowPlanNote($"{SpellBoosts.Label(baseDef, bb)}: {why}");
                    else flags = next;
                    ShowSpellBoostMenu(baseDef, flags);
                }));
            }
            opts.Add(($"<b>Conjurar</b>  <size=12><color=#6b4a1e>{cur.CostText} · {TickRules.Duration(_controlled, ActionType.Spell, false, cur)} ação{(TickRules.Duration(_controlled, ActionType.Spell, false, cur) == 1 ? "" : "s")}</color></size>", () =>
            {
                _hud.HideReactionMenu();
                ContinueSpellPick(cur);
            }));
            opts.Add(("Cancelar", () => _hud.HideReactionMenu()));
            string amount = (baseDef.baseAmount > 0f || baseDef.potFactor > 0f) ? $" · ~{SpellResolver.Amount(_controlled, cur)}" : "";
            _hud.ShowChoiceTitled("INCREMENTAR MAGIA",
                $"<b>{baseDef.displayName}</b>{amount} · alcance {SpellResolver.Reach(_controlled, cur)}\n<size=12><color=#5f6072>Mana livre {_controlled.AvailableMana}</color></size>",
                opts.ToArray());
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
            _hud.ShowPlanNote($"{s.displayName}: escolha o {(s.effect == SpellEffect.Leap || s.effect == SpellEffect.Teleport ? "destino" : "alvo")} (alcance {SpellResolver.Reach(_controlled, s)}{(s.area > 0 ? $", área {s.area}" : "")}). Esc cancela.");
        }

        private void EnterSpellTilePicking(SpellDef s)
        {
            ClearRangeGhosts();
            var from = _controlled.plannedAnchor;
            _attackable.Clear();
            int fp = _controlled.stats.Footprint;
            int reach = SpellResolver.Reach(_controlled, s);
            int budget = reach + fp;
            for (int dx = -budget; dx <= budget; dx++)
            for (int dy = -budget; dy <= budget; dy++)
            {
                var a = new Vector2Int(from.x + dx, from.y + dy);
                if (!_grid.IsAnchorInBounds(a, fp)) continue;
                if (GridManager.FootprintGap(from, fp, a, fp) <= reach) _attackable.Add(a);
            }
            var col = ElementInfo.Color(s.PrimaryElement);
            _grid.HighlightAnchors(_attackable, col, true, (_controlled.stats.Footprint - 1) / 2);
            EnsureCursorGhost();
            SetCursorGhostColor(col);
            SetMode(PlanMode.SpellTilePicking);
        }

        // Muralha (2026-12-05): parede em LINHA de blocos 3×3. 1º clique = começo, 2º clique = fim (a linha segue o eixo mais
        // longo, no máximo WallPieces blocos); com o mouse parado no fim a prévia mostra a parede. Esc com só o começo = 1 bloco.
        private readonly List<Vector2Int> _wallPieces = new List<Vector2Int>();
        private readonly List<GameObject> _wallMarks = new List<GameObject>();
        private Vector2Int? _wallStart, _wallHoverEnd;

        /// <summary>Blocos da linha de <paramref name="a"/> até <paramref name="b"/>, só os ao alcance e dentro do mapa.</summary>
        private List<Vector2Int> WallLine(Vector2Int a, Vector2Int b)
        {
            var list = new List<Vector2Int>();
            int dx = b.x - a.x, dy = b.y - a.y, w = SpellResolver.WallSize;
            bool alongX = Mathf.Abs(dx) >= Mathf.Abs(dy);
            int n = (alongX ? Mathf.Abs(dx) : Mathf.Abs(dy)) / w + 1;
            n = Mathf.Min(n, SpellResolver.WallPieces(_controlled, SpellResolver.WallPower(_pendingSpell)));
            var step = alongX ? new Vector2Int(dx < 0 ? -w : w, 0) : new Vector2Int(0, dy < 0 ? -w : w);
            int fp = _controlled.stats.Footprint, reach = SpellResolver.Reach(_controlled, _pendingSpell);
            for (int i = 0; i < n; i++)
            {
                var p = a + step * i;
                if (!_grid.IsAnchorInBounds(p, w)) continue;
                if (GridManager.FootprintGap(_controlled.plannedAnchor, fp, p, w) > reach) continue;
                list.Add(p);
            }
            return list;
        }

        private void ShowWallMarks(List<Vector2Int> pieces)
        {
            ActionFx.ClearMarks(_wallMarks);
            if (pieces.Count == 0) return;
            _wallMarks.AddRange(ActionFx.HoldMarks(_grid, SpellResolver.CellsOfPieces(pieces), new Color(0.72f, 0.58f, 0.36f, 0.75f)));
        }

        private void AddWallPiece(Vector2Int cell)
        {
            var s = _pendingSpell; if (s == null) return;
            int fp = _controlled.stats.Footprint, reach = SpellResolver.Reach(_controlled, s);
            if (GridManager.FootprintGap(_controlled.plannedAnchor, fp, cell, SpellResolver.WallSize) > reach)
            { _hud.ShowPlanNote($"{s.displayName}: fora de alcance ({reach} células)."); return; }
            int max = SpellResolver.WallPieces(_controlled, SpellResolver.WallPower(s));
            if (!_wallStart.HasValue)
            {
                _wallStart = cell; _wallPieces.Clear(); _wallPieces.Add(cell);
                ShowWallMarks(_wallPieces);
                _hud.ShowPlanNote($"{s.displayName}: clique onde a parede termina (até {max} blocos 3×3, reta). Esc = só 1 bloco.");
                return;
            }
            var line = WallLine(_wallStart.Value, cell);
            if (line.Count == 0) line.Add(_wallStart.Value);
            _wallPieces.Clear(); _wallPieces.AddRange(line);
            _hud.ShowPlanNote($"{s.displayName}: parede de {line.Count} bloco(s).");
            FinishWall();
        }

        private bool _finishingWall;
        private void FlushPendingWall()
        {
            if (_finishingWall || _wallPieces.Count == 0 || _pendingSpell == null) return;
            FinishWall();
        }

        private void FinishWall()
        {
            if (_finishingWall) return;
            _finishingWall = true;
            try { FinishWallCore(); } finally { _finishingWall = false; }
        }

        private void FinishWallCore()
        {
            var s = _pendingSpell;
            ActionFx.ClearMarks(_wallMarks);
            if (s != null && _wallPieces.Count > 0)
            {
                AppendSpell(s, null, _wallPieces[0], new List<Vector2Int>(_wallPieces));   // Pieces antes do RebuildPlanVisuals
            }
            _wallPieces.Clear(); _wallStart = null; _wallHoverEnd = null;
            _pendingSpell = null;
            HideCursorGhost(); ClearCursorShape();
            SetMode(PlanMode.Idle);
        }

        private void CommitSpellTile(Vector2Int anchor, Unit aimedUnit = null)
        {
            var s = _pendingSpell;
            if (s == null) return;
            if (s.effect == SpellEffect.Barrier) { AddWallPiece(anchor); return; }
            Unit target = aimedUnit;
            if (target == null)
            {
                if (!_attackable.Contains(anchor)) return;
                foreach (var o in _allUnits)
                    if (o != null && !o.IsDead && o != _controlled && GridManager.FootprintsOverlap(o.anchor, o.stats.Footprint, anchor, _controlled.stats.Footprint)) { target = o; break; }
            }
            // Destino de Salto/Passo do vento precisa estar livre: avisa na hora, não só ao resolver.
            // 2026-11-30: destino de Salto/Passo do vento pode ter unidade (no plano ela pode sair dali);
            // a resolução pousa no ponto livre mais perto. Não é alvo: é só o lugar.
            if (s.effect == SpellEffect.Leap || s.effect == SpellEffect.Teleport) target = null;
            // Salto/Passo do vento: a resolução mede do anchor real até o destino; a mira tem que medir igual.
            // Diagnóstico (2026-11-29): um Salto passou pela mira 41 tiles longe com alcance 15.
            if (s.effect == SpellEffect.Leap || s.effect == SpellEffect.Teleport)
            {
                int fpS = _controlled.stats.Footprint, reachS = SpellResolver.Reach(_controlled, s);
                int gapS = GridManager.FootprintGap(_controlled.plannedAnchor, fpS, anchor, fpS);
                Debug.Log($"[Plano] {s.id}: de {_controlled.plannedAnchor} (anchor {_controlled.anchor}) para {anchor}, distância {gapS}, alcance {reachS}, naMira={_attackable.Contains(anchor)}, alvo={(aimedUnit != null ? aimedUnit.unitName : "—")}");
                if (gapS > reachS)
                { _hud.ShowPlanNote($"{s.displayName}: fora de alcance ({reachS} células a partir de onde você vai estar)."); return; }
                if (s.effect == SpellEffect.Leap && _grid.GetHeight(anchor.x, anchor.y) - _grid.GetHeight(_controlled.plannedAnchor.x, _controlled.plannedAnchor.y) > SpellResolver.LeapRise)
                { _hud.ShowPlanNote($"{s.displayName}: alto demais para saltar (até +{SpellResolver.LeapRise} de altura). O Passo do vento sobe qualquer altura."); return; }
            }
            AppendSpell(s, target, anchor);
            _pendingSpell = null;
            HideCursorGhost(); ClearCursorShape();
            SetMode(PlanMode.Idle);
            // 2026-12-01 (log do feedback #71): mirar numa unidade fora do alcance vale, mas a magia só acerta quem
            // estiver no ponto mais perto dela na hora de sair. Avisa em vez de deixar a Mana ir sem o jogador saber.
            if (target != null && s.range > 0 && s.effect != SpellEffect.Leap && s.effect != SpellEffect.Teleport && s.area == 0)
            {
                int gapW = GridManager.FootprintGap(_controlled.plannedAnchor, _controlled.stats.Footprint, target.anchor, target.stats.Footprint), reachW = SpellResolver.Reach(_controlled, s);
                if (gapW > reachW)
                    _hud.ShowPlanNote($"{s.displayName}: {target.unitName} está fora do alcance ({gapW} > {reachW}). A magia sai no ponto mais perto dele e só acerta se ele estiver lá.");
            }
        }

        private void AppendSpell(SpellDef s, Unit target, Vector2Int tile, List<Vector2Int> pieces = null)
        {
            _controlled.plannedSpells.Add(new PlannedSpell { SpellId = s.id, Boosts = s.boosts, TargetUnit = target, TargetTile = tile, Pieces = pieces });
            _controlled.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = _controlled.plannedSpells.Count - 1 });
            _controlled.RecomputePlannedAnchor();   // Salto/Passo do vento: o resto do plano parte do destino
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            _hud.LogAction($"✦ {_controlled.unitName} planejou <b>{s.displayName}</b> [{s.MontageText()}]{(target != null ? " em " + target.unitName : "")}", _controlled);
            SyncButtonStates();
            RebuildPlanVisuals();
        }

        private void FreeAppendMove(Vector2Int c)
        {
            if (!_controlled.CanFit(ActionType.Move)) { _hud.ShowPlanNote("Sem ação livre para andar"); return; }
            var from = _controlled.plannedAnchor;
            if (c == from) return;
            if (!CanReachFrom(from, c))
            {
                _hud.ShowPlanNote($"Longe demais: uma andada cobre até {_controlled.EffectiveMoveStep} tiles");
                return;
            }
            _controlled.plannedPath.Add(c);
            _controlled.plannedAnchor = c;
            _controlled.actionSequence.Add(new ScheduledAction { Type = ActionType.Move, Index = _controlled.plannedMoveCount });
            _controlled.plannedMoveCount++;
            _previewUnit = null; _previewCell = c;
            RebuildPlanVisuals();
        }

        private void FreeAppendAttack(Unit target, bool fill)
        {
            int added = 0;
            while (_controlled.CanFit(ActionType.Attack))
            {
                _controlled.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = target, TargetTile = target.anchor, Vertical = _controlled.swingVertical });
                _controlled.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = _controlled.plannedAttacks.Count - 1 });
                _controlled.RecomputeTickBudget();
                added++;
                if (!fill) break;
            }
            if (added == 0) { _hud.ShowPlanNote("Sem ação livre para atacar"); return; }
            int gap = GridManager.FootprintGap(_controlled.plannedAnchor, _controlled.stats.Footprint, target.anchor, target.stats.Footprint);
            if (gap > _controlled.stats.AttackRange)
                _hud.ShowPlanNote("Atenção: daquela posição o alvo está fora de alcance — ande antes");
            _previewUnit = target; _previewCell = null;
            RebuildPlanVisuals();
        }

        private void RecomputePlannedAnchor() => _controlled.RecomputePlannedAnchor();   // conta Salto/Passo do vento

        private Vector2Int PositionBefore(int seqIdx)
        {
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
            if (!CanReachFrom(PositionBefore(seqIdx), c))
            { _hud.ShowPlanNote($"Longe demais: uma andada cobre até {_controlled.EffectiveMoveStep} tiles"); return; }
            _controlled.plannedPath[a.Index] = c;
            RecomputePlannedAnchor();
            RebuildPlanVisuals();
        }

        /// <summary>Tira a poção do plano e reindexa as outras UseItem (a sequência já não tem a ação removida, ou ainda tem: ambos funcionam).</summary>
        private void RemovePlannedItem(int index)
        {
            if (index < 0 || index >= _controlled.plannedItems.Count) return;
            _controlled.plannedItems.RemoveAt(index);
            for (int i = 0; i < _controlled.actionSequence.Count; i++)
                if (_controlled.actionSequence[i].Type == ActionType.UseItem && _controlled.actionSequence[i].Index > index)
                { var x = _controlled.actionSequence[i]; x.Index--; _controlled.actionSequence[i] = x; }
        }

        private void RemoveAction(int seqIdx)
        {
            if (seqIdx < 0 || seqIdx >= _controlled.actionSequence.Count) return;
            var a = _controlled.actionSequence[seqIdx];
            _controlled.actionSequence.RemoveAt(seqIdx);
            if (a.Type == ActionType.Move && a.Index < _controlled.plannedPath.Count)
            {
                _controlled.plannedPath.RemoveAt(a.Index); _controlled.plannedMoveCount--;
                for (int i = 0; i < _controlled.actionSequence.Count; i++)
                    if (_controlled.actionSequence[i].Type == ActionType.Move && _controlled.actionSequence[i].Index > a.Index)
                    { var x = _controlled.actionSequence[i]; x.Index--; _controlled.actionSequence[i] = x; }
                _controlled.hasPlannedBonus = false;
            }
            else if (a.Type == ActionType.Attack && a.Index < _controlled.plannedAttacks.Count)
            {
                _controlled.plannedAttacks.RemoveAt(a.Index);
                for (int i = 0; i < _controlled.actionSequence.Count; i++)
                    if (_controlled.actionSequence[i].Type == ActionType.Attack && _controlled.actionSequence[i].Index > a.Index)
                    { var x = _controlled.actionSequence[i]; x.Index--; _controlled.actionSequence[i] = x; }
            }
            else if (a.Type == ActionType.Concentrate && _controlled.plannedConcentrations > 0) _controlled.plannedConcentrations--;
            else if (a.Type == ActionType.UseItem) RemovePlannedItem(a.Index);
            else if (a.Type == ActionType.Spell && a.Index < _controlled.plannedSpells.Count)
            {
                _controlled.plannedSpells.RemoveAt(a.Index);
                for (int i = 0; i < _controlled.actionSequence.Count; i++)
                    if (_controlled.actionSequence[i].Type == ActionType.Spell && _controlled.actionSequence[i].Index > a.Index)
                    { var x = _controlled.actionSequence[i]; x.Index--; _controlled.actionSequence[i] = x; }
            }
            RecomputePlannedAnchor();
            _hud.SelectSeqIndex(-1);
            RebuildPlanVisuals();
        }

        private void SwapAction(int i, int j)
        {
            if (i < 0 || j < 0 || i >= _controlled.actionSequence.Count || j >= _controlled.actionSequence.Count) return;
            var t = _controlled.actionSequence[i];
            _controlled.actionSequence[i] = _controlled.actionSequence[j];
            _controlled.actionSequence[j] = t;
            if (!_controlled.PlanStartsInRound())
            {   // a ação longa no meio empurraria outra para começar depois da linha do round: desfaz a troca
                _controlled.actionSequence[j] = _controlled.actionSequence[i];
                _controlled.actionSequence[i] = t;
                _hud.ShowPlanNote("Assim uma ação começaria depois do fim do round: só a última pode atravessar a linha");
                return;
            }
            RecomputePlannedAnchor();
            RebuildPlanVisuals();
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
                    _retargetIdx = idx;
                    _hud.ShowPlanNote("Clique no tile do novo destino (Esc cancela)");
                    break;
            }
        }

        /// <summary>Recria os fantasmas e marcas a partir do plano atual da unidade (1 por ação da fila).</summary>
        private void RebuildPlanVisuals()
        {
            ClearPathGhosts();
            foreach (var u in _allUnits) if (u != null) u.SetAttackMarked(false);
            foreach (var a in _controlled.actionSequence)
            {
                if (a.Type == ActionType.Move && a.Index < _controlled.plannedPath.Count)
                    _pathGhosts.Add(CreateGhostAt(_controlled.plannedPath[a.Index], Tuning.Get().moveGhostColor));
                else if (a.Type == ActionType.Spell && a.Index < _controlled.plannedSpells.Count)
                {
                    var sp = _controlled.plannedSpells[a.Index];
                    var def = sp.Def;
                    if (def != null && def.range >= 0)
                    {
                        if (sp.TargetUnit != null || def.area > 0) _pathGhosts.Add(new GameObject("SpellAimMarker"));   // células reais em RefreshPlannedShapes
                        else _pathGhosts.Add(CreateGhostAt(sp.TargetTile, ElementInfo.Color(def.PrimaryElement)));
                    }
                }
                else if (a.Type == ActionType.Attack && a.Index < _controlled.plannedAttacks.Count)
                {
                    var t = _controlled.plannedAttacks[a.Index].TargetUnit;
                    if (t != null) t.SetAttackMarked(true);
                    var marker = new GameObject("UnitAttackMarker");
                    marker.transform.position = t != null ? t.HeadWorld : _controlled.HeadWorld;
                    _pathGhosts.Add(marker);
                }
            }
            HideCursorGhost();
            _grid.ClearHighlight();
            _controlled.RecomputeTickBudget(); _hud.UpdateAPDisplay(_controlled);
            SyncButtonStates();
            RefreshSequenceVisuals();
            ShowSelfAttackRange();
        }

        /// <summary>Toggle BAP clicando no ghost tile (movimento) ou unidade marcada (ataque).</summary>
        private void HandleBapClickOnTile()
        {
            int clickedIdx = -1;
            var anchor = HitAnchor();

            if (anchor.HasValue)
            {
                // Ghosts de movimento: índice i em _pathGhosts / actionSequence = mesmo plannedPath
                int pathIdx = _controlled.plannedPath.IndexOf(anchor.Value);
                if (pathIdx >= 0)
                {
                    // Mapeia índice plannedPath → índice actionSequence (só Move)
                    for (int i = 0; i < _controlled.actionSequence.Count; i++)
                    {
                        if (_controlled.actionSequence[i].Type == ActionType.Move
                            && _controlled.actionSequence[i].Index == pathIdx)
                        { clickedIdx = i; break; }
                    }
                }
            }

            // Se não achou ghost de movimento, tenta unidade marcada (ataque ou magia)
            if (clickedIdx < 0)
            {
                var hoveredUnit = HitUnitWithCollider();
                if (hoveredUnit != null && hoveredUnit.team != _controlled.team
                    && hoveredUnit.IsAttackMarked)
                {
                    for (int i = 0; i < _controlled.actionSequence.Count; i++)
                    {
                        if (_controlled.actionSequence[i].Type == ActionType.Attack)
                        {
                            int atkIdx = _controlled.actionSequence[i].Index;
                            if (atkIdx < _controlled.plannedAttacks.Count
                                && _controlled.plannedAttacks[atkIdx].Mode == AttackMode.Unit
                                && _controlled.plannedAttacks[atkIdx].TargetUnit == hoveredUnit)
                            { clickedIdx = i; break; }
                        }
                    }
                }
            }

            if (clickedIdx >= 0)
                OnSeqChipToggled(clickedIdx);
        }

        // ------------------------------------------------------------------ MODE

        private void SetMode(PlanMode mode)
        {
            // Saiu da mira da Muralha por qualquer caminho (outra ação, confirmar): os blocos escolhidos entram no plano.
            if (_mode == PlanMode.SpellTilePicking && mode != PlanMode.SpellTilePicking) FlushPendingWall();
            // Ao sair da mira de unidade (cancelar, confirmar ou trocar de modo),
            // limpa o realce vermelho da unidade que estava sob o cursor.
            if (mode != PlanMode.AttackUnitPicking && _lastTargetedUnit != null)
            {
                _lastTargetedUnit.SetTargeted(false);
                _lastTargetedUnit = null;
            }
            if (mode != PlanMode.AttackUnitPicking && mode != PlanMode.AttackTilePicking) ClearCursorShape();
            _mode = mode;
            if (mode == PlanMode.Idle)
            {
                SetCursorGhostColor(Tuning.Get().cursorGhostColor);
                _grid.ClearHighlight();  // limpa o tint de picking (movimento/tile)
                ShowSelfAttackRange();   // range como overlay de ghost (não tinge o tile)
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
            if (!_active || !PointerInput.Available) return;
            // Sandbox: com o menu da sala aberto, o mapa não recebe nada.
            if (SandboxLauncher.MenuOpen) return;
            if (PointerInput.BackThisFrame && (IsPicking || _retargetIdx >= 0)) BackHandledFrame = Time.frameCount;

            // ESC: cancela a troca de destino; senão volta no menu (quando não está em nenhum modo de picking)
            if (_retargetIdx >= 0 && PointerInput.BackThisFrame)
            { _retargetIdx = -1; return; }
            if (_mode == PlanMode.SpellTilePicking && PointerInput.BackThisFrame && _wallPieces.Count > 0)
            { FinishWall(); return; }   // Muralha: Esc fecha com os blocos já escolhidos
            if (_mode == PlanMode.SpellTilePicking && PointerInput.BackThisFrame)
            {
                _pendingSpell = null; HideCursorGhost(); ClearCursorShape(); SetMode(PlanMode.Idle); return;
            }
            if (_mode == PlanMode.Idle && PointerInput.BackThisFrame)
            {
                // Esc (2026-11-15): sem nada armado, desfaz a última ação; plano vazio, alterna o que a HUD mostra.
                if (_hud.CloseOpenPopup()) { BackHandledFrame = Time.frameCount; return; }
                if (SandboxLauncher.Active) return;   // Sandbox: o Esc sem nada armado abre o menu da sala (SandboxController)
                if (_controlled.actionSequence.Count > 0) OnUndoClick(); else _hud.GoBack();
                return;
            }

            // Esc sai da mira de ataque.
            if ((_mode == PlanMode.AttackUnitPicking || _mode == PlanMode.AttackTilePicking) && PointerInput.BackThisFrame)
            { SetMode(PlanMode.Idle); ShowSelfAttackRange(); return; }
            // Teclas da barra de ações valem em qualquer modo (2 Atacar, 3 Mirar livre...).
            if (_mode != PlanMode.Idle && _hud.HandleActionBarKeys()) return;

            // Modo Intenção: um clique monta a fila inteira (GDD-016 §6).
            if (_mode == PlanMode.Idle && HandleIntentInput()) return;

            // Em idle, hover em inimigo revela o range dele (vermelho); sair restaura o meu.
            if (_mode == PlanMode.Idle)
                UpdateEnemyRangeHover();

            if (_mode == PlanMode.MovePicking)
            {
                var hovered = MoveTargetAnchor();
                bool valid = hovered.HasValue && _reachable.Contains(hovered.Value);
                if (valid) PlaceGhost(_cursorGhost, hovered.Value);
                else       HideCursorGhost();

                if (PointerInput.ClickThisFrame && valid)
                    CommitMove(hovered.Value);
            }
            else if (_mode == PlanMode.AttackUnitPicking)
            {
                UpdateEnemyRangeHover(); // range do inimigo sob o cursor em vermelho
                var hoveredUnit = HitUnitWithCollider();
                if (hoveredUnit != null && !hoveredUnit.IsDead && hoveredUnit.team != _controlled.team)
                {
                    if (_lastTargetedUnit != hoveredUnit)
                    {
                        if (_lastTargetedUnit != null) _lastTargetedUnit.SetTargeted(false);
                        hoveredUnit.SetTargeted(true);
                        _lastTargetedUnit = hoveredUnit;
                    }
                    ShowCursorShape(AttackShape.Center(hoveredUnit.plannedAnchor, hoveredUnit.stats.Footprint), false);
                    if (PointerInput.ClickThisFrame)
                    {
                        CommitAttackUnit(hoveredUnit);
                    }
                }
                else
                {
                    if (_lastTargetedUnit != null) _lastTargetedUnit.SetTargeted(false);
                    _lastTargetedUnit = null;
                    HideCursorGhost();
                    // Curva: mira livre do corpo a corpo numa célula ao alcance.
                    var freeCell = _attackable.Count > 0 ? HitCell() : null;
                    if (freeCell.HasValue && _attackable.Contains(freeCell.Value))
                    {
                        ShowCursorShape(freeCell.Value, true);
                        if (PointerInput.ClickThisFrame && !PointerOverUI()) CommitAttackTile(freeCell.Value);
                    }
                    else
                    ClearCursorShape();
                }
            }
            else if (_mode == PlanMode.AttackTilePicking)
            {
                // Mira livre (GDD-020 §3): a forma fica na CÉLULA sob o cursor; +25% dano, +15% acerto.
                var cell = HitCell();
                bool valid = cell.HasValue && _attackable.Contains(cell.Value);
                if (valid)
                {
                    HideCursorGhost();
                    ShowCursorShape(cell.Value, true);
                    if (PointerInput.ClickThisFrame && !PointerOverUI())
                        CommitAttackTile(cell.Value);
                }
                else { HideCursorGhost(); ClearCursorShape(); }
            }
            else if (_mode == PlanMode.SpellTilePicking && _pendingSpell != null && _pendingSpell.effect == SpellEffect.Barrier)
            {
                // Muralha (2026-11-30): o bloco 2×2 nasce na célula sob o mouse. A mira normal centraliza pelo corpo
                // de quem conjura, e com um corpo grande o bloco saía tiles acima/à esquerda do cursor.
                var cell = HitCell();
                bool ok = cell.HasValue && _grid.IsAnchorInBounds(cell.Value, SpellResolver.WallSize) &&
                          GridManager.FootprintGap(_controlled.plannedAnchor, _controlled.stats.Footprint, cell.Value, SpellResolver.WallSize)
                              <= SpellResolver.Reach(_controlled, _pendingSpell);
                if (ok)
                {
                    if (_wallStart.HasValue)
                    {
                        // Prévia da parede até o cursor (refeita só quando a célula muda).
                        if (_wallHoverEnd != cell.Value) { _wallHoverEnd = cell.Value; ShowWallMarks(WallLine(_wallStart.Value, cell.Value)); }
                    }
                    else ShowSpellCursorCells(cell.Value, null);
                    if (PointerInput.ClickThisFrame && !_hud.IsPointerOverUI()) AddWallPiece(cell.Value);
                }
                else
                {
                    HideCursorGhost(); ClearCursorShape();
                    if (PointerInput.ClickThisFrame && !_hud.IsPointerOverUI())
                        _hud.ShowPlanNote($"{_pendingSpell.displayName}: fora de alcance ({SpellResolver.Reach(_controlled, _pendingSpell)} células a partir de onde você vai estar). Esc termina.");
                }
            }
            else if (_mode == PlanMode.SpellTilePicking)
            {
                // Mira tolerante: apontar para QUALQUER parte de uma unidade ao alcance mira a unidade
                // (antes só valia o tile exato; clicar no corpo de um inimigo podia não fazer nada).
                var hovered = HitAnchor();
                var overUnit = HitUnitWithCollider();
                if (overUnit != null && !overUnit.IsDead && _pendingSpell != null &&
                    GridManager.FootprintGap(_controlled.plannedAnchor, _controlled.stats.Footprint, overUnit.anchor, overUnit.stats.Footprint)
                        <= SpellResolver.Reach(_controlled, _pendingSpell))
                    hovered = overUnit.anchor;
                // 2026-11-29: unidade fora do alcance também vale como alvo; a magia sai no ponto ao alcance
                // mais próximo dela (SpellResolver.AimCenter). Salto/Passo do vento continuam só ao alcance.
                bool movesSpell = _pendingSpell != null && (_pendingSpell.effect == SpellEffect.Leap || _pendingSpell.effect == SpellEffect.Teleport);
                // 2026-11-30: Salto/Passo do vento podem mirar onde há unidade (o raio batia no corpo dela e
                // o destino caía atrás, fora do alcance). Mira o centro dela; ao resolver pousa no livre mais perto.
                if (movesSpell && overUnit != null && overUnit != _controlled && !overUnit.IsDead)
                {
                    int fpM = _controlled.stats.Footprint, ofpM = overUnit.stats.Footprint;
                    var centered = new Vector2Int(overUnit.anchor.x + (ofpM - fpM) / 2, overUnit.anchor.y + (ofpM - fpM) / 2);
                    if (_attackable.Contains(centered)) hovered = centered;
                }
                if (!movesSpell && overUnit != null && !overUnit.IsDead && overUnit != _controlled) hovered = overUnit.anchor;
                bool valid = hovered.HasValue && (_attackable.Contains(hovered.Value) || (!movesSpell && overUnit != null && overUnit != _controlled && hovered.Value == overUnit.anchor));
                if (valid)
                {
                    bool moves = _pendingSpell.effect == SpellEffect.Leap || _pendingSpell.effect == SpellEffect.Teleport;
                    if (moves) PlaceGhost(_cursorGhost, hovered.Value);
                    else ShowSpellCursorCells(hovered.Value, overUnit);
                    if (PointerInput.ClickThisFrame && !_hud.IsPointerOverUI()) CommitSpellTile(hovered.Value, overUnit);
                }
                else
                {
                    HideCursorGhost(); ClearCursorShape();
                    // Clique fora do alcance não é silencioso: diz o porquê e mantém a mira aberta.
                    if (PointerInput.ClickThisFrame && !_hud.IsPointerOverUI() && _pendingSpell != null)
                        _hud.ShowPlanNote($"{_pendingSpell.displayName}: fora de alcance ({SpellResolver.Reach(_controlled, _pendingSpell)} células a partir de onde você vai estar). Esc cancela.");
                }
            }
            else if (_mode == PlanMode.QuickStepPicking)
            {
                var hovered = HitAnchor();
                bool valid = hovered.HasValue && _quickStepReachable.Contains(hovered.Value);
                if (valid)
                {
                    PlaceGhost(_cursorGhost, hovered.Value);
                    if (PointerInput.ClickThisFrame)
                        CommitQuickStep(hovered.Value);
                }
                else
                    HideCursorGhost();
            }
        }

        // ------------------------------------------------------------------ SYNC UI

        private void SyncButtonStates()
        {
            if (_controlled == null) return;
            _controlled.RecomputeTickBudget();
            _hud.RefreshActionBar();
            bool hasSequence = _controlled.actionSequence.Count > 0;
            _hud.SetMoveState(
                canAdd:    _controlled.CanFit(ActionType.Move),
                count:     _controlled.plannedMoveCount,
                isPicking: _mode == PlanMode.MovePicking);
            _hud.SetAttackUnitState(
                canAdd:    _controlled.CanFit(ActionType.Attack),
                count:     _controlled.plannedAttacks.Count,
                isPicking: _mode == PlanMode.AttackUnitPicking);
            _hud.SetAttackTileState(
                canAdd:    _controlled.CanFit(ActionType.Attack),
                count:     _controlled.plannedAttacks.Count,
                isPicking: _mode == PlanMode.AttackTilePicking);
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

        // ------------------------------------------------------------------ GHOSTS

        private void EnsureCursorGhost()
        {
            if (_cursorGhost != null) return;
            _cursorGhost = MakeGhostQuad("CursorGhost", Tuning.Get().cursorGhostColor);
        }

        private GameObject CreateGhostAt(Vector2Int anchor, Color color)
        {
            var g = MakeGhostQuad("PathGhost", color);
            PlaceGhost(g, anchor);
            return g;
        }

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

        private GameObject MakeGhostQuad(string name, Color color)
        {
            var g = new GameObject(name);
            var sr = g.AddComponent<SpriteRenderer>();
            sr.sprite = GhostSprite();
            sr.color = color;
            sr.sortingOrder = 5000;
            int fp = _controlled != null ? _controlled.stats.Footprint : AttributeStats.DefaultFootprint;
            g.transform.localScale = new Vector3(fp, fp * World3D.GroundStretch, 1f);
            // Fix (2026-07-20): marcador de chão, deitado no XZ (ver CreateCellGhost).
            g.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            g.SetActive(false);
            return g;
        }

        private void PlaceGhost(GameObject g, Vector2Int anchor)
        {
            int fp = _controlled != null ? _controlled.stats.Footprint : AttributeStats.DefaultFootprint;
            // Fix (2026-07-29): Attach guarda a âncora lógica e já posiciona, para
            // o waypoint acompanhar a reindexação da rotação de vista.
            GridAnchored.Attach(g, anchor, fp);
            // O marcador nasce antes de haver unidade controlada (footprint 3 por padrão): reescala para o
            // footprint real, senão um herói 1x1 ganha um marcador 3x3 que não casa com o cursor.
            g.transform.localScale = new Vector3(fp, fp * World3D.GroundStretch, 1f);
            g.SetActive(true);
        }

        private void HideCursorGhost()
        {
            if (_cursorGhost != null) _cursorGhost.SetActive(false);
        }

        private void ClearPathGhosts()
        {
            foreach (var g in _pathGhosts) if (g != null) Destroy(g);
            _pathGhosts.Clear();
            ClearGhostLabels();
        }

        // ------------------------------------------------------------------ SEQUÊNCIA (ordem visível)

        private static Color SeqLabelMove => Tuning.Get().seqLabelMoveColor;
        private static Color SeqLabelAtk  => Tuning.Get().seqLabelAttackColor;


        private void ClearGhostLabels()
        {
            foreach (var l in _ghostLabels) if (l != null) l.Dismiss();
            _ghostLabels.Clear();
        }

        /// <summary>Renumera os rótulos sobre os ghosts e atualiza a faixa de ordem na HUD.</summary>
        // ------------------------------------------------------------------ PROJEÇÃO (GDD-020 §5)
        private readonly List<GameObject> _modelGhosts = new List<GameObject>();
        private readonly List<GameObject> _planShapeGhosts = new List<GameObject>();
        private readonly List<GameObject> _cursorShapeGhosts = new List<GameObject>();
        private readonly List<BattleLabel> _cursorShapeLabels = new List<BattleLabel>();
        private string _cursorShapeKey;

        /// <summary>Fantasma 3D translúcido em cada parada do caminho; o do destino mais forte.</summary>
        private BattleLabel _planResourceLabel;

        private void ClearPlanResourceLabel()
        {
            if (_planResourceLabel != null) _planResourceLabel.Dismiss();
            _planResourceLabel = null;
        }

        /// <summary>Rótulo com Mana e Stamina no fim do plano, sobre o fantasma final (ou a unidade). 2026-11-14.</summary>
        private void ShowPlanResourceLabel(Vector3 world)
        {
            ClearPlanResourceLabel();
            if (_controlled == null || _controlled.actionSequence.Count == 0 || _cam == null) return;
            var s = _controlled.stats;
            string txt = $"fim do plano · Mana {_controlled.ProjectedManaEnd}/{_controlled.PlanMaxMana} · Stamina {_controlled.ProjectedStaminaEnd}/{_controlled.PlanMaxStamina}";
            _planResourceLabel = BattleLabel.CreateTag(_cam, world, txt, new Color(0.965f, 0.906f, 0.761f), new Color32(0xF2, 0xB5, 0x44, 255));
        }

        private void RefreshModelGhosts()
        {
            foreach (var g in _modelGhosts) if (g != null) Destroy(g);
            _modelGhosts.Clear();
            ClearPlanResourceLabel();
            if (_controlled == null || _controlled.Model3D == null || _grid == null) return;
            string model = _controlled.Model3D.ModelName;
            float scale = _controlled.Model3D.ModelScale;
            int fp = _controlled.stats.Footprint;
            var stops = _controlled.PlannedStops();   // andadas e Salto/Passo do vento
            var T = Tuning.Get();
            var prev = _controlled.PlanStartAnchor;
            for (int i = 0; i < stops.Count; i++)
            {
                var cur = stops[i];
                var root = new GameObject("ModelGhost").transform;
                var pos = _grid.AnchorToWorldCenter(cur, fp);
                var dir = pos - _grid.AnchorToWorldCenter(prev, fp); dir.y = 0f;
                float yaw = dir.sqrMagnitude > 1e-4f ? Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg : 135f;
                root.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
                root.localScale = Vector3.one * scale;
                bool last = i == stops.Count - 1;
                World3D.SpawnGhost(model, root, T.playerTeamColor, last ? T.ghostAlphaFinal : T.ghostAlphaStop);
                _modelGhosts.Add(root.gameObject);
                prev = cur;
            }
            var labelAt = stops.Count > 0 ? _grid.AnchorToWorldCenter(stops[stops.Count - 1], fp) + Vector3.up * 2.6f
                                          : _controlled.HeadWorld + Vector3.up * 1.6f;
            ShowPlanResourceLabel(labelAt);
        }

        /// <summary>Tiles que cada ataque já planejado vai pegar, da posição planejada naquele ponto da fila.</summary>
        private void RefreshPlannedShapes()
        {
            foreach (var g in _planShapeGhosts) if (g != null) Destroy(g);
            _planShapeGhosts.Clear();
            if (_controlled == null) return;
            var at = _controlled.PlanStartAnchor;
            var col = Tuning.Get().shapePreviewColor; col.a *= 0.7f;
            var w = WeaponCatalog.Get(_controlled.weaponId);
            int fp = _controlled.stats.Footprint;
            foreach (var a in _controlled.actionSequence)
            {
                if (a.Type == ActionType.Move && a.Index < _controlled.plannedPath.Count) { at = _controlled.plannedPath[a.Index]; continue; }
                if (a.Type == ActionType.Spell && a.Index < _controlled.plannedSpells.Count)
                {
                    var sp = _controlled.plannedSpells[a.Index];
                    var dst = Unit.SpellMoveDest(sp);
                    if (dst.HasValue) { at = dst.Value; continue; }
                    var def = sp.Def;
                    // Magia com alvo travado ou de área: as células que a resolução vai usar (2026-11-14).
                    if (def != null && def.range >= 0 && (sp.TargetUnit != null || def.area > 0 || def.effect == SpellEffect.Barrier))
                    {
                        var sc = ElementInfo.Color(def.PrimaryElement); sc.a = 0.55f;
                        Vector2Int? tAnchor = sp.TargetUnit != null ? sp.TargetUnit.plannedAnchor : (Vector2Int?)null;
                        foreach (var c in SpellResolver.PreviewCells(_controlled, sp, tAnchor))
                            if (_grid.IsAnchorInBounds(c, 1)) _planShapeGhosts.Add(CreateCellGhost(c, sc));
                    }
                    continue;
                }
                if (a.Type != ActionType.Attack || a.Index >= _controlled.plannedAttacks.Count) continue;
                var atk = _controlled.plannedAttacks[a.Index];
                Vector2Int aim;
                if (atk.Mode == AttackMode.Tile) aim = atk.TargetTile;
                else if (atk.TargetUnit != null && !atk.TargetUnit.IsDead) aim = AttackResolver.ClampAim(_controlled, at, AttackShape.Center(atk.TargetUnit.plannedAnchor, atk.TargetUnit.stats.Footprint));   // fora do alcance: o golpe cai no alcance máximo
                else continue;
                foreach (var c in AttackShape.Cells(w, AttackShape.Center(at, fp), aim, atk.Vertical))
                    if (_grid.IsAnchorInBounds(c, 1)) _planShapeGhosts.Add(CreateCellGhost(c, col));
            }
        }

        /// <summary>Prévia sob o cursor: a forma do golpe e quanto cada inimigo dentro dela vai tomar.</summary>
        private void ShowCursorShape(Vector2Int aim, bool freeAim)
        {
            string key = $"{aim.x},{aim.y},{freeAim},{_controlled.plannedAnchor.x},{_controlled.plannedAnchor.y},{_controlled.swingVertical}";
            if (key == _cursorShapeKey) return;
            ClearCursorShape();
            _cursorShapeKey = key;
            var from = _controlled.plannedAnchor;
            var w = WeaponCatalog.Get(_controlled.weaponId);
            var col = Tuning.Get().shapePreviewColor;
            foreach (var c in AttackShape.Cells(w, AttackShape.Center(from, _controlled.stats.Footprint), aim, _controlled.swingVertical))
                if (_grid.IsAnchorInBounds(c, 1)) _cursorShapeGhosts.Add(CreateCellGhost(c, col));
            foreach (var (u, tiles, dmg) in AttackResolver.Preview(_controlled, from, aim, freeAim, _allUnits))
            {
                string txt = $"−{dmg} · {tiles} tile{(tiles == 1 ? "" : "s")}{(freeAim ? " · livre" : "")}";
                var lbl = BattleLabel.CreateTag(_cam, u.HeadWorld + Vector3.up * 1.1f, txt, Color.white,
                                                     freeAim ? new Color32(0x1d, 0x4d, 0x8a, 235) : new Color32(0x8a, 0x2a, 0x1d, 235));
                _cursorShapeLabels.Add(lbl);
            }
        }

        /// <summary>Mira de magia: pinta as células que ela vai pegar (alvo travado = o corpo do alvo; área = o quadrado).</summary>
        private void ShowSpellCursorCells(Vector2Int tile, Unit locked)
        {
            if (_pendingSpell == null) return;
            var sp = new PlannedSpell { SpellId = _pendingSpell.id, Boosts = _pendingSpell.boosts, TargetTile = tile, TargetUnit = locked };
            string key = $"spell:{_pendingSpell.id}:{_pendingSpell.boosts}:{tile.x},{tile.y}:{(locked != null ? locked.unitName : "")}";
            if (key == _cursorShapeKey) return;
            ClearCursorShape();
            HideCursorGhost();
            _cursorShapeKey = key;
            var col = ElementInfo.Color(_pendingSpell.PrimaryElement); col.a = 0.75f;
            // Muralha: a prévia é o bloco 2×2 que vai subir, no mesmo lugar do clique (antes usava o corpo do conjurador).
            foreach (var c in SpellResolver.PreviewCells(_controlled, sp))
                if (_grid.IsAnchorInBounds(c, 1)) _cursorShapeGhosts.Add(CreateCellGhost(c, col));
        }

        private void ClearCursorShape()
        {
            _cursorShapeKey = null;
            foreach (var g in _cursorShapeGhosts) if (g != null) Destroy(g);
            _cursorShapeGhosts.Clear();
            foreach (var l in _cursorShapeLabels) if (l != null) l.Dismiss();
            _cursorShapeLabels.Clear();
        }

        private void ClearProjection()
        {
            ClearPlanResourceLabel();
            foreach (var g in _modelGhosts) if (g != null) Destroy(g);
            _modelGhosts.Clear();
            foreach (var g in _planShapeGhosts) if (g != null) Destroy(g);
            _planShapeGhosts.Clear();
            ClearCursorShape();
        }

        private void RefreshSequenceVisuals()
        {
            RefreshModelGhosts();
            RefreshPlannedShapes();
            // Sincroniza um rótulo numerado por ghost (ordem = ordem de criação = sequência)
            while (_ghostLabels.Count > _pathGhosts.Count)
            {
                var last = _ghostLabels[_ghostLabels.Count - 1];
                if (last != null) last.Dismiss();
                _ghostLabels.RemoveAt(_ghostLabels.Count - 1);
            }

            var seq = _controlled != null ? _controlled.actionSequence : null;

            // Empilhamento: rastreia quantos labels já foram colocados em cada posição base
            var usedSlots = new System.Collections.Generic.Dictionary<Vector2Int, int>();
            var _tuning = RuntimeTuning.Active;
            float seqStackSpacing = _tuning != null ? _tuning.seqStackSpacing : 1.2f;

            for (int i = 0; i < _pathGhosts.Count; i++)
            {
                bool isAtk = seq != null && i < seq.Count && seq[i].Type == ActionType.Attack;
                Vector3 ghostPos = _pathGhosts[i].transform.position;
                string num = (i + 1).ToString();
                Color col = isAtk ? SeqLabelAtk : SeqLabelMove;

                // Quantiza a posição do ghost pra agrupar tiles próximos
                var key = new Vector2Int(Mathf.RoundToInt(ghostPos.x * 10), Mathf.RoundToInt(ghostPos.z * 10));
                if (!usedSlots.TryGetValue(key, out int slot))
                    slot = 0;
                usedSlots[key] = slot + 1;
                Vector3 pos = ghostPos + Vector3.up * (Tuning.Get().seqLabelBaseHeight + slot * seqStackSpacing);

                if (i < _ghostLabels.Count)
                {
                    _ghostLabels[i].SetText(num);
                    // cor semântica fica na borda, definida na criação
                    _ghostLabels[i].transform.position = pos;
                }
                else
                {
                    var c32 = new Color32(
                        (byte)(col.r * 255), (byte)(col.g * 255), (byte)(col.b * 255), 255);
                    var lbl = BattleLabel.CreateSequence(_cam, pos, num, Color.white, c32);
                    _ghostLabels.Add(lbl);
                }
            }

            // Faixa na HUD reflete a sequência real de ações
            if (_hud != null)
            {
                if (seq == null || seq.Count == 0) _hud.HideActionSequence();
                else
                {
                    _hud.SetActionSequence(seq.ConvertAll(a => a.Type), seq);
                }
            }
            // 2026-12-06: rascunho do plano para quem tem Visão arcana (só MP; hash + limite no DraftStream).
            if (_active && _controlled != null) DraftStream.NotifyLocalPlanChanged(_controlled);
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
            var cell = HitCell();
            if (!cell.HasValue) return null;
            // O cursor fica no CENTRO do footprint: 3x3 → âncora = célula-1; 1x1 → a própria célula
            // (antes fixo em -1: com unidade de 1 tile o marcador saía um tile para cima/esquerda do mouse).
            int fp = _controlled != null ? _controlled.stats.Footprint : AttributeStats.DefaultFootprint;
            int off = (fp - 1) / 2;
            return new Vector2Int(cell.Value.x - off, cell.Value.y - off);
        }

        /// <summary>
        /// Destino do Andar sob o cursor. GDD-029: dá para terminar em cima de outra unidade, mas o raio do
        /// mouse atravessa o corpo dela e cai no chão atrás (fora do alcance). Apontar para o corpo de uma
        /// unidade mira o centro dela: o footprint de quem anda fica centralizado sobre o da outra.
        /// </summary>
        private Vector2Int? MoveTargetAnchor()
        {
            var over = HitUnitWithCollider();
            if (over != null && over != _controlled && !over.IsDead && Tuning.Get().unitsOverlapInAction)
            {
                int fp = _controlled.stats.Footprint, ofp = over.stats.Footprint;
                var centered = new Vector2Int(over.anchor.x + (ofp - fp) / 2, over.anchor.y + (ofp - fp) / 2);
                if (_reachable.Contains(centered)) return centered;
            }
            return HitAnchor();
        }

        private List<Unit> BlockerUnits(Unit self)
        {
            var list = new List<Unit>();
            foreach (var u in _allUnits)
                if (u != self && !u.IsDead) list.Add(u);
            return list;
        }

        // Retorna inimigo cujo anchor == a, ou null.
        private Unit EnemyAtAnchor(Vector2Int anchor)
        {
            foreach (var u in _allUnits)
                if (!u.IsDead && u.team != _controlled.team && u.anchor == anchor) return u;
            return null;
        }

        // Retorna inimigo em qualquer posição do mapa cujo footprint cobre a célula clicada, ou null.
        private Unit EnemyAtCellAnywhere(Vector2Int cell)
        {
            foreach (var u in _targetableEnemies)
            {
                if (u.IsDead) continue;
                int fp = u.stats.Footprint;
                if (GridManager.InFootprint(u.anchor, fp, cell))
                    return u;
            }
            return null;
        }

        private void SetCursorGhostColor(Color c)
        {
            if (_cursorGhost == null) return;
            var sr = _cursorGhost.GetComponent<SpriteRenderer>();
            if (sr != null) sr.color = c;
        }
    }
}
