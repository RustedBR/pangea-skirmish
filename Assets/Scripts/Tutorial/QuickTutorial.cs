using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PangeaSkirmish.UI;

namespace PangeaSkirmish
{
    /// <summary>
    /// Tutorial rápido (2026-12-05): 3 rodadas no mapa do Sandbox para quem ainda não tem nome nem personagem.
    /// Cada rodada ensina a montar as 4 ações da barra: (1) mover com ações e magia, (2) causar dano com arma e magia,
    /// (3) reagir e atrasar o turno do inimigo. O herói é fixo (não usa o perfil). No fim a sala vira Sandbox livre.
    /// Estado estático como o do tutorial longo: o menu principal sempre desliga.
    /// </summary>
    public static class QuickTutorial
    {
        private const string DoneKey = "pangea.quicktutorial.done";

        public static bool Active { get; private set; }

        /// <summary>Já concluiu (ou pulou) o tutorial rápido neste aparelho.</summary>
        public static bool Done => PlayerPrefs.GetInt(DoneKey, 0) == 1;

        /// <summary>Abre sozinho quando falta nome ou personagem e o jogador ainda não fez o tutorial.</summary>
        public static bool ShouldAutoStart => !Done && !PlayerProfile.IsReady;

        public static void MarkDone() { PlayerPrefs.SetInt(DoneKey, 1); PlayerPrefs.Save(); }

        public static void Start()
        {
            TutorialLauncher.Deactivate();
            SandboxLauncher.Deactivate();
            Active = true;
            TutorialSession.Begin();                          // sem relógio de decisão nem derrota
            RuntimeMultiplayerSession.IsMultiplayer = false;  // só loopback
            SceneManager.LoadScene("Battle", LoadSceneMode.Single);
        }

        public static void Deactivate()
        {
            Active = false;
            TutorialHud.Clear();
            TutorialSession.End();
        }

        public static void ReturnToMenu()
        {
            Deactivate();
            SandboxLauncher.Deactivate();
            Time.timeScale = 1f;
            SceneManager.LoadScene("MainMenu", LoadSceneMode.Single);
        }

        /// <summary>GameBootstrap.Start (quando Active): cria o herói fixo, o boneco e liga o diretor.</summary>
        public static void Attach(GameBootstrap gb)
        {
            var grid = gb.MpGrid; var hud = gb.MpHUD; var planner = gb.MpPlanner; var round = gb.MpRoundManager;
            if (grid == null || hud == null || planner == null || round == null)
            {
                Debug.LogError("[QuickTutorial] Attach: componentes do bootstrap nulos — abortando.");
                Active = false;
                return;
            }
            var tuning = Tuning.Get();
            UnitRegistry.Clear();

            var hero = Make("Herói", Team.Player, new Vector2Int(16, 15), tuning.playerTeamColor, grid,
                new UnitStatBlock { STR = 5, VIT = 5, DEX = 5, AGI = 5, INT = 5, WIS = 5, Footprint = AttributeStats.DefaultFootprint, AttackRange = 1 },
                "Hatchet", 0);
            hero.isPlayerCharacter = true; hero.tutorialSafe = true;

            // Boneco de treino: só espera (tutorialAlly = nunca decide nem reage), com vida alta.
            var dummy = Make("Boneco de Treino", Team.Enemy, new Vector2Int(28, 15), tuning.enemyTeamColor, grid,
                new UnitStatBlock { STR = 1, VIT = 20, DEX = 1, AGI = 1, INT = 1, WIS = 1, Footprint = AttributeStats.DefaultFootprint, AttackRange = 1 },
                "", 999);
            dummy.definitionId = "monster"; dummy.tutorialAlly = true; dummy.tutorialSafe = true;

            // Fera de treino (rodada 3): fica fora da lista até a rodada 3.
            var beast = Make("Fera de Treino", Team.Enemy, new Vector2Int(2, 2), tuning.enemyTeamColor, grid,
                new UnitStatBlock { STR = 3, VIT = 8, DEX = 3, AGI = 3, INT = 1, WIS = 1, Footprint = AttributeStats.DefaultFootprint, AttackRange = 1 },
                "", BeastAI.OwnerId);
            beast.definitionId = "monster"; beast.tutorialSafe = true;
            // 2026-12-06: fera de tutorial fica no caminho LEGADO (IntentBuilder.BeastCharge): sem IA esperta nem grimório.
            beast.aiTier = 0; beast.grimoire.Clear();
            beast.gameObject.SetActive(false);

            UnitRegistry.Register(1, hero);
            UnitRegistry.Register(2, dummy);

            var units = new List<Unit> { hero, dummy };
            planner.Setup(grid, Camera.main, units);
            round.Setup(grid, planner, hud, Camera.main, Object.FindAnyObjectByType<CameraController>(), units, hero,
                Object.FindAnyObjectByType<TileEffectManager>());
            gb.gameObject.AddComponent<QuickTutorialDirector>().Init(hero, dummy, beast, units, round, planner, hud, grid);
            round.Begin();
            Debug.Log("[QuickTutorial] iniciado.");
        }

