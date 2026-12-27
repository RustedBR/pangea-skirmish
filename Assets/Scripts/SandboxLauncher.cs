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
            Active = true;
            RuntimeMultiplayerSession.IsMultiplayer = false;   // só loopback
            SceneManager.LoadScene("Battle", LoadSceneMode.Single);
        }

        public static void Deactivate() { Active = false; BattleScenario.Stop(); ArmyScenario.Stop(); }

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
            _panel.style.width = Length.Percent(BattleHUD.Phone ? 46 : 28); _panel.style.minWidth = 240;   // no celular a letra é maior: "Ressincronizar com o anfitrião" não cabia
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

        private void Header(string title, string info)
        {
            _panel.Clear();
            var t = new Label(title); t.AddToClassList("kit-title2"); _panel.Add(t);
            if (string.IsNullOrEmpty(info)) return;
            var l = new Label(info); l.AddToClassList("kit-text"); l.style.whiteSpace = WhiteSpace.Normal; l.style.marginBottom = 10;
            _panel.Add(l);
        }

        /// <summary>Página principal do menu do Esc.</summary>
        private void ShowMain()
        {
            if (RuntimeMultiplayerSession.IsMultiplayer)
            {
                Header("MENU", "A partida continua enquanto este menu está aberto.\nF1, F2 e F3 mudam o que aparece na tela.");
                Btn("Continuar", Toggle);
                var sync = LockstepBattleSync.Instance;   // antes da batalha (posicionamento) não há o que ressincronizar
                if (sync != null) Btn(sync.IsServer ? "Ressincronizar todos" : "Ressincronizar com o anfitrião", () => { SetOpen(false); sync.RequestResync(); });
                Btn("Sair da partida", () => { SetOpen(false); Object.FindAnyObjectByType<BattleHUD>()?.AskLeave(); }, "pg-button--danger");
                return;
            }
            var c = PlayerProfile.Selected;
            Header("SANDBOX", $"Sem inimigos e sem limite de rounds. O round passa a cada {SandboxLauncher.RoundSeconds:0} s." +
                              (c != null ? $"\nPersonagem: {c.presetName}" : "") + $"\nMapa: {BattlePlan.Name(CurrentPlan)}\nF1, F2 e F3 mudam o que aparece na tela.");
            Btn("Continuar", Toggle);
            Btn("Trocar mapa", ShowMaps);
            Btn("Trocar personagem", ShowCharacters);
            Btn("Criar personagem", OpenEditor);
            Btn("Sair da sala", SandboxLauncher.ReturnToMenu, "pg-button--danger");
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
