using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Efeitos das magias físicas (2026-12-26, escolhas do Marcus): o estouro de haki da Fúria, a batida e as lascas da
    /// Pele de pedra e do Escudo mágico, a onda da Esquiva perfeita e as fitas de vento do Teleguiado. Só desenho, na mesma malha do Dash.
    /// </summary>
    public sealed partial class DashFx
    {
        /// <summary>Raio quebrado: miolo escuro e borda colorida, com um desenho novo a cada poucos centésimos.</summary>
        private sealed class Bolt { public Vector3 A, B; public float Width, Age, Life, Wait; public int Seed; public Color Core, Halo; }
        /// <summary>Anel que abre: deitado no chão ou de frente para a câmera.</summary>
        private sealed class Ring { public Vector3 At; public float R0, R1, Width, Age, Life, Wait, Alpha, Rough, Seed; public Color Color; public bool Facing; }
        /// <summary>Lasca: voa solta e cai, ou (com Body) é puxada para o corpo.</summary>
        private sealed class Shard { public Vector3 Pos, Vel, From, Off; public Transform Body; public float Size, Turn, Spin, Age, Life, Wait, Weight; public Color Color; }
        /// <summary>Onda que roda no chão em volta do corpo. Vive enquanto o corpo a alimenta.</summary>
        private sealed class Tide { public Transform Body; public float Size, Strength, Phase, Fed; }
        /// <summary>Parede de água que empurra o corpo na esquiva automática.</summary>
        private sealed class Surge { public Transform Body; public Vector3 Dir, Last; public float Size, Age, Life; }
        /// <summary>Fitas de vento em espiral ao longo da flecha ou da arma.</summary>
        private sealed class Wrap { public object Key; public Transform Flying; public float Length; public Vector3 A, B; public float Size, Strength, Grow, Phase, Fed; }
        private sealed class Veil { public float Age, Life, Alpha; public Color Color; }

        private readonly List<Bolt> _bolts = new List<Bolt>();
        private readonly List<Ring> _rings = new List<Ring>();
        private readonly List<Shard> _shards = new List<Shard>();
        private readonly List<Tide> _tides = new List<Tide>();
        private readonly List<Surge> _surges = new List<Surge>();
        private readonly List<Wrap> _wraps = new List<Wrap>();
        private Veil _veil;
        private int SpellCount => _bolts.Count + _rings.Count + _shards.Count + _tides.Count + _surges.Count + _wraps.Count + (_veil != null ? 1 : 0);

        public static readonly Color HakiCore = new Color(0.05f, 0.01f, 0.03f), HakiEdge = new Color(0.86f, 0.07f, 0.12f);
        public static readonly Color Steel = new Color(0.86f, 0.88f, 0.92f), Indigo = new Color(0.42f, 0.48f, 1f);
        private static readonly Color Water = new Color(0.20f, 0.52f, 0.86f), Shallow = new Color(0.52f, 0.84f, 0.98f), Foam = new Color(0.95f, 0.99f, 1f), Breeze = new Color(0.86f, 0.99f, 0.95f);

        // ---------------------------------------------------------------- momentos das magias

        /// <summary>Fúria: o estouro. Raios negros de borda vermelha, a onda de choque no chão, pedras que sobem e a tela que escurece num piscar.</summary>
        public void Haki(Vector3 at, float size)
        {
            Ground(at, size, 0.10f, 1.55f, 0.13f, 0.40f, 0f, HakiCore, 0.80f, 0.16f);
            Ground(at, size, 0.06f, 1.20f, 0.05f, 0.34f, 0.05f, HakiEdge, 0.90f, 0.10f);
            for (int i = 0; i < (Light ? 8 : 18); i++)
            {   // a poeira corre para fora, rente ao chão
                float a = 2f * Mathf.PI * (i + Rnd(-0.3f, 0.3f)) / (Light ? 8f : 18f); var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Add(at + d * size * 0.20f, (d * Rnd(3.2f, 5.0f) + Vector3.up * Rnd(0.1f, 0.4f)) * size, size * 0.03f, size * Rnd(0.08f, 0.14f), Rnd(0.35f, 0.55f), 0.42f, Dust * 0.72f, Rnd(0f, 0.03f));
            }
            if (Light) return;
            Ground(at, size, 0.05f, 0.85f, 0.03f, 0.30f, 0.12f, HakiEdge, 0.75f, 0.08f);
            Vector3 chest = at + Vector3.up * size * 0.55f;
            _rings.Add(new Ring { At = chest, R0 = size * 0.10f, R1 = size * 1.05f, Width = size * 0.035f, Life = 0.24f, Alpha = 0.55f, Rough = 0.05f, Seed = Rnd(0f, 6.28f), Color = HakiEdge, Facing = true });
            for (int i = 0; i < 15; i++)
            {   // em volta do corpo todo, com sobra para os que nascem depois
                float a = 2f * Mathf.PI * (i + Rnd(-0.35f, 0.35f)) / 15f, far = Rnd(0.55f, 1.10f) * size;
                Vector3 d = _right * Mathf.Cos(a) + _up * Mathf.Sin(a);
                Strike(chest + d * size * Rnd(0.10f, 0.22f), chest + d * far, size * Rnd(0.010f, 0.020f), Rnd(0.14f, 0.26f), i < 9 ? Rnd(0f, 0.04f) : Rnd(0.08f, 0.24f));
            }
            for (int i = 0; i < 6; i++)
            {   // e rente ao chão
                float a = 2f * Mathf.PI * (i + Rnd(-0.3f, 0.3f)) / 6f; var d = new Vector3(Mathf.Cos(a), 0.03f, Mathf.Sin(a));
                Strike(at + d * size * 0.22f + Vector3.up * size * 0.03f, at + d * size * Rnd(0.8f, 1.3f) + Vector3.up * size * 0.03f, size * 0.013f, Rnd(0.16f, 0.28f), Rnd(0.02f, 0.14f));
            }
            for (int i = 0; i < 14; i++)
            {
                float a = Rnd(0f, 6.28f), r = Rnd(0.18f, 0.75f) * size; var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                _shards.Add(new Shard { Pos = at + d * r, Vel = (Vector3.up * Rnd(1.4f, 2.8f) + d * Rnd(0f, 0.6f)) * size, Size = size * Rnd(0.012f, 0.030f), Turn = Rnd(0f, 6.28f), Spin = Rnd(-9f, 9f), Life = Rnd(0.45f, 0.75f), Wait = Rnd(0f, 0.06f), Weight = 3.6f * size, Color = Dust * Rnd(0.30f, 0.48f) });
            }
            _veil = new Veil { Life = 0.34f, Alpha = 0.34f, Color = HakiCore };
        }

        /// <summary>Raiozinho entre dois pontos da arma: a Fúria à espera do golpe.</summary>
        public void Crackle(Vector3 a, Vector3 b, float size, float force)
        {
            if (Light) return;
            float k0 = Rnd(0f, 0.55f), k1 = k0 + Rnd(0.25f, 0.45f); Vector3 off = (_right * Rnd(-1f, 1f) + _up * Rnd(-1f, 1f)) * size * 0.05f;
            Strike(Vector3.Lerp(a, b, k0) + off, Vector3.Lerp(a, b, k1) - off * 0.6f, size * 0.007f * (0.7f + force), Rnd(0.09f, 0.16f), 0f);
        }

        /// <summary>A arma com a Fúria acertou: a carga sai pelo ponto do golpe.</summary>
        public void HakiHit(Vector3 at, float size)
        {
            if (Light) return;
            _puffs.Add(new Puff { Pos = at, R0 = size * 0.12f, R1 = size * 0.34f, Life = 0.14f, Alpha = 0.95f, Color = HakiEdge, Seed = Rnd(0f, 6.28f), Star = true });
            for (int i = 0; i < 8; i++)
            {
                float a = 2f * Mathf.PI * (i + Rnd(-0.3f, 0.3f)) / 8f; Vector3 d = _right * Mathf.Cos(a) + _up * Mathf.Sin(a);
                Strike(at + d * size * 0.08f, at + d * size * Rnd(0.32f, 0.60f), size * Rnd(0.009f, 0.016f), Rnd(0.12f, 0.22f), Rnd(0f, 0.05f));
            }
        }

        /// <summary>Lascas de metal saem do chão e correm para o corpo; chegam todas em <paramref name="seconds"/> s.</summary>
        public void Gather(Transform body, float size, Color color, float seconds)
        {
            if (Light) return;
            for (int i = 0; i < 22; i++)
            {
                float a = Rnd(0f, 6.28f), r = Rnd(0.45f, 0.95f) * size, wait = Rnd(0f, seconds * 0.45f); var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                _shards.Add(new Shard { Body = body, From = d * r + Vector3.up * size * 0.02f, Off = d * size * 0.08f + Vector3.up * size * Rnd(0.12f, 0.75f), Size = size * Rnd(0.012f, 0.026f), Turn = Rnd(0f, 6.28f), Spin = Rnd(-14f, 14f), Life = seconds - wait, Wait = wait, Color = color * Rnd(0.55f, 1f) });
            }
        }

        /// <summary>A batida que solta o metal: estrela e faíscas em <paramref name="at"/> e o anel no chão embaixo do corpo.</summary>
        public void Clang(Vector3 at, Vector3 feet, float size, Color color)
        {
            Ground(feet, size, 0.12f, 0.95f, 0.07f, 0.32f, 0f, color, 0.60f, 0.05f);
            for (int i = 0; i < 10; i++)
            {
                float a = 2f * Mathf.PI * (i + Rnd(-0.3f, 0.3f)) / 10f; var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Add(feet + d * size * 0.22f, (d * Rnd(1.6f, 2.8f) + Vector3.up * 0.2f) * size, size * 0.03f, size * Rnd(0.06f, 0.10f), Rnd(0.3f, 0.45f), 0.40f, Dust, 0f);
            }
            if (Light) return;
            _puffs.Add(new Puff { Pos = at, R0 = size * 0.10f, R1 = size * 0.30f, Life = 0.13f, Alpha = 0.95f, Color = Color.Lerp(color, Color.white, 0.35f), Seed = Rnd(0f, 6.28f), Star = true });
            for (int i = 0; i < 14; i++)
            {
                float a = 2f * Mathf.PI * (i + Rnd(-0.4f, 0.4f)) / 14f; Vector3 d = _right * Mathf.Cos(a) + _up * Mathf.Sin(a);
                _lines.Add(new Line { Off = d * size * Rnd(1.4f, 2.6f), Dir = d, Head = at + d * size * 0.15f, Tail = at + d * size * 0.09f, Width = size * Rnd(0.008f, 0.016f), Life = Rnd(0.18f, 0.32f), Free = true, Front = true, Color = Color.Lerp(color, Color.white, Rnd(0f, 0.6f)) });
            }
        }

        /// <summary>O bloqueio da barreira: faíscas curtas e um anel de frente para a câmera.</summary>
        public void Guarded(Vector3 at, float size, Color color)
        {
            if (Light) return;
            _rings.Add(new Ring { At = at, R0 = size * 0.10f, R1 = size * 0.48f, Width = size * 0.030f, Life = 0.22f, Alpha = 0.80f, Rough = 0.03f, Seed = Rnd(0f, 6.28f), Color = color, Facing = true });
            for (int i = 0; i < 9; i++)
            {
                float a = 2f * Mathf.PI * (i + Rnd(-0.4f, 0.4f)) / 9f; Vector3 d = _right * Mathf.Cos(a) + _up * Mathf.Sin(a);
                _lines.Add(new Line { Off = d * size * Rnd(1.0f, 1.9f), Dir = d, Head = at + d * size * 0.16f, Tail = at + d * size * 0.10f, Width = size * Rnd(0.008f, 0.014f), Life = Rnd(0.14f, 0.24f), Free = true, Front = true, Color = color });
            }
        }

        /// <summary>A barreira quebrou: o metal se parte e cai.</summary>
        public void Shatter(Vector3 feet, float size, Color color)
        {
            for (int i = 0; i < (Light ? 6 : 26); i++)
            {
                float a = Rnd(0f, 6.28f); var d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                _shards.Add(new Shard { Pos = feet + d * size * 0.14f + Vector3.up * size * Rnd(0.20f, 0.90f), Vel = (d * Rnd(0.8f, 2.4f) + Vector3.up * Rnd(0.3f, 1.6f)) * size, Size = size * Rnd(0.018f, 0.045f), Turn = Rnd(0f, 6.28f), Spin = Rnd(-16f, 16f), Life = Rnd(0.45f, 0.75f), Weight = 6.5f * size, Color = Color.Lerp(color * 0.45f, color, Rnd(0f, 1f)) });
            }
            if (!Light) Guarded(feet + Vector3.up * size * 0.55f, size * 1.4f, color);
        }

        /// <summary>Mantém a onda em volta do corpo neste quadro. <paramref name="strength"/>: 0 apagada, 0,25 à espera, 1 no gesto.</summary>
        public void KeepTide(Transform body, float size, float strength)
        {
            var t = _tides.Find(x => x.Body == body);
            if (t == null) { if (strength <= 0.01f) return; _tides.Add(t = new Tide { Body = body, Phase = Rnd(0f, 6.28f) }); }
            t.Size = size; t.Strength = strength; t.Fed = 0f;
        }

        /// <summary>A esquiva automática: a onda se levanta atrás do corpo e o empurra para fora do golpe.</summary>
        public void Push(Transform body, Vector3 dir, float size)
        {
            if (Light) return;
            dir.y = 0f; dir = dir.sqrMagnitude > 1e-4f ? dir.normalized : -body.forward;
            _surges.Add(new Surge { Body = body, Dir = dir, Last = body.position, Size = size, Life = 0.55f });
        }

        /// <summary>Mantém as fitas de vento entre dois pontos neste quadro. <paramref name="grow"/>: quanto da espiral já nasceu, a partir de A.</summary>
        public void KeepWrap(object key, Vector3 a, Vector3 b, float size, float strength, float grow)
        {
            if (Light) return;
            var w = _wraps.Find(x => x.Key == key);
            if (w == null) { if (strength <= 0.01f) return; _wraps.Add(w = new Wrap { Key = key, Phase = Rnd(0f, 6.28f) }); }
            w.A = a; w.B = b; w.Size = size; w.Strength = strength; w.Grow = Mathf.Clamp01(grow); w.Fed = 0f;
        }

        /// <summary>As fitas de vento acompanham um projétil até ele chegar (some com ele).</summary>
        public void Escort(Transform flying, float size, float length)
        {
            if (Light || flying == null) return;
            _wraps.Add(new Wrap { Key = flying, Flying = flying, Size = size, Length = length * size, Strength = 0.9f, Grow = 1f, Phase = Rnd(0f, 6.28f), A = flying.position, B = flying.position });
        }

        /// <summary>Sopro: tufos pequenos que saem da boca e correm ao longo da flecha.</summary>
        public void Breath(Vector3 mouth, Vector3 dir, float size)
        {
            if (Light) return;
            Add(mouth, (dir * Rnd(1.8f, 3.0f) + _up * Rnd(-0.25f, 0.25f) + _right * Rnd(-0.25f, 0.25f)) * size, size * 0.012f, size * Rnd(0.030f, 0.055f), Rnd(0.20f, 0.34f), 0.55f, Breeze, 0f);
        }

        private void Ground(Vector3 at, float size, float r0, float r1, float width, float life, float wait, Color color, float alpha, float rough) =>
            _rings.Add(new Ring { At = at + Vector3.up * 0.05f, R0 = size * r0, R1 = size * r1, Width = size * width, Life = life, Wait = wait, Color = color, Alpha = alpha, Rough = rough, Seed = Rnd(0f, 6.28f) });

        private void Strike(Vector3 a, Vector3 b, float width, float life, float wait) =>
            _bolts.Add(new Bolt { A = a, B = b, Width = width, Life = life, Wait = wait, Seed = (int)Rnd(0f, 30000f), Core = HakiCore, Halo = HakiEdge });

        // ---------------------------------------------------------------- quadro a quadro

        private void StepSpells(float dt, Vector3 fwd)
        {
            for (int i = _tides.Count - 1; i >= 0; i--)
            {
                var t = _tides[i];
                if (t.Body == null || (t.Fed += dt) > 0.12f || t.Strength <= 0.01f) { _tides.RemoveAt(i); continue; }
                t.Phase += dt * Mathf.Lerp(1.5f, 11f, t.Strength);
                DrawTide(t);
                if (t.Strength > 0.6f && !Light && Rnd(0f, 1f) < dt * 40f)
                {   // respingos da crista
                    var d = new Vector3(Mathf.Cos(t.Phase), 0f, Mathf.Sin(t.Phase));
                    Add(t.Body.position + d * t.Size * 0.40f + Vector3.up * t.Size * 0.12f, (d * 0.9f + Vector3.up * Rnd(0.8f, 1.7f)) * t.Size, t.Size * 0.008f, t.Size * Rnd(0.014f, 0.028f), Rnd(0.25f, 0.40f), 0.85f, Foam, 0f);
                }
            }
            for (int i = _surges.Count - 1; i >= 0; i--)
            {
                var s = _surges[i]; s.Age += dt;
                if (s.Body == null || s.Age >= s.Life) { _surges.RemoveAt(i); continue; }
                Vector3 went = s.Body.position - s.Last; went.y = 0f; s.Last = s.Body.position;
                if (went.magnitude > 0.02f * s.Size) s.Dir = Vector3.Slerp(s.Dir, went.normalized, 1f - Mathf.Exp(-18f * dt)).normalized;   // atrás de quem se move, para onde ele for
                DrawSurge(s);
                if (Rnd(0f, 1f) < dt * 50f) Add(s.Body.position - s.Dir * s.Size * 0.32f + Vector3.up * s.Size * Rnd(0.1f, 0.35f), (Vector3.up * Rnd(0.5f, 1.4f) - s.Dir * Rnd(0f, 0.6f) + Vector3.Cross(Vector3.up, s.Dir) * Rnd(-0.8f, 0.8f)) * s.Size, s.Size * 0.01f, s.Size * Rnd(0.018f, 0.035f), Rnd(0.25f, 0.4f), 0.85f, Foam, 0f);
            }
            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                var r = _rings[i];
                if (r.Wait > 0f) { r.Wait -= dt; continue; }
                if ((r.Age += dt) >= r.Life) { _rings.RemoveAt(i); continue; }
                DrawRing(r, fwd);
            }
            for (int i = _shards.Count - 1; i >= 0; i--)
            {
                var s = _shards[i];
                if (s.Wait > 0f) { s.Wait -= dt; continue; }
                if ((s.Age += dt) >= s.Life || (s.Body == null && !ReferenceEquals(s.Body, null))) { _shards.RemoveAt(i); continue; }
                s.Turn += s.Spin * dt;
                if (s.Body != null)
                {   // sobe devagar e acelera para o corpo
                    float k = s.Age / s.Life; Vector3 mid = s.From + Vector3.up * s.Off.y * 0.7f;
                    s.Pos = s.Body.position + Vector3.Lerp(Vector3.Lerp(s.From, mid, Mathf.Sqrt(k)), s.Off, k * k * k);
                }
                else { s.Vel += Vector3.down * s.Weight * dt; s.Pos += s.Vel * dt; }
                DrawShard(s, fwd);
            }
            for (int i = _wraps.Count - 1; i >= 0; i--)
            {
                var w = _wraps[i];
                if (w.Flying != null) { w.Fed = 0f; w.A = w.Flying.position - w.Flying.forward * w.Length * 0.68f; w.B = w.A + w.Flying.forward * w.Length; }   // a cauda fica para trás
                if ((w.Flying == null && !ReferenceEquals(w.Flying, null)) || (w.Fed += dt) > 0.12f || w.Strength <= 0.01f) { _wraps.RemoveAt(i); continue; }
                w.Phase += dt * Mathf.Lerp(4f, 15f, w.Strength);
                DrawWrap(w, fwd);
            }
            for (int i = _bolts.Count - 1; i >= 0; i--)
            {
                var b = _bolts[i];
                if (b.Wait > 0f) { b.Wait -= dt; continue; }
                if ((b.Age += dt) >= b.Life) { _bolts.RemoveAt(i); continue; }
                DrawBolt(b, fwd);
            }
            if (_veil != null)
            {
                if ((_veil.Age += dt) >= _veil.Life) _veil = null;
                else
                {   // um pano escuro entre a câmera e a cena
                    float k = _veil.Age / _veil.Life; Color c = A(_veil.Color, _veil.Alpha * (1f - k) * Mathf.Clamp01(k / 0.12f)); Vector3 at = _eye + fwd * 2f, r = _right * 90f, u = _up * 90f;
                    Quad(at - r - u, at + r - u, at + r + u, at - r + u, c, c, c, c);
                }
            }
        }

        /// <summary>Sorteio estável por raio e por momento: o desenho muda aos saltos, não a cada quadro.</summary>
        private static float Hash(int n) { n = (n << 13) ^ n; return 1f - ((n * (n * n * 15731 + 789221) + 1376312589) & 0x7fffffff) / 1073741824f; }

        private void DrawBolt(Bolt b, Vector3 fwd)
        {
            const int N = 7; float k = b.Age / b.Life, grow = Mathf.Clamp01(k / 0.25f), fade = 1f - k * k; int seed = b.Seed + 131 * (int)(b.Age / 0.045f);
            Vector3 d = b.B - b.A, side = Vector3.Cross(d, fwd).normalized, front = -fwd * 6f; float len = d.magnitude; if (len < 1e-4f) return;
            Vector3 P(int i, int s) => b.A + d * (i / (float)N) + side * Hash(seed + s + i * 17) * len * 0.13f * (i == 0 || i == N ? 0.2f : 1f) + front;
            for (int pass = 0; pass < 2; pass++)
            {
                Color c = pass == 0 ? A(b.Halo, 0.80f * fade) : A(b.Core, fade); float w = b.Width * (pass == 0 ? 1.9f : 1.25f) * (0.6f + 0.4f * fade); int last = Mathf.Max(1, Mathf.CeilToInt(N * grow));
                Zig(i => P(i, 0), last, N, side, w, c);
                if (last >= 4)
                {   // um galho mais fino
                    int from = 2 + Mathf.Abs(b.Seed) % 2; Vector3 root = P(from, 0), tip = root + (d * 0.32f + side * Mathf.Sign(Hash(b.Seed)) * len * 0.30f);
                    Zig(i => Vector3.Lerp(root, tip, i / 3f) + side * Hash(seed + 900 + i * 31) * len * 0.05f * (i == 0 ? 0f : 1f), 3, 3, side, w * 0.6f, c);
                }
            }
        }

        /// <summary>Risco quebrado que afina até a ponta.</summary>
        private void Zig(System.Func<int, Vector3> at, int last, int n, Vector3 side, float w, Color c)
        {
            for (int i = 0; i < last; i++)
            {
                float w0 = w * (1f - 0.85f * i / n), w1 = w * (1f - 0.85f * (i + 1) / n); Vector3 a = at(i), b = at(i + 1);
                Quad(a - side * w0, a + side * w0, b + side * w1, b - side * w1, c, c, c, c);
            }
        }

        private void DrawRing(Ring g, Vector3 fwd)
        {
            const int N = 44; float k = g.Age / g.Life, e = 1f - (1f - k) * (1f - k), r = Mathf.Lerp(g.R0, g.R1, e), w = g.Width * (1f - 0.55f * k), a = g.Alpha * (1f - k) * Mathf.Clamp01(k / 0.06f);
            Vector3 x = g.Facing ? _right : Vector3.right, y = g.Facing ? _up : Vector3.forward, at = g.Facing ? g.At - fwd * 5f : g.At; int n = _v.Count; Color mid = A(g.Color, a), none = A(g.Color, 0f);
            for (int i = 0; i <= N; i++)
            {
                float t = 2f * Mathf.PI * i / N, rough = 1f + g.Rough * (Mathf.Sin(t * 5f + g.Seed) * 0.6f + Mathf.Sin(t * 11f + g.Seed * 2.1f) * 0.4f); Vector3 d = x * Mathf.Cos(t) + y * Mathf.Sin(t);
                _v.Add(at + d * (r * rough - w * 1.6f)); _v.Add(at + d * r * rough); _v.Add(at + d * (r * rough + w * 0.6f)); _c.Add(none); _c.Add(mid); _c.Add(none);
            }
            Strip(n, N, 3);
        }

        /// <summary>Liga colunas de <paramref name="rows"/> pontos, N+1 colunas a partir do vértice <paramref name="n"/>.</summary>
        private void Strip(int n, int cols, int rows)
        {
            for (int i = 0; i < cols; i++)
                for (int j = 0; j + 1 < rows; j++)
                {
                    int a = n + i * rows + j, b = a + rows;
                    _t.Add(a); _t.Add(a + 1); _t.Add(b + 1); _t.Add(a); _t.Add(b + 1); _t.Add(b);
                }
        }

        private void DrawShard(Shard s, Vector3 fwd)
        {
            float k = s.Age / s.Life, a = s.Body != null ? Mathf.Clamp01(k / 0.15f) : 1f - k * k * k; Vector3 x = _right * Mathf.Cos(s.Turn) + _up * Mathf.Sin(s.Turn), y = -_right * Mathf.Sin(s.Turn) + _up * Mathf.Cos(s.Turn), at = s.Pos - fwd * 0.4f;
            Color lit = A(Color.Lerp(s.Color, Color.white, 0.35f), a), dark = A(s.Color * 0.6f, a); float z = s.Size;
            Quad(at - x * z, at + y * z * 0.55f, at + x * z * 1.3f, at + y * z * 0.05f, lit, lit, lit, lit);
            Quad(at - x * z, at + y * z * 0.05f, at + x * z * 1.3f, at - y * z * 0.45f, dark, dark, dark, dark);
        }

        private void DrawTide(Tide t)
        {
            const int N = 56; float s = t.Strength, size = t.Size, alive = Mathf.Clamp01(0.10f + s * 1.5f); Vector3 at = t.Body.position + Vector3.up * 0.05f; int n = _v.Count;
            for (int i = 0; i <= N; i++)
            {
                float q = 2f * Mathf.PI * i / N, c1 = 0.5f + 0.5f * Mathf.Cos(q - t.Phase), c2 = 0.5f + 0.5f * Mathf.Cos(q - t.Phase - 2.9f), crest = Mathf.Pow(c1, 5f) + 0.65f * Mathf.Pow(c2, 7f);
                float tail = 0.25f + 0.75f * Mathf.Max(Mathf.Repeat((t.Phase - q) / 6.2832f, 1f) < 0.5f ? 1f - 2f * Mathf.Repeat((t.Phase - q) / 6.2832f, 1f) : 0f, crest);   // a crista deixa um rastro que afina
                float r = size * (0.40f + 0.015f * Mathf.Sin(3f * q + 2f * t.Phase)), h = size * (0.012f + 0.25f * crest * s); var d = new Vector3(Mathf.Cos(q), 0f, Mathf.Sin(q));
                float a = alive * tail;
                _v.Add(at + d * r * 0.80f); _c.Add(A(Water, 0f));
                _v.Add(at + d * r * 0.96f); _c.Add(A(Water, 0.42f * a));
                _v.Add(at + d * r * 1.10f + Vector3.up * h * 0.55f); _c.Add(A(Shallow, 0.72f * a));
                _v.Add(at + d * r * (1.04f - 0.10f * crest * s) + Vector3.up * h); _c.Add(A(Foam, 0.95f * a));
                _v.Add(at + d * r * 1.24f); _c.Add(A(Water, 0f));
            }
            Strip(n, N, 5);
        }

        private void DrawSurge(Surge s)
        {
            const int N = 22; float k = s.Age / s.Life, up = Mathf.Sin(Mathf.PI * Mathf.Sqrt(k)), a = up * (1f - 0.3f * k), size = s.Size; Vector3 back = -s.Dir, side = Vector3.Cross(Vector3.up, s.Dir), at = s.Body.position + Vector3.up * 0.05f; int n = _v.Count;
            for (int i = 0; i <= N; i++)
            {   // meia-lua atrás do corpo; a crista dobra por cima dele
                float t = Mathf.Lerp(-1.35f, 1.35f, i / (float)N), w = Mathf.Cos(t * 1.1f), h = size * 0.50f * up * Mathf.Max(0.04f, w) * (1f + 0.10f * Mathf.Sin(t * 9f + s.Age * 22f)); Vector3 d = back * Mathf.Cos(t) + side * Mathf.Sin(t);
                float e = a * Mathf.Clamp01(w * 1.8f + 0.15f);
                _v.Add(at + d * size * 0.62f); _c.Add(A(Water, 0f));
                _v.Add(at + d * size * 0.46f + Vector3.up * h * 0.35f); _c.Add(A(Water, 0.62f * e));
                _v.Add(at + d * size * 0.40f + Vector3.up * h * 0.80f); _c.Add(A(Shallow, 0.75f * e));
                _v.Add(at + d * size * 0.32f + Vector3.up * h); _c.Add(A(Foam, 0.95f * e));
                _v.Add(at + d * size * 0.22f + Vector3.up * h * 0.86f); _c.Add(A(Foam, 0.25f * e));
            }
            Strip(n, N, 5);
        }

        private void DrawWrap(Wrap w, Vector3 fwd)
        {
            const int N = 26; Vector3 axis = w.B - w.A; float len = axis.magnitude; if (len < 1e-4f) return; axis /= len;
            Vector3 x = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized, y = Vector3.Cross(axis, x); float turns = 2.2f * 2f * Mathf.PI;
            for (int strand = 0; strand < 3; strand++)
            {
                float off = strand * 2.094f; int n = _v.Count; Vector3 last = Vector3.zero;
                Vector3 P(float u) { float ang = off + u * turns - w.Phase, r = w.Size * (0.022f + 0.034f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(u * 0.9f)) + 0.05f * Mathf.Max(0f, u - 0.92f) * 6f) * (0.6f + 0.6f * w.Strength); return w.A + axis * len * 1.12f * u + (x * Mathf.Cos(ang) + y * Mathf.Sin(ang)) * r; }
                for (int i = 0; i <= N; i++)
                {
                    float u = i / (float)N * w.Grow; Vector3 p = P(u); last = P(u + 0.02f) - p;
                    float taper = Mathf.Sin(Mathf.PI * Mathf.Clamp01(i / (float)N)), beat = 0.55f + 0.45f * Mathf.Sin(u * 9f - w.Phase * 1.3f + off); Vector3 wd = Vector3.Cross(last.normalized, fwd).normalized * w.Size * 0.013f * (0.5f + 0.8f * w.Strength) * taper;
                    Color c = A(Color.Lerp(Breeze, Color.white, beat * 0.6f), Mathf.Clamp01(0.25f + w.Strength) * 0.85f * taper * beat); p -= fwd * 0.25f;
                    _v.Add(p - wd); _v.Add(p + wd); _c.Add(c); _c.Add(c);
                }
                Strip(n, N, 2);
            }
        }
    }
}
