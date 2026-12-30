using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>O que a Muralha faz: erguer em linha, em anel ou em pilares; usar de novo numa parede de pé = empurrar ou explodir (2026-12-26, Marcus).</summary>
    public enum WallAct { Line = 0, Ring = 1, Pillars = 2, Push = 3, Burst = 4 }

    /// <summary>
    /// Contas da Muralha: só inteiros e ordem fixa, sem unidade nem mapa (recebem funções). A mira, a regra e o simulador da IA chamam as
    /// mesmas, então o que a prévia mostra é o que acontece.
    /// </summary>
    public static class WallPlan
    {
        public const int Size = SpellResolver.WallSize, PushCells = 3, RingBlocks = 8;

        /// <summary>Lados do empurrão, na ordem do fio de rede.</summary>
        public static readonly Vector2Int[] Dirs = { new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1) };
        public static Vector2Int Dir(int i) => Dirs[Mathf.Clamp(i, 0, Dirs.Length - 1)];

        public static bool Reuses(int act) => act == (int)WallAct.Push || act == (int)WallAct.Burst;

        public static string FormName(int act) => act == (int)WallAct.Ring ? "anel" : act == (int)WallAct.Pillars ? "pilares" : "linha";

        /// <summary>Os 8 blocos em volta do buraco 4×4 em <paramref name="center"/>.</summary>
        public static List<Vector2Int> Ring(Vector2Int center)
        {
            var l = new List<Vector2Int>(RingBlocks);
            for (int dy = -Size; dy <= Size; dy += Size)
                for (int dx = -Size; dx <= Size; dx += Size)
                    if (dx != 0 || dy != 0) l.Add(new Vector2Int(center.x + dx, center.y + dy));
            return l;
        }

        /// <summary>Buraco do anel que deixa o corpo no meio.</summary>
        public static Vector2Int RingCenter(Vector2Int body, int fp) { int o = (fp - Size) / 2; return new Vector2Int(body.x + o, body.y + o); }

        /// <summary>Linha de <paramref name="a"/> até <paramref name="b"/> pelo eixo mais longo, bloco encostado em bloco.</summary>
        public static List<Vector2Int> Line(Vector2Int a, Vector2Int b, int max)
        {
            int dx = b.x - a.x, dy = b.y - a.y; bool alongX = Mathf.Abs(dx) >= Mathf.Abs(dy);
            int n = Mathf.Min((alongX ? Mathf.Abs(dx) : Mathf.Abs(dy)) / Size + 1, max);
            var step = alongX ? new Vector2Int(dx < 0 ? -Size : Size, 0) : new Vector2Int(0, dy < 0 ? -Size : Size);
            var l = new List<Vector2Int>(); for (int i = 0; i < n; i++) l.Add(a + step * i);
            return l;
        }

        /// <summary>Blocos do plano: o anel sai do centro; linha e pilares vêm prontos; plano sem lista = um bloco no ponto mirado.</summary>
        public static List<Vector2Int> PiecesOf(int act, List<Vector2Int> pieces, Vector2Int target)
        {
            if (act == (int)WallAct.Ring) return Ring(target);
            return pieces != null && pieces.Count > 0 ? pieces : new List<Vector2Int> { target };
        }

        /// <summary>O anel sempre fecha: com menos de 8 blocos permitidos, a vida total é dividida pelos 8.</summary>
        public static int BlockHp(int hp, int act, int max) => act == (int)WallAct.Ring && max < RingBlocks ? Mathf.Max(1, hp * max / RingBlocks) : hp;

        /// <summary>
        /// Os blocos que sobem de verdade, na ordem do plano. Linha e pilares: os primeiros <paramref name="max"/>, cada um ao alcance. Anel: os 8,
        /// com o alcance medido só no buraco. O que não pode subir (objeto, vazio, outra parede, em cima de um já aceito) é pulado.
        /// </summary>
        public static List<Vector2Int> Valid(List<Vector2Int> pieces, int act, Vector2Int target, Vector2Int from, int fp, int reach, int max, Func<Vector2Int, bool> canRaise)
        {
            var ok = new List<Vector2Int>(); bool ring = act == (int)WallAct.Ring;
            if (ring && GridManager.FootprintGap(from, fp, target, Size) > reach) return ok;
            for (int i = 0; i < pieces.Count && (ring || i < max); i++)
            {
                var p = pieces[i];
                if (!ring && GridManager.FootprintGap(from, fp, p, Size) > reach) continue;
                if (!canRaise(p) || Touches(ok, p, Size)) continue;
                ok.Add(p);
            }
            return ok;
        }

        /// <summary>O corpo n×n em <paramref name="a"/> toca algum destes blocos?</summary>
        public static bool Touches(IReadOnlyList<Vector2Int> blocks, Vector2Int a, int n)
        {
            for (int i = 0; i < blocks.Count; i++) if (GridManager.FootprintsOverlap(blocks[i], Size, a, n)) return true;
            return false;
        }

        /// <summary>Centro do anel na hora: segue o corpo mirado enquanto ele está ao alcance; senão, o ponto planejado.</summary>
        public static Vector2Int RingAt(Vector2Int planned, Vector2Int? body, int bodyFp, Vector2Int from, int fp, int reach)
        {
            if (!body.HasValue) return planned;
            var c = RingCenter(body.Value, bodyFp); return GridManager.FootprintGap(from, fp, c, Size) <= reach ? c : planned;
        }

        /// <summary>Quantas células (0 a 3) a parede INTEIRA anda antes de um dos blocos bater em algo que não sai do lugar.</summary>
        public static int Slide(IReadOnlyList<Vector2Int> blocks, Vector2Int dir, Func<Vector2Int, Vector2Int, bool> canShift)
        {
            for (int k = 1; k <= PushCells; k++)
                for (int i = 0; i < blocks.Count; i++)
                    if (!canShift(blocks[i] + dir * (k - 1), blocks[i] + dir * k)) return k - 1;
            return PushCells;
        }

        /// <summary>
        /// Até onde a parede arrasta o corpo: célula a célula, só por onde dá para andar (<paramref name="canStep"/>), até sair de dentro dela no
        /// lugar final. <paramref name="free"/> = saiu; senão é o último ponto bom, e quem chama procura lugar em volta.
        /// </summary>
        public static Vector2Int Drag(Vector2Int a, int fp, Vector2Int dir, int n, IReadOnlyList<Vector2Int> final, Func<Vector2Int, Vector2Int, bool> canStep, out bool free)
        {
            free = false;
            for (int d = 0; d < n && canStep(a, a + dir); d++) { a += dir; if (!Touches(final, a, fp)) { free = true; break; } }
            return a;
        }

        /// <summary>Batida de quem a parede arrastou e algo segurou (2026-12-30): as casas que faltavam do arrasto, no mínimo 1. Jogo e simulador usam esta.</summary>
        public static int DragBump(Vector2Int from, Vector2Int end, int n) => Math.Max(1, n - Math.Max(Math.Abs(end.x - from.x), Math.Abs(end.y - from.y)));

        /// <summary>
        /// Onde quem sobe com a parede fica: no próprio lugar, se já cabe inteiro em cima; senão, encaixado no bloco que mais o cobre (empate: a
        /// ordem dos blocos). null = não cabe (corpo maior que o bloco ou lugar ocupado).
        /// </summary>
        public static Vector2Int? Seat(Vector2Int a, int fp, IReadOnlyList<Vector2Int> blocks, Func<Vector2Int, bool> ok)
        {
            if (Covered(a, fp, blocks) && ok(a)) return a;
            if (fp > Size) return null;
            var order = new List<(int area, int i)>();
            for (int i = 0; i < blocks.Count; i++)
            {
                int w = Mathf.Min(a.x + fp, blocks[i].x + Size) - Mathf.Max(a.x, blocks[i].x), h = Mathf.Min(a.y + fp, blocks[i].y + Size) - Mathf.Max(a.y, blocks[i].y);
                if (w > 0 && h > 0) order.Add((w * h, i));
            }
            order.Sort((p, q) => p.area != q.area ? q.area.CompareTo(p.area) : p.i.CompareTo(q.i));
            foreach (var (_, i) in order)
            {
                var c = new Vector2Int(Mathf.Clamp(a.x, blocks[i].x, blocks[i].x + Size - fp), Mathf.Clamp(a.y, blocks[i].y, blocks[i].y + Size - fp));
                if (ok(c)) return c;
            }
            return null;
        }

        /// <summary>Todas as células do corpo estão sobre os blocos?</summary>
        public static bool Covered(Vector2Int a, int fp, IReadOnlyList<Vector2Int> blocks)
        {
            int n = 0;
            for (int i = 0; i < blocks.Count; i++)
            {
                int w = Mathf.Min(a.x + fp, blocks[i].x + Size) - Mathf.Max(a.x, blocks[i].x), h = Mathf.Min(a.y + fp, blocks[i].y + Size) - Mathf.Max(a.y, blocks[i].y);
                if (w > 0 && h > 0) n += w * h;
            }
            return n == fp * fp;
        }

        /// <summary>Âncora válida mais perto, em anéis (de baixo para cima, da esquerda para a direita). Só por perto: ser empurrado não é teleporte.</summary>
        public static Vector2Int? NearestOut(Vector2Int a, int fp, Func<Vector2Int, bool> ok)
        {
            for (int r = 1; r <= fp + 2 * Size; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                        var c = new Vector2Int(a.x + dx, a.y + dy); if (ok(c)) return c;
                    }
            return null;
        }
    }
}
