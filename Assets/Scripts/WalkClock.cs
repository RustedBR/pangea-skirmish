using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Uma unidade andando num <see cref="WalkClock"/>: de onde, para onde, e as células do caminho.</summary>
    public class Walker
    {
        public Unit U;
        public Vector2Int From, Dest;
        public List<Vector2Int> Cells;   // sem a origem, com o destino
        public int Done;                 // quantas células do caminho o anchor já percorreu
        public bool Stopped;             // parou antes do fim (golpe de oportunidade)
        public bool AnchorOnly;          // Salto: o modelo voa sozinho; o relógio só anda o anchor e o chão
        public bool Pushed;              // empurrado: não provoca
        public bool Incr;                // a andada era o passo bônus
        /// <summary>Deslocamento de pose (só visual) em função do progresso 0..1 da andada: a entrada num alvo ao empurrar.</summary>
        public System.Func<float, Vector3> Bump;
        public bool ChainedIn;           // já vinha andando no tick anterior: não acelera do zero
        public bool ChainedOut;          // anda de novo no tick seguinte: não freia até parar
        internal bool HoldPose;          // terminou sem frear (o relógio decidiu): segura a pose da caminhada
        internal int Token;
        internal float[] Cum;
        /// <summary>Espremer: segundos de cada célula do caminho (quem chama define); null = ritmo igual.</summary>
        public float[] SegTime;            // espremer: tempo acumulado (0..1) no fim de cada célula; null = ritmo igual
        internal bool Ended;
        /// <summary>A andada terminou sem frear: a próxima (se vier) continua na mesma velocidade.</summary>
        public bool Unbraked => HoldPose && !Stopped;
    }

    /// <summary>
    /// Anda unidades CÉLULA A CÉLULA com o anchor junto do corpo (2026-12-03, pedido do Marcus: "quero que o
    /// anchor ande junto com a representação para o player"). A regra avança em sub-passos numerados
    /// (1..M, M = o maior caminho); em cada um, quem anda N células está na célula ⌊passo·N/M⌋ — todos chegam
    /// juntos (arredondado: o anchor fica a no máximo meia célula do desenho). A ordem e o resultado dependem só do número do sub-passo, nunca de quadros ou do tempo: duas
    /// máquinas do lockstep fazem igual. O tempo só decide QUANDO o sub-passo acontece na tela: o corpo desliza
    /// contínuo e a regra troca a célula no instante em que o desenho chega nela.
    /// Um gancho (<c>beforeEnter</c>) roda antes de cada célula nova com o relógio parado — é onde o golpe de
    /// oportunidade na borda do alcance acontece.
    /// </summary>
    public static class WalkClock
    {
        /// <summary>Células da reta de <paramref name="a"/> a <paramref name="b"/> (sem a origem), só com inteiros.</summary>
        public static List<Vector2Int> LineCells(Vector2Int a, Vector2Int b)
        {
            int dx = b.x - a.x, dy = b.y - a.y;
            int n = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
            var cells = new List<Vector2Int>(n);
            for (int i = 1; i <= n; i++)
                cells.Add(new Vector2Int(a.x + RoundDiv(dx * i, n), a.y + RoundDiv(dy * i, n)));
            return cells;
        }

        /// <summary>a/b arredondado (meio para longe do zero), sem ponto flutuante.</summary>
        private static int RoundDiv(int a, int b) => a >= 0 ? (2 * a + b) / (2 * b) : -((-2 * a + b) / (2 * b));

        /// <summary>
        /// Onde o corpo está com <paramref name="q"/> (0..1) do caminho: passa pelos CENTROS das mesmas células que a
        /// regra percorre (não corta em reta entre elas), então o anchor nunca fica de lado em relação ao desenho.
        /// </summary>
        private static Vector3 PoseOnPath(Walker w, float q)
        {
            int n = w.Cells.Count;
            float f = Mathf.Clamp01(q) * n;
            int i = Mathf.Min(n - 1, Mathf.FloorToInt(f));
            var a = i == 0 ? w.From : w.Cells[i - 1];
            var b = w.Cells[i];
            return Vector3.Lerp(w.U.WalkWorldOf(a), w.U.WalkWorldOf(b), f - i);
        }

        /// <summary>
        /// Espremer: no trecho apertado o corpo leva SqueezeSlow vezes o tempo de uma célula normal (só desenho).
        /// Era 8 fixo: vão comprido virava andada de 15 s (issue #126, 2026-12-24). Agora vem do GameTuning.
        /// </summary>
        public static float SqueezeSlow => Mathf.Max(1f, Tuning.Get().squeezeWalkSlow);

        private static void BuildWarp(Walker w)
        {
            w.Cum = null;
            if (w.Pushed || w.AnchorOnly || w.U == null) return;
            var g = w.U.Grid; int fp = w.U.stats.Footprint;
            if (g == null || fp < 2 || !g.SqueezeOn) return;
            int n = w.Cells.Count;
            if (w.SegTime != null && w.SegTime.Length == n)
            {   // tempos absolutos dados pela rodada (o tick extra gasto dentro do vão)
                float tot = 0f; foreach (var x in w.SegTime) tot += x;
                if (tot <= 0f) return;
                w.Cum = new float[n + 1]; float run = 0f;
                for (int i = 0; i < n; i++) { run += w.SegTime[i]; w.Cum[i + 1] = run / tot; }
                return;
            }
            var wt = new float[n]; bool any = false; float sum = 0f;
            for (int i = 0; i < n; i++)
            {
                var a = i == 0 ? w.From : w.Cells[i - 1];
                bool sq = g.IsSqueezedAnchor(w.Cells[i], fp) || (i > 0 && g.IsSqueezedAnchor(a, fp));
                wt[i] = sq ? SqueezeSlow : 1f; any |= sq; sum += wt[i];
            }
            if (!any) return;
            w.Cum = new float[n + 1];
            float acc = 0f;
            for (int i = 0; i < n; i++) { acc += wt[i]; w.Cum[i + 1] = acc / sum; }
        }

        /// <summary>Fração do TEMPO (0..1) → fração do CAMINHO (0..1) do andarilho.</summary>
        private static float Warp(Walker w, float q)
        {
            if (w.Cum == null) return q;
            q = Mathf.Clamp01(q);
            int n = w.Cum.Length - 1;
            for (int i = 0; i < n; i++)
                if (q <= w.Cum[i + 1] || i == n - 1)
                {
                    float span = Mathf.Max(1e-6f, w.Cum[i + 1] - w.Cum[i]);
                    return (i + Mathf.Clamp01((q - w.Cum[i]) / span)) / n;
                }
            return 1f;
        }

        /// <summary>O corpo está num trecho apertado (célula atual ou a da frente é espremida)? Só para o desenho.</summary>
        private static bool OnSqueezedStretch(Walker w, float q)
        {
            if (w.Pushed || w.U == null) return false;
            var g = w.U.Grid; int fp = w.U.stats.Footprint;
            if (g == null || fp < 2 || !g.SqueezeOn) return false;
            int n = w.Cells.Count;
            int i = Mathf.Min(n - 1, Mathf.FloorToInt(Mathf.Clamp01(q) * n));
            var a = i == 0 ? w.From : w.Cells[i - 1];
            return g.IsSqueezedAnchor(w.Cells[i], fp) || (i > 0 && g.IsSqueezedAnchor(a, fp));
        }

        /// <summary>
        /// Fração do caminho no instante <paramref name="k"/> (0..1 do tempo). Sem aceleração/frenagem nas pontas
        /// que se ligam a outra andada: a velocidade passa de um tick para o outro sem parar (2026-12-03: "anda-para-
        /// anda-para"). Ponta livre = suave (parte/chega devagar); ponta ligada = termina/começa na velocidade média.
        /// </summary>
        public static float Ease(float k, bool easeIn, bool easeOut)
        {
            k = Mathf.Clamp01(k);
            if (easeIn && easeOut) return k * k * (3f - 2f * k);
            if (easeIn) return k * k * (2f - k);                      // parte devagar, chega na velocidade média
            if (easeOut) { float j = 1f - k; return 1f - j * j * (2f - j); }   // parte na velocidade média, chega devagar
            return k;
        }

        /// <summary>
        /// Um andarilho de <paramref name="from"/> a <paramref name="dest"/>. <paramref name="route"/> (âncoras sem a
        /// origem, com o destino; ver GridManager.GetRoute) = caminho real, desviando de obstáculos e altura; null =
        /// reta de LineCells (empurrão, Dash e chamadas antigas).
        /// </summary>
        public static Walker Make(Unit u, Vector2Int from, Vector2Int dest, IList<Vector2Int> route = null)
        {
            var cells = route != null && route.Count > 0 ? new List<Vector2Int>(route)
                      : from == dest ? new List<Vector2Int>() : LineCells(from, dest);
            return new Walker { U = u, From = from, Dest = dest, Cells = cells };
        }

        /// <summary>
        /// Anda todos juntos em <paramref name="total"/> segundos. Quem chama ESPERA terminar: enquanto o relógio
        /// anda, nenhuma outra regra pode ler os anchors (eles estão no meio do caminho).
        /// </summary>
        public static IEnumerator Run(List<Walker> walkers, float total, System.Func<Walker, Vector2Int, IEnumerator> beforeEnter = null)
        {
            var ws = new List<Walker>();
            foreach (var w in walkers)
                if (w != null && w.U != null && !w.U.IsDead && w.Cells != null && w.Cells.Count > 0) ws.Add(w);
            if (ws.Count == 0) yield break;

            int M = 0;
            foreach (var w in ws) M = Mathf.Max(M, w.Cells.Count);
            // O relógio é um só (a ordem dos sub-passos é a mesma em toda máquina), então a curva também: só acelera
            // do zero se NINGUÉM já vinha andando, e só freia se NINGUÉM anda de novo no tick seguinte.
            // Só liga se TODOS os que andam (menos empurrados e Salto) estão ligados: quem não está não pode acabar
            // a andada em velocidade cheia, e a mistura não vale o risco de um parar seco.
            int cand = 0, inCount = 0, outCount = 0;
            foreach (var w in ws) { if (w.AnchorOnly || w.Pushed) continue; cand++; if (w.ChainedIn) inCount++; if (w.ChainedOut) outCount++; }
            bool easeIn = !(cand > 0 && inCount == cand), easeOut = !(cand > 0 && outCount == cand);
            foreach (var w in ws) w.HoldPose = !easeOut && !w.AnchorOnly && !w.Pushed;
            foreach (var w in ws) BuildWarp(w);
            foreach (var w in ws) { w.U.anchor = w.From; w.Token = w.U.BeginWalk(w.Dest, w.AnchorOnly, w.ChainedIn, w.Pushed); if (w.Pushed) w.U.SetPushedVisual(true); }
            total = Mathf.Max(0.05f, total);

            float t = 0f;
            int step = 0;
            // Segue desenhando até o fim do TEMPO, mesmo depois do último sub-passo da regra: o último sub-passo
            // dispara na metade da última célula, e parar aí deixava o corpo parado até o fim do tick.
            while (step < M || t < total)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / total);
                float q = Ease(k, easeIn, easeOut);
                foreach (var w in ws)
                    if (!w.Ended && !w.AnchorOnly && w.U.WalkToken == w.Token)
                    {
                        float qp = Warp(w, q);
                        w.U.WalkPose(PoseOnPath(w, qp) + (w.Bump != null ? w.Bump(k) : Vector3.zero));
                        w.U.SetSqueezeVisual(OnSqueezedStretch(w, qp));
                    }

                // Sub-passos que o desenho já alcançou. Vários num quadro lento, sempre na mesma ordem.
                // O sub-passo s dispara quando o desenho passa da METADE do caminho até ele: o anchor fica a no
                // máximo meia célula do corpo, à frente ou atrás.
                while (step < M && (q * M >= step + 0.5f || k >= 1f))
                {
                    step++;
                    foreach (var w in ws)
                    {
                        if (w.Ended || w.Stopped || w.U == null || w.U.IsDead || w.U.WalkToken != w.Token) continue;
                        int n = w.Cells.Count;
                        int target = w.Cum != null ? Mathf.RoundToInt(Warp(w, step / (float)M) * n)
                                                   : (2 * step * n + M) / (2 * M);   // célula mais perto do desenho (≤ meia célula)
                        while (w.Done < target)
                        {
                            var next = w.Cells[w.Done];
                            if (beforeEnter != null)
                            {
                                yield return beforeEnter(w, next);   // relógio parado (reação, golpe)
                                if (w.U == null || w.U.IsDead || w.Stopped) break;
                            }
                            w.U.StepAnchor(next);
                            w.Done++;
                        }
                        if (w.Stopped || w.U == null || w.U.IsDead)
                        {
                            // Parou na borda: o corpo (no máximo uma célula à frente) volta para o anchor.
                            if (w.U != null) { w.U.EndWalk(w.AnchorOnly, false); w.U.SetSqueezeVisual(false); }
                            w.Ended = true;
                        }
                    }
                }
                if (step < M || t < total) yield return null;
            }
            foreach (var w in ws)
                if (!w.Ended && w.U != null) { w.U.EndWalk(w.AnchorOnly, w.HoldPose && !w.Stopped); w.Ended = true; }
            foreach (var w in ws) if (w.U != null) { w.U.SetSqueezeVisual(false); if (w.Pushed) w.U.SetPushedVisual(false); }
        }
    }
}
