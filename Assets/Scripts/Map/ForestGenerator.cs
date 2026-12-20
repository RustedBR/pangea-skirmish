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
    ///  - Props: árvores gigantes em chão plano, fora da clareira, dos corredores e das paredes, mais densas longe do centro.
    /// </summary>
    public static class ForestGenerator
    {
        public const int LowLevel = 0, PlainLevel = 3, HighLevel = 6, MesaLevel = 9;
        public const int WallRise = 10;
        public const int CorridorStep = 26, CorridorWidth = 6;
        private const int SmoothR = 4;                 // caixa 9×9 da rampa
        public const float ClearingRadius = 18f;
        private const int TreeLattice = 6;             // uma árvore candidata a cada 6×6 células

        // ---------------------------------------------------------------- ruído determinístico

        private static uint Hash(int seed, int x, int y)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9E3779B1u ^ (uint)x * 0x85EBCA6Bu ^ (uint)y * 0xC2B2AE35u;
                h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
                return h;
            }
        }

        private static float Hash01(int seed, int x, int y) => (Hash(seed, x, y) & 0xFFFFFF) / 16777215f;

        private static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
        private static int Mod(int a, int b) { int m = a % b; return m < 0 ? m + b : m; }

        /// <summary>Ruído de valor em grade inteira de passo <paramref name="cell"/> (interpolação suave), 0..1.</summary>
        private static float ValueNoise(int seed, int gx, int gy, int cell)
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

        /// <summary>
        /// Árvores do retângulo (local) [x0,x1)×[y0,y1): só as que cabem inteiras nele, em chão plano, fora de clareira,
        /// corredor e parede e sem pisar em prop já posto. Determinístico pela posição global.
        /// </summary>
        public static void PlaceProps(MapData map, int seed, Vector2Int origin, int x0, int y0, int x1, int y1)
        {
            var def = PropCatalog.Get("GiantTree");
            if (def == null) return;
            if (map.props == null) map.props = new List<PropPlacement>();
            int fp = Mathf.Max(def.sizeX, def.sizeY);
            int gx0 = x0 + origin.x, gy0 = y0 + origin.y, gx1 = x1 + origin.x, gy1 = y1 + origin.y;
            for (int lx = FloorDiv(gx0, TreeLattice) - 1; lx <= FloorDiv(gx1, TreeLattice) + 1; lx++)
                for (int ly = FloorDiv(gy0, TreeLattice) - 1; ly <= FloorDiv(gy1, TreeLattice) + 1; ly++)
                {
                    uint hsh = Hash(seed + 4049, lx, ly);
                    int gx = lx * TreeLattice + (int)(hsh % 3u), gy = ly * TreeLattice + (int)((hsh >> 4) % 3u);
                    int x = gx - origin.x, y = gy - origin.y;
                    if (x < x0 || y < y0 || x + fp > x1 || y + fp > y1) continue;
                    float d = Dist(gx + fp / 2, gy + fp / 2);
                    float density = Mathf.Clamp01((d - ClearingRadius - 3f) / 14f) * 0.95f;
                    if (Hash01(seed + 811, lx, ly) >= density) continue;
                    if (!FlatFree(map, x, y, fp)) continue;
                    map.props.Add(new PropPlacement("GiantTree", x, y, (int)((hsh >> 9) & 3u)));
                }
        }

        private static bool FlatFree(MapData map, int x, int y, int fp)
        {
            int h0 = map.HeightAt(x, y);
            for (int dx = 0; dx < fp; dx++)
                for (int dy = 0; dy < fp; dy++)
                {
                    int cx = x + dx, cy = y + dy, f = map.Flat(cx, cy);
                    if (map.heights[f] != h0 || map.IsVoid(cx, cy)) return false;
                    if (map.rampCells != null && map.rampCells[f]) return false;
                    if (map.wallCells != null && map.wallCells[f]) return false;
                }
            // um anel de 1 célula em volta também plano: árvore não encosta em penhasco, parede nem rampa
            for (int dx = -1; dx <= fp; dx++)
                for (int dy = -1; dy <= fp; dy++)
                {
                    int cx = x + dx, cy = y + dy;
                    if (cx < 0 || cy < 0 || cx >= map.width || cy >= map.height) continue;
                    if (map.HeightAt(cx, cy) != h0) return false;
                }
            foreach (var p in map.props)
            {
                var s = p.Size;
                if (x < p.x + s.x + 1 && p.x < x + fp + 1 && y < p.y + s.y + 1 && p.y < y + fp + 1) return false;
            }
            return true;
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
