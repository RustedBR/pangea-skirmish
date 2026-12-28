using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using PangeaSkirmish.UI;

namespace PangeaSkirmish
{
    public class GameBootstrap : MonoBehaviour
    {
        [SerializeField] private GameTuning tuning;
        [SerializeField] private IsoConfig isoConfig;

        // Referências públicas para uso pelo PlacementSync e RoundManager em MP
        [HideInInspector] public GridManager MpGrid;
        [HideInInspector] public BattleHUD MpHUD;
        [HideInInspector] public PlanningController MpPlanner;
        [HideInInspector] public RoundManager MpRoundManager;

        /// <summary>Lado, em células, do mapa padrão da batalha.</summary>
        public const int DefaultMapSize = 90;

        private void Start()
        {
            // Volume na metade por padrao (web/build) — ajustavel num menu de opcoes futuro.
            AudioListener.volume = 0.5f;

            if (AudioManager.I == null) new GameObject("AudioManager", typeof(AudioManager));
            if (AudioManager.I != null && !AudioManager.I.StartBattleMusic()) AudioManager.I.PlayMusic(AudioManager.I.bgmBattle);
            if (tuning == null) tuning = RuntimeTuning.Active;
            if (tuning == null) tuning = Resources.Load<GameTuning>("GameTuning");
            if (tuning == null) tuning = ScriptableObject.CreateInstance<GameTuning>();
            RuntimeTuning.Active = tuning;
            AttributeStats.Formulas = tuning.statFormulas;

            if (isoConfig == null)
                isoConfig = Resources.Load<IsoConfig>("IsoConfig");
            if (isoConfig == null)
                isoConfig = ScriptableObject.CreateInstance<IsoConfig>();

            // Mapa padrão: 30×30 células (era 20×20; +50% de lado). O editor de mapas saiu do jogo.
            int gridW = DefaultMapSize;
            int gridH = DefaultMapSize;
            // Mapa pronto (testes e ferramentas); null = mapa padrão. Vem antes da câmera: o tamanho dele define o centro.
            var mapForBattle = RuntimeMap.Selected;
#if UNITY_EDITOR
            if (mapForBattle == null && WallScenario.Pending) mapForBattle = WallScenario.BuildMap(gridW, gridH);   // cenário das paredes
#endif
#if UNITY_EDITOR
            if (mapForBattle == null && ArmyScenario.Pending) mapForBattle = ArmyScenario.BuildMap();
#endif
            if (mapForBattle == null && ForestMapWanted()) mapForBattle = PlannedMap();
            if (mapForBattle != null) { gridW = mapForBattle.width; gridH = mapForBattle.height; }
            float halfW = isoConfig.TileUnitsW * 0.5f;
            float halfH = isoConfig.TileUnitsH * 0.5f;
            // Migração XY→XZ (2026-07-20): centro do grid em coordenadas XZ (chão).
            // X = largura do losango, Z = profundidade (era o Y do mundo XY).
            float centerX = ((gridW - 1) - (gridH - 1)) * 0.5f * halfW;
            float centerZ = -((gridW - 1) + (gridH - 1)) * 0.5f * halfH;

            var cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                cam = camGo.AddComponent<Camera>();
            }
            cam.orthographic = true;
            cam.orthographicSize = tuning.camInitialSize;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = tuning.battleBackgroundColor;

            var camCtrl = cam.gameObject.GetComponent<CameraController>();
            if (camCtrl == null) camCtrl = cam.gameObject.AddComponent<CameraController>();
            // Passa o centro do mapa em XZ (y=0); a altura da câmera é definida no Configure.
            camCtrl.Configure(cam, new Vector3(centerX, 0f, centerZ), cam.orthographicSize);
            camCtrl.followSpeed  = tuning.followSpeed;
            camCtrl.edgeMargin   = tuning.edgeMargin;
            camCtrl.edgePanSpeed = tuning.edgePanSpeed;
            camCtrl.dragSpeed    = tuning.dragSpeed;

            var gridGo = new GameObject("GridManager");
            var grid = gridGo.AddComponent<GridManager>();
            grid.iso = isoConfig;
            if (mapForBattle != null)
            {
                grid.sourceMap = mapForBattle;
            }
            grid.width  = gridW;
            grid.height = gridH;
            grid.Build();

