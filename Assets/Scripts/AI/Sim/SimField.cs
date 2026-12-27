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
        /// <summary>Muralha: a parede, quantos fins de round faltam, espinhos, vida cheia e a marca do choque térmico (SpellResolver.WallBlockData).</summary>
        public int WallId, RoundsLeft, Spikes, HpMax, Heat;
        /// <summary>Muralha: quem é inimigo de quem a ergueu (um bit por índice de unidade).</summary>
        public ulong Foes;
        /// <summary>Muralha que já está no terreno capturado: quem barra corpo e tiro é o SimTerrain. A erguida dentro do round simulado só existe aqui.</summary>
        public bool InTerrain;

        public bool ContainsCell(int x, int y) => x >= X0 && x <= X1 && y >= Y0 && y <= Y1;

        /// <summary>SpellZone.Touches (SpellResolver.cs:23): algum sub-tile do corpo pisa na zona.</summary>
        public bool Touches(Vector2Int a, int fp) => a.x <= X1 && a.x + fp - 1 >= X0 && a.y <= Y1 && a.y + fp - 1 >= Y0;
    }

    public struct SimBlock { public BlockId Id; public int Hp, Lost; }

    /// <summary>Zonas vivas. Copiar com CopyFrom (sem alocar depois do primeiro uso).</summary>
    public sealed class SimField
    {
        public SimZone[] Zones = new SimZone[16];
        public int Count;
        /// <summary>
        /// Crista e objeto feridos por golpe em célula neste round simulado: a vida que tinham e o que perderam. O terreno em si não muda dentro do round (quem está
        /// em cima continua em cima); isto serve para a nota da IA e para ninguém bater no que já caiu.
        /// </summary>
        public SimBlock[] Blocks = new SimBlock[4];
        public int BlockCount;
        /// <summary>Vida tirada de cristas e objetos, sem o que passou da vida deles.</summary>
        public int TopCut() { int n = 0; for (int i = 0; i < BlockCount; i++) n += Mathf.Min(Blocks[i].Hp, Blocks[i].Lost); return n; }
        public int Lost(BlockId id) { for (int i = 0; i < BlockCount; i++) if (Blocks[i].Id.Equals(id)) return Blocks[i].Lost; return 0; }
        /// <summary>GridManager.HitCells num bloco do terreno. false = ele já tinha caído.</summary>
        public bool HitBlock(BlockId id, int hp, int dmg)
        {
            int i = 0; while (i < BlockCount && !Blocks[i].Id.Equals(id)) i++;
            if (i == BlockCount) { if (i == Blocks.Length) System.Array.Resize(ref Blocks, i * 2); Blocks[BlockCount++] = new SimBlock { Id = id, Hp = hp }; }
            if (Blocks[i].Lost >= Blocks[i].Hp) return false; Blocks[i].Lost += dmg; return true;
        }

        public void CopyFrom(SimField o)
        {
            if (Zones.Length < o.Count) Zones = new SimZone[o.Zones.Length];
            System.Array.Copy(o.Zones, Zones, o.Count);
            Count = o.Count;
            if (Blocks.Length < o.BlockCount) Blocks = new SimBlock[o.Blocks.Length];
            System.Array.Copy(o.Blocks, Blocks, o.BlockCount); BlockCount = o.BlockCount;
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

        /// <summary>Vida somada das Muralhas de pé.</summary>
        public int BarrierHp() { int h = 0; for (int i = 0; i < Count; i++) if (Zones[i].Kind == SpellEffect.Barrier) h += Zones[i].Hp; return h; }

        public bool AnyBarrier()
        {
            for (int i = 0; i < Count; i++) if (Zones[i].Kind == SpellEffect.Barrier) return true;
            return false;
        }

        /// <summary>
        /// Impressão (FNV-1a 64) da geometria das Muralhas vivas: 0 = nenhuma. Entra na chave do cache de rotas do
        /// terreno; assim um desvio de Muralha não se confunde com outro estado de campo nem com o terreno puro.
        /// </summary>
        public ulong BarrierHash()
        {
            bool any = false;
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < Count; i++)
            {
                var z = Zones[i];
                if (z.Kind != SpellEffect.Barrier) continue;
                any = true;
                h = (h ^ (ulong)(uint)z.X0) * 1099511628211UL;
                h = (h ^ (ulong)(uint)z.Y0) * 1099511628211UL;
                h = (h ^ (ulong)(uint)z.X1) * 1099511628211UL;
                h = (h ^ (ulong)(uint)z.Y1) * 1099511628211UL;
            }
            if (!any) return 0UL;
            return h == 0UL ? 1UL : h;
        }

        /// <summary>Corpo em cima de alguma Muralha?</summary>
        public bool BarrierOverlaps(Vector2Int a, int fp)
        {
            for (int i = 0; i < Count; i++) if (Zones[i].Kind == SpellEffect.Barrier && Zones[i].Touches(a, fp)) return true;
            return false;
        }

        /// <summary>Casas do corpo sobre Muralha erguida neste round simulado (as do terreno capturado já estão no SimTerrain).</summary>
        public int FreshUnder(Vector2Int a, int fp)
        {
            int k = 0;
            for (int i = 0; i < Count; i++)
            {
                ref var z = ref Zones[i]; if (z.Kind != SpellEffect.Barrier || z.InTerrain || !z.Touches(a, fp)) continue;
                k += (Mathf.Min(a.x + fp - 1, z.X1) - Mathf.Max(a.x, z.X0) + 1) * (Mathf.Min(a.y + fp - 1, z.Y1) - Mathf.Max(a.y, z.Y0) + 1);
            }
            return k;
        }

        /// <summary>GridManager.WallBars: de fora ninguém entra; quem está em cima anda e sai.</summary>
        public bool WallBars(Vector2Int from, Vector2Int to, int fp) => BarrierOverlaps(to, fp) && !BarrierOverlaps(from, fp);

        /// <summary>Célula i da reta a→b (SpellField.LineCells, SpellResolver.cs:74; Lerp + RoundToInt).</summary>
        public static Vector2Int LineCell(Vector2Int a, Vector2Int b, int i, int n)
        {
            float t = n == 0 ? 0f : (float)i / n;
            return new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t)), Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, t)));
        }

        /// <summary>1ª Muralha erguida no round simulado que a linha cruza (sem as pontas), ou −1. As que já estão no terreno param o tiro em SimTerrain.ShotStop.</summary>
        public int BarrierOnLine(Vector2Int fromA, int fromFp, Vector2Int toA, int toFp)
        {
            if (!AnyBarrier() || BarrierOverlaps(fromA, fromFp) || BarrierOverlaps(toA, toFp)) return -1;   // com um dos dois em cima da parede, ela não atrapalha (ShotLine.Blocked)
            Vector2Int from = AttackShape.Center(fromA, fromFp), to = AttackShape.Center(toA, toFp);
            int n = Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y));
            for (int i = 1; i <= n - 1; i++)
            {
                var c = LineCell(from, to, i, n);
                int b = BarrierAt(c.x, c.y);
                if (b >= 0 && !Zones[b].InTerrain) return b;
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

        /// <summary>GridManager.HitCells na Muralha: cada bloco tocado pelo retângulo apanha uma vez.</summary>
        public void DamageWallsInRect(int x0, int y0, int x1, int y1, int dmg, SpellElement[] elements = null)
        {
            for (int i = Count - 1; i >= 0; i--)
            {
                ref var z = ref Zones[i];
                if (z.Kind != SpellEffect.Barrier) continue;
                if (z.X1 < x0 || z.X0 > x1 || z.Y1 < y0 || z.Y0 > y1) continue;
                DamageWall(i, dmg, elements);
            }
        }

        /// <summary>GridManager.HitWall: Ar em triplo, Terra conserta, Fogo e Água no mesmo round racham.</summary>
        public void DamageWall(int i, int dmg, SpellElement[] elements = null)
        {
            if (i < 0 || i >= Count) return;
            ref var z = ref Zones[i]; int hp = z.Hp - BlockElements.Stone(dmg, elements, ref z.Heat);
            z.Hp = z.HpMax > 0 ? Mathf.Min(z.HpMax, hp) : hp; if (z.Hp <= 0) RemoveAt(i);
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
        private readonly Dictionary<int, sbyte[]> _moveFit = new Dictionary<int, sbyte[]>();   // por fp: código de encaixe + 1 (0 = não calculado)
        private readonly Dictionary<int, bool> _hasSqueeze = new Dictionary<int, bool>();
        private readonly Dictionary<long, HashSet<Vector2Int>> _wide = new Dictionary<long, HashSet<Vector2Int>>();   // casas a que se chega sem se espremer
        private readonly Dictionary<long, short[]> _gapFields = new Dictionary<long, short[]>();
        private readonly Dictionary<long, Vector2Int[]> _reachMove = new Dictionary<long, Vector2Int[]>();
        private sbyte[] _step;            // 8 bits por célula (+1 = calculado): passo para cada vizinho
        private short[] _heights;
        private readonly Dictionary<long, Vector2Int[]> _reach = new Dictionary<long, Vector2Int[]>();
        private readonly Dictionary<RouteKey, Vector2Int[]> _routes = new Dictionary<RouteKey, Vector2Int[]>();   // caminhos de terreno (sem Muralha)
        private readonly Dictionary<long, short[]> _goalFields = new Dictionary<long, short[]>();   // campo de distância até um alvo, por (alvo, fp)
        private Vector2Int[] _fieldQ = new Vector2Int[0];
        private int[] _dist = new int[0];
        private Vector2Int[] _bfsQ = new Vector2Int[0];
        private readonly List<Vector2Int> _tmp = new List<Vector2Int>(256);
        public int ReachCacheHits, ReachCacheMisses, RouteCacheHits, RouteCacheMisses;

        private readonly struct RouteKey : System.IEquatable<RouteKey>
        {
            public readonly int Fx, Fy, Tx, Ty, Fp, Max;
            public readonly ulong Bk;
            public RouteKey(Vector2Int from, Vector2Int to, int fp, int max, ulong bk)
            { Fx = from.x; Fy = from.y; Tx = to.x; Ty = to.y; Fp = fp; Max = max; Bk = bk; }
            public bool Equals(RouteKey o) =>
                Fx == o.Fx && Fy == o.Fy && Tx == o.Tx && Ty == o.Ty && Fp == o.Fp && Max == o.Max && Bk == o.Bk;
            public override bool Equals(object o) => o is RouteKey k && Equals(k);
            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Fx; h = h * 397 + Fy; h = h * 397 + Tx; h = h * 397 + Ty; h = h * 397 + Fp; h = h * 397 + Max;
                    return h * 397 + Bk.GetHashCode();
                }
            }
        }

        public SimTerrain(GridManager grid)
        {
            _grid = grid;
            if (grid != null) { W = grid.width; H = grid.height; }
        }

        public bool Flat => _grid == null;

        /// <summary>GridManager.AvgHeight: altura média (arredondada) do corpo fp×fp.</summary>
        public int AvgHeight(Vector2Int a, int fp)
        {
            if (_grid == null) return 0;
            int sum = 0, n = 0;
            for (int x = 0; x < fp; x++)
                for (int y = 0; y < fp; y++)
                {
                    int cx = a.x + x, cy = a.y + y;
                    if (cx < 0 || cy < 0 || cx >= W || cy >= H) continue;
                    sum += Height(cx, cy); n++;
                }
            return n > 0 ? Mathf.RoundToInt((float)sum / n) : 0;
        }


        // ---- em cima das coisas e patamares (2026-12-27): as contas do GridManager e do HighGround; tabuleiro plano aceita tudo e é todo no mesmo nível
        /// <summary>HighGround.Levels até uma célula, com sinal.</summary>
        public int HighLevels(Vector2Int fromA, int fromFp, Vector2Int cell) => HighGround.Levels(_grid, fromA, fromFp, cell);
        /// <summary>HighGround.Levels de corpo a corpo.</summary>
        public int HighLevels(Vector2Int fromA, int fromFp, Vector2Int toA, int toFp) => HighGround.Levels(_grid, fromA, fromFp, toA, toFp);
        public int AimLevels(Vector2Int fromA, int fromFp, Vector2Int cell) => HighGround.AimLevels(_grid, fromA, fromFp, cell);
        public int TopLevels(Vector2Int fromA, int fromFp, Vector2Int cell) => HighGround.TopLevels(_grid, fromA, fromFp, cell);
        public Vector2Int ClampAim(Vector2Int from, int fp, int reach, bool ranged, Vector2Int center) => HighGround.ClampAim(_grid, from, fp, reach, ranged, center);
        public bool Stands(Vector2Int a, int fp) => InBounds(a, fp) || (_grid != null && _grid.PerchOf(a, fp) != null);
        public bool OnTop(Vector2Int a, int fp) => _grid != null && _grid.OnTop(a, fp);
        public bool LeavesTop(Vector2Int a, int fp) => _grid != null && _grid.LeavesTop(a, fp);
        public bool LandFits(Vector2Int a, int fp) => _grid == null || _grid.LandFits(a, fp);
        public bool TopBars(Vector2Int from, Vector2Int to, int fp) => _grid != null && _grid.TopBars(from, to, fp);
        public int FeetLevel(Vector2Int a, int fp) => _grid == null ? 0 : _grid.FeetLevel(a, fp);
        public int PushFit(Vector2Int start, Vector2Int cur, int code, Vector2Int next, int fp) => _grid == null ? SqueezeRule.FitFull : _grid.PushFit(start, cur, code, next, fp);
        public PushStep PushStepAt(Vector2Int start, Vector2Int at, Vector2Int next, int fp) => _grid == null ? PushStep.Free : _grid.PushStepAt(start, at, next, fp);

        /// <summary>
        /// Caminho (âncoras: sem a origem, com o destino) de <paramref name="from"/> a <paramref name="to"/> pela
        /// mesma BFS de <see cref="Reachable"/> — corpo, parede, prop, altura e rampas. Com Muralha viva, recalcula
        /// desviando das células dela; a chave do cache inclui a geometria das Muralhas (ver <see cref="SimField.BarrierHash"/>).
        /// null = não chega dentro de <paramref name="maxSteps"/> (0 = sem limite).
        /// </summary>
        public Vector2Int[] Route(Vector2Int from, Vector2Int to, int fp, int maxSteps, SimField field)
        {
            if (from == to) return System.Array.Empty<Vector2Int>();
            int limit = Mathf.Max(0, maxSteps);
            ulong bkey = field != null ? field.BarrierHash() : 0UL;
            var key = new RouteKey(from, to, fp, limit, bkey);
            if (_routes.TryGetValue(key, out var hit)) { RouteCacheHits++; return hit; }
            RouteCacheMisses++;
            List<Vector2Int> path;
            // Espremer (2026-12-20): a rota da andada atravessa vãos (corpo N cabe como N−1); o destino é sempre um encaixe inteiro.
            // Muralha é bloqueio duro: a caixa N×N inteira não pode tocá-la.
            Rules(from, fp, out var fit, out var step);
            if (bkey != 0UL)
                path = ReachSearch.PathFit(from, to, a => { int f = fit(a); return f != 0 && !field.WallBars(from, a, fp) ? f : 0; }, step, limit);
            else
                path = ReachSearch.PathFit(from, to, fit, step, limit);
            var arr = path == null ? null : path.ToArray();
            if (_routes.Count > 20000) _routes.Clear();
            _routes[key] = arr;
            return arr;
        }

        /// <summary>GridManager.WalkRules: do chão, o caminho guardado de sempre; do alto de objeto ou crista (raro), sem guardar por lugar, porque a descida depende da partida.</summary>
        private void Rules(Vector2Int from, int fp, out System.Func<Vector2Int, int> fit, out System.Func<Vector2Int, int, Vector2Int, int, bool> step)
        {
            if (LeavesTop(from, fp)) { _grid.WalkRules(from, fp, out fit, out step); return; }
            fit = a => MoveFit(a, fp); step = (a, ca, b, cb) => StepFit(a, ca, b, cb, fp);
        }

        /// <summary>Passos que faltam por ROTA (BFS de andada: parede, prop, altura, rampa) para o corpo de <paramref name="fp"/> em
        /// <paramref name="a"/> ficar colado no corpo de <paramref name="goalFp"/> em <paramref name="goal"/>. 0 = já colado;
        /// <see cref="Unreachable"/> = não chega. Tabuleiro plano: o gap em linha reta menos 1. Sem Muralha (é temporária).</summary>
        public int GoalDist(Vector2Int a, Vector2Int goal, int goalFp, int fp)
        {
            if (_grid == null) return Mathf.Max(0, SimRules.Gap(a, fp, goal, goalFp) - 1);
            if (a.x < 0 || a.y < 0 || a.x >= W || a.y >= H) return Unreachable;
            var f = GoalField(goal, goalFp, fp);
            int v = f[a.y * W + a.x]; if (v >= 0) return v;
            // No alto de um objeto ou crista (2026-12-27) o campo não chega: ele é feito do chão. Falta descer e andar o resto.
            int best = Unreachable;
            if (LeavesTop(a, fp)) foreach (var c in ReachableMove(a, fp + 2, fp)) { int w = f[c.y * W + c.x]; if (w >= 0) best = Mathf.Min(best, w + ReachSearch.Chebyshev(a, c)); }
            return best;
        }

        private readonly Dictionary<long, bool> _perched = new Dictionary<long, bool>();
        /// <summary>
        /// Este corpo está no alto de uma crista ou objeto e uma arma de alcance <paramref name="range"/> não o pega de nenhum lugar do chão? (2026-12-27: no meio de uma
        /// crista larga o vão é 2 e a garra, 3 patamares abaixo, fica com alcance 1.) Quem está embaixo bate no que o sustenta. A Muralha fica fora: até quem está
        /// nela <see cref="GoalDist"/> já diz que não há caminho.
        /// </summary>
        public bool Perched(Vector2Int goal, int goalFp, int fp, int range, bool ranged)
        {
            if (!LeavesTop(goal, goalFp)) return false;
            long key = ((long)(goal.x & 0xFFFF) << 40) | ((long)(goal.y & 0xFFFF) << 24) | ((long)(goalFp & 0xFF) << 16) | ((long)(fp & 0xFF) << 8) | (long)(range & 0x7F) << 1 | (ranged ? 1L : 0L);
            if (_perched.TryGetValue(key, out bool hit)) return hit;
            int far = range + (ranged ? HighGround.MaxSteps : 0); hit = true;
            for (int x = goal.x - fp - far; x < goal.x + goalFp + far && hit; x++) for (int y = goal.y - fp - far; y < goal.y + goalFp + far && hit; y++)
            {
                var a = new Vector2Int(x, y); if (!InBounds(a, fp) || OnTop(a, fp)) continue; int g = SimRules.Gap(a, fp, goal, goalFp);
                if (g <= HighGround.Range(range, ranged, HighLevels(a, fp, goal, goalFp)) && GoalDist(a, goal, goalFp, fp) < Unreachable && (g <= 1 || !ShotBlocked(a, fp, goal, goalFp))) hit = false;
            }
            if (_perched.Count > 4096) _perched.Clear(); _perched[key] = hit; return hit;
        }

        /// <summary>GridManager.HitCells em crista e objeto, no estado simulado. A Muralha é das zonas. true = feriu alguma coisa.</summary>
        public bool HitBlocks(Vector2Int[] offs, Vector2Int aim, int perCell, SimField field)
        {
            if (_grid == null) return false; bool any = false;
            for (int k = 0; k < offs.Length; k++) if (BlockAt(aim + offs[k], out var id)) { _grid.BlockInfo(aim + offs[k], out _, out int hp, out _); any |= field.HitBlock(id, hp, perCell); }
            return any;
        }
        /// <summary>Crista ou objeto que cai com golpe nesta célula (sem contar Muralha).</summary>
        public bool BlockAt(Vector2Int c, out BlockId id) { id = default; return _grid != null && _grid.TryBlockAt(c, out id) && id.Kind != BlockKind.Wall; }

        private readonly Dictionary<ulong, Vector2Int?> _breaks = new Dictionary<ulong, Vector2Int?>();
        /// <summary>
        /// GridManager.BreakAim para uma fera simulada em <paramref name="at"/>, contra quem está no alto de crista ou objeto. <paramref name="done"/>: golpes em célula já
        /// planejados dali; <paramref name="field"/>: o que o round simulado já feriu. Guardado por pergunta.
        /// </summary>
        public bool BreakAim(int who, Vector2Int at, SimUnit u, float damagePerTile, int range, Vector2Int foe, int foeFp, List<Vector2Int> done, SimField field, out Vector2Int aim)
        {
            aim = default; if (_grid == null || u.Info.Shape == null || !LeavesTop(foe, foeFp)) return false;
            int per = Mathf.Max(1, Mathf.RoundToInt(damagePerTile)); ulong h = 14695981039346656037UL; void Mix(int v) { h = (h ^ (ulong)(uint)v) * 1099511628211UL; }
            Mix(who); Mix(at.x); Mix(at.y); Mix(foe.x); Mix(foe.y); Mix(foeFp); Mix(per); Mix(range); if (done != null) foreach (var d in done) { Mix(d.x); Mix(d.y); }
            if (field != null) for (int i = 0; i < field.BlockCount; i++) { var b = field.Blocks[i]; Mix((int)b.Id.Kind); Mix(b.Id.Gx); Mix(b.Id.Gy); Mix(b.Lost); }
            if (_breaks.TryGetValue(h, out var known)) { aim = known ?? default; return known.HasValue; }
            var mid = SimRules.Center(at, u.Fp); bool ranged = !u.Info.Melee; var lost = new Dictionary<BlockId, int>();
            List<Vector2Int> Shape(Vector2Int q) { var l = new List<Vector2Int>(); foreach (var o in u.Info.Shape.For(mid, q, false)) l.Add(q + o); return l; }
            if (done != null) foreach (var d in done) _grid.CountBlocks(Shape(d), per, lost);
            bool ok = _grid.BreakAim(at, u.Fp, foe, foeFp, range + (ranged ? HighGround.MaxSteps : 0), q => HighGround.Range(range, ranged, AimLevels(at, u.Fp, q)), Shape, id => (lost.TryGetValue(id, out int n) ? n : 0) + (field != null ? field.Lost(id) : 0), out aim);
            if (_breaks.Count > 20000) _breaks.Clear(); _breaks[h] = ok ? aim : (Vector2Int?)null; return ok;
        }

        public const int Unreachable = 999;
        /// <summary>Até que vão do pé de uma crista ainda vale "chegar" em quem está no alto dela.</summary>
        private const int RidgeGap = 7;

        private short[] GoalField(Vector2Int goal, int goalFp, int fp)
        {
            long key = ((long)(goal.x & 0xFFFF) << 40) | ((long)(goal.y & 0xFFFF) << 24) | ((long)(goalFp & 0xFF) << 16) | (long)(fp & 0xFFFF);
            if (_goalFields.TryGetValue(key, out var hit)) return hit;
            int n = W * H;
            var d = new short[n];
            for (int i = 0; i < n; i++) d[i] = -1;
            if (_fieldQ.Length < n) _fieldQ = new Vector2Int[n];
            int qh = 0, qt = 0;
            // Fontes: âncoras em que o corpo cabe e fica colado no alvo (gap ≤ 1). Unidades não bloqueiam a andada no jogo.
            // Alvo em cima de um objeto (2026-12-27): colado no objeto. Em cima de uma crista: também o chão mais perto dela, senão ninguém "chega".
            var under = _grid.PerchOf(goal, goalFp); bool ridge = under == null && LeavesTop(goal, goalFp);
            Vector2Int lo = under != null ? under.Anchor : goal, hi = under != null ? lo + under.Size : goal + new Vector2Int(goalFp, goalFp);
            int GapTo(int x, int y) => Mathf.Max(Mathf.Max(0, Mathf.Max(x - hi.x + 1, lo.x - x - fp + 1)), Mathf.Max(y - hi.y + 1, lo.y - y - fp + 1));
            int foot = 0;   // vão do chão mais perto da crista
            if (ridge)
                for (int g = 1; g <= RidgeGap && foot == 0; g++)
                    for (int x = lo.x - fp - g + 1; x < hi.x + g && foot == 0; x++) for (int y = lo.y - fp - g + 1; y < hi.y + g && foot == 0; y++)
                        if (x >= 0 && y >= 0 && x < W && y < H && GapTo(x, y) == g && InBounds(new Vector2Int(x, y), fp) && !OnTop(new Vector2Int(x, y), fp)) foot = g;
            int near = Mathf.Max(1, foot);
            for (int x = lo.x - fp - near; x <= hi.x + near - 1; x++)
            for (int y = lo.y - fp - near; y <= hi.y + near - 1; y++)
            {
                var a = new Vector2Int(x, y);
                if (x < 0 || y < 0 || x >= W || y >= H || !InBounds(a, fp)) continue;
                int g = GapTo(x, y); if (g > 1 && (g != foot || OnTop(a, fp))) continue;
                d[y * W + x] = 0; _fieldQ[qt++] = a;
            }
            while (qh < qt)
            {
                var cur = _fieldQ[qh++];
                int dc = d[cur.y * W + cur.x];
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cur.x + dx, ny = cur.y + dy;
                    if (nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                    int k = ny * W + nx;
                    if (d[k] >= 0) continue;
                    var nxt = new Vector2Int(nx, ny);
                    int fn = MoveFit(nxt, fp);
                    if (fn == 0 || !StepFit(nxt, fn, cur, MoveFit(cur, fp), fp)) continue;   // quem anda vai de nxt para cur
                    d[k] = (short)(dc + 1);
                    _fieldQ[qt++] = nxt;
                }
            }
            if (_goalFields.Count > 96) _goalFields.Clear();   // teto de memória
            _goalFields[key] = d;
            return d;
        }

        /// <summary>ShotLine.Blocked (PropCatalog.cs): prop alto entre os dois corpos segura o tiro. Props podem cair entre rounds (2026-12-20): o SimTerrain é recapturado a cada round, e dentro do round simulado o terreno não muda (a IA não mira em bloco).</summary>
        public bool ShotBlocked(Vector2Int fromA, int fromFp, Vector2Int toA, int toFp) =>
            _grid != null && ShotLine.Blocked(_grid, fromA, fromFp, toA, toFp).HasValue;

        /// <summary>GridManager.MoveFit (0 não cabe, 1 inteiro, 2+ espremido), cacheado. Espremer desligado ou corpo 1×1: só 0 ou 1.</summary>
        public int MoveFit(Vector2Int a, int fp)
        {
            if (_grid == null) return 1;
            if (a.x < 0 || a.y < 0 || a.x + fp > W || a.y + fp > H) return 0;
            if ((fp < 2 || !_grid.SqueezeOn) && !_grid.AnyWall) return InBounds(a, fp) ? 1 : 0;
            if (!_moveFit.TryGetValue(fp, out var arr)) { arr = new sbyte[W * H]; _moveFit[fp] = arr; }
            int k = a.y * W + a.x;
            if (arr[k] == 0) arr[k] = (sbyte)(_grid.MoveFit(a, fp) + 1);
            return arr[k] - 1;
        }

        private readonly Dictionary<int, sbyte[]> _onWall = new Dictionary<int, sbyte[]>();   // por fp: 0 = ?, 1 = toca Muralha, −1 = não
        /// <summary>O corpo neste lugar toca uma Muralha do terreno? Guardado por lugar.</summary>
        public bool OnWall(Vector2Int a, int fp)
        {
            if (_grid == null || !_grid.AnyWall || a.x < 0 || a.y < 0 || a.x >= W || a.y >= H) return false;
            if (!_onWall.TryGetValue(fp, out var arr)) { arr = new sbyte[W * H]; _onWall[fp] = arr; }
            int k = a.y * W + a.x; if (arr[k] == 0) arr[k] = (sbyte)(_grid.WallUnder(a, fp) > 0 ? 1 : -1);
            return arr[k] > 0;
        }

        /// <summary>GridManager.WallBars com o terreno guardado.</summary>
        public bool WallBars(Vector2Int from, Vector2Int to, int fp) => _grid != null && _grid.AnyWall && (OnWall(from, fp) ? _grid.WallBars(from, to, fp) : OnWall(to, fp));

        /// <summary>GridManager.CanRaiseWall / CanShiftWall: tabuleiro plano aceita tudo.</summary>
        public bool CanRaiseWall(Vector2Int p) => _grid == null || _grid.CanRaiseWall(p);
        public bool CanShiftWall(Vector2Int p, Vector2Int next, int wallId) => _grid == null || _grid.CanShiftWall(p, next, wallId);

        /// <summary>A célula que para o tiro entre os dois corpos (ShotLine.Blocked), ou null.</summary>
        public Vector2Int? ShotStop(Vector2Int fromA, int fromFp, Vector2Int toA, int toFp, bool tile = false) => _grid == null ? null : ShotLine.Blocked(_grid, fromA, fromFp, toA, toFp, tile);

        /// <summary>GridManager.StepFit: passo entre dois corpos com códigos de encaixe (referências a até 2 células: passa pela do meio).</summary>
        public bool StepFit(Vector2Int from, int fromCode, Vector2Int to, int toCode, int fp)
        {
            if (_grid == null) return true;
            if (OnWall(from, fp) || OnWall(to, fp)) return _grid.StepFit(from, fromCode, to, toCode, fp);   // só quem toca Muralha paga a conta cheia
            var rf = SqueezeRule.RefCell(from, fromCode); var rt = SqueezeRule.RefCell(to, toCode);
            if (ReachSearch.Chebyshev(rf, rt) <= 1) return rf == rt || CanStep(rf, rt);
            var mid = new Vector2Int(rf.x + System.Math.Sign(rt.x - rf.x), rf.y + System.Math.Sign(rt.y - rf.y));
            return CanStep(rf, mid) && CanStep(mid, rt);
        }

        /// <summary>Existe algum vão (encaixe espremido) para um corpo de <paramref name="fp"/>? Cacheado; falso com o espremer desligado.</summary>
        public bool HasSqueeze(int fp)
        {
            if (_grid == null || fp < 2 || !_grid.SqueezeOn) return false;
            if (_hasSqueeze.TryGetValue(fp, out var v)) return v;
            v = false;
            for (int y = 0; y < H && !v; y++)
                for (int x = 0; x < W && !v; x++)
                    if (SqueezeRule.IsSqueezed(MoveFit(new Vector2Int(x, y), fp))) v = true;
            _hasSqueeze[fp] = v;
            return v;
        }

        /// <summary>Vãos (corridas de âncoras espremidas) da andada de from a to: custo em ticks. 0 sem vão ou corpo 1×1; −1 sem rota.</summary>
        /// <remarks><paramref name="step"/>: igual a GridManager.MoveGaps — caminho inteiro que cabe na andada não paga vão.</remarks>
        public int MoveGaps(Vector2Int from, Vector2Int to, int fp, int step = 0)
        {
            if (from == to || !HasSqueeze(fp)) return 0;
            if (to.x < 0 || to.y < 0 || to.x >= W || to.y >= H) return -1;
            if (step > 0 && ReachSearch.Chebyshev(from, to) <= step)
            {
                step = WalkRoute.Limit(step, fp);
                long key = ((long)(from.x & 0xFFFF) << 40) | ((long)(from.y & 0xFFFF) << 24) | ((long)(step & 0xFF) << 16) | (long)(fp & 0xFFFF);
                if (!_wide.TryGetValue(key, out var set)) { if (_wide.Count > 256) _wide.Clear(); _wide[key] = set = new HashSet<Vector2Int>(Reachable(from, step, fp)); }
                if (set.Contains(to)) return 0;
            }
            var f = GapField(from, fp);
            int v = f[to.y * W + to.x];
            return v < 0 ? -1 : v;
        }

        /// <summary>
        /// Vãos até cada âncora, numa BFS só a partir de <paramref name="from"/> (mesma regra de ReachSearch.PathFit: menos passos,
        /// depois menos vãos; teto de <see cref="SqueezeRule.CostSearchSteps"/> passos). −1 = fora do alcance da busca.
        /// Os candidatos de um mesmo plano partem do mesmo ponto: uma busca serve a todos.
        /// </summary>
        private short[] GapField(Vector2Int from, int fp)
        {
            long key = ((long)(from.x & 0xFFFF) << 32) | ((long)(from.y & 0xFFFF) << 16) | (long)(fp & 0xFFFF);
            if (_gapFields.TryGetValue(key, out var hit)) return hit;
            int n = W * H;
            var gaps = new short[n];
            for (int i = 0; i < n; i++) gaps[i] = -1;
            var dist = new short[n];
            for (int i = 0; i < n; i++) dist[i] = -1;
            var q = new Vector2Int[n];
            int qh = 0, qt = 0;
            if (from.x >= 0 && from.y >= 0 && from.x < W && from.y < H)
            {
                gaps[from.y * W + from.x] = 0; dist[from.y * W + from.x] = 0; q[qt++] = from;
            }
            Rules(from, fp, out var fit, out var step);
            while (qh < qt)
            {
                var cur = q[qh++];
                int ci = cur.y * W + cur.x;
                int dc = dist[ci];
                if (dc >= SqueezeRule.CostSearchSteps) continue;
                int fc = fit(cur);
                bool sqCur = cur != from && SqueezeRule.IsSqueezed(fc);   // a partida conta como "não espremida" (SqueezeRule.CountGaps)
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = cur.x + dx, ny = cur.y + dy;
                    if (nx < 0 || ny < 0 || nx >= W || ny >= H) continue;
                    int k = ny * W + nx;
                    if (dist[k] >= 0 && dist[k] != dc + 1) continue;
                    var nxt = new Vector2Int(nx, ny);
                    int fn = fit(nxt);
                    if (fn == 0 || !step(cur, fc, nxt, fn)) continue;
                    int g = gaps[ci] + (SqueezeRule.IsSqueezed(fn) && !sqCur ? 1 : 0);
                    if (dist[k] < 0) { dist[k] = (short)(dc + 1); gaps[k] = (short)g; q[qt++] = nxt; }
                    else if (g < gaps[k]) gaps[k] = (short)g;
                }
            }
            if (_gapFields.Count > 64) _gapFields.Clear();
            _gapFields[key] = gaps;
            return gaps;
        }

        /// <summary>Anchors onde o corpo PARA numa andada planejada, atravessando vãos (<see cref="Reachable"/> é estrito).</summary>
        public Vector2Int[] ReachableMove(Vector2Int from, int budget, int fp)
        {
            if (!HasSqueeze(fp) && !(_grid != null && _grid.AnyWall) && !LeavesTop(from, fp)) return Reachable(from, budget, fp);
            budget = Mathf.Clamp(budget, 0, 60);
            long key = ((long)(from.x & 0xFFFF) << 40) | ((long)(from.y & 0xFFFF) << 24) | ((long)(budget & 0xFF) << 16) | (long)(fp & 0xFFFF);
            if (_reachMove.TryGetValue(key, out var hit)) return hit;
            Rules(from, fp, out var fit, out var step); var d = ReachSearch.DistancesFit(from, budget, fit, step);
            var res = new Vector2Int[d.Count];
            int i = 0;
            foreach (var kv in d) res[i++] = kv.Key;
            if (_reachMove.Count > 20000) _reachMove.Clear();
            _reachMove[key] = res;
            return res;
        }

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
                    if (!CanStep(cur, nxt) || WallBars(cur, nxt, fp)) continue;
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
