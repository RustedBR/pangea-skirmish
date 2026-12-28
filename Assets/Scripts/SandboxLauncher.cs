using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using PangeaSkirmish.UI;

namespace PangeaSkirmish
{
    /// <summary>
    /// Sala Sandbox (2026-11-30): batalha local (loopback, sem rede) só com o seu personagem do perfil.
    /// Sem inimigos, sem fim de partida e sem limite de rounds; o round passa sozinho a cada 30 s.
    /// Sai pelo Esc → "Sair da sala". Estado estático como o do tutorial: o menu principal sempre desliga.
    /// </summary>
    public static class SandboxLauncher
    {
        public const float RoundSeconds = 30f;

        public static bool Active { get; private set; }

        /// <summary>Menu do Esc aberto: o planejamento ignora cliques no mapa.</summary>
        public static bool MenuOpen => SandboxController.Instance != null && SandboxController.Instance.IsMenuOpen;

        /// <summary>Botão "Sandbox" do menu principal.</summary>
        public static void Start()
        {
            TutorialLauncher.Deactivate();
            if (!Scenario) { Active = false; SandboxMatch.Begin(SandboxMatch.Mode); return; }
            SandboxMatch.Stop();
            Active = true;
            RuntimeMultiplayerSession.IsMultiplayer = false;   // só loopback
            SceneManager.LoadScene("Battle", LoadSceneMode.Single);
        }

        /// <summary>Muda o modo da sala.</summary>
        public static void Pick(SandboxMode mode) { TutorialLauncher.Deactivate(); Active = false; SandboxMatch.Begin(mode); }

        /// <summary>Um cenário de depuração do editor foi pedido: ele usa a sala antiga, sem rede.</summary>
        private static bool Scenario
        {
            get
            {
#if UNITY_EDITOR
                return ArmyScenario.Pending || BattleScenario.Pending || LeapScenario.Pending || DefenseScenario.Pending || WallScenario.Pending;
#else
                return false;
#endif
            }
        }

        public static void Deactivate() { Active = false; SandboxMatch.Stop(); BattleScenario.Stop(); ArmyScenario.Stop(); }

        /// <summary>O tutorial rápido terminou: a sala atual passa a ser o Sandbox (round de 30 s, sem derrota).</summary>
        public static void BeginFromQuickTutorial() { Active = true; }

        /// <summary>"Sair da sala": volta ao menu principal.</summary>
        public static void ReturnToMenu()
        {
            Deactivate();
            Time.timeScale = 1f;
            SceneManager.LoadScene("MainMenu", LoadSceneMode.Single);
        }

        public static void ToggleMenu() { if (SandboxController.Instance != null) SandboxController.Instance.Toggle(); }