        private static Unit Make(string name, Team team, Vector2Int at, Color color, GridManager grid, UnitStatBlock block,
            string weaponId, ulong owner)
        {
            var go = new GameObject(name);
            var u = go.AddComponent<Unit>();
            u.unitName = name; u.team = team; u.ownerId = owner; u.weaponId = weaponId;
            u.stats = block.ToAttributeStats();
            u.Init(grid, at, color, CharacterSpriteCatalog.Default);
            return u;
        }
    }

    /// <summary>Conduz as 3 rodadas: cartão com a meta, checklist das 4 ações, Confirmar só com a barra cheia e feedback.</summary>
    public class QuickTutorialDirector : MonoBehaviour
    {
        private enum Stage { Planning, Resolving, Feedback, Finale }

        private Unit _hero, _dummy, _beast;
        private List<Unit> _units;
        private RoundManager _round;
        private PlanningController _planner;
        private BattleHUD _hud;
        private GridManager _grid;

        private int _lesson;          // 0..2
        private Stage _stage;
        private int _roundAtStart;
        private int _dummyHp0, _beastHp0, _heroHp0, _reactions0, _heroX0, _heroY0;
        private bool _confirmShown;

        private UIDocument _doc;
        private VisualElement _card;
        private Label _title, _body, _foot;
        private readonly List<Label> _steps = new List<Label>();
        private VisualElement _stepBox;
        private Button _next, _skip;

        // Cartão móvel (2026-12-24, Marcus: "o tutorial fica em cima da seleção de magia e não é possível mover a UI").
        // Arrastar pelo título move o cartão; "-" recolhe só o título. Enquanto o jogador não arrasta, o cartão
        // sai de baixo de qualquer janela aberta da HUD (gaveta de magia, incrementos, ficha) e volta depois.
        private const float CardGap = 8f;
        private VisualElement _header, _content;
        private Button _collapse;
        private bool _collapsed, _userMoved, _dragging, _dodging;
        private int _dragPointer = -1;
        private Vector2 _dragFrom, _cardFrom;
        private Rect _lastDodge;

        private static readonly string[] Titles =
        {
            "Rodada 1 de 3 · Movimento",
            "Rodada 2 de 3 · Dano",
            "Rodada 3 de 3 · Reações e atrasos",
        };

        public void Init(Unit hero, Unit dummy, Unit beast, List<Unit> units, RoundManager round, PlanningController planner,
                         BattleHUD hud, GridManager grid)
        {
            _hero = hero; _dummy = dummy; _beast = beast; _units = units; _round = round; _planner = planner; _hud = hud; _grid = grid;
            GameLog.SetSuppressed(true);
            BuildCard();
            BeginLesson(0);
        }

