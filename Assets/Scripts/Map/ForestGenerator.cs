using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Gerador da Floresta Primordial (2026-12-19, PDF do Mario C13; Marcus: "pontos altos, baixos, rampas e planos" e
    /// depois "mapgen mais forte… paredes de terreno além dos props").
    ///
    /// Tudo sai de funções puras de (semente, coordenada GLOBAL): a célula (0,0) global é o centro do mapa inicial e a
    /// expansão só desloca a origem, então a faixa nova continua a mesma floresta em todos os clientes (lockstep).
    ///  - Patamares por ruído: baixada (0), plano (3), alto (6) e mesa (9). Degrau de 3 &gt; maxStepClimb (2): a borda de
    ///    patamar é penhasco de verdade. A clareira do centro é sempre plana.
    ///  - Paredes de terreno: cristas compridas (ruído de "crista", |2n−1| perto de 0) que sobem <see cref="WallRise"/>
    ///    acima do patamar — da altura de um personagem, intransponíveis, e seguram o tiro (ShotLine).
    ///  - Rampas só nos corredores (a cada <see cref="CorridorStep"/> células, largura <see cref="CorridorWidth"/>): a
    ///    média de uma caixa 9×9 dos patamares vira subida de no máximo 1 por célula e o corredor atravessa as paredes.
    ///    Todo degrau de 1–2 é "rampa" no visual (topo inclinado). O meio do corredor é trilha de terra.
    ///  - Conserto de alcance (só no mapa inicial): célula andável que não chega ao centro ganha um caminho de 5 de
    ///    largura aberto na parede/penhasco mais perto, e o bolsão é nivelado na altura de onde o caminho saiu.
    ///  - Objetos (2026-12-24): anel de cobertura na beira da clareira (troncos, rochas, raízes, tocos), a árvore oca de marco,
    ///    árvores gigantes mais densas longe do centro, raízes saindo delas e samambaias. Sempre em chão plano e sem fechar
    ///    passagem de um corpo 4×4 (<see cref="Plot"/>).
    /// </summary>
    public static class ForestGenerator
    {
        public const int LowLevel = 0, PlainLevel = 3, HighLevel = 6, MesaLevel = 9;
        public const int WallRise = 10;
        public const int CorridorStep = 26, CorridorWidth = 6;
        private const int SmoothR = 4;                 // caixa 9×9 da rampa
        public const float ClearingRadius = 18f;
        private const int TreeLattice = 6;             // uma árvore candidata a cada 6×6 células
        private const uint TreeSpots = 5;              // lugares tentados por candidata: 5×5

        // ---------------------------------------------------------------- ruído determinístico

        internal static uint Hash(int seed, int x, int y)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ (uint)x * 0x85EBCA6Bu ^ (uint)y * 0xC2B2AE35u;
                h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
                return h;
            }
        }

        private static float Hash01(int seed, int x, int y) => (Hash(seed, x, y) & 0xFFFFFF) / 16777215f;

        public static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
        private static int Mod(int a, int b) { int m = a % b; return m < 0 ? m + b : m; }

        /// <summary>Ruído de valor em grade inteira de passo <paramref name="cell"/> (interpolação suave), 0..1.</summary>
        internal static float ValueNoise(int seed, int gx, int gy, int cell)
        {
            int ix = FloorDiv(gx, cell), iy = FloorDiv(gy, cell);
            float fx = (gx - ix * cell) / (float)cell, fy = (gy - iy * cell) / (float)cell;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            float a = Hash01(seed, ix, iy), b = Hash01(seed, ix + 1, iy);
            float c = Hash01(seed, ix, iy + 1), d = Hash01(seed, ix + 1, iy + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Dist(int gx, int gy) => Mathf.Sqrt(gx * (float)gx + gy * (float)gy);

        // ---------------------------------------------------------------- célula

        /// <summary>Patamar bruto (antes de paredes e rampas).</summary>
        public static int Level(int seed, int gx, int gy)
        {
            float d = Dist(gx, gy);
            if (d < ClearingRadius) return PlainLevel;
            float n = 0.6f * ValueNoise(seed, gx, gy, 29) + 0.4f * ValueNoise(seed + 977, gx, gy, 12);
            n = Mathf.Lerp(0.5f, n, Mathf.Clamp01((d - ClearingRadius) / 8f));   // sai da clareira devagar
            return n < 0.38f ? LowLevel : n < 0.58f ? PlainLevel : n < 0.72f ? HighLevel : MesaLevel;
        }

        /// <summary>Crista de parede: linhas finas onde o ruído de crista passa perto do meio, longe da clareira.</summary>
        public static bool IsWall(int seed, int gx, int gy)
        {
            float d = Dist(gx, gy);
            if (d < ClearingRadius + 5f || InCorridor(gx, gy)) return false;
            float r = Mathf.Abs(2f * ValueNoise(seed + 1777, gx, gy, 23) - 1f);
            float r2 = Mathf.Abs(2f * ValueNoise(seed + 3301, gx, gy, 17) - 1f);
            return r < 0.09f || r2 < 0.065f;
        }

        public static bool InCorridor(int gx, int gy) => Mod(gx, CorridorStep) < CorridorWidth || Mod(gy, CorridorStep) < CorridorWidth;

        /// <summary>Trilha no meio do corredor: 2 = terra (1 célula), 1 = beira de terra com musgo, 0 = fora.</summary>
        private static int Trail(int gx, int gy)
        {
            int mx = Mod(gx, CorridorStep), my = Mod(gy, CorridorStep);
            if (mx == 3 || my == 3) return 2;
            if (mx == 2 || mx == 4 || my == 2 || my == 4) return 1;
            return 0;
        }

        /// <summary>Altura final (corredor = média da caixa 9×9 dos patamares: vira rampa e corta parede).</summary>
        public static int Height(int seed, int gx, int gy, Dictionary<long, int> levelCache = null)
        {
            if (!InCorridor(gx, gy))
                return CachedLevel(seed, gx, gy, levelCache) + (IsWall(seed, gx, gy) ? WallRise : 0);
            int sum = 0;
            for (int dx = -SmoothR; dx <= SmoothR; dx++)
                for (int dy = -SmoothR; dy <= SmoothR; dy++)
                    sum += CachedLevel(seed, gx + dx, gy + dy, levelCache);
            int n = (2 * SmoothR + 1) * (2 * SmoothR + 1);
            return Mathf.RoundToInt(sum / (float)n);
        }

        private static int CachedLevel(int seed, int gx, int gy, Dictionary<long, int> cache)
        {
            if (cache == null) return Level(seed, gx, gy);
            long k = ((long)gx << 32) ^ (uint)gy;
            if (!cache.TryGetValue(k, out int v)) { v = Level(seed, gx, gy); cache[k] = v; }
            return v;
        }

        public static string Terrain(int seed, int gx, int gy, int height, bool wall)
        {
            float d = Dist(gx, gy);
            float wobble = (ValueNoise(seed + 31, gx, gy, 7) - 0.5f) * 6f;
            if (d + wobble < ClearingRadius * 0.45f) return "forest_dirt";
            if (d + wobble < ClearingRadius) return "forest_mossdirt";
            if (wall) return "forest_moss";   // topo da parede: musgo (a lateral é a terra em camadas)
            int trail = InCorridor(gx, gy) ? Trail(gx, gy) : 0;
            if (trail == 2) return "forest_dirt";
            if (trail == 1) return "forest_mossdirt";
            float n = ValueNoise(seed + 53, gx, gy, 9);
            if (height <= LowLevel) return n > 0.55f ? "forest_mossdirt" : "forest_moss";   // baixada úmida, musgo
            if (height >= MesaLevel) return n > 0.6f ? "forest_mossdirt" : "forest_moss";
            return n > 0.72f ? "forest_mossdirt" : "forest_moss";
        }

        // ---------------------------------------------------------------- mapa / faixa

        /// <summary>
        /// Preenche as células [x0,x1)×[y0,y1) do <paramref name="map"/> (coordenada local) a partir da origem global e
        /// recalcula as rampas da área (com 1 célula de margem). Não mexe em células fora do retângulo.
        /// </summary>
        public static void FillRect(MapData map, int seed, Vector2Int origin, int x0, int y0, int x1, int y1)
        {
            var cache = new Dictionary<long, int>();
            int n = map.width * map.height;
            if (map.rampCells == null || map.rampCells.Length != n) map.rampCells = new bool[n];
            if (map.wallCells == null || map.wallCells.Length != n) map.wallCells = new bool[n];
            for (int x = x0; x < x1; x++)
                for (int y = y0; y < y1; y++)
                {
                    int gx = x + origin.x, gy = y + origin.y;
                    int hh = Height(seed, gx, gy, cache);
                    bool wall = !InCorridor(gx, gy) && IsWall(seed, gx, gy);
                    int f = map.Flat(x, y);
                    map.heights[f] = hh;
                    map.voidCells[f] = false;
                    map.wallCells[f] = wall;
                    map.terrainNames[f] = Terrain(seed, gx, gy, hh, wall);
                    if (map.objectNames != null) map.objectNames[f] = "";
                }
            ComputeRamps(map, x0 - 1, y0 - 1, x1 + 1, y1 + 1);
        }

        /// <summary>Rampa = degrau pequeno (1–2) para algum vizinho: topo inclinado. Degrau maior segue penhasco/parede.</summary>
        public static void ComputeRamps(MapData map, int x0, int y0, int x1, int y1)
        {
            x0 = Mathf.Max(0, x0); y0 = Mathf.Max(0, y0); x1 = Mathf.Min(map.width, x1); y1 = Mathf.Min(map.height, y1);
            for (int x = x0; x < x1; x++)
                for (int y = y0; y < y1; y++)
                {
                    int hh = map.HeightAt(x, y);
                    bool ramp = false;
                    for (int k = 0; k < 4 && !ramp; k++)
                    {
                        int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nx < 0 || ny < 0 || nx >= map.width || ny >= map.height) continue;
                        int dh = Mathf.Abs(map.HeightAt(nx, ny) - hh);
                        ramp = dh > 0 && dh <= 2;
                    }
                    map.rampCells[map.Flat(x, y)] = ramp;
                }
        }

        // ---------------------------------------------------------------- objetos do cenário (2026-12-24)

        /// <summary>Corpo dos personagens: nenhum objeto pode fechar uma passagem que ele tinha.</summary>
        private const int BodyFp = 4;
        private const int PassageMargin = 13;          // quanto em volta do objeto se confere a passagem
        private const int ScatterLattice = 9;          // um objeto candidato a cada 9×9 células de mata

        /// <summary>
        /// Anel de cobertura na beira da clareira (centro do objeto, em coordenada global) e o lado comprido dele.
        /// Fora dos corredores (x ou y de 0 a 5), que ficam como as entradas. Tabela de inteiros: sem seno/cosseno, igual em
        /// qualquer aparelho.
        /// </summary>
        private static readonly (int x, int y, bool alongX, bool compact)[] Ring =
        {
            (13, 10, false, false), (8, 15, true, true), (-6, 14, true, false), (-14, 10, false, false), (-14, -6, false, false),
            (-6, -14, true, false), (-13, -13, true, true), (11, -14, true, false), (14, -6, false, false),
        };
        private static readonly string[] RingLong = { "FallenLog", "EdgeRoots", "FallenLog", "EdgeRoots", "MossRock", "MossBoulder", "Stump" };
        private static readonly string[] RingCompact = { "MossRock", "Stump", "SmallRock" };
        private static readonly string[] Scatter = { "FallenLog", "MossRock", "FallenLog", "MossBoulder", "Stump", "FallenLog", "SmallRock", "MossRock", "Stump" };

        /// <summary>Onde tentar a árvore oca, o marco da clareira: primeiro no fundo da tela (x e y baixos), como na arte do Mario.</summary>
        private static readonly Vector2Int[] Landmark =
        {
            new Vector2Int(-17, -17), new Vector2Int(-14, -19), new Vector2Int(-19, -14), new Vector2Int(-10, -21), new Vector2Int(-20, -9),
            new Vector2Int(-18, 14), new Vector2Int(14, -18), new Vector2Int(-19, 10), new Vector2Int(10, -20), new Vector2Int(17, 16),
        };

        /// <summary>
        /// Objetos do retângulo (local) [x0,x1)×[y0,y1): só os que cabem inteiros nele, em chão plano, longe de parede, rampa e
        /// de outro objeto. Determinístico pela posição global. Ordem: marco, anel da clareira, objetos da mata, árvores, raízes
        /// das árvores e, por fim, samambaias (que não bloqueiam nada).
        /// </summary>
        public static void PlaceProps(MapData map, int seed, Vector2Int origin, int x0, int y0, int x1, int y1)
        {
            if (map.props == null) map.props = new List<PropPlacement>();
            var plot = new Plot(map, origin, new RectInt(x0, y0, x1 - x0, y1 - y0));
            int first = map.props.Count;
            PlaceLandmark(plot);
            PlaceRing(plot, seed);
            PlaceScatter(plot, seed);
            PlaceTrees(plot, seed);
            PlaceTreeRoots(plot, seed, first);
            PlaceFerns(plot, seed, first);
        }

        private static void PlaceLandmark(Plot plot)
        {
            foreach (var c in Landmark)
                if (plot.TryAt("HollowTree", c.x - 2, c.y - 2, Facing(c), corridors: false)) return;
        }

        /// <summary>
        /// Giro que vira a abertura da árvore oca para o centro da clareira. No giro 0 ela olha para a câmera, que é o lado
        /// (+x,+y) do grid; cada giro soma 90°.
        /// </summary>
        private static int Facing(Vector2Int g) => g.x < 0 ? (g.y < 0 ? 0 : 3) : (g.y < 0 ? 1 : 2);

        private static void PlaceRing(Plot plot, int seed)
        {
            int longAt = (int)(Hash(seed + 5003, 0, 0) % (uint)RingLong.Length), compactAt = (int)(Hash(seed + 5003, 1, 0) % (uint)RingCompact.Length);
            for (int i = 0; i < Ring.Length; i++)
            {
                var slot = Ring[i];
                uint h = Hash(seed + 5009, i, 7);
                string id = slot.compact ? RingCompact[(compactAt + i) % RingCompact.Length] : RingLong[(longAt + i) % RingLong.Length];
                if (h % 8u == 0u) continue;   // às vezes falta um: a clareira não fica igual em todo mapa
                int outX = System.Math.Sign(slot.x), outY = System.Math.Sign(slot.y), jit = (int)((h >> 4) % 3u);
                for (int k = 0; k < 3; k++)
                {
                    int o = (jit + k) % 3;    // 0 a 2 células mais para fora
                    int gx = slot.x + (slot.alongX ? 0 : outX * o), gy = slot.y + (slot.alongX ? outY * o : 0);
                    if (plot.TryCentered(id, gx, gy, (slot.alongX ? 0 : 1) + (int)((h >> 7) & 1u) * 2, corridors: false)) break;
                }
            }
        }

        private static void PlaceTrees(Plot plot, int seed)
        {
            var a = plot.GlobalArea;
            for (int lx = FloorDiv(a.xMin, TreeLattice) - 1; lx <= FloorDiv(a.xMax, TreeLattice) + 1; lx++)
                for (int ly = FloorDiv(a.yMin, TreeLattice) - 1; ly <= FloorDiv(a.yMax, TreeLattice) + 1; ly++)
                {
                    uint hsh = Hash(seed + 4049, lx, ly);
                    bool hollow = (hsh >> 12) % 9u == 0u;
                    // lugar sorteado primeiro; se ali não cabe (ou fecharia uma passagem), tenta os vizinhos antes de desistir
                    for (uint k = 0; k < TreeSpots * TreeSpots; k++)
                    {
                        uint at = (hsh % 25u + k * 7u) % (TreeSpots * TreeSpots);
                        int gx = lx * TreeLattice + (int)(at % TreeSpots), gy = ly * TreeLattice + (int)(at / TreeSpots);
                        float density = Mathf.Clamp01((Dist(gx + 2, gy + 2) - ClearingRadius - 6f) / 16f) * 0.95f;   // longe da beira: árvore na frente da clareira tapa quem luta nela
                        if (Hash01(seed + 811, lx, ly) >= density) continue;
                        if (hollow && plot.TryAt("HollowTree", gx, gy, Facing(new Vector2Int(gx + 2, gy + 2)))) break;
                        if (plot.TryAt("GiantTree", gx, gy, (int)((hsh >> 9) & 3u))) break;
                    }
                }
        }

        /// <summary>Raízes rasteiras saindo das árvores novas (onde houver espaço), com o comprido apontando para fora do tronco.</summary>
        private static void PlaceTreeRoots(Plot plot, int seed, int first)
        {
            var roots = PropCatalog.Get("EdgeRoots");
            if (roots == null) return;
            int trees = plot.Map.props.Count;
            for (int i = first; i < trees; i++)
            {
                var p = plot.Map.props[i];
                if (p.id != "GiantTree" && p.id != "HollowTree") continue;
                uint h = Hash(seed + 6151, p.x + plot.Origin.x, p.y + plot.Origin.y);
                if (h % 100u >= 80u) continue;
                var s = p.Size;
                for (int k = 0; k < 12; k++)
                {
                    int side = (int)((h >> 8) + (uint)k) & 3, slide = (int)(((h >> 12) + (uint)(k / 4)) % 3u) - 1;
                    bool alongX = side < 2;
                    int x = side == 0 ? p.x + s.x : side == 1 ? p.x - roots.sizeX : p.x + (s.x - roots.sizeY) / 2 + slide;
                    int y = side == 2 ? p.y + s.y : side == 3 ? p.y - roots.sizeX : p.y + (s.y - roots.sizeY) / 2 + slide;
                    if (plot.TryAt("EdgeRoots", x + plot.Origin.x, y + plot.Origin.y, alongX ? (side == 0 ? 0 : 2) : (side == 2 ? 1 : 3), gap: 0, corridors: false)) break;
                }
            }
        }

        private static void PlaceScatter(Plot plot, int seed)
        {
            var a = plot.GlobalArea;
            for (int lx = FloorDiv(a.xMin, ScatterLattice) - 1; lx <= FloorDiv(a.xMax, ScatterLattice) + 1; lx++)
                for (int ly = FloorDiv(a.yMin, ScatterLattice) - 1; ly <= FloorDiv(a.yMax, ScatterLattice) + 1; ly++)
                {
                    uint h = Hash(seed + 7321, lx, ly);
                    if ((h >> 11) % 100u >= 50u) continue;
                    string id = Scatter[(h >> 19) % (uint)Scatter.Length];
                    for (uint k = 0; k < 9; k++)
                    {
                        uint at = (h % 9u + k * 4u) % 9u;
                        int gx = lx * ScatterLattice + (int)(at % 3u) * 3, gy = ly * ScatterLattice + (int)(at / 3u) * 3;
                        if (Dist(gx, gy) >= ClearingRadius + 3f && plot.TryAt(id, gx, gy, (int)((h >> 24) + k) & 3, corridors: false)) break;
                    }
                }
        }

        /// <summary>Samambaias ao pé dos objetos novos e das paredes; nunca na trilha nem no meio da clareira.</summary>
        private static void PlaceFerns(Plot plot, int seed, int first)
        {
            var map = plot.Map;
            int solid = map.props.Count;
            for (int i = first; i < solid; i++)
            {
                var p = map.props[i]; var s = p.Size;
                uint h = Hash(seed + 8111, p.x + plot.Origin.x, p.y + plot.Origin.y);
                int n = 1 + (int)(h % 3u);
                for (int k = 0; k < n; k++)
                {
                    uint q = Hash(seed + 8117 + k, p.x + plot.Origin.x, p.y + plot.Origin.y);
                    int side = (int)(q & 3u), gap = (int)((q >> 2) % 2u);
                    int alongX = (int)((q >> 4) % (uint)(s.x + 1)) - 1, alongY = (int)((q >> 4) % (uint)(s.y + 1)) - 1;
                    int x = side == 0 ? p.x + s.x + gap : side == 1 ? p.x - 2 - gap : p.x + alongX;
                    int y = side == 2 ? p.y + s.y + gap : side == 3 ? p.y - 2 - gap : p.y + alongY;
                    TryFern(plot, x, y, (int)((q >> 12) & 3u));
                }
            }
            var a = plot.GlobalArea;
            const int step = 5;
            for (int lx = FloorDiv(a.xMin, step) - 1; lx <= FloorDiv(a.xMax, step) + 1; lx++)
                for (int ly = FloorDiv(a.yMin, step) - 1; ly <= FloorDiv(a.yMax, step) + 1; ly++)
                {
                    uint h = Hash(seed + 9203, lx, ly);
                    int x = lx * step + (int)(h % 4u) - plot.Origin.x, y = ly * step + (int)((h >> 4) % 4u) - plot.Origin.y;
                    if ((h >> 9) % 100u < 55u && plot.NearWall(x, y, 2, 2)) TryFern(plot, x, y, (int)((h >> 20) & 3u));
                }
        }

        private static void TryFern(Plot plot, int x, int y, int rot)
        {
            int gx = x + plot.Origin.x, gy = y + plot.Origin.y;
            if (Dist(gx + 1, gy + 1) < 11f) return;
            for (int dx = 0; dx < 2; dx++)
                for (int dy = 0; dy < 2; dy++)
                    if (InCorridor(gx + dx, gy + dy) && Trail(gx + dx, gy + dy) > 0) return;
            plot.TryAt("Fern", gx, gy, rot, gap: 0, ring: 0);
        }

        /// <summary>O pedaço do mapa que está recebendo objetos: o que já foi ocupado e as regras para caber mais um.</summary>
        internal sealed class Plot
        {
            public readonly MapData Map;
            public readonly Vector2Int Origin;
            private readonly RectInt _area;
            /// <summary>Lugares onde nada que barre pode entrar (as entradas dos times).</summary>
            public IReadOnlyList<SpawnArea> Reserved = System.Array.Empty<SpawnArea>();
            private readonly bool[,] _taken, _blocked;   // qualquer objeto / objeto que barra a passagem

            public RectInt GlobalArea => new RectInt(_area.xMin + Origin.x, _area.yMin + Origin.y, _area.width, _area.height);

            public Plot(MapData map, Vector2Int origin, RectInt area)
            {
                Map = map; Origin = origin; _area = area;
                _taken = new bool[map.width, map.height]; _blocked = new bool[map.width, map.height];
                foreach (var p in map.props) Mark(p);
            }

            private void Mark(PropPlacement p)
            {
                var d = PropCatalog.Get(p.id); var s = p.Size;
                for (int dx = 0; dx < s.x; dx++)
                    for (int dy = 0; dy < s.y; dy++)
                    {
                        int cx = p.x + dx, cy = p.y + dy;
                        if (cx < 0 || cy < 0 || cx >= Map.width || cy >= Map.height) continue;
                        _taken[cx, cy] = true;
                        if (d != null && d.block != PropBlock.None) _blocked[cx, cy] = true;
                    }
            }

            /// <summary>Como <see cref="TryAt"/>, com o centro do objeto na célula global.</summary>
            public bool TryCentered(string id, int gx, int gy, int rot, bool corridors = true)
            {
                var s = new PropPlacement(id, 0, 0, rot).Size;
                return TryAt(id, gx - s.x / 2, gy - s.y / 2, rot, corridors: corridors);
            }

            /// <summary>
            /// Põe o objeto com o canto na célula global (gx,gy), se couber: dentro da área, chão plano (e <paramref name="ring"/>
            /// células em volta também), <paramref name="gap"/> células livres até outro objeto, fora dos corredores se pedido, e sem
            /// fechar passagem de um corpo 4×4 (<paramref name="force"/> = pode fechar: tronco que tranca um atalho).
            /// </summary>
            public bool TryAt(string id, int gx, int gy, int rot, int gap = 1, int ring = 1, bool corridors = true, bool force = false)
            {
                var d = PropCatalog.Get(id);
                if (d == null) return false;
                var p = new PropPlacement(id, gx - Origin.x, gy - Origin.y, rot);
                var s = p.Size;
                if (!FlatFree(p.x, p.y, s.x, s.y, gap, ring, corridors)) return false;
                if (d.block != PropBlock.None) foreach (var z in Reserved) if (p.x < z.x + z.w && z.x < p.x + s.x && p.y < z.y + z.h && z.y < p.y + s.y) return false;
                if (!force && d.block != PropBlock.None && !KeepsPassage(p.x, p.y, s.x, s.y)) return false;
                Map.props.Add(p);
                Mark(p);
                return true;
            }

            private bool FlatFree(int x, int y, int sx, int sy, int gap, int ring, bool corridors)
            {
                if (x < _area.xMin || y < _area.yMin || x + sx > _area.xMax || y + sy > _area.yMax) return false;
                int h0 = Map.HeightAt(x, y);
                for (int cx = x; cx < x + sx; cx++)
                    for (int cy = y; cy < y + sy; cy++)
                    {
                        int f = Map.Flat(cx, cy);
                        if (Map.heights[f] != h0 || Map.IsVoid(cx, cy)) return false;
                        if (Map.rampCells != null && Map.rampCells[f]) return false;
                        if (Map.wallCells != null && Map.wallCells[f]) return false;
                        if (!corridors && InCorridor(cx + Origin.x, cy + Origin.y)) return false;
                    }
                // em volta também plano: objeto não encosta em penhasco, parede nem rampa
                for (int cx = x - ring; cx < x + sx + ring; cx++)
                    for (int cy = y - ring; cy < y + sy + ring; cy++)
                        if (Inside(cx, cy) && Map.HeightAt(cx, cy) != h0) return false;
                for (int cx = x - gap; cx < x + sx + gap; cx++)
                    for (int cy = y - gap; cy < y + sy + gap; cy++)
                        if (Inside(cx, cy) && _taken[cx, cy]) return false;
                return true;
            }

            private bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Map.width && y < Map.height;

            /// <summary>Parede de terreno a até <paramref name="r"/> células do quadrado fp×fp.</summary>
            public bool NearWall(int x, int y, int fp, int r)
            {
                if (Map.wallCells == null) return false;
                for (int cx = x - r; cx < x + fp + r; cx++)
                    for (int cy = y - r; cy < y + fp + r; cy++)
                        if (Inside(cx, cy) && Map.wallCells[Map.Flat(cx, cy)]) return true;
                return false;
            }

            /// <summary>O corpo 4×4 cabe na âncora (mesma conta de IsAnchorInBounds: sem objeto, sem vazio, sem borda de penhasco)?</summary>
            private bool BodyFits(int ax, int ay)
            {
                if (ax < 0 || ay < 0 || ax + BodyFp > Map.width || ay + BodyFp > Map.height) return false;
                for (int dx = 0; dx < BodyFp; dx++)
                    for (int dy = 0; dy < BodyFp; dy++)
                    {
                        int x = ax + dx, y = ay + dy, h = Map.HeightAt(x, y);
                        if (_blocked[x, y] || Map.IsVoid(x, y)) return false;
                        if (dx + 1 < BodyFp && Mathf.Abs(Map.HeightAt(x + 1, y) - h) > 2) return false;
                        if (dy + 1 < BodyFp && Mathf.Abs(Map.HeightAt(x, y + 1) - h) > 2) return false;
                    }
                return true;
            }

            /// <summary>
            /// As âncoras em volta que estavam ligadas entre si continuam ligadas com o objeto no lugar? Olha só uma janela em torno
            /// dele: na dúvida (o caminho dá a volta por longe) recusa, e a mata fica mais aberta em vez de fechada.
            /// </summary>
            private bool KeepsPassage(int x, int y, int sx, int sy)
            {
                int ax0 = Mathf.Max(0, x - PassageMargin - BodyFp), ay0 = Mathf.Max(0, y - PassageMargin - BodyFp);
                int w = Mathf.Min(Map.width - BodyFp, x + sx + PassageMargin) - ax0 + 1, h = Mathf.Min(Map.height - BodyFp, y + sy + PassageMargin) - ay0 + 1;
                if (w <= 0 || h <= 0) return true;
                var fits = new bool[w, h];
                for (int i = 0; i < w; i++) for (int j = 0; j < h; j++) fits[i, j] = BodyFits(ax0 + i, ay0 + j);
                var before = Label(fits, w, h);
                for (int i = 0; i < w; i++)
                    for (int j = 0; j < h; j++)
                        if (ax0 + i < x + sx && x < ax0 + i + BodyFp && ay0 + j < y + sy && y < ay0 + j + BodyFp) fits[i, j] = false;
                var after = Label(fits, w, h);
                var to = new Dictionary<int, int>();
                for (int i = 0; i < w; i++)
                    for (int j = 0; j < h; j++)
                    {
                        if (!fits[i, j]) continue;
                        if (!to.TryGetValue(before[i, j], out int c)) to[before[i, j]] = after[i, j];
                        else if (c != after[i, j]) return false;   // o que era um pedaço só virou dois
                    }
                return true;
            }

            private static int[,] Label(bool[,] fits, int w, int h)
            {
                var id = new int[w, h];
                var q = new Queue<Vector2Int>();
                int n = 0;
                for (int i = 0; i < w; i++)
                    for (int j = 0; j < h; j++)
                    {
                        if (!fits[i, j] || id[i, j] != 0) continue;
                        id[i, j] = ++n; q.Enqueue(new Vector2Int(i, j));
                        while (q.Count > 0)
                        {
                            var c = q.Dequeue();
                            foreach (var d in Dirs4)
                            {
                                int x = c.x + d.x, y = c.y + d.y;
                                if (x < 0 || y < 0 || x >= w || y >= h || !fits[x, y] || id[x, y] != 0) continue;
                                id[x, y] = n; q.Enqueue(new Vector2Int(x, y));
                            }
                        }
                    }
                return id;
            }
        }

        /// <summary>Semente estável de um texto (FNV-1a; string.GetHashCode muda entre execuções).</summary>
        public static int SeedFor(string text)
        {
            unchecked
            {
                uint h = 2166136261u;
                foreach (char ch in text ?? "") { h ^= ch; h *= 16777619u; }
                return (int)h;
            }
        }

        /// <summary>Mapa novo inteiro da floresta, com a célula central na origem global.</summary>
        public static MapData Generate(int seed, int width, int height)
        {
            var map = MapData.CreateEmpty(width, height);
            map.mapName = "Floresta Primordial";
            map.generated = true;
            map.genSeed = seed;
            map.genOriginX = -width / 2; map.genOriginY = -height / 2;
            var origin = new Vector2Int(map.genOriginX, map.genOriginY);
            FillRect(map, seed, origin, 0, 0, width, height);
            DropWallBits(map, 8);
            RepairReach(map, 2);
            ComputeRamps(map, 0, 0, width, height);
            PlaceProps(map, seed, origin, 0, 0, width, height);
            return map;
        }

        // ---------------------------------------------------------------- conserto de alcance

        private static readonly Vector2Int[] Dirs4 = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };

        /// <summary>
        /// Toda célula que não é parede precisa chegar ao centro por degraus de até <paramref name="maxStep"/>.
        /// Para cada bolsão isolado: acha o caminho mais curto até a área alcançada (atravessando o que for), abre ali
        /// uma passagem de 5 de largura na altura da origem e nivela o bolsão nessa altura. Repete até ligar tudo.
        /// </summary>
        public static void RepairReach(MapData map, int maxStep)
        {
            int w = map.width, h = map.height;
            for (int iter = 0; iter < 64; iter++)
            {
                var reached = Reach(map, maxStep);
                // bolsão: célula fora de parede ainda não alcançada
                bool any = false;
                for (int x = 0; x < w && !any; x++) for (int y = 0; y < h && !any; y++) if (!reached[x, y] && !IsWallCell(map, x, y)) any = true;
                if (!any) return;

                // BFS de todas as células alcançadas, atravessando qualquer coisa, até o primeiro bolsão
                var parent = new int[w * h];
                for (int i = 0; i < parent.Length; i++) parent[i] = -2;
                var q = new Queue<Vector2Int>();
                for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) if (reached[x, y]) { parent[x * h + y] = -1; q.Enqueue(new Vector2Int(x, y)); }
                Vector2Int hit = new Vector2Int(-1, -1);
                while (q.Count > 0 && hit.x < 0)
                {
                    var c = q.Dequeue();
                    foreach (var d in Dirs4)
                    {
                        var n = c + d;
                        if (n.x < 0 || n.y < 0 || n.x >= w || n.y >= h || parent[n.x * h + n.y] != -2) continue;
                        parent[n.x * h + n.y] = c.x * h + c.y;
                        if (!reached[n.x, n.y] && !IsWallCell(map, n.x, n.y)) { hit = n; break; }
                        q.Enqueue(n);
                    }
                }
                if (hit.x < 0) return;

                // caminho de volta até a área alcançada; a altura da passagem é a da célula de onde ela sai
                var path = new List<Vector2Int>();
                int cur = hit.x * h + hit.y;
                while (cur >= 0 && parent[cur] != -1) { path.Add(new Vector2Int(cur / h, cur % h)); cur = parent[cur]; }
                int startH = cur >= 0 ? map.heights[cur] : PlainLevel;
                foreach (var p in path)
                    for (int dx = -2; dx <= 2; dx++)
                        for (int dy = -2; dy <= 2; dy++)
                        {
                            int x = p.x + dx, y = p.y + dy;
                            if (x < 0 || y < 0 || x >= w || y >= h || reached[x, y]) continue;
                            SetFlat(map, x, y, startH);
                        }
                // bolsão inteiro (células ligadas por degraus pequenos ao ponto atingido) nivelado na mesma altura
                var pocket = new Queue<Vector2Int>();
                var seen = new bool[w, h];
                pocket.Enqueue(hit); seen[hit.x, hit.y] = true;
                int oldH = map.HeightAt(hit.x, hit.y);
                var cells = new List<Vector2Int>();
                while (pocket.Count > 0)
                {
                    var c = pocket.Dequeue(); cells.Add(c);
                    foreach (var d in Dirs4)
                    {
                        var n = c + d;
                        if (n.x < 0 || n.y < 0 || n.x >= w || n.y >= h || seen[n.x, n.y] || reached[n.x, n.y] || IsWallCell(map, n.x, n.y)) continue;
                        if (Mathf.Abs(map.HeightAt(n.x, n.y) - map.HeightAt(c.x, c.y)) > maxStep) continue;
                        seen[n.x, n.y] = true; pocket.Enqueue(n);
                    }
                }
                foreach (var c in cells) SetFlat(map, c.x, c.y, startH);
            }
        }

        /// <summary>Pedaço de parede pequeno (pilar solto de crista diagonal) volta ao patamar dele.</summary>
        private static void DropWallBits(MapData map, int minCells)
        {
            int w = map.width, h = map.height;
            var seen = new bool[w, h];
            var comp = new List<Vector2Int>();
            var q = new Queue<Vector2Int>();
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                {
                    if (seen[x, y] || !IsWallCell(map, x, y)) continue;
                    comp.Clear(); q.Enqueue(new Vector2Int(x, y)); seen[x, y] = true;
                    while (q.Count > 0)
                    {
                        var c = q.Dequeue(); comp.Add(c);
                        for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                int nx = c.x + dx, ny = c.y + dy;
                                if (nx < 0 || ny < 0 || nx >= w || ny >= h || seen[nx, ny] || !IsWallCell(map, nx, ny)) continue;
                                seen[nx, ny] = true; q.Enqueue(new Vector2Int(nx, ny));
                            }
                    }
                    if (comp.Count >= minCells) continue;
                    foreach (var c in comp)
                    {
                        int f = map.Flat(c.x, c.y);
                        map.heights[f] -= WallRise;
                        map.wallCells[f] = false;
                        map.terrainNames[f] = "forest_moss";
                    }
                }
        }

        private static bool IsWallCell(MapData map, int x, int y) => map.wallCells != null && map.wallCells[map.Flat(x, y)];

        private static void SetFlat(MapData map, int x, int y, int height)
        {
            int f = map.Flat(x, y);
            map.heights[f] = height;
            if (map.wallCells != null && map.wallCells[f]) { map.wallCells[f] = false; map.terrainNames[f] = "forest_mossdirt"; }
        }

        private static bool[,] Reach(MapData map, int maxStep)
        {
            int w = map.width, h = map.height;
            var reached = new bool[w, h];
            var q = new Queue<Vector2Int>();
            var s = new Vector2Int(w / 2, h / 2);
            reached[s.x, s.y] = true; q.Enqueue(s);
            while (q.Count > 0)
            {
                var c = q.Dequeue(); int hc = map.HeightAt(c.x, c.y);
                foreach (var d in Dirs4)
                {
                    var n = c + d;
                    if (n.x < 0 || n.y < 0 || n.x >= w || n.y >= h || reached[n.x, n.y]) continue;
                    if (Mathf.Abs(map.HeightAt(n.x, n.y) - hc) > maxStep) continue;
                    reached[n.x, n.y] = true; q.Enqueue(n);
                }
            }
            return reached;
        }
    }
}