        /// <summary>Chamado pelo GameBootstrap.Start (quando Active): cria o seu personagem e começa o round.</summary>
        public static void Attach(GameBootstrap gb)
        {
            var grid = gb.MpGrid; var hud = gb.MpHUD; var planner = gb.MpPlanner; var round = gb.MpRoundManager;
            if (grid == null || hud == null || planner == null || round == null)
            {
                Debug.LogError("[Sandbox] Attach: componentes do bootstrap nulos — abortando.");
                Active = false;
                return;
            }
            var tuning = Tuning.Get();
            UnitRegistry.Clear();
            BattleScenario.Stop();
            ArmyScenario.Stop();
#if UNITY_EDITOR
            if (ArmyScenario.Pending) { ArmyScenario.Attach(grid, planner, round, hud); gb.gameObject.AddComponent<SandboxController>().Init(planner); return; }
#endif

            var preset = PlayerProfile.Selected ?? new CharacterPreset { presetName = "Herói" };
#if UNITY_EDITOR
            bool battle = BattleScenario.Pending;
            if (battle) preset = BattleScenario.HeroPreset();
#endif
            var go = new GameObject(preset.presetName);
            var u = go.AddComponent<Unit>();
            u.unitName = preset.presetName;
            u.team = Team.Player;
            u.ownerId = 0;
            u.isPlayerCharacter = true;
            u.weaponId = !string.IsNullOrEmpty(preset.weaponId) ? preset.weaponId : "Hatchet";
            Equipment.EnsureKit(preset);
            u.offhandId = preset.offhandId ?? ""; u.headId = preset.headId ?? "";
            u.torsoId = preset.torsoId ?? ""; u.legsId = preset.legsId ?? "";
            if (Equipment.IsTwoHanded(u.weaponId)) u.offhandId = "";
            u.modelId = preset.modelId ?? "";
            u.stats = (preset.stats ?? new UnitStatBlock()).ToAttributeStats();
#if UNITY_EDITOR
            bool leap = LeapScenario.Pending;
            bool defense = DefenseScenario.Pending;
            var heroAt = DefenseScenario.Pending ? DefenseScenario.HeroStart(new Vector2Int(16, 15)) : LeapScenario.HeroStart(new Vector2Int(16, 15));
#else
            const bool leap = false;
            var heroAt = new Vector2Int(16, 15);
#endif
#if UNITY_EDITOR
            if (battle) heroAt = BattleScenario.HeroStart(grid);
#endif
            // Floresta gerada: nasce no meio da clareira (o canto fixo pode cair em árvore ou penhasco).
            if (grid.Generated)
            {
                int fpH = u.stats.Footprint;
                var c = grid.Spawns.Count > 0 ? Vector2Int.FloorToInt(grid.Spawns[0].Rect.center) : new Vector2Int(grid.width / 2, grid.height / 2);   // planta: pela entrada do time
                heroAt = grid.NearestFreeAnchor(new Vector2Int(c.x - fpH / 2, c.y - fpH / 2), fpH);
            }
#if UNITY_EDITOR
            bool walls = WallScenario.Pending;
            if (walls) heroAt = WallScenario.HeroStart(grid);
#endif
            u.Init(grid, heroAt, tuning.playerTeamColor,
                !string.IsNullOrEmpty(preset.spritePath) ? preset.spritePath : CharacterSpriteCatalog.Default);
            UnitRegistry.Register(1, u);

            var units = new List<Unit> { u };
            round.planningTime = RoundSeconds;
            planner.Setup(grid, Camera.main, units);
            round.Setup(grid, planner, hud, Camera.main, Object.FindAnyObjectByType<CameraController>(), units, u,
                Object.FindAnyObjectByType<TileEffectManager>());
            gb.gameObject.AddComponent<SandboxController>().Init(planner);
#if UNITY_EDITOR
            if (leap) LeapScenario.Setup(grid, tuning, units, u);
            if (DefenseScenario.Pending) DefenseScenario.Setup(grid, tuning, units, u);
            if (leap || defense) LeapScenario.GrantArcaneSight(units);   // cenários de depuração: todo mundo com Visão arcana
            if (battle) BattleScenario.Setup(grid, tuning, units);
            if (walls) WallScenario.Setup(grid, tuning, units, u);
#endif
            round.Begin();
            Debug.Log("[Sandbox] sala sandbox iniciada.");
        }
    }

    /// <summary>
    /// Menu do jogo (Esc), em qualquer partida desde 2026-12-24. No Sandbox: trocar mapa e personagem, sair da sala. Em rede: continuar,
    /// ressincronizar com o anfitrião (2026-12-27) ou sair da partida — ela não para enquanto o menu está aberto.
    /// </summary>
    public class SandboxController : MonoBehaviour
    {
        public static SandboxController Instance { get; private set; }
        public bool IsMenuOpen { get; private set; }

        private PlanningController _planner;
        private UIDocument _doc;
        private VisualElement _overlay;

        public void Init(PlanningController planner)
        {
            Instance = this;
            _planner = planner;
            var settings = Resources.Load<PanelSettings>(PangeaScreen.PanelSettingsResource);
            if (settings == null) return;
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = settings;
            _doc.sortingOrder = 4500;   // acima da HUD
            var root = _doc.rootVisualElement;
            var theme = Resources.Load<StyleSheet>("UI/Theme/PangeaTheme");
            if (theme != null) root.styleSheets.Add(theme);
            root.AddToClassList("pg-theme");
            UI.PangeaKit.Popup(root);
            PangeaScreen.ApplyPlatformClasses(root);
            root.pickingMode = PickingMode.Ignore;

            _overlay = new VisualElement { name = "sandbox-menu" };
            _overlay.style.position = Position.Absolute;
            _overlay.style.left = 0; _overlay.style.right = 0; _overlay.style.top = 0; _overlay.style.bottom = 0;
            _overlay.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            _overlay.style.alignItems = Align.Center; _overlay.style.justifyContent = Justify.Center;

            _panel = new VisualElement();
            _panel.AddToClassList("pg-panel"); _panel.AddToClassList("kit-box");
            _panel.style.width = Length.Percent(BattleHUD.Phone ? 60 : 32); _panel.style.minWidth = 240; _panel.style.maxHeight = Length.Percent(96);   // no celular a letra é maior: "Ressincronizar com o anfitrião" não cabia
            _overlay.Add(_panel);
            root.Add(_overlay);
            ShowMain();
            SetOpen(false);
        }

