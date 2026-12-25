using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// O melhor caminho de uma andada (2026-12-25, Marcus: "o personagem tenta ir reto até o destino e não pensa no melhor caminho possível").
    /// Antes valia só o menor número de passos: a rota passava por cima de gente (e parava no contato), entrava em vão apertado com uma
    /// passagem larga ao lado e cruzava o alcance do inimigo à toa. Agora, entre todos os caminhos que cabem na ação, ganha o que:
    /// não esbarra em ninguém, não sai do alcance de um inimigo (golpe de oportunidade), não se espreme, e depois o mais curto.
    /// O jogo e a prévia do planejamento usam esta mesma função. Só contas inteiras e ordem fixa: igual em toda máquina do lockstep.
    /// </summary>
    public static class WalkRoute
    {
        /// <summary>Custos: um passo vale 10; desviar compensa até este tanto de passos a mais.</summary>
        public const int Step = 10, Diagonal = 1, Body = 200, Threat = 60;

        /// <summary>
        /// Passos de verdade que uma andada de <paramref name="step"/> casas pode dar (2026-12-25, Marcus: "vai gastar uma ação desnecessária"):
        /// contornar um obstáculo usa até uma largura do corpo a mais (no máximo 1/3 do movimento), sem custar outra ação. O alcance não muda.
        /// </summary>
        public static int Limit(int step, int fp) => step + Mathf.Min(fp, step / 3);

        /// <summary>Quanto o corpo <paramref name="wfp"/> pode entrar no corpo <paramref name="ofp"/> (1/3 do menor; menos ainda quando o menor entra no maior).</summary>
        public static float OverlapLimit(int wfp, int ofp) => Mathf.Min(wfp, ofp) / 3f * (wfp < ofp ? (float)wfp / ofp : 1f);

        /// <summary>O corpo pode passar por <paramref name="at"/> sem entrar demais em ninguém? Quem já estava dentro (em <paramref name="prev"/>) pode sair.</summary>
        public static bool Fits(Unit who, Vector2Int at, Vector2Int prev, List<(Unit u, Vector2Int a)> others)
        {
            int wfp = who.stats.Footprint;
            foreach (var (o, oa) in others)
            {
                if (o == who) continue;
                int ofp = o.stats.Footprint;
                float pen = GridManager.FootprintPenetration(at, wfp, oa, ofp);
                if (pen > OverlapLimit(wfp, ofp) + 0.001f && pen > GridManager.FootprintPenetration(prev, wfp, oa, ofp) + 0.001f) return false;
            }
            return true;
        }

        /// <summary>
        /// Âncoras do caminho (sem a origem, com o destino), em até <paramref name="maxSteps"/> passos e sem se espremer; null = não há caminho
        /// assim (quem chama usa a rota que se espreme). <paramref name="blocked"/>: bloqueio duro a mais (Muralha).
        /// <paramref name="soft"/>: corpos que não contam (quem vai ser empurrado).
        /// </summary>
        public static List<Vector2Int> Best(Unit u, Vector2Int from, Vector2Int to, int maxSteps, GridManager grid,
                                            List<(Unit u, Vector2Int a)> others, Func<Vector2Int, bool> blocked = null, Func<Unit, bool> soft = null)
        {
            int fp = u.stats.Footprint;
            if (grid == null || from == to || maxSteps <= 0 || ReachSearch.Chebyshev(from, to) > maxSteps || !grid.IsAnchorInBounds(to, fp)) return null;
            int side = maxSteps * 2 + 1, n = side * side;
            int At(Vector2Int c) => (c.x - from.x + maxSteps) * side + (c.y - from.y + maxSteps);
            // Por casa: 0 = não vista, −1 = não cabe, senão custo de entrar + 1. E de quais inimigos ela está ao alcance (bits).
            var enter = new int[n]; var reach = new int[n];
            var near = new List<(Unit u, Vector2Int a)>(); var foes = new List<(Vector2Int a, int fp, int r)>();
            foreach (var (o, oa) in others)
            {
                if (o == null || o == u || o.IsDead) continue;
                int ofp = o.stats.Footprint, gap = GridManager.FootprintGap(from, fp, oa, ofp);
                if (gap > maxSteps + 1 + Mathf.Max(0, o.OpportunityRange)) continue;
                if (gap <= maxSteps + 1 && (soft == null || !soft(o))) near.Add((o, oa));
                if (foes.Count < 31 && o.IsHostileTo(u) && RoundManager.CanCounterWith(o) && o.CanReact(ReactionKind.CounterAttack)) foes.Add((oa, ofp, o.OpportunityRange));
            }
            int Enter(Vector2Int c, int k)
            {
                if (enter[k] != 0) return enter[k];
                if (!grid.IsAnchorInBounds(c, fp) || (blocked != null && blocked(c))) return enter[k] = -1;
                int mask = 0; for (int i = 0; i < foes.Count; i++) if (GridManager.FootprintGap(c, fp, foes[i].a, foes[i].fp) <= foes[i].r) mask |= 1 << i;
                reach[k] = mask;
                return enter[k] = 1 + (Fits(u, c, from, near) ? 0 : Body);
            }
            int start = At(from), goal = At(to); Enter(from, start); if (Enter(to, goal) < 0) return null;
            // Melhor custo de chegar a cada casa com exatamente s passos: assim o limite de passos da ação vale sempre.
            var cost = new int[n]; var next = new int[n]; for (int i = 0; i < n; i++) cost[i] = int.MaxValue;
            cost[start] = 0;
            var parents = new List<int[]>(); var frontier = new List<Vector2Int> { from }; int best = int.MaxValue, bestAt = -1;
            for (int s = 1; s <= maxSteps && frontier.Count > 0; s++)
            {
                for (int i = 0; i < n; i++) next[i] = int.MaxValue;
                var par = new int[n]; var fresh = new List<Vector2Int>();
                foreach (var cur in frontier)
                {
                    int ck = At(cur), cc = cost[ck];
                    if (cc >= best) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        var c = new Vector2Int(cur.x + dx, cur.y + dy);
                        if (ReachSearch.Chebyshev(c, to) > maxSteps - s || c == from) continue;
                        int k = At(c), e = Enter(c, k);
                        if (e < 0) continue;
                        int leaving = reach[ck] & ~reach[k], g = cc + Step + (dx != 0 && dy != 0 ? Diagonal : 0) + e - 1;
                        for (; leaving != 0; leaving &= leaving - 1) g += Threat;
                        if (g >= next[k] || g >= best || !grid.CanStepBetween(cur, c)) continue;
                        if (next[k] == int.MaxValue) fresh.Add(c);
                        next[k] = g; par[k] = ck;
                    }
                }
                parents.Add(par);
                if (next[goal] < best) { best = next[goal]; bestAt = s; }
                var swap = cost; cost = next; next = swap; frontier = fresh;
            }
            if (bestAt < 0) return null;
            var path = new List<Vector2Int>(); int at = goal;
            for (int s = bestAt; s >= 1; s--) { path.Add(new Vector2Int(at / side + from.x - maxSteps, at % side + from.y - maxSteps)); at = parents[s - 1][at]; }
            path.Reverse();
            return path;
        }

        /// <summary>
        /// Caminho até o lugar livre mais perto de <paramref name="dest"/> (a menos de <paramref name="closerThan"/> casas dele), sem passar por
        /// dentro de ninguém. Empate: o mais perto de quem anda, depois x e y. null = nenhum.
        /// </summary>
        public static List<Vector2Int> Nearest(Unit u, Vector2Int from, Vector2Int dest, int closerThan, int maxSteps, GridManager grid,
                                               List<(Unit u, Vector2Int a)> others, Func<Vector2Int, bool> blocked = null)
        {
            const int tries = 6;
            int fp = u.stats.Footprint, tried = 0;
            var spots = new List<Vector2Int>();
            for (int r = 1; r < closerThan && tried < tries; r++)
            {
                spots.Clear();
                for (int dx = -r; dx <= r; dx++)
                for (int dy = -r; dy <= r; dy++)
                {
                    var a = new Vector2Int(dest.x + dx, dest.y + dy);
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r || a == from || ReachSearch.Chebyshev(from, a) > maxSteps) continue;
                    if (grid.IsAnchorInBounds(a, fp) && (blocked == null || !blocked(a)) && Fits(u, a, from, others)) spots.Add(a);
                }
                spots.Sort((a, b) =>
                {
                    int c = ReachSearch.Chebyshev(from, a).CompareTo(ReachSearch.Chebyshev(from, b));
                    return c != 0 ? c : a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y);
                });
                foreach (var s in spots)
                {
                    if (tried++ >= tries) break;
                    var way = Best(u, from, s, maxSteps, grid, others, blocked);
                    if (way != null && way.TrueForAll(a => Fits(u, a, from, others))) return way;
                }
            }
            return null;
        }

        /// <summary>A rota que a unidade vai fazer se o campo ficar como está (prévia do planejamento). Se espreme só quando não há outro jeito.</summary>
        public static List<Vector2Int> Preview(Unit u, Vector2Int from, Vector2Int to, List<Unit> units, GridManager grid)
        {
            if (u == null || grid == null || from == to) return null;
            var others = new List<(Unit u, Vector2Int a)>();
            foreach (var o in units) if (o != null && o != u && !o.IsDead) others.Add((o, o.anchor));
            return Best(u, from, to, Limit(u.EffectiveMoveStep, u.stats.Footprint), grid, others) ?? grid.GetMoveRoute(from, to, u.stats.Footprint, u.EffectiveMoveStep);
        }
    }
}
