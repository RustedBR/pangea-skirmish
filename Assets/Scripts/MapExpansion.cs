using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// GDD-029 §5: o mapa começa em 90×90 e ganha uma faixa nova no lado de que uma unidade
    /// chegou a menos de <c>mapExpandTrigger</c> tiles. A faixa repete terreno e altura da borda
    /// vizinha (não cria parede artificial) e é determinística: mesmo mapa = mesma faixa em todos
    /// os clientes (lockstep).
    /// Roda só na entrada do planejamento, nunca no meio da ação.
    /// </summary>
    public static class MapExpansion
    {
        public struct Sides
        {
            public int Left, Right, Down, Up;
            public bool Any => Left > 0 || Right > 0 || Down > 0 || Up > 0;
        }

        /// <summary>Quanto crescer em cada lado (núcleo puro, testável).</summary>
        /// <summary>2026-11-29: só UMA unidade expande o mapa por round — a primeira da lista que estiver
        /// perto da borda (jogadores vêm antes das feras na ordem de <see cref="ExpandIfNeeded"/>).</summary>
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

        private const int PlanTrigger = 3;

        /// <summary>O personagem ainda está numa das entradas do mapa?</summary>
        public static bool AtEntry(GridManager grid, Vector2Int anchor)
        {
            foreach (var z in grid.Spawns) if (z.Rect.Contains(anchor)) return true;
            return false;
        }

        /// <summary>Expande o grid se alguma unidade viva está perto da borda. True se expandiu.</summary>
        public static bool ExpandIfNeeded(GridManager grid, IList<Unit> units, TileEffectManager tileFx)
        {
            if (grid == null || units == null || ArmyScenario.Running) return false;   // exércitos já nascem na borda de um mapa grande
            var t = Tuning.Get();
            int trigger = t != null ? t.mapExpandTrigger : 9;
            int strip = t != null ? t.mapExpandWidth : 9;
            // Mapa com planta (2026-12-24): os times nascem na borda. Quem ainda está na entrada não faz o mapa crescer, e fora dela só
            // cresce para quem chega mesmo ao limite — antes todo mapa já ganhava uma faixa no primeiro round.
            if (grid.GenPlan != 0) trigger = Mathf.Min(trigger, PlanTrigger);

            // Jogadores primeiro (depois feras); dentro de cada grupo, a ordem da lista (igual em todo cliente).
            var bodies = new List<(Vector2Int, int)>();
            foreach (var pass in new[] { false, true })
                foreach (var u in units)
                    if (u != null && !u.IsDead && (u.Grid == null || u.Grid == grid) && BeastAI.Controls(u) == pass && !AtEntry(grid, u.anchor))
                        bodies.Add((u.anchor, u.stats.Footprint));
            var s = Plan(grid.width, grid.height, bodies, trigger, strip);
            return s.Any && Grow(grid, s, tileFx);
        }

        /// <summary>
        /// Quem reconecta carrega o mapa do começo da luta: cresce aqui as mesmas faixas, na mesma ordem, que o host já cresceu (2026-12-26). Sem isto as
        /// posições do host caíam em outro lugar do mapa. Devolve falso se os dois mapas cresceram diferente.
        /// </summary>
        public static bool Replay(GridManager grid, List<int> host)
        {
            if (grid == null || host == null) return true;
            for (int i = 0; i < grid.Growths.Count; i++) if (i >= host.Count || host[i] != grid.Growths[i]) return false;
            for (int i = grid.Growths.Count; i + 3 < host.Count; i += 4) Grow(grid, new Sides { Left = host[i], Right = host[i + 1], Down = host[i + 2], Up = host[i + 3] }, null);
            return true;
        }

        private static bool Grow(GridManager grid, Sides s, TileEffectManager tileFx)
        {
            grid.Growths.Add(s.Left); grid.Growths.Add(s.Right); grid.Growths.Add(s.Down); grid.Growths.Add(s.Up);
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

            map.props = grid.ExportProps(s.Left, s.Down);   // props do mapa antigo vão junto com o deslocamento
            if (grid.Generated)
            {
                // Floresta gerada (2026-12-19): a faixa nova sai do gerador pela coordenada global — relevo, rampas,
                // chão e árvores continuam o mapa em vez de copiar a borda. Igual em todos os clientes (mesma semente).
                map.generated = true; map.genSeed = grid.GenSeed; map.genPlan = grid.GenPlan;
                foreach (var z in grid.Spawns) map.spawns.Add(new SpawnArea { team = z.team, x = z.x + s.Left, y = z.y + s.Down, w = z.w, h = z.h });
                var origin = grid.GenOrigin - new Vector2Int(s.Left, s.Down);
                map.genOriginX = origin.x; map.genOriginY = origin.y;
                map.rampCells = new bool[nw * nh];
                map.wallCells = new bool[nw * nh];
                for (int ox = 0; ox < ow; ox++)
                    for (int oy = 0; oy < oh; oy++)
                    {
                        map.rampCells[map.Flat(ox + s.Left, oy + s.Down)] = grid.IsRamp(ox, oy);
                        map.wallCells[map.Flat(ox + s.Left, oy + s.Down)] = grid.IsRidgeCell(ox, oy);   // identidade da crista segue o mapa velho
                    }
                var strips = new List<RectInt>();
                if (s.Left > 0)  strips.Add(new RectInt(0, 0, s.Left, nh));
                if (s.Right > 0) strips.Add(new RectInt(s.Left + ow, 0, s.Right, nh));
                if (s.Down > 0)  strips.Add(new RectInt(s.Left, 0, ow, s.Down));
                if (s.Up > 0)    strips.Add(new RectInt(s.Left, s.Down + oh, ow, s.Up));
                if (grid.GenPlan != 0) foreach (var r in strips) BattlePlan.FillStrip(map, (PlanKind)grid.GenPlan, grid.GenSeed, origin, r);
                else foreach (var r in strips) ForestGenerator.FillRect(map, grid.GenSeed, origin, r.xMin, r.yMin, r.xMax, r.yMax);
                grid.LowerDeadRidgesInto(map, origin, new RectInt(s.Left, s.Down, ow, oh));   // bloco caído que cruza a costura continua caído
                if (grid.GenPlan != 0) foreach (var r in strips) BattlePlan.PlantStrip(map, grid.GenSeed, origin, r);
                else foreach (var r in strips) ForestGenerator.PlaceProps(map, grid.GenSeed, origin, r.xMin, r.yMin, r.xMax, r.yMax);
            }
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

            // A expansão é reindexação: o mundo visível não pode andar (senão tudo "teleporta" de uma vez).
            grid.CompensateExpansion(off, nw, nh);
            grid.RebuildFromMap(map);
            grid.AnimateExpansion(off, ow, oh);   // a faixa nova sobe do chão (visual); vale também para expansão só à direita/cima
            if (off != Vector2Int.zero && tileFx != null) tileFx.RemapCells(c => c + off);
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