        // ---------------------------------------------------------------- cartão
        private void BuildCard()
        {
            var settings = Resources.Load<PanelSettings>(PangeaScreen.PanelSettingsResource);
            if (settings == null) return;
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = settings;
            _doc.sortingOrder = 4400;
            var root = _doc.rootVisualElement;
            var theme = Resources.Load<StyleSheet>("UI/Theme/PangeaTheme");
            if (theme != null) root.styleSheets.Add(theme);
            root.AddToClassList("pg-theme");
            PangeaSkirmish.UI.PangeaKit.Popup(root);
            PangeaScreen.ApplyPlatformClasses(root);
            root.pickingMode = PickingMode.Ignore;

            _card = new VisualElement();
            _card.AddToClassList("pg-panel"); _card.AddToClassList("kit-box");
            var s = _card.style;
            s.position = Position.Absolute; s.right = Length.Percent(1); s.top = Length.Percent(2); s.width = Length.Percent(27);   // canto direito: a esquerda tem a ficha da unidade
                        root.Add(_card);

            // Cabeçalho: título (puxador de arrastar) e botão de recolher.
            _header = new VisualElement { tooltip = "Arraste para mover" };
            _header.style.flexDirection = FlexDirection.Row; _header.style.alignItems = Align.FlexStart; _header.style.marginBottom = 4;
            _title = new Label(); _title.style.unityFontStyleAndWeight = FontStyle.Bold;
            _title.style.color = new Color(0.788f, 0.643f, 0.361f); _title.style.fontSize = 15;
            _title.style.flexGrow = 1; _title.style.flexShrink = 1; _title.style.whiteSpace = WhiteSpace.Normal;
            _title.pickingMode = PickingMode.Ignore;   // o clique cai no cabeçalho, que arrasta
            _collapse = new Button(ToggleCollapse) { text = "-", tooltip = "Recolher" };
            _collapse.AddToClassList("pg-button");
            _collapse.style.width = 26; _collapse.style.height = 22; _collapse.style.marginLeft = 6;
            _collapse.style.paddingLeft = 0; _collapse.style.paddingRight = 0; _collapse.style.flexShrink = 0;
            _header.Add(_title); _header.Add(_collapse);
            _header.RegisterCallback<PointerDownEvent>(OnHeaderDown);
            _header.RegisterCallback<PointerMoveEvent>(OnHeaderMove);
            _header.RegisterCallback<PointerUpEvent>(OnHeaderUp);
            _header.RegisterCallback<PointerCaptureOutEvent>(_ => { _dragging = false; _dragPointer = -1; });
            _content = new VisualElement();
            _body = new Label(); _body.AddToClassList("kit-text"); _body.style.color = Color.white; _body.style.whiteSpace = WhiteSpace.Normal; _body.enableRichText = true; _body.style.marginBottom = 6;
            _stepBox = new VisualElement();
            _foot = new Label(); _foot.style.whiteSpace = WhiteSpace.Normal; _foot.enableRichText = true;
            _foot.style.color = new Color(1f, 0.70f, 0.35f); _foot.style.marginTop = 4;
            _next = new Button(OnNext) { text = "Próxima rodada" };
            _next.AddToClassList("pg-button"); _next.style.height = 36; _next.style.marginTop = 6;
            _skip = new Button(OnSkip) { text = "Pular tutorial" };
            _skip.AddToClassList("pg-button"); _skip.style.height = 28; _skip.style.marginTop = 6; _skip.style.fontSize = 11;
            _content.Add(_body); _content.Add(_stepBox); _content.Add(_foot); _content.Add(_next); _content.Add(_skip);
            _card.Add(_header); _card.Add(_content);
        }

        // ---------------------------------------------------------------- mover e recolher o cartão
        private void ToggleCollapse()
        {
            _collapsed = !_collapsed;
            _content.style.display = _collapsed ? DisplayStyle.None : DisplayStyle.Flex;
            _collapse.text = _collapsed ? "+" : "-";
            _collapse.tooltip = _collapsed ? "Abrir" : "Recolher";
        }

        /// <summary>Abre o cartão recolhido (rodada nova ou resultado: o jogador precisa ler).</summary>
        private void Expand() { if (_collapsed) ToggleCollapse(); }

