using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Encaixe de outra planta ao trocar de node (2026-12-28, Marcus: "ela deveria encaixar outro mapa quando trocar de node"). Antes o mapa só crescia
    /// em faixas de mata fechada e a luta seguinte caía no meio das árvores. Agora a planta inteira do node (Covil, Portão...) entra colada na borda
    /// mais perto do grupo, com clareiras, trilhas e entradas, e uma trilha é aberta do grupo até a entrada mais fácil dela.
    ///
    /// Vai para GridManager.Growths como todo crescimento, em blocos de 4 números: um cabeçalho (planta, semente, posição), os pontos da trilha e, por
    /// fim, os lados. A trilha é gravada porque depende do que estava de pé na hora, e quem reconecta parte do mapa intacto.
    /// </summary>
    public static partial class MapExpansion
    {
        private const int DockMark = int.MinValue, TrailMark = int.MinValue + 1, NoPoint = -1;
        /// <summary>Entre um ponto gravado da trilha e o seguinte.</summary>
        private const int TrailStep = 3;

        private sealed class Docking
        {
            public PlanKind Kind; public int Seed, Along;
            /// <summary>Coordenada global. Vazio = ainda por achar.</summary>
            public readonly List<Vector2Int> Trail = new List<Vector2Int>();
            /// <summary>De onde a trilha sai (coordenada de antes do crescimento).</summary>
            public Vector2Int From;
        }

        private static int Pack(Vector2Int g) => (g.x + 16000) << 15 | (g.y + 16000);
        private static Vector2Int Unpack(int v) => new Vector2Int((v >> 15) - 16000, (v & 0x7FFF) - 16000);

        /// <summary>
        /// Onde a planta entra e o que sai do mapa antigo. <paramref name="along"/>: começo dela ao longo da borda. Puro: mesmo estado = mesma resposta.
        /// </summary>
        public static Sides PlanDock(int width, int height, Vector2Int party, IEnumerable<(Vector2Int anchor, int size)> keepers, int size, int pick, int trim, out int along)
        {
            int strip = GridManager.ChunkSize;
            var far = new[] { party.x, width - party.x, party.y, height - party.y };   // esquerda, direita, baixo, cima
            int min = Mathf.Min(Mathf.Min(far[0], far[1]), Mathf.Min(far[2], far[3])); var near = new List<int>();
            for (int i = 0; i < 4; i++) if (far[i] <= min + 8) near.Add(i);   // quase empate: a semente decide, para o caminho não ir sempre para o mesmo lado
            int side = near[(int)((uint)pick % (uint)near.Count)];
            int left = party.x, right = width - party.x, down = party.y, up = height - party.y;
            foreach (var (a, n) in keepers)
            { left = Mathf.Min(left, a.x); right = Mathf.Min(right, width - (a.x + n)); down = Mathf.Min(down, a.y); up = Mathf.Min(up, height - (a.y + n)); }

            bool flat = side < 2; int len = flat ? height : width, lo = flat ? down : left, hi = flat ? up : right, cutLo = 0, cutHi = 0;
            while (len - cutLo - cutHi - strip >= size)
            {   // na largura, o mapa volta ao tamanho da planta: sem sobra, não há faixa de mata para preencher
                int a = lo - cutLo, b = hi - cutHi; if (Mathf.Max(a, b) < strip + strip / 2) break;
                if (a >= b) cutLo += strip; else cutHi += strip;
            }
            int back = side == 0 ? right : side == 1 ? left : side == 2 ? up : down, cutBack = 0, deep = flat ? width : height;
            while (trim > 0 && back - cutBack >= strip + trim && deep - cutBack - strip >= strip) cutBack += strip;

            int room = len - cutLo - cutHi - size, want = (flat ? party.y : party.x) - cutLo - size / 2;
            along = Mathf.Clamp(Mathf.RoundToInt(want / (float)strip) * strip, 0, Mathf.Max(0, room));
            var s = new Sides();
            if (flat) { s.Down = -cutLo; s.Up = -cutHi; } else { s.Left = -cutLo; s.Right = -cutHi; }
            if (side == 0) { s.Left = size; s.Right = -cutBack; } else if (side == 1) { s.Right = size; s.Left = -cutBack; }
            else if (side == 2) { s.Down = size; s.Up = -cutBack; } else { s.Up = size; s.Down = -cutBack; }
            return s;
        }

        /// <summary>
        /// Encaixa a planta do node ao lado do grupo. Devolve quanto as células andaram e o centro da entrada onde as feras aparecem: a que fica mais
        /// perto de <paramref name="distance"/> casas do grupo. Falso se este mapa não aceita encaixe (não veio do gerador, ou é pequeno demais).
        /// </summary>
        public static bool Dock(GridManager grid, PlanKind kind, int seed, Vector2Int party, int distance, TileEffectManager tileFx, out Vector2Int shift, out Vector2Int encounter)
        {
            shift = Vector2Int.zero; encounter = party; int size = BattlePlan.DefaultSize;
            if (grid == null || !grid.Generated || grid.width < size || grid.height < size) return false;
            var keepers = new List<(Vector2Int, int)>(); AddKeepers(grid, keepers); var t = Tuning.Get();
            var s = PlanDock(grid.width, grid.height, party, keepers, size, (int)(ForestGenerator.Hash(seed + 7717, 3, 5) & 0xFFFF), t != null ? t.mapTrimDistance : 54, out int along);
            Grow(grid, s, tileFx, new Docking { Kind = kind, Seed = seed, Along = along, From = party });
            shift = new Vector2Int(s.Left, s.Down); party += shift;
            int best = int.MaxValue;
            foreach (var z in grid.Spawns)
            {
                var c = new Vector2Int(z.x + z.w / 2, z.y + z.h / 2); int d = ExploreRules.Chebyshev(c, party), miss = Mathf.Abs(d - distance) + (d < distance / 2 ? 1000 : 0);
                if (miss < best) { best = miss; encounter = c; }
            }
            return true;
        }

        /// <summary>O canto da planta no mapa novo.</summary>
        private static Vector2Int DockAt(Sides s, int along, int ow, int oh, int size) =>
            s.Left == size ? new Vector2Int(0, along) : s.Right == size ? new Vector2Int(s.Left + ow, along) : s.Down == size ? new Vector2Int(along, 0) : new Vector2Int(along, s.Down + oh);

        /// <summary>Copia a planta para o canto <paramref name="at"/>: chão, alturas, paredes, objetos e entradas (as do node anterior saem).</summary>
        private static void Lay(MapData map, MapData plan, Vector2Int at)
        {
            for (int x = 0; x < plan.width; x++)
                for (int y = 0; y < plan.height; y++)
                {
                    int f = map.Flat(at.x + x, at.y + y), g = plan.Flat(x, y);
                    map.terrainNames[f] = plan.terrainNames[g]; map.heights[f] = plan.heights[g]; map.voidCells[f] = false; map.objectNames[f] = "";
                    map.rampCells[f] = plan.rampCells[g]; map.wallCells[f] = plan.wallCells[g];
                }
            foreach (var p in plan.props) map.props.Add(p.Shifted(at.x, at.y));
            map.spawns.Clear();
            foreach (var z in plan.spawns) map.spawns.Add(new SpawnArea { team = z.team, x = z.x + at.x, y = z.y + at.y, w = z.w, h = z.h });
        }

        private static bool Solid(PropPlacement p) { var d = PropCatalog.Get(p.id); return d != null && d.block != PropBlock.None; }

        /// <summary>
        /// O caminho mais fácil do grupo até uma entrada da planta: prefere o que já é aberto e plano, e só atravessa mata quando não há outro jeito.
        /// Conta inteira e desempate por posição, para sair igual em toda máquina.
        /// </summary>
        private static List<Vector2Int> FindTrail(MapData map, Vector2Int from)
        {
            int w = map.width, h = map.height; var sum = new int[w + 1, h + 1]; var shut = new bool[w, h];
            foreach (var p in map.props) if (Solid(p)) for (int x = Mathf.Max(0, p.x); x < Mathf.Min(w, p.x + p.Size.x); x++) for (int y = Mathf.Max(0, p.y); y < Mathf.Min(h, p.y + p.Size.y); y++) shut[x, y] = true;
            for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) sum[x + 1, y + 1] = sum[x, y + 1] + sum[x + 1, y] - sum[x, y] + (shut[x, y] || map.wallCells[map.Flat(x, y)] ? 1 : 0);
            int Around(int x, int y) { int x0 = Mathf.Max(0, x - 2), y0 = Mathf.Max(0, y - 2), x1 = Mathf.Min(w, x + 3), y1 = Mathf.Min(h, y + 3); return sum[x1, y1] - sum[x0, y1] - sum[x1, y0] + sum[x0, y0]; }
            bool Goal(int x, int y) { foreach (var z in map.spawns) if (x >= z.x + 3 && y >= z.y + 3 && x < z.x + z.w - 3 && y < z.y + z.h - 3) return true; return false; }

            var cost = new int[w * h]; var back = new int[w * h]; for (int i = 0; i < cost.Length; i++) { cost[i] = int.MaxValue; back[i] = -1; }
            from = new Vector2Int(Mathf.Clamp(from.x, 0, w - 1), Mathf.Clamp(from.y, 0, h - 1)); int start = map.Flat(from.x, from.y), end = -1;
            var open = new SortedSet<(int c, int at)> { (0, start) }; cost[start] = 0;
            while (open.Count > 0)
            {
                var top = open.Min; open.Remove(top); int x = top.at / h, y = top.at % h;
                if (Goal(x, y)) { end = top.at; break; }
                for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                {
                    int nx = x + dx, ny = y + dy; if ((dx == 0 && dy == 0) || nx < 3 || ny < 3 || nx >= w - 3 || ny >= h - 3) continue;
                    int to = map.Flat(nx, ny), climb = Mathf.Abs(map.heights[to] - map.heights[top.at]);
                    int c = top.c + (dx != 0 && dy != 0 ? 14 : 10) + 6 * Around(nx, ny) + 25 * Mathf.Max(0, climb - 1);
                    if (c >= cost[to]) continue;
                    if (cost[to] != int.MaxValue) open.Remove((cost[to], to));
                    cost[to] = c; back[to] = top.at; open.Add((c, to));
                }
            }
            var path = new List<Vector2Int>(); for (int at = end; at >= 0; at = back[at]) path.Add(new Vector2Int(at / h, at % h));
            path.Reverse(); var l = new List<Vector2Int>();
            for (int i = 0; i < path.Count; i++) if (i % TrailStep == 0 || i == path.Count - 1) l.Add(path[i]);
            return l;
        }

        /// <summary>Abre a trilha: 7 casas livres de largura, 1 de altura a cada 2 casas no máximo, chão de terra no meio. O que já serve fica como está.</summary>
        private static void OpenTrail(MapData map, List<Vector2Int> points)
        {
            var path = new List<Vector2Int>();
            for (int i = 0; i + 1 < points.Count; i++)
            {
                var d = points[i + 1] - points[i]; int n = Mathf.Max(1, Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)));
                for (int k = 0; k < n; k++) path.Add(points[i] + new Vector2Int((2 * d.x * k + (d.x < 0 ? -n : n)) / (2 * n), (2 * d.y * k + (d.y < 0 ? -n : n)) / (2 * n)));
            }
            if (points.Count > 0) path.Add(points[points.Count - 1]);
            if (path.Count < 2) return;
            // Altura de uma crista não conta: ela pode ter caído, e quem reconecta a vê de pé.
            int High(int f) => map.wallCells[f] ? ForestGenerator.PlainLevel : map.heights[f];
            var level = path.ConvertAll(p => High(map.Flat(p.x, p.y)));
            for (int i = 1; i < level.Count; i++) level[i] = i == level.Count - 1 ? level[i] : Mathf.Clamp(level[i], level[i - 1] - i % 2, level[i - 1] + i % 2);
            for (int i = level.Count - 2; i >= 0; i--) level[i] = Mathf.Clamp(level[i], level[i + 1] - (i + 1) % 2, level[i + 1] + (i + 1) % 2);

            var owner = new Dictionary<int, (int far, int i)>();
            for (int i = 0; i < path.Count; i++)
                for (int dx = -4; dx <= 4; dx++) for (int dy = -4; dy <= 4; dy++)
                {
                    int x = path[i].x + dx, y = path[i].y + dy, far = dx * dx + dy * dy; if (far > 20 || x < 0 || y < 0 || x >= map.width || y >= map.height) continue;
                    int f = map.Flat(x, y); if (!owner.TryGetValue(f, out var o) || far < o.far) owner[f] = (far, i);
                }
            foreach (var kv in owner)
            {
                int f = kv.Key, to = level[kv.Value.i];
                if (map.wallCells[f] || Mathf.Abs(map.heights[f] - to) > (kv.Value.far <= 13 ? 0 : 1)) { map.heights[f] = to; map.wallCells[f] = false; }
                if (kv.Value.far <= 2) map.terrainNames[f] = "forest_dirt";
            }
            map.props.RemoveAll(p => Solid(p) && path.Exists(c => c.x + 3 >= p.x && c.x - 3 < p.x + p.Size.x && c.y + 3 >= p.y && c.y - 3 < p.y + p.Size.y));
            foreach (var c in path) ForestGenerator.ComputeRamps(map, c.x - 4, c.y - 4, c.x + 5, c.y + 5);
        }
    }
}