        private VisualElement _panel;
        private UI.PangeaScreen _editor;

        private Button Btn(string text, System.Action onClick, string extraClass = null)
        {
            var b = new Button(onClick) { text = text };
            b.AddToClassList("pg-button");
            if (extraClass != null) b.AddToClassList(extraClass);
            b.style.height = 44; b.style.marginBottom = 8;
            _panel.Add(b);
            return b;
        }

        /// <summary>Página com muitos botões: no celular o painel ocupa quase a tela toda.</summary>
        private void Wide(bool on) => _panel.style.width = Length.Percent(BattleHUD.Phone ? (on ? 94 : 60) : 32);

        private void Header(string title, string info)
        {
            _panel.Clear(); Wide(false);
            var t = new Label(title); t.AddToClassList("kit-title2"); _panel.Add(t);
            if (string.IsNullOrEmpty(info)) return;
            var l = new Label(info); l.AddToClassList("kit-text"); l.style.whiteSpace = WhiteSpace.Normal; l.style.marginBottom = 10;
            _panel.Add(l);
        }

        /// <summary>Página principal do menu do Esc.</summary>
        private void ShowMain()
        {
            if (RuntimeMultiplayerSession.IsMultiplayer && !SandboxMatch.Active)
            {
                Header("MENU", "A partida continua enquanto este menu está aberto.\nF1, F2 e F3 mudam o que aparece na tela.");
                Btn("Continuar", Toggle);
                var sync = LockstepBattleSync.Instance;   // antes da batalha (posicionamento) não há o que ressincronizar
                if (sync != null) Btn(sync.IsServer ? "Ressincronizar todos" : "Ressincronizar com o anfitrião", () => { SetOpen(false); sync.RequestResync(); });
                Btn("Sair da partida", () => { SetOpen(false); Object.FindAnyObjectByType<BattleHUD>()?.AskLeave(); }, "pg-button--danger");
                return;
            }
            var c = PlayerProfile.Selected; bool match = SandboxMatch.Active;
            int allies = SandboxMatch.Extras.FindAll(e => e.Ally).Count, foes = SandboxMatch.Extras.Count - allies;
            Header("SANDBOX", (match ? $"<b>{SandboxMatch.Name(SandboxMatch.Mode)}</b>: {SandboxMatch.About(SandboxMatch.Mode)}" : $"Sem inimigos e sem limite de rounds. O round passa a cada {SandboxLauncher.RoundSeconds:0} s.") +
                              (c != null ? $"\nPersonagem: {c.presetName}" : "") + $"\nMapa: {BattlePlan.Name(CurrentPlan)}" + (match ? $"\nAdicionados: {allies} aliado{(allies == 1 ? "" : "s")}, {foes} inimigo{(foes == 1 ? "" : "s")}" : "") +
                              "\nF1, F2 e F3 mudam o que aparece na tela.");
            Btn("Continuar", Toggle);
            Btn("Mudar modo", ShowModes);
            if (match)
            {
                Btn("Adicionar inimigos e aliados", ShowAdd, "pg-button--primary");
                if (SandboxMatch.CanSkip) Btn("Vencer e ir para a exploração", () => { SetOpen(false); SandboxMatch.SkipToExplore(); });
                Btn("Recomeçar a sala", SandboxLauncher.Start);
            }
            Btn("Trocar mapa", ShowMaps);
            Btn("Trocar personagem", ShowCharacters);
            Btn("Sair da sala", SandboxLauncher.ReturnToMenu, "pg-button--danger");
        }

        /// <summary>Os modos: escolher um recomeça a sala com as regras dele e as unidades que você já pôs.</summary>
        private void ShowModes()
        {
            Header("MUDAR MODO", "A sala recomeça. As unidades que você adicionou continuam.");
            foreach (SandboxMode m in System.Enum.GetValues(typeof(SandboxMode)))
            {
                var mode = m; bool cur = SandboxMatch.Active && SandboxMatch.Mode == m;
                Btn((cur ? "✔ " : "") + SandboxMatch.Name(m), () => { SandboxLauncher.Pick(mode); }, cur ? "pg-button--primary" : null).style.marginBottom = 0;
                var l = new Label(SandboxMatch.About(m)); l.AddToClassList("kit-text"); l.style.whiteSpace = WhiteSpace.Normal; l.style.marginBottom = 10; _panel.Add(l);
            }
            Btn("Voltar", ShowMain);
        }

