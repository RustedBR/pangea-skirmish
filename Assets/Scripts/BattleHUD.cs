// BattleHUD.cs — HUD reformulada (2026-11-10, mockup v4.1 aprovado).
// UI Toolkit (PangeaScreen). Mantém 100% da API pública original (LogAction,
// SetPhase, Bind*, SetActionSequence, ShowPrompt, etc.) para não quebrar os
// ~40 callers (RoundManager, PlanningController, PlacementSync...).
// Layout novo: topbar + banda de intenção (topo), câmera/compasso (direita),
// mini-log + inspeção sob demanda, barra de ticks (centro inf), painel de
// INTENÇÕES (direita), reação como modal central. O menu cascata manual foi
// substituído pelas intenções (GDD-016); os bind de ações manuais ficam como
// no-ops de compatibilidade.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;
using PangeaSkirmish.UI;

namespace PangeaSkirmish
{
    public struct LogEntry
    {
        public string displayText;
        public string tooltipText;
        public Team   team;
        public Unit   unit; // unidade associada (câmera + inspect ao clicar)
    }

    /// <summary>
    /// UI do combate — tema FFT (janelas azuis com moldura clara).
    /// </summary>
    public partial class BattleHUD : PangeaScreen
    {
        protected override string UxmlResource => "UI/Screens/BattleHUD";

        // ── Referências UI Toolkit ──────────
        private Label  _phaseText, _timerText, _cameraModeText;
        private VisualElement _compassRose;
        private Label[] _compassLabels;
        private VisualElement _logContent, _tooltipGo;
        private Label  _tooltipTxt;
        private VisualElement _inspectPanel, _portraitImg, _hpFill;
        private CharacterPreview3D _unitPreview;          // retrato 3D da inspeção (câmera própria, igual à criação)
        private string _previewKey;                        // última combinação corpo+arma+time já renderizada
        private Label  _unitNameText, _unitHPText, _unitStatsText;
        private VisualElement _miniLog;
        private VisualElement _ticksBar, _ticksTrack, _ticksQueue;
        private Label  _ticksLabel;
        /// <summary>Fonte inline legível: no celular sobe +4 (piso 14), no PC mantém.</summary>
        private static int Fs(int px) => MobileHUD.Active ? Mathf.Max(px + 4, 14) : px;
        /// <summary>Texto da fila de ações: maior no PC (a doca está reduzida); no celular segue como era.</summary>
        private static int Fb(int px) => MobileHUD.Active ? Fs(px) : (px * 4 + 2) / 3;
        private VisualElement _reactionMenu, _reactionButtons;
        private Label _reactionTimer, _reactionText;
        private VisualElement _promptPanel, _endPanel, _endWin;
        private Label  _promptText, _bonusTimerText, _endText;
        private Button _confirmButton, _undoButton, _clearButton,
                       _simButton, _naoButton, _endMenuButton, _undoConfirmButton;
        private VisualElement _mpWaitingOverlay;
        private Label  _mpWaitingText;

        // ── Tooltip de botões (hover) ──
        private IVisualElementScheduledItem _pendingTip;

        // ── Dados do log (mini-log) ──
        private readonly List<LogEntry> _logEntries = new List<LogEntry>();
        private sealed class LogLine
        {
            public VisualElement ve;
            public Unit  unit;
        }
        private readonly List<LogLine> _logLines = new List<LogLine>();
        public Action<Unit> OnLogLineClicked;
        public Action<int> OnSeqChipToggled;

        private int _hoveredLineIdx = -1;
        private Unit _inspectedUnit;
        private Unit _lastUnit; // unidade do planejamento atual (custos da barra de ticks)

        // ── Chips da fila (barra de ticks) ──
        private readonly List<VisualElement> _seqChips = new List<VisualElement>();
        private int _selectedSeqIndex = -1;

        // ── Cores (do GameTuning) ──
        private static Color CorPlayer     => Tuning.Get().logPlayerColor;
        private static Color CorEnemy      => Tuning.Get().logEnemyColor;
        private static Color CorSystem     => Tuning.Get().logSystemColor;
        private static Color CorHover      => Tuning.Get().logHoverColor;
        private static Color CorChipMove   => Tuning.Get().seqChipMoveColor;
        private static Color CorChipAtk    => Tuning.Get().seqChipAttackColor;
        private static Color CorChipMoveBn => Tuning.Get().seqChipMoveBonusColor;
        private static Color CorChipAtkBn  => Tuning.Get().seqChipAttackBonusColor;

        // ============================================================
        // API pública — mantida idêntica à versão anterior
        // ============================================================
        [Obsolete("Migrado para UI Toolkit: o PangeaScreen carrega o UXML automaticamente.")]
        public void Build(Canvas canvas) { }

        private Unit _spellMenuUnit;

        /// <summary>Unidade cujo catálogo de magias a tela de magias mostra.</summary>
        public void SetSpellMenuUnit(Unit u)
        {
            _spellMenuUnit = u;
        }

        /// <summary>Sprite de cada elemento na gaveta de magia.</summary>
        private static readonly (SpellElement el, string icon)[] SpellGroups =
        {
            (SpellElement.Fire, "burn"), (SpellElement.Water, "soaked"), (SpellElement.Earth, "stone"),
            (SpellElement.Air, "wind"), (SpellElement.Magic, "eye"), (SpellElement.Physical, "fury"),
        };
        private static string SpellIcon(SpellElement e)
        {
            foreach (var g in SpellGroups) if (g.el == e) return g.icon;
            return "cast";
        }

        /// <summary>Jogador pôs a magia na fila pela gaveta: id + incrementos (flags de SpellBoost).</summary>
        public Action<string, int> OnSpellCast;

        /// <summary>Dano/cura da magia para a linha "Dano" (já com os incrementos).</summary>
        private static string SpellDamageText(Unit u, SpellDef s)
        {
            int amt = (s.baseAmount > 0f || s.potFactor > 0f) ? SpellResolver.Amount(u, s) : 0;
            switch (s.effect)
            {
                case SpellEffect.Heal: return amt > 0 ? $"Cura {amt}" : "—";
                case SpellEffect.Barrier: return $"empurra e explode: {SpellResolver.WallCrush(u)}";
                case SpellEffect.DrainMana: return amt > 0 ? $"Drena {amt} Mana" : "Drena Mana";
                case SpellEffect.ZoneLava: return s.tickDamage > 0 ? $"{s.tickDamage} por ação" : (amt > 0 ? $"{amt} por ação" : "—");
                case SpellEffect.PrepFury: return $"+(STR+VIT) × Potência no próximo golpe";
                case SpellEffect.PrepStoneSkin: return $"barreira {Mathf.RoundToInt((u.stats.STR + u.stats.VIT) * s.multiplier)} física";
                case SpellEffect.PrepMagicShield: return $"barreira {Mathf.RoundToInt((u.stats.VIT + u.stats.WIS) * s.multiplier)} mágica";
                default: return amt > 0 ? (s.tickDamage > 0 ? $"{amt} + {s.tickDamage}/ação" : $"{amt}") : "—";
            }
        }

        /// <summary>Duração escrita com a unidade: rodadas, 1 ataque ou instantânea.</summary>
        private static string SpellDurationText(SpellDef s)
        {
            if (s.effect == SpellEffect.PrepFury || s.effect == SpellEffect.PrepCurve)
                { int n = 1 + s.BoostLevel(SpellBoost.Echo); return n == 1 ? "1 ataque" : $"{n} ataques"; }
            if (s.effect == SpellEffect.PrepStoneSkin || s.effect == SpellEffect.PrepMagicShield || s.effect == SpellEffect.PrepFlow)
            { int r = SpellResolver.PrepRounds(s); return $"{r} round{(r == 1 ? "" : "s")}"; }   // 2 rounds + incremento Duração
            if (s.durationRounds > 0) return SpellResolver.DurationText(s);
            return "Instantânea";
        }

        // Palavras do efeito que viram etiqueta com o sprite do jogo (2026-11-29).
        private static readonly (string word, string sym, string hex)[] EffectTags =
        {
            ("Queimando", "🔥", "#e8743b"), ("Encharcado", TextIcons.TagSoaked, "#4aa3e8"),
            ("Fogo", "🔥", "#e8743b"), ("Água", TextIcons.TagSoaked, "#4aa3e8"), ("Terra", TextIcons.TagStone, "#c9a36a"),
            ("Ar", "💨", "#9fd3c7"), ("Mana", "✦", "#6fb6ff"), ("vida", TextIcons.TagHp, "#e06a6a"),
        };
        private static string TagEffect(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            foreach (var (w, sym, hex) in EffectTags)
                text = System.Text.RegularExpressions.Regex.Replace(text, $@"(?<![\wÀ-ÿ<#]){w}(?![\wÀ-ÿ])", $"<color={hex}><b>{sym}{w}</b></color>");
            return TextIcons.Apply(text);   // 2026-12-02: emoji → <sprite> antes de chegar ao TMP
        }

        protected override void Bind()
        {
            // Celular (2026-11-14): classe para layout de toque (intenções à esquerda, botões maiores).
            if (Phone) Root?.AddToClassList("bh-mobile");
            // Tela mais quadrada que 16:9 (tablet 4:3, janela estreita): painéis laterais ficam mais largos, senão a
            // grade de ações e o ROUND encolhem a ponto de os rótulos não caberem (2026-11-15).
            Root?.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var lay = Root.layout;
                if (lay.height > 1f) Root.EnableInClassList("bh-narrow", lay.width / lay.height < 1.7f);
            });
            var r = Root;
            ApplyHudScale(r);   // antes do HudLayout.Register, que guarda o tamanho de partida
            _phaseText        = r.Q<Label>("phase-text");
            _timerText        = r.Q<Label>("timer-text");
            _cameraModeText   = r.Q<Label>("camera-mode-text");
            _compassRose      = r.Q<VisualElement>("compass-rose");
            KeepAspect(r.Q<VisualElement>("compass"), 1.25f);         // rosa quadrada + linha do modo da câmera
            KeepAspect(r.Q<VisualElement>("compass-rose"), 1f);
            _compassLabels    = new[] { r.Q<Label>("compass-n"), r.Q<Label>("compass-e"),
                                        r.Q<Label>("compass-s"), r.Q<Label>("compass-w") };
            // Toque/clique na bússola gira a vista (GDD-022): metade esquerda = anti-horário, direita = horário.
            var compass = r.Q<VisualElement>("compass");
            if (compass != null)
            {
                compass.pickingMode = PickingMode.Position;
                compass.RegisterCallback<ClickEvent>(e =>
                {
                    if (e.altKey) return;   // Alt+arrastar/duplo clique é do HudLayout: não gira a vista
                    var cam = FindAnyObjectByType<CameraController>();
                    if (cam != null) cam.CycleView(e.localPosition.x > compass.layout.width * 0.5f);
                });
            }

            // Minilog + inspeção (substituem log fixo e painel de status)
            _miniLog          = r.Q<VisualElement>("mini-log");
            _logContent       = r.Q<VisualElement>("mini-log-content");
            _inspectPanel     = r.Q<VisualElement>("inspect-panel");
            _portraitImg      = r.Q<VisualElement>("portrait-img");
            _hpFill           = r.Q<VisualElement>("hp-fill");
            _unitNameText     = r.Q<Label>("unit-name");
            _unitHPText       = r.Q<Label>("hp-text");
            _unitStatsText    = r.Q<Label>("stats-text");

            // Barra de ticks (substitui o seq-bar de chips fixos)
            _ticksBar         = r.Q<VisualElement>("ticks-bar");
            _ticksTrack       = r.Q<VisualElement>("ticks-track");
            _ticksQueue       = r.Q<VisualElement>("ticks-queue");
            _ticksLabel       = r.Q<Label>("ticks-label");
            BindDock(r);

            HookUiPointerDown();
            // Layout personalizável (Alt+arrastar move, puxador ◢ redimensiona): painéis fixos da HUD.
            // 2026-12-04 (Marcus: "a barra EXPANDIR para cima"): a barra de ticks NÃO é arrastável. Uma posição salva
            // (Alt+arrastar) a prendia pelo topo, e aí ela crescia para baixo e saía da tela. Apaga a posição salva
            // antiga e deixa a barra ancorada no canto inferior, crescendo para cima.
            HudLayout.ResetAllSaved("battle.ticks");
            HudLayout.Register(_reactionMenu, "battle.choice");
            HudLayout.Register(r.Q<VisualElement>("unit-card"), "battle.unitcard");
            HudLayout.Register(_inspectPanel, "battle.inspect");   // ficha: segue a unidade até o jogador movê-la
            // Topo (fase + tempo) e bússola também se movem com Alt (2026-11-30): antes não estavam registrados.
            HudLayout.Register(r.Q<VisualElement>("topbar"), "battle.topbar");
            HudLayout.Register(r.Q<VisualElement>("compass"), "battle.compass");
            _confirmButton    = r.Q<Button>("btn-confirm");
            _undoButton       = r.Q<Button>("btn-undo");
            _clearButton      = r.Q<Button>("btn-clear");
            _simButton        = r.Q<Button>("btn-sim");
            _naoButton        = r.Q<Button>("btn-nao");
            _endMenuButton    = r.Q<Button>("btn-end-menu");

            _tooltipGo        = r.Q<VisualElement>("log-tooltip");
            _tooltipTxt       = r.Q<Label>("tooltip-txt");
            _reactionMenu     = r.Q<VisualElement>("reaction-menu");
            _reactionButtons  = r.Q<VisualElement>("reaction-buttons");
            _reactionTimer    = r.Q<Label>("reaction-timer");
            _reactionText     = r.Q<Label>("reaction-text");
            _promptPanel      = r.Q<VisualElement>("prompt-panel");
            _endPanel         = r.Q<VisualElement>("end-panel");
            _endWin           = r.Q<VisualElement>("end-win");
            _promptText       = r.Q<Label>("prompt-text");
            _bonusTimerText   = r.Q<Label>("bonus-timer");
            _endText          = r.Q<Label>("end-text");
            _mpWaitingOverlay = r.Q<VisualElement>("mp-waiting");
            _mpWaitingText    = r.Q<Label>("mp-waiting-text");
            _undoConfirmButton = r.Q<Button>("btn-undo-confirm");

            // ── Tooltips de botões ──
            AttachMainButtonTooltips();

            _endMenuButton.RegisterCallback<ClickEvent>(_ => { if (_endMenuAction != null) _endMenuAction(); else SceneManager.LoadScene("MainMenu"); });

            // Ordem de desenho (UI Toolkit não tem z-index): a bolha de inspeção vai para o fundo,
            // embaixo de todos os painéis de ação; menus modais sobem ao abrir (BringToFront).
            _inspectPanel?.SendToBack();

            // Placas de vida na tela, presas acima de cada unidade (substituem as barras no mundo).
            TextIcons.Attach();   // símbolos viram sprites em todos os textos
            if (GetComponent<UnitPlates>() == null) gameObject.AddComponent<UnitPlates>().Init(r.Q<VisualElement>("root") ?? r);

            var topbar = r.Q<VisualElement>("topbar");
            if (topbar != null) topbar.style.display = DisplayStyle.None;   // aparece no primeiro SetPhase

            // Estado inicial
            if (_ticksBar != null) _ticksBar.style.display = DisplayStyle.None;
            if (_promptPanel != null) _promptPanel.style.display = DisplayStyle.None;
            if (_endPanel != null) _endPanel.style.display = DisplayStyle.None;
            if (_tooltipGo != null) _tooltipGo.style.display = DisplayStyle.None;
            if (_mpWaitingOverlay != null) _mpWaitingOverlay.style.display = DisplayStyle.None;
            HideUnitInfo();
            if (_reactionMenu != null) _reactionMenu.style.display = DisplayStyle.None;

            BuildLeaveButton(r);

