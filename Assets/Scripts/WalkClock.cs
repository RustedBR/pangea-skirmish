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
        public bool HardStop;            // dash que bate em alguém: chega em velocidade cheia e para seco no contato
        internal bool HoldPose;          // terminou sem frear (o relógio decidiu): segura a pose da caminhada
        internal int Token;
        internal Vector3 Lead;           // quanto o corpo já estava adiantado ao ligar com a andada anterior
        internal float[] Cum;
        internal int[] Weight;           // peso inteiro de cada casa (vão = mais tempo): a ordem das casas sai daqui
        /// <summary>Espremer: segundos de cada célula do caminho (quem chama define); null = ritmo igual.</summary>
        public float[] SegTime;            // espremer: tempo acumulado (0..1) no fim de cada célula; null = ritmo igual
        internal bool Ended;
        internal System.Func<Vector2Int, bool> Tight;   // espremido nesta casa? Depende de onde a andada partiu: quem desce de um alto nunca está
        /// <summary>Segundos desta andada (2026-12-25): cada um anda no próprio ritmo. 0 = o tempo todo do relógio.</summary>
        public float Dur;
        internal int Ms;                 // duração em milésimos inteiros: decide a ORDEM das casas (igual em toda máquina)
        internal float Credit;           // tempo já andado ao ligar com a andada anterior
        /// <summary>A andada terminou sem frear: a próxima (se vier) continua na mesma velocidade.</summary>
        public bool Unbraked => HoldPose && !Stopped;
    }

    /// <summary>
    /// Anda unidades CÉLULA A CÉLULA com o anchor junto do corpo (2026-12-03, pedido do Marcus: "quero que o
    /// anchor ande junto com a representação para o player"). Cada corpo anda no PRÓPRIO ritmo (2026-12-25): antes todos
    /// chegavam juntos, e um soldado se espremendo punha os outros 42 em câmera lenta.
    /// A regra é uma lista de casas a entrar, em ordem fixa: a hora de cada casa em milésimos inteiros e, no empate, a ordem dos
    /// andarilhos (id). Só essa lista decide o resultado, nunca quadros ou tempo real: duas máquinas do lockstep fazem igual.
    /// O tempo só decide QUANDO a casa seguinte da lista acontece na tela: quando o desenho passa da metade do caminho até ela.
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

        /// <summary>Comprimento do caminho no mundo.</summary>
        private static float PathWorld(Walker w)
        {
            float l = 0f; var a = w.From;
            foreach (var c in w.Cells) { l += Vector3.Distance(w.U.WalkWorldOf(a), w.U.WalkWorldOf(c)); a = c; }
            return l;
        }

        /// <summary>
        /// Espremer: no trecho apertado o corpo leva SqueezeSlow vezes o tempo de uma célula normal (só desenho).
        /// Era 8 fixo: vão comprido virava andada de 15 s (issue #126, 2026-12-24). Agora vem do GameTuning.
        /// </summary>
        public static float SqueezeSlow => Mathf.Max(1f, Tuning.Get().squeezeWalkSlow);

        private static void BuildWarp(Walker w)
        {
            w.Cum = null; w.Weight = null;
            if (w.Pushed || w.AnchorOnly || w.U == null) return;
            var g = w.U.Grid; int fp = w.U.stats.Footprint;
            if (g == null || fp < 2 || !g.SqueezeOn) return;
            int n = w.Cells.Count; var tight = w.Tight = g.SqueezedOn(w.From, fp);
            if (w.SegTime != null && w.SegTime.Length == n)
            {   // tempos absolutos dados pela rodada (o tick extra gasto dentro do vão)
                float tot = 0f; foreach (var x in w.SegTime) tot += x;
                if (tot <= 0f) return;
                w.Weight = new int[n]; for (int i = 0; i < n; i++) w.Weight[i] = Mathf.Max(1, Mathf.RoundToInt(w.SegTime[i] * 1000f));
                w.Cum = new float[n + 1]; float run = 0f;
                for (int i = 0; i < n; i++) { run += w.SegTime[i]; w.Cum[i + 1] = run / tot; }
                return;
            }
            var wt = new float[n]; bool any = false; float sum = 0f;
            for (int i = 0; i < n; i++)
            {
                var a = i == 0 ? w.From : w.Cells[i - 1];
                bool sq = tight(w.Cells[i]) || (i > 0 && tight(a));
                wt[i] = sq ? SqueezeSlow : 1f; any |= sq; sum += wt[i];
            }
            if (!any) return;
            w.Weight = new int[n]; for (int i = 0; i < n; i++) w.Weight[i] = Mathf.RoundToInt(wt[i] * 1000f);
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
            if (w.Tight == null) return false;
            int n = w.Cells.Count;
            int i = Mathf.Min(n - 1, Mathf.FloorToInt(Mathf.Clamp01(q) * n));
            var a = i == 0 ? w.From : w.Cells[i - 1];
            return w.Tight(w.Cells[i]) || (i > 0 && w.Tight(a));
        }

        /// <summary>
        /// Fração do caminho no instante <paramref name="k"/> (0..1 do tempo). A velocidade é constante no meio; só acelera no começo e freia
        /// no fim, em <see cref="RampCells"/> casas (2026-12-24, Marcus: a andada de várias ações ficava estranha). Ponta ligada a outra
        /// andada não acelera nem freia: o corpo passa de uma ação para a outra na mesma velocidade.
        /// </summary>
        public static float Ease(float k, bool easeIn, bool easeOut, int cells)
        {
            k = Mathf.Clamp01(k);
            float r = Mathf.Clamp(RampCells / Mathf.Max(1, cells), 0.04f, 0.4f), a = easeIn ? r : 0f, b = easeOut ? r : 0f, v = 1f / (1f - 0.5f * (a + b));
            if (k < a) return v * k * k / (2f * a);
            if (k > 1f - b) { float j = 1f - k; return 1f - v * j * j / (2f * b); }
            return v * (k - 0.5f * a);
        }
        private const float RampCells = 1.5f;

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

        /// <summary>Quanto um andarilho ligado à ação seguinte pode andar mais devagar para chegar junto com o último, em vez de parar e esperar.</summary>
        private const int StretchPercent = 135;
        /// <summary>Chegou até este tempo (ms) antes do fim: segue sem frear para a ação seguinte.</summary>
        private const int LinkSlackMs = 150;

        /// <summary>
        /// As casas a entrar, em ordem: (hora em ms, andarilho, casa). Só inteiros. A hora é a do meio do caminho até a casa;
        /// num vão, a casa pesa mais (SegTime ou SqueezeSlow).
        /// </summary>
        public static List<(int at, int who, int cell)> Order(List<Walker> ws)
        {
            var ev = new List<(int at, int who, int cell)>();
            for (int i = 0; i < ws.Count; i++)
            {
                var w = ws[i]; int n = w.Cells.Count; long sum = 0, acc = 0;
                var wt = new int[n];
                for (int c = 0; c < n; c++)
                {
                    wt[c] = w.Cum == null || w.Weight == null ? 1000 : w.Weight[c];
                    sum += wt[c];
                }
                for (int c = 0; c < n; c++) { ev.Add(((int)(w.Ms * (2 * acc + wt[c]) / (2 * sum)), i, c)); acc += wt[c]; }
            }
            ev.Sort((a, b) => a.at != b.at ? a.at.CompareTo(b.at) : a.who != b.who ? a.who.CompareTo(b.who) : a.cell.CompareTo(b.cell));
            return ev;
        }

        /// <summary>Acerta o ritmo de cada um dentro de <paramref name="total"/> segundos: quem segue andando estica um pouco para chegar junto; quem sobra muito tempo freia e espera.</summary>
        public static void SetPace(List<Walker> ws, float total)
        {
            int all = Mathf.Max(50, Mathf.RoundToInt(total * 1000f));
            foreach (var w in ws)
            {
                w.Ms = w.Dur > 0f ? Mathf.Clamp(Mathf.RoundToInt(w.Dur * 1000f), 50, all) : all;
                if (w.ChainedOut && !w.Pushed && !w.AnchorOnly && (long)w.Ms * StretchPercent >= (long)all * 100) w.Ms = all;
                w.HoldPose = w.ChainedOut && !w.AnchorOnly && !w.Pushed && all - w.Ms <= LinkSlackMs;
            }
        }

        /// <summary>
        /// Anda todos, cada um no próprio ritmo (<see cref="Walker.Dur"/>), em até <paramref name="total"/> segundos. Quem chama ESPERA
        /// terminar: enquanto o relógio anda, nenhuma outra regra pode ler os anchors (eles estão no meio do caminho).
        /// </summary>
        public static IEnumerator Run(List<Walker> walkers, float total, System.Func<Walker, Vector2Int, IEnumerator> beforeEnter = null)
        {
            var ws = new List<Walker>();
            foreach (var w in walkers)
                if (w != null && w.U != null && !w.U.IsDead && w.Cells != null && w.Cells.Count > 0) ws.Add(w);
            if (ws.Count == 0) yield break;

            total = Mathf.Max(0.05f, total);
            foreach (var w in ws) BuildWarp(w);
            SetPace(ws, total);
            var order = Order(ws);
            foreach (var w in ws) { w.U.anchor = w.From; w.Token = w.U.BeginWalk(w.Dest, w.AnchorOnly, w.ChainedIn, w.Pushed); if (w.Pushed) w.U.SetPushedVisual(true); }

            // Quem já vinha andando seguiu em frente nos quadros entre uma ação e outra (Unit.Glide): retoma dali, sem voltar nem parar.
            foreach (var w in ws)
            {
                w.Lead = Vector3.zero; w.Credit = 0f;
                if (w.AnchorOnly || w.Pushed || !w.ChainedIn) continue;
                float T = w.Ms / 1000f;
                w.Lead = w.U.transform.position - w.U.WalkWorldOf(w.From);
                w.Credit = Mathf.Min(w.Lead.magnitude / Mathf.Max(0.01f, PathWorld(w) / T), Mathf.Min(0.2f, T * 0.4f));
                w.Lead -= PoseOnPath(w, PathAt(w, 0f)) - w.U.WalkWorldOf(w.From);
            }
            float t = 0f; int next = 0; bool first = true;
            while (true)
            {
                if (!first) t += Time.deltaTime;   // o quadro em que começa já foi andado pela ação anterior
                first = false;
                float blend = Mathf.Clamp01(1f - t / 0.15f);
                foreach (var w in ws)
                    if (!w.Ended && !w.AnchorOnly && w.U.WalkToken == w.Token)
                    {
                        float qp = PathAt(w, t);
                        w.U.WalkPose(PoseOnPath(w, qp) + w.Lead * blend + (w.Bump != null ? w.Bump(TimeAt(w, t)) : Vector3.zero));
                        w.U.SetSqueezeVisual(OnSqueezedStretch(w, qp));
                    }

                // Casas que o desenho já alcançou, sempre na ordem da lista (várias num quadro lento). A casa entra quando o desenho passa
                // da METADE do caminho até ela: o anchor fica a no máximo meia célula do corpo.
                while (next < order.Count)
                {
                    var (_, who, c) = order[next]; var w = ws[who];
                    bool gone = w.Ended || w.Stopped || w.U == null || w.U.IsDead || w.U.WalkToken != w.Token;
                    if (!gone && TimeAt(w, t) < 1f && PathAt(w, t) * w.Cells.Count < c + 0.5f) break;
                    next++;
                    if (!gone)
                    {
                        if (beforeEnter != null)
                        {   // relógio parado só se houver mesmo uma reação ou golpe: casa sem nada não gasta quadro (2026-12-25)
                            var gate = beforeEnter(w, w.Cells[c]);
                            while (gate != null && gate.MoveNext()) yield return gate.Current;
                        }
                        if (w.U != null && !w.U.IsDead && !w.Stopped) { w.U.StepAnchor(w.Cells[c]); w.Done = c + 1; }
                    }
                    if (!w.Ended && (w.Stopped || w.U == null || w.U.IsDead))
                    {
                        // Parou na borda: o corpo (no máximo uma célula à frente) volta para o anchor.
                        if (w.U != null) { w.U.EndWalk(w.AnchorOnly, false); w.U.SetSqueezeVisual(false); }
                        w.Ended = true;
                    }
                }
                // Quem chegou assenta na hora: segue para a próxima andada sem frear, ou para e respira enquanto os outros chegam.
                bool walking = next < order.Count;
                foreach (var w in ws)
                {
                    if (w.Ended) continue;
                    if (w.U == null) { w.Ended = true; continue; }
                    bool taken = w.U.IsDead || w.U.WalkToken != w.Token;   // morreu ou outro movimento assumiu o corpo: não espera as casas que faltam
                    if (TimeAt(w, t) < 1f || (w.Done < w.Cells.Count && !taken)) { walking |= !w.U.IsDead; continue; }
                    bool goesOn = w.HoldPose && !w.Stopped;
                    w.U.EndWalk(w.AnchorOnly, goesOn); w.Ended = true; w.U.SetSqueezeVisual(false); if (w.Pushed) w.U.SetPushedVisual(false);
                    if (goesOn && w.U.queue.Count > 0) w.U.Glide(w.U.queue[0].Dest, PathWorld(w) / (w.Ms / 1000f));
                }
                if (!walking) break;
                yield return null;
            }
            foreach (var w in ws) if (w.U != null) { if (!w.Ended) { w.U.EndWalk(w.AnchorOnly, false); w.Ended = true; } w.U.SetSqueezeVisual(false); if (w.Pushed) w.U.SetPushedVisual(false); }
        }

        /// <summary>Fração do TEMPO deste andarilho no instante <paramref name="t"/> do relógio.</summary>
        private static float TimeAt(Walker w, float t) => Mathf.Clamp01((t + w.Credit) / (w.Ms / 1000f));

        /// <summary>Fração do CAMINHO deste andarilho no instante <paramref name="t"/>: acelera e freia por conta própria; ponta ligada segue em velocidade cheia.</summary>
        private static float PathAt(Walker w, float t) => Warp(w, Ease(TimeAt(w, t), !w.ChainedIn, !w.HoldPose && !w.HardStop, w.Cells.Count));
    }
}