            float panRangeX = (grid.width + grid.height) * halfW;
            float panRangeZ = (grid.width + grid.height) * halfH;
            // Migração XY→XZ: bounds em (X, Z) do mundo.
            camCtrl.SetPanBounds(new Vector2(centerX - panRangeX, centerZ - panRangeZ),
                                 new Vector2(centerX + panRangeX, centerZ + panRangeZ));

            BuildEventSystem();
            var hud = PangeaScreen.Spawn<BattleHUD>("BattleHUD");

            var planner = gameObject.AddComponent<PlanningController>();

            var round = gameObject.AddComponent<RoundManager>();
            round.planningTime    = RuntimeMultiplayerSession.IsMultiplayer && RuntimeMultiplayerSession.CurrentConfig != null
                ? RuntimeMultiplayerSession.CurrentConfig.planningTime : tuning.planningTime;
            round.zoomSize        = tuning.zoomSize;
            round.camMoveDuration = tuning.camMoveDuration;
            round.preActionPause  = tuning.preActionPause;
            round.postActionPause = tuning.postActionPause;
            round.initiativeHold  = tuning.initiativeHold;
            round.slotPause       = tuning.slotPause;
            round.bonusConfirmTime = tuning.bonusConfirmSeconds;
            round.bonusStepTime    = tuning.bonusStepSeconds;

            var tileFxGo = new GameObject("TileEffectManager");
            var tileFx = tileFxGo.AddComponent<TileEffectManager>();
            tileFx.Setup(grid, cam);

            // ---- Modo Multiplayer: terreno apenas, sem spawn de unidades ----
            // (O jogo é 100% multiplayer — o modo Single-Player foi removido em 2026-07-07.)
            UnitRegistry.Clear();
            MpGrid          = grid;
            MpHUD           = hud;
            MpPlanner       = planner;
            MpRoundManager  = round;

            // RoundManager e PlanningController ficam prontos mas NÃO começam
            // PlacementSync vai spawnar unidades e chamar Begin() via StartBattleClientRpc
            planner.Setup(grid, cam, new System.Collections.Generic.List<Unit>());
            round.Setup(grid, planner, hud, cam, camCtrl,
                new System.Collections.Generic.List<Unit>(), null, tileFx);

            // Tutorial (GDD-027): modo solo de tutorial — spawna jogador + fera e liga o director,
            // sem passar pelo PlacementSync (que é o fluxo multiplayer). Aditivo.
            if (TutorialLauncher.Active) { TutorialLauncher.Attach(this); return; }
            // Sandbox (2026-11-30): só o seu personagem, local, sem PlacementSync.
            // Tutorial rápido (2026-12-05): 3 rodadas no mapa do Sandbox, herói fixo.
            if (QuickTutorial.Active) { QuickTutorial.Attach(this); return; }
            if (SandboxLauncher.Active) { SandboxLauncher.Attach(this); return; }

            hud.ShowWaitingForPlacement();
            gameObject.AddComponent<SandboxController>().Init(planner);   // menu do Esc

            // Notificar PlacementSync de que o grid está pronto
            if (PlacementSync.Instance != null)
                PlacementSync.Instance.OnGridReady(grid, hud, cam, camCtrl, round, planner, tileFx, tuning);
            else
                StartCoroutine(HandGridWhenNetworked(() => PlacementSync.Instance.OnGridReady(grid, hud, cam, camCtrl, round, planner, tileFx, tuning)));
        }

        /// <summary>Quem entra com a partida em andamento pode ter a cena pronta antes de os objetos de rede chegarem: espera por eles (2026-12-27).</summary>
        private static System.Collections.IEnumerator HandGridWhenNetworked(System.Action hand)
        {
            for (float t = 20f; t > 0f && PlacementSync.Instance == null; t -= Time.unscaledDeltaTime) yield return null;
            if (PlacementSync.Instance != null) hand();
            else Debug.LogError("[GameBootstrap] MP: PlacementSync.Instance NULL na cena Battle — o objeto de rede nao sobreviveu a troca de cena; posicionamento nao inicia.");
        }

