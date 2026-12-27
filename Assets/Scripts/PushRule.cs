using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    // Conta única do empurrão com batida (Rajada, 2026-12-27): para onde cada um vai, em que bate e quantas casas faltavam. Jogo, simulador da IA e
    // prévia chamam a mesma. Só inteiros, sem conhecer unidade nem mapa.
    /// <summary>O que o corpo encontra no passo seguinte do empurrão, sem contar gente.</summary>
    public enum PushStep : byte { Free, Fall, Edge, Hit }
    /// <summary>Por que ele parou: andou tudo (ou encostou em quem puxa), beira, parede ou corpo.</summary>
    public enum PushStop : byte { Done, Edge, Wall, Body }

    public struct PushBody { public Vector2Int At; public int Fp; public bool Foe; public uint Id; }   // Foe: inimigo de quem conjura; Id desempata, para a ordem da lista não contar

    public struct PushMove
    {
        public int Who, Struck, Fp, Crash;   // Struck: em quem bateu (−1 = ninguém); Crash: 1 por casa que faltava
        public Vector2Int From, To, Into;    // Into: a casa que não coube
        public PushStop Stop;
        public List<Vector2Int> Path;        // casas andadas, com o destino
        public int Cells => ReachSearch.Chebyshev(From, To);
    }

    public static class PushRule
    {
        /// <summary>Do centro de quem conjura ao centro do alvo, em meias casas.</summary>
        public static Vector2Int Aim(Vector2Int from, int fp, Vector2Int to, int tfp) => new Vector2Int(2 * (to.x - from.x) + tfp - fp, 2 * (to.y - from.y) + tfp - fp);

        /// <summary>Quem o vento leva, na ordem em que anda. Sem Furacão é só o alvo (main; −1 = morreu do dano).</summary>
        public static List<int> Line(IReadOnlyList<PushBody> b, int by, Vector2Int byAt, int byFp, int main, Vector2Int at, int fp, int cells, bool pull, bool gale, Func<int, bool> covered)
        {
            var hit = new List<(int i, int k)>(); if (main >= 0) hit.Add((main, 0));
            var over = at + new Vector2Int(fp / 2 - byFp / 2, fp / 2 - byFp / 2); int n = ReachSearch.Chebyshev(byAt, over);   // a broca tem o tamanho de quem conjura
            if (gale && n > 0)
            {
                int first = Contact(byAt, byFp, over, at, fp, n);
                for (int i = 0; i < b.Count; i++)
                {
                    if (i == main || i == by || !b[i].Foe || GridManager.FootprintGap(at, fp, b[i].At, b[i].Fp) > cells) continue;
                    int k = Contact(byAt, byFp, over, b[i].At, b[i].Fp, n + cells + fp); if (k < first || covered(i)) continue;   // na frente do alvo ou fora da linha
                    hit.Add((i, k));
                }
                for (int j = 0; j < hit.Count; j++) if (hit[j].i == main) hit[j] = (main, first);
                hit.Sort((x, y) => x.k != y.k ? (pull ? x.k.CompareTo(y.k) : y.k.CompareTo(x.k)) : b[x.i].Id != b[y.i].Id ? b[x.i].Id.CompareTo(b[y.i].Id) : x.i.CompareTo(y.i));   // empurrando, o do fundo anda primeiro; puxando, o da frente
            }
            return hit.ConvertAll(h => h.i);
        }

        private static int Contact(Vector2Int from, int fp, Vector2Int over, Vector2Int a, int afp, int max)
        {
            for (int k = 1; k <= max; k++) if (GridManager.FootprintsOverlap(SpellResolver.DashCell(from, over, k), fp, a, afp)) return k;
            return -1;
        }

        /// <summary>Anda cada um, um de cada vez, e devolve onde param e em que bateram. Ninguém é ferido aqui. <paramref name="step"/>: (partida, de, para, corpo).</summary>
        public static List<PushMove> Blow(List<PushBody> b, int by, Vector2Int byAt, int byFp, List<int> who, int cells, bool pull, Func<Vector2Int, Vector2Int, Vector2Int, int, PushStep> step)
        {
            var res = new List<PushMove>();
            foreach (int i in who)
            {
                var m = Trace(b, i, by, byAt, byFp, cells, pull, step); res.Add(m);
                var me = b[i]; me.At = m.To; b[i] = me;   // o próximo já o vê no lugar novo
            }
            return res;
        }

        private static PushMove Trace(List<PushBody> b, int i, int by, Vector2Int byAt, int byFp, int cells, bool pull, Func<Vector2Int, Vector2Int, Vector2Int, int, PushStep> step)
        {
            int fp = b[i].Fp; var from = b[i].At; var m = new PushMove { Who = i, Struck = -1, Fp = fp, From = from, To = from, Into = from, Path = new List<Vector2Int>() };
            var d = Aim(byAt, byFp, from, fp); if (pull) d = -d; if (d == Vector2Int.zero) return m;
            var at = from; bool falling = false;
            for (int k = 1; k <= cells || (falling && k <= cells + fp); k++)
            {
                if (pull && !falling && GridManager.FootprintGap(at, fp, byAt, byFp) <= 1) break;   // encostou em quem puxa
                var next = SpellResolver.DashCell(from, from + d, k);
                if (pull && falling && GridManager.FootprintsOverlap(next, fp, byAt, byFp))
                {   // puxado do alto, ele cairia em cima de quem puxa: cai inteiro ao lado, encostado; sem lugar, fica na beira, sem batida
                    if (Beside(b, i, by, byAt, byFp, cells + fp, step, m.Path) is Vector2Int side) m.To = side; else m.Stop = PushStop.Edge;
                    break;
                }
                int o = BodyAt(b, i, by, from, next, fp);
                if (o >= 0) { m.Stop = PushStop.Body; m.Struck = o; m.Into = next; break; }
                var s = step(from, at, next, fp);
                if (s == PushStep.Hit || s == PushStep.Edge) { m.Stop = s == PushStep.Hit ? PushStop.Wall : PushStop.Edge; m.Into = next; break; }
                at = next; m.Path.Add(at); falling = s == PushStep.Fall; if (!falling) m.To = at;
            }
            m.Path.RemoveRange(m.Cells, m.Path.Count - m.Cells);
            if (m.Stop == PushStop.Wall || m.Stop == PushStop.Body) m.Crash = Mathf.Max(0, cells - m.Cells);
            return m;
        }

        /// <summary>O lugar inteiro mais perto encostado em quem puxa, aonde a queda chega em linha reta sem passar por ninguém (empate: menos desvio, depois y e x). <paramref name="path"/> recebe as casas até lá.</summary>
        private static Vector2Int? Beside(List<PushBody> b, int i, int by, Vector2Int byAt, int byFp, int reach, Func<Vector2Int, Vector2Int, Vector2Int, int, PushStep> step, List<Vector2Int> path)
        {
            int fp = b[i].Fp; var from = b[i].At; Vector2Int? best = null; int far = int.MaxValue, bend = 0; var way = new List<Vector2Int>();
            for (int y = byAt.y - fp; y <= byAt.y + byFp; y++) for (int x = byAt.x - fp; x <= byAt.x + byFp; x++)
            {
                var c = new Vector2Int(x, y); int n = ReachSearch.Chebyshev(from, c), side = (c - from).sqrMagnitude;
                if (n == 0 || n > reach || n > far || (n == far && side >= bend) || GridManager.FootprintsOverlap(c, fp, byAt, byFp)) continue;
                way.Clear(); var at = from; var s = PushStep.Free;
                for (int k = 1; k <= n; k++)
                {
                    var next = SpellResolver.DashCell(from, c, k); s = step(from, at, next, fp);
                    if (s == PushStep.Hit || s == PushStep.Edge || GridManager.FootprintsOverlap(next, fp, byAt, byFp) || BodyAt(b, i, by, from, next, fp) >= 0) { s = PushStep.Hit; break; }
                    at = next; way.Add(at);
                }
                for (int o = 0; o < b.Count; o++) if (o != i && GridManager.FootprintsOverlap(b[o].At, b[o].Fp, c, fp)) s = PushStep.Hit;   // ali ele PARA: nem em cima de quem já estava por cima dele
                if (s != PushStep.Free) continue;
                best = c; far = n; bend = side; path.Clear(); path.AddRange(way);
            }
            return best;
        }

        /// <summary>Corpo no caminho. Quem já estava por cima dele na partida não conta. Inimigo de quem conjura tem a vez.</summary>
        private static int BodyAt(List<PushBody> b, int i, int by, Vector2Int from, Vector2Int next, int fp)
        {
            int best = -1;
            for (int o = 0; o < b.Count; o++)
                if (o != i && o != by && GridManager.FootprintsOverlap(b[o].At, b[o].Fp, next, fp) && !GridManager.FootprintsOverlap(b[o].At, b[o].Fp, from, fp) && (best < 0 || (b[o].Foe != b[best].Foe ? b[o].Foe : b[o].Id < b[best].Id))) best = o;
            return best;
        }
    }
}
