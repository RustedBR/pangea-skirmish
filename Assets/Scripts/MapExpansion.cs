using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Mapa contínuo (2026-12-27): além de crescer, o mapa corta chunks longe de tudo (Sides negativos); ver <see cref="PlanStream"/>.
    /// GDD-029 §5: o mapa começa em 90×90 e ganha uma faixa nova no lado de que uma unidade
    /// chegou a menos de <c>mapExpandTrigger</c> tiles. A faixa repete terreno e altura da borda
    /// vizinha (não cria parede artificial) e é determinística: mesmo mapa = mesma faixa em todos
    /// os clientes (lockstep).
    /// Roda só na entrada do planejamento, nunca no meio da ação.
    /// </summary>
    public static partial class MapExpansion
    {
        /// <summary>Quanto mexer em cada lado: positivo cresce, negativo corta (2026-12-27, mapa contínuo).</summary>
        public struct Sides
        {
            public int Left, Right, Down, Up;
            public bool Any => Left != 0 || Right != 0 || Down != 0 || Up != 0;
            public bool Grows => Left > 0 || Right > 0 || Down > 0 || Up > 0;
            public bool Trims => Left < 0 || Right < 0 || Down < 0 || Up < 0;
        }

        /// <summary>Quanto crescer em cada lado (núcleo puro, testável).</summary>
        /// <summary>2026-11-29: só UMA unidade expande o mapa por round — a primeira da lista que estiver
        /// perto da borda (jogadores vêm antes das feras na ordem de <see cref="ExpandIfNeeded"/>).
        /// Fica como estava para quem ainda usa; o jogo passou a usar <see cref="PlanStream"/>.</summary>
        public static Sides Plan(int width, int height, IEnumerable<(Vector2Int anchor, int size)> bodies, int trigger, int strip)
        {
            var s = new Sides();
            if (strip <= 0) return s;
            foreach (var (a, size) in bodies)
            {
                if (s.Any) break;
                if (a.x < trigger) s.Left = strip;
                if (width - (a.x + size) < trigger) s.Right = strip;
                if (a.y < trigger) s.Down = strip;
                if (height - (a.y + size) < trigger) s.Up = strip;
            }
            return s;
        }

        /// <summary>
        /// Mapa contínuo em chunks (2026-12-27, Marcus): o mapa é uma janela sobre a floresta infinita (a mesma semente gera qualquer
        /// coordenada global). Cresce um chunk inteiro em TODO lado de que algum jogador chegou perto, e corta um chunk de cada lado
        /// em que nada do jogo está a menos de <paramref name="trimDistance"/> casas. Núcleo puro: mesmo estado = mesmo resultado.
        /// </summary>
        /// <param name="growers">Corpos que puxam o mapa (jogadores vivos fora da entrada).</param>
        /// <param name="keepers">Tudo que segura um pedaço do mapa (todas as unidades, vivas ou não, muralhas e zonas).</param>
        /// <param name="trigger">Distância da borda que faz crescer.</param>
        /// <param name="strip">Largura de cada crescimento ou corte (múltiplo do chunk).</param>
        /// <param name="trimDistance">Distância mínima entre a faixa cortada e qualquer coisa que a segure (≤ 0 = nunca corta).</param>
        /// <param name="minSide">O mapa nunca fica menor que isso em nenhum eixo por causa de corte.</param>
        public static Sides PlanStream(int width, int height, IEnumerable<(Vector2Int anchor, int size)> growers,
                                       IEnumerable<(Vector2Int anchor, int size)> keepers, int trigger, int strip, int trimDistance, int minSide)
        {
            var s = new Sides();
            if (strip <= 0) return s;
            if (growers != null)
                foreach (var (a, size) in growers)
                {
                    if (a.x < trigger) s.Left = strip;
                    if (width - (a.x + size) < trigger) s.Right = strip;
                    if (a.y < trigger) s.Down = strip;
                    if (height - (a.y + size) < trigger) s.Up = strip;
                }
            if (trimDistance <= 0) return s;

            // Menor distância de cada borda a qualquer coisa que segure o mapa.
            int left = int.MaxValue, right = int.MaxValue, down = int.MaxValue, up = int.MaxValue;
            if (keepers != null)
                foreach (var (a, size) in keepers)
                {
                    left = Mathf.Min(left, a.x); right = Mathf.Min(right, width - (a.x + size));
                    down = Mathf.Min(down, a.y); up = Mathf.Min(up, height - (a.y + size));
                }
            int need = strip + trimDistance;
            int w = width + Mathf.Max(0, s.Left) + Mathf.Max(0, s.Right), h = height + Mathf.Max(0, s.Down) + Mathf.Max(0, s.Up);
            // Corta o lado mais folgado primeiro (empate: esquerda, direita, baixo, cima), um chunk por lado e por round.
            if (s.Left == 0 && s.Right == 0)
            {
                bool l = left >= need && w - strip >= minSide, r = right >= need && w - strip >= minSide;
                if (l && r && w - 2 * strip < minSide) { if (left >= right) r = false; else l = false; }
                if (l) { s.Left = -strip; w -= strip; }
                if (r) { s.Right = -strip; w -= strip; }
            }
            else if (s.Left == 0 && left >= need && w - strip >= minSide) s.Left = -strip;
            else if (s.Right == 0 && right >= need && w - strip >= minSide) s.Right = -strip;
            if (s.Down == 0 && s.Up == 0)
            {
                bool d = down >= need && h - strip >= minSide, u = up >= need && h - strip >= minSide;
                if (d && u && h - 2 * strip < minSide) { if (down >= up) u = false; else d = false; }
                if (d) s.Down = -strip;
                if (u) s.Up = -strip;
            }
            else if (s.Down == 0 && down >= need && h - strip >= minSide) s.Down = -strip;
            else if (s.Up == 0 && up >= need && h - strip >= minSide) s.Up = -strip;
            return s;
        }

        /// <summary>Largura arredondada para cima em chunks inteiros: as faixas e os cortes caem sempre na grade dos chunks.</summary>
        public static int ChunkStrip(int tiles) => Mathf.Max(1, (Mathf.Max(1, tiles) + GridManager.ChunkSize - 1) / GridManager.ChunkSize) * GridManager.ChunkSize;

        /// <summary>O personagem ainda está numa das entradas do mapa?</summary>
        public static bool AtEntry(GridManager grid, Vector2Int anchor)
        {
            foreach (var z in grid.Spawns) if (z.Rect.Contains(anchor)) return true;
            return false;
        }

        /// <summary>
        /// Expande o grid se alguma unidade viva está perto da borda e corta chunks longe de tudo. True se mudou.
        /// <paramref name="round"/>: round que começa. Só no primeiro a entrada segura o mapa (2026-12-27: antes ela segurava sempre,
        /// e quem andava até a borda dentro da própria entrada, que encosta nas bordas SO e NO, nunca fazia o mapa crescer).
        /// </summary>
        public static bool ExpandIfNeeded(GridManager grid, IList<Unit> units, TileEffectManager tileFx, int round = 1)
        {
            if (grid == null || units == null || ArmyScenario.Running) return false;   // exércitos já nascem na borda de um mapa grande
            var t = Tuning.Get();
            int trigger = t != null ? t.mapExpandTrigger : 9;
            int strip = ChunkStrip(t != null ? t.mapExpandWidth : GridManager.ChunkSize);
            int trim = grid.Generated && t != null ? t.mapTrimDistance : 0;   // só a floresta gerada sabe refazer o que foi cortado
            int minSide = t != null ? t.mapMinSide : BattlePlan.DefaultSize;

            var growers = new List<(Vector2Int, int)>();
            var keepers = new List<(Vector2Int, int)>();
            foreach (var u in units)
            {
                if (u == null || (u.Grid != null && u.Grid != grid)) continue;
                keepers.Add((u.anchor, u.stats.Footprint));
                if (u.IsDead || BeastAI.Controls(u)) continue;   // feras não puxam o mapa: só seguram o pedaço onde estão
                if (round <= 1 && AtEntry(grid, u.anchor)) continue;   // nascer na borda não faz o mapa crescer
                growers.Add((u.anchor, u.stats.Footprint));
            }
            if (trim > 0) AddKeepers(grid, keepers);
            var s = PlanStream(grid.width, grid.height, growers, keepers, trigger, strip, trim, minSide);
            return s.Any && Grow(grid, s, tileFx);
        }

        /// <summary>Tudo além das unidades da lista que não pode cair fora do mapa: unidades registradas, muralhas e zonas de magia.</summary>
        private static void AddKeepers(GridManager grid, List<(Vector2Int, int)> keepers)
        {
            foreach (var u in UnitRegistry.Tracked)
                if (u != null && (u.Grid == null || u.Grid == grid)) keepers.Add((u.anchor, u.stats != null ? u.stats.Footprint : 1));
            foreach (var b in SpellResolver.WallBlocks)
                if (b.grid == grid) foreach (var c in SpellResolver.BlockCells(b.x, b.y)) keepers.Add((c, 1));
            var field = SpellField.Current;
            if (field != null) foreach (var z in field.Zones) foreach (var c in z.Cells) keepers.Add((c, 1));
        }

        /// <summary>
        /// Garante que o retângulo <paramref name="area"/> (coordenada local de agora, pode sair do mapa) exista, crescendo em chunks
        /// inteiros. Devolve quanto as células andaram (some ao retângulo para ter a coordenada nova). Mesmo estado = mesmo crescimento
        /// em toda máquina, e fica em <see cref="GridManager.Growths"/> (quem reconecta refaz igual).
        /// </summary>
        public static Vector2Int EnsureArea(GridManager grid, RectInt area, TileEffectManager tileFx)
        {
            if (grid == null) return Vector2Int.zero;
            var s = new Sides
            {
                Left = area.xMin < 0 ? ChunkStrip(-area.xMin) : 0,
                Right = area.xMax > grid.width ? ChunkStrip(area.xMax - grid.width) : 0,
                Down = area.yMin < 0 ? ChunkStrip(-area.yMin) : 0,
                Up = area.yMax > grid.height ? ChunkStrip(area.yMax - grid.height) : 0,
            };
            if (!s.Any) return Vector2Int.zero;
            Grow(grid, s, tileFx);
            return new Vector2Int(s.Left, s.Down);
        }

        // ---------------- encontro da camada nova no cooperativo contínuo ----------------

        /// <summary>Metade do lado da área onde as feras de uma camada aparecem.</summary>
        public const int EncounterHalf = 10;

        /// <summary>Centro (casa inteira) dos corpos do grupo; <paramref name="fallback"/> se não há ninguém. Soma inteira: igual em toda máquina.</summary>
        public static Vector2Int PartyCenter(IEnumerable<(Vector2Int anchor, int size)> bodies, Vector2Int fallback)
        {
            long sx = 0, sy = 0; int n = 0;
            foreach (var (a, size) in bodies) { sx += 2L * a.x + size; sy += 2L * a.y + size; n++; }
            if (n == 0) return fallback;
            return new Vector2Int((int)(sx / (2L * n)), (int)(sy / (2L * n)));
        }

        /// <summary>
        /// Centro do encontro da camada <paramref name="layer"/>: <paramref name="distance"/> casas adiante do grupo, numa das 8 direções
        /// sorteada pela semente da camada (diagonal com o mesmo comprimento, arredondado). Puro e inteiro.
        /// </summary>
        public static Vector2Int EncounterCenter(Vector2Int party, int layerSeed, int layer, int distance)
        {
            int dir = (int)(ForestGenerator.Hash(layerSeed + 7717, layer, 3) % 8u);
            int dx = dir == 0 || dir == 1 || dir == 7 ? 1 : dir == 3 || dir == 4 || dir == 5 ? -1 : 0;
            int dy = dir == 1 || dir == 2 || dir == 3 ? 1 : dir == 5 || dir == 6 || dir == 7 ? -1 : 0;
            int d = dx != 0 && dy != 0 ? (distance * 7 + 5) / 10 : distance;
            return new Vector2Int(party.x + dx * d, party.y + dy * d);
        }

        /// <summary>Área que precisa existir em volta do encontro: a das feras e uma folga para ninguém nascer colado na borda.</summary>
        public static RectInt EncounterArea(Vector2Int center, int margin)
        {
            int r = EncounterHalf + Mathf.Max(0, margin);
            return new RectInt(center.x - r, center.y - r, 2 * r, 2 * r);
        }

        /// <summary>
        /// Quem reconecta carrega o mapa do começo da luta: cresce aqui as mesmas faixas, na mesma ordem, que o host já cresceu (2026-12-26). Sem isto as
        /// posições do host caíam em outro lugar do mapa. Devolve falso se os dois mapas cresceram diferente.
        /// </summary>
        public static bool Replay(GridManager grid, List<int> host)
        {
            if (grid == null || host == null) return true;
            for (int i = 0; i < grid.Growths.Count; i++) if (i >= host.Count || host[i] != grid.Growths[i]) return false;
            Docking dock = null;
            for (int i = grid.Growths.Count; i + 3 < host.Count; i += 4)
            {
                if (host[i] == DockMark) { dock = new Docking { Kind = (PlanKind)host[i + 1], Seed = host[i + 2], Along = host[i + 3] }; continue; }
                if (host[i] == TrailMark) { for (int k = 1; k < 4; k++) if (host[i + k] != NoPoint) dock?.Trail.Add(Unpack(host[i + k])); continue; }
                Grow(grid, new Sides { Left = host[i], Right = host[i + 1], Down = host[i + 2], Up = host[i + 3] }, null, dock); dock = null;
            }
            return true;
        }

        private static bool Grow(GridManager grid, Sides s, TileEffectManager tileFx, Docking dock = null)
        {
            int ow = grid.width, oh = grid.height;
            int nw = ow + s.Left + s.Right, nh = oh + s.Down + s.Up;
            var map = MapData.CreateEmpty(nw, nh);
            for (int nx = 0; nx < nw; nx++)
            for (int ny = 0; ny < nh; ny++)
            {
                int ox = nx - s.Left, oy = ny - s.Down;
                int f = map.Flat(nx, ny);
                if (ox >= 0 && oy >= 0 && ox < ow && oy < oh)
                {
                    map.terrainNames[f] = grid.GetTerrainName(ox, oy);
                    map.heights[f] = grid.GroundHeight(ox, oy);   // o chão; a Muralha volta a subir em RebuildFromMap
                    map.voidCells[f] = grid.IsVoid(ox, oy);
                    map.objectNames[f] = grid.GetObjectName(ox, oy) ?? "";
                    continue;
                }
                int bx = Mathf.Clamp(ox, 0, ow - 1), by = Mathf.Clamp(oy, 0, oh - 1);
                string terrain = grid.GetTerrainName(bx, by);
                map.terrainNames[f] = string.IsNullOrEmpty(terrain) || grid.IsVoid(bx, by) ? "grass_tile_full" : terrain;
                map.heights[f] = grid.IsVoid(bx, by) ? 0 : grid.GroundHeight(bx, by);   // a Muralha na borda não vira terreno novo
                map.voidCells[f] = false;
                map.objectNames[f] = "";
            }

            // Props do mapa antigo vão junto com o deslocamento; o que ficou fora (corte do mapa contínuo) sai inteiro.
            map.props = grid.ExportProps(s.Left, s.Down);
            if (s.Trims) map.props.RemoveAll(p => p.x < 0 || p.y < 0 || p.x + p.Size.x > nw || p.y + p.Size.y > nh);
            if (grid.Generated)
            {
                // Floresta gerada (2026-12-19): a faixa nova sai do gerador pela coordenada global — relevo, rampas,
                // chão e árvores continuam o mapa em vez de copiar a borda. Igual em todos os clientes (mesma semente).
                map.generated = true; map.genSeed = dock != null ? dock.Seed : grid.GenSeed; map.genPlan = dock != null ? (int)dock.Kind : grid.GenPlan;
                foreach (var z in grid.Spawns)
                {   // entrada cortada some; meio cortada fica só com o que sobrou
                    int x0 = Mathf.Max(0, z.x + s.Left), y0 = Mathf.Max(0, z.y + s.Down);
                    int x1 = Mathf.Min(nw, z.x + s.Left + z.w), y1 = Mathf.Min(nh, z.y + s.Down + z.h);
                    if (x1 > x0 && y1 > y0) map.spawns.Add(new SpawnArea { team = z.team, x = x0, y = y0, w = x1 - x0, h = y1 - y0 });
                }
                var origin = grid.GenOrigin - new Vector2Int(s.Left, s.Down);
                map.genOriginX = origin.x; map.genOriginY = origin.y;
                map.rampCells = new bool[nw * nh];
                map.wallCells = new bool[nw * nh];
                for (int ox = 0; ox < ow; ox++)
                    for (int oy = 0; oy < oh; oy++)
                    {
                        int nx = ox + s.Left, ny = oy + s.Down;
                        if (nx < 0 || ny < 0 || nx >= nw || ny >= nh) continue;   // cortado
                        map.rampCells[map.Flat(nx, ny)] = grid.IsRamp(ox, oy);
                        map.wallCells[map.Flat(nx, ny)] = grid.IsRidgeCell(ox, oy);   // identidade da crista segue o mapa velho
                    }
                // Faixas novas só nos lados que crescem. Em x, o mapa antigo ocupa [ix0, ix1) do novo (o corte pode ter tirado um pedaço).
                int ix0 = Mathf.Max(0, s.Left), ix1 = Mathf.Min(nw, s.Left + ow);
                var strips = new List<RectInt>();
                if (s.Left > 0)  strips.Add(new RectInt(0, 0, s.Left, nh));
                if (s.Right > 0) strips.Add(new RectInt(s.Left + ow, 0, s.Right, nh));
                if (s.Down > 0 && ix1 > ix0) strips.Add(new RectInt(ix0, 0, ix1 - ix0, s.Down));
                if (s.Up > 0 && ix1 > ix0)   strips.Add(new RectInt(ix0, s.Down + oh, ix1 - ix0, s.Up));
                var plan = dock != null ? BattlePlan.Generate(dock.Kind, dock.Seed) : null; var dockAt = Vector2Int.zero;
                if (plan != null)
                {   // a planta cobre a faixa nova; se o mapa antigo era mais largo que ela, a mata preenche só a sobra
                    dockAt = DockAt(s, dock.Along, ow, oh, plan.width); var hole = new RectInt(dockAt.x, dockAt.y, plan.width, plan.height); var rest = new List<RectInt>();
                    foreach (var r in strips)
                    {
                        if (!r.Overlaps(hole)) { rest.Add(r); continue; }
                        if (hole.yMin > r.yMin) rest.Add(new RectInt(r.xMin, r.yMin, r.width, hole.yMin - r.yMin));
                        if (hole.yMax < r.yMax) rest.Add(new RectInt(r.xMin, hole.yMax, r.width, r.yMax - hole.yMax));
                        if (hole.xMin > r.xMin) rest.Add(new RectInt(r.xMin, hole.yMin, hole.xMin - r.xMin, hole.height));
                        if (hole.xMax < r.xMax) rest.Add(new RectInt(hole.xMax, hole.yMin, r.xMax - hole.xMax, hole.height));
                    }
                    strips = rest;
                    grid.ForgetBlocks(new RectInt(hole.position + origin, hole.size));   // objeto novo na coordenada de um que já caiu: nasce inteiro
                }
                if (grid.GenPlan != 0) foreach (var r in strips) BattlePlan.FillStrip(map, (PlanKind)map.genPlan, map.genSeed, origin, r);
                else foreach (var r in strips) ForestGenerator.FillRect(map, grid.GenSeed, origin, r.xMin, r.yMin, r.xMax, r.yMax);
                grid.LowerDeadRidgesInto(map, origin, new RectInt(s.Left, s.Down, ow, oh));   // bloco caído que cruza a costura continua caído
                if (grid.GenPlan != 0) foreach (var r in strips) BattlePlan.PlantStrip(map, map.genSeed, origin, r);
                else foreach (var r in strips) ForestGenerator.PlaceProps(map, grid.GenSeed, origin, r.xMin, r.yMin, r.xMax, r.yMax);
                if (plan != null)
                {
                    Lay(map, plan, dockAt);
                    if (dock.Trail.Count == 0) dock.Trail.AddRange(FindTrail(map, dock.From + new Vector2Int(s.Left, s.Down)).ConvertAll(p => p + origin));
                    OpenTrail(map, dock.Trail.ConvertAll(p => p - origin));
                    grid.Growths.AddRange(new[] { DockMark, (int)dock.Kind, dock.Seed, dock.Along });
                    for (int i = 0; i < dock.Trail.Count; i += 3)
                    {
                        grid.Growths.Add(TrailMark);
                        for (int k = i; k < i + 3; k++) grid.Growths.Add(k < dock.Trail.Count ? Pack(dock.Trail[k]) : NoPoint);
                    }
                }
            }
            grid.Growths.Add(s.Left); grid.Growths.Add(s.Right); grid.Growths.Add(s.Down); grid.Growths.Add(s.Up);
            var off = new Vector2Int(s.Left, s.Down);
            if (off != Vector2Int.zero)
            {
                foreach (var u in UnitRegistry.Tracked)
                {
                    if (u == null || (u.Grid != null && u.Grid != grid)) continue;
                    u.anchor += off;
                    u.spawnAnchor += off;   // 2026-12-05: sem isso a descida voltava ao ponto antigo e reexpandia o mapa
                    u.plannedAnchor += off;
                    u.plannedBonusAnchor += off;
                    for (int i = 0; i < u.plannedPath.Count; i++) u.plannedPath[i] += off;
                    var lines = new List<QueuedAction>(u.queue);
                    if (u.PlanStart != null) lines.AddRange(u.PlanStart.Queue);   // a foto do começo do planejamento guarda os mesmos lugares
                    foreach (var q in lines)
                    {   // a fila que atravessa rounds guarda lugares: andam junto (2026-12-26)
                        q.Dest += off; q.Attack.TargetTile += off; q.Spell.TargetTile += off;
                        if (q.Spell.PlanEnd.HasValue) q.Spell.PlanEnd = q.Spell.PlanEnd.Value + off;
                        if (q.Spell.Pieces != null) q.Spell.Pieces = q.Spell.Pieces.ConvertAll(p => p + off);
                    }
                }
                var field = SpellField.Current;
                if (field != null)
                    foreach (var z in field.Zones)
                        for (int i = 0; i < z.Cells.Count; i++) z.Cells[i] += off;
                foreach (var b in SpellResolver.WallBlocks) if (b.grid == grid) { b.x += off.x; b.y += off.y; }
            }

            if (s.Trims)
            {   // nada do jogo fica no que foi cortado (PlanStream garante); por garantia, zona de magia não aponta para fora
                var field = SpellField.Current;
                if (field != null) foreach (var z in field.Zones) z.Cells.RemoveAll(c => c.x < 0 || c.y < 0 || c.x >= nw || c.y >= nh);
                // Os chunks cortados afundam e somem (visual), em vez de sumir de uma vez.
                int kx0 = Mathf.Max(0, -s.Left), ky0 = Mathf.Max(0, -s.Down);
                int kx1 = ow - Mathf.Max(0, -s.Right), ky1 = oh - Mathf.Max(0, -s.Up);
                grid.SinkChunksOutside(new RectInt(kx0, ky0, kx1 - kx0, ky1 - ky0));
            }

            // A expansão é reindexação: o mundo visível não pode andar (senão tudo "teleporta" de uma vez).
            grid.CompensateExpansion(off, nw, nh);
            grid.RebuildFromMap(map);
            grid.AnimateExpansion(off, ow, oh);   // a faixa nova sobe do chão (visual); vale também para expansão só à direita/cima
            if (off != Vector2Int.zero) SpellField.Current?.ShiftVisuals(off, grid);   // lava, lama, vapor e areia andam com as células
            if (off != Vector2Int.zero && tileFx != null)
                tileFx.RemapCells(c => { var n = c + off; return n.x >= 0 && n.y >= 0 && n.x < nw && n.y < nh ? n : new Vector2Int(-1, -1); });
            GameBootstrap.FitPanBounds(grid, Object.FindAnyObjectByType<CameraController>());   // a câmera alcança o mapa novo
            // 2026-12-02: TODAS as unidades, inclusive mortas. A expansão desloca anchor/plannedPath
            // de todo mundo; pular as mortas deixava o corpo visual delas na posição antiga, sem
            // acompanhar a representação lógica (log #74, camada 5).
            foreach (var u in UnitRegistry.Tracked)
                if (u != null && (u.Grid == null || u.Grid == grid)) u.SnapToAnchor();

            Debug.Log($"[MapExpansion] {ow}x{oh} → {nw}x{nh} (esq {s.Left}, dir {s.Right}, baixo {s.Down}, cima {s.Up})");
            return true;
        }
    }
}