        private void OnHeaderDown(PointerDownEvent e)
        {
            if (e.button != 0 || _card == null || _card.parent == null) return;
            if (e.target is VisualElement t && (t == _collapse || _collapse.Contains(t))) return;
            var wb = _card.worldBound;
            _cardFrom = _card.parent.WorldToLocal(new Vector2(wb.xMin, wb.yMin));
            _dragFrom = e.position;
            _dragging = true; _dragPointer = e.pointerId;
            _header.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnHeaderMove(PointerMoveEvent e)
        {
            if (!_dragging || e.pointerId != _dragPointer) return;
            Vector2 d = (Vector2)e.position - _dragFrom;
            if (!_userMoved && d.sqrMagnitude < 9f) return;   // tremida de clique não conta como arrasto
            _userMoved = true; _dodging = false;
            PlaceCard(_cardFrom + d);
            e.StopPropagation();
        }

        private void OnHeaderUp(PointerUpEvent e)
        {
            if (e.pointerId != _dragPointer) return;
            _dragging = false; _dragPointer = -1;
            if (_header.HasPointerCapture(e.pointerId)) _header.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        /// <summary>Põe o canto superior esquerdo do cartão em <paramref name="topLeft"/> (coordenadas da tela do
        /// documento), sempre com o cabeçalho dentro da tela.</summary>
        private void PlaceCard(Vector2 topLeft)
        {
            var root = _card.parent;
            float w = root.layout.width, h = root.layout.height;
            var size = _card.layout.size;
            if (float.IsNaN(w) || float.IsNaN(h)) return;
            topLeft.x = Mathf.Clamp(topLeft.x, 0f, Mathf.Max(0f, w - size.x));
            topLeft.y = Mathf.Clamp(topLeft.y, 0f, Mathf.Max(0f, h - Mathf.Min(size.y, 40f)));
            var s = _card.style;
            s.right = StyleKeyword.Auto; s.left = topLeft.x; s.top = topLeft.y;
        }

        private void ResetCardPosition()
        {
            var s = _card.style;
            s.left = StyleKeyword.Null; s.right = Length.Percent(1); s.top = Length.Percent(2);
        }

        /// <summary>
        /// Enquanto o jogador não arrastou o cartão: se uma janela da HUD abrir no lugar dele, ele vai para o lado
        /// esquerdo dela (ou para baixo, se não couber) e volta ao canto quando ela fecha.
        /// </summary>
        private void KeepClearOfPopups()
        {
            if (_card == null || _card.panel == null || _card.parent == null || _userMoved || _dragging) return;
            var pop = _hud != null ? _hud.OpenPopup : null;
            if (pop == null || pop.panel != _card.panel || float.IsNaN(pop.worldBound.width) || pop.worldBound.width <= 0f)
            {
                if (_dodging) { _dodging = false; ResetCardPosition(); }
                return;
            }
            var root = _card.parent;
            var pb = root.WorldToLocal(pop.worldBound);
            if (_dodging && pb == _lastDodge) return;
            float w = root.layout.width, cw = _card.layout.width;
            if (float.IsNaN(w) || float.IsNaN(cw)) return;
            // Só sai do lugar se de fato encostar na janela.
            if (!_dodging && !pop.worldBound.Overlaps(_card.worldBound)) return;
            var s = _card.style;
            s.left = StyleKeyword.Null;
            if (pb.xMin - CardGap >= cw + CardGap) { s.right = w - pb.xMin + CardGap; s.top = pb.yMin; }   // à esquerda
            else { s.right = Mathf.Max(0f, w - pb.xMax); s.top = pb.yMax + CardGap; }                     // embaixo
            _dodging = true; _lastDodge = pb;
        }

        private void SetSteps(params string[] texts)
        {
            _stepBox.Clear(); _steps.Clear();
            foreach (var t in texts)
            {
                var l = new Label(t); l.style.whiteSpace = WhiteSpace.Normal; l.enableRichText = true;
                _steps.Add(l); _stepBox.Add(l);
            }
        }

        private void Mark(int i, bool ok)
        {
            if (i < 0 || i >= _steps.Count) return;
            string raw = _steps[i].text; if (raw.StartsWith("✔ ") || raw.StartsWith("☐ ")) raw = raw.Substring(2);
            _steps[i].text = (ok ? "✔ " : "☐ ") + raw;
            _steps[i].style.color = ok ? new Color(0.55f, 0.9f, 0.55f) : Color.white;
        }

        // ---------------------------------------------------------------- rodadas
        private int Capacity => Tuning.Get().maxQueueTicks;

        private void BeginLesson(int n)
        {
            _lesson = n; _stage = Stage.Planning; _confirmShown = false;
            _roundAtStart = _round.RoundNumber;
            Time.timeScale = 1f;

            // Estado limpo: herói no centro, vida/Mana/Stamina cheias, plano vazio.
            _hero.TeleportTo(new Vector2Int(16, 15));
            _hero.currentHP = _hero.stats.MaxHP; _hero.currentMana = _hero.stats.MaxMana;
            _hero.currentStamina = _hero.stats.MaxStamina; _hero.remainingReactions = 1;
            _heroX0 = _hero.anchor.x; _heroY0 = _hero.anchor.y;
            _dummy.currentHP = _dummy.stats.MaxHP;

            bool beastRound = n == 2;
            if (beastRound)
            {
                _units.Remove(_dummy);
                _dummy.gameObject.SetActive(false);
                if (!_beast.gameObject.activeSelf) _beast.gameObject.SetActive(true);
                if (!_units.Contains(_beast)) _units.Add(_beast);
                UnitRegistry.Unregister(_dummy); UnitRegistry.Register(2, _beast);
                _beast.TeleportTo(new Vector2Int(34, 15));   // vão de 9 células: ela precisa se aproximar
                _beast.currentHP = _beast.stats.MaxHP; _beast.currentStamina = 10; _beast.remainingReactions = 1;
            }
            else
            {
                _dummy.TeleportTo(new Vector2Int(28, 15));   // corpo médio = 9 células: vão de 3 até o herói
            }
            _dummyHp0 = _dummy.currentHP; _beastHp0 = _beast.currentHP; _heroHp0 = _hero.currentHP;
            _reactions0 = _round.ReactionsApplied;

            // A fera só age na rodada 3; antes a barra de ações mostra só o que a rodada usa.
            TutorialHud.BeastIdle = !beastRound;
            string[] actions = n == 0 ? new[] { "move", "spell", "wait" }
                             : n == 1 ? new[] { "move", "attack", "spell", "wait" }
                                      : new[] { "move", "attack", "wait" };
            TutorialHud.Show(actions, new[] { "undo", "clear" }, true, true);
            TutorialHud.BlockPlanInput = false;

            _hero.ResetPlan();
            _round.TutorialReplan();
            _planner.End(); _planner.Begin(_hero);
            _planner.RebuildActionBar();
            _hud.SetTutorialVisibility();

            _title.text = Titles[n];
            if (n == 0)
            {
                _body.text = $"Monte as <b>{Capacity} ações</b> da barra de baixo. Cada ação ocupa um espaço da fila; o round só roda depois que a barra enche e você <b>Confirma</b>.";
                SetSteps("☐ <b>Andar</b>: clique em Mover e em um tile (gasta ações)", "☐ <b>Magia</b>: use <b>Salto</b> ou <b>Passo do vento</b> para ganhar distância", $"☐ Encher a barra com {Capacity} ações");
            }
            else if (n == 1)
            {
                _body.text = "Agora o <b>boneco de treino</b> aguarda parado. Use a <b>arma</b> e uma <b>magia</b> de dano; arma gasta Stamina, magia gasta Mana.";
                SetSteps("☐ <b>Andar</b> até ficar ao lado do boneco", "☐ <b>Atacar</b> com o machado", "☐ Conjurar <b>Brasa</b> (Fogo) no boneco", $"☐ Encher a barra com {Capacity} ações");
            }
            else
            {
                _body.text = "A <b>fera</b> vai atacar. Monte as ações e confirme; quando a janela <b>REAGIR</b> abrir, escolha <b>Contra-atacar</b>, <b>Esquivar</b> ou <b>Bloquear</b>. Contra-atacar acerta primeiro e <b>atrasa a ação dela em 1 ação</b>.";
                SetSteps("☐ Encher a barra com ações (Esperar serve)", "☐ Confirmar o round", "☐ <b>Reagir</b> na janela REAGIR");
            }
            _foot.text = "";
            _next.style.display = DisplayStyle.None;
            _skip.style.display = DisplayStyle.Flex;
            _card.style.display = DisplayStyle.Flex;
            Expand();
        }

        private bool HasMagic(params string[] ids)
        {
            foreach (var a in _hero.actionSequence)
                if (a.Type == ActionType.Spell && a.Index < _hero.plannedSpells.Count)
                    foreach (var id in ids) if (_hero.plannedSpells[a.Index].SpellId == id) return true;
            return false;
        }

        private bool Has(ActionType t) => _hero.actionSequence.Exists(a => a.Type == t);

        private void Update()
        {
            if (_hero == null) return;
            // Boneco e fera de treino nunca morrem; aliado/boneco nunca reagem.
            if (_dummy != null) { _dummy.remainingReactions = 0; _dummy.currentStamina = 0; }
            if (_beast != null && _lesson != 2) { _beast.remainingReactions = 0; _beast.currentStamina = 0; }
            if (TutorialHud.Active && _hud != null) _hud.SetTutorialVisibility();
            KeepClearOfPopups();

            switch (_stage)
            {
                case Stage.Planning: UpdatePlanning(); break;
                case Stage.Resolving: UpdateResolving(); break;
            }
        }

        private void UpdatePlanning()
        {
            bool full = _hero.PlannedTicks() >= Capacity;
            if (_lesson == 0)
            {
                Mark(0, Has(ActionType.Move)); Mark(1, HasMagic("Leap", "WindStep")); Mark(2, full);
            }
            else if (_lesson == 1)
            {
                var near = Has(ActionType.Move);
                Mark(0, near); Mark(1, Has(ActionType.Attack)); Mark(2, HasMagic("Ember")); Mark(3, full);
            }
            else Mark(0, full);

            bool goalsOk = _lesson == 0 ? Has(ActionType.Move) && HasMagic("Leap", "WindStep")
                         : _lesson == 1 ? Has(ActionType.Move) && Has(ActionType.Attack) && HasMagic("Ember")
                                         : true;
            bool canConfirm = full && goalsOk;
            if (canConfirm != _confirmShown)
            {
                _confirmShown = canConfirm;
                TutorialHud.RoundButtons = canConfirm ? new HashSet<string> { "confirm", "undo", "clear" } : new HashSet<string> { "undo", "clear" };
                _foot.text = canConfirm ? "Barra completa! Clique em <b>Confirmar</b> (ou Enter)." : "";
            }
            else if (!canConfirm)
            {
                _foot.text = full && !goalsOk ? "A barra está cheia, mas falta algo da lista. Desfaça (Backspace) e troque uma ação." : "";
            }

            if (_round.Phase != RoundPhase.Planning)
            {
                _stage = Stage.Resolving; TutorialHud.RoundButtons = new HashSet<string>();
                if (_lesson == 2) { Mark(1, true); }
                _foot.text = "";
            }
        }

        private void UpdateResolving()
        {
            if (_lesson == 2) Mark(2, _round.ReactionsApplied > _reactions0);
            if (_round.Phase != RoundPhase.Planning || _round.RoundNumber <= _roundAtStart) return;
            ShowFeedback();
        }

        private void ShowFeedback()
        {
            _stage = Stage.Feedback;
            TutorialHud.BlockPlanInput = true;
            TutorialHud.RoundButtons = new HashSet<string>();   // sem Confirmar/Desfazer sobre o cartão de resultado
            _hud.HideReactionMenu(); _hud.HidePrompt();
            bool lastLesson = _lesson == 2;
            string text; bool ok = true;
            if (_lesson == 0)
            {
                int moved = Mathf.Max(Mathf.Abs(_hero.anchor.x - _heroX0), Mathf.Abs(_hero.anchor.y - _heroY0));
                text = $"Você se deslocou <b>{moved} tiles</b> em {Capacity} ações. Andar custa ações (uma andada por ação); a magia de movimento cobre mais chão por menos ações.";
            }
            else if (_lesson == 1)
            {
                int dealt = _dummyHp0 - _dummy.currentHP;
                ok = dealt > 0;
                text = ok ? $"O boneco perdeu <b>{dealt} de vida</b> ({_dummy.currentHP}/{_dummy.stats.MaxHP}). A arma depende da STR e gasta Stamina; Brasa depende da INT e gasta Mana."
                          : "Nenhum dano chegou ao boneco: ele ficou longe demais. Tente de novo chegando ao lado dele.";
            }
            else
            {
                bool reacted = _round.ReactionsApplied > _reactions0;
                ok = reacted;
                if (!reacted) text = "O round passou sem você reagir. Tente de novo e escolha uma reação na janela REAGIR.";
                else if (_round.LastReaction == ReactionKind.CounterAttack)
                    text = $"Você usou <b>Contra-atacar</b>: bateu primeiro (fera com {_beast.currentHP}/{_beast.stats.MaxHP}) e <b>atrasou a ação dela em 1 ação</b>. Só vale 1 reação por round e custa Stamina.";
                else
                    text = $"Você usou <b>{PlanningController.ReactionName(_round.LastReaction)}</b> e evitou parte do golpe (vida {_hero.currentHP}/{_hero.stats.MaxHP}). Tente Contra-atacar depois para atrasar a ação da fera em 1 ação.";
            }
            _body.text = text;
            _stepBox.Clear(); _steps.Clear();
            _foot.text = "";
            _next.text = !ok ? "Tentar de novo" : lastLesson ? "Terminar" : "Próxima rodada";
            _next.style.display = DisplayStyle.Flex;
            Expand();
        }

        /// <summary>Rodada atual (0..2) e se o cartão de feedback está aberto (testes).</summary>
        public int Lesson => _lesson;
        public bool InFeedback => _stage == Stage.Feedback;
        public bool InSandbox => _stage == Stage.Finale;

        public void Continue() => OnNext();

        private void OnNext()
        {
            if (_stage == Stage.Finale) { _card.style.display = DisplayStyle.None; return; }
            if (_stage != Stage.Feedback) return;
            bool retry = _next.text == "Tentar de novo";
            if (retry) { BeginLesson(_lesson); return; }
            if (_lesson < 2) { BeginLesson(_lesson + 1); return; }
            EnterSandbox();
        }

        private void OnSkip()
        {
            QuickTutorial.MarkDone();
            QuickTutorial.ReturnToMenu();
        }

        // ---------------------------------------------------------------- fim: Sandbox livre
        private void EnterSandbox()
        {
            _stage = Stage.Finale;
            QuickTutorial.MarkDone();
            // Só o herói, sem fera: a sala vira o Sandbox (round de 30 s, sem derrota) com a HUD toda liberada.
            _units.Remove(_beast); _units.Remove(_dummy);
            _beast.gameObject.SetActive(false);
            _dummy.gameObject.SetActive(true); _units.Add(_dummy);
            UnitRegistry.Unregister(_beast); UnitRegistry.Register(2, _dummy);
            _dummy.TeleportTo(new Vector2Int(28, 15));
            _hero.ResetPlan();
            _round.TutorialReplan();   // precisa rodar com TutorialSession ainda ativa
            TutorialHud.Clear();
            QuickTutorial.Deactivate();
            SandboxLauncher.BeginFromQuickTutorial();
            _round.planningTime = SandboxLauncher.RoundSeconds;
            if (SandboxController.Instance == null)
            {
                // Objeto próprio: o SandboxController cria o UIDocument dele e este objeto já tem o do cartão do tutorial.
                new GameObject("SandboxController").AddComponent<SandboxController>().Init(_planner);
            }
            _planner.End(); _planner.Begin(_hero); _planner.RebuildActionBar();
            GameLog.SetSuppressed(false);
            TutorialHud.BlockPlanInput = false;

            _title.text = "Tutorial concluído";
            _body.text = "Agora você está no <b>Sandbox</b>: toda a interface está liberada para treinar à vontade, com um boneco de treino no mapa.";
            _stepBox.Clear(); _steps.Clear();
            _foot.text = "Para sair: aperte <b>Esc</b> e escolha <b>Sair da sala</b>. Depois crie seu nome e seu personagem em <b>Perfil e personagens</b>.";
            _next.text = "Entendi"; _next.style.display = DisplayStyle.Flex;
            _skip.style.display = DisplayStyle.None;
            Expand();
        }

        private void OnDestroy()
        {
            GameLog.SetSuppressed(false);
            if (QuickTutorial.Active) QuickTutorial.Deactivate();
        }
    }
}
