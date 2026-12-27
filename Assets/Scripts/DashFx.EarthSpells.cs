using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Coreografia das magias de terra (2026-12-26, escolhas do Marcus). Lasca de pedra = chuva de lascas: elas se arrancam do chão, giram em volta da mão ou
    /// da arma e saem em três rajadas; com Estilhaços, ricocheteiam em quem está colado. Passo cortado = lascas fincadas em volta dos pés. Tempestade de
    /// areia = areia densa girando em roda na área inteira, como a do Sand King. Espinhos = pontas de metal que saltam quando alguém bate. Só desenho.
    /// </summary>
    public sealed partial class DashFx
    {
        // ---------------------------------------------------------------- Lasca de pedra

        private const int Shards = 7; private static readonly float[] Volley = { 0.34f, 0.36f, 0.46f, 0.48f, 0.57f, 0.585f, 0.60f };
        private const float ShardFly = 0.10f;

        private bool StepShard(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T, go = FireLaunch(FireKind.Shard), g = c.Grow, fly = ShardFly * Farness(c); Vector3 hand = c.Hand(); if (!c.Landed) c.At = c.Feet(); Vector3 chest = c.At + Vector3.up * c.Mass * 0.48f, feet = c.Owner is Component o ? o.transform.position : hand; var rod = c.Rod != null ? c.Rod() : (hand, hand);
            if (c.Step == 0)
            {   // o chão se abre e solta as lascas
                c.Step = 1; Say("sfx_stone_lift"); c.Last = new Vector3(hand.x, feet.y, hand.z); Rift(c.Last, s * 0.34f * g, 1.6f); c.Ends = new Vector3[Shards]; c.Gone = new bool[Shards]; for (int i = 0; i < (Light ? 2 : 7); i++) { var d = Flat3(6.2832f * i / 7f); Billow3(c.Last + d * s * 0.12f, (d * 0.7f + Vector3.up * 0.4f) * s, Grit, s * 0.05f, s * Rnd(0.12f, 0.19f), Rnd(0.35f, 0.6f), 0.75f); }
                for (int i = 0; i < (Light ? 0 : 9); i++) Toss(AnyChunk, c.Last + Ball3() * s * 0.06f, (Ball3() * 0.6f + Vector3.up * Rnd(0.9f, 1.8f)) * s, s * Rnd(0.018f, 0.036f), Rnd(0.5f, 0.8f), s * 5.5f, feet.y, Slate);
            }
            Vector3 aim = (chest - hand).normalized; float done = 0f;
            for (int i = 0; i < Shards; i++)
            {
                bool big = i == Shards - 1; float len = s * g * (big ? 0.36f : 0.19f + 0.022f * (i % 3)), start = Volley[i]; var size = new Vector3(len * (big ? 0.95f : 0.80f), len * (big ? 0.95f : 0.80f), len); int shape = Chunks + i % Spikes; float seed = c.Seed + i * 1.3f;
                if (t < start)
                {   // sobe do chão, gira em volta da mão e vira a ponta para o alvo
                    float up = Ease01((t - 0.018f * i) / 0.20f); if (up <= 0f) continue; float a = t * 7.5f + i * 0.898f, r = s * (big ? 0.05f : 0.21f) * g; Vector3 orbit = Vector3.Lerp(rod.Item1, rod.Item2, 0.86f) + _right * Mathf.Cos(a) * r + _up * Mathf.Sin(a) * r * 0.75f - fwd * Mathf.Sin(a + 0.8f) * r + aim * s * (big ? 0.10f : 0.02f), from = c.Last + Flat3(i * 0.9f) * s * 0.16f - Vector3.up * len * 0.6f;
                    Vector3 p = Vector3.Lerp(from, orbit, up) + Vector3.up * Mathf.Sin(up * 3.1416f) * s * 0.08f; float turn = Ease01((t - start + 0.13f) / 0.10f); var spin = Quaternion.Euler(i * 57f + t * 340f, i * 91f + t * 260f, 0f); c.Ends[i] = p;
                    Stone(shape, p, Quaternion.Slerp(spin, Quaternion.LookRotation(aim, Vector3.up), turn), size * (0.55f + 0.45f * up), Granite, Color.black, 0f, seed); if (!Light && Rnd(0f, 1f) < dt * 5f) Spark(p, Vector3.down * s * 0.3f, Grit, s * 0.007f, 0.35f, s * 3f).Heat = 0f; continue;
                }
                float k = (t - start) / fly; Vector3 end = chest + (big ? Vector3.zero : new Vector3(Hash(i * 31 + 5) * 0.12f, Hash(i * 17 + 9) * 0.18f, Hash(i * 13 + 2) * 0.10f) * c.Mass); done = Mathf.Max(done, start + fly);
                if (k < 1f)
                {
                    if (!c.Gone[i]) { c.Gone[i] = true; Say("sfx_stone_shot", big ? 1f : 0.6f); Billow3(c.Ends[i], -aim * s * 0.5f, Grit, s * 0.03f, s * 0.10f, 0.25f, 0.6f); }
                    Vector3 p = c.Way(end, 0f); p = c.Bent ? ActionFx.HomingPoint(c.Ends[i], c.Turn, c.Via, end, Mathf.Clamp01(k)) : Vector3.Lerp(c.Ends[i], end, k); var dir = (end - c.Ends[i]).normalized; c.Lead(p);
                    Stone(shape, p, Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0f, 0f, t * 900f), size, Granite, Color.black, 0f, seed); _way.Clear(); for (int j = 0; j <= 6; j++) _way.Add(Vector3.Lerp(Vector3.Lerp(c.Ends[i], end, Mathf.Max(0f, k - 0.55f)), p, j / 6f)); if (LengthOf(_way) > 0.05f) Flow(len * 0.16f, 0.2f, 0.8f, Grit, 0.75f, seed, fwd, 0.1f, 0.1f, Fk.Gale);
                }
                else if (c.Ends[i].x < 1e8f)
                {   // bateu: quebra em pedaços
                    Chip(end, -(end - c.Ends[i]).normalized, c.Mass * (big ? 1f : 0.45f) * g, c.At.y, big); if (c.Extra > 0 && c.Folk != null && (i == 2 || i == 3 || big)) foreach (var f in c.Folk) c.Hops.Add((end, f.Item1, f.Item2, t, i)); c.Ends[i] = Vector3.one * 1e9f;
                }
            }
            for (int h = c.Hops.Count - 1; h >= 0; h--)
            {   // Estilhaços: a lasca salta girando para quem está colado
                var (from, who, mass, born, id) = c.Hops[h]; float k = (t - born) / 0.12f; Vector3 to = who() + Vector3.up * mass * 0.50f; if (k >= 1f) { Chip(to, (from - to).normalized, mass * 0.6f, who().y, false); c.Hops.RemoveAt(h); continue; }
                Vector3 p = Vector3.Lerp(from, to, k) + Vector3.up * Mathf.Sin(k * 3.1416f) * s * 0.16f; Stone(Chunks + id % Spikes, p, Quaternion.LookRotation((to - from).normalized + Vector3.up * (0.6f - 1.2f * k), Vector3.up) * Quaternion.Euler(0f, 0f, t * 1300f), Vector3.one * s * 0.15f * g, Granite, Color.black, 0f, id); _way.Clear(); for (int j = 0; j <= 5; j++) { float q = Mathf.Max(0f, k - 0.5f + 0.5f * j / 5f); _way.Add(Vector3.Lerp(from, to, q) + Vector3.up * Mathf.Sin(q * 3.1416f) * s * 0.16f); } if (LengthOf(_way) > 0.05f) Flow(s * 0.022f, 0.2f, 0.8f, Grit, 0.8f, id, fwd, 0.1f, 0.1f, Fk.Gale);
            }
            if (!c.Landed && t >= Volley[Shards - 1] + fly) { c.Landed = true; Say("sfx_stone_break"); Ground(c.At, c.Mass * g, 0.12f, 0.95f, 0.07f, 0.34f, 0f, Grit.Core, 0.8f, 0.10f); Rift(c.At, c.Mass * 0.40f * g, 1.8f); }
            return !c.Landed || c.Hops.Count > 0 || t < Volley[Shards - 1] + fly + 0.03f;
        }

        /// <summary>Uma lasca bateu: pedaços que saltam para trás, poeira e uma estrela curta.</summary>
        private void Chip(Vector3 at, Vector3 back, float s, float floor, bool big)
        {
            Say("sfx_stone_hit", big ? 1f : 0.55f); _puffs.Add(new Puff { Pos = at, R0 = s * 0.08f, R1 = s * (big ? 0.34f : 0.26f), Life = 0.09f, Alpha = 0.95f, Color = Grit.Core, Seed = Rnd(0f, 6.28f), Star = true });
            int n = Light ? 2 : big ? 13 : 5; for (int i = 0; i < n; i++) Toss(i % 3 == 0 ? AnySpike : AnyChunk, at + Ball3() * s * 0.05f, (back * Rnd(0.2f, 1.4f) + Ball3() * 1.2f + Vector3.up * Rnd(0.3f, 1.3f)) * s, s * Rnd(0.030f, big ? 0.085f : 0.060f), Rnd(0.55f, 1.0f), s * 6.5f, floor, i % 2 == 0 ? Granite : Slate);
            for (int i = 0; i < (Light ? 1 : big ? 8 : 3); i++) Billow3(at + Ball3() * s * 0.05f, (Ball3() * 1.1f + back * 0.5f + Vector3.up * 0.3f) * s, Grit, s * 0.07f, s * Rnd(0.18f, big ? 0.32f : 0.24f), Rnd(0.30f, 0.55f), 0.8f);
        }

        // ---------------------------------------------------------------- Pedra nos pés (passo cortado)

        private sealed class Pin { public Transform Body; public Vector3 At; public float Size, Age, Life, Seed; public bool Broke; }
        private readonly List<Pin> _pins = new List<Pin>();
        /// <summary>As lascas fincam em volta dos pés de quem ia andar, seguram um instante e se quebram.</summary>
        public void PinFeet(Transform body, float size, float seconds = 0.75f)
        {
            if (body == null) return; _pins.RemoveAll(p => p.Body == body); _pins.Add(new Pin { Body = body, At = body.position, Size = size, Life = seconds, Seed = Rnd(0f, 9f) }); Say("sfx_stone_pin"); Rift(body.position, size * 0.36f, seconds + 0.7f);
            for (int i = 0; i < (Light ? 2 : 8); i++) { var d = Flat3(6.2832f * i / 8f); Billow3(body.position + d * size * 0.18f, (d * 0.8f + Vector3.up * 0.3f) * size, Grit, size * 0.05f, size * 0.15f, Rnd(0.3f, 0.5f), 0.75f); }
        }
        private void StepPins(float dt)
        {
            for (int i = _pins.Count - 1; i >= 0; i--)
            {
                var p = _pins[i]; if (p.Body == null || (p.Age += dt) >= p.Life) { if (p.Body != null) Unpin(p); _pins.RemoveAt(i); continue; }
                float pop = Mathf.Clamp01(p.Age / 0.09f), shake = Mathf.Clamp01((p.Age - p.Life * 0.55f) / (p.Life * 0.45f)), s = p.Size;
                for (int j = 0; j < 8; j++)
                {   // pontas inclinadas para dentro, em volta dos tornozelos
                    float a = 6.2832f * (j + 0.3f * Hash(j * 7 + 1)) / 8f + p.Seed, r = s * (0.20f + 0.03f * Hash(j * 5 + 3)), len = s * (0.24f + 0.06f * Hash(j * 11 + 2)); var d = Flat3(a); Vector3 at = p.At + d * r + Vector3.up * len * (0.44f * pop - 0.35f) + d * Hash((int)(_fireClock * 60f) + j) * s * 0.006f * shake;
                    Stone(Chunks + j % Spikes, at, Quaternion.LookRotation(Vector3.up * 1.0f - d * 0.55f, d), new Vector3(len * 0.85f, len * 0.85f, len), Granite, Color.black, 0f, p.Seed + j);
                }
            }
        }
        private void Unpin(Pin p)
        {
            float s = p.Size; Say("sfx_stone_hit", 0.7f); for (int i = 0; i < (Light ? 3 : 16); i++) { var d = Flat3(6.2832f * i / 16f); Toss(i % 2 == 0 ? AnySpike : AnyChunk, p.At + d * s * 0.19f + Vector3.up * s * 0.08f, (d * Rnd(0.5f, 1.4f) + Vector3.up * Rnd(0.5f, 1.4f)) * s, s * Rnd(0.030f, 0.070f), Rnd(0.45f, 0.8f), s * 6.5f, p.At.y, Granite); }
        }

        // ---------------------------------------------------------------- Tempestade de areia

        private bool StepSand(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T, go = FireLaunch(FireKind.Sand), hit = FireContact(FireKind.Sand), g = Mathf.Min(1.5f, c.Grow); Vector3 hand = c.Hand(); if (t < hit) c.At = c.Feet(); Vector3 feet = c.Owner is Component o ? o.transform.position : hand;
            if (t < go)
            {   // a areia sobe do chão em espiral e gira sobre a mão
                float k = Ease01(t / go); if (c.Step == 0 && t > 0.02f) { c.Step = 1; Say("sfx_sand_gather"); }
                for (int i = 0; i < (Light ? 1 : 5); i++)
                {
                    _way.Clear(); float a0 = t * 15f + i * 1.257f, r = s * Mathf.Lerp(0.10f, 0.26f, k) * (1f + 0.14f * i) * g; for (int j = 0; j <= 14; j++) { float a = a0 + j * 0.24f; _way.Add(hand + new Vector3(Mathf.Cos(a) * r, s * (0.03f * i - 0.04f) + Mathf.Sin(a * 2f) * s * 0.012f, Mathf.Sin(a) * r)); }
                    Flow(s * (0.085f + 0.010f * i) * k, 0f, 0.95f, Sand, 0.95f, c.Seed + i, fwd, 0.3f, 0.35f, Fk.Gale);
                }
                for (int i = 0; i < (Light ? 0 : 3); i++) { _way.Clear(); for (int j = 0; j <= 18; j++) { float u = j / 18f, a = u * 7f + t * 11f + i * 2.094f, r = s * Mathf.Lerp(0.42f, 0.12f, u); _way.Add(Vector3.Lerp(feet, hand, u * k) + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r)); } Flow(s * 0.034f * k, 0.1f, 0.5f, Sand, 0.7f, c.Seed + 9f + i, fwd, 0.1f, 0.3f, Fk.Gale); }
                if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.035f) { float a = Rnd(0f, 6.28f); Billow3(feet + Flat3(a) * s * 0.4f, (Flat3(a + 1.9f) * 1.2f + Vector3.up * 0.5f) * s, Sand, s * 0.04f, s * Rnd(0.10f, 0.16f), 0.4f, 0.55f); }
                return true;
            }
            if (c.Step <= 1) { c.Step = 2; c.From = hand; Say("sfx_sand_throw"); for (int i = 0; i < (Light ? 1 : 6); i++) Billow3(hand, (Ball3() * 0.7f + (c.At - hand).normalized) * s, Sand, s * 0.08f, s * Rnd(0.2f, 0.3f), 0.4f, 0.8f); }
            if (t < hit)
            {   // uma cobra de areia voa em arco até o centro
                float k = Mathf.Clamp01((t - go) / (hit - go)), e = k * k * (3f - 2f * k); Vector3 to = c.At + Vector3.up * s * 0.10f; Vector3 P(float q) => Vector3.Lerp(c.From, to, q) + Vector3.up * Mathf.Sin(q * 3.1416f) * s * 0.55f; Vector3 d = (to - c.From), side = Vector3.Cross(Vector3.up, d).normalized;
                for (int i = 0; i < (Light ? 1 : 5); i++) { _way.Clear(); for (int j = 0; j <= 20; j++) { float q = Mathf.Lerp(Mathf.Max(0f, e - 0.42f), e, j / 20f), a = q * 16f - t * 26f + i * 1.257f, r = s * 0.11f * g; _way.Add(P(q) + (side * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * r); } Flow(s * 0.085f * g, 0f, 0.95f, Sand, 0.95f, c.Seed + i * 1.7f, fwd, 0.2f, 0.3f, Fk.Gale); }
                var head = P(e); c.Lead(head); if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.012f) { Billow3(head + Ball3() * s * 0.08f, Ball3() * s * 0.5f, Sand, s * 0.08f, s * Rnd(0.16f, 0.26f), Rnd(0.25f, 0.45f), 0.8f); Spark(head, Ball3() * s * 1.1f, Sand, s * 0.007f, 0.3f, s * 2f).Heat = 0f; }
                return true;
            }
            c.Landed = true; SandBurst(c.At, s, Mathf.Max(s * 0.4f, c.Reach)); return false;
        }

        /// <summary>A areia caiu no centro e a roda se abre pela área inteira.</summary>
        public void SandBurst(Vector3 feet, float s, float R)
        {
            Say("sfx_sand_open"); Ground(feet, R, 0.10f, 1.20f, 0.05f, 0.55f, 0f, Sand.Core, 0.8f, 0.08f); Ground(feet, R, 0.05f, 0.95f, 0.04f, 0.50f, 0.08f, Sand.Outer, 0.8f, 0.10f); int n = Light ? 8 : Mathf.Clamp(Mathf.RoundToInt(30f * R / s), 24, 60);
            for (int i = 0; i < n; i++) { float a = 6.2832f * (i + Rnd(-0.4f, 0.4f)) / n; var d = Flat3(a); Billow3(feet + d * s * 0.10f + Vector3.up * s * Rnd(0.02f, 0.2f), (d * 2.2f + Flat3(a + 1.571f) * 1.6f) * R * Rnd(0.7f, 1.15f), Sand, s * 0.10f, s * Rnd(0.24f, 0.42f), Rnd(0.5f, 0.95f), 0.8f).Drag = 2.6f; }
            for (int i = 0; i < (Light ? 0 : 26); i++) { float a = Rnd(0f, 6.28f); Toss(AnyChunk, feet + Vector3.up * s * 0.1f, (Flat3(a) * Rnd(0.4f, 1.2f) * R + Vector3.up * Rnd(0.8f, 2.0f) * s), s * Rnd(0.018f, 0.040f), Rnd(0.7f, 1.1f), s * 4.5f, feet.y, Sand.Outer); }
        }

        /// <summary>Ponto da roda: círculo perto do centro, quase quadrado na borda, para cobrir as células da regra.</summary>
        private static Vector3 Wheel(Zone z, float a, float f)
        {
            float c = Mathf.Cos(a), n = Mathf.Sin(a), sq = Mathf.Lerp(1f, 1f / Mathf.Max(Mathf.Abs(c), Mathf.Abs(n)), 0.30f * f * f) * (1f + 0.12f * f); return z.X * c * f * sq + z.Y * n * f * sq;
        }

        /// <summary>A tempestade no campo: chão varrido, faixas de areia em roda (mais densas na borda), poeira e pedrinhas em órbita.</summary>
        private void StepStorm(Zone z, float dt, Vector3 fwd)
        {
            float s = z.Size, H = z.Half, born = Ease01(z.Age / 0.75f), a0 = z.Fade, t = z.Age; Sheet(z.At + Vector3.up * 0.06f, z.X * 1.16f, z.Y * 1.16f, Fk.Dune, z.Seed, z.Out ? 1f - z.Fade : 0f, born, Mathf.Max(1.5f, H / Mathf.Max(0.1f, s) * 5.2f), Sand.Outer, Sand.Core, 0.92f * Mathf.Clamp01(z.Fade * 1.6f));
            int rings = Light ? 2 : 7; for (int r = 0; r < rings; r++)
            {
                float f = Mathf.Lerp(0.20f, 1.0f, r / (rings - 1f)) * born, speed = Mathf.Lerp(2.9f, 1.25f, r / (rings - 1f)); int arcs = Light ? 1 : 2 + r / 2;
                for (int i = 0; i < arcs; i++)
                {
                    float start = t * speed + 6.2832f * i / arcs + r * 1.3f + z.Seed, span = 6.2832f / arcs * 0.80f, lift = s * (0.06f + 0.085f * ((r * 2 + i) % 4)) * (0.6f + 0.4f * born); _way.Clear(); int m = 14 + r * 4; for (int j = 0; j <= m; j++) { float a = start + span * j / m; _way.Add(z.At + Wheel(z, a, f) + Vector3.up * (lift + Mathf.Sin(a * 2f + t * 1.7f + r) * s * 0.03f)); }
                    Flow(s * Mathf.Lerp(0.095f, 0.175f, r / (rings - 1f)), 0f, Mathf.Lerp(0.55f, 1f, f), Sand, a0 * Mathf.Lerp(0.70f, 0.96f, f), z.Seed + r * 3.1f + i, fwd, 0.15f, 0.45f, Fk.Gale);
                }
            }
            for (int r = 0; r < (Light ? 1 : 8); r++)
            {   // a parede da tempestade: véus altos que giram na borda e se afinam para cima
                float h = (0.18f + 0.145f * r) * s * born, f = (1.04f - 0.045f * r) * born, speed = 1.35f + 0.16f * r; for (int i = 0; i < 3; i++)
                {
                    float start = t * speed + 2.094f * i + r * 0.9f + z.Seed, span = 1.75f; _way.Clear(); for (int j = 0; j <= 30; j++) { float a = start + span * j / 30f; _way.Add(z.At + Wheel(z, a, f) + Vector3.up * (h + Mathf.Sin(a * 3f - t * 2.2f + r) * s * 0.05f)); }
                    Flow(s * (0.21f - 0.010f * r), 0f, 0.80f, Sand, a0 * (0.88f - 0.065f * r), z.Seed + 21f + r * 2.3f + i, fwd, 0.2f, 0.5f, Fk.Gale);
                }
            }
            for (int i = 0; i < (Light ? 0 : 14); i++)
            {   // pedrinhas arrastadas pela roda
                float f = 0.30f + 0.70f * Mathf.Abs(Hash(i * 13 + 7)), a = t * Mathf.Lerp(2.6f, 1.4f, f) + i * 2.4f; Vector3 p = z.At + Wheel(z, a, f * born) + Vector3.up * s * (0.07f + 0.10f * Mathf.Abs(Mathf.Sin(t * 1.9f + i * 1.7f))); if (a0 > 0.05f) Stone(i % Chunks, p, Quaternion.Euler(t * 210f + i * 40f, t * 160f + i * 70f, 0f), Vector3.one * s * (0.034f + 0.018f * Mathf.Abs(Hash(i * 7 + 3))) * a0, Sand.Outer, Color.black, 0f, i);
            }
            if (z.Out) return; float many = Light ? 5f : Mathf.Clamp(44f * H / (s * 0.9f), 30f, 70f);
            for (z.Next -= dt; z.Next <= 0f; z.Next += 1.1f / many)
            {
                float a = Rnd(0f, 6.28f), f = Mathf.Sqrt(Rnd(0.05f, 1f)) * born; Vector3 p = z.At + Wheel(z, a, f), go = (Wheel(z, a + 0.12f, f) - Wheel(z, a, f)) / 0.12f; var b = Billow3(p + Vector3.up * s * Rnd(0.03f, 0.22f + 0.85f * f * f), go * Mathf.Lerp(2.3f, 1.2f, f) + Vector3.up * s * Rnd(0.02f, 0.16f), Sand, s * 0.09f, s * Rnd(0.22f, 0.36f), Rnd(0.7f, 1.2f), 0.50f); b.Drag = 0.3f; b.FadeIn = 0.25f;
                if (Rnd(0f, 1f) < 0.7f) Spark(p + Vector3.up * s * Rnd(0.05f, 0.5f), go * 2.2f + Vector3.up * s * 0.2f, Sand, s * Rnd(0.005f, 0.010f), Rnd(0.35f, 0.7f), s * 0.6f, 0f, 0.4f).Heat = 0f;
            }
        }

        /// <summary>Um tiro atravessou a areia: ela o engole ali, num redemoinho curto.</summary>
        public void Swallow(Vector3 at, float s)
        {
            Say("sfx_sand_throw", 0.6f); for (int i = 0; i < (Light ? 3 : 12); i++) { float a = 6.2832f * i / 12f; Billow3(at + Flat3(a) * s * 0.14f, (Flat3(a + 1.7f) * 1.1f + Vector3.up * Rnd(-0.1f, 0.5f)) * s, Sand, s * 0.07f, s * Rnd(0.16f, 0.26f), Rnd(0.35f, 0.6f), 0.85f); }
        }

        // ---------------------------------------------------------------- Muralha (em construção)

        // ---------------------------------------------------------------- Espinhos

        private sealed class Thorn { public object Key; public Transform[] At; public float Size, Fed, Jab, Seed, Level; public Vector3 Toward; }
        private readonly List<Thorn> _thorns = new List<Thorn>();
        /// <summary>Mantém as pontas de metal nos ombros e braços neste quadro.</summary>
        public void KeepThorns(object key, Transform[] at, float size, float level)
        {
            var t = _thorns.Find(x => x.Key == key); if (t == null) { if (level <= 0.01f) return; _thorns.Add(t = new Thorn { Key = key, Seed = Rnd(0f, 9f) }); } t.At = at; t.Size = size; t.Level = level; t.Fed = 0f;
        }
        /// <summary>Alguém bateu: as pontas crescem de uma vez na direção dele e recuam.</summary>
        public void JabThorns(object key, Vector3 toward) { var t = _thorns.Find(x => x.Key == key); if (t == null) return; t.Jab = 1f; t.Toward = toward; Say("sfx_spikes"); }
        private void StepThorns(float dt)
        {
            for (int i = _thorns.Count - 1; i >= 0; i--)
            {
                var t = _thorns[i]; if ((t.Fed += dt) > 0.12f || t.Level <= 0.01f || t.At == null || t.At.Length == 0) { _thorns.RemoveAt(i); continue; } t.Jab = Mathf.MoveTowards(t.Jab, 0f, dt / 0.34f); float s = t.Size, out_ = t.Jab > 0f ? Mathf.Sin(Mathf.Clamp01((1f - t.Jab) / 0.22f) * 1.571f) * Mathf.Clamp01(t.Jab / 0.6f) : 0f; Vector3 mid = Vector3.zero; int n = 0; foreach (var b in t.At) if (b != null) { mid += b.position; n++; } if (n == 0) continue; mid /= n;
                Vector3 to = t.Toward - mid; to.y *= 0.3f; to = to.sqrMagnitude > 1e-4f ? to.normalized : Vector3.forward;
                for (int j = 0; j < t.At.Length * 2; j++)
                {
                    var b = t.At[j / 2]; if (b == null) continue; Vector3 away = b.position - mid; away.y = Mathf.Max(0.12f * s, away.y); var d = (away.normalized + new Vector3(Hash(j * 9 + 1), 0.5f * Hash(j * 5 + 4), Hash(j * 3 + 8)) * 0.55f + to * out_ * 1.5f).normalized; float len = s * (0.060f + 0.016f * Hash(j * 7 + 2)) * t.Level * (1f + 3.4f * out_);
                    Stone(Chunks + j % Spikes, b.position + d * (s * 0.045f + len * 0.42f), Quaternion.LookRotation(d, Vector3.up), new Vector3(s * 0.062f, s * 0.062f, len) * Mathf.Clamp01(t.Level * 1.5f), new Color(0.40f, 0.39f, 0.39f), Color.black, 0f, t.Seed + j);
                }
            }
        }
    }
}
