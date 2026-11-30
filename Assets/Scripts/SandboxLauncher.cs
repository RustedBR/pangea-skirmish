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

        public static void Deactivate() { Active = false; }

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

            var preset = PlayerProfile.Selected ?? new CharacterPreset { presetName = "Herói" };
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
            u.Init(grid, new Vector2Int(16, 15), tuning.playerTeamColor,
                !string.IsNullOrEmpty(preset.spritePath) ? preset.spritePath : CharacterSpriteCatalog.Default);
            UnitRegistry.Register(1, u);

            var units = new List<Unit> { u };
            round.planningTime = RoundSeconds;
            planner.Setup(grid, Camera.main, units);
            round.Setup(grid, planner, hud, Camera.main, Object.FindAnyObjectByType<CameraController>(), units, u,
                Object.FindAnyObjectByType<TileEffectManager>());
            gb.gameObject.AddComponent<SandboxController>().Init(planner);
            round.Begin();
            Debug.Log("[Sandbox] sala sandbox iniciada.");
        }
    }

    /// <summary>Esc abre/fecha o menu da sala Sandbox (Continuar / Sair da sala).</summary>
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
            root.pickingMode = PickingMode.Ignore;

            _overlay = new VisualElement { name = "sandbox-menu" };
            _overlay.style.position = Position.Absolute;
            _overlay.style.left = 0; _overlay.style.right = 0; _overlay.style.top = 0; _overlay.style.bottom = 0;
            _overlay.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            _overlay.style.alignItems = Align.Center; _overlay.style.justifyContent = Justify.Center;

            var panel = new VisualElement();
            panel.AddToClassList("pg-panel");
            panel.style.width = Length.Percent(26); panel.style.minWidth = 220;
            panel.style.paddingTop = panel.style.paddingBottom = panel.style.paddingLeft = panel.style.paddingRight = 14;
            var title = new Label("SANDBOX");
            title.AddToClassList("pg-section");
            panel.Add(title);
            var info = new Label($"Sem inimigos e sem limite de rounds. O round passa a cada {SandboxLauncher.RoundSeconds:0} s.");
            info.AddToClassList("pg-subtitle"); info.style.whiteSpace = WhiteSpace.Normal; info.style.marginBottom = 10;
            panel.Add(info);
            var cont = new Button(Toggle) { text = "Continuar" };
            cont.AddToClassList("pg-button"); cont.style.height = 44; cont.style.marginBottom = 8;
            panel.Add(cont);
            var leave = new Button(SandboxLauncher.ReturnToMenu) { text = "Sair da sala" };
            leave.AddToClassList("pg-button"); leave.AddToClassList("pg-button--danger"); leave.style.height = 44;
            panel.Add(leave);
            _overlay.Add(panel);
            root.Add(_overlay);
            SetOpen(false);
        }

        public void Toggle() => SetOpen(!IsMenuOpen);

        private void SetOpen(bool open)
        {
            IsMenuOpen = open;
            if (_overlay != null) _overlay.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void Update()
        {
            // Esc com mira armada é do planejamento (cancela a mira); sem nada armado, abre/fecha este menu.
            if (!PointerInput.BackThisFrame) return;
            if (IsMenuOpen) { SetOpen(false); return; }
            if (_planner != null && (_planner.IsPicking || _planner.BackHandledFrame == Time.frameCount)) return;
            SetOpen(true);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (!SandboxLauncher.Active) return;
            // Saiu da cena por outro caminho: não deixa o modo ligado para a próxima partida.
            if (!gameObject.scene.isLoaded) SandboxLauncher.Deactivate();
        }
    }
}
