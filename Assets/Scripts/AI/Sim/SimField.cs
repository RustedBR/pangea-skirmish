// AI/Sim/SimField.cs
// Campo de magias e terreno do simulador (2026-12-06). Zonas viram retângulos (todas as zonas do jogo são quadrados
// centro ± r ou blocos 3×3 da Muralha: SpellResolver.cs:520/575). O terreno é lido do GridManager UMA vez, sob demanda,
// e guardado em caches compartilhados entre clones (somente leitura depois de preenchidos).

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Zona de magia (espelho de SpellZone, SpellResolver.cs:7) como retângulo inclusivo.</summary>
    public struct SimZone
    {
        public SpellEffect Kind;
        public int X0, Y0, X1, Y1;
        public int TicksLeft, TickDamage, Hp;
        public int CasterIdx;             // −1 = ninguém (zona capturada sem conjurador conhecido)

        public bool ContainsCell(int x, int y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;

        /// <summary>SpellZone.Touches (SpellResolver.cs:23): algum sub-tile do corpo pisa na zona.</summary>
        public bool Touches(Vector2Int a, int fp) => a.x <= X1 && a.x + fp - 1 >= X0 && a.y <= Y1 && a.y + fp - 1 >= Y0;
    }

    /// <summary>Zonas vivas. Copiar com CopyFrom (sem alocar depois do primeiro uso).</summary>
    public sealed class SimField
    {
        public SimZone[] Zones = new SimZone[16];
        public int Count;

        public void CopyFrom(SimField o)
        {
            if (Zones.Length < o.Count) Zones = new SimZone[o.Zones.Length];
            System.Array.Copy(o.Zones, Zones, o.Count);
            Count = o.Count;
        }

        public void Add(in SimZone z)
        {
            if (Count == Zones.Length) System.Array.Resize(ref Zones, Count * 2);
            Zones[Count++] = z;
        }

        public void RemoveAt(int i)
        {
            for (int k = i; k < Count - 1; k++) Zones[k] = Zones[k + 1];
            Count--;
        }

        /// <summary>SpellField.InZone (SpellResolver.cs:42).</summary>
        public bool InZone(Vector2Int a, int fp, SpellEffect kind)
        {
            for (int i = 0; i < Count; i++) if (Zones[i].Kind == kind && Zones[i].Touches(a, fp)) return true;
            return false;
        }

        /// <summary>SpellField.BarrierAt (SpellResolver.cs:48): índice da Muralha na célula, ou −1.</summary>
        public int BarrierAt(int x, int y)
        {
            for (int i = 0; i < Count; i++) if (Zones[i].Kind == SpellEffect.Barrier && Zones[i].ContainsCell(x, y)) return i;
            return -1;
        }

        public bool AnyBarrier()
        {
            for (int i = 0; i < Count; i++) if (Zones[i].Kind == SpellEffect.Barrier) return true;
            return false;
        }

        /// <summary>Corpo em cima de alguma Muralha?</summary>
        public bool BarrierOverlaps(Vector2Int a, int fp)
        {
            for (int i = 0; i < Count; i++) if (Zones[i].Kind == SpellEffect.Barrier && Zones[i].Touches(a, fp)) return true;
            return false;
        }

        /// <summary>Célula i da reta a→b (SpellField.LineCells, SpellResolver.cs:74; Lerp + RoundToInt).</summary>
        public static Vector2Int LineCell(Vector2Int a, Vector2Int b, int i, int n)
        {
            float t = n == 0 ? 0f : (float)i / n;
            return new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t)), Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, t)));
        }

        /// <summary>SpellField.BarrierOnLine (SpellResolver.cs:55): 1ª Muralha cruzada (sem as pontas), ou −1.</summary>
        public int BarrierOnLine(Vector2Int from, Vector2Int to)
        {
            if (!AnyBarrier()) return -1;
            int n = Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y));
            for (int i = 1; i <= n - 1; i++)
            {
                var c = LineCell(from, to, i, n);
                int b = BarrierAt(c.x, c.y);
                if (b >= 0) return b;
            }
            return -1;
        }

        /// <summary>SpellField.SandstormOnLine (SpellResolver.cs:66): com as pontas.</summary>
        public bool SandstormOnLine(Vector2Int from, Vector2Int to)
        {
            bool any = false;
            for (int i = 0; i < Count; i++) if (Zones[i].Kind == SpellEffect.ZoneSandstorm) { any = true; break; }
            if (!any) return false;
            int n = Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y));
            for (int i = 0; i <= n; i++)
            {
                var c = LineCell(from, to, i, n);
                for (int k = 0; k < Count; k++)
                    if (Zones[k].Kind == SpellEffect.ZoneSandstorm && Zones[k].ContainsCell(c.x, c.y)) return true;
            }
            return false;
        }

        /// <summary>SpellResolver.DamageWallsInCells (SpellResolver.cs:235), por retângulo de células.</summary>
        public void DamageWallsInRect(int x0, int y0, int x1, int y1, int dmg)
        {
            for (int i = Count - 1; i >= 0; i--)
            {
                ref var z = ref Zones[i];
                if (z.Kind != SpellEffect.Barrier) continue;
                if (z.X1 < x0 || z.X0 > x1 || z.Y1 < y0 || z.Y0 > y1) continue;
                z.Hp -= dmg;
                if (z.Hp <= 0) RemoveAt(i);
            }
        }

        public void DamageWall(int i, int dmg)
        {
            if (i < 0 || i >= Count) return;
            Zones[i].Hp -= dmg;
            if (Zones[i].Hp <= 0) RemoveAt(i);
        }
    }

    /// <summary>
    /// Terreno e alcance (GridManager.IsAnchorInBounds/CanStepBetween/GetHeight/GetReachableAnchors, GridManager.cs:1111-1366)
    /// com caches. Grid null = tabuleiro plano infinito (testes). Compartilhado por todos os clones de uma captura.
    /// </summary>
    public sealed class SimTerrain
    {
        private readonly GridManager _grid;
        public readonly int W, H;
        private readonly Dictionary<int, sbyte[]> _inBounds = new Dictionary<int, sbyte[]>();   // por fp: 0 = ?, 1 = sim, −1 = não
        private sbyte[] _step;            // 8 bits por célula (+1 = calculado): passo para cada vizinho
        private short[] _heights;
        private readonly Dictionary<long, Vector2Int[]> _reach = new Dictionary<long, Vector2Int[]>();
        private int[] _dist = new int[0];
        private Vector2Int[] _bfsQ = new Vector2Int[0];
        private readonly List<Vector2Int> _tmp = new List<Vector2Int>(256);
        public int ReachCacheHits, ReachCacheMisses;

        public SimTerrain(GridManager grid)
        {
            _grid = grid;
            if (grid != null) { W = grid.width; H = grid.height; }
        }

        public bool Flat => _grid == null;

        public bool InBounds(Vector2Int a, int fp)
        {
            if (_grid == null) return true;
            if (a.x < 0 || a.y < 0 || a.x + fp > W || a.y + fp > H) return false;
            if (!_inBounds.TryGetValue(fp, out var arr)) { arr = new sbyte[W * H]; _inBounds[fp] = arr; }
            int k = a.y * W + a.x;
            if (arr[k] == 0) arr[k] = (sbyte)(_grid.IsAnchorInBounds(a, fp) ? 1 : -1);
            return arr[k] > 0;
        }

        public int Height(int x, int y)
        {
            if (_grid == null) return 0;
            if (x < 0 || y < 0 || x >= W || y >= H) return 0;
            if (_heights == null)
            {
                _heights = new short[W * H];
                for (int yy = 0; yy < H; yy++) for (int xx = 0; xx < W; xx++) _heights[yy * W + xx] = (short)_grid.GetHeight(xx, yy);
            }
            return _heights[y * W + x];
        }

        private static int DirBit(int dx, int dy) { int d = (dx + 1) * 3 + (dy + 1); return d > 4 ? d - 1 : d; }

        /// <summary>GridManager.CanStepBetween para vizinhos (cacheado por célula de origem).</summary>
        public bool CanStep(Vector2Int from, Vector2Int to)
        {
            if (_grid == null) return true;
            int dx = to.x - from.x, dy = to.y - from.y;
            if (dx < -1 || dx > 1 || dy < -1 || dy > 1 || (dx == 0 && dy == 0) || from.x < 0 || from.y < 0 || from.x >= W || from.y >= H)
                return _grid.CanStepBetween(from, to);
            if (_step == null) _step = new sbyte[W * H * 2];
            int k = (from.y * W + from.x) * 2, bit = DirBit(dx, dy);
            if (_step[k + 1] == 0)
            {
                int mask = 0;
                for (int ox = -1; ox <= 1; ox++)
                for (int oy = -1; oy <= 1; oy++)
                {
                    if (ox == 0 && oy == 0) continue;
                    if (_grid.CanStepBetween(from, new Vector2Int(from.x + ox, from.y + oy))) mask |= 1 << DirBit(ox, oy);
                }
                _step[k] = (sbyte)mask; _step[k + 1] = 1;
            }
            return ((_step[k] & 0xFF) & (1 << bit)) != 0;
        }

        /// <summary>
        /// GridManager.GetReachableAnchors (GridManager.cs:1234) SEM as unidades (o jogo liga unitsOverlapInAction:
        /// unidades não bloqueiam). Mesma ordem do resultado (dx externo, dy interno). Cacheado por (âncora, orçamento, fp).
        /// </summary>
        public Vector2Int[] Reachable(Vector2Int from, int budget, int fp)
        {
            budget = Mathf.Clamp(budget, 0, 60);
            long key = ((long)(from.x & 0xFFFF) << 40) | ((long)(from.y & 0xFFFF) << 24) | ((long)(budget & 0xFF) << 16) | (long)(fp & 0xFFFF);
            if (_reach.TryGetValue(key, out var hit)) { ReachCacheHits++; return hit; }
            ReachCacheMisses++;
            int side = budget * 2 + 1, n = side * side;
            if (_dist.Length < n) { _dist = new int[n]; _bfsQ = new Vector2Int[n]; }
            for (int i = 0; i < n; i++) _dist[i] = -1;
            _dist[budget * side + budget] = 0;
            int qh = 0, qt = 0;
            _bfsQ[qt++] = from;
            while (qh < qt)
            {
                var cur = _bfsQ[qh++];
                int dcur = _dist[(cur.x - from.x + budget) * side + (cur.y - from.y + budget)];
                if (dcur >= budget) continue;
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var nxt = new Vector2Int(cur.x + dx, cur.y + dy);
                    int ix = nxt.x - from.x + budget, iy = nxt.y - from.y + budget;
                    if (ix < 0 || iy < 0 || ix >= side || iy >= side) continue;
                    int k = ix * side + iy;
                    if (_dist[k] >= 0) continue;
                    if (!InBounds(nxt, fp)) continue;
                    if (!CanStep(cur, nxt)) continue;
                    _dist[k] = dcur + 1;
                    _bfsQ[qt++] = nxt;
                }
            }
            _tmp.Clear();
            for (int dx = -budget; dx <= budget; dx++)
            for (int dy = -budget; dy <= budget; dy++)
            {
                if (_dist[(dx + budget) * side + (dy + budget)] < 0) continue;
                var a = new Vector2Int(from.x + dx, from.y + dy);
                if (!InBounds(a, fp)) continue;
                _tmp.Add(a);
            }
            var res = _tmp.ToArray();
            if (_reach.Count > 20000) _reach.Clear();   // teto de memória (busca longa)
            _reach[key] = res;
            return res;
        }
    }
}
