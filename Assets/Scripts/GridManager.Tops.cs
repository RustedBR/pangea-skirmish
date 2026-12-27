using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Em cima das coisas (Passo do vento, 2026-12-26). Tudo sai da âncora e do que está de pé: nada a guardar, sincronizar ou salvar.</summary>
    public partial class GridManager
    {
        /// <summary>O objeto de topo firme que sustenta o corpo inteiro, ou null.</summary>
        public PropPlacement PerchOf(Vector2Int a, int n)
        {
            var p = _props.Count == 0 ? null : PropAt(a.x, a.y); if (p == null) return null;
            var d = PropCatalog.Get(p.id); var s = p.Size;
            return d != null && n <= d.standFp && a.x + n <= Mathf.Min(width, p.x + s.x) && a.y + n <= Mathf.Min(height, p.y + s.y) ? p : null;
        }
        private bool RidgeHolds(Vector2Int a, int n)
        {
            if (!StandingRidge(a.x, a.y) || !IsAnchorInBounds(a, n)) return false;
            for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++) if (!StandingRidge(a.x + dx, a.y + dy)) return false;
            return true;
        }
        /// <summary>Crista ou objeto: a descida depende de onde a andada começou (a da Muralha não).</summary>
        public bool LeavesTop(Vector2Int a, int n) => PerchOf(a, n) != null || RidgeHolds(a, n);
        public bool OnTop(Vector2Int a, int n) => WallUnder(a, n) > 0 || LeavesTop(a, n);
        /// <summary>O corpo pode ESTAR aqui (chão, Muralha, crista ou objeto). Não diz como chegou.</summary>
        public bool Stands(Vector2Int a, int n) => IsAnchorInBounds(a, n) || PerchOf(a, n) != null;
        /// <summary>Dá para cair aqui do céu? Na Muralha, inteiro sobre blocos.</summary>
        public bool LandFits(Vector2Int a, int n)
        {
            if (PerchOf(a, n) != null) return true; if (!IsAnchorInBounds(a, n)) return false;
            int w = WallUnder(a, n); return w == 0 || w == n * n;
        }
        /// <summary>WallBars contando objeto: no topo só está quem já estava nele.</summary>
        public bool TopBars(Vector2Int from, Vector2Int to, int n) => PerchOf(to, n) is PropPlacement q ? PerchOf(from, n) != q : WallBars(from, to, n);
        /// <summary>Nível dos pés: o chão (a Muralha já é chão) mais o topo do objeto.</summary>
        public int FeetLevel(Vector2Int a, int n)
        {
            var c = AttackShape.Center(a, n); return GetHeight(c.x, c.y) + (PerchOf(a, n) is PropPlacement p ? PropCatalog.Get(p.id).Rise : 0);
        }

        /// <summary>Regras da andada de quem parte de from. No alto de crista ou objeto: anda ali em cima, desce para qualquer lado sem dano, no meio não volta e não sobe para nada mais alto.</summary>
        public void WalkRules(Vector2Int from, int n, out Func<Vector2Int, int> fit, out Func<Vector2Int, int, Vector2Int, int, bool> step)
        {
            var p = PerchOf(from, n);
            if (p == null && !RidgeHolds(from, n)) { fit = a => MoveFit(a, n); step = (a, ca, b, cb) => StepFit(a, ca, b, cb, n); return; }
            int all = n * n, level = FeetLevel(from, n);
            int Over(Vector2Int a) { int k = 0; for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++) if (p != null ? p.Covers(a.x + dx, a.y + dy) : StandingRidge(a.x + dx, a.y + dy)) k++; return k; }
            fit = a => { int k = Over(a); return k == 0 ? MoveFit(a, n) : k == all ? (p != null || IsAnchorInBounds(a, n) ? SqueezeRule.FitFull : SqueezeRule.FitNo) : EdgeFits(a, n, p, level) ? SqueezeRule.FitDrop : SqueezeRule.FitNo; };
            step = (a, ca, b, cb) =>
            {
                int ka = Over(a), kb = Over(b);
                if (ka == 0) return kb == 0 && StepFit(a, ca, b, cb, n);                     // já no chão: não volta a subir
                if (ka == all && kb == all) return p != null || CanStepBetween(a, b);
                if (kb > ka) return false;
                return kb > 0 || (!SqueezeRule.IsSqueezed(cb) && WallUnder(b, n) == 0 && !OnRidge(b, n) && _heights[b.x, b.y] <= level);
            };
        }
        private bool EdgeFits(Vector2Int a, int n, PropPlacement p, int level)
        {
            if (a.x < 0 || a.y < 0 || a.x + n > width || a.y + n > height) return false;
            bool Up(int x, int y) => p != null ? p.Covers(x, y) : StandingRidge(x, y);
            for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++)
            {
                int x = a.x + dx, y = a.y + dy; if (Up(x, y)) continue;
                if (IsVoid(x, y) || BlocksBody(x, y) || WallAt(x, y) != null || _heights[x, y] > level) return false;
                if (dx + 1 < n && !Up(x + 1, y) && Mathf.Abs(_heights[x + 1, y] - _heights[x, y]) > MaxStepClimb) return false;
                if (dy + 1 < n && !Up(x, y + 1) && Mathf.Abs(_heights[x, y + 1] - _heights[x, y]) > MaxStepClimb) return false;
            }
            return true;
        }
        /// <summary>Quem está espremido na rota desta andada (a descida nunca é vão).</summary>
        public Func<Vector2Int, bool> SqueezedOn(Vector2Int from, int n) { WalkRules(from, n, out var fit, out _); return a => SqueezeRule.IsSqueezed(fit(a)); }
        /// <summary>Um passo de empurrão: FitFull = para ali; FitDrop = meio corpo para fora do alto, só passa; FitNo = barrado.</summary>
        public int PushFit(Vector2Int start, Vector2Int cur, int curFit, Vector2Int next, int n)
        {
            if (!OnTop(start, n)) return IsAnchorInBounds(next, n) && !WallBars(start, next, n) && CanStepBetween(cur, next) ? SqueezeRule.FitFull : SqueezeRule.FitNo;
            WalkRules(start, n, out var fit, out var step); int f = fit(next);
            return f != SqueezeRule.FitNo && !SqueezeRule.IsSqueezed(f) && step(cur, curFit, next, f) ? f : SqueezeRule.FitNo;
        }

        /// <summary>O que há no passo de <paramref name="at"/> para <paramref name="next"/> (vizinhos) de quem foi empurrado de <paramref name="start"/>, sem olhar gente. Só estado de regra.</summary>
        public PushStep PushStepAt(Vector2Int start, Vector2Int at, Vector2Int next, int n)
        {
            if (next.x < 0 || next.y < 0 || next.x + n > width || next.y + n > height) return PushStep.Hit;   // borda do mapa
            bool top = OnTop(start, n); int cur = SqueezeRule.FitFull; if (top && at != start) { WalkRules(start, n, out var fit, out _); cur = fit(at); }
            int f = PushFit(start, at, cur, next, n); if (f != SqueezeRule.FitNo) return f == SqueezeRule.FitFull ? PushStep.Free : PushStep.Fall;
            if (WallBars(start, next, n)) return PushStep.Hit;   // a Muralha segura quem vem de fora mesmo com o topo quase na altura dos pés: é parede do mesmo jeito
            var on = PerchOf(at, n); int own = on != null ? FeetLevel(at, n) : int.MinValue; if (on == null) for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++) own = Mathf.Max(own, GetHeight(at.x + dx, at.y + dy));
            for (int dx = 0; dx < n; dx++)
                for (int dy = 0; dy < n; dy++)
                {
                    int x = next.x + dx, y = next.y + dy; if (InFootprint(at, n, new Vector2Int(x, y)) || IsVoid(x, y)) continue;
                    if (GetHeight(x, y) - own > MaxStepClimb) return PushStep.Hit;   // parede, Muralha, degrau alto
                    if (_collision != null && !_collision.IsWalkable(x, y) && PropAt(x, y) is var p && (p == null ? !top : p != PerchOf(start, n)) && (p == null || GetHeight(x, y) + PropCatalog.Get(p.id).Rise > own)) return PushStep.Hit;   // árvore, rocha, toco
                }
            return PushStep.Edge;   // só desce, ou buraco
        }

        /// <summary>Nome do que segurou o empurrão, para a etiqueta e o histórico (não é regra).</summary>
        public string BumpName(Vector2Int at, Vector2Int next, int n)
        {
            if (next.x < 0 || next.y < 0 || next.x + n > width || next.y + n > height) return "a borda do mapa"; string low = null;
            for (int dx = 0; dx < n; dx++)
                for (int dy = 0; dy < n; dy++)
                {
                    int x = next.x + dx, y = next.y + dy; if (InFootprint(at, n, new Vector2Int(x, y))) continue;
                    if (WallAt(x, y) != null) return "a Muralha"; if (PropAt(x, y) is PropPlacement p && PropCatalog.Get(p.id) is PropDef d && d.block != PropBlock.None) return d.TheLabel; if (StandingRidge(x, y)) low = "a parede";
                }
            return low ?? "o barranco";
        }

        /// <summary>De cima do que este corpo cai indo de <paramref name="from"/> a <paramref name="to"/>, com artigo; null = de nada (só para a etiqueta e o histórico).</summary>
        public string TopName(Vector2Int from, Vector2Int to, int n) =>
            !OnTop(from, n) || OnTop(to, n) ? null : WallUnder(from, n) > 0 ? "a Muralha" : PerchOf(from, n) is PropPlacement p ? PropCatalog.Get(p.id).TheLabel : "a parede";

        /// <summary>Onde o que está nesta célula começa: o chão embaixo da Muralha ou da crista; nas outras, a própria altura.</summary>
        public int BlockFoot(int x, int y) => WallAt(x, y) != null ? GroundHeight(x, y) : StandingRidge(x, y) ? GetHeight(x, y) - ForestGenerator.WallRise : GetHeight(x, y);
        /// <summary>Onde ele termina, na regra: o alto da Muralha, da crista ou do objeto.</summary>
        public int BlockTop(int x, int y) => GetHeight(x, y) + (PropAt(x, y) is PropPlacement p && PropCatalog.Get(p.id) is PropDef d ? d.Rise : 0);

        // ---- derrubar o que sustenta quem está no alto (IA, 2026-12-27)
        /// <summary>Soma em <paramref name="lost"/> o dano deste golpe em célula em cada bloco, como <see cref="HitCells"/>, sem ferir nada.</summary>
        public void CountBlocks(List<Vector2Int> cells, int perCell, Dictionary<BlockId, int> lost)
        {
            foreach (var c in cells) if (TryBlockAt(c, out var id)) lost[id] = (lost.TryGetValue(id, out int n) ? n : 0) + perCell;
        }

        /// <summary>
        /// Onde bater para tirar do alto um corpo que a arma não alcança: na Muralha, na crista ou no objeto que o sustenta, o bloco mais perto dele (0 = embaixo) que
        /// ainda não caiu; empate: menos vida, mais perto de quem bate, ordem de BlockId. Nele, a célula em que a forma pega mais. Só o que fica entre os dois conta.
        /// </summary>
        /// <param name="far">O maior alcance que <paramref name="reach"/> (alcance da mira em cada célula) pode dar.</param>
        /// <param name="lost">Dano que o bloco já vai ter levado (golpes planejados, ou o round simulado).</param>
        public bool BreakAim(Vector2Int at, int fp, Vector2Int foe, int foeFp, int far, Func<Vector2Int, int> reach, Func<Vector2Int, List<Vector2Int>> shape, Func<BlockId, int> lost, out Vector2Int aim)
        {
            aim = default; var under = AttackShape.Center(foe, foeFp); var wall = WallAt(under); var prop = wall == null ? PerchOf(foe, foeFp) : null; if (wall == null && prop == null && !RidgeHolds(foe, foeFp)) return false;
            int grow = Mathf.Max(0, FootprintGap(at, fp, foe, foeFp) - 1); var seen = new HashSet<BlockId>(); BlockId best = default; (int near, int hp, int dist) top = (int.MaxValue, 0, 0);
            for (int x = foe.x - grow; x < foe.x + foeFp + grow; x++) for (int y = foe.y - grow; y < foe.y + foeFp + grow; y++)
            {
                var c = new Vector2Int(x, y); if (FootprintGap(at, fp, c, 1) > far || !TryBlockAt(c, out var id) || !seen.Add(id)) continue;
                if (wall != null ? !(WallAt(c) is SpellResolver.WallBlockData b) || b.wallId != wall.wallId : prop != null ? PropAt(x, y) != prop : id.Kind != BlockKind.Ridge) continue;
                BlockInfo(c, out _, out int hp, out _); hp -= lost(id); if (hp <= 0) continue;
                int near = int.MaxValue, dist = int.MaxValue;
                foreach (var q in BlockCells(id)) { near = Mathf.Min(near, FootprintGap(foe, foeFp, q, 1)); int g = FootprintGap(at, fp, q, 1); if (g <= reach(q)) dist = Mathf.Min(dist, g); }
                if (dist == int.MaxValue) continue; int d = near != top.near ? near.CompareTo(top.near) : hp != top.hp ? hp.CompareTo(top.hp) : dist != top.dist ? dist.CompareTo(top.dist) : id.CompareTo(best);
                if (d < 0) { best = id; top = (near, hp, dist); }
            }
            if (top.near == int.MaxValue) return false;
            var cells = BlockCells(best); var set = new HashSet<Vector2Int>(cells); int most = 0, close = 0;
            foreach (var q in cells)
            {
                int g = FootprintGap(at, fp, q, 1); if (g > reach(q)) continue; int n = 0; foreach (var c in shape(q)) if (set.Contains(c)) n++;
                if (n > most || (n == most && n > 0 && g < close)) { most = n; close = g; aim = q; }
            }
            return most > 0;
        }

        // ---- só desenho e mira
        private float SeatOf(PropPlacement p, int n)   // mundo; 0 = não sustenta este corpo
        {
            var d = PropCatalog.Get(p.id); if (d == null || n > d.standFp) return 0f;
            if (!_propModelBounds.TryGetValue(d.model, out var b)) return d.Rise * _heightStep;
            var s = p.Size; float k = Mathf.Max(s.x, s.y) * _halfW * Mathf.Sqrt(2f) * d.fill / Mathf.Max(0.01f, Mathf.Max(b.size.x, b.size.z));   // a mesma conta de SpawnPropVisual
            return b.size.y * (d.seat - d.sink) * k;
        }
        /// <summary>Quanto o corpo fica acima do chão por causa de objeto: inteiro em cima = o topo; descendo = a média; espremido ao lado = 0.</summary>
        public float BodyLift(Vector2Int a, int n)
        {
            if (n < 2 || _props.Count == 0) return 0f; float sum = 0f;
            for (int dx = 0; dx < n; dx++) for (int dy = 0; dy < n; dy++) if (PropAt(a.x + dx, a.y + dy) is PropPlacement p) sum += SeatOf(p, n);
            return sum <= 0f || (PerchOf(a, n) == null && SqueezeOffset(a, n) >= 0) ? 0f : sum / (n * n);
        }
        /// <summary>Célula do objeto cujo TOPO desenhado está sob o ponteiro (o raio do chão não sabe dos objetos). O mais perto da câmera ganha.</summary>
        public Vector2Int? PropTopUnder(Camera cam, Vector2 screen, int n)
        {
            if (cam == null) return null; var ray = cam.ScreenPointToRay(screen); Vector2Int? best = null; float near = float.MaxValue;
            foreach (var p in _props)
            {
                float seat = SeatOf(p, n); if (seat <= 0f) continue;
                if (!new Plane(Vector3.up, new Vector3(0f, GetHeight(p.x, p.y) * _heightStep + seat, 0f)).Raycast(ray, out float d) || d >= near) continue;
                var c = WorldToCellBase(ray.GetPoint(d), false); if (p.Covers(c.x, c.y)) { near = d; best = c; }
            }
            return best;
        }
    }
}
