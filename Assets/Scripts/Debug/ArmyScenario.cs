using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace PangeaSkirmish
{
    /// <summary>
    /// Cenário de depuração "Batalha dos exércitos" (2026-12-24, Marcus), SOMENTE no editor. Cinco exércitos, um por corpo, todos contra
    /// todos, cada um com as mesmas dez versões de armas (50 personagens), numa Roda de 120 casas. Você assiste: a câmera é livre.
    /// Os soldados usam a IA simples das feras (BeastAI.Plan) — a busca completa pensa segundos por unidade e não cabe aqui.
    /// Todos agem ao mesmo tempo no round: na cascata de iniciativa, um de cada vez, um round levaria minutos.
    /// </summary>
    public static class ArmyScenario
    {
        /// <summary>A batalha em andamento é esta: inimizade por exército (teamId), sem jogador.</summary>
        public static bool Running { get; private set; }

        public const int MapSize = 120;
        public static readonly (string name, string body, Color color)[] Armies =
        {
            ("Aventureiros", "AventureiroFbx", new Color(0.35f, 0.65f, 0.96f)), ("Guerreiros", "GuerreiroFbx", new Color(0.96f, 0.49f, 0.31f)), ("Magos", "MagoFbx", new Color(0.96f, 0.82f, 0.35f)),
            ("Arqueiras", "ArqueiraFbx", new Color(0.71f, 0.49f, 0.94f)), ("Tanques", "TanqueFbx", new Color(0.39f, 0.83f, 0.60f)),
        };

        /// <summary>As dez versões: mão direita, mão esquerda e o nome curto do soldado.</summary>
        public static readonly (string right, string left, string name)[] Kits =
        {
            ("IronSword", "WoodenShield", "Espada e escudo"), ("IronSword", "IronSword", "Duas espadas"), ("Hatchet", "WoodenShield", "Machado e escudo"),
            ("IronSword", "Hatchet", "Espada e machado"), ("Hatchet", "Hatchet", "Dois machados"), ("IronAxe", "", "Machado grande"),
            ("ApprenticeWand", "WoodenShield", "Varinha e escudo"), ("ArcaneStaff", "", "Cajado"), ("ShortBow", "", "Arco curto"), ("LongBow", "", "Arco longo"),
        };

        public static string ArmyName(int team) => team >= 0 && team < Armies.Length ? Armies[team].name : "Ninguém";

        private static GameTuning _oldTuning;

        public static void Stop()
        {
            if (!Running) return;
            Running = false;
            if (_oldTuning != null) RuntimeTuning.Active = _oldTuning;
            _oldTuning = null;
        }

        /// <summary>Um soldado pronto para virar unidade: 15 pontos de atributo, como os heróis prontos.</summary>
        public static CharacterPreset Soldier(int army, int kit)
        {
            var (right, left, name) = Kits[kit]; var w = WeaponCatalog.Get(right); bool ranged = w != null && w.KindRange > 0; var k = Equipment.StarterKit(right);
            return new CharacterPreset
            {
                presetName = name, modelId = Armies[army].body, spritePath = CharacterLookCatalog.All[CharacterLookCatalog.IndexOf(Armies[army].body)].spritePath,
                weaponId = right, offhandId = left, headId = k.head, torsoId = k.torso, legsId = k.legs, level = 1,
                stats = ranged ? new UnitStatBlock { STR = 1, VIT = 3, DEX = 6, AGI = 3, INT = 1, WIS = 1 } : new UnitStatBlock { STR = 5, VIT = 4, DEX = 2, AGI = 2, INT = 1, WIS = 1 },
            };
        }

        /// <summary>Lugares da formação dentro do acampamento: fileiras de corpo a corpo na frente (lado do centro), quem atira atrás.</summary>
        public static List<Vector2Int> Formation(GridManager grid, RectInt zone, int count, int fp)
        {
            var spots = new List<Vector2Int>();
            for (int x = zone.xMin; x + fp <= zone.xMax; x += fp + 1) for (int y = zone.yMin; y + fp <= zone.yMax; y += fp + 1) if (grid.IsAnchorInBounds(new Vector2Int(x, y), fp)) spots.Add(new Vector2Int(x, y));
            var c = new Vector2Int(grid.width / 2, grid.height / 2);
            spots.Sort((a, b) => { int d = (a - c).sqrMagnitude.CompareTo((b - c).sqrMagnitude); return d != 0 ? d : a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y); });
            if (spots.Count > count) spots.RemoveRange(count, spots.Count - count);
            return spots;
        }

        /// <summary>Cria os 50 soldados (também serve aos testes).</summary>
        public static List<Unit> Muster(GridManager grid)
        {
            Running = true;
            var units = new List<Unit>(); uint id = 1; int fp = AttributeStats.DefaultFootprint;
            foreach (var zone in grid.Spawns)
            {
                int army = zone.team; if (army >= Armies.Length) continue;
                var spots = Formation(grid, zone.Rect, Kits.Length, fp);
                for (int k = 0; k < spots.Count; k++)
                {
                    var p = Soldier(army, k); var u = new GameObject($"{p.presetName} ({Armies[army].name})").AddComponent<Unit>();
                    u.unitName = p.presetName; u.team = Team.Enemy; u.teamId = army; u.ownerId = BeastAI.OwnerId; u.armyColor = Armies[army].color;
                    u.weaponId = p.weaponId; u.offhandId = p.offhandId; u.headId = p.headId; u.torsoId = p.torsoId; u.legsId = p.legsId; u.modelId = p.modelId;
                    u.stats = p.stats.ToAttributeStats();
                    u.Init(grid, spots[k], Armies[army].color, p.spritePath);
                    UnitRegistry.Register(id++, u);
                    units.Add(u);
                }
            }
            return units;
        }

        /// <summary>Quantos exércitos ainda têm alguém de pé, e um deles.</summary>
        public static int AliveArmies(List<Unit> units, out int survivor)
        {
            var alive = new HashSet<int>(); survivor = -1;
            foreach (var u in units) if (u != null && !u.IsDead && alive.Add(u.teamId)) survivor = u.teamId;
            return alive.Count;
        }

#if UNITY_EDITOR
        const string PendingKey = "PangeaSkirmish.ArmyScenario.Pending", LaunchKey = "PangeaSkirmish.ArmyScenario.Launch";
        public static bool Pending { get => SessionState.GetBool(PendingKey, false); set => SessionState.SetBool(PendingKey, value); }
        public static bool LaunchRequested { get => SessionState.GetBool(LaunchKey, false); set => SessionState.SetBool(LaunchKey, value); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoStart()
        {
            if (!LaunchRequested) return;
            LaunchRequested = false;
            SandboxLauncher.Start();
        }

        public static MapData BuildMap() => BattlePlan.Generate(PlanKind.Wheel, System.Environment.TickCount, MapSize, Armies.Length, army: true);

        /// <summary>Chamado no Attach do Sandbox no lugar do herói. Consome o pedido (Pending).</summary>
        public static void Attach(GridManager grid, PlanningController planner, RoundManager round, BattleHUD hud)
        {
            Pending = false;
            // Ritmo de multidão, só nesta batalha: sem câmera por ação nem pausas longas. Volta ao normal no Stop.
            _oldTuning = Tuning.Get();
            var t = Object.Instantiate(_oldTuning); t.actionCamEnabled = false; t.spellFxPause = 0.05f; t.reactionSlowMo = 1f; t.dodgeSlowMo = 1f; t.attackImpactSlowMo = 0f; t.attackImpactPause = 0f;
            RuntimeTuning.Active = t;
            var units = Muster(grid);
            planner.Setup(grid, Camera.main, units);
            round.Setup(grid, planner, hud, Camera.main, Object.FindAnyObjectByType<CameraController>(), units, null, Object.FindAnyObjectByType<TileEffectManager>());
            round.Begin();
            Debug.Log($"[Exércitos] {units.Count} soldados em {Armies.Length} exércitos.");
        }
#endif
    }
}