        // O que o próximo clique em "Adicionar" põe na sala: fica lembrado enquanto o menu existir.
        private static bool _addAlly; private static BeastAI.BeastSize _addSize = BeastAI.BeastSize.Medium; private static int _addLevel = 1;

        private void Choice(string label, params (string text, bool on, System.Action act)[] opts)
        {
            var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row; row.style.alignItems = Align.Center; row.style.marginBottom = 6;
            var l = new Label(label); l.AddToClassList("kit-text"); l.style.width = Length.Percent(22); row.Add(l);
            foreach (var o in opts)
            {
                var act = o.act; var b = new Button(() => { act(); ShowAdd(); }) { text = o.text }; b.AddToClassList("pg-button"); if (o.on) b.AddToClassList("pg-button--primary");
                b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.height = 38; if (BattleHUD.Phone) b.style.fontSize = 14; b.style.marginLeft = 2; b.style.marginRight = 2; b.style.paddingLeft = b.style.paddingRight = 2; row.Add(b);
            }
            _panel.Add(row);
        }

        /// <summary>Cada clique numa fera ou num herói põe mais um na sala, no próximo planejamento.</summary>
        private void ShowAdd()
        {
            int n = SandboxMatch.Extras.Count, wait = SandboxMatch.Waiting;
            Header("ADICIONAR", $"Cada clique põe mais um perto de você ({n} de {SandboxMatch.MaxExtras})." + (wait > 0 ? $" {wait} entra{(wait == 1 ? "" : "m")} ao fechar o menu, no planejamento." : ""));
            Wide(true); bool phone = BattleHUD.Phone;
            Choice("Lado", ("Inimigo", !_addAlly, () => _addAlly = false), ("Aliado", _addAlly, () => _addAlly = true));
            var lv = new (string, bool, System.Action)[5]; for (int i = 0; i < 5; i++) { int k = i + 1; lv[i] = (k.ToString(), _addLevel == k, () => _addLevel = k); }
            Choice("Força", lv);
            Choice("Fera", ("Pequena", _addSize == BeastAI.BeastSize.Small, () => _addSize = BeastAI.BeastSize.Small), ("Média", _addSize == BeastAI.BeastSize.Medium, () => _addSize = BeastAI.BeastSize.Medium), ("Grande", _addSize == BeastAI.BeastSize.Large, () => _addSize = BeastAI.BeastSize.Large));
            var grid = new VisualElement { name = "sandbox-add" }; grid.style.flexDirection = FlexDirection.Row; grid.style.flexWrap = Wrap.Wrap; grid.style.marginBottom = 8; _panel.Add(grid);
            void Put(string text, SandboxMatch.Extra e)
            {
                var b = new Button(() => { e.Ally = _addAlly; e.Level = _addLevel; e.Size = _addSize; SandboxMatch.Add(e); ShowAdd(); }) { text = "+ " + text };
                b.AddToClassList("pg-button"); b.style.width = Length.Percent(phone ? 24f : 49f); b.style.marginRight = Length.Percent(1); b.style.height = phone ? 40 : 36; if (phone) b.style.fontSize = 13; b.style.marginBottom = 4; b.style.marginLeft = 0; b.style.paddingLeft = b.style.paddingRight = 4;
                b.SetEnabled(n < SandboxMatch.MaxExtras); grid.Add(b);
            }
            Put("Fera bruta", new SandboxMatch.Extra { Role = BeastRole.Brute }); Put("Fera conjuradora", new SandboxMatch.Extra { Role = BeastRole.Caster });
            Put("Fera suporte", new SandboxMatch.Extra { Role = BeastRole.Support }); Put("Fera escaramuçadora", new SandboxMatch.Extra { Role = BeastRole.Skirmisher });
            for (int i = 0; i < QuickBuilds.All.Length; i++) Put(QuickBuilds.All[i].Name, new SandboxMatch.Extra { Hero = i });
            if (n > 0) Btn(phone ? "Tirar todos" : "Tirar todos (recomeça a sala)", () => { SandboxMatch.Extras.Clear(); SandboxLauncher.Start(); }, "pg-button--danger");
            Btn("Voltar", ShowMain);
        }

        /// <summary>A planta do mapa em jogo.</summary>
        private static PlanKind CurrentPlan
        {
            get { var g = Object.FindAnyObjectByType<GridManager>(); return g != null ? (PlanKind)g.GenPlan : PlanKind.None; }
        }