        /// <summary>
        /// Floresta por planta (2026-12-24). No multiplayer tudo sai do que todos já têm: a semente é o código da sala (o mapa nasce antes
        /// da semente da batalha) e o número de vagas da Roda é o máximo de jogadores da sala, não quem está nela agora.
        /// Tutoriais e cenários de depuração seguem no plano padrão (posições fixas).
        /// </summary>
        private static MapData PlannedMap()
        {
            bool mp = RuntimeMultiplayerSession.IsMultiplayer;
            if (SandboxMatch.Active && MapPlanChoice.Forced != PlanKind.None) return BattlePlan.Generate(MapPlanChoice.Forced, BattlePlan.LayerSeed(RuntimeMultiplayerSession.JoinCode, 1));
            if (mp && GameModes.IsCoop) return LayerMap(1);
            int seed = mp ? BattlePlan.LayerSeed(RuntimeMultiplayerSession.JoinCode, 1) : System.Environment.TickCount;
            bool ffa = mp && GameModes.Current == GameModes.PvpFreeForAll;
            var kind = BattlePlan.Pick(seed, ffa, false);
            if (!mp) kind = MapPlanChoice.Forced != PlanKind.None ? MapPlanChoice.Forced : BattlePlan.PickAny(seed);   // Sandbox: a do menu, ou qualquer uma
            int seats = mp && RuntimeMultiplayerSession.CurrentConfig != null ? RuntimeMultiplayerSession.CurrentConfig.maxPlayers : 4;
            Debug.Log($"[Mapa] {BattlePlan.Name(kind)}, semente {seed}");
            return BattlePlan.Generate(kind, seed, 0, seats);
        }

        /// <summary>Mapa de uma camada do cooperativo: sai do código da sala, então é igual em todos sem precisar viajar pela rede.</summary>
        public static MapData LayerMap(int layer)
        {
            var kind = BattlePlan.PickLayer(RuntimeMultiplayerSession.JoinCode, layer);
            Debug.Log($"[Mapa] camada {layer}: {BattlePlan.Name(kind)}");
            return BattlePlan.Generate(kind, BattlePlan.LayerSeed(RuntimeMultiplayerSession.JoinCode, layer));
        }

        /// <summary>Limites da câmera e foco no centro do mapa (partida nova ou mapa trocado).</summary>
        public static void FrameMap(GridManager grid, CameraController cam)
        {
            if (grid == null || cam == null || grid.iso == null) return;
            var c = FitPanBounds(grid, cam);
            cam.FocusOnArea(new Vector3(c.x, 0f, c.z), Tuning.Get().camInitialSize);
        }

        /// <summary>Só os limites da câmera, sem mexer nela (o mapa contínuo cresce e corta no meio da partida). Devolve o centro do mapa.</summary>
        public static Vector3 FitPanBounds(GridManager grid, CameraController cam)
        {
            if (grid == null || grid.iso == null) return Vector3.zero;
            float halfW = grid.iso.TileUnitsW * 0.5f, halfH = grid.iso.TileUnitsH * 0.5f;
            var c = grid.AnchorToWorldCenter(new Vector2Int(grid.width / 2, grid.height / 2), 1);
            float rx = (grid.width + grid.height) * halfW, rz = (grid.width + grid.height) * halfH;
            if (cam != null) cam.SetPanBounds(new Vector2(c.x - rx, c.z - rz), new Vector2(c.x + rx, c.z + rz));
            return c;
        }

        /// <summary>A batalha usa a floresta gerada? Não nos tutoriais nem nos cenários de depuração (posições fixas).</summary>
        private static bool ForestMapWanted()
        {
            if (TutorialLauncher.Active || QuickTutorial.Active) return false;
#if UNITY_EDITOR
            if (BattleScenario.Pending || LeapScenario.Pending || DefenseScenario.Pending || WallScenario.Pending) return false;
#endif
            return true;
        }

        private Unit CreateUnit(string name, Team team, Vector2Int anchor, Color teamColor,
            string resourcePath, GridManager grid, UnitStatBlock block,
            bool isPlayerChar = false, string weaponId = "")
        {
            var go = new GameObject(name);
            var u = go.AddComponent<Unit>();
            u.unitName = name;
            u.team = team;
            u.isPlayerCharacter = isPlayerChar;
            u.weaponId = weaponId; // Setar antes de Init
            u.stats = (block ?? new UnitStatBlock()).ToAttributeStats();
            u.Init(grid, anchor, teamColor, resourcePath);
            return u;
        }

        private void BuildEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            go.AddComponent<InputSystemUIInputModule>();
        }
    }
}