            // Tooltip no indicador de câmera
            r.Q<VisualElement>("camera-mode").RegisterCallback<PointerEnterEvent>(_ => ShowCameraTooltip());
            r.Q<VisualElement>("camera-mode").RegisterCallback<PointerLeaveEvent>(_ => HideCameraTooltip());
        }

        // ── HIT-TEST REAL DE UI TOOLKIT (fix do bug de confirmação) ──
        /// <summary>True quando o cursor está sobre QUALQUER elemento do painel do HUD.
        /// O antigo EventSystem.IsPointerOverGameObject(U GUI) não enxerga UI Toolkit —
        /// por isso os cliques nos botões (Confirmar etc.) vazavam pro grid.</summary>
        private int _uiDownFrame = -10;
        private bool _uiDownHooked;
        private void HookUiPointerDown()
        {
            if (_uiDownHooked || Root == null) return;
            _uiDownHooked = true;
            Root.RegisterCallback<PointerDownEvent>(e =>
            {
                var t = e.target as VisualElement;
                if (t != null && t != Root && t.name != "root" && !t.ClassListContains("bh-root")) _uiDownFrame = Time.frameCount;
            }, TrickleDown.TrickleDown);
        }

        /// <summary>Onde as marcas do campo (PlanFieldMarks) se penduram: o mesmo pai das placas das unidades.</summary>
        public VisualElement FieldMarksHost => Root?.Q<VisualElement>("root") ?? Root;

        public bool IsPointerOverUI()
        {
            if (GameLog.PointerOver || MobileHUD.PointerOver) return true;          // painel/botão de LOG (IMGUI) por cima do jogo
            if (Root == null || Root.panel == null) return false;
            HookUiPointerDown();
            if (!PointerInput.Available) return false;
            Vector2 local = UIHelper.ScreenToPanel(Root.panel, PointerInput.Position);
            // O menu de bloco fica ACIMA da barra, fora da área dela: o Pick não o enxerga.
            if (_incPopup != null && _incPopup.worldBound.Contains(local)) return true;
            // O mesmo toque que a HUD consumiu não pode vazar para o mapa (o menu some ao clicar).
            if (Mathf.Abs(Time.frameCount - _uiDownFrame) <= 1) return true;
            return IsHudAt(local);
        }

        /// <summary>O ponto da tela cai na HUD? Não lê o PointerInput (o toque consulta isto enquanto é lido).</summary>
        public bool IsScreenPointOverHud(Vector2 screen) =>
            Root != null && Root.panel != null && IsHudAt(UIHelper.ScreenToPanel(Root.panel, screen));

        private bool IsHudAt(Vector2 local)
        {
            var picked = Root.panel.Pick(local);
            // O UXML tem um "root" de tela inteira dentro do contêiner do documento: ele não é
            // UI clicável. Sem esta exceção o cursor estaria SEMPRE "sobre a HUD" e todo
            // clique no mapa seria engolido.
            return picked != null && picked != Root && picked.name != "root" && !picked.ClassListContains("bh-root");
        }

        // ── INDICADOR DE MODO CÂMERA ──
        public void SetCameraMode(CameraMode mode)
        {
            if (_cameraModeText == null) return;
            bool isAuto = mode == CameraMode.Auto;
            _cameraModeText.text = isAuto ? "Auto" : "Manual";
            var T = Tuning.Get();
            _cameraModeText.style.color = isAuto ? T.cameraAutoColor : T.cameraManualColor;
        }
        private void ShowCameraTooltip()
        {
            if (_tooltipGo == null || _tooltipTxt == null) return;
            _tooltipGo.BringToFront();
            _tooltipGo.style.display = DisplayStyle.Flex;
            _tooltipTxt.text = "Câmera automática segue as ações.\n" +
                               $"Arrastar/zoom ativa modo Manual ({Tuning.Get().camManualTimeout:0.#}s).";
        }
        private void HideCameraTooltip() { if (_tooltipGo != null) _tooltipGo.style.display = DisplayStyle.None; }

        // ── COMPASSO ──

        protected override void OnEnable()
        {
            base.OnEnable();
            GridManager.OnViewOrientationChanged += SetCompassOrientation;
            if (GridManager.Instance != null)
                SetCompassOrientation(GridManager.Instance.ViewOrientation);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            GridManager.OnViewOrientationChanged -= SetCompassOrientation;
        }

        /// <summary>Aponta o compasso para o norte do mapa na orientação de vista dada.</summary>
        public void SetCompassOrientation(int degrees)
        {
            if (_compassRose == null) return;
            _compassRose.style.rotate = new StyleRotate(new Rotate(-degrees));
            if (_compassLabels == null) return;
            var upright = new StyleRotate(new Rotate(degrees));
            foreach (var lbl in _compassLabels)
                if (lbl != null) lbl.style.rotate = upright;
        }

        // ── INSPEÇÃO DA UNIDADE (bolha sob demanda — somou o painel fixo) ──

        // Fade dinâmico (HudAutoFade): com a câmera mexendo, só o que NÃO está em uso fica translúcido.
        private readonly HudAutoFade _autoFade = new HudAutoFade();
        private bool _autoFadeReady;
        private float _inspectShownAt = -99f;

        /// <summary>Restaura os menus escondidos por movimento de câmera (fade in). Chamado
        /// quando o jogador clica numa unidade (inspeção) ou numa ação (barra de planejamento).</summary>
        private void ReopenAfterCamera()
        {
            _autoFade.NotifyInteraction();   // o jogador voltou a jogar (clicou unidade/ação): tudo volta já
        }



        /// <summary>Tocou/passou o mouse num chip de atributo da ficha ("STR".."WIS"). Lido pelo tutorial (8.2).</summary>
        public static event System.Action<string> InspectChipTouched;

        /// <summary>A ficha da unidade está expandida (mostra os 6 atributos)? Lido pelo tutorial.</summary>
        public bool InspectExpanded => _inspectExpanded;

        /// <summary>Recolhe/expande a ficha (o tutorial recolhe ao começar a lição da ficha).</summary>
        public void SetInspectExpanded(bool expanded)
        {
            if (_inspectExpanded == expanded) return;
            _inspectExpanded = expanded;
            RefreshUnitInfo();
        }

        /// <summary>Última unidade aberta na ficha (gates do tutorial, anexo §4.2).</summary>
        public Unit InspectedUnit => _inspectedUnit;

        public void ShowUnitInfo(Unit u)
        {
            ReopenAfterCamera();   // clique numa unidade reaparece os menus
            _inspectShownAt = Time.unscaledTime;   // ficha recém-aberta conta como "em uso" por alguns segundos
            _inspectedUnit = u;
            if (u == null) { HideUnitInfo(); return; }
            if (_unitPreview != null) _unitPreview.Visible = true;
            ApplyUnitInfo(u);
            if (_inspectPanel != null) _inspectPanel.style.display = DisplayStyle.Flex;
            if (_miniLog != null) _miniLog.style.display = DisplayStyle.Flex;
            ApplyEscLevel();
        }
        private VisualElement _inspectToggleIcon;
        private Label _inspectToggleText;

        /// <summary>
        /// Inspeção ao lado da unidade inspecionada (2026-11-13): de preferência à esquerda dela,
        /// sem cobrir unidades. Testa algumas posições e fica com a que esconde menos unidades;
        /// o fallback é colada na borda esquerda.
        /// </summary>
        /// <summary>
        /// Fade dinâmico (2026-11-23): câmera mexendo escurece só o que não está em uso. Painéis de planejamento
        /// (barra de ticks e faixa de dica) ficam inteiros enquanto o jogador planeja; a ficha fica inteira por
        /// alguns segundos depois de aberta e enquanto o mouse está em cima; o histórico só escurece.
        /// Clique ou tecla de jogo devolve tudo na hora. No tutorial não há fade.
        /// </summary>
        private void UpdateAutoFade()
        {
            if (!_autoFadeReady && _inspectPanel != null && _ticksBar != null)
            {
                _autoFade.Add(_inspectPanel, () => Time.unscaledTime - _inspectShownAt < 3f, 0.30f);
                _autoFade.Add(_miniLog, null, 0.20f);
                // GDD-028: a timeline de planejamento NUNCA escurece — reescrever style.opacity
                // dela todo frame faz o texto dos cards piscar quando a câmera se move.
                if (_ticksBar != null) _ticksBar.style.opacity = 1f;
                _autoFadeReady = true;
            }
            // Jogar = clique/toque ou tecla que NÃO é de câmera (a tecla de câmera atualiza LastManualMoveTime no mesmo quadro).
            var ms = Mouse.current; var kb = Keyboard.current; var ts = Touchscreen.current;
            bool click = (ms != null && ms.leftButton.wasPressedThisFrame) || (ts != null && ts.primaryTouch.press.wasPressedThisFrame);
            bool key = kb != null && kb.anyKey.wasPressedThisFrame && Time.unscaledTime - CameraController.LastManualMoveTime > 0.05f;
            if (click || key) _autoFade.NotifyInteraction();
            _autoFade.Update(TutorialHud.Active);
        }

        private void LateUpdate()
        {
            HandleHudKeys();
            UpdateStepDrag();
            UpdatePhoneLayout();
            if (Time.unscaledTime >= _cardNextRefresh) RefreshUnitCard();
            UpdateAutoFade();
            // 2026-12-05: a reação escolhida pelo teclado (1..n) vale também na batalha, não só no planejamento.
            if (_reactionPick != null) HandleChoiceKeys();
            if (_inspectPanel == null || _inspectedUnit == null || _inspectPanel.resolvedStyle.display != DisplayStyle.Flex) return;
            if (HudLayout.IsCustom(_inspectPanel)) return;   // o jogador posicionou a ficha: ela não segue mais a unidade
            var cam = Camera.main; var panel = _inspectPanel.panel; var parent = _inspectPanel.parent;
            if (cam == null || panel == null || parent == null) return;
            float w = _inspectPanel.layout.width * UI.HudScale.Factor, h = _inspectPanel.layout.height * UI.HudScale.Factor;
            float W = parent.layout.width, H = parent.layout.height;
            if (float.IsNaN(w) || float.IsNaN(H) || w <= 0f || W <= 0f) return;
            // No PC a ficha fica no canto de cima à direita (USS). No celular, à esquerda.
            if (!MobileHUD.Active) return;
            _inspectPanel.style.left = W * 0.01f;
            _inspectPanel.style.top = H * 0.02f;
        }

        public void HideUnitInfo()
        {
            if (_unitPreview != null) _unitPreview.Visible = false;
            _inspectedUnit = null;
            if (_inspectPanel != null) _inspectPanel.style.display = DisplayStyle.None;
            if (_miniLog != null && _escLevel != 1) _miniLog.style.display = DisplayStyle.None;
            if (_logContent != null && _logContent.childCount == 0)
            {
                // mantém as linhas (o mini-log recolhe e expande ao inspecionar)
            }
        }
        public void RefreshUnitInfo() { if (_inspectedUnit != null) ApplyUnitInfo(_inspectedUnit); }
        private void ApplyUnitInfo(Unit u)
        {
            if (u == null) return;
            var s = u.stats;
            // Retrato = MESMO visual que a unidade usa no campo hoje: o modelo 3D (com a arma).
            // Reusa o CharacterPreview3D da criação; só re-renderiza quando corpo/arma/time mudam.
            if (_portraitImg != null)
            {
                var m = u.Model3D;
                if (m != null && !string.IsNullOrEmpty(m.ModelName))
                {
                    Color tc = u.team == Team.Player ? CorPlayer : CorEnemy;
                    string key = m.ModelName + "|" + (m.WeaponModelName ?? "") + "|" + tc.ToString();
                    if (_unitPreview == null || key != _previewKey)
                    {
                        if (_unitPreview == null) { _unitPreview = CharacterPreview3D.Create(256); _unitPreview.Live = false; _unitPreview.Visible = true; }
                        _unitPreview.Show(m.ModelName, m.WeaponModelName, tc);
                        _unitPreview.RenderNow();
                        _previewKey = key;
                    }
                    _portraitImg.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_unitPreview.Texture));
                }
                else
                    _portraitImg.style.backgroundImage = new StyleBackground(u.CurrentSprite);
            }
            string team = u.team == Team.Player
                ? $"<color=#{ColorUtility.ToHtmlStringRGB(CorPlayer)}>Aliado</color>"
                : $"<color=#{ColorUtility.ToHtmlStringRGB(CorEnemy)}>Inimigo</color>";
            if (_unitNameText != null)
            {
                _unitNameText.text = $"{u.unitName}  <size={(MobileHUD.Active ? 11 : 15)}>{team}</size>";
                if (u.IsDead) _unitNameText.text += "  <color=#6f6a5e>+</color>";
            }
            float ratio = (float)u.currentHP / Mathf.Max(1, s.MaxHP);
            if (_hpFill != null)
            {
                _hpFill.style.width = new Length(Mathf.Clamp01(ratio) * 100, LengthUnit.Percent);
                var Thp = Tuning.Get();
                _hpFill.style.backgroundColor = ratio > Thp.hpBarYellowThreshold ? Thp.hpBarHighColor
                                    : ratio > Thp.hpBarRedThreshold    ? Thp.hpBarMidColor
                                                                       : Thp.hpBarLowColor;
            }
            if (_unitHPText != null) _unitHPText.text = $"{u.currentHP} / {s.MaxHP}";
            if (_unitStatsText != null) _unitStatsText.style.display = DisplayStyle.None;
            BuildInspectBody(u);
        }

        // ── INSPEÇÃO COM ÍCONES (2026-11-13): compacta por padrão, expande para a ficha inteira ──
        private void OnDestroy()
        {
            PhoneBattle = false;
            ReleasePointerOverHud();
            // A prévia 3D do retrato vive fora da HUD: sem isto ficava órfã na cena.
            if (_unitPreview != null) Destroy(_unitPreview.gameObject);
        }

        private static bool _inspectExpanded;
        private VisualElement _inspectBody;
        private Button _inspectToggle;
        private Label _inspectHint;
        private static readonly Dictionary<string, Texture2D> _iconTex = new Dictionary<string, Texture2D>();

        private static Texture2D IconTex(string name)
        {
            if (_iconTex.TryGetValue(name, out var t) && t != null) return t;
            t = Resources.Load<Texture2D>("UI/Icons/" + name);
            if (t != null) t.filterMode = FilterMode.Point;
            _iconTex[name] = t;
            return t;
        }

        private VisualElement Chip(string icon, string text, string tip, string cls = "bh-ichip")
        {
            var row = new VisualElement();
            foreach (var c in cls.Split(' ')) if (c.Length > 0) row.AddToClassList(c);   // uma classe por chamada
            var img = new VisualElement(); img.AddToClassList("bh-ichip-icon");
            var tex = IconTex(icon);
            if (tex != null) img.style.backgroundImage = new StyleBackground(tex);
            row.Add(img);
            var lbl = new Label(text) { pickingMode = PickingMode.Ignore }; lbl.AddToClassList("bh-ichip-text");
            row.Add(lbl);
            row.RegisterCallback<PointerEnterEvent>(_ => { if (_inspectHint != null) _inspectHint.text = tip; });
            row.RegisterCallback<PointerLeaveEvent>(_ => { if (_inspectHint != null) _inspectHint.text = ""; });
            return row;
        }

        private VisualElement Bar(string icon, float ratio, Color col, string text, string tip)
        {
            var row = new VisualElement(); row.AddToClassList("bh-ibar");
            var img = new VisualElement(); img.AddToClassList("bh-ichip-icon");
            var tex = IconTex(icon); if (tex != null) img.style.backgroundImage = new StyleBackground(tex);
            row.Add(img);
            var bg = new VisualElement(); bg.AddToClassList("bh-ibar-bg");
            var fill = new VisualElement(); fill.AddToClassList("bh-ibar-fill");
            fill.style.width = new Length(Mathf.Clamp01(ratio) * 100f, LengthUnit.Percent);
            fill.style.backgroundColor = col;
            bg.Add(fill); row.Add(bg);
            var lbl = new Label(text) { pickingMode = PickingMode.Ignore }; lbl.AddToClassList("bh-ibar-text");
            row.Add(lbl);
            row.RegisterCallback<PointerEnterEvent>(_ => { if (_inspectHint != null) _inspectHint.text = tip; });
            row.RegisterCallback<PointerLeaveEvent>(_ => { if (_inspectHint != null) _inspectHint.text = ""; });
            return row;
        }

        private void BuildInspectBody(Unit u)
        {
            var content = _inspectPanel?.Q<VisualElement>("inspect-content");
            if (content == null) return;
            if (_inspectBody == null)
            {
                _inspectBody = new VisualElement { name = "inspect-body" };
                content.Add(_inspectBody);
                _inspectHint = new Label("") { name = "inspect-hint", pickingMode = PickingMode.Ignore };
                _inspectHint.AddToClassList("bh-ihint");
                content.Add(_inspectHint);
                _inspectToggle = new Button(() => { _inspectExpanded = !_inspectExpanded; RefreshUnitInfo(); }) { name = "inspect-toggle" };
                _inspectToggle.AddToClassList("bh-itoggle");
                _inspectPanel.Add(_inspectToggle);
            }
            // Ícone e texto como filhos lado a lado (o texto do próprio botão ficava por baixo do ícone).
            _inspectToggle.text = "";
            if (_inspectToggleIcon == null)
            {
                _inspectToggleIcon = new VisualElement { pickingMode = PickingMode.Ignore };
                _inspectToggleIcon.AddToClassList("bh-itoggle-icon");
                _inspectToggle.Add(_inspectToggleIcon);
                _inspectToggleText = new Label { pickingMode = PickingMode.Ignore };
                _inspectToggleText.AddToClassList("bh-itoggle-text");
                _inspectToggle.Add(_inspectToggleText);
            }
            _inspectToggleText.text = _inspectExpanded ? "menos" : "ficha";
            var chev = IconTex(_inspectExpanded ? "chev_up" : "chev_down");
            if (chev != null) _inspectToggleIcon.style.backgroundImage = new StyleBackground(chev);
            _inspectBody.Clear();
            var s = u.stats; var T = Tuning.Get(); var F = AttributeStats.Formulas ?? T.statFormulas;

            // Recursos: Mana em barra, Stamina em barra curta (a Vida já está no topo).
            _inspectBody.Add(Bar("mana", s.MaxMana > 0 ? (float)u.currentMana / s.MaxMana : 0f, new Color(0.31f, 0.59f, 1f),
                $"{u.currentMana}/{s.MaxMana}", $"Mana: paga magias Elementais e metade das Físicas. {(T.passiveRegen ? $"Volta +{s.ManaPerRound} no fim de cada round; " : "Não volta sozinha: ")}Concentrar dá +{s.ConcentrateMana}."));
            _inspectBody.Add(Bar("stamina", s.MaxStamina > 0 ? (float)u.currentStamina / s.MaxStamina : 0f, new Color(1f, 0.82f, 0.30f),
                $"{u.currentStamina}/{s.MaxStamina}", $"Stamina: paga reações, golpe poderoso, Mirar e metade das magias Físicas. {(T.passiveRegen ? $"Volta +{s.StaminaPerRound} no fim de cada round; " : "Não volta sozinha: ")}Respirar dá +{T.breatheStamina}."));

            // Combate em ícones. No celular, compacta: só aparecem na ficha aberta (2026-11-15).
            bool compactPhone = MobileHUD.Active && !_inspectExpanded;
            var combat = new VisualElement(); combat.AddToClassList("bh-igrid");
            if (compactPhone) combat.style.display = DisplayStyle.None;
            var w = WeaponCatalog.Get(u.weaponId);
            combat.Add(Chip("dmg", $"{s.PhysicalDamage}", s.SplitStrike ? $"Golpe cheio: {s.PhysicalDamage} (arma + atributo), repartido pelos {s.ShapeCells} tiles da forma ({AttackShape.Describe(w)}); cada unidade tocada recebe a parte que caiu nela." : $"Golpe num alvo inteiro: {s.PhysicalDamage} = atributo ×{s.AttrK} + {s.TileBonus} por tile que pega o alvo, contando de {s.TileFloor} a {(s.TileCap > 0 ? s.TileCap.ToString() : "∞")} tiles ({AttackShape.Describe(w)})."));
            combat.Add(Chip("range", $"{u.EffectiveAttackRange}", "Alcance da arma em células (uma unidade ocupa 3). Cada patamar de altura (3 níveis) tira 2 casas do corpo a corpo; tiro e magia ganham 1 de cima e perdem 1 de baixo. O dano também: +1 de cima, −1 de baixo."));
            combat.Add(Chip("hit", $"{u.EffectiveHitChance * 100:0}%", "Chance de acertar (DEX)."));
            combat.Add(Chip("dodge", $"{s.DodgeChance * 100:0}%", $"Chance de esquiva (AGI); a esquiva tira {AttackResolver.DodgeFrac(u) * 100:0}% dos tiles do golpe."));
            combat.Add(Chip("def", $"{s.PhysicalDefense}", $"Defesa física fixa por golpe (VIT × {F.armorPerVIT:0.##} + armadura). Bloquear soma {RoundManager.BlockAmount(u)}."));
            combat.Add(Chip("mdef", $"{s.MagicDefense}", $"Defesa contra magia (WIS + armadura {s.ArmorMag})."));
            if (_inspectExpanded) combat.Add(Chip("move", $"{u.EffectiveMoveStep}", "Células por andada (AGI)."));
            _inspectBody.Add(combat);

            // Equipamento (GDD-021): os 5 slots, com a borda na cor da raridade; o hover diz o que dá.
            if (!BeastAI.Controls(u))
            {
                var eq = new VisualElement(); eq.AddToClassList("bh-igrid");
                void Slot(string id, ItemSlot slot)
                {
                    var it = ItemCatalog.Get(id); var w = WeaponCatalog.Get(id);
                    string icon = it != null ? it.Icon : w != null ? "dmg" : slot == ItemSlot.Head ? "helm" : slot == ItemSlot.Torso ? "chest" : slot == ItemSlot.Legs ? "boots" : "dmg";
                    string name = it != null ? it.displayName : w != null ? w.displayName + (Equipment.IsTwoHanded(w) ? " (2 mãos)" : "") : "—";
                    string tip = it != null ? $"<b>{it.displayName}</b> · {Equipment.RarityName(it.rarity)}\n{it.Summary()}"
                               : w != null ? $"<b>{w.displayName}</b> · {Equipment.SlotName(slot)}" + (slot == ItemSlot.LeftHand ? $"\nGolpe extra de {Tuning.Get().offhandDamageMult * 100:0}% junto com o ataque." : "")
                               : $"{Equipment.SlotName(slot)}: vazio";
                    var c = Chip(icon, name, tip);
                    var col = it != null ? Equipment.RarityColor(it.rarity) : Equipment.RarityColor(Rarity.Common);
                    c.style.borderTopColor = c.style.borderBottomColor = c.style.borderLeftColor = c.style.borderRightColor = col;
                    if (it == null && w == null) c.style.opacity = 0.45f;
                    eq.Add(c);
                }
                Slot(u.weaponId, ItemSlot.RightHand);
                if (!Equipment.IsTwoHanded(u.weaponId)) Slot(u.offhandId, ItemSlot.LeftHand);
                if (_inspectExpanded)
                {
                    Slot(u.headId, ItemSlot.Head); Slot(u.torsoId, ItemSlot.Torso); Slot(u.legsId, ItemSlot.Legs);
                    int wt = Equipment.TotalWeight(Equipment.Of(u)), lim = Equipment.WeightLimit(s.VIT);
                    eq.Add(Chip("stone", wt > lim ? $"<color=#a82c2c>{wt}/{lim}</color>" : $"{wt}/{lim}",
                        $"Peso {wt} de {lim} (2 + VIT/2).{(wt > lim ? $" {wt - lim} acima: −{wt - lim} na andada e no Esquivar, −{(wt - lim) * 4}% de esquiva." : "")}"));
                }
                _inspectBody.Add(eq);
            }

            // Ficha completa: atributos com a postura destacada.
            if (_inspectExpanded)
            {
                var (up, down) = PostureRules.Attrs(u.posture);
                var attrs = new VisualElement(); attrs.AddToClassList("bh-igrid");
                void A(string icon, string key, float v, string tip)
                {
                    string col = key == up ? "#7fe08a" : key == down ? "#ff8a7a" : "#eef2ff";
                    var chip = Chip(icon, $"<color={col}>{key} {v:0}</color>", tip);
                    chip.RegisterCallback<PointerEnterEvent>(_ => InspectChipTouched?.Invoke(key));
                    chip.RegisterCallback<ClickEvent>(_ => InspectChipTouched?.Invoke(key));
                    attrs.Add(chip);
                }
                A("str", "STR", s.STR, "Força: dano por tile das armas de perto, Stamina.");
                A("vit", "VIT", s.VIT, "Vitalidade: vida, defesa física fixa, Bloquear, Stamina, limite de peso.");
                A("dex", "DEX", s.DEX, $"Destreza: −1 tick em magias, Concentrar e Respirar a cada {Tuning.Get().dexPointsPerTick} pontos; acerto, crítico, dano à distância, Mirar, iniciativa, Stamina.");
                A("agi", "AGI", s.AGI, $"Agilidade: andada, esquiva (fração de tiles), Esquivar anda {RoundManager.DodgeMoveTiles(u)} tiles, anda antes de inimigo com menos AGI, Stamina mais rápida acima de {Tuning.Get().agiRegenFrom}, iniciativa.");
                A("int", "INT", s.INT, "Inteligência: dano, cura e alcance das magias Elementais (não das Físicas).");
                A("wis", "WIS", s.WIS, "Sabedoria: Mana, regeneração e defesa mágica.");
                _inspectBody.Add(attrs);
            }

            // Estados e postura em ícones.
            var states = new VisualElement(); states.AddToClassList("bh-igrid");
            if (u.posture != Posture.Neutral)
            {
                string pi = "p_" + u.posture.ToString().ToLowerInvariant();
                states.Add(Chip(pi, PostureRules.Name(u.posture), $"Postura {PostureRules.Name(u.posture)}: {PostureRules.Effect(u.posture)}.", "bh-ichip bh-ichip--state"));
            }
            void St(string icon, string name, string tip) => states.Add(Chip(icon, name, tip, "bh-ichip bh-ichip--state"));
            if (u.burningTicks > 0) St("burn", $"{u.burningTicks}t", $"Queimando: −{u.burningDamage} por ação.");
            if (u.soakedRounds > 0) St("soaked", $"{u.soakedRounds}r", "Encharcado: −1 tile de andada. Apaga Queimando.");
            if (u.hasteRounds > 0) St("boots", $"{u.hasteRounds}r", $"Pressa: +{u.hasteStep} casas por andada.");
            if (u.stoneSkinRounds > 0) St("stone", $"{u.stoneSkinRounds}r", $"Pele de pedra: barreira de {u.physBarrier} contra dano físico.");
            if (u.furyReady > 0f) St("fury", "Fúria", $"Próximo golpe ×{u.furyReady:0.#}.");
            if (u.curveReady) St("eye", "Curva", "Próximo ataque à distância segue o alvo e contorna obstáculos.");
            if (u.foresightRounds > 0) St("cast", $"{u.foresightRounds}r", "Visão arcana: vê a fila inimiga mais à frente.");
            if (u.IsDulled) St("dulled", "Embotado", $"Pouca Mana: −{T.dullRangePenalty} de alcance (ataques e magias) e −{T.dullHitPenalty * 100:0}% de acerto.");
            if (u.IsDead) St("hp", "Morto", "Fora da luta.");
            if (states.childCount > 0) _inspectBody.Add(states);
        }

        // ── BARRA DE TICKS (GDD-016 §7) — substitui o seq-bar de chips fixos ──
        /// <summary>Aviso de cada passo do plano (PlanSimulator), na ordem da fila; null = sem aviso.</summary>
        private List<string> _planWarnings;
        private List<bool> _planBlocked;         // passos que, do jeito que estão, não saem

        public void SetActionSequence(List<ActionType> seq, List<ScheduledAction> scheduled = null, List<string> warnings = null,
                                      List<bool> blocked = null)
        {
            _planWarnings = warnings;
            _planBlocked = blocked;
            ReopenAfterCamera();   // clicar numa ação reaparece a barra de planejamento
            if (seq == null || seq.Count == 0)
            {
                _selectedSeqIndex = -1;
                _planSeq = null; _planSched = null;
            }
            else
            {
                if (_selectedSeqIndex >= seq.Count) _selectedSeqIndex = -1;
                _planSeq = new List<ActionType>(seq);
                _planSched = scheduled != null ? new List<ScheduledAction>(scheduled) : null;
            }
            RebuildTickRows();
        }
        public void HideActionSequence()
        {
            foreach (var c in _seqChips) if (c != null) c.RemoveFromHierarchy();
            _seqChips.Clear();
            _selectedSeqIndex = -1;
            _planSeq = null; _planSched = null;
            RebuildTickRows();
        }

        /// <summary>O editor antigo (track + chips + rótulo) foi absorvido pelas fileiras: fica sempre oculto.</summary>
        private void SetPlanEditorVisible(bool on)
        {
            var d = DisplayStyle.None;
            if (_ticksTrack != null) _ticksTrack.style.display = d;
            if (_ticksQueue != null) _ticksQueue.style.display = d;
            if (_ticksLabel != null) _ticksLabel.style.display = d;
        }
        private void OnSeqChipClicked(int index)
        {
            if (index < 0 || index >= _seqChips.Count || _seqChips[index] == null) return;
            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
            if (OnSeqChipToggled != null) OnSeqChipToggled.Invoke(index);
            _selectedSeqIndex = (_selectedSeqIndex == index) ? -1 : index;
            RefreshSeqChipHighlight();
        }
        private void RefreshSeqChipHighlight()
        {
            for (int i = 0; i < _seqChips.Count; i++)
            {
                if (_seqChips[i] == null) continue;
                _seqChips[i].style.opacity = (i == _selectedSeqIndex) ? 1f : 0.75f;
            }
        }
        public int SelectedSeqIndex => _selectedSeqIndex;
        public void SelectSeqIndex(int idx) => _selectedSeqIndex = idx;

        // ── Bloco ↔ chip do campo (redesenho, etapa 6) ──
        public Action<int> OnPlanStepHover;     // índice do bloco sob o ponteiro; −1 = saiu
        private int _litStep = -1;
        private const string LitRing = "plan-lit";

        /// <summary>Acende o bloco do passo <paramref name="index"/> (−1 = nenhum).</summary>
        public void HighlightPlanStep(int index)
        {
            _litStep = index;
            if (_dragging) return;
            for (int i = 0; i < _seqChips.Count; i++) ApplyLit(_seqChips[i], i == index);
        }

        private static void ApplyLit(VisualElement seg, bool on)
        {
            if (seg == null) return;
            var ring = seg.Q(LitRing);
            if (!on) { ring?.RemoveFromHierarchy(); return; }
            if (ring != null) return;
            ring = new VisualElement { name = LitRing, pickingMode = PickingMode.Ignore };
            ring.style.position = Position.Absolute;
            ring.style.left = ring.style.right = ring.style.top = ring.style.bottom = 0;
            Outline(ring, Color.white, 3);
            seg.Add(ring);
        }

        // ── BIND DE AÇÕES (compatibilidade; ações manuais foram substituídas pelas intenções) ──
        public void BindConfirm(Action a) { BindButton(_confirmButton, a); }
        public void BindUndoConfirm(Action a) { BindButton(_undoConfirmButton, a); }
        public void BindMove(Action a)    { /* removido na reformulação */ }
        public void BindAttackUnit(Action a)  { /* removido na reformulação */ }
        public void BindAttackTile(Action a)  { /* removido na reformulação */ }
        public void BindPowerStrike(Action a) { /* removido na reformulação */ }
        public void BindQuickStep(Action a)   { /* removido na reformulação */ }
        public void BindConcentrate(Action a) { /* removido na reformulação */ }
        public void BindIncrement(Action a)   { /* removido na reformulação */ }
        public void BindAim(Action a)         { /* removido na reformulação */ }
        public void BindUndo(Action a)        { BindButton(_undoButton, a); }
        public void BindClear(Action a)       { BindButton(_clearButton, a); }

        private static readonly Dictionary<Button, Action> _btnHandlers = new Dictionary<Button, Action>();
        private static void BindButton(Button b, Action a)
        {
            if (b == null) return;
            if (_btnHandlers.TryGetValue(b, out var prev)) b.clicked -= prev;
            Action handler = () => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); a?.Invoke(); };
            _btnHandlers[b] = handler;
            b.clicked += handler;
        }

        // ── NAVEGAÇÃO CASCATA (removida; no-ops de compatibilidade) ──
        public void ShowMainMenu() { }
        /// <summary>
        /// Quanto a tela mostra (2026-11-14; teclas próprias desde 2026-12-24, Marcus: o Esc é só o menu do jogo).
        /// F1 = só a inspeção (padrão); F2 = tudo, com histórico e ações das outras unidades; F3 = esconde também a inspeção.
        /// </summary>
        public void SetHudMode(int mode)
        {
            _escLevel = Mathf.Clamp(mode, 0, 2);
            ApplyEscLevel();
            RebuildTickRows();
            string[] msg = { "F1: só a inspeção", "F2: tudo na tela, com histórico e ações das outras unidades", "F3: tela limpa (F1 volta ao padrão)" };
            ShowPlanNote(msg[_escLevel]);
        }

        private void HandleHudKeys()
        {
            var kb = Keyboard.current;
            if (kb == null || SandboxLauncher.MenuOpen) return;
            if (kb.f1Key.wasPressedThisFrame) SetHudMode(0);
            else if (kb.f2Key.wasPressedThisFrame) SetHudMode(1);
            else if (kb.f3Key.wasPressedThisFrame) SetHudMode(2);
        }

        /// <summary>O histórico e as linhas das outras unidades aparecem? (só no nível "mostrando tudo")</summary>
        public static bool ShowsOthers => _escLevel == 1;
        private static int _escLevel;
        public static int EscLevel => _escLevel;

        private void ApplyEscLevel()
        {
            if (_miniLog != null) _miniLog.style.display = _escLevel == 1 ? DisplayStyle.Flex : DisplayStyle.None;
            if (_inspectPanel != null && _escLevel >= 2) _inspectPanel.style.display = DisplayStyle.None;
            else if (_inspectPanel != null && _inspectedUnit != null) _inspectPanel.style.display = DisplayStyle.Flex;
        }

        // ── ESTADOS DE BOTÕES MANUAIS (no-ops de compatibilidade) ──
        public void SetMoveState(bool canAdd, int count, bool isPicking) { }
        public void SetAttackUnitState(bool canAdd, int count, bool isPicking = false) { }
        public void SetAttackTileState(bool canAdd, int count, bool isPicking = false) { }
        public void SetConcentrateState(bool canAdd, bool isPicking = false) { }
        public void SetIncrementState(bool canAdd, bool isPicking = false) { }
        public void SetAimState(bool canAdd, bool isPicking = false) { }

        // ── VISIBILIDADE ──
        // ── BARRA DE AÇÕES (GDD-020 §9): ícones com tecla; o hover mostra nome, custo e explicação ──
        public class ActionBarItem
        {
            public string Id, Glyph, Key, Name;
            public Func<string> Tip;          // explicação com custo (rich text)
            public Func<string> Badge;        // texto pequeno embaixo do ícone (contagem, postura...)
            public Func<bool> Enabled;
            public Func<bool> Active;         // destacado (modo armado / postura escolhida)
            public Func<string> GlyphFn;      // ícone que muda (postura atual)
            public string Icon;               // sprite em Resources/UI/Icons (a fonte do WebGL não tem os símbolos)
            public Func<string> IconFn;       // sprite que muda (postura, reação)
            public Action<bool> OnClick;      // bool = Shift pressionado
        }
        /// <summary>Teclas da barra (chamado pelo planejamento a cada frame). Devolve true se usou a tecla.</summary>
        /// <summary>
        /// Atalhos 1..n da janela de escolha aberta (REAGIR, INCREMENTAR, RECOMPENSA, DESCANSO).
        /// Devolve true se uma tecla escolheu um botão. Só vale com a janela visível.
        /// </summary>
        public bool HandleChoiceKeys()
        {
            if (_reactionMenu == null || _reactionButtons == null || Keyboard.current == null) return false;
            if (_reactionMenu.style.display != DisplayStyle.Flex && _reactionMenu.resolvedStyle.display != DisplayStyle.Flex) return false;
            var kb = Keyboard.current;
            var keys = new[] { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
            int i = 0;
            foreach (var child in _reactionButtons.Children())
            {
                if (child is not Button b || i >= keys.Length) continue;
                if (kb[keys[i]].wasPressedThisFrame && b.enabledSelf)
                {
                    // Chama a ação direto: um ClickEvent sintético não dispara Button.clicked (que ouve o ponteiro).
                    if (b.userData is System.Action act) act();
                    else using (var ev = ClickEvent.GetPooled()) { ev.target = b; b.SendEvent(ev); }
                    return true;
                }
                i++;
            }
            return false;
        }

        public bool HandleActionBarKeys()
        {
            if (HandleChoiceKeys()) return true;   // janela aberta: 1..n escolhem a opção, não a ação
            if (!_actionBarWanted || Keyboard.current == null) return false;
            var kb = Keyboard.current;
            foreach (var (item, _, _) in _barButtons)
            {
                var k = KeyFor(item.Key);
                if (k == null || !kb[k.Value].wasPressedThisFrame) continue;
                if (item.Enabled != null && !item.Enabled()) return true;
                item.OnClick?.Invoke(kb.shiftKey.isPressed);
                RefreshActionBar();
                return true;
            }
            return false;
        }

        private static Key? KeyFor(string label)
        {
            // Ações em sequência a partir do 1 (2026-11-15): 1 Andar, 2 Atacar, 3 Mirar livre…
            if (label != null && label.Length == 1 && label[0] >= '1' && label[0] <= '9') return Key.Digit1 + (label[0] - '1');
            return label == "0" ? Key.Digit0 : (Key?)null;
        }

        public bool HasOpenPopup => _incPopup != null || _sheetOpen;

        /// <summary>Fecha a janela aberta (tela de magias, incremento). Devolve true se havia uma: o Esc para nela.</summary>
        public bool CloseOpenPopup()
        {
            if (_sheetOpen) { SetSheet(false); return true; }
            if (_incPopup == null) return false;
            CloseIncrementPopup();
            return true;
        }

        public void SetActionBarVisible(bool v, Unit u = null)
        {
            _actionBarWanted = v;
            RefreshActionBar();
            if (u != null) _lastUnit = u;
            SetDockPlanning(v);
            if (v && u != null) UpdateAPDisplay(u);
            if (!v) { HideUnitInfo(); }
        }
        public void UpdateAPDisplay(Unit u)
        {
            if (u != null) _lastUnit = u;
            RefreshUnitCard();
        }

        // ── TEXTOS PÚBLICOS ──
        public void SetConfirmVisible(bool v)   { if (_confirmButton != null) _confirmButton.style.display = v ? DisplayStyle.Flex : DisplayStyle.None; }

        /// <summary>Tutorial (GDD-027): mostra/esconde painéis conforme o foco da lição atual. Aditivo.</summary>
        public void SetTutorialVisibility()
        {
            if (!TutorialHud.Active) return;
            if (_actionBar != null)    _actionBar.style.display    = TutorialHud.ActionBar ? DisplayStyle.Flex : DisplayStyle.None;
            SetDockPlanning(_actionBarWanted && (TutorialHud.ActionBar || TutorialHud.Round || TutorialHud.TickBar));
            if (_dockActions != null) _dockActions.style.display = _actionBarWanted && TutorialHud.Round ? DisplayStyle.Flex : DisplayStyle.None;
            if (_ticksBar != null)     { _ticksBar.style.display = TutorialHud.TickBar ? DisplayStyle.Flex : DisplayStyle.None; _ticksBar.style.opacity = 1f; }
            if (_inspectPanel != null) { _inspectPanel.style.display = TutorialHud.UnitInfo ? DisplayStyle.Flex : DisplayStyle.None; _inspectPanel.style.opacity = 1f; }
            if (_miniLog != null)      _miniLog.style.display      = DisplayStyle.None; // histórico de batalha não existe no tutorial
            var top = Root?.Q<VisualElement>("topbar");
            if (top != null) top.style.display = TutorialHud.Topbar ? DisplayStyle.Flex : DisplayStyle.None;
            var compass = Root?.Q<VisualElement>("compass");
            if (compass != null) compass.style.display = TutorialHud.Topbar ? DisplayStyle.Flex : DisplayStyle.None;
            // Só os botões de round da lição aparecem (e funcionam).
            if (_confirmButton != null) _confirmButton.style.display = TutorialHud.AllowsRound("confirm") ? DisplayStyle.Flex : DisplayStyle.None;
            if (_undoButton != null)    _undoButton.style.display    = TutorialHud.AllowsRound("undo")    ? DisplayStyle.Flex : DisplayStyle.None;
            if (_clearButton != null)   _clearButton.style.display   = TutorialHud.AllowsRound("clear")   ? DisplayStyle.Flex : DisplayStyle.None;
        }
        public bool IsPromptVisible             { get { if (_promptPanel == null) return false; return _promptPanel.style.display == DisplayStyle.Flex; } }

        // ── LOG DE BATALHA (mini-log, mostrado junto da inspeção) ──
        public void LogAction(string line, Unit unit = null)
        {
            SetRowEvent(unit, line);
            LogAction(new LogEntry { displayText = line, tooltipText = line,
                team = unit != null ? unit.team : Team.Player, unit = unit });
        }
        public void LogAction(LogEntry entry)
        {
            _logEntries.Add(entry);
            AppendLineUI(entry);
            Debug.Log("[Battle] " + entry.tooltipText);
            TrimMiniLog();
        }
        // ── FILEIRAS DE TICKS (GDD-014 §7): a fila e as informações são a MESMA coisa ──
        // Uma fileira por unidade viva: nome + faixa de ticks. Cada bloco é uma ação com o tamanho
        // do seu custo em ticks, e o texto do que acontece aparece DENTRO do bloco em andamento.
        private VisualElement _ticksRows, _headerRow;
        private Label _previewLine;
        private Label _ticksRowsHeader;
        private sealed class RowRef { public VisualElement seg; public Label label; public string defaultText; public Color baseColor; }
        private readonly Dictionary<Unit, RowRef> _rowRefs = new Dictionary<Unit, RowRef>();
        private readonly Dictionary<Unit, (string text, float time)> _rowEvents = new Dictionary<Unit, (string, float)>();
        private const float RowFlashSeconds = 2.2f;
        private List<Unit> _tlUnits; private System.Func<Unit, bool> _tlIsMine; private int _tlTick;
        private List<ActionType> _planSeq; private List<ScheduledAction> _planSched;
        private static Color TlMove   => new Color(0.29f, 0.56f, 0.89f);
        private static Color TlAttack => new Color(0.89f, 0.34f, 0.29f);
        private static Color TlBonus  => new Color(1.00f, 0.80f, 0.33f);
        private static Color TlConc   => new Color(0.59f, 0.47f, 1.00f);
        private static Color TlWait   => new Color(0.36f, 0.38f, 0.46f);
        private static Color TlEmpty  => new Color(0.173f, 0.118f, 0.063f);   // v2: trilho grafite
        private static readonly System.Text.RegularExpressions.Regex RichTag =
            new System.Text.RegularExpressions.Regex("<[^>]+>");

        private string _headBase, _planNote; private float _planNoteUntil;
        private void RefreshHeader()
        {
            if (_ticksRowsHeader == null) return;
            if (_headerRow != null) _headerRow.style.display = DockPlanning ? DisplayStyle.None : DisplayStyle.Flex;
            string t = _headBase ?? "";
            bool note = !DockPlanning && NoteActive;   // no planejamento o aviso vai para a linha de status da doca
            if (note) t += "\n" + _planNote;
            if (_ticksRowsHeader.text != t) _ticksRowsHeader.text = t;
            var wantColor = note ? new Color(0.788f, 0.643f, 0.361f) : new Color(0.725f, 0.663f, 0.541f);
            if (_ticksRowsHeader.style.color.value != wantColor) _ticksRowsHeader.style.color = wantColor;
        }

        // ── Votação de quem caiu (2026-12-05): esperar voltar ou IA assume ──
        private VisualElement _dropVote;
        private Label _dropVoteTime;
        private IVisualElementScheduledItem _dropVoteTick;

        public void ShowDropVote(string playerName, int seconds, Action<bool> onPick)
        {
            HideDropVote(null);
            if (Root == null) return;
            var box = new VisualElement { pickingMode = PickingMode.Position };
            var st = box.style;
            st.position = Position.Absolute; st.left = Length.Percent(35); st.width = Length.Percent(30); st.top = Length.Percent(12);
            st.paddingLeft = st.paddingRight = st.paddingTop = st.paddingBottom = Length.Percent(1);
            st.backgroundColor = new Color(0.110f, 0.078f, 0.047f, 0.95f);
            st.borderTopWidth = st.borderBottomWidth = st.borderLeftWidth = st.borderRightWidth = 1;
            var bc = new Color(0.788f, 0.643f, 0.361f);
            st.borderTopColor = st.borderBottomColor = st.borderLeftColor = st.borderRightColor = bc;
            var title = new Label($"{playerName} caiu da partida");
            title.style.color = bc; title.style.unityFontStyleAndWeight = FontStyle.Bold;
            _dropVoteTime = new Label(); _dropVoteTime.style.color = Color.white;
            var wait = new Button { text = "Esperar voltar" };
            var ai = new Button { text = "IA assume" };
            wait.AddToClassList("pg-button"); ai.AddToClassList("pg-button");
            Action<bool> pick = v =>
            {
                onPick?.Invoke(v);
                wait.SetEnabled(false); ai.SetEnabled(false);
                _dropVoteTime.text = v ? "Você votou: IA assume. Aguardando os outros…" : "Você votou: esperar. Aguardando os outros…";
            };
            wait.clicked += () => pick(false);
            ai.clicked += () => pick(true);
            box.Add(title); box.Add(_dropVoteTime); box.Add(wait); box.Add(ai);
            Root.Add(box);
            _dropVote = box;
            float end = Time.unscaledTime + seconds;
            _dropVoteTime.text = $"Votação: {seconds}s";
            _dropVoteTick = box.schedule.Execute(() =>
            {
                if (!wait.enabledSelf) return;
                _dropVoteTime.text = $"Votação: {Mathf.Max(0, Mathf.CeilToInt(end - Time.unscaledTime))}s";
            }).Every(500);
        }

        public void HideDropVote(string note)
        {
            _dropVoteTick?.Pause(); _dropVoteTick = null;
            if (_dropVote != null) { _dropVote.RemoveFromHierarchy(); _dropVote = null; }
            if (!string.IsNullOrEmpty(note)) ShowPlanNote(note);
        }

        /// <summary>PvP (2026-12-05): "Faltam: A, B" no cabeçalho da barra enquanto planejam. Vazio = esconde.</summary>
        /// <summary>Aviso curto no cabeçalho da barra (ex.: sem tick livre para o incremento).</summary>
        public void ShowPlanNote(string text)
        {
            _planNote = text; _planNoteUntil = Time.unscaledTime + 3f;
            RefreshHeader();
            RefreshDockStatus();
            _dockStatus?.schedule.Execute(RefreshDockStatus).StartingIn(3050);
        }

        // ── Incremento clicando nos blocos de ataque (plano e janela entre ticks) ──
        public Action<int, int> OnIncrementPick;           // (índice no plano, tipo: 0 golpe poderoso, 1 mirar)
        private Unit _windowUnit; private Action<int> _windowPick;
        private VisualElement _incPopup;

        /// <summary>Abre/fecha o modo "janela entre ticks": o bloco do ataque seguinte vira clicável.</summary>
        public void SetIncrementWindow(Unit u, Action<int> onPick)
        {
            _windowUnit = u; _windowPick = onPick;
            CloseIncrementPopup();
            RebuildTickRows();
        }

        private void CloseIncrementPopup()
        {
            if (_incPopup != null) { _incPopup.RemoveFromHierarchy(); _incPopup = null; _spellDrawerRefresh = null; }
        }

        /// <summary>Menu de um bloco do plano: editar (destino, ordem, remover) e incrementar.</summary>
        private void OpenBlockMenu(VisualElement anchor, int idx, ActionType type, bool powerOn, bool aimOn, int count)
        {
            CloseIncrementPopup();
            // No PC, remover é o × e reordenar é arrastar: só ataques e andadas ainda têm o que escolher.
            if (!Phone && type != ActionType.Attack && type != ActionType.Move) return;
            if (_ticksBar == null) return;
            var pop = new VisualElement();
            var ps = pop.style;
            pop.AddToClassList("bh-window");                 // mesmo painel azul da HUD
            ps.position = Position.Absolute;
            ps.minWidth = 290; ps.paddingLeft = ps.paddingRight = 12; ps.paddingTop = ps.paddingBottom = 10;
            var head = new Label($"AÇÃO {idx + 1} · {ActionName(type, false).ToUpperInvariant()}");
            head.AddToClassList("bh-title"); head.style.marginBottom = 8;
            pop.Add(head);
            void Opt(int kind, string text, bool on, bool enabled)
            {
                var b = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); CloseIncrementPopup(); OnIncrementPick?.Invoke(idx, kind); }) { text = text };
                b.AddToClassList("bh-intent-btn");
                if (on) b.AddToClassList("armed");
                b.style.marginLeft = b.style.marginRight = 0; b.style.marginBottom = 5; b.style.height = 36;
                b.style.fontSize = 14; b.style.unityTextAlign = TextAnchor.MiddleLeft; b.style.paddingLeft = 10;
                b.SetEnabled(enabled);
                if (!enabled) b.style.opacity = 0.45f;
                pop.Add(b);
            }
            if (type == ActionType.Attack)
            {
                Opt(0, $"{(powerOn ? "✔ " : "")}◆ Golpe poderoso  (−{Tuning.Get().staminaPowerStrike} Stamina, +{Tuning.Get().ticksPowerStrikeExtra} tick)", powerOn, true);
                Opt(1, $"{(aimOn ? "✔ " : "")}◎ Mirar  (−{Tuning.Get().staminaAim} Stamina)", aimOn, true);
            }
            if (type == ActionType.Move) Opt(13, "⌖ Mudar destino", false, true);
            if (Phone)
            {
                // No toque: ◀ Remover ▶ numa linha (arrastar é difícil com o dedo).
                var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row; row.style.marginBottom = 5;
                void Cell(int kind, string text, bool enabled, int grow)
                {
                    var b = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); CloseIncrementPopup(); OnIncrementPick?.Invoke(idx, kind); }) { text = text };
                    b.AddToClassList("bh-intent-btn");
                    b.style.flexGrow = grow; b.style.flexBasis = 0; b.style.height = 48; b.style.fontSize = 16;
                    b.style.marginLeft = b.style.marginRight = 2; b.style.marginBottom = 0;
                    b.SetEnabled(enabled);
                    if (!enabled) b.style.opacity = 0.45f;
                    row.Add(b);
                }
                Cell(10, "◀", idx > 0, 1);
                Cell(12, "Remover", true, 2);
                Cell(11, "▶", idx < count - 1, 1);
                pop.Add(row);
            }
            var close = new Button(CloseIncrementPopup) { text = "Fechar" };
            close.AddToClassList("bh-intent-btn"); close.style.marginLeft = close.style.marginRight = 0;
            close.style.height = 30; close.style.fontSize = 12; close.style.marginTop = 2;
            pop.Add(close);
            _ticksBar.Add(pop);
            ps.left = Mathf.Max(0f, _ticksBar.WorldToLocal(anchor.worldBound.position).x);
            ps.bottom = _ticksBar.layout.height + 4;
            _incPopup = pop;
        }

        private void OpenIncrementPopup(VisualElement anchor, string title, bool powerOn, bool aimOn,
                                        bool powerEnabled, bool aimEnabled, Action<int> pick)
        {
            CloseIncrementPopup();
            if (_ticksBar == null) return;
            var pop = new VisualElement();
            var ps = pop.style;
            pop.AddToClassList("bh-window");                 // mesmo painel azul da HUD
            ps.position = Position.Absolute;
            ps.minWidth = 290; ps.paddingLeft = ps.paddingRight = 12; ps.paddingTop = ps.paddingBottom = 10;
            var head = new Label(title.ToUpperInvariant());
            head.AddToClassList("bh-title"); head.style.marginBottom = 8;
            pop.Add(head);

            VisualElement Opt(int kind, string text, bool on, bool enabled)
            {
                var b = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); CloseIncrementPopup(); pick?.Invoke(kind); }) { text = text };
                b.AddToClassList("bh-intent-btn");
                if (on) b.AddToClassList("armed");
                b.style.marginLeft = b.style.marginRight = 0; b.style.marginBottom = 5; b.style.height = 36;
                b.style.fontSize = 14; b.style.unityTextAlign = TextAnchor.MiddleLeft; b.style.paddingLeft = 10;
                b.SetEnabled(enabled);
                if (!enabled) b.style.opacity = 0.45f;
                return b;
            }
            pop.Add(Opt(0, $"{(powerOn ? "✔ " : "")}◆ Golpe poderoso  (−{Tuning.Get().staminaPowerStrike} Stamina, +{Tuning.Get().ticksPowerStrikeExtra} tick)", powerOn, powerEnabled));
            pop.Add(Opt(1, $"{(aimOn ? "✔ " : "")}◎ Mirar  (−{Tuning.Get().staminaAim} Stamina)", aimOn, aimEnabled));
            var close = new Button(CloseIncrementPopup) { text = "Fechar" };
            close.AddToClassList("bh-intent-btn"); close.style.marginLeft = close.style.marginRight = 0;
            close.style.height = 30; close.style.fontSize = 12; close.style.marginTop = 2;
            pop.Add(close);

            _ticksBar.Add(pop);
            // Acima da barra, alinhado ao bloco clicado.
            ps.left = Mathf.Max(0f, _ticksBar.WorldToLocal(anchor.worldBound.position).x);
            ps.bottom = _ticksBar.layout.height + 4;
            _incPopup = pop;
        }

        public void UpdateTimeline(int tick, List<Unit> units, System.Func<Unit, bool> isMine)
        {
            _tlTick = tick; _tlUnits = units; _tlIsMine = isMine;
            RebuildTickRows();
        }

        private VisualElement _hints;

        /// <summary>Avisos do planejamento (2026-12-07): quem alcança você, o que a reação custa ao plano e a Esquiva perfeita.</summary>
        private void BuildPlanHints(Unit me)
        {
            if (_hints == null) return;
            _hints.Clear();
            if (me == null || _tlUnits == null) return;
            var danger = new Color(1f, 0.36f, 0.36f); var gold = new Color(0.788f, 0.643f, 0.361f); var water = new Color(0.35f, 0.62f, 0.95f);

            // O primeiro uso de Stamina/Mana em magia no plano (é o que uma reação ou um golpe pode derrubar).
            SpellDef spell = null; int spellTick = me.carriedTicks, at = me.carriedTicks;
            if (_planSched != null)
                foreach (var a in _planSched)
                {
                    int d = TickRules.Duration(me, a);
                    var s = TickRules.SpellOf(me, a);
                    if (spell == null && s != null) { spell = s; spellTick = at + d; }
                    at += d;
                }

            // Etapa 11: a ameaça conhecida vem do EnemyIntel (a fila do inimigo, a mesma fonte da fileira dele),
            // com a AÇÃO DO ROUND — a numeração das colunas da linha do tempo. Antes lia os rascunhos e mostrava
            // o tick global, que não bate com o "AÇÃO n" da régua.
            // No celular a ameaça fica só na placa do inimigo: a linha aqui subia a doca (2026-12-14).
            if (!Phone)
            {
                var seen = new HashSet<Unit>();
                bool seeAll = me.HasPlanningVision && Tuning.Get().visionShowsPlanning;
                foreach (var o in _tlUnits)
                {
                    if (o == null || o.IsDead || !o.IsHostileTo(me)) continue;
                    int tick = EnemyIntel.AttackTick(o, me, seeAll);
                    if (tick <= 0) continue;
                    string before = spell != null && tick <= spellTick ? $" antes de {spell.displayName} sair" : "";
                    AddHint($"Ação {tick}: {o.unitName} ataca você{before}", danger);
                    seen.Add(o);
                }

                var reach = new List<string>();
                foreach (var o in _tlUnits)
                    if (o != null && !o.IsDead && !seen.Contains(o) && o.IsHostileTo(me)
                        && GridManager.FootprintGap(me.anchor, me.stats.Footprint, o.anchor, o.stats.Footprint) <= o.RangeTo(o.anchor, me))
                        reach.Add(o.unitName);
                if (reach.Count > 0) AddHint($"{string.Join(", ", reach)}: {(reach.Count == 1 ? "alcança" : "alcançam")} você de onde {(reach.Count == 1 ? "está" : "estão")}", danger);
            }

            if (spell != null && spell.StaminaPart > 0)
            {
                var kind = me.perfectDodges > 0 ? ReactionKind.Block : ReactionKind.Dodge;
                int low = me.ProjectPlan().staminaLow, cost = Unit.ReactionCost(kind);
                if (low >= 0 && low < cost && me.PlanStartStamina >= cost)
                    AddHint($"Se {(kind == ReactionKind.Dodge ? "Esquivar" : "Bloquear")} ({cost} de Stamina), {spell.displayName} falha", gold);
            }

            if (me.perfectDodges > 0)
                AddHint($"Esquiva perfeita: {me.perfectDodges} carga{(me.perfectDodges == 1 ? "" : "s")}, vence em {me.perfectRounds} {(me.perfectRounds == 1 ? "round" : "rounds")}", water);
        }

        private void AddHint(string text, Color bar)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore, name = "plan-hint" };
            l.style.fontSize = Fb(11); l.style.color = new Color(0.965f, 0.906f, 0.761f); l.style.whiteSpace = WhiteSpace.Normal;
            l.style.backgroundColor = new Color(0.173f, 0.118f, 0.063f, 0.95f);
            l.style.borderLeftWidth = 3; l.style.borderLeftColor = bar;
            l.style.marginTop = 3; l.style.paddingLeft = 6; l.style.paddingTop = 2; l.style.paddingBottom = 2;
            _hints.Add(l);
        }

        private static string ActionName(ActionType t, bool bonus) =>
            t == ActionType.Move ? (bonus ? "Passo rápido" : "Andar")
          : t == ActionType.Attack ? (bonus ? "Golpe poderoso" : "Atacar")
          : t == ActionType.Concentrate ? "Concentrar" : t == ActionType.Spell ? "Magia" : "Esperar";

        /// <summary>
        /// Pede a reconstrução da barra de ticks (2026-11-15): vários pedidos no mesmo quadro (fim do tick, janela de
        /// incremento, plano editado) viram uma reconstrução só, no próximo update do painel.
        /// </summary>
        private void RebuildTickRows()
        {
            if (_ticksBar == null || _ticksBar.panel == null) { RebuildTickRowsNow(); return; }
            if (_rowsDirty) return;
            _rowsDirty = true;
            _ticksBar.schedule.Execute(() => { _rowsDirty = false; RebuildTickRowsNow(); });
        }
        private bool _rowsDirty;

        private void RebuildTickRowsNow()
        {
            if (_ticksBar == null || _tlUnits == null) return;
            _ticksBar.style.display = DisplayStyle.Flex;
            if (_ticksRows == null)
            {
                _ticksRowsHeader = new Label { pickingMode = PickingMode.Ignore };
                _ticksRowsHeader.style.fontSize = Fb(15); _ticksRowsHeader.style.color = new Color(0.725f, 0.663f, 0.541f);
                _ticksRowsHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
                _ticksRowsHeader.style.unityTextAlign = TextAnchor.UpperLeft;
                _ticksRowsHeader.style.flexGrow = 1; _ticksRowsHeader.style.whiteSpace = WhiteSpace.Normal;
                _headerRow = new VisualElement { pickingMode = PickingMode.Ignore };
                _headerRow.style.flexDirection = FlexDirection.Row; _headerRow.style.justifyContent = Justify.SpaceBetween;
                _headerRow.style.marginBottom = 4;
                _headerRow.Add(_ticksRowsHeader);
                // 2026-12-04 (Marcus: "a melhor opção seria a barra EXPANDIR para cima"): a barra cresce para cima a partir
                // do canto inferior, sem área com rolagem. Quem fica de fora da fila fora do planejamento já não ocupa linha.
                _ticksRows = new VisualElement { name = "ticks-rows" };
                _previewLine = new Label { pickingMode = PickingMode.Ignore, name = "plan-summary" };
                _previewLine.style.fontSize = Fb(15); _previewLine.style.color = new Color(0.725f, 0.663f, 0.541f);
                _previewLine.style.marginTop = 4; _previewLine.style.whiteSpace = WhiteSpace.Normal;
                _ticksBar.Add(_headerRow);
                _ticksBar.Add(_ticksRows);
                _ticksBar.Add(_previewLine);
                _hints = new VisualElement { pickingMode = PickingMode.Ignore, name = "plan-hints" };
                _ticksBar.Add(_hints);   // dicas embaixo: a barra é presa no rodapé e cresce para cima
                _ticksBar.schedule.Execute(FadeRowFlashes).Every(120);
                _ticksBar.schedule.Execute(StepPushAnims).Every(16);
                _ticksBar.schedule.Execute(StepDraftAnims).Every(16);    // fantasmas/entrada dos rascunhos (2026-12-06)
                _ticksBar.schedule.Execute(PulseDraftRows).Every(120);   // pulso "pensando" por classe USS (2026-12-06)
            }
            SetPlanEditorVisible(false);
            CancelPendingTip();   // o bloco sob a dica vai ser refeito
            _ticksRows.Clear();
            _pushSteps.Clear();
            _draftSteps.Clear();
            _rowEls.Clear();
            var TB = Tuning.Get();
            var c = new RowCtx { TB = TB, playPhase = PlayheadPhase, mobile = MobileHUD.Active };
            PlayheadPhase = 0f;
            _segTouched.Clear();
            _rowRefs.Clear();
            _seqChips.Clear();
            int maxTicks = Mathf.Max(1, TB.maxQueueTicks);
            c.maxTicks = maxTicks;

            Unit planUnit = _lastUnit;
            // v2: planejando, a barra é só a SUA fileira — aparece mesmo com o plano vazio.
            bool planning = TimelinePlanning && planUnit != null && !planUnit.IsDead;
            c.planUnit = planUnit; c.planning = planning;
            if (_planSeq == null) _planSeq = new List<ActionType>();
            int planTotal = 0;
            if (planning)
            {
                for (int i = 0; i < _planSeq.Count; i++)
                    planTotal += (_planSched != null && i < _planSched.Count)
                               ? TickRules.Duration(planUnit, _planSched[i])
                               : TickRules.Duration(planUnit, _planSeq[i], false);
            }
            {
                // 2026-12-04 (feedback #81: "a barra resetava e ficava confuso do que já aconteceu"): o cabeçalho conta o
                // tick GLOBAL da batalha, que não volta a 1 a cada round; o round continua entre parênteses.
                _headBase = TimelinePlanning ? $"PLANEJANDO  •  ação {_tlTick + 1}" : $"RESOLVENDO  •  ação {_tlTick + 1}";   // 2026-12-05: sem round na barra, só o tick global
            }
            RefreshHeader();
            // ── Régua do round (2026-11-15): os ticks deste round (1..R) e os do próximo, com uma linha no meio.
            // Fica claro quando o round acaba: o que passa da linha cai no próximo round.
            int R = Mathf.Max(1, TB.ticksPerRound);
            bool casc = !TimelinePlanning && RoundManager.CascadeInProgress;   // cascata: uma linha por unidade, só as ações do plano
            int cols = casc ? R : R + Mathf.Clamp(TB.tickBarNextRoundTicks, 0, R);   // só um pedaço do próximo round: blocos legíveis
            // Planejando: só as ações deste round; as do próximo aparecem à medida que o SEU plano atravessa a linha.
            if (TimelinePlanning && !casc)
                cols = Mathf.Clamp(planning ? planUnit.carriedTicks + planTotal : R, R, R * 2);
            // Anima só no planejamento (bloco entrando/ficando mais caro empurra os outros). Durante o tick a barra
            // se reorganiza a cada tick e a animação deixaria os blocos fora da régua por um instante.
            _growSeconds = TimelinePlanning ? Mathf.Max(0f, TB.tickBarPushAnimSeconds) : 0f;
            bool planPhase = TimelinePlanning;
            int inRound = ((_tlTick % R) + R) % R;
            // Planejando, a fila começa no 1º tick do round. Resolvendo, _tlTick já avançou (LogTimeline vem depois
            // do AdvanceGlobalTick): inRound é o próximo tick a rodar e a fila começa nele.
            int start = planPhase ? 0 : inRound;
            int nowCol = casc ? -1 : start;
            c.R = R; c.casc = casc; c.cols = cols; c.flagCross = TB.tickBarFlagRoundCrossing; c.planPhase = planPhase;
            c.inRound = inRound; c.start = start; c.nowCol = nowCol;
            var ruler = new VisualElement { pickingMode = PickingMode.Ignore, name = "ticks-ruler" };
            ruler.style.flexDirection = FlexDirection.Row; ruler.style.marginBottom = 2;
            var rpad = new Label("") { pickingMode = PickingMode.Ignore };
            NameColumn(rpad);   // 2026-12-06: mesma coluna de nome (em %) da régua e de todas as fileiras
            rpad.style.fontSize = Fb(11); rpad.style.unityTextAlign = TextAnchor.MiddleLeft;
            rpad.style.color = new Color(0.725f, 0.663f, 0.541f);
            ruler.Add(rpad);
            var rtrack = new VisualElement { pickingMode = PickingMode.Ignore, name = "ticks-ruler-track" };
            rtrack.style.flexDirection = FlexDirection.Row; rtrack.style.flexGrow = 1; rtrack.style.position = Position.Relative;
            // Faixa clara atrás dos números (2026-11-15): sobre o pergaminho eles ficavam pequenos e apagados.
            rtrack.style.backgroundColor = new Color(0.173f, 0.118f, 0.063f, 0.95f);   // tema grafite
            rtrack.style.borderTopLeftRadius = rtrack.style.borderTopRightRadius = rtrack.style.borderBottomLeftRadius = rtrack.style.borderBottomRightRadius = 3;
            for (int k = 0; k < cols; k++)
            {
                bool next = k >= R, past = k < nowCol, now = k == nowCol && !planPhase;
                string colName = planPhase && !casc ? (next ? $"↷ {k - R + 1}" : (Phone ? $"{k + 1}" : $"AÇÃO {k + 1}")) : (casc ? k + 1 : _tlTick - inRound + k + 1).ToString();
                var rl = new Label(colName) { pickingMode = PickingMode.Ignore };   // tick global (sem "próx")
                rl.style.flexGrow = 1; rl.style.flexBasis = 0; rl.style.fontSize = Fb(16); rl.style.height = MobileHUD.Active ? 28 : 30;
                rl.style.unityTextAlign = TextAnchor.MiddleCenter; rl.style.marginRight = 0;
                rl.style.color = now ? new Color(0.11f, 0.08f, 0.03f) : next ? new Color(0.725f, 0.663f, 0.541f) : past ? new Color(0.45f, 0.48f, 0.46f) : new Color(0.965f, 0.906f, 0.761f);
                rl.style.unityFontStyleAndWeight = FontStyle.Bold;
                if (now) { rl.style.backgroundColor = new Color(0.788f, 0.643f, 0.361f, 1f); rl.style.borderTopLeftRadius = rl.style.borderTopRightRadius = 3; }
                rl.style.borderBottomWidth = now ? 2 : 1;
                rl.style.borderBottomColor = next ? new Color(0.490f, 0.388f, 0.216f) : new Color(0.365f, 0.286f, 0.161f);
                rtrack.Add(rl);
            }
            if (planPhase && !casc && cols > R) rtrack.Add(RoundDivider(R, cols));
            ruler.Add(rtrack);
            // No celular a régua some no planejamento: a doca cobria o campo (2026-12-14).
            if (Phone && planPhase) ruler.style.display = DisplayStyle.None;
            _ticksRows.Add(ruler);

            BuildPlanHints(planning ? planUnit : null);
            UpdatePreviewLine(planning ? planUnit : null);

            // Quem é "eu" e quem é aliado: aliados mostram a fila inteira sempre (2026-11-15).
            Unit meRef = null;
            foreach (var o in _tlUnits) if (o != null && !o.IsDead && _tlIsMine != null && _tlIsMine(o)) { meRef = o; break; }
            if (meRef == null) meRef = planUnit;
            c.meRef = meRef;

            // Visão arcana (2026-12-06): resolvendo, foresightRounds revela as filas de todos; planejando, a visão do
            // planejamento (foresightPlans) mostra os rascunhos ao vivo (feras pensando e outros jogadores).
            bool reveal = false, planSight = false;
            foreach (var o in _tlUnits)
            {
                if (o == null || o.IsDead || !IsMineRow(o)) continue;
                if (o.foresightRounds > 0) reveal = true;
                if (o.HasPlanningVision) planSight = true;
            }
            c.visionAll = reveal && TB.visionRevealsAllQueues;     // opção da sala
            c.visionPlan = planSight && TB.visionShowsPlanning;

            // Ameaças: ataques inimigos em unidades suas — só os que você enxerga (a ação atual, ou tudo com visão).
            c.threats = new List<(Unit target, int endTick, Unit by)>();
            foreach (var o in _tlUnits)
            {
                if (o == null || o.IsDead || IsMineRow(o) || IsAllyRow(o, c)) continue;
                int at = 0, qi = 0;
                foreach (var q in o.queue)
                {
                    at += q.Remaining;
                    if ((qi == 0 || c.visionAll) && q.Type == ActionType.Attack && q.Attack.TargetUnit != null && IsMineRow(q.Attack.TargetUnit))
                        c.threats.Add((q.Attack.TargetUnit, at, o));
                    qi++;
                }
            }

            // Conjunto de fileiras de rascunho fixo no começo do planejamento (placeholders): rascunho chegando não
            // empurra a SUA fileira para baixo do dedo.
            if (planPhase && !_draftRowSetValid) BuildDraftRowSet(c);

            int hiddenEnemies = PickIntelRows(c);

            var rowUnits = new List<Unit>(_tlUnits);
            if (casc) rowUnits.Sort((a, b) => (a.initiativeRank < 0 ? 999 : a.initiativeRank).CompareTo(b.initiativeRank < 0 ? 999 : b.initiativeRank));
            // Ordem (2026-12-06): fileiras de visão em cima (compactas, com limite), as outras no meio e a fileira do
            // plano SEMPRE embaixo, junto da barra de ações, seja qual for o id.
            var draftUnits = new List<Unit>(); var otherUnits = new List<Unit>(); Unit planRowUnit = null;
            foreach (var u in rowUnits)
            {
                if (!RowKindFor(u, c, out var kind)) continue;
                if (kind == RowKind.Plan) planRowUnit = u;
                else if (kind == RowKind.Draft) draftUnits.Add(u);
                else otherUnits.Add(u);
            }
            _draftHidden.Clear();
            int cap = Mathf.Max(1, TB.visionMaxRows);
            if (c.mobile) cap = Mathf.Min(cap, 4);
            if (draftUnits.Count > cap)
            {
                var names = new List<string>();
                for (int i = cap - 1; i < draftUnits.Count; i++) { _draftHidden.Add(UnitRegistry.GetId(draftUnits[i])); names.Add(draftUnits[i].unitName); }
                draftUnits.RemoveRange(cap - 1, draftUnits.Count - (cap - 1));
                foreach (var u in draftUnits) AddBuiltRow(u, c);
                _ticksRows.Add(DraftSummaryRow(names));
            }
            else foreach (var u in draftUnits) AddBuiltRow(u, c);
            if (hiddenEnemies > 0 && !Phone) _ticksRows.Add(HiddenEnemiesRow(hiddenEnemies));
            // Muita gente em ação (2026-12-24, batalha dos exércitos): a lista não pode cobrir o campo. Aliados primeiro, depois a iniciativa.
            int rowsMax = c.mobile ? 4 : MaxOtherRows, over = otherUnits.Count - rowsMax;
            if (over > 0)
            {
                var keep = otherUnits.FindAll(u => IsMineRow(u) || IsAllyRow(u, c));
                foreach (var u in otherUnits) { if (keep.Count >= rowsMax) break; if (!keep.Contains(u)) keep.Add(u); }
                over = otherUnits.Count - keep.Count;
                otherUnits = otherUnits.FindAll(keep.Contains);
            }
            foreach (var u in otherUnits) AddBuiltRow(u, c);
            if (over > 0)
            {
                var more = new Label($"+{over} em ação") { pickingMode = PickingMode.Ignore, name = "tick-more" };
                more.style.fontSize = Fb(13); more.style.color = new Color(0.725f, 0.663f, 0.541f); more.style.marginBottom = 2;
                _ticksRows.Add(more);
            }
            if (planRowUnit != null) AddBuiltRow(planRowUnit, c);
            _rowCtx = c;
            // Mudou o número de fileiras: o menu do bloco ficou ancorado na altura antiga e cobriria as fileiras novas.
            int rowCount = _ticksRows.childCount;
            if (_lastRowCount >= 0 && rowCount != _lastRowCount && _incPopup != null) CloseIncrementPopup();
            _lastRowCount = rowCount;
            // Esquece larguras de blocos que não existem mais (outro round, outra unidade, ordem mudada).
            if (_segGrow.Count > _segTouched.Count)
            {
                var drop = new List<string>();
                foreach (var k in _segGrow.Keys) if (!_segTouched.Contains(k)) drop.Add(k);
                foreach (var k in drop) _segGrow.Remove(k);
            }
        }

        private const int MaxOtherRows = 8;
        private readonly HashSet<Unit> _intelUnits = new HashSet<Unit>();

        /// <summary>Escolhe os inimigos mais próximos sem rascunho à vista. Devolve quantos ficaram de fora.</summary>
        private int PickIntelRows(RowCtx c)
        {
            _intelUnits.Clear();
            if (!c.planning || ShowsOthers) return 0;
            var me = c.planUnit;
            var enemies = _tlUnits.FindAll(o => o != null && !o.IsDead && o.IsHostileTo(me) && !ShowDraft(o, c));
            int Gap(Unit o) => GridManager.FootprintGap(me.anchor, me.stats.Footprint, o.anchor, o.stats.Footprint);
            enemies.Sort((a, b) => Gap(a) != Gap(b) ? Gap(a).CompareTo(Gap(b)) : UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            int cap = Mathf.Max(0, c.TB.tickBarPlanEnemyRows);
            for (int i = 0; i < enemies.Count && i < cap; i++) _intelUnits.Add(enemies[i]);
            return Mathf.Max(0, enemies.Count - cap);
        }

        private VisualElement HiddenEnemiesRow(int count)
        {
            var l = new Label($"+{count} {(count == 1 ? "inimigo mais longe" : "inimigos mais longe")}") { pickingMode = PickingMode.Ignore };
            l.style.fontSize = Fb(13); l.style.color = new Color(0.725f, 0.663f, 0.541f); l.style.marginBottom = 2;
            return l;
        }

        /// <summary>Fileira de um inimigo ao planejar: o que já se sabe e "?" no resto.</summary>
        private void BuildIntelTrack(Unit u, RowCtx c, VisualElement track)
        {
            foreach (var step in EnemyIntel.KnownSteps(u, c.cols, c.TB.tickBarEnemyCurrentAction, c.visionAll))
            {
                if (!step.Known)
                {
                    var hid = MakeSegment(1, new Color(0.220f, 0.161f, 0.086f), "?", false);
                    hid.pickingMode = PickingMode.Position;
                    AttachButtonTooltip(hid, "Você ainda não sabe o que ele vai fazer aqui.");
                    track.Add(hid);
                    continue;
                }
                bool atMe = step.Target != null && step.Target == c.planUnit;
                string caption = step.IsReaction ? "Reação" : step.IsLost ? "Perdido" : PlanCaption(step.Type, false, 0, step.Spell, null);
                if (step.Target != null) caption += " · " + (atMe ? "você" : step.Target.unitName);
                var color = step.IsReaction ? TlReact : step.IsLost ? TlLost
                          : atMe ? new Color(0.72f, 0.20f, 0.18f) : SegColor(step.Type, false, step.Spell);
                var seg = MakeSegment(step.Ticks, color, "", true);
                Iconize(seg, step.Ticks, null, step.IsReaction ? "dodge" : step.IsLost ? "x" : IconFor(step.Type, step.Spell), false,
                        false, caption);
                seg.pickingMode = PickingMode.Position;
                AttachButtonTooltip(seg, $"{u.unitName}: {caption} ({step.Ticks} {(step.Ticks == 1 ? "ação" : "ações")})");
                track.Add(seg);
            }
        }

        private void AddBuiltRow(Unit u, RowCtx c)
        {
            var row = BuildRow(u, c);
            if (row != null) _ticksRows.Add(row);
        }

        // ── Fileiras (2026-12-06, refatoração p/ rascunhos ao vivo): a barra inteira e UMA fileira sozinha
        // (RebuildDraftRow) montam com o mesmo BuildRow e o mesmo contexto. ──

        /// <summary>Largura da coluna de nomes, em % da barra: régua e TODAS as fileiras usam este valor (num lugar só).</summary>
        private const float NameColPct = 16f;

        private static void NameColumn(VisualElement e)
        {
            e.AddToClassList("bh-tick-name");
            e.style.width = Length.Percent(NameColPct);
            e.style.minWidth = 0; e.style.flexShrink = 0; e.style.flexGrow = 0;
            // Label tem margem/borda/padding do tema (a régua usa Label, as fileiras usam VisualElement): zera p/ a faixa alinhar com a régua.
            e.style.marginLeft = e.style.marginRight = 0; e.style.paddingLeft = e.style.paddingRight = 0;
            e.style.borderLeftWidth = e.style.borderRightWidth = 0;
        }

        private enum RowKind { Normal, Plan, Draft, Intel }

        /// <summary>Tudo que uma fileira precisa saber da barra (o mesmo para a montagem inteira e a de uma fileira só).</summary>
        private sealed class RowCtx
        {
            public GameTuning TB;
            public int cols, R, start, nowCol, inRound, maxTicks;
            public bool flagCross, planPhase, planning, casc, visionAll, visionPlan, mobile;
            public float playPhase;
            public Unit planUnit, meRef;
            public List<(Unit target, int endTick, Unit by)> threats;
        }
        private RowCtx _rowCtx;
        private readonly Dictionary<uint, VisualElement> _rowEls = new Dictionary<uint, VisualElement>();
        private int _lastRowCount = -1;

        /// <summary>A unidade é deste jogador? (Visão arcana no campo)</summary>
        public bool IsMine(Unit o) => IsMineRow(o);
        /// <summary>O rascunho que chegou desta unidade. null = nada (ainda).</summary>
        public PlanDraft DraftOf(Unit u) => u != null && _drafts.TryGetValue(UnitRegistry.GetId(u), out var d) ? d : null;
        private bool IsMineRow(Unit o) => _tlIsMine != null && o != null && _tlIsMine(o);
        private bool IsAllyRow(Unit o, RowCtx c) =>
            c.TB.tickBarShowAllies && o != null && !IsMineRow(o) && c.meRef != null && o != c.meRef && !o.IsHostileTo(c.meRef);

        /// <summary>A unidade ganha fileira? E de que tipo (plano, rascunho/visão, fila).</summary>
        private bool RowKindFor(Unit u, RowCtx c, out RowKind kind)
        {
            kind = RowKind.Normal;
            if (u == null || u.IsDead) return false;
            if (c.planning && u == c.planUnit) { kind = RowKind.Plan; return true; }
            bool mine = IsMineRow(u), ally = IsAllyRow(u, c);
            if (c.planPhase)
            {
                // v2: planejando, só a sua fileira e as de rascunho (Visão arcana). Esc mostra as filas, NUNCA rascunhos.
                if (ShowDraft(u, c)) { kind = RowKind.Draft; return true; }
                if (ShowsOthers) return true;
                if (c.planning && _intelUnits.Contains(u)) { kind = RowKind.Intel; return true; }
                return false;
            }
            // 2026-12-04 (feedback: "mostrar só as relevantes"): fora do planejamento, inimigo sem nenhuma ação na fila
            // não ocupa linha. Suas unidades e aliados continuam sempre visíveis.
            if (!mine && !ally && u.queue.Count == 0 && !ShowsOthers) return false;
            bool enemy = !mine && !ally;
            if (enemy && !c.visionAll && !c.TB.tickBarEnemyCurrentAction && !ShowsOthers) return false;
            return true;
        }

        /// <summary>
        /// Fileira de uma unidade (2026-12-06: corpo do antigo laço de RebuildTickRowsNow). Null = não aparece.
        /// </summary>
        private VisualElement BuildRow(Unit u, RowCtx c)
        {
            if (!RowKindFor(u, c, out var kind)) return null;
            var TB = c.TB;
            int cols = c.cols, R = c.R, start = c.start, nowCol = c.nowCol, inRound = c.inRound;
            bool casc = c.casc, planPhase = c.planPhase, flagCross = c.flagCross, visionAll = c.visionAll;
            Unit planUnit = c.planUnit;
            var threats = c.threats;
            bool mine = IsMineRow(u);
            bool ally = IsAllyRow(u, c);
            bool isPlanRow = kind == RowKind.Plan;
            bool draftRow = kind == RowKind.Draft;
            bool enemy = !mine && !ally && !isPlanRow;
            bool fullView = mine || ally || isPlanRow || visionAll;
            uint uidN = UnitRegistry.GetId(u);
            string uid = uidN.ToString();
            _rowRefs.Remove(u);
            PlanDraft draft = null;
            if (draftRow) _drafts.TryGetValue(uidN, out draft);

            var row = new VisualElement { pickingMode = PickingMode.Ignore, name = "tick-row" };
            row.AddToClassList("bh-tick-row");
            row.style.flexDirection = FlexDirection.Row; row.style.alignItems = Align.Stretch;
            row.style.marginBottom = draftRow ? 2 : 3;

            var nameCol = new VisualElement { pickingMode = PickingMode.Ignore, name = "tick-name" };
            NameColumn(nameCol);
            nameCol.style.flexDirection = FlexDirection.Row; nameCol.style.alignItems = Align.Center; nameCol.style.overflow = Overflow.Hidden;
            // 👁 = enxerga o que os outros planejam (Visão arcana), feras incluídas — sinal de justiça (2026-12-06).
            bool eye = (visionAll && enemy) || u.HasPlanningVision;
            var name = new Label((eye ? "👁 " : "") + (casc && u.initiativeRank >= 0 ? $"{u.initiativeRank + 1}º " : "") + (isPlanRow ? "Você" : u.unitName)) { pickingMode = PickingMode.Ignore, name = "tick-unit-name" };
            name.style.fontSize = Fb(draftRow ? 13 : 16); name.style.overflow = Overflow.Hidden; name.style.flexShrink = 1; name.style.flexGrow = 1;
            name.style.whiteSpace = WhiteSpace.NoWrap; name.style.textOverflow = TextOverflow.Ellipsis;
            name.style.unityTextAlign = TextAnchor.MiddleLeft;
            // v2 (tema grafite): você em dourado, aliado em verde-água, inimigo em vermelho claro.
            name.style.color = enemy ? new Color(1f, 0.45f, 0.42f) : (mine || isPlanRow) ? new Color(0.788f, 0.643f, 0.361f) : new Color(0.37f, 0.78f, 0.69f);
            name.style.unityFontStyleAndWeight = mine ? FontStyle.Bold : FontStyle.Normal;
            if (casc && u.initiativeWaiting) name.style.opacity = 0.55f;   // ainda espera a vez
            if (draftRow) DecorateDraftName(u, draft, nameCol, enemy);
            nameCol.Add(name);
            row.Add(nameCol);

            var track = new VisualElement { pickingMode = PickingMode.Ignore, name = "tick-track" };
            track.AddToClassList("bh-tick-track");
            track.style.flexDirection = FlexDirection.Row; track.style.flexGrow = 1;
            if (draftRow) track.AddToClassList("bh-tick-track--compact");
            if (isPlanRow) row.AddToClassList("bh-tick-row--plan");
            track.style.position = Position.Relative;
            int ustart = casc ? Mathf.Min(RoundManager.OwnTicksOf(u), R) : start;   // na cascata cada unidade tem o seu próprio andamento
            int used = ustart;          // coluna absoluta (0..cols) onde o próximo bloco começa
            int segN = 0;
            bool firstSeg = true;

            int roundStartTick = casc ? RoundManager.CascadeStartTick : _tlTick - inRound;
            var headQ = !planPhase && u.queue.Count > 0 ? u.queue[0] : null;
            bool pushedNow = headQ != null && headQ.PushedAtTick >= roundStartTick && headQ.PushedAtTick >= 0;
            int lostPast = pushedNow ? Mathf.Clamp(headQ.LostTicks, 0, ustart) : 0;
            if (ustart > 0)
            {   // Ticks que já passaram neste round.
                int pastN = ustart - lostPast;
                if (pastN > 0)
                {
                    var past = MakeSegment(pastN, new Color(0.80f, 0.74f, 0.62f, 0.25f), "", false);
                    past.style.borderTopWidth = past.style.borderBottomWidth = past.style.borderLeftWidth = past.style.borderRightWidth = 0;
                    track.Add(past);
                    AnimateGrow(past, uid + ":past", pastN, false);
                }
                if (lostPast > 0)
                {   // A reação jogou fora o que a ação já tinha feito: ela recomeça do zero.
                    var lostSeg = MakeSegment(lostPast, TlLost, "", false);
                    Iconize(lostSeg, lostPast, "Tempo perdido: a reação fez a ação recomeçar do zero.", "x");
                    Stripes(lostSeg, new Color(1f, 0.35f, 0.35f, 0.40f));
                    track.Add(lostSeg);
                    AnimateGrow(lostSeg, uid + ":lost", lostPast, false);
                }
            }
            // Onde as ações estavam antes da reação (contorno dourado claro): mostra que foram empurradas.
            // Bloco inserido na frente: a reação (1 tick) ou o atraso do golpe de oportunidade (DelayOneTick).
            bool inserted = pushedNow && (headQ.IsReaction || (headQ.IsLost && headQ.LostTicks == 0 && headQ.Duration == 1 && headQ.PushedAtTick >= 0));
            int pushShift = !pushedNow ? 0 : (inserted ? 1 : headQ.LostTicks);
            var ghosts = new List<(int col, int d, string icon)>();
            // Animação da reação (2026-12-05, desenho aprovado no canvas): o bloco surge por cima da fileira, espera,
            // desce e empurra o resto; o contorno de onde as ações estavam some devagar. O tempo é guardado por
            // empurrão, então a barra refeita no meio da animação continua de onde estava.
            float pushT0 = -1f;
            VisualElement[] insertTail = null;   // espaço do fim e cópia da reação: entram depois dos blocos
            if (pushedNow && headQ.PushedAtTick >= _tlTick - 1)
            {
                string ak = uid + "@" + headQ.PushedAtTick;
                if (!_pushAnimStart.TryGetValue(ak, out pushT0)) { pushT0 = Time.unscaledTime; _pushAnimStart[ak] = pushT0; }
                if (Time.unscaledTime - pushT0 > PushAnimTotal(inserted)) pushT0 = -1f;
            }

            // Coloca um bloco, marcando quando passa da linha do round (↷ = vai para o próximo round).
            VisualElement Put(VisualElement seg, int d, string key, bool enter)
            {
                int s0 = used, e0 = used + d;
                if (flagCross && e0 > R && s0 < cols)
                {
                    string why = s0 >= R ? "Fica inteira para o próximo round." : $"Começa neste round e termina no próximo (ação {e0 - R} dele).";
                    seg.tooltip = string.IsNullOrEmpty(seg.tooltip) ? why : seg.tooltip + "\n" + why;
                    CarryStripe(seg, d > 0 ? (float)(R - s0) / d : 0f);
                }
                track.Add(seg);
                AnimateGrow(seg, key, Mathf.Max(1, d), enter);
                used += d;
                segN++;
                return seg;
            }

            if (isPlanRow)
            {
                // Plano em edição: blocos clicáveis (mesmo clique de antes p/ golpe poderoso e passo rápido).
                Vector2Int prevPos = planUnit.PlanStartAnchor;
                int planUsed = 0;
                // O que veio do round anterior aparece primeiro, travado: o plano novo começa depois.
                if (planUnit.carriedTicks > 0)
                {
                    int cd = Mathf.Min(planUnit.carriedTicks, cols - used);
                    bool lostHead = planUnit.queue.Count > 0 && planUnit.queue[0].IsLost;
                    var carried = MakeSegment(cd, lostHead ? TlLost : TlReact, "", true);
                    Iconize(carried, cd, lostHead ? "Tempo perdido pela interrupção no round anterior." : "Custo da reação do round anterior: 1 ação.", lostHead ? "x" : "dodge");
                    if (lostHead) Stripes(carried, new Color(1f, 0.35f, 0.35f, 0.35f));
                    Put(carried, cd, uid + ":carried", false);
                    planUsed += cd;
                }
                for (int i = 0; i < _planSeq.Count && used < cols; i++)
                {
                    int idx = i;
                    bool bonus = _planSched != null && i < _planSched.Count && _planSched[i].IsBonus;
                    bool aimed = _planSched != null && i < _planSched.Count && _planSched[i].IsAimed;
                    int d = (_planSched != null && i < _planSched.Count) ? TickRules.Duration(planUnit, _planSched[i])
                                                                         : TickRules.Duration(planUnit, _planSeq[i], bonus);
                    int tiles = 0;
                    if (_planSeq[i] == ActionType.Move && _planSched != null && i < _planSched.Count && _planSched[i].Index < planUnit.plannedPath.Count)
                    {
                        var dest = planUnit.plannedPath[_planSched[i].Index];
                        tiles = Mathf.Max(Mathf.Abs(dest.x - prevPos.x), Mathf.Abs(dest.y - prevPos.y));
                        prevPos = dest;
                    }
                    SpellDef planSpell = (_planSeq[i] == ActionType.Spell && _planSched != null && i < _planSched.Count)
                                       ? TickRules.SpellOf(planUnit, _planSched[i]) : null;
                    Unit planTarget = null; string planName = null;
                    if (_planSched != null && i < _planSched.Count)
                    {
                        int ix = _planSched[i].Index;
                        if (_planSeq[i] == ActionType.Attack && ix >= 0 && ix < planUnit.plannedAttacks.Count) planTarget = planUnit.plannedAttacks[ix].TargetUnit;
                        else if (_planSeq[i] == ActionType.Spell && ix >= 0 && ix < planUnit.plannedSpells.Count) { planTarget = planUnit.plannedSpells[ix].TargetUnit; planName = planUnit.plannedSpells[ix].Name; }
                    }
                    string planText = planSpell != null ? SpellBlockText(planUnit, planSpell, planTarget, planName) : BlockText(planUnit, _planSeq[i], bonus, aimed, tiles, planTarget);
                    int dd = Mathf.Min(d, cols - used);
                    string warning = _planWarnings != null && i < _planWarnings.Count ? _planWarnings[i] : null;
                    var seg = MakeSegment(dd, warning != null ? Tuning.Get().planChipWarnColor : SegColor(_planSeq[i], bonus, planSpell), "", true);
                    bool carriedIn = _planSched != null && i < _planSched.Count && _planSched[i].Carried;
                    Iconize(seg, dd, (carriedIn ? "↷ Veio do round anterior. Toque para trocar, mover ou remover.\n" : "") + $"{idx + 1}. {planText} ({d} {(d == 1 ? "ação" : "ações")})",
                            IconFor(_planSeq[i], planSpell), bonus, _planSeq[i] == ActionType.Attack || _planSeq[i] == ActionType.Spell,
                            PlanCaption(_planSeq[i], bonus, tiles, planSpell, planTarget, planName));
                    if (_planBlocked != null && i < _planBlocked.Count && _planBlocked[i])
                        seg.Q<Label>(className: "bh-seg-name")?.AddToClassList("bh-seg-name--blocked");
                    if (carriedIn)
                    {
                        Outline(seg, new Color(0.788f, 0.643f, 0.361f), 2);
                        var cin = IconImage("round_next", 12); cin.style.position = Position.Absolute; cin.style.left = 2; cin.style.top = 2;
                        seg.Add(cin);
                    }
                    if (planSpell != null && !planSpell.IsPhysical)
                    {   // borda clara fina = interrompível (GDD-019 §9.1)
                        seg.style.borderTopWidth = seg.style.borderBottomWidth = 1;
                        seg.style.borderTopColor = seg.style.borderBottomColor = new Color(1f, 1f, 1f, 0.55f);
                        seg.tooltip = $"Interrompida se tomar ≥ {Mathf.CeilToInt(planUnit.stats.MaxHP * Tuning.Get().spellInterruptHpFraction)} de dano antes de terminar. A Mana é gasta mesmo assim.";
                    }
                    if (warning != null) seg.tooltip = $"{warning}\n{seg.tooltip}";
                    seg.pickingMode = PickingMode.Position;
                    {
                        bool aimOn = _planSched != null && i < _planSched.Count && _planSched[i].IsAimed;
                        bool pw = bonus, am = aimOn; var tp = _planSeq[i]; int cnt = _planSeq.Count;
                        var segRef = seg; bool locked = carriedIn;
                        // PointerDown (não ClickEvent): o bloco é refeito com frequência e o clique completo se perdia.
                        seg.RegisterCallback<PointerDownEvent>(ev =>
                        {
                            ev.StopPropagation();
                            if (_incPopup != null) { CloseIncrementPopup(); return; }
                            _selectedSeqIndex = idx;
                            // Mouse: arrastar reordena e soltar no lugar abre o menu. Toque: menu direto (como antes).
                            if (ev.pointerType == UnityEngine.UIElements.PointerType.mouse && ev.button == 0 && !locked)
                                BeginStepDrag(idx, ev.position, ev.pointerId, () => OpenBlockMenu(segRef, idx, tp, pw, am, cnt));
                            else OpenBlockMenu(segRef, idx, tp, pw, am, cnt);
                        });
                    }
                    if (!carriedIn)
                    {
                        var close = new Label("×") { name = "step-remove" };
                        close.AddToClassList("bh-seg-x");
                        close.RegisterCallback<PointerDownEvent>(ev =>
                        {
                            ev.StopPropagation();
                            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
                            CloseIncrementPopup();
                            OnIncrementPick?.Invoke(idx, 12);
                        });
                        seg.Add(close);
                        if (!MobileHUD.Active)
                        {
                            seg.Add(DragGrip());
                            seg.tooltip += "\nArraste para mudar a ordem.";
                        }
                    }
                    AttachButtonTooltip(seg, seg.tooltip);
                    seg.style.opacity = idx == _selectedSeqIndex ? 1f : 0.82f;
                    seg.RegisterCallback<PointerEnterEvent>(_ => OnPlanStepHover?.Invoke(idx));
                    seg.RegisterCallback<PointerLeaveEvent>(_ => OnPlanStepHover?.Invoke(-1));
                    ApplyLit(seg, idx == _litStep);
                    // Bloco novo entra crescendo do zero e empurra os outros; bloco que ficou mais caro cresce.
                    Put(seg, dd, $"plan:{uid}:{i}:{_planSeq[i]}", true);
                    _seqChips.Add(seg);
                    planUsed += d;
                }
                int planFree = Mathf.Max(0, c.maxTicks - planUsed);
                if (used < cols)
                {
                    var rest = MakeSegment(cols - used, TlEmpty, "", false);
                    rest.tooltip = planFree > 0 ? $"{planFree} {(planFree == 1 ? "ação" : "ações")} livre{(planFree == 1 ? "" : "s")} neste round." : "";
                    ((Label)rest.ElementAt(0)).style.color = new Color(0.55f, 0.62f, 0.80f);
                    int free = cols - used;
                    for (int k = 0; k < free; k++)
                    {
                        var cell = Overlay(k * 100f / free, (free - 1 - k) * 100f / free);
                        if (k > 0) { cell.style.borderLeftWidth = 1; cell.style.borderLeftColor = new Color(1f, 1f, 1f, 0.10f); }
                        var l = new Label(used + k < R ? "livre" : "") { pickingMode = PickingMode.Ignore };
                        l.AddToClassList("bh-seg-free");
                        cell.Add(l);
                        rest.Add(cell);
                    }
                    track.Add(rest);
                    AnimateGrow(rest, uid + ":rest", cols - used, false);
                    used = cols;
                }
            }
            else if (kind == RowKind.Intel) BuildIntelTrack(u, c, track);
            else if (draft != null)
            {
                // Visão arcana (2026-12-06): rascunho ao vivo (fera pensando / outro jogador montando o plano).
                // Só exibição: nada disso vem da Unit nem volta para ela.
                used = BuildDraftTrack(u, draft, c, track, row, uid, used, enemy);
            }
            else
            {
                // Fila comprometida (o que a unidade está fazendo e vai fazer).
                int qi = 0, qOff = 0;
                bool hiddenTail = false;
                foreach (var q in u.queue)
                {
                    bool fromPrev = planPhase && qOff < u.carriedTicks;   // começou (ou foi empurrada) no round anterior
                    qOff += Mathf.Max(0, q.Remaining);
                    if (used >= cols) break;
                    int d = Mathf.Min(q.Remaining, cols - used);
                    if (d <= 0) { qi++; continue; }
                    bool seen = fullView || qi == 0;   // sem visão, só a ação atual de um inimigo aparece
                    if (!seen) { hiddenTail = true; break; }
                    bool threat = false;
                    foreach (var th in threats) if (th.by == u && q.Type == ActionType.Attack && q.Attack.TargetUnit == th.target) threat = true;
                    SpellDef qSpell = q.Type == ActionType.Spell ? q.Spell.Def : null;
                    string label = qSpell != null ? SpellBlockText(u, qSpell, q.Spell.TargetUnit, q.Spell.Name)
                                 : BlockText(u, q.Type, q.IsBonus, q.IsAimed, 0, q.Type == ActionType.Attack ? q.Attack.TargetUnit : null);
                    if (threat && !mine) label = "⚠ " + label;
                    if (flagCross && fromPrev) label = "↷ " + label;   // veio do round anterior
                    bool colored = mine || ally || threat || visionAll;
                    var baseCol = q.IsReaction ? TlReact : q.IsLost ? TlLost
                                : threat && !mine ? new Color(0.72f, 0.20f, 0.18f) : colored ? SegColor(q.Type, q.IsBonus, qSpell) : TlWait;
                    var seg = MakeSegment(d, baseCol, label, mine || threat);
                    bool full = d >= q.Remaining;   // o fim do bloco está na barra (dá para marcar onde resolve)
                    if (q.IsReaction) Iconize(seg, d, "Reação: custou 1 ação e empurrou o resto da fila.", "dodge");
                    else if (q.IsLost) { Iconize(seg, d, "Tempo perdido: o resto da ação interrompida.", "x"); Stripes(seg, new Color(1f, 0.35f, 0.35f, 0.40f)); }
                    else Iconize(seg, d, label + $" ({q.Remaining} {(q.Remaining == 1 ? "ação" : "ações")})", IconFor(q.Type, qSpell), q.IsBonus,
                                 full && (q.Type == ActionType.Attack || q.Type == ActionType.Spell));
                    if (!planPhase && qi == 0) Outline(seg, new Color(0.788f, 0.643f, 0.361f), 2);   // ação acontecendo agora
                    else if (enemy && visionAll && qi > 0) Outline(seg, new Color(0.60f, 0.52f, 1f), 1);   // revelada pela Visão
                    bool isInserted = qi == 0 && inserted;
                    if (pushT0 >= 0f && !isInserted && q.PushedAtTick == headQ.PushedAtTick && !(qi == 0 && q.LostTicks > 0))
                        ghosts.Add((used - pushShift, d, IconFor(q.Type, qSpell)));
                    if (threat && !mine) ((Label)seg.ElementAt(0)).style.color = new Color(1f, 0.82f, 0.80f);
                    if (enemy && !visionAll) seg.tooltip = "Ação que este inimigo está fazendo agora. O resto da fila dele fica escondido (Visão arcana revela).";
                    Put(seg, d, $"{uid}:q{qi}:{q.Type}", false);
                    if (isInserted && pushT0 >= 0f) insertTail = AnimateInsert(seg, q, used - d, cols, pushT0);   // depois do Put: a largura é da animação
                    if (firstSeg && mine && u == _windowUnit && q.Type == ActionType.Attack)
                    {
                        seg.pickingMode = PickingMode.Position;
                        var segRef = seg; var wu = u;
                        seg.style.borderTopColor = seg.style.borderBottomColor = seg.style.borderLeftColor = seg.style.borderRightColor = new Color(1f, 0.9f, 0.5f);
                        ((Label)seg.ElementAt(0)).text = label + "  ▾";
                        seg.RegisterCallback<PointerDownEvent>(ev =>
                        {
                            ev.StopPropagation();
                            if (_incPopup != null) { CloseIncrementPopup(); return; }
                            OpenIncrementPopup(segRef, "Incrementar o próximo ataque", wu.queue.Count > 0 && wu.queue[0].IsBonus,
                                wu.queue.Count > 0 && wu.queue[0].IsAimed, wu.CanIncrementNext(0), wu.CanIncrementNext(1),
                                k => _windowPick?.Invoke(k));
                        });
                    }
                    if (firstSeg)
                    {
                        _rowRefs[u] = new RowRef { seg = seg, label = (Label)seg.ElementAt(0), defaultText = ((Label)seg.ElementAt(0)).text, baseColor = baseCol };
                        firstSeg = false;
                    }
                    qi++;
                }
                if (hiddenTail && used < cols)
                {   // O resto da fila de um inimigo: existe, mas não dá para ver o quê.
                    int left = 0; int k2 = 0;
                    foreach (var q in u.queue) { if (k2++ >= qi) left += q.Remaining; }
                    int d = Mathf.Min(Mathf.Max(1, left), cols - used);
                    var hid = MakeSegment(d, new Color(0.220f, 0.161f, 0.086f), "?", false);
                    hid.style.opacity = 0.6f;
                    hid.tooltip = "Fila escondida. Com Visão arcana você vê as ações de todas as unidades.";
                    Put(hid, d, uid + ":hidden", false);
                }

                if (used < cols)
                {
                    // Fileira de rascunho sem rascunho ainda (placeholder): a fera ainda pensa / o jogador não começou.
                    bool deciding = !u.IsBusy && !draftRow;
                    string restText = draftRow ? DraftPlaceholderText(u) : deciding ? (planPhase ? "decide agora" : "livre") : "";
                    var rest = MakeSegment(cols - used, TlEmpty, restText, false);
                    if (deciding || draftRow)
                    {
                        var l = (Label)rest.ElementAt(0);
                        l.style.color = draftRow ? new Color(0.72f, 0.66f, 1f) : new Color(0.52f, 0.90f, 0.60f);
                        if (draftRow) l.style.fontSize = Fb(13);
                        if (firstSeg && deciding) _rowRefs[u] = new RowRef { seg = rest, label = l, defaultText = restText, baseColor = TlEmpty };
                    }
                    track.Add(rest);
                    AnimateGrow(rest, uid + ":rest", cols - used, false);
                    used = cols;
                }
                if (draftRow) MarkDraftRowState(row, u, null);
            }

            if (insertTail != null) foreach (var el in insertTail) track.Add(el);
            foreach (var g in ghosts)
            {
                if (g.col < ustart || g.col >= cols) continue;
                var gh = new VisualElement { pickingMode = PickingMode.Ignore };
                gh.style.position = Position.Absolute; gh.style.top = 2; gh.style.bottom = 2;
                gh.style.left = Length.Percent(g.col * 100f / cols); gh.style.width = Length.Percent(Mathf.Min(g.d, cols - g.col) * 100f / cols);
                Outline(gh, new Color(0.788f, 0.643f, 0.361f, 0.55f), 1);
                gh.style.borderTopLeftRadius = gh.style.borderTopRightRadius = gh.style.borderBottomLeftRadius = gh.style.borderBottomRightRadius = 4;
                gh.style.alignItems = Align.Center; gh.style.justifyContent = Justify.Center;
                var gi = IconImage(g.icon, 16); gi.style.opacity = 0.3f; gh.Add(gi);
                track.Add(gh);   // por cima dos blocos: some em seguida, então pode cobrir
                FadeGhost(gh, pushT0, inserted);
            }
            if (!planPhase) track.Add(Playhead(casc ? (u.initiativeWaiting ? 0 : Mathf.Min(ustart, cols - 1)) : nowCol, cols, c.playPhase));
            if (mine)
                foreach (var th in threats)
                {
                    int col = ustart + th.endTick;
                    if (th.target != u || col > cols) continue;
                    var mark = new VisualElement { pickingMode = PickingMode.Ignore };
                    mark.style.position = Position.Absolute; mark.style.top = 0; mark.style.bottom = 0;
                    mark.style.left = Length.Percent(col * 100f / cols); mark.style.width = 3;
                    mark.style.marginLeft = -3; mark.style.backgroundColor = new Color(1f, 0.38f, 0.33f);
                    // Etiqueta legível: quem ataca e que o golpe chega neste tick.
                    string who = th.by != null ? th.by.unitName : "inimigo";
                    if (who.Length > 9) who = who.Substring(0, 8) + "…";
                    var ml = new Label($"⚠ {who} acerta") { pickingMode = PickingMode.Ignore };
                    ml.style.position = Position.Absolute; ml.style.bottom = 2; ml.style.left = 4; ml.style.fontSize = Fb(11);   // embaixo: em cima fica o ×
                    ml.style.whiteSpace = WhiteSpace.NoWrap;
                    ml.style.color = new Color(1f, 0.90f, 0.88f); ml.style.unityFontStyleAndWeight = FontStyle.Bold;
                    ml.style.backgroundColor = new Color(0.62f, 0.16f, 0.14f, 0.95f);
                    ml.style.paddingLeft = ml.style.paddingRight = 4; ml.style.paddingTop = ml.style.paddingBottom = 1;
                    ml.style.borderTopLeftRadius = ml.style.borderBottomLeftRadius = ml.style.borderTopRightRadius = ml.style.borderBottomRightRadius = 3;
                    mark.Add(ml);
                    track.Add(mark);
                }
            // Na sua fileira, o bloco que atravessa já vem listrado: a linha por cima só riscaria o nome dele.
            if (planPhase && !casc && cols > R && !isPlanRow)
                track.Add(RoundDivider(R, cols));
            row.Add(track);
            if (Phone && planPhase && !isPlanRow)
            {   // Fileiras dos outros em tamanho de linha fina; a sua continua grande o bastante para o dedo.
                row.AddToClassList("bh-tick-row--other");
                name.style.fontSize = 13;
                track.Query<Label>().ForEach(l => l.style.fontSize = 12);
                row.style.marginBottom = 1;
            }
            _rowEls[uidN] = row;
            ApplyRowEvent(u);
            return row;
        }

        /// <summary>A linha planejando ou resolvendo? (a régua começa no 1º tick do round ao planejar)</summary>
        public bool TimelinePlanning
        {
            get => _timelinePlanning;
            set { if (value && !_timelinePlanning) _draftRowSetValid = false; _timelinePlanning = value; }   // planejamento novo: refaz o conjunto fixo de fileiras de rascunho
        }
        private bool _timelinePlanning;

        private static readonly List<StylePropertyName> LeftProp = new List<StylePropertyName> { new StylePropertyName("left") };
        private static readonly List<EasingFunction> LinearEase = new List<EasingFunction> { new EasingFunction(EasingMode.Linear) };

        /// <summary>
        /// Cabeça de leitura (v2): desliza sem parar pela coluna do tick que está rodando, do começo ao fim dele,
        /// no tempo do tick. A barra é refeita a cada tick, então a próxima continua de onde esta parou.
        /// </summary>
        private static VisualElement Playhead(int col, int cols, float phase = 0f)
        {
            var ph = new VisualElement { pickingMode = PickingMode.Ignore, name = "playhead" };
            ph.style.position = Position.Absolute; ph.style.top = -2; ph.style.bottom = -2; ph.style.width = 2; ph.style.marginLeft = -1;
            ph.style.backgroundColor = new Color(1f, 0.84f, 0.55f);
            phase = Mathf.Clamp01(phase);   // barra refeita no meio do tick (reação): a cabeça continua de onde estava
            float from = Mathf.Clamp(col + phase, 0, cols) * 100f / cols, to = Mathf.Clamp(col + 1, 0, cols) * 100f / cols;
            ph.style.left = Length.Percent(from);
            float secs = Mathf.Max(0.05f, Tuning.Get().tickDuration * (1f - phase));
            ph.style.transitionProperty = LeftProp;
            ph.style.transitionDuration = new List<TimeValue> { new TimeValue(secs, TimeUnit.Second) };
            ph.style.transitionTimingFunction = LinearEase;
            ph.schedule.Execute(() => ph.style.left = Length.Percent(to)).StartingIn(16);
            return ph;
        }

        // ── Reação empurrando a fila (2026-12-05) ──
        private readonly Dictionary<string, float> _pushAnimStart = new Dictionary<string, float>();
        private readonly List<System.Action> _pushSteps = new List<System.Action>();
        /// <summary>Quanto do tick já passou quando a barra é refeita no meio dele (0 = começo). Só a cabeça de leitura usa.</summary>
        public float PlayheadPhase { get; set; }

        private static float PushAnimTotal(bool inserted)
        {
            var T = Tuning.Get();
            float hover = inserted ? Mathf.Max(0f, T.tickBarReactHoverSeconds) : 0f;
            return hover + Mathf.Max(T.tickBarReactSlideSeconds, T.tickBarReactGhostSeconds) + 0.1f;
        }

        private static float EaseOut(float x) { x = Mathf.Clamp01(x); float j = 1f - x; return 1f - j * j * j; }

        /// <summary>
        /// Bloco inserido na frente da fila: uma cópia surge por cima da fileira na coluna dele, espera e desce.
        /// Enquanto desce, o bloco de verdade cresce de 0 a 1 tick (empurra os outros) e um espaço no fim encolhe
        /// de 1 a 0, para a soma dos blocos não mudar e a régua ficar alinhada.
        /// </summary>
        private VisualElement[] AnimateInsert(VisualElement seg, QueuedAction q, int col, int cols, float t0)
        {
            var T = Tuning.Get();
            float hover = Mathf.Max(0f, T.tickBarReactHoverSeconds), slide = Mathf.Max(0.05f, T.tickBarReactSlideSeconds);
            if (hover <= 0.01f && T.tickBarReactSlideSeconds <= 0.01f) return null;   // animação desligada na sala
            var card = MakeSegment(1, q.IsReaction ? TlReact : TlLost, "", true);
            if (q.IsReaction) Iconize(card, 1, "", "dodge");
            else { Iconize(card, 1, "", "x"); Stripes(card, new Color(1f, 0.35f, 0.35f, 0.40f)); }
            card.name = "react-card";
            card.style.position = Position.Absolute; card.style.flexGrow = 0;
            card.style.left = Length.Percent(col * 100f / cols); card.style.width = Length.Percent(100f / cols);
            card.style.height = Length.Percent(100f);
            Outline(card, new Color(0.788f, 0.643f, 0.361f), 2);
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore, name = "react-spacer" };
            spacer.style.flexBasis = 0; spacer.style.flexShrink = 1;
            const float lift = 38f;   // altura da fileira + vão: o bloco fica logo acima dela
            System.Action step = () =>
            {
                float e = Time.unscaledTime - t0;
                float rise = EaseOut(e / 2.16f), s = EaseOut((e - hover) / slide);
                bool landed = e >= hover + slide;
                card.style.display = landed ? DisplayStyle.None : DisplayStyle.Flex;
                card.style.opacity = rise;
                card.style.scale = new Scale(new Vector3(0.85f + 0.15f * rise, 0.85f + 0.15f * rise, 1f));
                card.style.top = -lift * (1f - s) + 10f * (1f - rise);
                seg.style.flexGrow = s;
                seg.style.opacity = landed ? 1f : 0f;
                spacer.style.flexGrow = 1f - s;
            };
            step();
            _pushSteps.Add(step);
            return new[] { spacer, card };
        }

        /// <summary>Contorno de onde a ação estava: aparece quando a fila anda e some devagar.</summary>
        private void FadeGhost(VisualElement gh, float t0, bool inserted)
        {
            var T = Tuning.Get();
            float delay = inserted ? Mathf.Max(0f, T.tickBarReactHoverSeconds) : 0f, secs = Mathf.Max(0.05f, T.tickBarReactGhostSeconds);
            System.Action step = () =>
            {
                float g = (Time.unscaledTime - t0 - delay) / secs;
                gh.style.opacity = g < 0f ? 0f : g < 0.7f ? 0.95f - 0.35f * (g / 0.7f) : Mathf.Max(0f, 0.6f * (1f - (g - 0.7f) / 0.3f));
            };
            step();
            _pushSteps.Add(step);
        }

        private void StepPushAnims()
        {
            for (int i = 0; i < _pushSteps.Count; i++) _pushSteps[i]();
            if (_pushAnimStart.Count > 32)
            {   // esquece empurrões antigos
                var old = new List<string>();
                foreach (var kv in _pushAnimStart) if (Time.unscaledTime - kv.Value > 10f) old.Add(kv.Key);
                foreach (var k in old) _pushAnimStart.Remove(k);
            }
        }

        /// <summary>Linha vertical que separa este round do próximo na barra de ticks.</summary>
        private static VisualElement RoundDivider(int R, int cols)
        {
            var div = new VisualElement { pickingMode = PickingMode.Ignore, name = "round-divider" };
            div.style.position = Position.Absolute; div.style.top = -2; div.style.bottom = -2;
            div.style.left = Length.Percent(R * 100f / cols); div.style.width = 3; div.style.marginLeft = -2;
            div.style.backgroundColor = new Color(0.90f, 0.74f, 0.40f);   // dourado: aqui acaba o round
            div.style.borderTopLeftRadius = div.style.borderTopRightRadius = div.style.borderBottomLeftRadius = div.style.borderBottomRightRadius = 1;
            return div;
        }

        // ── Animação dos blocos (2026-11-15): cada bloco lembra a largura (em ticks) da última vez que apareceu.
        // Um bloco novo entra crescendo do zero e, como a barra é flex, empurra os outros para os ticks seguintes;
        // um bloco que ficou mais caro (golpe poderoso, incremento) cresce no lugar.
        private readonly Dictionary<string, float> _segGrow = new Dictionary<string, float>();
        private static readonly List<StylePropertyName> GrowProp = new List<StylePropertyName> { new StylePropertyName("flex-grow") };
        private float _growSeconds = 0.3f;   // opção da sala (tickBarPushAnimSeconds)
        private readonly HashSet<string> _segTouched = new HashSet<string>();
        private static readonly List<EasingFunction> GrowEase = new List<EasingFunction> { new EasingFunction(EasingMode.EaseOutCubic) };

        private void AnimateGrow(VisualElement seg, string key, float target, bool enterFromZero)
        {
            _segTouched.Add(key);
            float from = _segGrow.TryGetValue(key, out var f) ? f : (enterFromZero ? 0f : target);
            _segGrow[key] = target;
            if (_growSeconds <= 0.01f) from = target;   // animação desligada na sala
            seg.style.flexGrow = from;
            if (Mathf.Approximately(from, target)) return;
            seg.style.transitionProperty = GrowProp;
            seg.style.transitionDuration = new List<TimeValue> { new TimeValue(_growSeconds, TimeUnit.Second) };
            seg.style.transitionTimingFunction = GrowEase;
            // Um quadro depois: o bloco nasce na largura antiga e a transição leva até a nova.
            seg.schedule.Execute(() => seg.style.flexGrow = target).StartingIn(16);
        }

        // 2026-12-06: PredictPlan (BeastAI.Plan síncrono na HUD) removido — rodava a IA em Unit viva só nesta máquina.
        // Visão arcana agora mostra rascunhos (BattleHUD.Drafts.cs), que nunca tocam a Unit.

        private static int ExpectedDamage(Unit u, bool bonus, bool aimed) =>
            AttackResolver.PowerDamage(u, bonus, aimed ? Mathf.RoundToInt(u.stats.DEX * Tuning.Get().aimDexMultiplier) : 0);

        /// <summary>Texto de um bloco: ícone, nome e efeito (tiles que anda, dano esperado).</summary>
        // Blocos (2026-11-13): ícone + verbo + alvo. O dano previsto fica na janela de incremento e no hover.
        private static string BlockText(Unit u, ActionType t, bool bonus, bool aimed, int tiles, Unit target = null)
        {
            string on = target != null ? " " + target.unitName : "";
            switch (t)
            {
                case ActionType.Move:   return tiles > 0 ? $"→ Andar {tiles}" : bonus ? "→ Passo rápido" : "→ Andar";
                case ActionType.Attack: return $"{(bonus ? "◆" : "⚔")}{(aimed ? "◎" : "")} {(bonus ? "Golpear" : "Atacar")}{on}";
                case ActionType.Concentrate: return "✦ Concentrar";
                case ActionType.UseItem: return "⬢ Poção";
                default: return "… Esperar";
            }
        }

        /// <summary>Embaixo da fila, em âmbar: o motivo de cada passo com aviso. Como o round termina está no cartão.</summary>
        private void UpdatePreviewLine(Unit u)
        {
            if (_previewLine == null) return;
            var sb = new System.Text.StringBuilder();
            const int maxWarnings = 2;
            int shown = 0, more = 0;
            for (int i = 0; _planWarnings != null && i < _planWarnings.Count; i++)
            {
                if (string.IsNullOrEmpty(_planWarnings[i])) continue;
                if (shown == maxWarnings) { more++; continue; }
                if (sb.Length > 0) sb.Append('\n');
                sb.Append($"<size={Fs(19)}px><color=#ffaa46>Passo {i + 1}: {_planWarnings[i]}</color></size>");
                shown++;
            }
            if (more > 0) sb.Append($"<size={Fs(19)}px><color=#ffaa46>  (+{more})</color></size>");
            _previewLine.text = sb.ToString();
            _previewLine.style.display = u != null && sb.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Nome curto que vai dentro do bloco do plano.</summary>
        private static string PlanCaption(ActionType t, bool bonus, int tiles, SpellDef spell, Unit target, string name = null)
        {
            if (t == ActionType.Spell) return spell != null ? (name ?? spell.displayName) + (target != null ? " · " + target.unitName : "") : "Magia";
            switch (t)
            {
                case ActionType.Move:        return bonus ? "Passo rápido" : tiles > 0 ? $"Andar {tiles}" : "Andar";
                case ActionType.Attack:      return (bonus ? "Golpe forte" : "Atacar") + (target != null ? " · " + target.unitName : "");
                case ActionType.Concentrate: return "Concentrar";
                case ActionType.Breathe:     return "Respirar";
                case ActionType.UseItem:     return "Poção";
                default:                     return "Esperar";
            }
        }

        private static Color SegColor(ActionType t, bool bonus) =>
            bonus ? TlBonus : t == ActionType.Move ? TlMove : t == ActionType.Attack ? TlAttack
          : t == ActionType.Concentrate || t == ActionType.Spell ? TlConc : TlWait;

        /// <summary>Bloco de magia na cor do elemento principal (Física = cor do Físico). GDD-019 §6.</summary>
        private static Color SegColor(ActionType t, bool bonus, SpellDef spell)
        {
            if (t != ActionType.Spell || spell == null) return SegColor(t, bonus);
            var c = ElementInfo.Color(spell.PrimaryElement);
            return Color.Lerp(c, Color.black, 0.25f);
        }

        /// <summary>Glifo das magias na HUD. A fonte desenha ✦ como "+" (confunde com "+ 3 livres"); ◈ existe no mesmo bloco de ◆/◎.</summary>
        public const string SpellGlyph = "◈";

        private static string SpellBlockText(Unit u, SpellDef s, Unit target = null, string name = null)
        {
            if (s == null) return SpellGlyph + " Magia";
            return $"{SpellGlyph} {name ?? s.displayName}{(target != null ? " em " + target.unitName : "")}";
        }

        // ── Barra de ticks v2 (2026-11-30, protótipo aprovado): blocos só com ícone (o texto vai para o tooltip),
        // divisória por tick, a última casa marca onde a ação resolve, listras douradas no que passa para o
        // próximo round e listras vermelhas no tempo perdido.
        internal static string IconFor(ActionType t, SpellDef sp)
        {
            switch (t)
            {
                case ActionType.Move:        return "act_move";
                case ActionType.Attack:      return "act_attack";
                case ActionType.Concentrate: return "act_concentrate";
                case ActionType.Breathe:     return "act_breathe";
                case ActionType.UseItem:     return "act_concentrate";
                case ActionType.Spell:       return sp != null ? SpellIcon(sp.PrimaryElement) : "act_spell";
                default:                     return "act_wait";
            }
        }

        internal static VisualElement IconImage(string name, float size)
        {
            var im = new VisualElement { pickingMode = PickingMode.Ignore };
            im.style.width = size; im.style.height = size; im.style.flexShrink = 0;
            var tx = IconTex(name); if (tx != null) im.style.backgroundImage = new StyleBackground(tx);
            return im;
        }

        private static readonly Dictionary<int, Texture2D> _stripeTex = new Dictionary<int, Texture2D>();
        /// <summary>Listra diagonal 8×8 que se repete (UI Toolkit não tem gradiente).</summary>
        private static Texture2D StripeTex(Color c)
        {
            int key = ((Color32)c).GetHashCode();
            if (_stripeTex.TryGetValue(key, out var t) && t != null) return t;
            t = new Texture2D(8, 8, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            var clear = new Color(0, 0, 0, 0);
            for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) t.SetPixel(x, y, ((x + y) % 8) < 3 ? c : clear);
            t.Apply();
            _stripeTex[key] = t;
            return t;
        }

        private static VisualElement Overlay(float leftPct, float rightPct)
        {
            var o = new VisualElement { pickingMode = PickingMode.Ignore };
            o.style.position = Position.Absolute; o.style.top = 0; o.style.bottom = 0;
            o.style.left = Length.Percent(leftPct); o.style.right = Length.Percent(rightPct);
            return o;
        }

        private static void Stripes(VisualElement el, Color c)
        {
            el.style.backgroundImage = new StyleBackground(StripeTex(c));
            el.style.backgroundRepeat = new BackgroundRepeat(Repeat.Repeat, Repeat.Repeat);
            el.style.backgroundSize = new BackgroundSize(new Length(8, LengthUnit.Pixel), new Length(8, LengthUnit.Pixel));
        }

        /// <summary>
        /// Troca o texto do bloco por ícone: o ícone fica na 1ª casa (ao lado das divisórias, nunca em cima),
        /// uma divisória por tick e, em ataque/magia, a última casa clara com o impacto (é ali que resolve).
        /// </summary>
        private static void Iconize(VisualElement seg, int ticks, string tip, string icon, bool power = false, bool resolves = false, string caption = null)
        {
            ticks = Mathf.Max(1, ticks);
            if (seg.childCount > 0 && seg.ElementAt(0) is Label l) { l.text = ""; l.style.display = DisplayStyle.None; }
            if (!string.IsNullOrEmpty(tip)) seg.tooltip = string.IsNullOrEmpty(seg.tooltip) ? tip : tip + "\n" + seg.tooltip;
            for (int k = 1; k < ticks; k++)
            {
                var dv = new VisualElement { pickingMode = PickingMode.Ignore };
                dv.style.position = Position.Absolute; dv.style.top = 4; dv.style.bottom = 4; dv.style.width = 1;
                dv.style.left = Length.Percent(k * 100f / ticks); dv.style.backgroundColor = new Color(1f, 1f, 1f, 0.18f);
                seg.Add(dv);
            }
            if (resolves && caption == null)
            {
                var last = Overlay((ticks - 1) * 100f / ticks, 0f);
                last.style.backgroundColor = new Color(1f, 1f, 1f, 0.14f);
                var hit = IconImage("hit", 12); hit.style.position = Position.Absolute; hit.style.top = 2; hit.style.right = 3;
                last.Add(hit);
                seg.Add(last);
            }
            var box = Overlay(0f, caption != null ? 0f : 100f - 100f / ticks);   // com nome, usa o bloco inteiro
            box.style.flexDirection = FlexDirection.Row; box.style.alignItems = Align.Center; box.style.justifyContent = Justify.Center;
            if (!string.IsNullOrEmpty(icon)) box.Add(IconImage(icon, caption != null ? 28 : 20));
            if (caption != null)
            {
                var name = new Label(caption) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("bh-seg-name");
                name.style.color = seg.style.backgroundColor.value.grayscale > 0.6f
                                 ? new Color(0.102f, 0.071f, 0.047f) : Color.white;
                box.Add(name);
                seg.userData = (icon, caption);
            }
            if (power) { var pw = IconImage("power", 13); pw.style.marginLeft = 2; box.Add(pw); }
            seg.Add(box);
        }

        /// <summary>O pedaço do bloco que passa da linha do round fica listrado em dourado e ganha o ↷.</summary>
        private static void CarryStripe(VisualElement seg, float fromFrac)
        {
            var o = Overlay(Mathf.Clamp01(fromFrac) * 100f, 0f);
            Stripes(o, new Color(0.788f, 0.643f, 0.361f, 0.55f));
            var nx = IconImage("round_next", 12); nx.style.position = Position.Absolute; nx.style.right = 2; nx.style.bottom = 2;
            o.Add(nx);
            seg.Add(o);
        }

        private static void Outline(VisualElement el, Color c, float w)
        {
            el.style.borderTopWidth = el.style.borderBottomWidth = el.style.borderLeftWidth = el.style.borderRightWidth = w;
            el.style.borderTopColor = el.style.borderBottomColor = el.style.borderLeftColor = el.style.borderRightColor = c;
        }

        private static readonly Color TlReact = new Color(0.18f, 0.49f, 0.45f);
        private static readonly Color TlLost  = new Color(0.224f, 0.165f, 0.090f);

        /// <summary>Bloco de ação: largura proporcional aos ticks, texto dentro.</summary>
        private static VisualElement MakeSegment(int ticks, Color color, string text, bool strong)
        {
            var seg = new VisualElement { pickingMode = PickingMode.Ignore };
            var ss = seg.style;
            // Largura = só a fatia de ticks (2026-11-15): sem padding/borda/margem na horizontal, que o flex somaria
            // fora da proporção e tiraria os blocos do alinhamento com a régua e a linha do round.
            ss.flexGrow = Mathf.Max(1, ticks); ss.flexBasis = 0; ss.flexShrink = 1; ss.marginRight = 0;
            ss.backgroundColor = color; ss.justifyContent = Justify.Center;
            ss.borderTopLeftRadius = ss.borderTopRightRadius = ss.borderBottomLeftRadius = ss.borderBottomRightRadius = 4;
            ss.borderTopWidth = ss.borderBottomWidth = 1; ss.borderLeftWidth = ss.borderRightWidth = 0;
            var bc = new Color(color.r * 0.7f, color.g * 0.7f, color.b * 0.7f);
            ss.borderTopColor = ss.borderBottomColor = ss.borderLeftColor = ss.borderRightColor = bc;
            ss.paddingLeft = ss.paddingRight = 0; ss.overflow = Overflow.Hidden;
            // Texto do tick (2026-11-15): só enquadramento/padding do label. Fonte um ponto
            // maior + respiro vertical p/ o texto não encostar nas bordas do bloco. Sem mudança
            // de fundo/semântica — a largura proporcional (flexGrow) não é tocada.
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.paddingLeft = 6; l.style.paddingRight = 6;
            l.style.paddingTop = 2; l.style.paddingBottom = 2;
            l.style.fontSize = Fb(14); l.style.whiteSpace = WhiteSpace.NoWrap; l.style.overflow = Overflow.Hidden;
            l.style.unityTextAlign = TextAnchor.MiddleCenter; l.style.textOverflow = TextOverflow.Ellipsis;
            l.style.unityFontStyleAndWeight = strong ? FontStyle.Bold : FontStyle.Normal;
            l.style.color = (color.r + color.g + color.b) > 1.9f ? new Color(0.102f, 0.071f, 0.047f) : Color.white;
            seg.Add(l);
            // Vão entre blocos desenhado por dentro (não conta na largura).
            var gap = new VisualElement { pickingMode = PickingMode.Ignore, name = "seg-gap" };
            gap.style.position = Position.Absolute; gap.style.right = 0; gap.style.top = -1; gap.style.bottom = -1; gap.style.width = 2;
            gap.style.backgroundColor = new Color(0.82f, 0.74f, 0.57f);
            seg.Add(gap);
            return seg;
        }

        /// <summary>Texto do que a unidade fez: aparece DENTRO do bloco em andamento e vai apagando.</summary>
        public void SetRowEvent(Unit u, string richText)
        {
            if (u == null) return;
            string clean = RichTag.Replace(richText ?? "", "");
            // Cabe num bloco pequeno: tira o prefixo, o "(vida/vida HP)" e os espaços duplos.
            clean = System.Text.RegularExpressions.Regex.Replace(clean, @"\(\d+/\d+ HP\)", "");
            clean = System.Text.RegularExpressions.Regex.Replace(clean, @"^(?:[>\s*✦▼↯⚔🛡💥💨~!]|x\s)+", "");
            clean = System.Text.RegularExpressions.Regex.Replace(clean, @"\s{2,}", " ").Trim();
            // O que aconteceu, no mesmo jeito dos blocos (2026-11-13): ícone + verbo + alvo.
            // "Maga — Explosão [Fogo] -> Alvo: 26" vira "◈ Explosão em Alvo"; "Fera 1 -> Jogador: 6" vira "⚔ Atacou Jogador".
            var sm = System.Text.RegularExpressions.Regex.Match(clean, @"—\s*(.+?)\s*\[.*?->\s*(.*?):");
            if (sm.Success) clean = $"{SpellGlyph} {sm.Groups[1].Value} em {sm.Groups[2].Value}";
            else clean = System.Text.RegularExpressions.Regex.Replace(clean, @"^.*?->\s*(.*?):\s*(\d+)\b.*$", "⚔ Atacou $1");
            if (clean.Length == 0) return;
            _rowEvents[u] = (clean, Time.unscaledTime);
            ApplyRowEvent(u);
        }

        private void ApplyRowEvent(Unit u)
        {
            if (!_rowRefs.TryGetValue(u, out var r)) return;
            float k = 0f;
            if (_rowEvents.TryGetValue(u, out var e))
            {
                float age = Time.unscaledTime - e.time;
                k = Mathf.Clamp01(1f - age / RowFlashSeconds);   // 1 = acabou de acontecer
                // Barra v2: o bloco só acende; o que aconteceu fica no mapa e no histórico (menos texto).
            }
            // Destaque: o bloco clareia e ganha contorno dourado enquanto o evento é recente.
            r.seg.style.backgroundColor = Color.Lerp(r.baseColor, Color.Lerp(r.baseColor, Color.white, 0.38f), k);
            var gold = Color.Lerp(new Color(r.baseColor.r * 0.7f, r.baseColor.g * 0.7f, r.baseColor.b * 0.7f), new Color(1f, 0.9f, 0.5f), k);
            r.seg.style.borderTopColor = r.seg.style.borderBottomColor = r.seg.style.borderLeftColor = r.seg.style.borderRightColor = gold;
        }

        private void FadeRowFlashes()
        {
            foreach (var kv in _rowRefs) ApplyRowEvent(kv.Key);
            if (!string.IsNullOrEmpty(_planNote)) RefreshHeader();
        }

        private static string ActionLetter(ActionType t) =>
            t == ActionType.Move ? "M" : t == ActionType.Attack ? "A" : t == ActionType.Concentrate ? "C" : t == ActionType.Spell ? SpellGlyph : "E";
        private static Color ActionColor(ActionType t) =>
            t == ActionType.Move ? TlMove : t == ActionType.Attack ? TlAttack : t == ActionType.Concentrate || t == ActionType.Spell ? TlConc : TlWait;

        public void LogRound(int round)
        {
            var hGo = new VisualElement();
            hGo.AddToClassList("bh-round-hdr");
            var t = new Label($"Ação {round}");
            t.AddToClassList("bh-round-hdr-text");
            hGo.Add(t);
            if (_logContent != null) _logContent.Add(hGo);
            TrimMiniLog();
        }
        private void AppendLineUI(LogEntry entry)
        {
            var go = new VisualElement();
            go.AddToClassList("bh-log-line");
            // 2026-12-02: símbolos/emoji viram <sprite> AQUI, antes do primeiro render. O TextIcons
            // do UIDocument só varre a cada 3 quadros; nesse intervalo o TMP tentava desenhar o emoji
            // sem fallback e cuspia "No suitable font asset found for emoji support".
            var txt = new Label(TextIcons.Apply(entry.displayText)) { enableRichText = true };
            txt.AddToClassList("bh-log-line-text");
            txt.style.color = LogColor(entry.team);
            go.Add(txt);
            go.RegisterCallback<PointerEnterEvent>(_ => SetHoverLine(_logLines.Count));
            go.RegisterCallback<PointerLeaveEvent>(_ => SetHoverLine(-1));
            go.RegisterCallback<ClickEvent>(_ =>
            {
                if (entry.unit != null) OnLogLineClicked?.Invoke(entry.unit);
            });
            if (_logContent != null) _logContent.Add(go);
            _logLines.Add(new LogLine { ve = go, unit = entry.unit });
        }
        /// <summary>Mini-log mostra só os últimos eventos (reformulação: sem log fixo gigante).</summary>
        private const int MaxMiniLogLines = 6;
        private void TrimMiniLog()
        {
            if (_logContent == null) return;
            bool removed = true;
            while (removed && _logContent.childCount > MaxMiniLogLines)
            {
                removed = false;
                for (int i = 0; i < _logContent.childCount; i++)
                {
                    var c = _logContent[i];
                    if (c != null && !c.ClassListContains("bh-round-hdr"))
                    {
                        _logContent.Remove(c);
                        for (int j = 0; j < _logLines.Count; j++)
                            if (_logLines[j].ve == c) { _logLines.RemoveAt(j); break; }
                        removed = true;
                        break;
                    }
                }
            }
        }
        private Color LogColor(Team team) => team switch
        {
            Team.Player => CorPlayer,
            Team.Enemy  => CorEnemy,
            _           => CorSystem,
        };
        public void Log(string line) => Debug.Log("[Battle] " + line);

        private void SetHoverLine(int newIdx)
        {
            if (_hoveredLineIdx == newIdx) return;
            if (_hoveredLineIdx >= 0 && _hoveredLineIdx < _logLines.Count && _logLines[_hoveredLineIdx].ve != null)
                _logLines[_hoveredLineIdx].ve.style.backgroundColor = Color.clear;
            _hoveredLineIdx = newIdx;
            if (newIdx >= 0 && newIdx < _logLines.Count && _logLines[newIdx].ve != null)
                _logLines[newIdx].ve.style.backgroundColor = CorHover;
        }

        // ── Tooltip de botões (hover) ──
        private void AttachMainButtonTooltips()
        {
            AttachButtonTooltip(_confirmButton, "Confirma o plano de ações da unidade.");
            AttachButtonTooltip(_undoConfirmButton, "Volta ao planejamento enquanto o round não começou.");
            AttachButtonTooltip(_undoButton, "Remove a última ação adicionada ao plano.");
            AttachButtonTooltip(_clearButton, "Remove TODAS as ações do plano.");
        }
        private void AttachButtonTooltip(VisualElement el, string text)
        {
            if (el == null) return;
            el.RegisterCallback<MouseEnterEvent>(evt =>
            {
                CancelPendingTip();
                Vector2 mp = evt.mousePosition;
                _pendingTip = el.schedule.Execute(() => ShowButtonTooltip(el, text, mp)).StartingIn(400);
            });
            el.RegisterCallback<MouseLeaveEvent>(_ => CancelPendingTip());
            el.RegisterCallback<ClickEvent>(_ => CancelPendingTip());
        }
        private void CancelPendingTip()
        {
            if (_pendingTip != null) { _pendingTip.Pause(); _pendingTip = null; }
            HideButtonTooltip();
        }
        private void ShowButtonTooltip(VisualElement el, string text, Vector2 mousePos)
        {
            if (_tooltipGo == null || _tooltipTxt == null || el == null) return;
            _tooltipGo.BringToFront();
            _tooltipTxt.text = text;
            _tooltipGo.style.display = DisplayStyle.Flex;
            float w = (_tooltipGo.layout.width > 0 ? _tooltipGo.layout.width : 260f) * UI.HudScale.Factor;
            float h = (_tooltipGo.layout.height > 0 ? _tooltipGo.layout.height : 60f) * UI.HudScale.Factor;
            var root = el.panel != null ? el.panel.visualTree : null;
            float boundW = (root != null && root.layout.width > 0) ? root.layout.width : Screen.width;
            float boundH = (root != null && root.layout.height > 0) ? root.layout.height : Screen.height;
            float x = mousePos.x;
            float y = mousePos.y - h - 3f;
            if (y < 4f) y = mousePos.y + 3f;
            if (x + w > boundW - 4f) x = mousePos.x - w - 3f;
            if (x < 4f) x = 4f;
            if (x + w > boundW - 4f) x = boundW - w - 4f;
            if (y + h > boundH - 4f) y = boundH - h - 4f;
            _tooltipGo.style.left = x;
            _tooltipGo.style.top = y;
        }
        private void HideButtonTooltip()
        {
            if (_tooltipGo != null) _tooltipGo.style.display = DisplayStyle.None;
        }

        // ── PROMPT DE BÔNUS / ESCOLHA ──
        public void ShowPrompt(string text)
        {
            if (_promptText != null) _promptText.text = text;
            if (_bonusTimerText != null) _bonusTimerText.text = "";
            if (_simButton != null) _simButton.style.display = DisplayStyle.None;
            if (_naoButton != null) _naoButton.style.display = DisplayStyle.None;
            if (_promptPanel != null) { _promptPanel.style.display = DisplayStyle.Flex; _promptPanel.BringToFront(); }
        }
        public void ShowBonusPrompt(string text, Action onSim, Action onNao)
        {
            if (_promptText != null) _promptText.text = text;
            if (_bonusTimerText != null) _bonusTimerText.text = "";
            if (_simButton != null) _simButton.style.display = DisplayStyle.Flex;
            if (_naoButton != null) _naoButton.style.display = DisplayStyle.Flex;
            if (_simButton != null)
            {
                if (_btnHandlers.TryGetValue(_simButton, out var prevSim)) _simButton.clicked -= prevSim;
                Action hSim = () => onSim?.Invoke();
                _btnHandlers[_simButton] = hSim;
                _simButton.clicked += hSim;
            }
            if (_naoButton != null)
            {
                if (_btnHandlers.TryGetValue(_naoButton, out var prevNao)) _naoButton.clicked -= prevNao;
                Action hNao = () => onNao?.Invoke();
                _btnHandlers[_naoButton] = hNao;
                _naoButton.clicked += hNao;
            }
            if (_promptPanel != null) { _promptPanel.style.display = DisplayStyle.Flex; _promptPanel.BringToFront(); }
        }
        public void HidePrompt() { if (_promptPanel != null) _promptPanel.style.display = DisplayStyle.None; }

        // ── REAÇÕES (modal central) ──
        private System.Action<ReactionKind> _reactionPick;
        /// <summary>
        /// Tela de reação v3 (2026-11-29): aparece para TODOS. Só quem ESCOLHE (<paramref name="interactive"/>)
        /// clica; o hover dele destaca a opção para todos (<paramref name="onHover"/> manda pela rede).
        /// Índice das opções: 0..n-1 = <paramref name="options"/>, n = "Não reagir".
        /// </summary>
        public void ShowReactionMenu(Unit reactor, Unit target, List<ReactionKind> options, float timer,
                                     System.Action<ReactionKind> onPick, bool interactive = true, System.Action<int> onHover = null)
        {
            var ttl = _reactionMenu?.Q<Label>("reaction-title");
            if (ttl != null) ttl.text = $"{reactor.unitName.ToUpperInvariant()} ESCOLHE";
            _reactionPick = interactive ? onPick : null;
            if (_actionTip != null) _actionTip.style.display = DisplayStyle.None;
            if (_reactionText != null)
            {
                _reactionText.enableRichText = true;   // o texto já vem com <sprite>/<size>/<b>
                _reactionText.text = TextIcons.Apply($"⚡ {reactor.unitName} reage" + (target != null ? $" a <b>{target.unitName}</b>" : "") +
                    $" (Stamina {reactor.currentStamina}).\n<size=11><color=#5f6072>" +
                    (interactive ? "Clique para escolher. Se o tempo acabar, não reage." : $"Só {reactor.unitName} escolhe — veja a opção destacada.") + "</color></size>");
            }
            if (_reactionTimer != null) _reactionTimer.text = timer.ToString("0.0") + "s";
            _reactionMenu?.EnableInClassList("bh-reaction--readonly", !interactive);
            SetReactionAlert(interactive);   // 2026-12-05 (Marcus): pisca vermelho quando sou eu quem escolhe

            if (_reactionButtons != null)
            {
                _reactionButtons.Clear();
                _reactionButtons.style.display = DisplayStyle.Flex;
                for (int i = 0; i <= options.Count; i++)
                {
                    int idx = i;
                    var opt = i < options.Count ? options[i] : ReactionKind.None;
                    System.Action pickAct = () => { if (interactive) _reactionPick?.Invoke(opt); };
                    var btn = new Button(pickAct)
                    {
                        userData = pickAct,
                        text = $"{i + 1} · " + (i < options.Count ? ReactionLabelFor(opt, reactor) : (options.Count == 1 ? "Não" : "Não reagir"))
                    };
                    btn.AddToClassList("pg-button");
                    btn.AddToClassList("bh-reaction-btn");
                    if (interactive)
                    {
                        btn.RegisterCallback<PointerEnterEvent>(_ => { SetReactionHover(idx); onHover?.Invoke(idx); });
                        btn.RegisterCallback<FocusInEvent>(_ => { SetReactionHover(idx); onHover?.Invoke(idx); });
                    }
                    else btn.pickingMode = PickingMode.Ignore;
                    _reactionButtons.Add(btn);
                }
            }
            if (_reactionMenu != null) { _reactionMenu.style.display = DisplayStyle.Flex; _reactionMenu.BringToFront(); PlaceChoiceAboveActionBar(); }
        }

        /// <summary>Destaca a opção <paramref name="index"/> da tela de reação (−1 = nenhuma).</summary>
        public void SetReactionHover(int index)
        {
            if (_reactionButtons == null) return;
            for (int i = 0; i < _reactionButtons.childCount; i++)
                _reactionButtons[i].EnableInClassList("bh-reaction-btn--hover", i == index);
        }

        /// <summary>Hit Again: a tela vira instrução de mira (clique numa célula).</summary>
        public void ShowReactionAimHint(Unit reactor)
        {
            var ttl = _reactionMenu?.Q<Label>("reaction-title");
            if (ttl != null) ttl.text = "HIT AGAIN";
            if (_reactionText != null)
                _reactionText.text = $"◎ {reactor.unitName}: clique na célula onde o golpe sai de novo (dentro do alcance).\n<size=11><color=#5f6072>Se o tempo acabar, sai no alvo que escapou.</color></size>";
            if (_reactionButtons != null) { _reactionButtons.Clear(); _reactionButtons.style.display = DisplayStyle.None; }
        }

        public void UpdateBonusTimer(float sec)
        {
            if (_reactionMenu != null && _reactionMenu.style.display == DisplayStyle.Flex && _reactionTimer != null)
                _reactionTimer.text = sec > 0f ? sec.ToString("0.0") + "s" : "";
            else if (_bonusTimerText != null)
                _bonusTimerText.text = sec > 0f ? sec.ToString("0.0") + "s" : "";
        }
        public void ShowChoice(string text, params (string label, System.Action onPick)[] options) => ShowChoiceTitled("ESCOLHA", text, options);

        /// <summary>Janela de escolha no canto inferior esquerdo, com título próprio (ex.: INCREMENTAR).</summary>
        // ── Inventário do coop (2026-11-30): equipado · mochila/baú · detalhe · descida ──
        public class InvItem { public string Name, Rarity, Slot; public Color RarityColor; }
        public class InvButton
        {
            public string Label; public System.Action Act; public bool Enabled = true, On;
            /// <summary>Classe extra do botão (2026-12-24, arte do handoff): ex. bh-inv-btn--go (descer, âmbar) e bh-inv-btn--back (recuar, vermelho).</summary>
            public string Cls;
        }
        public class InventoryView
        {
            public string Title, Sub, GridTitle, GridSub, DetailTitle, DetailRarity, DetailText, Status;
            public Color DetailColor;
            public List<(string slot, InvItem item, System.Action unequip)> Equipped = new List<(string, InvItem, System.Action)>();
            public List<InvButton> Tabs = new List<InvButton>();
            public List<InvItem> Grid = new List<InvItem>();
            public int GridSize, Selected = -1;
            public System.Action<int> Select;
            /// <summary>Clique num item EQUIPADO (2026-12-05): mostra o que ele faz no painel de detalhe.</summary>
            public System.Action<int> SelectEquipped;
            public int EquippedSelected = -1;
            public List<InvButton> Actions = new List<InvButton>();
            public List<InvButton> Descent = new List<InvButton>();
            /// <summary>Pós-batalha em tempo real (2026-12-27): fecha o painel e volta a andar pelo mapa. null = sem botão.</summary>
            public System.Action Close;
            /// <summary>Exploração: painel de lado, sem cobrir o mapa (dá para seguir clicando no chão com ele aberto).</summary>
            public bool Side;
        }
        private VisualElement _invPanel;

        private static Button InvBtn(InvButton b, string cls)
        {
            var btn = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); b.Act?.Invoke(); }) { text = b.Label };
            btn.AddToClassList("bh-inv-btn"); if (cls != null) btn.AddToClassList(cls);
            if (!string.IsNullOrEmpty(b.Cls)) btn.AddToClassList(b.Cls);
            if (b.On) btn.AddToClassList("bh-inv-btn--on");
            btn.SetEnabled(b.Enabled);
            return btn;
        }
        private static Label L2(string t, string cls, bool rich = false) { var l = new Label(t) { enableRichText = rich }; l.AddToClassList(cls); return l; }

        public void ShowInventory(InventoryView v)
        {
            if (_invPanel == null)
            {
                _invPanel = new VisualElement { name = "inventory" };
                _invPanel.AddToClassList("bh-inv");
                UI.HudScale.Shrink(_invPanel, 50, 50);
                (Root.Q<VisualElement>("root") ?? Root).Add(_invPanel);
            }
            _invPanel.Clear();
            _invPanel.EnableInClassList("bh-inv--side", v.Side);
            var head = new VisualElement(); head.AddToClassList("bh-inv-head");
            head.Add(L2(v.Title, "bh-inv-title")); head.Add(L2(v.Sub, "bh-inv-muted", true));
            if (v.Close != null) head.Add(InvBtn(new InvButton { Label = "Voltar ao mapa (I)", Act = v.Close }, "bh-inv-btn--small"));
            _invPanel.Add(head);

            var body = new VisualElement(); body.AddToClassList("bh-inv-body");
            // Equipado
            var eq = new VisualElement(); eq.AddToClassList("bh-inv-col"); eq.AddToClassList("bh-inv-col--eq");
            eq.Add(L2("Equipado", "bh-inv-h2"));
            // 2026-12-01: em janela baixa os 5 slots passavam da borda da coluna — agora rolam.
            var eqList = new ScrollView(ScrollViewMode.Vertical); eqList.AddToClassList("bh-inv-scroll");
            eq.Add(eqList);
            for (int ei = 0; ei < v.Equipped.Count; ei++)
            {
                var (slot, item, unequip) = v.Equipped[ei];
                int eqIdx = ei;
                var row = new VisualElement(); row.AddToClassList("bh-inv-slot");
                if (item != null) row.style.borderLeftColor = item.RarityColor;   // raridade na barra da esquerda; o resto é o filete do handout (2026-12-24)
                if (eqIdx == v.EquippedSelected) row.AddToClassList("bh-inv-slot--sel");
                var txt = new VisualElement(); txt.style.flexGrow = 1;
                txt.Add(L2(slot.ToUpperInvariant(), "bh-inv-muted"));
                txt.Add(L2(item != null ? item.Name : "—", "bh-inv-name"));
                if (item != null && v.SelectEquipped != null)
                {
                    // O texto (que ocupa quase toda a linha) é a área clicável; o botão Guardar continua agindo só nele.
                    txt.tooltip = "Clique para ver o que este item faz.";
                    int picked = eqIdx;
                    txt.RegisterCallback<ClickEvent>(_ => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); v.SelectEquipped(picked); });
                }
                row.Add(txt);
                if (unequip != null) row.Add(InvBtn(new InvButton { Label = "Guardar", Act = unequip }, "bh-inv-btn--small"));
                eqList.Add(row);
            }
            body.Add(eq);

            // Mochila / Baú
            var mid = new VisualElement(); mid.AddToClassList("bh-inv-col"); mid.AddToClassList("bh-inv-col--grid");
            var tabs = new VisualElement(); tabs.AddToClassList("bh-inv-tabs");
            foreach (var t in v.Tabs) tabs.Add(InvBtn(t, "bh-inv-tab"));
            mid.Add(tabs);
            var gsub = L2(v.GridSub, "bh-inv-muted"); gsub.AddToClassList("bh-inv-gridsub"); mid.Add(gsub);
            var grid = new VisualElement(); grid.AddToClassList("bh-inv-grid");
            for (int i = 0; i < Mathf.Max(v.GridSize, v.Grid.Count); i++)
            {
                var cell = new Button(); cell.AddToClassList("bh-inv-cell");
                if (i < v.Grid.Count)
                {
                    int idx = i; var it = v.Grid[i];
                    cell.clicked += () => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); v.Select?.Invoke(idx); };
                    cell.style.borderLeftColor = it.RarityColor;   // raridade na barra da esquerda (2026-12-24)
                    if (i == v.Selected) cell.AddToClassList("bh-inv-cell--sel");
                    var sw = new VisualElement(); sw.AddToClassList("bh-inv-swatch"); sw.style.backgroundColor = it.RarityColor; cell.Add(sw);
                    cell.Add(L2(it.Name, "bh-inv-cellname"));
                }
                else { cell.AddToClassList("bh-inv-cell--empty"); cell.SetEnabled(false); }
                grid.Add(cell);
            }
            var gridScroll = new ScrollView(ScrollViewMode.Vertical); gridScroll.AddToClassList("bh-inv-scroll");
            gridScroll.Add(grid);
            mid.Add(gridScroll);
            body.Add(mid);

            // Detalhe
            var det = new VisualElement(); det.AddToClassList("bh-inv-col"); det.AddToClassList("bh-inv-col--det");
            if (!string.IsNullOrEmpty(v.DetailTitle))
            {
                var rl = L2(v.DetailRarity, "bh-inv-rarity"); rl.style.color = v.DetailColor; det.Add(rl);
                det.Add(L2(v.DetailTitle, "bh-inv-h2"));
                det.Add(L2(v.DetailText, "bh-inv-text", true));
                var acts = new VisualElement(); acts.AddToClassList("bh-inv-acts");
                foreach (var a in v.Actions) acts.Add(InvBtn(a, a.On ? "bh-inv-btn--primary" : null));
                det.Add(acts);
            }
            else det.Add(L2("Escolha um item para ver os detalhes e comparar com o que você usa.", "bh-inv-muted"));
            body.Add(det);
            _invPanel.Add(body);

            // Descida
            var foot = new VisualElement(); foot.AddToClassList("bh-inv-foot");
            foot.Add(L2(v.Status, "bh-inv-status", true));
            var fb = new VisualElement(); fb.AddToClassList("bh-inv-footbtns");
            foreach (var d in v.Descent) fb.Add(InvBtn(d, "bh-inv-btn--descent"));
            foot.Add(fb);
            _invPanel.Add(foot);

            _invPanel.style.display = DisplayStyle.Flex;
            _invPanel.BringToFront();
        }

        public void HideInventory() { if (_invPanel != null) _invPanel.style.display = DisplayStyle.None; }

        // ── Baú do grupo por votação (2026-11-30): cards lado a lado com Preciso / Quero / Passo ──
        public class LootRollView
        {
            public string Name, Rarity, Slot, Details, Votes, Result;
            public Color RarityColor;
            public bool CanNeed, Done;
            public LootVote Mine;
            public System.Action<LootVote> Vote;
        }
        private VisualElement _lootPanel;
        private Label _lootTimer;

        public void ShowLootRolls(string title, string sub, List<LootRollView> rolls, System.Func<float> secondsLeft, System.Action onDone, string doneLabel)
        {
            if (_lootPanel == null)
            {
                _lootPanel = new VisualElement { name = "loot-rolls" };
                _lootPanel.AddToClassList("bh-loot");
                UI.HudScale.Shrink(_lootPanel, 50, 50);
                (Root.Q<VisualElement>("root") ?? Root).Add(_lootPanel);
            }
            _lootPanel.Clear();
            var head = new VisualElement(); head.AddToClassList("bh-loot-head");
            var tcol = new VisualElement();
            var ttl = new Label(title); ttl.AddToClassList("bh-loot-title");
            var st = new Label(sub); st.AddToClassList("bh-loot-sub");
            tcol.Add(ttl); tcol.Add(st); head.Add(tcol);
            _lootTimer = new Label(""); _lootTimer.AddToClassList("bh-loot-sub"); _lootTimer.AddToClassList("bh-loot-timer");
            head.Add(_lootTimer);
            _lootPanel.Add(head);

            var grid = new VisualElement(); grid.AddToClassList("bh-loot-grid");
            foreach (var r in rolls)
            {
                var card = new VisualElement(); card.AddToClassList("bh-loot-card");
                card.style.borderLeftColor = r.RarityColor;   // raridade na barra da esquerda; o resto é o filete do handout (2026-12-24)
                var top = new VisualElement(); top.AddToClassList("bh-loot-row");
                var rar = new Label(r.Rarity.ToUpperInvariant()); rar.AddToClassList("bh-loot-rarity"); rar.style.color = r.RarityColor;
                var slot = new Label(r.Slot); slot.AddToClassList("bh-loot-sub");
                top.Add(rar); top.Add(slot); card.Add(top);
                var nm = new Label(r.Name); nm.AddToClassList("bh-loot-name"); card.Add(nm);
                var det = new Label(r.Details) { enableRichText = true }; det.AddToClassList("bh-loot-details"); card.Add(det);
                if (r.Done)
                {
                    var res = new Label(r.Result) { enableRichText = true }; res.AddToClassList("bh-loot-result"); card.Add(res);
                }
                else
                {
                    var btns = new VisualElement(); btns.AddToClassList("bh-loot-btns");
                    foreach (var (v, label) in new[] { (LootVote.Need, "Preciso"), (LootVote.Greed, "Quero"), (LootVote.Pass, "Passo") })
                    {
                        var vv = v; var act = r.Vote;
                        var b = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIConfirm); act?.Invoke(vv); }) { text = label };
                        b.AddToClassList("pg-button"); b.AddToClassList("bh-loot-btn");
                        if (r.Mine == v) b.AddToClassList("bh-loot-btn--on");
                        if (v == LootVote.Need && !r.CanNeed) { b.SetEnabled(false); b.tooltip = "Você não pode equipar este item"; }
                        btns.Add(b);
                    }
                    card.Add(btns);
                }
                var votes = new Label(r.Votes) { enableRichText = true }; votes.AddToClassList("bh-loot-sub"); card.Add(votes);
                grid.Add(card);
            }
            _lootPanel.Add(grid);

            var foot = new VisualElement(); foot.AddToClassList("bh-loot-head");
            var rule = new Label("Preciso ganha de Quero. Empate: sorteio. Ninguém quis: vira moedas para cada um."); rule.AddToClassList("bh-loot-sub"); rule.AddToClassList("bh-loot-rule");
            var done = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIConfirm); onDone?.Invoke(); }) { text = doneLabel };
            done.AddToClassList("pg-button"); done.AddToClassList("bh-loot-done");
            foot.Add(rule); foot.Add(done);
            _lootPanel.Add(foot);

            _lootPanel.style.display = DisplayStyle.Flex;
            _lootPanel.BringToFront();
            if (secondsLeft != null)
            {
                void Tick()
                {
                    if (_lootTimer == null || _lootPanel.style.display == DisplayStyle.None) return;
                    float s = Mathf.Max(0f, secondsLeft());
                    _lootTimer.text = s > 0f ? $"Votação fecha em {Mathf.CeilToInt(s)}s" : "";
                }
                Tick();
                _lootPanel.schedule.Execute(Tick).Every(250);
            }
        }

        public void HideLootRolls()
        {
            if (_lootPanel != null) _lootPanel.style.display = DisplayStyle.None;
        }

        public void ShowChoiceTitled(string title, string text, params (string label, System.Action onPick)[] options)
        {
            SetReactionAlert(false);
            _reactionPick = null;
            var ttl = _reactionMenu?.Q<Label>("reaction-title"); if (ttl != null) ttl.text = title;
            if (_reactionText != null) _reactionText.text = text;
            if (_reactionTimer != null) _reactionTimer.text = "";
            if (_reactionButtons != null)
            {
                _reactionButtons.Clear();
                _reactionButtons.style.display = options.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                foreach (var (label, onPick) in options)
                {
                    var act = onPick;
                    var btn = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIConfirm); act?.Invoke(); }) { text = $"{_reactionButtons.childCount + 1} · {label}" };
                    btn.AddToClassList("pg-button");
                    btn.AddToClassList("bh-reaction-btn");
                    _reactionButtons.Add(btn);
                }
            }
            if (_reactionMenu != null) _reactionMenu.style.display = DisplayStyle.Flex;
            PlaceChoiceAboveActionBar();
        }

        /// <summary>
        /// A janela de escolha (reação, incrementar magia) fica na frente e logo acima da grade de ações.
        /// A grade cresce com a largura da tela (KeepAspect), então o "bottom" fixo em % deixava a janela
        /// por baixo dela (2026-11-15).
        /// </summary>
        private void PlaceChoiceAboveActionBar()
        {
            if (_reactionMenu == null) return;
            _reactionMenu.BringToFront();
            void Place()
            {
                var parent = _reactionMenu.parent;
                if (HudLayout.IsCustom(_reactionMenu)) return;   // o jogador posicionou: não mexe
                if (parent == null || _dockBox == null || !DockPlanning) return;
                float top = _dockBox.worldBound.yMin, pb = parent.worldBound.yMax;
                if (float.IsNaN(top) || top <= 0f) return;
                float H = parent.layout.height, h = _reactionMenu.layout.height * UI.HudScale.Factor;
                float bottom = pb - top + H * 0.01f;
                // Tela baixa (celular deitado): não cabe acima da grade; fica na frente dela, sem sair pelo topo.
                if (!float.IsNaN(h) && h > 0f) bottom = Mathf.Min(bottom, Mathf.Max(H * 0.01f, H - h - H * 0.01f));
                _reactionMenu.style.bottom = bottom;
            }
            _placeChoice = Place;
            Place();
            _reactionMenu.schedule.Execute(Place);   // depois do layout do frame
            if (!_choicePlaceHooked)
            {
                _choicePlaceHooked = true;   // o texto muda a altura da janela: reposiciona quando o layout mudar
                _reactionMenu.RegisterCallback<GeometryChangedEvent>(_ => { if (_reactionMenu.resolvedStyle.display == DisplayStyle.Flex) _placeChoice?.Invoke(); });
            }
        }
        private bool _choicePlaceHooked;
        private System.Action _placeChoice;
        private IVisualElementScheduledItem _reactionAlertItem;
        private bool _reactionAlertOn;

        /// <summary>Pisca a janela de reação em vermelho enquanto o jogador local é o dono da escolha.</summary>
        private void SetReactionAlert(bool on)
        {
            _reactionAlertItem?.Pause(); _reactionAlertItem = null;
            _reactionAlertOn = false;
            if (_reactionMenu == null) return;
            _reactionMenu.EnableInClassList("bh-reaction--alert", on);
            _reactionMenu.EnableInClassList("bh-reaction--alert-on", false);
            if (!on) return;
            _reactionAlertItem = _reactionMenu.schedule.Execute(() =>
            {
                _reactionAlertOn = !_reactionAlertOn;
                _reactionMenu.EnableInClassList("bh-reaction--alert-on", _reactionAlertOn);
            }).Every(350);
        }

        public void HideReactionMenu()
        {
            SetReactionAlert(false);
            _reactionPick = null;
            if (_reactionButtons != null)
            {
                _reactionButtons.Clear();
                _reactionButtons.style.display = DisplayStyle.None;
            }
            if (_reactionMenu != null) _reactionMenu.style.display = DisplayStyle.None;
        }
        private static string ReactionLabelFor(ReactionKind k, Unit u)
        {
            string baseText = ReactionLabel(k);
            if (u == null) return baseText;
            var T = Tuning.Get();
            int cost = Unit.ReactionCost(k);
            string L(string effect) => $"<b>{baseText}</b>\n<size=12><color=#6b4a1e>{effect} · {cost} Stamina</color></size>";
            switch (k)
            {
                case ReactionKind.Dodge:         return L($"anda até {RoundManager.DodgeMoveTiles(u)} tile{(RoundManager.DodgeMoveTiles(u) == 1 ? "" : "s")} para fora do golpe");
                case ReactionKind.Block:         return L($"segura {RoundManager.BlockAmount(u)} de dano; se absorver tudo, empurra o atacante 3 células");
                case ReactionKind.CounterAttack: return L("golpe da arma; se acertar, atrasa a ação dele 1 ação");
                case ReactionKind.Intercept:     return L("fica entre o atacante e o aliado e leva o golpe; o aliado não defende nem esquiva");
                case ReactionKind.HitAgain:      return L($"refaz o golpe onde você mirar: não erra, +{(T.freeAimDamageMult - 1f) * 100:0}% de dano (mira livre)");
                default:                         return baseText;
            }
        }
        private static string ReactionLabel(ReactionKind k) => k switch
        {
            ReactionKind.CounterAttack => "⚔ Contra-atacar",
            ReactionKind.Dodge         => "↯ Esquivar",
            ReactionKind.Intercept     => "▣ Interpor",
            ReactionKind.Block         => "■ Bloquear",
            ReactionKind.HitAgain      => "◎ Hit Again",
            _ => "?"
        };

        public void ShowEndScreen(string msg)
        {
            if (_endText != null) _endText.text = msg;
            if (_endPanel != null) { _endPanel.style.display = DisplayStyle.Flex; _endPanel.BringToFront(); }
            if (_leaveButton != null) _leaveButton.style.display = DisplayStyle.None;   // a tela de fim já tem feedback e menu
            CloseLeaveConfirm();
        }

        /// <summary>A partida só tinha acabado nesta tela (ressincronia): volta ao jogo.</summary>
        public void HideEndScreen()
        {
            if (_endPanel == null || _endPanel.style.display == DisplayStyle.None) return;
            _endPanel.style.display = DisplayStyle.None;
            if (_leaveButton != null && !SandboxLauncher.Active && !TutorialSession.Active && !MobileHUD.Active) _leaveButton.style.display = DisplayStyle.Flex;
        }

        // ── SAIR NO MEIO DA PARTIDA (2026-12-01) ──
        /// <summary>Saída antecipada: (feedback?) → RoundManager decide (abre o feedback e/ou sai).</summary>
        public Action<bool> OnLeaveEarly;
        private Button _leaveButton;
        private VisualElement _leaveConfirm, _leaveRoot;

        private void BuildLeaveButton(VisualElement r)
        {
            // No canto superior direito, ao lado da bússola: a placa do round fica só com o round e o tempo.
            _leaveRoot = r.Q<VisualElement>("root") ?? r;
            _leaveButton = new Button(ShowLeaveConfirm) { text = "Sair", name = "btn-leave" };
            _leaveButton.AddToClassList(UIHelper.NoFitClass);
            _leaveButton.AddToClassList("bh-leave-btn");
            // Sandbox e tutorial já saem pelo próprio menu (Esc); no celular há o Voltar.
            if (SandboxLauncher.Active || TutorialSession.Active || MobileHUD.Active) _leaveButton.style.display = DisplayStyle.None;
            UI.HudScale.Shrink(_leaveButton, 100, 0);
                        _leaveRoot.Add(_leaveButton);
        }

        /// <summary>"Sair da partida" do menu do Esc.</summary>
        public void AskLeave() => ShowLeaveConfirm();

        private void ShowLeaveConfirm()
        {
            if (_leaveConfirm != null) { _leaveConfirm.BringToFront(); return; }
            var host = _leaveRoot ?? _leaveButton.parent;
            _leaveConfirm = new VisualElement { name = "leave-confirm" };
            var s = _leaveConfirm.style;
            s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0;
            s.backgroundColor = new Color(0.039f, 0.031f, 0.024f, 0.75f); s.alignItems = Align.Center; s.justifyContent = Justify.Center;
            UI.PangeaKit.Popup(_leaveConfirm);
            var box = new VisualElement(); box.AddToClassList("kit-box");
            UI.HudScale.Shrink(box, 50, 50);
            box.style.width = Length.Percent(34); box.style.minWidth = 340;
            var t = new Label("SAIR DA PARTIDA?"); t.AddToClassList("kit-title2");
            var sub = new Label("A partida não continua para você. Conte o que achou antes de sair — o registro da partida vai junto.");
            sub.AddToClassList("kit-text"); sub.style.marginBottom = 12; sub.style.unityTextAlign = TextAnchor.MiddleCenter;
            box.Add(t); box.Add(sub);
            Button B(string text, string kind, Action act)
            {
                var b = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIConfirm); act(); }) { text = text };
                b.AddToClassList("kit-btn2"); if (kind != null) b.AddToClassList("kit-btn2--" + kind);
                b.style.marginBottom = 6; b.style.height = 46;
                box.Add(b); return b;
            }
            B("Enviar feedback e sair", "primary", () => { CloseLeaveConfirm(); OnLeaveEarly?.Invoke(true); });
            B("Sair sem feedback", "danger", () => { CloseLeaveConfirm(); OnLeaveEarly?.Invoke(false); });
            B("Continuar jogando", null, CloseLeaveConfirm);
            _leaveConfirm.Add(box);
            host.Add(_leaveConfirm);
        }

        private void CloseLeaveConfirm() { _leaveConfirm?.RemoveFromHierarchy(); _leaveConfirm = null; }

        private Button _endRestartButton, _endFeedbackButton;
        private Action _endMenuAction;

        /// <summary>
        /// Ações da tela de fim: <paramref name="restart"/> (null = sem botão; só o anfitrião reinicia)
        /// e <paramref name="menu"/> (sai da sala direito antes de voltar ao menu).
        /// </summary>
        public void SetEndActions(Action restart, Action menu, string hint = null)
        {
            _endMenuAction = menu;
            if (_endMenuButton == null) return;
            if (_endRestartButton == null)
            {
                _endRestartButton = new Button { text = "Jogar de novo" };
                _endRestartButton.AddToClassList("bh-confirm-btn");
                _endRestartButton.style.marginBottom = 8;
                var parent = _endMenuButton.parent;
                parent.Insert(parent.IndexOf(_endMenuButton), _endRestartButton);
            }
            if (_endFeedbackButton == null)
            {
                // 2026-12-01: feedback de balanceamento direto da tela de fim.
                _endFeedbackButton = new Button(() => FeedbackScreen.Open(_endText != null ? _endText.text : "")) { text = "✎ Enviar feedback" };
                _endFeedbackButton.AddToClassList("bh-confirm-btn");
                _endFeedbackButton.style.marginBottom = 8;
                var parent = _endMenuButton.parent;
                parent.Insert(parent.IndexOf(_endMenuButton), _endFeedbackButton);
            }
            _endRestartButton.clickable = new Clickable(() => { AudioManager.I?.Play(AudioManager.I.sfxUIConfirm); restart?.Invoke(); });
            _endRestartButton.style.display = restart != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (!string.IsNullOrEmpty(hint) && _endText != null && !_endText.text.Contains(hint)) _endText.text += "\n" + hint;
        }
    }
}