        /// <summary>
        /// Lista as plantas de batalha (2026-12-24, Marcus); escolher uma reabre a sala nela, com outro sorteio de objetos. A escolha vale para
        /// as próximas aberturas do Sandbox, até "Sortear".
        /// </summary>
        private void ShowMaps()
        {
            Header("TROCAR MAPA", "A sala recomeça no mapa escolhido. Escolher o mesmo mapa sorteia os objetos de novo.");
            var scroll = new ScrollView(); scroll.style.maxHeight = Length.Percent(60); scroll.style.marginBottom = 8;
            _panel.Add(scroll);
            var now = CurrentPlan;
            foreach (PlanKind kind in System.Enum.GetValues(typeof(PlanKind)))
            {
                var k = kind; bool any = k == PlanKind.None, cur = !any && k == now;
                var b = new Button(() => { MapPlanChoice.Forced = k; SandboxLauncher.Start(); }) { text = any ? "Sortear" : (cur ? "✔ " : "") + BattlePlan.Name(k) };
                b.AddToClassList("pg-button"); if (cur) b.AddToClassList("pg-button--primary");
                b.style.height = 40; b.style.marginBottom = 6;
                scroll.Add(b);
            }
            Btn("Voltar", ShowMain);
        }

        /// <summary>Lista os personagens do perfil; escolher um reabre a sala com ele.</summary>
        private void ShowCharacters()
        {
            Header("TROCAR PERSONAGEM", "A sala recomeça com o personagem escolhido.");
            var list = PlayerProfile.Data.characters;
            var scroll = new ScrollView(); scroll.style.maxHeight = Length.Percent(60); scroll.style.marginBottom = 8;
            _panel.Add(scroll);
            for (int i = 0; i < list.Count; i++)
            {
                int idx = i; var c = list[i];
                bool cur = idx == PlayerProfile.Data.selected;
                var b = new Button(() => { PlayerProfile.Select(idx); SandboxLauncher.Start(); })
                    { text = $"{(cur ? "✔ " : "")}{c.presetName}  ·  nível {PlayerProfile.Level(c)}" };
                b.AddToClassList("pg-button"); if (cur) b.AddToClassList("pg-button--primary");
                b.style.height = 40; b.style.marginBottom = 6;
                scroll.Add(b);
            }
            if (list.Count < PlayerProfile.MaxCharacters) Btn("Criar personagem", OpenEditor);
            Btn("Voltar", ShowMain);
        }

        /// <summary>Editor de personagem por cima da sala; ao confirmar, salva no perfil e reabre a sala com ele.</summary>
        private void OpenEditor()
        {
            if (_editor != null) return;
            if (PlayerProfile.Count >= PlayerProfile.MaxCharacters)
            { Header("CRIAR PERSONAGEM", $"O perfil já tem {PlayerProfile.MaxCharacters} personagens."); Btn("Voltar", ShowMain); return; }
            var ed = UI.PangeaScreen.Spawn<CharCreationHUD>("CharCreationHUD");
            if (ed == null) return;
            _editor = ed;
            ed.Document.sortingOrder = 5000;   // acima deste menu
            _overlay.style.display = DisplayStyle.None;
            ed.OnConfirmed = preset =>
            {
                int at = PlayerProfile.Put(-1, preset);
                CloseEditor();
                if (at >= 0) SandboxLauncher.Start();
                else { Header("CRIAR PERSONAGEM", "Não deu para salvar esse personagem."); Btn("Voltar", ShowMain); }
            };
            ed.OnCancelled = () => { CloseEditor(); ShowMain(); };
        }

        private void CloseEditor()
        {
            if (_editor != null) Destroy(_editor.gameObject);
            _editor = null;
            if (IsMenuOpen && _overlay != null) _overlay.style.display = DisplayStyle.Flex;
        }

        public void Toggle() => SetOpen(!IsMenuOpen);

        private void SetOpen(bool open)
        {
            if (!open && _editor != null) return;   // o editor fecha pelos botões dele
            IsMenuOpen = open;
            if (open) ShowMain();
            if (_overlay != null) _overlay.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void Update()
        {
            // Esc com mira armada é do planejamento (cancela a mira); sem nada armado, abre/fecha este menu.
            if (!PointerInput.BackThisFrame) return;
            if (_editor != null) return;   // editor aberto: o Esc é dele
            if (IsMenuOpen) { SetOpen(false); return; }
            if (_planner != null && (_planner.ConsumesBack || _planner.BackHandledFrame == Time.frameCount)) return;
            SetOpen(true);
        }

        // Não desliga o modo aqui: trocar/criar personagem recarrega a cena da Sandbox, e o OnDestroy da cena que
        // sai rodava antes do GameBootstrap da nova (que então subia como partida em rede). Quem desliga é o
        // menu principal (MainMenuManager) e o "Sair da sala".
        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
