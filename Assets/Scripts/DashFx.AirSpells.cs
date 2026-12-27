using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Coreografia das magias de ar (2026-12-26, escolhas do Marcus). Rajada = palma de ar + furacão deitado: o vento entra em espiral na palma, tudo para um
    /// instante, estoura num anel e sai como broca, que agarra o alvo e o leva girando. Passo do vento = Tactical Retreat + salto do céu: agacha, estouro nos
    /// pés, sobe como um risco, cruza o céu e cai com uma onda de vento. O vento é desenhado: fitas brancas com ponta em caracol, folhas e pétalas, penas de
    /// luz e o ar que treme. Só desenho: nada aqui é lido pela regra.
    /// </summary>
    public sealed partial class DashFx
    {
        public static readonly Tone Gusty = new Tone(new Color(0.60f, 0.83f, 0.90f), new Color(1f, 1f, 1f));
        private static readonly Tone Plume = new Tone(new Color(0.42f, 0.92f, 0.88f), new Color(0.95f, 1f, 0.98f)), LeafA = new Tone(new Color(0.40f, 0.62f, 0.20f), new Color(0.72f, 0.86f, 0.42f)), LeafB = new Tone(new Color(0.24f, 0.47f, 0.19f), new Color(0.52f, 0.74f, 0.34f)), LeafC = new Tone(new Color(0.83f, 0.62f, 0.20f), new Color(0.97f, 0.86f, 0.46f)), Petal = new Tone(new Color(0.98f, 0.70f, 0.80f), new Color(1f, 0.93f, 0.95f)), Dusty = new Tone(new Color(0.62f, 0.55f, 0.42f), new Color(0.87f, 0.81f, 0.67f));

        // ---------------------------------------------------------------- peças do vento

        /// <summary>Traço com ponta em caracol: corre na direção dada, faz uma curva e se enrola no fim; a cauda alcança a ponta e some.</summary>
        private sealed class Curl { public Transform Body; public Vector3 At, Dir, Up, Drift; public float Long, R, Width, Age, Life, Wait, Seed, Bow, Turns = 1.25f, Alpha = 1f; public Tone Tone; }
        /// <summary>Folha, pétala ou pena solta: gira de verdade no ar, plana e cai.</summary>
        internal sealed class Flake { public Fk Kind; public Vector3 Pos, Vel, Axis, Hub; public float Size, Age, Life, Wait, Spin, Seed, Fall, Drag, Floor, Sway, Orbit; public Quaternion Rot; public Tone Tone; }
        private readonly List<Curl> _curls = new List<Curl>(); private readonly List<Flake> _flakes = new List<Flake>(); private readonly List<Haste> _hastes = new List<Haste>();
        private int AirCount => _curls.Count + _flakes.Count + _hastes.Count;

        private Curl Swirl(Vector3 at, Vector3 dir, Vector3 up, float length, float r, float width, float life, float wait = 0f)
        {
            var c = new Curl { At = at, Dir = dir.normalized, Up = up, Long = length, R = r, Width = width, Life = life, Wait = wait, Seed = Rnd(0f, 9f), Bow = Rnd(-0.10f, 0.10f), Tone = Gusty }; _curls.Add(c); return c;
        }
        private Flake Leaf(Vector3 at, Vector3 vel, float size, float life, float floor, float wait = 0f, bool feather = false)
        {
            float pick = Rnd(0f, 1f); var f = new Flake { Kind = feather ? Fk.Feather : Fk.Leaf, Pos = at, Vel = vel, Size = size * (feather ? 3.1f : 1.75f), Life = life, Wait = wait, Floor = floor, Seed = Rnd(0f, 9f), Axis = Ball3(), Spin = Rnd(180f, 620f) * (feather ? 0.25f : 1f), Fall = feather ? 0.55f : 1.6f, Drag = feather ? 2.2f : 1.5f, Sway = Rnd(0.5f, 1.2f), Rot = AnyTurn, Tone = feather ? Plume : pick < 0.36f ? LeafA : pick < 0.62f ? LeafB : pick < 0.74f ? LeafC : Petal };
            _flakes.Add(f); return f;
        }
        private Bit Haze(Vector3 at, float w0, float w1, float life, float alpha, float ring = 0f, bool flat = false)
        {
            var b = Put(Fk.Warp, flat ? Fl.Floor : Fl.Back, at + (flat ? Vector3.up * 0.07f : Vector3.zero), Gusty, w0, w1, life); b.Flat = flat; b.Heat = ring; b.Alpha = alpha; b.FadeIn = 0.02f; if (flat) b.Near = 0f; return b;
        }
        /// <summary>Fita de vento pelos pontos de <see cref="_way"/>.</summary>
        private void Gale(float width, float alpha, float seed, Vector3 fwd, float fade = 0f, float near = 0.35f, float tail = 0.75f, Tone? tone = null) => Flow(width, fade, 0.5f, tone ?? Gusty, alpha, seed, fwd, near, tail, Fk.Wind);

        /// <summary>Laço de vento em volta de um eixo: um arco que corre, no plano de <paramref name="x"/> e <paramref name="y"/>.</summary>
        private void Hoop(Vector3 at, Vector3 x, Vector3 y, float from, float span, float width, float alpha, float seed, Vector3 fwd, Vector3 rise = default)
        {
            _way.Clear(); int m = Mathf.Clamp(Mathf.CeilToInt(Mathf.Abs(span) * 5f), 6, 30); for (int j = 0; j <= m; j++) { float u = j / (float)m, a = from + span * u; _way.Add(at + x * Mathf.Cos(a) + y * Mathf.Sin(a) + rise * u); }
            Gale(width, alpha, seed, fwd);
        }

        private void StepAir(float dt, Vector3 fwd)
        {
            for (int i = _hastes.Count - 1; i >= 0; i--) if (!StepHaste(_hastes[i], dt, fwd)) _hastes.RemoveAt(i);
            for (int i = _curls.Count - 1; i >= 0; i--)
            {
                var c = _curls[i]; if (c.Wait > 0f) { c.Wait -= dt; continue; } if ((c.Age += dt) >= c.Life || (c.Body == null && !ReferenceEquals(c.Body, null))) { _curls.RemoveAt(i); continue; }
                float k = c.Age / c.Life, head = 1f - Mathf.Pow(1f - Mathf.Clamp01(k * 1.55f), 2.2f), tail = Mathf.Pow(Mathf.Clamp01((k - 0.30f) / 0.70f), 1.4f); if (head - tail < 0.02f) continue;
                Vector3 at = (c.Body != null ? c.Body.position + c.At : c.At) + c.Drift * c.Age, side = Vector3.Cross(c.Dir, c.Up); float straight = c.Long / (c.Long + 6.2832f * c.Turns * c.R * 0.72f), turn = 6.2832f * c.Turns;
                _way.Clear(); int m = 26; for (int j = 0; j <= m; j++)
                {
                    float q = Mathf.Lerp(tail, head, j / (float)m); Vector3 p; if (q <= straight) { float u = q / straight; p = c.Dir * c.Long * u + (c.Up * 0.6f + side * 0.8f) * Mathf.Sin(u * 3.1416f) * c.Bow * c.Long; }
                    else { float u = (q - straight) / (1f - straight), r = c.R * (1f - 0.74f * u), a = u * turn; p = c.Dir * c.Long + c.Up * c.R + (c.Dir * Mathf.Sin(a) - c.Up * Mathf.Cos(a)) * r; }
                    _way.Add(at + p);
                }
                Gale(c.Width * (1f - 0.35f * k), c.Alpha * Mathf.Clamp01((1f - k) * 5f), c.Seed, fwd, 0f, 0.35f, 0.55f, c.Tone);
            }
            for (int i = _flakes.Count - 1; i >= 0; i--)
            {
                var f = _flakes[i]; if (f.Wait > 0f) { f.Wait -= dt; continue; } if ((f.Age += dt) >= f.Life) { _flakes.RemoveAt(i); continue; } float k = f.Age / f.Life;
                f.Vel += Vector3.down * f.Fall * dt; f.Vel *= Mathf.Exp(-f.Drag * dt); if (f.Orbit != 0f) { var r = f.Pos - f.Hub; r.y = 0f; f.Vel += Vector3.Cross(Vector3.up, r).normalized * f.Orbit * dt; }
                f.Pos += f.Vel * dt + _right * Mathf.Sin(f.Age * 5.2f + f.Seed) * f.Sway * f.Size * 2.2f * dt; bool down = f.Pos.y < f.Floor + f.Size * 0.15f; if (down) { f.Pos.y = f.Floor + f.Size * 0.15f; f.Vel *= Mathf.Exp(-7f * dt); f.Spin *= Mathf.Exp(-6f * dt); }
                f.Rot = Quaternion.AngleAxis(f.Spin * dt, f.Axis) * f.Rot; float a = Mathf.Clamp01(f.Age / 0.05f) * Mathf.Clamp01((1f - k) * 4f), w = f.Size * (f.Kind == Fk.Feather ? 0.62f : 0.60f); Vector3 x = f.Rot * Vector3.right, y = f.Rot * Vector3.up;
                if (f.Kind == Fk.Feather) { x = Vector3.Slerp(x, _right, 0.55f).normalized; y = Vector3.Cross(Vector3.Cross(x, y), x).normalized; } if (Vector3.Cross(x, y).sqrMagnitude < 0.01f) continue;
                Sheet(f.Pos - fwd * 0.30f, x * w, y * f.Size, f.Kind, f.Seed, f.Kind == Fk.Feather ? k : 0f, f.Tone.Outer == Petal.Outer ? 1f : 0f, 1f, f.Tone.Outer, f.Tone.Core, a);
            }
        }

        private void Litter(Vector3 at, float s, int many, float reach, float speed, float up, float floor, float orbit = 0f, float feathers = 0.15f)
        {
            for (int i = 0; i < (Light ? many / 5 : many); i++) { float a = Rnd(0f, 6.2832f), r = Mathf.Sqrt(Rnd(0.05f, 1f)); var d = Flat3(a); var f = Leaf(at + d * r * reach + Vector3.up * Rnd(0f, 0.12f) * s, (d * speed * Rnd(0.5f, 1.2f) + Vector3.up * up * Rnd(0.5f, 1.3f)) * s, s * Rnd(0.030f, 0.052f), Rnd(0.9f, 1.8f), floor, 0f, Rnd(0f, 1f) < feathers); f.Orbit = orbit; f.Hub = at; }
        }

        // ---------------------------------------------------------------- Rajada

        /// <summary>Marcas do incremento no desenho da Rajada (<see cref="Cast.Extra"/>).</summary>
        public const int GustThrough = 1, GustPull = 2;
        private const float GustCarry = 0.52f;

        private bool StepGust(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T, go = FireLaunch(FireKind.Gust), hit = FireContact(FireKind.Gust), g = c.Grow; Vector3 hand = c.Hand(), feet = c.Owner is Component o ? o.transform.position : hand; c.At = c.Feet(); Vector3 chest = c.At + Vector3.up * c.Mass * 0.48f;
            bool pull = (c.Extra & GustPull) != 0, through = (c.Extra & GustThrough) != 0;
            if (t < go)
            {
                if (c.Step == 0)
                {   // o chão solta folhas, que correm para a palma
                    c.Step = 1; Say("sfx_wind_gather"); c.Last = feet; for (int i = 0; i < (Light ? 2 : 20); i++) { var d = Flat3(6.2832f * (i + Rnd(-0.3f, 0.3f)) / 20f); var f = Leaf(feet + d * s * Rnd(0.55f, 0.95f) + Vector3.up * s * Rnd(0.02f, 0.5f), Vector3.zero, s * Rnd(0.030f, 0.050f), 2.2f, feet.y, 0.010f * i, i % 6 == 5); f.Fall = 0f; f.Drag = 0f; f.Sway = 0f; f.Hub = Vector3.one * i; c.Loose.Add(f); }
                    for (int i = 0; i < (Light ? 1 : 6); i++) { var d = Flat3(6.2832f * i / 6f + 0.4f); Billow3(feet + d * s * 0.45f, -d * s * 0.9f + Vector3.up * s * 0.15f, Dusty, s * 0.05f, s * 0.13f, 0.4f, 0.5f); }
                }
                float still = 0.30f, k = Mathf.Clamp01(t / still), press = Ease01((t - 0.16f) / (still - 0.16f)), quiet = Mathf.Clamp01((t - still) / 0.04f), R = s * Mathf.Lerp(0.20f, 0.085f, press) * Mathf.Sqrt(g); var aim = (chest - hand).normalized;
                for (int i = 0; i < c.Loose.Count; i++)
                {   // presas ao vento: espiral até a palma; no silêncio, paradas no ar
                    var f = c.Loose[i]; float a = i * 2.4f + t * 5.5f * (1f - quiet), near = s * Mathf.Lerp(0.95f, 0.20f + 0.10f * Mathf.Abs(Hash(i * 7 + 3)), Ease01(k * 1.15f - 0.012f * i)); Vector3 to = hand + (_right * Mathf.Cos(a) + _up * Mathf.Sin(a) * 0.80f - fwd * Mathf.Sin(a + 1.1f) * 0.6f) * near; f.Pos = Vector3.Lerp(f.Pos, to, 1f - Mathf.Exp(-dt * Mathf.Lerp(5f, 22f, k))); f.Vel = Vector3.zero; f.Spin = Mathf.Lerp(420f, 0f, quiet);
                }
                if (quiet < 1f) for (int i = 0; i < (Light ? 2 : 7); i++)
                {   // fitas que entram em espiral na mão
                    float born = 0.022f * i, q = (t - born) / (still + 0.02f - born), head = Mathf.Clamp01(q * 1.35f), tail = Mathf.Clamp01(q * 1.35f - 0.42f); if (q <= 0f || head - tail < 0.02f) continue; float a0 = i * 0.898f + c.Seed, lean = 0.55f + 0.35f * Hash(i * 13 + 5); _way.Clear();
                    for (int j = 0; j <= 20; j++) { float u = Mathf.Lerp(tail, head, j / 20f), r = s * (0.95f + 0.12f * Hash(i * 5 + 1)) * Mathf.Pow(1f - u, 1.25f) + R * 0.6f, a = a0 + u * u * 5.2f + u * 1.6f; _way.Add(hand + (_right * Mathf.Cos(a) + _up * Mathf.Sin(a) * lean - fwd * Mathf.Sin(a + 0.7f) * 0.55f) * r); }
                    Gale(s * 0.022f * Mathf.Sqrt(g), 0.95f * (1f - quiet), c.Seed + i, fwd);
                }
                // o ar apertado na palma: bola que treme, dois laços cada vez mais justos
                Sheet(hand - fwd * 0.5f, _right * R * 1.5f, _up * R * 1.5f, Fk.Warp, c.Seed, 0f, 0f, 1f, Gusty.Outer, Gusty.Core, press); Sheet(hand - fwd * 0.55f, _right * R * 1.9f, _up * R * 1.9f, Fk.Glow, 0f, 0f, 0.5f, 1f, Gusty.Outer, Gusty.Core, 0.45f * press + 0.35f * quiet);
                var sx = Vector3.Cross(Vector3.up, aim).normalized; var sy = Vector3.Cross(aim, sx); for (int i = 0; i < 3; i++) { var tilt = Quaternion.AngleAxis(60f * i + 20f, aim); Hoop(hand, tilt * sx * R, tilt * (sy * 0.55f + aim * 0.75f) * R, (t + i) * 17f * (1f - 0.85f * quiet), 4.4f, s * 0.013f, press, c.Seed + 11f + i, fwd); }
                return true;
            }
            if (c.Step <= 1)
            {   // a palma estoura: anel de pé na frente da mão, ar que treme, poeira para trás
                c.Step = 2; c.From = hand; Vector3 d = chest - hand; c.Dir = new Vector3(d.x, 0f, d.z).normalized; Say("sfx_wind_burst"); if (c.Homing) Escort(c.Head, s, 0.70f); var dir = d.normalized;
                Haze(hand + dir * s * 0.22f, s * 0.12f, s * 0.56f * g, 0.26f, 1f, 0.72f); Halo(hand, Gusty, s * 0.34f, s * 0.12f, 0.14f, 0.9f, 1f); _puffs.Add(new Puff { Pos = hand, R0 = s * 0.10f, R1 = s * 0.34f * g, Life = 0.12f, Alpha = 1f, Color = Color.white, Seed = Rnd(0f, 6.28f), Star = true });
                for (int i = 0; i < (Light ? 2 : 9); i++) { float a = 6.2832f * i / 9f; var side = Vector3.Cross(Vector3.up, dir).normalized; var outw = (side * Mathf.Cos(a) + Vector3.Cross(dir, side) * Mathf.Sin(a)); if (i % 3 == 0) Swirl(hand + outw * s * 0.10f, outw + dir * 0.35f, dir, s * Rnd(0.14f, 0.22f) * g, s * Rnd(0.05f, 0.08f), s * 0.016f, 0.42f); Billow3(feet - dir * s * 0.15f, (-dir * Rnd(0.8f, 2.0f) + outw * 0.6f + Vector3.up * 0.2f) * s, Dusty, s * 0.05f, s * Rnd(0.12f, 0.20f), Rnd(0.3f, 0.5f), 0.65f); }
                foreach (var f in c.Loose) { f.Vel = (dir * Rnd(2.6f, 5.0f) + Ball3() * 1.1f) * s; f.Fall = 1.4f; f.Drag = 2.0f; f.Sway = 1f; f.Spin = Rnd(500f, 900f); f.Life = f.Age + Rnd(0.8f, 1.4f); f.Floor = c.At.y; } c.Loose.Clear();
            }
            float ring = (t - go) / 0.22f; if (ring < 1f)
            {   // dois anéis de vento que se abrem atravessados na direção do golpe
                var dir = (chest - c.From).normalized; var x = Vector3.Cross(Vector3.up, dir).normalized; var y = Vector3.Cross(dir, x); float e = 1f - (1f - ring) * (1f - ring); for (int i = 0; i < 2; i++) { float r = s * Mathf.Lerp(0.08f, i == 0 ? 0.52f : 0.32f, e) * g; Hoop(c.From + dir * s * (0.05f + 0.34f * i * e), x * r, y * r, c.Seed + i * 2f - t * 9f, 5.9f, s * 0.026f * (1f - ring * 0.7f), 1f - ring * ring, c.Seed + 20f + i, fwd); }
            }
            float fly = Mathf.Clamp01((t - go) / (hit - go)), after = t - hit; Vector3 D(float q) => q <= 1f ? c.Way(chest, q) : chest + c.Dir * (q - 1f) * s; float far = Mathf.Max(s * 0.5f, Vector3.Distance(c.From, chest));
            if (after < 0f)
            {
                float head = fly, long_ = Mathf.Min(0.95f, s * 1.25f * g / far); Bore(D, head, long_, s * 0.27f * g, 1f, c.Seed, t, s, fwd); var tip = D(head); c.Lead(tip);
                if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.014f) { var p = D(Mathf.Max(0f, head - 0.05f)); Billow3(new Vector3(p.x, Mathf.Lerp(feet.y, c.At.y, head) + s * 0.05f, p.z), (Ball3() * 0.4f + c.Dir * 0.8f) * s, Dusty, s * 0.04f, s * Rnd(0.10f, 0.17f), Rnd(0.3f, 0.5f), 0.5f); }
                return true;
            }
            if (!c.Landed)
            {   // agarrou: estouro no peito e a broca vira redemoinho em volta do corpo
                c.Landed = true; Say("sfx_wind_hit"); c.Last = c.At; var dir = c.Dir; Haze(chest, c.Mass * 0.15f, c.Mass * 0.70f * g, 0.32f, 1f, 0.70f); _puffs.Add(new Puff { Pos = chest - dir * c.Mass * 0.12f, R0 = c.Mass * 0.10f, R1 = c.Mass * 0.42f * g, Life = 0.12f, Alpha = 1f, Color = Color.white, Seed = Rnd(0f, 6.28f), Star = true });
                var side = Vector3.Cross(Vector3.up, dir).normalized; for (int i = 0; i < (Light ? 2 : 8); i++) { float a = 6.2832f * (i + 0.3f) / 8f; var outw = side * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a) * 0.8f; Swirl(chest + outw * c.Mass * 0.16f, outw + dir * (pull ? -0.9f : 0.9f), i % 2 == 0 ? Vector3.up : -Vector3.up, c.Mass * Rnd(0.24f, 0.42f) * g, c.Mass * Rnd(0.06f, 0.10f), c.Mass * 0.020f, Rnd(0.42f, 0.62f), Rnd(0f, 0.05f)); }
                Litter(chest, c.Mass, 18, c.Mass * 0.25f, 1.6f, 0.9f, c.At.y);
            }
            float k2 = after / GustCarry; if (k2 >= 1f) return false; float fade = 1f - Ease01((k2 - 0.45f) / 0.55f);
            if (through) { float run = Mathf.Max(1.2f, c.Reach / Mathf.Max(0.01f, s)); Bore(D, 1f + run * Ease01(k2 * 1.6f), Mathf.Min(0.95f, s * 1.1f / far) + 0.5f * k2, s * 0.30f * g, Mathf.Clamp01((1f - k2) * 2.2f), c.Seed, t, s, fwd); }
            // o corpo vai dentro do redemoinho deitado, com riscos de velocidade atrás e poeira nos pés
            Vector3 ax = pull ? -c.Dir : c.Dir, sx2 = Vector3.Cross(Vector3.up, ax).normalized; float m = c.Mass; for (int i = 0; i < (Light ? 2 : 6); i++)
            {
                _way.Clear(); float a0 = i * 1.047f - t * 21f; for (int j = 0; j <= 18; j++) { float u = j / 18f, r = m * Mathf.Lerp(0.52f, 0.30f, u) * (0.75f + 0.35f * k2), a = a0 + u * 4.2f; _way.Add(chest + ax * m * Mathf.Lerp(-0.62f, 0.30f, u) + sx2 * Mathf.Cos(a) * r + Vector3.up * Mathf.Sin(a) * r * 0.86f); }
                Gale(m * 0.024f * g, fade * 0.95f, c.Seed + 30f + i, fwd);
            }
            if (!Light && (c.At - c.Last).sqrMagnitude > 1e-5f) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.018f) { Billow3(c.At + Ball3() * m * 0.10f, (-ax * 0.6f + Vector3.up * 0.25f + Ball3() * 0.3f) * m, Dusty, m * 0.05f, m * Rnd(0.13f, 0.22f), Rnd(0.35f, 0.6f), 0.7f); if (Rnd(0f, 1f) < 0.4f) Leaf(chest + Ball3() * m * 0.3f, (-ax * 0.5f + Ball3()) * m, m * Rnd(0.03f, 0.05f), Rnd(0.7f, 1.2f), c.At.y); }
            if (pull && k2 < 0.7f) for (int i = 0; i < (Light ? 1 : 3); i++)
            {   // o vento volta para a mão de quem puxa
                _way.Clear(); float q0 = Mathf.Repeat(k2 * 2.6f + i / 3f, 1f); for (int j = 0; j <= 16; j++) { float u = Mathf.Lerp(q0, Mathf.Min(1f, q0 + 0.45f), j / 16f), a = u * 7f + i * 2.1f; _way.Add(Vector3.Lerp(chest, hand, u) + (sx2 * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * s * 0.16f * Mathf.Sin(u * 3.1416f)); } Gale(s * 0.022f, fade, c.Seed + 40f + i, fwd);
            }
            c.Last = c.At; return true;
        }

        /// <summary>Só o estouro da Rajada, sem gesto nem voo (o relançamento do Teleguiado).</summary>
        private void Gusted(Vector3 feet, Vector3 dir, float s, float mass)
        {
            Vector3 chest = feet + Vector3.up * mass * 0.48f; dir.y = 0f; dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : Vector3.forward; Say("sfx_wind_hit"); Haze(chest, s * 0.15f, s * 0.70f, 0.32f, 1f, 0.70f); Litter(chest, s, 10, s * 0.25f, 1.6f, 0.9f, feet.y);
            var side = Vector3.Cross(Vector3.up, dir); for (int i = 0; i < (Light ? 2 : 8); i++) { float a = 6.2832f * (i + 0.3f) / 8f; var outw = side * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a) * 0.8f; Swirl(chest + outw * s * 0.16f, outw + dir * 0.9f, i % 2 == 0 ? Vector3.up : -Vector3.up, s * Rnd(0.24f, 0.42f), s * Rnd(0.06f, 0.10f), s * 0.020f, Rnd(0.42f, 0.62f), Rnd(0f, 0.05f)); }
        }

        /// <summary>A broca de vento: seis fitas em hélice, fina na ponta e aberta atrás, sobre um miolo que treme.</summary>
        private void Bore(System.Func<float, Vector3> at, float head, float length, float fat, float alpha, float seed, float t, float s, Vector3 fwd)
        {
            Vector3 a0 = at(Mathf.Max(0f, head - length)), a1 = at(head), dir = (a1 - a0); if (dir.sqrMagnitude < 1e-6f) return; dir.Normalize(); int n = Light ? 2 : 6;
            _way.Clear(); for (int j = 0; j <= 10; j++) _way.Add(at(Mathf.Max(0f, head - length * 0.9f * (1f - j / 10f)))); Flow(fat * 0.62f, 0f, 0.55f, Gusty, 0.42f * alpha, seed + 9f, fwd, 0.2f, 0.9f, Fk.Gale);
            for (int i = 0; i < n; i++)
            {
                _way.Clear(); float turn = i * 6.2832f / n - t * 34f, cut = (i % 2 == 0 ? 1f : 0.72f); for (int j = 0; j <= 24; j++)
                {
                    float u = j / 24f, back = (1f - u) * length * cut, q = head - back; if (q < 0f) continue; Vector3 p = at(q), d2 = at(Mathf.Min(head, q + 0.02f)) - p; if (d2.sqrMagnitude < 1e-8f) d2 = dir; d2.Normalize(); var x = Vector3.Cross(Vector3.up, d2).normalized; var y = Vector3.Cross(d2, x);
                    float r = fat * (0.10f + 0.90f * Mathf.Pow((1f - u) * cut, 0.72f)), a = turn + (1f - u) * 7.5f; _way.Add(p + (x * Mathf.Cos(a) + y * Mathf.Sin(a)) * r);
                }
                if (_way.Count > 2) Gale(s * (i % 2 == 0 ? 0.030f : 0.018f), alpha, seed + i, fwd);
            }
            Sheet(a1 - fwd * 0.5f, _right * fat * 0.7f, _up * fat * 0.7f, Fk.Glow, 0f, 0f, 0.8f, 1f, Gusty.Outer, Gusty.Core, 0.55f * alpha);
        }

        /// <summary>Jogado contra uma árvore, parede ou outro corpo: pancada, poeira e folhas. <paramref name="power"/> = casas que faltavam.</summary>
        public void Slam(Vector3 at, Vector3 dir, float s, int power, float floor)
        {
            float g = Mathf.Clamp(0.75f + 0.13f * power, 0.8f, 1.6f); Say("sfx_wind_slam", Mathf.Clamp01(0.6f + 0.1f * power)); dir.y = 0f; dir.Normalize(); var side = Vector3.Cross(Vector3.up, dir);
            _puffs.Add(new Puff { Pos = at, R0 = s * 0.12f, R1 = s * 0.42f * g, Life = 0.13f, Alpha = 1f, Color = Hit, Seed = Rnd(0f, 6.28f), Star = true }); Haze(at, s * 0.12f, s * 0.60f * g, 0.28f, 1f, 0.72f);
            for (int i = 0; i < (Light ? 2 : 10); i++) { float a = 6.2832f * i / 10f; var d = side * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a); Billow3(at + d * s * 0.08f, (d * Rnd(0.8f, 1.7f) - dir * Rnd(0.1f, 0.7f)) * s, Dusty, s * 0.07f, s * Rnd(0.16f, 0.28f) * g, Rnd(0.35f, 0.6f), 0.8f); }
            for (int i = 0; i < (Light ? 1 : 7); i++) Toss(AnyChunk, at + Ball3() * s * 0.08f, (-dir * Rnd(0.5f, 1.6f) + side * Rnd(-1f, 1f) + Vector3.up * Rnd(0.3f, 1.2f)) * s, s * Rnd(0.02f, 0.05f), Rnd(0.5f, 0.9f), s * 6f, floor, i % 2 == 0 ? Slate : Granite);
            for (int i = 0; i < (Light ? 1 : 3 + 2 * power); i++) { var f = Leaf(at + Ball3() * s * 0.35f + Vector3.up * s * Rnd(0.1f, 0.7f), (-dir * Rnd(0.1f, 0.9f) + side * Rnd(-0.8f, 0.8f) + Vector3.up * Rnd(-0.2f, 0.5f)) * s, s * Rnd(0.032f, 0.052f), Rnd(1.0f, 1.9f), floor, Rnd(0f, 0.10f)); if (f.Tone.Outer == Petal.Outer) f.Tone = LeafB; }
            for (int i = 0; i < (Light ? 0 : 3); i++) { float a = 2.094f * i + 0.6f; var d = side * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a); Swirl(at + d * s * 0.10f, d - dir * 0.3f, Vector3.up, s * Rnd(0.16f, 0.26f) * g, s * 0.06f, s * 0.016f, 0.45f, 0.03f); }
        }

        // ---------------------------------------------------------------- Passo do vento

        /// <summary>Marcos do Passo do vento (s): sai do chão, some no alto (é aqui que a regra muda o corpo de lugar), começa a cair e toca o chão.</summary>
        public const float SkyUp = 0.30f, SkyGone = 0.44f, SkyDrop = 0.58f, SkyDown = 0.70f;
        /// <summary>Altura do salto em corpos.</summary>
        private const float SkyHigh = 3.3f;

        /// <summary>Onde o corpo está no salto: altura em corpos, quanto estica (0..1) e se já sumiu.</summary>
        public static float SkyLift(float t, out float stretch, out bool gone)
        {
            stretch = 0f; gone = false; if (t < SkyUp) return 0f; if (t < SkyGone - 0.02f) { float k = (t - SkyUp) / (SkyGone - 0.02f - SkyUp); stretch = k; return SkyHigh * Mathf.Pow(k, 1.35f); }
            if (t < SkyDrop) { gone = true; return SkyHigh; } if (t < SkyDown) { float k = (t - SkyDrop) / (SkyDown - SkyDrop); stretch = 1f - k; return SkyHigh * (1f - k * k * 0.35f - k * 0.65f); } return 0f;
        }

        private bool StepSky(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T; Vector3 body = c.Owner is Component o ? o.transform.position : c.Hand(), up = Vector3.up;
            if (c.Step == 0)
            {   // agacha: o vento gira nos pés e levanta as folhas
                c.Step = 1; c.PathAge = Farness(c); Say("sfx_wind_gather", 0.8f); Haze(body, s * 0.30f, s * 0.62f, 0.34f, 0.9f, 0f, true); for (int i = 0; i < (Light ? 2 : 14); i++) { float a = 6.2832f * i / 14f; var f = Leaf(body + Flat3(a) * s * Rnd(0.35f, 0.60f), (Vector3.Cross(up, Flat3(a)) * 1.5f + up * Rnd(0.2f, 0.7f)) * s, s * Rnd(0.030f, 0.050f), Rnd(0.9f, 1.4f), body.y, 0.006f * i, i % 5 == 4); f.Orbit = s * 5f; f.Hub = body; f.Fall = 0.4f; }
            }
            if (t < SkyUp)
            {
                float k = Ease01(t / 0.22f), tight = Ease01((t - 0.12f) / 0.16f); for (int i = 0; i < (Light ? 2 : 5); i++) { float r = s * Mathf.Lerp(0.62f, 0.30f + 0.03f * i, tight), a = c.Seed + i * 1.257f + t * (13f + 9f * tight); Hoop(body + up * s * (0.03f + 0.055f * i * k), Vector3.right * r, Vector3.forward * r, a, 3.4f, s * 0.022f, k, c.Seed + i, fwd, up * s * 0.05f); }
                if (!Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.022f) { float a = Rnd(0f, 6.28f); Billow3(body + Flat3(a) * s * 0.40f, (Vector3.Cross(up, Flat3(a)) * 1.1f - Flat3(a) * 0.3f) * s, Dusty, s * 0.04f, s * Rnd(0.10f, 0.16f), 0.35f, 0.55f); } return true;
            }
            if (c.Step == 1)
            {   // estouro nos pés
                c.Step = 2; Say("sfx_wind_leap"); Vector3 at = c.Last; Ring3(at, s, 1.05f, 7, 0.55f); Haze(at, s * 0.2f, s * 1.15f, 0.36f, 1f, 0.74f, true); Litter(at, s, 22, s * 0.3f, 1.2f, 2.4f, at.y, 0f, 0.55f); for (int i = 0; i < (Light ? 3 : 16); i++) { var d = Flat3(6.2832f * i / 16f); Billow3(at + d * s * 0.12f, (d * Rnd(1.6f, 2.8f) + up * 0.15f) * s, Dusty, s * 0.06f, s * Rnd(0.15f, 0.25f), Rnd(0.35f, 0.6f), 0.8f); }
                _puffs.Add(new Puff { Pos = at + up * s * 0.10f, R0 = s * 0.12f, R1 = s * 0.46f, Life = 0.12f, Alpha = 1f, Color = Color.white, Seed = Rnd(0f, 6.28f), Star = true });
            }
            if (t < SkyGone + 0.10f)
            {   // coluna de vento que sobe atrás do corpo
                float k = (t - SkyUp) / (SkyGone - SkyUp), top = SkyHigh * Mathf.Min(1f, Mathf.Pow(Mathf.Max(0f, k), 1.35f)) + 0.6f, low = Mathf.Max(0f, (k - 0.35f)) * SkyHigh * 0.9f, fade = 1f - Mathf.Clamp01((t - SkyGone) / 0.10f); Column(c.Last, low, Mathf.Min(top, SkyHigh + 0.7f), s, fade, t, c.Seed, fwd, 1f);
            }
            if (t < SkyGone) return true;
            c.Landed = true; Vector3 to = body;   // a regra já levou o corpo: daqui para a frente vale onde ele está
            if (t < SkyDrop)
            {   // um risco cruza o céu de um lugar ao outro e o chão avisa onde ele vai cair
                float k = (t - SkyGone) / (SkyDrop - SkyGone); Vector3 A = c.Last + up * s * SkyHigh, B = to + up * s * SkyHigh, side = Vector3.Cross(up, B - A).normalized; float bow = Mathf.Min(s * 1.0f, Vector3.Distance(A, B) * 0.22f);
                for (int i = 0; i < (Light ? 1 : 4); i++) { float head = Mathf.Clamp01(k * 1.25f - 0.03f * i), tail = Mathf.Clamp01(head - 0.55f); _way.Clear(); for (int j = 0; j <= 22; j++) { float u = Mathf.Lerp(tail, head, j / 22f), a = u * 9f + i * 1.57f; _way.Add(Vector3.Lerp(A, B, u) + up * Mathf.Sin(u * 3.1416f) * bow + (side * Mathf.Cos(a) + up * Mathf.Sin(a)) * s * 0.07f * i); } if (LengthOf(_way) > 0.05f) Gale(s * (i == 0 ? 0.045f : 0.020f), 1f, c.Seed + 50f + i, fwd); }
            }
            if (t < SkyDown)
            {
                float k = Mathf.Clamp01((t - SkyGone) / (SkyDown - SkyGone)), r = s * Mathf.Lerp(0.95f, 0.34f, k); for (int i = 0; i < 3; i++) Hoop(to + up * s * 0.03f, Vector3.right * r, Vector3.forward * r, c.Seed + i * 2.094f + t * 12f, 1.7f, s * 0.022f, k, c.Seed + 60f + i, fwd);
                if (t > SkyDrop - 0.03f) { float f = Mathf.Clamp01((t - SkyDrop + 0.03f) / 0.15f); Column(to, SkyHigh * (1f - f) * 0.9f, SkyHigh + 0.4f, s, f, t, c.Seed + 3f, fwd, -1f); } return true;
            }
            if (c.Step == 2)
            {   // caiu: a onda se abre no chão
                c.Step = 3; Say("sfx_wind_land"); float wide = c.Reach > 0f ? c.Reach / s : 0f; Ring3(to, s, 1.25f + wide, wide > 0f ? 11 : 8, 0.62f); Haze(to, s * 0.25f, s * (1.35f + wide), 0.42f, 1f, 0.76f, true); Litter(to, s, 20, s * 0.35f, 1.9f, 0.9f, to.y, 0f, 0.45f);
                for (int i = 0; i < (Light ? 4 : 20); i++) { var d = Flat3(6.2832f * i / 20f); Billow3(to + d * s * 0.15f, (d * Rnd(1.8f, 3.2f) * (1f + 0.6f * wide) + up * 0.12f) * s, Dusty, s * 0.06f, s * Rnd(0.16f, 0.28f), Rnd(0.4f, 0.7f), 0.8f); } if (wide > 0f) Say("sfx_wind_wave");
                for (int i = 0; i < (Light ? 0 : 7); i++) { var f = Leaf(to + Flat3(Rnd(0f, 6.28f)) * s * Rnd(0.1f, 0.6f) + up * s * Rnd(0.9f, 2.2f), up * -s * 0.2f, s * Rnd(0.034f, 0.050f), Rnd(1.3f, 2.1f), to.y, 0f, true); f.Fall = 0.5f; }
            }
            float w = (t - SkyDown) / 0.30f; if (w >= 1f) return false; float open = 1f - (1f - w) * (1f - w), rr = s * Mathf.Lerp(0.25f, 1.05f + (c.Reach > 0f ? c.Reach / s : 0f), open); for (int i = 0; i < (Light ? 1 : 3); i++) Hoop(to + up * s * 0.05f, Vector3.right * rr, Vector3.forward * rr, c.Seed + i * 2.094f + t * 5f, 1.95f, s * 0.034f * (1f - w), 1f - w * w, c.Seed + 70f + i, fwd); return true;
        }

        /// <summary>Caracóis de vento que saem em roda, rentes ao chão, com a ponta enrolada para cima.</summary>
        private void Ring3(Vector3 at, float s, float reach, int many, float life)
        {
            for (int i = 0; i < (Light ? 2 : many); i++) { float a = 6.2832f * (i + Rnd(-0.18f, 0.18f)) / many; var d = Flat3(a); Swirl(at + d * s * 0.18f + Vector3.up * s * Rnd(0.03f, 0.10f), d, Vector3.up, s * reach * Rnd(0.45f, 0.75f), s * Rnd(0.09f, 0.16f), s * Rnd(0.020f, 0.032f), life * Rnd(0.85f, 1.2f), Rnd(0f, 0.04f)); }
        }

        /// <summary>Coluna de fitas em hélice entre duas alturas (em corpos).</summary>
        private void Column(Vector3 at, float low, float high, float s, float alpha, float t, float seed, Vector3 fwd, float spin)
        {
            if (high - low < 0.05f || alpha <= 0.01f) return; int n = Light ? 1 : 5; for (int i = 0; i < n; i++)
            {
                _way.Clear(); float a0 = i * 1.257f + t * 19f * spin; for (int j = 0; j <= 26; j++) { float u = j / 26f, h = Mathf.Lerp(low, high, spin > 0f ? u : 1f - u), r = s * (0.13f + 0.05f * i * 0.5f) * (0.55f + 0.45f * Mathf.Sin(u * 3.1416f)), a = a0 + h * 2.6f; _way.Add(at + Vector3.up * h * s + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r)); } Gale(s * (i == 0 ? 0.050f : 0.020f), alpha * (i == 0 ? 0.8f : 1f), seed + i, fwd);
            }
        }

        // ---------------------------------------------------------------- Pressa

        private sealed class Haste { public object Key; public Transform Body; public float Size, Level, Fed, Next, Seed, Age; public Vector3 Last; }
        /// <summary>Mantém o vento nos pés de quem está com Pressa neste quadro.</summary>
        public void KeepHaste(object key, Transform body, float size, float level)
        {
            var h = _hastes.Find(x => x.Key == key); if (h == null) { if (level <= 0.01f || body == null) return; _hastes.Add(h = new Haste { Key = key, Seed = Rnd(0f, 9f), Last = body.position }); } h.Body = body; h.Size = size; h.Level = level; h.Fed = 0f;
        }
        private bool StepHaste(Haste h, float dt, Vector3 fwd)
        {
            if ((h.Fed += dt) > 0.12f || h.Level <= 0.01f || h.Body == null) return false; h.Age += dt; float s = h.Size, l = h.Level; Vector3 at = h.Body.position, go = at - h.Last; h.Last = at; bool moving = dt > 0f && go.magnitude / dt > 0.3f * s;
            for (int i = 0; i < (Light ? 1 : 3); i++) { float a = h.Seed + i * 2.094f + h.Age * 7.5f, r = s * (0.25f + 0.02f * Mathf.Sin(h.Age * 3f + i)); Hoop(at + Vector3.up * s * (0.05f + 0.07f * i), Vector3.right * r, Vector3.forward * r, a, 2.1f, s * 0.014f * l, 0.80f * l, h.Seed + i, fwd, Vector3.up * s * 0.05f); }
            if (Light || !moving) return true; var back = -go.normalized; for (h.Next -= dt; h.Next <= 0f; h.Next += 0.09f) { var side = Vector3.Cross(Vector3.up, back); var c = Swirl(at + side * s * Rnd(-0.16f, 0.16f) + Vector3.up * s * Rnd(0.05f, 0.5f), back, Vector3.up, s * Rnd(0.22f, 0.40f), s * Rnd(0.04f, 0.07f), s * 0.014f, 0.42f); c.Alpha = 0.9f * l; } return true;
        }
    }
}
