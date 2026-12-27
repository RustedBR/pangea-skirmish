using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Coreografia das magias de água (2026-12-26, escolhas do Marcus). Jato d'água = a água gira em volta da mão ou da arma, aperta e sai num jato fino;
    /// com o incremento Onda ela se junta no peito do alvo e estoura. Bálsamo = fitas de água enrolam cada aliado e somem no corpo. Lama = batida no
    /// chão, a umidade corre até a área e o chão amolece. Maré mental = onda na cor de Mana que passa pelo alvo, agarra com chicotes e volta trazendo a
    /// Mana. Mesmo relógio e mesma malha das magias de fogo. Só desenho: nada aqui é lido pela regra.
    /// </summary>
    public sealed partial class DashFx
    {
        public static readonly Tone Sea = new Tone(new Color(0.10f, 0.45f, 0.93f), new Color(0.60f, 0.91f, 1f)), Bright = new Tone(new Color(0.28f, 0.74f, 1f), new Color(0.86f, 1f, 1f)),
            Mana = new Tone(new Color(0.33f, 0.37f, 1f), new Color(0.78f, 0.84f, 1f)), Mire = new Tone(new Color(0.25f, 0.155f, 0.085f), new Color(0.62f, 0.47f, 0.32f));

        /// <summary>Segundos a mais que a água leva juntando no peito do alvo antes de estourar (incremento Onda).</summary>
        public const float SurgeSeconds = 0.24f;
        private static float LengthOf(List<Vector3> p) { float l = 0f; for (int i = 1; i < p.Count; i++) l += (p[i] - p[i - 1]).magnitude; return l; }
        private readonly List<Vector3> _way = new List<Vector3>();
        /// <summary>Fita de água pelos pontos de <see cref="_way"/>.</summary>
        private void Flow(float width, float fade, float foam, Tone tone, float alpha, float seed, Vector3 fwd, float near = 0.4f, float tail = 0.35f, Fk kind = Fk.Stream) =>
            Streamer(_way, width, fade, foam, Mathf.Clamp(LengthOf(_way) / Mathf.Max(1e-3f, 2f * width), 1.5f, 26f), tone, alpha, seed, fwd, near, tail, kind);

        private Bit Pool(Vector3 at, Tone tone, float w0, float w1, float life, float alpha, float ripple = 1f, float wait = 0f)
        {
            var b = Put(Fk.Pool, Fl.Floor, at + Vector3.up * 0.05f, tone, w0, w1, life, wait); b.Flat = true; b.Heat = 1f; b.Asp = ripple; b.Alpha = alpha; b.FadeIn = 0.08f; b.Near = 0f; return b;
        }
        /// <summary>Coroa de respingo em pé: <paramref name="w"/> = meia largura, <paramref name="h"/> = altura, inclinada por <paramref name="turn"/>.</summary>
        private Bit Lap(Vector3 at, Tone tone, float w, float h, float turn, float life, float wait = 0f, float foam = 1f)
        {
            var b = Put(Fk.Splash, Fl.Front, at, tone, w * 0.55f, w, life, wait); b.H0 = h * 0.18f; b.H1 = h * 0.58f; b.Asp = 1f; b.Foot = true; b.Turn = turn; b.Heat = foam; b.Near = 0.7f; b.FadeIn = 0f; return b;
        }
        /// <summary>Estouro de água de frente para a câmera, mais comprido na direção do golpe.</summary>
        private Bit Splat(Vector3 at, Tone tone, Vector3 dir, float r, float life, float wait = 0f, float foam = 1f, float stretch = 1.25f)
        {
            Vector2 d = new Vector2(Vector3.Dot(dir, _right), Vector3.Dot(dir, _up)); var b = Put(Fk.Splash, Fl.Front, at + (_right * d.x + _up * d.y) * r * 0.22f, tone, r * 0.35f * stretch, r * stretch, life, wait); b.H0 = r * 0.35f; b.H1 = r; b.Asp = 0f; b.Heat = foam; b.Near = 1.1f; b.FadeIn = 0f; b.Turn = Mathf.Atan2(d.y, d.x); return b;
        }
        private Bit Dribble(Vector3 at, Vector3 vel, Tone tone, float w, float life, float fall, float wait = 0f) { var b = Spark(at, vel, tone, w, life, fall, wait, 0.9f); bool mud = tone.Outer.r > tone.Outer.b; b.Heat = mud ? 0f : 0.4f; if (mud) b.Core = Color.Lerp(tone.Outer, tone.Core, 0.45f); b.Stretch = 0.022f; return b; }

        /// <summary>Volta em hélice em torno da reta a→b: k = 0 em a, 1 em b.</summary>
        private static Vector3 Helix(Vector3 a, Vector3 b, float k, float angle, float radius)
        {
            Vector3 d = b - a, x = Vector3.Cross(d, Mathf.Abs(d.normalized.y) > 0.9f ? Vector3.right : Vector3.up).normalized, y = Vector3.Cross(d.normalized, x); return a + d * k + (x * Mathf.Cos(angle) + y * Mathf.Sin(angle)) * radius;
        }

        // ---------------------------------------------------------------- Jato d'água

        private bool StepJet(Cast c, float dt, Vector3 fwd)
        {
            const float Hold = 0.34f; float s = c.Size, t = c.T, go = FireLaunch(FireKind.Jet), touch = FireContact(FireKind.Jet) - 0.02f, hit = FireContact(FireKind.Jet) + (c.Extra > 0 ? SurgeSeconds : 0f); Vector3 hand = c.Hand();
            if (t < hit) c.At = c.Feet(); Vector3 chest = c.At + Vector3.up * c.Mass * 0.50f; var rod = c.Rod != null ? c.Rod() : (hand - (chest - hand).normalized * s * 0.35f, hand); float g = c.Grow;
            if (t < go)
            {   // a água nasce em volta do braço ou da arma, gira cada vez mais apertada e se junta na ponta
                float k = Ease01(t / go), late = Ease01((t - go * 0.70f) / (go * 0.30f)); Vector3 back = Vector3.Lerp(rod.Item1, rod.Item2, 0.15f), tip = rod.Item2 + (rod.Item2 - rod.Item1).normalized * s * 0.03f;
                for (int i = 0; i < 3; i++)
                {
                    _way.Clear(); float spin = t * 21f + i * 2.094f; const int M = 18;
                    for (int j = 0; j <= M; j++) { float u = j / (float)M, r = s * Mathf.Lerp(0.21f, 0.10f, k) * Mathf.Lerp(1f, 0.10f, u * u) * (1f - 0.55f * late); _way.Add(Helix(back, tip, Mathf.Lerp(0.55f * late, 1f, u), spin + u * 5.2f, r)); }
                    Flow(s * 0.034f * Mathf.Clamp01(k * 2.2f) * g, 0.10f, 0.9f, Sea, 1f, c.Seed + i * 1.7f, fwd, 0.25f, 0.20f);
                }
                float ball = s * g * (Mathf.Lerp(0.02f, 0.085f, k) - 0.028f * late); Glim(tip, s * 1.3f, 0.35f * k, Sea.Outer);
                Sheet(tip - fwd * 0.9f, _right * ball * 2.4f, _up * ball * 2.4f, Fk.Glow, 0f, 0f, 0.5f, 1f, Sea.Outer, Sea.Core, 0.30f * k + 0.45f * late); Sheet(tip - fwd * 1.0f, _right * ball, _up * ball, Fk.Drop, c.Seed, 0f, 0f, 1f, Sea.Outer, Sea.Core, 1f);
                if (c.Step == 0 && t > 0.02f) { c.Step = 1; Say("sfx_water_coil"); }
                if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.012f) { var d = Ball3() * s * Rnd(0.24f, 0.42f); Dribble(tip + d, -d / 0.15f, Sea, s * Rnd(0.006f, 0.012f), 0.13f, 0f).Drag = 0f; }
                return true;
            }
            Vector3 dir = (chest - hand).normalized;
            if (c.Step <= 1)
            {   // soltou
                c.Step = 2; Say("sfx_jet"); if (c.Homing) Escort(c.Head, s, 0.70f); Halo(hand, Bright, s * 0.36f * g, s * 0.12f, 0.14f, 0.8f, 0.8f); c.Next = 0f; Lamp(hand, s * 1.8f, 0.6f, 0.2f, Sea.Outer);
                Splat(hand, Sea, -dir, s * 0.17f * g, 0.22f, 0f, 1f, 1f);
                for (int i = 0; i < (Light ? 0 : 14); i++) Dribble(hand, (Ball3() - dir * 0.5f) * s * Rnd(0.8f, 1.8f), Sea, s * Rnd(0.007f, 0.014f), Rnd(0.2f, 0.4f), s * 5f);
            }
            float end = Mathf.Max(go + Hold, c.Extra > 0 ? hit - 0.03f : 0f), front = Mathf.Clamp01((t - go) / (touch - go)), rear = Mathf.Clamp01((t - end) / 0.11f);
            if (rear < 1f)
            {   // o jato: miolo branco, duas voltas finas em torno e gotas que escapam
                Vector3 a = Vector3.Lerp(hand, chest, rear), b = c.Way0(hand, chest, front); c.Lead(b); float thin = 1f - 0.6f * rear, shake = Mathf.Sin(t * 90f) * 0.04f;
                _way.Clear(); for (int j = 0; j <= 14; j++) { float u = j / 14f; _way.Add((c.Bent ? c.Way0(hand, chest, Mathf.Lerp(rear, front, u)) : Vector3.Lerp(a, b, u)) + _up * Mathf.Sin(u * 11f - t * 46f) * s * 0.006f); }
                if (LengthOf(_way) > 0.02f)
                {
                    Flow(s * (0.052f + 0.004f * shake) * g * thin, rear * 0.5f, 1f, Sea, 1f, c.Seed, fwd, 0.5f, 0.55f); Flow(s * 0.022f * g * thin, rear * 0.5f, 0.2f, new Tone(Bright.Core, Color.white), 1f, c.Seed + 4f, fwd, 0.62f, 0.7f);
                    if (!c.Bent) for (int i = 0; i < 2; i++) { _way.Clear(); for (int j = 0; j <= 26; j++) { float u = j / 26f; _way.Add(Helix(a, b, u, u * (b - a).magnitude / s * 7.5f - t * 34f + i * 3.14f, s * 0.062f * g * Mathf.Clamp01(u * 5f))); } Flow(s * 0.013f * g, rear, 0.6f, Bright, 0.9f, c.Seed + 7f + i, fwd, 0.4f, 0.5f); }
                }
                Glim(b, s * 1.4f, 0.35f, Sea.Outer); if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.010f) { var p = Vector3.Lerp(a, b, Rnd(0f, 1f)); Dribble(p, (dir * 1.4f + Ball3() * 0.7f) * s, Sea, s * Rnd(0.005f, 0.011f), Rnd(0.16f, 0.34f), s * 3.2f); }
            }
            if (t >= touch && c.Step == 2) { c.Step = 3; c.PathAge = 0f; if (c.Extra <= 0) { c.Landed = true; Drench(c.At, dir, c.Mass * g, c.Mass); } else { Say("sfx_water_gather"); Crown(chest, dir, c.Mass * 0.7f, 5); } }
            if (c.Step == 3 && rear <= 0f && !Light)
            {   // enquanto o jato dura, a água abre em leque no ponto da batida
                for (c.PathAge -= dt; c.PathAge <= 0f; c.PathAge += 0.045f)
                {
                    float m = c.Mass * g; Splat(chest + Ball3() * m * 0.03f, Sea, dir + _up * Rnd(-0.6f, 0.6f), m * Rnd(0.17f, 0.25f), Rnd(0.14f, 0.20f));
                    for (int i = 0; i < 2; i++) Dribble(chest, (-dir * Rnd(0.2f, 1.2f) + Ball3() * 1.1f + Vector3.up * 0.5f) * m, Sea, m * Rnd(0.008f, 0.016f), Rnd(0.3f, 0.6f), m * 4.6f);
                }
            }
            if (c.Extra > 0 && t >= touch && t < hit)
            {   // Onda: a água não escorre, fica presa e incha numa bola que treme
                float k = Mathf.Clamp01((t - touch) / (hit - touch)), m = c.Mass * g, r = m * Mathf.Lerp(0.10f, 0.33f + 0.05f * c.Extra, Ease01(k)) * (1f + 0.05f * Mathf.Sin(t * 70f) * k); Vector3 p = chest - dir * m * 0.04f;
                Sheet(p - fwd * 1.1f, _right * r * 1.7f, _up * r * 1.7f, Fk.Glow, 0f, 0f, 0.3f, 1f, Sea.Outer, Sea.Core, 0.35f + 0.4f * k); Sheet(p - fwd * 1.2f, _right * r, _up * r, Fk.Drop, c.Seed + 2f, 0f, 0f, 1f, Sea.Outer, Sea.Core, 0.88f); Glim(p, m * 1.8f, 0.5f * k, Sea.Outer);
                for (int i = 0; i < 3; i++) { _way.Clear(); for (int j = 0; j <= 14; j++) { float u = j / 14f, an = u * 3.4f + t * 17f + i * 2.094f; var d = (_right * Mathf.Cos(an) + _up * Mathf.Sin(an) * Mathf.Cos(i * 1.1f) - fwd * Mathf.Sin(an) * Mathf.Sin(i * 1.1f)) * r * 1.12f; _way.Add(p + d); } Flow(m * 0.028f, 0.05f, 1f, Bright, 0.95f, c.Seed + i, fwd, 1.5f, 0.1f); }
            }
            if (c.Extra > 0 && c.Step == 3 && t >= hit) { c.Step = 4; c.Landed = true; Billow(c.At, dir, c.Mass * g, c.Extra, c.Mass); }
            return t < end + 0.14f || t < hit + 0.05f;
        }

        /// <summary>O estouro da batida: um borrão grande na direção do golpe e dois menores por cima.</summary>
        private void Crown(Vector3 at, Vector3 dir, float s, int n)
        {
            Splat(at, Sea, dir, s * 0.42f, 0.42f); if (n > 6) { Splat(at, Bright, dir, s * 0.28f, 0.30f, 0.03f, 1f, 1.1f).Near = 1.4f; Splat(at - dir * s * 0.05f, Sea, -dir, s * 0.30f, 0.34f, 0.05f, 1f, 1.0f).Near = 0.9f; }
        }

        /// <summary>O jato bateu: estouro de respingos, gotas e a poça nos pés.</summary>
        public void Drench(Vector3 feet, Vector3 dir, float s, float body)
        {
            Say("sfx_splash"); Vector3 chest = feet + Vector3.up * body * 0.50f; Lamp(chest - Vector3.forward * s * 0.4f, s * 2.4f, 0.8f, 0.30f, new Color(0.35f, 0.70f, 1f)); Crown(chest, dir, s, Light ? 4 : 12);
            _puffs.Add(new Puff { Pos = chest, R0 = s * 0.10f, R1 = s * 0.36f, Life = 0.10f, Alpha = 0.95f, Color = Foam, Seed = Rnd(0f, 6.28f), Star = true }); Pool(feet, Sea, s * 0.16f, s * 0.56f, 2.0f, 0.75f, 0.7f, 0.10f);
            for (int i = 0; i < (Light ? 6 : 34); i++) { var d = Ball3() + dir * 0.45f + Vector3.up * 0.4f; Dribble(chest, d * s * Rnd(0.8f, 2.3f), i % 3 == 0 ? Bright : Sea, s * Rnd(0.008f, 0.020f), Rnd(0.35f, 0.80f), s * 5.6f, Rnd(0f, 0.03f)); }
            if (Light) return; Ground(feet, s, 0.12f, 0.95f, 0.06f, 0.40f, 0.10f, Shallow, 0.8f, 0.05f); Halo(chest, Bright, s * 0.7f, s * 1.0f, 0.18f, 0.55f, 0.6f);
            Lap(feet + Vector3.forward * s * 0.06f, Sea, s * 0.36f, s * 0.24f, 0f, 0.36f, 0.09f).Near = 0f; Lap(feet - Vector3.forward * s * 0.10f, Sea, s * 0.30f, s * 0.17f, 0f, 0.34f, 0.12f);
            for (int i = 0; i < 6; i++) Smog(chest + Ball3() * s * 0.15f, (Ball3() * 0.8f + Vector3.up * 0.3f) * s, new Tone(Shallow, Foam), s * 0.10f, s * Rnd(0.22f, 0.32f), Rnd(0.35f, 0.6f), 0.35f);
        }

        /// <summary>Onda: a bola presa no peito estoura e joga o alvo para trás.</summary>
        public void Billow(Vector3 feet, Vector3 dir, float s, int level, float body)
        {
            Say("sfx_water_burst"); float z = 1f + 0.18f * level; Vector3 chest = feet + Vector3.up * body * 0.50f; dir.y = 0f; dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward; Lamp(chest - Vector3.forward * s * 0.4f, s * 3.2f * z, 1.1f, 0.40f, new Color(0.40f, 0.75f, 1f));
            Crown(chest, dir, s * 1.75f * z, Light ? 6 : 16); Crown(chest + Vector3.up * s * 0.05f, dir, s * 1.1f * z, Light ? 0 : 9); var sh = Put(Fk.Shell, Fl.Light, chest, Bright, s * 0.32f, s * 1.10f * z, 0.24f); sh.Near = 2.5f; sh.Alpha = 0.9f; sh.FadeIn = 0f;
            _puffs.Add(new Puff { Pos = chest, R0 = s * 0.20f, R1 = s * 0.66f * z, Life = 0.12f, Alpha = 1f, Color = Foam, Seed = Rnd(0f, 6.28f), Star = true }); Pool(feet + dir * s * 0.15f, Sea, s * 0.25f, s * 0.82f * z, 1.9f, 0.85f, 0.7f); Ground(feet, s * z, 0.15f, 1.45f, 0.10f, 0.42f, 0f, Foam, 0.9f, 0.06f);
            for (int i = 0; i < (Light ? 8 : 60); i++) { var d = Ball3() + dir * 0.9f + Vector3.up * 0.35f; Dribble(chest, d * s * Rnd(1.2f, 3.4f) * z, i % 3 == 0 ? Bright : Sea, s * Rnd(0.009f, 0.024f), Rnd(0.35f, 0.90f), s * 5.8f); }
            if (Light) return; Halo(chest, Bright, s * 1.1f, s * 1.7f * z, 0.22f, 0.8f, 0.8f);
            Lap(feet + Vector3.forward * s * 0.12f, Sea, s * 0.72f * z, s * 0.46f * z, 0f, 0.46f).Near = -0.4f; Lap(feet - Vector3.forward * s * 0.16f, Sea, s * 0.62f * z, s * 0.30f * z, 0f, 0.42f, 0.04f);
            for (int i = 0; i < 10; i++) Smog(chest + Ball3() * s * 0.2f, (Ball3() * 1.6f + dir * 0.8f) * s, new Tone(Shallow, Foam), s * 0.12f, s * Rnd(0.24f, 0.36f) * z, Rnd(0.30f, 0.50f), 0.40f);
        }

        // ---------------------------------------------------------------- Bálsamo: água que envolve

        private bool StepCure(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T, go = FireLaunch(FireKind.Cure), hit = FireContact(FireKind.Cure); Vector3 hand = c.Hand(); if (t < hit) c.At = c.Feet(); float g = c.Grow;
            if (t < go + 0.10f)
            {   // uma esfera de água clara cresce na mão, com duas fitas girando
                float k = Ease01(t / go), r = s * 0.105f * k * g * (1f - Ease01((t - go) / 0.10f)); Vector3 p = hand + Vector3.up * s * 0.05f; if (c.Step == 0 && t > 0.02f) { c.Step = 1; Say("sfx_balm_gather"); }
                Sheet(p - fwd * 0.9f, _right * r * 3.2f, _up * r * 3.2f, Fk.Glow, 0f, 0f, 0.5f, 1f, Bright.Outer, Bright.Core, 0.60f); Sheet(p - fwd * 1.0f, _right * r, _up * r, Fk.Drop, c.Seed, 0f, 0f, 1f, Bright.Outer, Bright.Core, 0.95f); Glim(p, s * 1.6f, 0.55f * k, Bright.Outer);
                for (int i = 0; i < 2; i++) { _way.Clear(); for (int j = 0; j <= 16; j++) { float u = j / 16f, a = u * 4.4f + t * 13f + i * 3.14f; _way.Add(p + (_right * Mathf.Cos(a) + _up * Mathf.Sin(a) * 0.45f - fwd * Mathf.Sin(a) * 0.9f) * r * (1.55f + 0.5f * i)); } Flow(s * 0.018f * k, 0.08f, 0.7f, Bright, 1f, c.Seed + i, fwd, 0.9f, 0.1f); }
                if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.018f) { var d = Ball3() * s * Rnd(0.20f, 0.36f); Dribble(p + d, -d / 0.20f, Bright, s * Rnd(0.006f, 0.011f), 0.17f, 0f).Drag = 0f; }
            }
            if (t < go) return true;
            if (c.Step <= 1)
            {
                c.Step = 2; c.From = hand + Vector3.up * s * 0.05f; Say("sfx_balm_flow"); float R = Mathf.Max(s * 0.40f, c.Reach * 1.30f); var pool = Pool(c.At, Bright, R * 0.3f, R, 1.5f, 0.55f, 1.2f, 0.10f); pool.FadeIn = 0.15f; Ground(c.At, R, 0.3f, 1.05f, 0.05f, 0.5f, 0.10f, Bright.Core, 0.7f, 0.04f);
            }
            int n = c.Folk != null ? c.Folk.Count : 0; float z = (t - go) / (hit - go);
            for (int f = 0; f < n; f++)
            {   // duas fitas por aliado: voam em arco até os pés e sobem enrolando até sumir no peito
                var (feet, mass) = (c.Folk[f].Item1(), c.Folk[f].Item2); float sway = f % 2 == 0 ? 1f : -1f;
                for (int i = 0; i < 2; i++)
                {
                    float head = Mathf.Clamp01(Ease01(z * 0.92f + 0.04f)), tail = Mathf.Clamp01(z * 1.05f - 0.42f), gone = Mathf.Clamp01((z - 1f) / 0.22f); tail = Mathf.Max(tail, gone); if (tail >= 0.995f) continue; _way.Clear();
                    for (int j = 0; j <= 30; j++) _way.Add(Swathe(c.From, feet, mass, Mathf.Lerp(tail, head, j / 30f), i, sway, t, gone));
                    Flow(mass * 0.054f * (1f - 0.5f * gone), gone * 0.7f, 0.65f, Bright, 1f, c.Seed + i * 2.3f + f, fwd, 0.35f, 0.15f); var tip = _way[30]; Sheet(tip - fwd * 0.9f, _right * mass * 0.10f, _up * mass * 0.10f, Fk.Glow, 0f, 0f, 0.9f, 1f, Bright.Outer, Bright.Core, 0.75f * (1f - gone));
                    if (!Light && z > 0.35f && z < 1f && Rnd(0f, 1f) < dt * 7f) Plus(tip, mass * Rnd(0.022f, 0.036f), mass * 0.30f, 0.6f);
                    if (!Light && Rnd(0f, 1f) < dt * 70f) Spark(tip + Ball3() * mass * 0.03f, Ball3() * mass * 0.25f, Bright, mass * Rnd(0.006f, 0.012f), Rnd(0.3f, 0.6f), -mass * 0.25f);
                }
                if (z > 0.3f) Glim(feet + Vector3.up * mass * 0.5f, mass * 1.7f, 0.55f * Mathf.Clamp01(z), Bright.Outer);
            }
            if (c.Step == 2 && t >= hit) { c.Step = 3; c.Landed = true; Say("sfx_balm", 0.8f); for (int f = 0; f < n; f++) Soothe(c.Folk[f].Item1(), c.Folk[f].Item2); Bless(c.At, s, Mathf.Max(s * 0.30f, c.Reach)); }
            return t < hit + 0.24f;
        }

        /// <summary>O caminho de uma fita do Bálsamo: q 0..0,34 voa da mão aos pés; depois sobe em volta do corpo, apertando.</summary>
        private static Vector3 Swathe(Vector3 from, Vector3 feet, float s, float q, int i, float sway, float t, float sink)
        {
            const float Fly = 0.34f; float h = Mathf.Clamp01((q - Fly) / (1f - Fly)), a = (i * 3.14f + h * 11.5f + t * 2.4f) * sway, r = s * Mathf.Lerp(0.25f, 0.13f, h * h) * (1f - 0.9f * sink); var coil = feet + new Vector3(Mathf.Cos(a) * r, s * Mathf.Lerp(0.05f, 0.72f, h), Mathf.Sin(a) * r);
            if (q >= Fly) return coil; float k = q / Fly, e = Ease01(k); Vector3 d = feet - from, side = Vector3.Cross(Vector3.up, d).normalized; return Vector3.Lerp(from, coil, e) + (Vector3.up * (0.30f + 0.10f * i) + side * sway * (i == 0 ? 0.28f : -0.20f)) * s * Mathf.Sin(k * 3.1416f);
        }

        /// <summary>Cruz de cura que sobe balançando (pedido do Marcus no piloto).</summary>
        private void Plus(Vector3 at, float r, float rise, float life, float wait = 0f)
        {
            var b = Put(Fk.Cross, Fl.Light, at, Bright, r, r * 0.92f, life, wait); b.Vel = Vector3.up * rise + _right * rise * Rnd(-0.22f, 0.22f); b.Drag = 0.8f; b.FadeIn = 0f; b.Near = 1.6f; b.Turn = Rnd(-0.12f, 0.12f);
        }

        /// <summary>A área inteira responde: gotas de luz e cruzes pequenas espalhadas pelo chão, tantas quanto o tamanho dela.</summary>
        private void Bless(Vector3 feet, float s, float R)
        {
            if (Light) return; float many = Mathf.Clamp(R / (s * 0.29f), 0.6f, 4f); Ground(feet, R, 0.35f, 1.35f, 0.045f, 0.55f, 0f, Bright.Core, 0.55f, 0.03f);
            for (int i = 0; i < 9f * many * many; i++) { Vector3 p = feet + Vector3.right * Rnd(-1.2f, 1.2f) * R + Vector3.forward * Rnd(-1.2f, 1.2f) * R; if (i % 3 == 0) Plus(p + Vector3.up * s * Rnd(0.03f, 0.15f), s * Rnd(0.024f, 0.040f), s * Rnd(0.22f, 0.45f), Rnd(0.7f, 1.2f), Rnd(0f, 0.45f)); else Spark(p, Vector3.up * s * Rnd(0.25f, 0.6f), Bright, s * Rnd(0.006f, 0.012f), Rnd(0.5f, 1.0f), -s * 0.15f, Rnd(0f, 0.4f), 0.5f); }
        }

        /// <summary>A água entrou no corpo: luz que sobe, gotas claras e um anel calmo no chão.</summary>
        public void Soothe(Vector3 feet, float s)
        {
            Vector3 chest = feet + Vector3.up * s * 0.50f; Lamp(chest - Vector3.forward * s * 0.4f, s * 2.4f, 1.0f, 0.65f, Bright.Outer); Halo(chest, Bright, s * 0.55f, s * 0.95f, 0.45f, 0.75f, 0.7f); Ground(feet, s, 0.10f, 0.70f, 0.05f, 0.50f, 0f, Bright.Core, 0.8f, 0.03f);
            for (int i = 0; i < (Light ? 4 : 26); i++) { float a = Rnd(0f, 6.28f), r = Rnd(0.06f, 0.28f); Spark(feet + Flat3(a) * s * r + Vector3.up * s * Rnd(0.02f, 0.6f), Vector3.up * s * Rnd(0.35f, 0.95f), Bright, s * Rnd(0.007f, 0.015f), Rnd(0.5f, 1.1f), -s * 0.2f, Rnd(0f, 0.25f), 0.6f); }
            if (Light) { Plus(chest + Vector3.up * s * 0.35f, s * 0.06f, s * 0.3f, 0.8f); return; }
            Lap(feet - Vector3.forward * s * 0.08f, Bright, s * 0.30f, s * 0.17f, 0f, 0.46f); Plus(chest + Vector3.up * s * 0.30f, s * 0.105f, s * 0.42f, 1.15f);
            for (int i = 0; i < 11; i++) { float a = 6.2832f * (i + Rnd(-0.3f, 0.3f)) / 11f; Plus(feet + Flat3(a) * s * Rnd(0.14f, 0.32f) + Vector3.up * s * Rnd(0.05f, 0.70f), s * Rnd(0.030f, 0.062f), s * Rnd(0.30f, 0.62f), Rnd(0.75f, 1.25f), 0.03f + 0.055f * i); }
        }

        // ---------------------------------------------------------------- Lama: pântano que engole

        private bool StepMire(Cast c, float dt, Vector3 fwd)
        {
            const float Reached = 0.60f; float s = c.Size, t = c.T, go = FireLaunch(FireKind.Mire), hit = FireContact(FireKind.Mire), g = c.Grow; Vector3 hand = c.Hand(); if (t < hit) c.At = c.Feet(); float floor = c.Owner is Component o ? o.transform.position.y : c.At.y;
            if (t < go)
            {   // a umidade sobe do chão em gotas e gruda na mão ou na arma
                float k = Ease01(t / go); if (c.Step == 0 && t > 0.03f) { c.Step = 1; Say("sfx_mud_gather"); } var rod = c.Rod != null ? c.Rod() : (hand, hand);
                for (int i = 0; i < 2; i++) { _way.Clear(); for (int j = 0; j <= 14; j++) { float u = j / 14f; _way.Add(Helix(Vector3.Lerp(rod.Item1, rod.Item2, 0.4f), rod.Item2, u, u * 6f - t * 15f + i * 3.14f, s * 0.055f * (1f - 0.4f * u))); } Flow(s * 0.028f * k, 0.12f, 0.15f, Mire, 1f, c.Seed + i, fwd, 0.2f, 0.3f); }
                if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.014f) { Vector3 p = new Vector3(hand.x, floor, hand.z) + Flat3(Rnd(0f, 6.28f)) * s * Rnd(0.10f, 0.50f), d = hand - p; Dribble(p, d / 0.20f, Muddy(c) ? Mire : Sea, s * Rnd(0.008f, 0.016f), 0.18f, 0f).Drag = 0f; }
                return true;
            }
            Vector3 mark = new Vector3(hand.x, floor, hand.z);
            if (c.Step <= 1)
            {   // bateu: anel, respingo de barro e o chão afunda ali
                c.Step = 2; c.From = c.Last = mark; c.PathAge = 0f; Say("sfx_mud_slam"); Ground(mark, s, 0.08f, 0.90f, 0.08f, 0.30f, 0f, Mire.Core, 0.85f, 0.10f); Pool(mark, Mire, s * 0.12f, s * 0.34f * g, 1.7f, 0.95f, 0.5f);
                Lap(mark + Vector3.forward * s * 0.05f, Mire, s * 0.36f, s * 0.38f, 0f, 0.42f, 0f, 0.6f).Near = 0f; Lap(mark - Vector3.forward * s * 0.07f, Mire, s * 0.30f, s * 0.24f, 0f, 0.36f, 0.02f, 0.6f);
                for (int i = 0; i < (Light ? 3 : 18); i++) { var d = Ball3(); d.y = Mathf.Abs(d.y) + 0.5f; Dribble(mark, d * s * Rnd(0.8f, 2.0f), Mire, s * Rnd(0.010f, 0.024f), Rnd(0.35f, 0.6f), s * 6f); }
                for (int i = 0; i < 10; i++) { var d = Flat3(6.2832f * i / 10f); Add(mark + d * s * 0.15f, (d * Rnd(1.2f, 2.2f) + Vector3.up * 0.3f) * s, s * 0.03f, s * Rnd(0.06f, 0.10f), Rnd(0.3f, 0.5f), 0.35f, Dust * 0.7f, 0f); }
            }
            if (t < hit + 0.02f)
            {   // o risco molhado corre pelo chão, serpenteando, com barro pulando na ponta
                float k = Mathf.Clamp01((t - go) / (Reached - go)); Vector3 d = c.At - c.From; d.y = 0f; var side = Vector3.Cross(Vector3.up, d).normalized; float len = d.magnitude; Vector3 P(float q) => Vector3.Lerp(c.From, c.At, q) + side * Mathf.Sin(q * 9f + c.Seed) * Mathf.Min(len * 0.05f, s * 0.12f) * Mathf.Sin(q * 3.1416f);
                float e = k * k * (1.6f - 0.6f * k); _way.Clear(); for (int j = 0; j <= 20; j++) _way.Add(P(e * j / 20f) + Vector3.up * 0.06f); if (len * e > 0.05f) Streamer(_way, s * 0.12f * g, 0f, 0.35f, Mathf.Clamp(len * e / (s * 0.24f), 1.5f, 20f), Mire, 1f, c.Seed, fwd, 0f, 0.8f, Fk.Stream, true);
                Vector3 head = P(e); if (!Light && k < 1f) for (c.PathAge -= dt; c.PathAge <= 0f; c.PathAge += 0.040f)
                {
                    Pool(P(e), Mire, s * 0.12f, s * Rnd(0.17f, 0.22f) * g, 1.5f, 0.9f, 0f); Lap(head, Mire, s * 0.19f * g, s * Rnd(0.20f, 0.28f) * g, Rnd(-0.3f, 0.3f), 0.26f, 0f, 0.6f);
                    for (int i = 0; i < 2; i++) Dribble(head, (Vector3.up * Rnd(0.8f, 1.8f) + Ball3() * 0.5f) * s, Mire, s * Rnd(0.008f, 0.018f), Rnd(0.25f, 0.45f), s * 6f);
                }
                if (k < 1f) c.Lead(head);
            }
            if (c.Step == 2 && t >= hit) { c.Step = 3; c.Landed = true; Sink(c.At, s, c.Reach); return false; }
            return true;
        }
        private static bool Muddy(Cast c) => Mathf.Repeat(c.T * 71f, 2f) > 0.6f;

        /// <summary>A lama sobe pelas pernas de quem está nela: duas voltas grossas que escorregam devagar.</summary>
        private void Clutch(Vector3 feet, float s, float strength, float seed, Vector3 fwd)
        {
            for (int j = 0; j < 3; j++)
            {
                float t = _fireClock, top = s * (0.27f + 0.03f * Mathf.Sin(t * 1.7f + j * 2f)) * strength; _way.Clear();
                for (int q = 0; q <= 16; q++) { float u = q / 16f, a = j * 2.094f + seed + u * 3.6f + t * 0.55f, r = s * Mathf.Lerp(0.165f, 0.085f, u); _way.Add(feet + new Vector3(Mathf.Cos(a) * r, top * u * u + 0.05f, Mathf.Sin(a) * r)); }
                Flow(s * 0.048f * strength, 0f, 0.7f, Mire, 1f, seed + j * 1.9f, fwd, 0.10f, 1.5f);
            }
        }

        /// <summary>O chão cedeu: barro espirra em volta da área e bolhas grandes sobem.</summary>
        public void Sink(Vector3 feet, float s, float area)
        {
            Say("sfx_mud"); float R = s * 0.16f + area * 1.10f; Ground(feet, R, 0.2f, 1.6f, 0.10f, 0.42f, 0f, Mire.Core, 0.8f, 0.09f); Lap(feet + Vector3.forward * R * 0.45f, Mire, R * 1.05f, s * 0.44f, 0f, 0.58f, 0f, 0.6f).Near = -0.6f; Lap(feet - Vector3.forward * R * 0.45f, Mire, R * 0.95f, s * 0.27f, 0f, 0.50f, 0.03f, 0.6f);
            for (int i = 0; i < (Light ? 0 : 5); i++) { float a = 6.2832f * (i + 0.3f) / 5f; Lap(feet + Flat3(a) * R * 0.75f, Mire, s * 0.17f, s * Rnd(0.18f, 0.28f), Mathf.Cos(a) * -0.5f, 0.42f, 0.05f + 0.03f * i, 0.6f); }
            for (int i = 0; i < (Light ? 4 : 30); i++) { var d = Ball3(); d.y = Mathf.Abs(d.y) + 0.6f; Dribble(feet + new Vector3(d.x, 0f, d.z) * R * 0.5f, new Vector3(d.x * 1.5f * R, d.y * 1.9f * s, d.z * 1.5f * R), Mire, s * Rnd(0.010f, 0.026f), Rnd(0.40f, 0.75f), s * 6.4f, Rnd(0f, 0.08f)); }
            for (int i = 0; i < (Light ? 1 : 6); i++) Boil(feet + Flat3(Rnd(0f, 6.28f)) * R * Rnd(0f, 0.75f), s * Rnd(0.07f, 0.13f), Rnd(0.10f, 0.45f));
        }
        private Bit Boil(Vector3 at, float r, float wait = 0f) { var b = Put(Fk.Bubble, Fl.Back, at + Vector3.up * r * 0.30f, Mire, r * 0.25f, r, Rnd(0.55f, 0.95f), wait); b.Near = 0.1f; return b; }

        // ---------------------------------------------------------------- Maré mental: onda de Mana com chicotes

        private const int Whips = 5;
        private bool StepTide(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T, go = FireLaunch(FireKind.Tide), hit = FireContact(FireKind.Tide), g = c.Grow, Back = c.Extra > 0 ? 0.92f : hit + 0.14f, Home = c.Extra > 0 ? 1.20f : hit + 0.42f; Vector3 hand = c.Hand(); if (t < hit + 0.1f) c.At = c.Feet(); Vector3 chest = c.At + Vector3.up * c.Mass * 0.48f;
            if (t < go)
            {   // a Mana de quem conjura se junta na ponta e a onda se arma atrás dela
                float k = Ease01(t / go); if (c.Step == 0 && t > 0.03f) { c.Step = 1; Say("sfx_tide_gather"); } var rod = c.Rod != null ? c.Rod() : (hand, hand);
                Sheet(hand - fwd * 0.9f, _right * s * 0.26f * k, _up * s * 0.26f * k, Fk.Glow, 0f, 0f, 0.7f, 1f, Mana.Outer, Mana.Core, 0.75f * k); Glim(hand, s * 1.7f, 0.6f * k, Mana.Outer);
                for (int i = 0; i < 3; i++) { _way.Clear(); for (int j = 0; j <= 16; j++) { float u = j / 16f; _way.Add(Helix(rod.Item1, rod.Item2, 0.25f + 0.75f * u, u * 5.5f + t * 14f + i * 2.094f, s * Mathf.Lerp(0.16f, 0.05f, u) * (1.15f - 0.4f * k))); } Flow(s * 0.024f * k, 0.10f, 0.4f, Mana, 1f, c.Seed + i, fwd, 0.3f, 0.2f, Fk.Whip); }
                return true;
            }
            if (c.Step <= 1) { c.Step = 2; Say("sfx_tide"); Halo(hand, Mana, s * 0.55f, s * 0.2f, 0.18f, 0.9f, 1f); Lamp(hand, s * 2.2f, 0.9f, 0.25f, Mana.Outer); }
            // u1 = até onde a ponta foi (1 = chegou ao corpo, 2 = deu a volta); u0 = de onde a cauda sai
            float reach = t < hit ? Mathf.Lerp(0f, 2f, Mathf.Pow(Mathf.Clamp01((t - go) / (hit - go)), 0.8f)) : t < Back ? 2f : Mathf.Lerp(2f, 0f, Ease01((t - Back) / (Home - Back))), grab = Ease01((t - hit + 0.08f) / 0.12f), pull = t >= hit ? 1f : 0f;
            {   // a língua da maré, rente ao chão: vai com a onda, fica um instante embaixo do alvo e recua até quem conjura
                Vector3 a = new Vector3(hand.x, c.At.y + 0.07f, hand.z), b = c.At + Vector3.up * 0.07f, d = b - a; float far = 1f + s * 0.34f / Mathf.Max(0.1f, d.magnitude), h1 = t < hit ? far * Ease01((t - go) / (hit - 0.03f - go)) : t < Back - 0.12f ? far : far * (1f - Ease01((t - Back + 0.12f) / (Home - Back + 0.06f))), h0 = t < hit ? 0f : h1 * 0.55f * Ease01((t - hit) / 0.35f);
                if (t > Back - 0.12f) h0 = Mathf.Min(h0, h1 - 0.02f); var side = Vector3.Cross(Vector3.up, d).normalized;
                for (int i = 0; i < (Light ? 1 : 6); i++)
                {   // várias línguas trançadas, cada uma no seu passo: água correndo, não uma faixa só
                    float off = (i - 2.5f) * 0.085f * s * g, ahead = 1f - 0.05f * ((i * 7) % 4), w = s * g * (i % 2 == 0 ? 0.090f : 0.062f); _way.Clear();
                    for (int j = 0; j <= 18; j++) { float q = Mathf.Lerp(Mathf.Max(0f, h0), h1 * ahead, j / 18f), open = Mathf.Clamp01(q * 2.2f); _way.Add(Vector3.LerpUnclamped(a, b, q) + side * (off * open + Mathf.Sin(q * 8f + t * 7f + i * 1.7f) * s * 0.045f * open) + Vector3.up * 0.01f * i); }
                    if (LengthOf(_way) > s * 0.08f) Streamer(_way, w, 0.12f, 1f, Mathf.Clamp(LengthOf(_way) / (2f * w), 1.2f, 18f), i % 3 == 2 ? new Tone(Mana.Core, Color.white) : Mana, i % 2 == 0 ? 0.9f : 0.75f, c.Seed + 11f + i * 2.1f, fwd, 0f, 0.45f, i % 2 == 0 ? Fk.Stream : Fk.Whip, true);
                }
            }
            for (int i = 0; i < Whips; i++)
            {
                _way.Clear(); int m = 34; for (int j = 0; j <= m; j++) _way.Add(TidePoint(c, hand, i, reach * j / m, t, grab)); float w = s * g * (i == 2 ? 0.050f : 0.034f) * (t > Back ? 0.75f : 1f);
                Flow(w, 0f, t < hit ? 0.25f : 1.15f, Mana, 1f, c.Seed + i * 1.37f, fwd, 0.45f, 0.45f, Fk.Whip); var tip = _way[m]; if (!Light && Rnd(0f, 1f) < dt * 40f) Spark(tip, Ball3() * s * 0.4f, Mana, s * Rnd(0.006f, 0.012f), Rnd(0.25f, 0.5f), 0f);
            }
            float crest = Mathf.Clamp01((t - go) / 0.05f) * (1f - Ease01((t - hit + 0.01f) / 0.12f));
            if (crest > 0f)
            {   // a crista que vai na frente e passa por dentro do alvo
                float k = Mathf.Pow(Mathf.Clamp01((t - go) / (hit - 0.02f - go)), 0.9f); Vector3 a = new Vector3(hand.x, c.At.y, hand.z), p = Vector3.LerpUnclamped(a, c.At, k * 1.10f); float h = s * g * Mathf.Lerp(0.26f, 0.56f, k), flip = Vector3.Dot(c.At - a, _right) >= 0f ? 1f : -1f;
                if (!Light && c.Turn.x <= 0f) { c.Turn.x = 0.045f; Lap(new Vector3(p.x, c.At.y, p.z), Mana, h * 0.75f, h * 0.95f, flip * -0.35f, 0.26f, 0f, 0.9f); } c.Turn.x -= dt; Glim(p + Vector3.up * h, s * 2.2f, 0.8f * crest, Mana.Outer); c.Lead(p + Vector3.up * h);
                if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.008f) { Dribble(p + _up * h * Rnd(0.2f, 1.7f) + _right * flip * h * Rnd(-0.4f, 0.4f), (Vector3.up * Rnd(0.2f, 1f) + Ball3() * 0.5f - (c.At - a).normalized * 0.6f) * s, Mana, s * Rnd(0.006f, 0.014f), Rnd(0.25f, 0.5f), s * 2.5f); }
            }
            if (c.Step == 2 && t >= hit) { c.Landed = true; c.PathAge = 0f; if (c.Extra <= 0) { c.Step = 5; Lap(c.At, Mana, s * 0.42f, s * 0.30f, 0f, 0.40f, 0f, 0.9f); } else { c.Step = 3; Seize(c.At, c.Mass); } }   // sem ninguém para drenar: a onda chega, se desfaz e não volta com Mana
            if (c.Step == 3)
            {   // enquanto suga: o corpo solta luz e a mão de quem conjura brilha
                float m = c.Mass, on = 1f - Ease01((t - Back) / 0.2f); Sheet(chest - fwd * 1.2f, _right * m * 0.42f, _up * m * 0.55f, Fk.Glow, 0f, 0f, 0.25f, 1f, Mana.Outer, Mana.Core, (0.30f + 0.12f * Mathf.Sin(t * 26f)) * on); float got = Ease01((t - hit - 0.12f) / 0.4f);
                Sheet(hand - fwd * 0.9f, _right * s * 0.24f * got, _up * s * 0.24f * got, Fk.Glow, 0f, 0f, 0.8f, 1f, Mana.Outer, Mana.Core, 0.85f); Glim(hand, s * 1.9f, 0.8f * got, Mana.Outer);
                if (!Light && t < Back) for (c.PathAge -= dt; c.PathAge <= 0f; c.PathAge += 0.020f) { var p = chest + new Vector3(Rnd(-0.16f, 0.16f), Rnd(-0.3f, 0.32f), Rnd(-0.1f, 0.1f)) * m; Spark(p, (hand - p) * Rnd(1.2f, 2.2f) + Vector3.up * m * 0.4f, Mana, m * Rnd(0.008f, 0.016f), Rnd(0.35f, 0.6f), 0f, 0f, 1.2f); }
            }
            if (c.Step == 3 && t >= Home) { c.Step = 4; Say("sfx_mana_in"); Halo(hand, Mana, s * 0.35f, s * 0.75f, 0.26f, 0.9f, 1f); Lamp(hand, s * 2.4f, 1.0f, 0.35f, Mana.Outer); for (int i = 0; i < (Light ? 3 : 14); i++) { var d = Ball3(); Spark(hand + d * s * 0.05f, d * s * Rnd(0.5f, 1.3f), Mana, s * Rnd(0.007f, 0.013f), Rnd(0.3f, 0.6f), -s * 0.2f); } }
            return t < Home + 0.02f;
        }

        /// <summary>Ponto de um chicote: u 0..1 da mão ao corpo, baixo e ondulado como maré; 1..2 em volta do corpo, apertando com <paramref name="grab"/>.</summary>
        private static Vector3 TidePoint(Cast c, Vector3 hand, int i, float u, float t, float grab)
        {
            float m = c.Mass, spin = i % 2 == 0 ? 1f : -1f, h0 = 0.14f + 0.155f * i; Vector3 flat = c.At - hand; flat.y = 0f; float into = Mathf.Atan2(-flat.z, -flat.x);
            Vector3 Coil(float q) { float a = into + spin * (0.5f + q * 7.6f), r = m * Mathf.Lerp(0.34f, 0.17f, grab) * (1f + 0.06f * Mathf.Sin(t * 30f + i)); return c.At + new Vector3(Mathf.Cos(a) * r, m * (h0 + 0.10f * q + 0.055f * Mathf.Sin(a + i * 2.3f)), Mathf.Sin(a) * r * (0.85f + 0.10f * (i % 3))); }
            if (u >= 1f) return Coil(u - 1f); Vector3 to = Coil(0f), side = Vector3.Cross(Vector3.up, flat).normalized; float w = Mathf.Sin(u * 3.1416f), s = c.Size;
            return Vector3.Lerp(hand, to, u) + side * s * 0.15f * (i - 2) * w + Vector3.up * (-0.16f * w + 0.045f * Mathf.Sin(u * 11f - t * 15f + i * 1.9f) * w) * s;
        }

        /// <summary>Os chicotes apertaram: clarão de Mana arrancada.</summary>
        public void Seize(Vector3 feet, float s)
        {
            Say("sfx_tide_grab"); Vector3 chest = feet + Vector3.up * s * 0.48f; Lamp(chest - Vector3.forward * s * 0.4f, s * 2.8f, 1.2f, 0.5f, Mana.Outer); Halo(chest, Mana, s * 0.8f, s * 1.2f, 0.26f, 0.85f, 0.9f); Ground(feet, s, 0.55f, 0.12f, 0.06f, 0.26f, 0f, Mana.Core, 0.8f, 0.05f);
            Lap(feet + Vector3.forward * s * 0.12f, Mana, s * 0.55f, s * 0.62f, 0f, 0.44f, 0f, 0.9f).Near = -0.4f; Lap(feet - Vector3.forward * s * 0.14f, Mana, s * 0.46f, s * 0.32f, 0f, 0.38f, 0.02f, 0.9f);
            if (Light) return; _rings.Add(new Ring { At = chest, R0 = s * 0.55f, R1 = s * 0.14f, Width = s * 0.02f, Life = 0.16f, Alpha = 0.9f, Seed = Rnd(0f, 6f), Color = Mana.Core, Facing = true });
            for (int i = 0; i < 26; i++) { var d = Ball3(); Spark(chest + d * s * 0.12f, d * s * Rnd(0.7f, 1.9f), Mana, s * Rnd(0.007f, 0.015f), Rnd(0.3f, 0.6f), s * 0.8f); }
        }

        // ---------------------------------------------------------------- Encharcado

        /// <summary>Corpo encharcado: alimentado a cada quadro pelo modelo (<see cref="KeepWet"/>).</summary>
        private sealed class Damp { public object Key; public Transform[] At; public Vector3[] Legs; public Vector3 Feet, Last; public float Size, Strength, Fed, Next, Seed, Walked; }
        private readonly List<Damp> _damps = new List<Damp>();

        /// <summary>Mantém o corpo encharcado neste quadro. <paramref name="drip"/> = ossos de onde pinga; <paramref name="legs"/> = pares (pé, joelho) onde a água se enrola.</summary>
        public void KeepWet(object key, Transform[] drip, Vector3[] legs, Vector3 feet, float size, float strength)
        {
            var d = _damps.Find(x => x.Key == key); if (d == null) { if (strength <= 0.01f) return; _damps.Add(d = new Damp { Key = key, Seed = Rnd(0f, 9f), Last = feet, Feet = feet }); }
            d.At = drip; d.Legs = legs; d.Feet = feet; d.Size = size; d.Strength = strength; d.Fed = 0f;
        }

        private void StepDamps(float dt, Vector3 fwd)
        {
            for (int i = _damps.Count - 1; i >= 0; i--)
            {
                var d = _damps[i]; if ((d.Fed += dt) > 0.12f || d.Strength <= 0.01f) { _damps.RemoveAt(i); continue; } float s = d.Size, k = d.Strength, t = _fireClock;
                float R = s * 0.23f * Mathf.Sqrt(k); Sheet(d.Feet + Vector3.up * 0.05f, Vector3.right * R, Vector3.forward * R, Fk.Pool, d.Seed, 0f, 1f, 0.45f, Sea.Outer, Sea.Core, 0.62f * k);
                for (int l = 0; !Light && d.Legs != null && l + 1 < d.Legs.Length; l += 2)
                    for (int j = 0; j < 2; j++)
                    {   // duas fitas por perna, do tornozelo ao joelho, girando devagar
                        _way.Clear(); for (int q = 0; q <= 16; q++) { float u = q / 16f; _way.Add(Helix(d.Legs[l], d.Legs[l + 1], Mathf.Lerp(0.05f, 0.95f, u), u * 6.0f + t * 2.6f + j * 3.14f + l, s * Mathf.Lerp(0.070f, 0.055f, u) * (1f + 0.10f * Mathf.Sin(t * 5f + u * 6f)))); }
                        Flow(s * 0.020f * k, 0.12f, 0.8f, Sea, 1f, d.Seed + l + j * 1.9f, fwd, 0.12f, 0.35f);
                    }
                float step = Vector3.Distance(d.Feet, d.Last); d.Last = d.Feet; d.Walked += step; if (d.Walked > s * 0.42f)
                {   // respingo a cada passo
                    d.Walked = 0f; Pool(d.Feet, Sea, s * 0.10f, s * 0.20f, 1.1f, 0.7f); Lap(d.Feet, Sea, s * 0.17f, s * 0.12f, 0f, 0.26f); for (int j = 0; j < (Light ? 1 : 4); j++) { float a = Rnd(0f, 6.28f); Dribble(d.Feet, (Flat3(a) + Vector3.up * 1.2f) * s * Rnd(0.4f, 0.8f), Sea, s * Rnd(0.007f, 0.012f), Rnd(0.2f, 0.35f), s * 5f); }
                }
                if (Light || d.At == null || d.At.Length == 0) continue;
                for (d.Next -= dt; d.Next <= 0f; d.Next += 0.060f) { var b = d.At[(int)Rnd(0f, d.At.Length - 0.01f)]; if (b != null) Dribble(b.position + Ball3() * s * 0.06f, Vector3.down * s * 0.05f, Sea, s * Rnd(0.008f, 0.014f), Rnd(0.35f, 0.55f), s * 3.6f).Alpha = k; }
            }
        }

        /// <summary>A água apagou o fogo do corpo: chiado e um tufo de vapor.</summary>
        public void Douse(Vector3 chest, float s)
        {
            Say("sfx_steam", 0.45f); for (int i = 0; i < (Light ? 2 : 10); i++) Smog(chest + Ball3() * s * 0.18f, (Vector3.up * Rnd(0.5f, 1.2f) + Ball3() * 0.4f) * s, Vapor, s * 0.08f, s * Rnd(0.20f, 0.34f), Rnd(0.5f, 0.9f), 0.6f, Rnd(0f, 0.10f));
        }
    }
}
