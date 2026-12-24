#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Cenário de depuração das paredes de terreno (2026-12-19), SOMENTE no editor.
    /// Menu: Pangea Skirmish > Project > Cenário: Paredes.
    /// Floresta gerada com semente fixa (a primeira semente que tem parede e mesa perto da clareira).
    /// Herói (você) ao lado da parede, do lado da clareira, com todas as magias (Passo do vento atravessa a parede;
    /// Dash para nela). Uma fera do outro lado da parede (testa linha de visão) e uma Arqueira em cima da mesa
    /// (testa terreno alto: +1 alcance e +1 dano por patamar acima do alvo). Todos com Visão arcana.
    /// </summary>
    public static class WallScenario
    {
        const string PendingKey = "PangeaSkirmish.WallScenario.Pending";
        const string LaunchKey = "PangeaSkirmish.WallScenario.Launch";

        public static bool Pending
        {
            get => SessionState.GetBool(PendingKey, false);
            set => SessionState.SetBool(PendingKey, value);
        }

        public static bool LaunchRequested
        {
            get => SessionState.GetBool(LaunchKey, false);
            set => SessionState.SetBool(LaunchKey, value);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoStart()
        {
            if (!LaunchRequested) return;
            LaunchRequested = false;
            SandboxLauncher.Start();
        }

        public static int Seed { get; private set; }
        static Vector2Int _wall, _mesa;

        /// <summary>Mapa do cenário: procura, a partir da semente 1, uma floresta com parede e mesa perto do centro.</summary>
        public static MapData BuildMap(int w, int h)
        {
            for (int seed = 1; seed < 400; seed++)
            {
                var m = ForestGenerator.Generate(seed, w, h);
                if (!FindSpots(m, out var wall, out var mesa)) continue;
                Seed = seed; _wall = wall; _mesa = mesa;
                Debug.Log($"[WallScenario] semente {seed}: parede em {wall}, mesa em {mesa}");
                return m;
            }
            Seed = 1;
            return ForestGenerator.Generate(1, w, h);
        }

        static bool FindSpots(MapData m, out Vector2Int wall, out Vector2Int mesa)
        {
            var c = new Vector2Int(m.width / 2, m.height / 2);
            wall = mesa = c;
            float bw = float.MaxValue, bm = float.MaxValue;
            for (int x = 4; x < m.width - 8; x++)
                for (int y = 4; y < m.height - 8; y++)
                {
                    float d = (new Vector2Int(x, y) - c).sqrMagnitude;
                    if (m.wallCells != null && m.wallCells[m.Flat(x, y)] && d < bw && d < 30 * 30) { bw = d; wall = new Vector2Int(x, y); }
                    if (d < bm && d < 36 * 36 && MesaBody(m, new Vector2Int(x, y))) { bm = d; mesa = new Vector2Int(x, y); }
                }
            return bw < float.MaxValue && bm < float.MaxValue;
        }

        /// <summary>Corpo 4×4 inteiro em cima de mesa (fora de parede).</summary>
        static bool MesaBody(MapData m, Vector2Int a)
        {
            for (int dx = 0; dx < 4; dx++)
                for (int dy = 0; dy < 4; dy++)
                {
                    int x = a.x + dx, y = a.y + dy;
                    if (x >= m.width || y >= m.height) return false;
                    if (m.HeightAt(x, y) != ForestGenerator.MesaLevel || (m.wallCells != null && m.wallCells[m.Flat(x, y)])) return false;
                    foreach (var p in m.props)
                        if (p.Covers(x, y) && PropCatalog.Get(p.id)?.block != PropBlock.None) return false;   // objeto em cima da mesa
                }
            return true;
        }

        static Vector2Int Away(GridManager grid)
        {
            var c = new Vector2(grid.width / 2f, grid.height / 2f);
            var d = ((Vector2)_wall - c).normalized;
            return new Vector2Int(Mathf.RoundToInt(d.x * 7), Mathf.RoundToInt(d.y * 7));
        }

        /// <summary>
        /// Lugar da fera: no chão do outro lado da parede (não em cima dela) e escondida dela pela parede, vista do herói.
        /// Anda para longe do herói na direção da parede até achar; senão, o livre mais perto.
        /// </summary>
        static Vector2Int FindBehind(GridManager grid, Vector2Int heroAnchor, int fp)
        {
            var dir = ((Vector2)(_wall - heroAnchor)).normalized;
            for (int dist = 4; dist <= 24; dist++)
                for (int side = -6; side <= 6; side++)
                {
                    var perp = new Vector2(-dir.y, dir.x);
                    var p = (Vector2)_wall + dir * dist + perp * side;
                    var a = new Vector2Int(Mathf.RoundToInt(p.x) - fp / 2, Mathf.RoundToInt(p.y) - fp / 2);
                    if (!grid.IsAnchorInBounds(a, fp) || grid.AvgHeight(a, fp) >= ForestGenerator.WallRise) continue;
                    if (ShotLine.Blocked(grid, heroAnchor, fp, a, fp).HasValue) return a;
                }
            return grid.NearestFreeAnchor(_wall + Away(grid) - new Vector2Int(2, 2), fp);
        }

        /// <summary>Herói ao lado da parede, do lado da clareira.</summary>
        public static Vector2Int HeroStart(GridManager grid) =>
            grid.NearestFreeAnchor(_wall - Away(grid) - new Vector2Int(2, 2), AttributeStats.DefaultFootprint);

        /// <summary>Chamado no Attach do Sandbox. Consome o pedido (Pending).</summary>
        public static void Setup(GridManager grid, GameTuning tuning, List<Unit> units, Unit hero)
        {
            Pending = false;
            int fp = AttributeStats.DefaultFootprint;
            var behind = FindBehind(grid, hero.anchor, fp);
            Add(grid, tuning, units, 2, "Fera atrás da parede", "Claws", behind, BeastRole.Brute);
            Add(grid, tuning, units, 3, "Arqueira na mesa", "LongBow", _mesa, BeastRole.Caster);
            hero.currentMana = hero.stats.MaxMana;
            LeapScenario.GrantArcaneSight(units);
        }

        static void Add(GridManager grid, GameTuning tuning, List<Unit> units, uint id, string name, string weapon, Vector2Int at, BeastRole role)
        {
            var go = new GameObject(name);
            var u = go.AddComponent<Unit>();
            u.unitName = name;
            u.team = Team.Enemy;
            u.ownerId = BeastAI.OwnerId;
            u.aiTier = 5;
            u.aiRole = (int)role;
            u.weaponId = weapon;
            u.stats = new UnitStatBlock { STR = 5, VIT = 6, DEX = 6, AGI = 4, INT = 4, WIS = 4,
                Footprint = AttributeStats.DefaultFootprint, AttackRange = 1 }.ToAttributeStats();
            u.Init(grid, at, tuning.enemyTeamColor, CharacterSpriteCatalog.Default);
            UnitRegistry.Register(id, u);
            units.Add(u);
        }
    }
}
#endif
