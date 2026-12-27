using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Visão arcana (2026-12-27, escolhas do Marcus): terceiro olho na testa e o grande olho de runas atrás de quem conjura, que percorre o campo e pisca antes de sumir;
    /// depois, o olho pequeno que fica sobre a cabeça. Só desenho: nada aqui é lido pela regra.
    /// </summary>
    public sealed partial class DashFx
    {
        public static readonly Tone Arcane = new Tone(new Color(0.50f, 0.26f, 1f), new Color(0.93f, 0.84f, 1f));

        /// <summary>Quanto o corpo flutua, em corpos, no instante do gesto.</summary>
        public static float SightFloat(float t) => t < 0.20f ? 0f : 0.16f * Ease01((t - 0.20f) / 0.30f) * (1f - Ease01((t - 0.98f) / 0.22f)) * (1f + 0.10f * Mathf.Sin(t * 6f));
        private const float SightEnd = 1.45f;

        /// <summary>Um olho virado para a câmera. <paramref name="look"/>: para onde olha, em −1..1.</summary>
        private void DrawEye(Vector3 at, float w, float open, Vector2 look, float alpha, float seed, Vector3 fwd, float tilt = 0f)
        {
            if (open <= 0.01f || alpha <= 0.01f) return; Vector3 x = _right, y = _up; if (tilt != 0f) { float s = Mathf.Sin(tilt), c = Mathf.Cos(tilt); (x, y) = (x * c + y * s, y * c - x * s); }
            float pack = Mathf.Round(Mathf.Clamp(look.y, -1f, 1f) * 4f) * 4f + Mathf.Clamp(look.x, -1f, 1f); Sheet(at, x * w, y * w, Fk.Eye, seed, 0f, open, pack, Arcane.Outer, Arcane.Core, alpha);
        }
        /// <summary>Direção do olhar até um ponto do mundo, na tela.</summary>
        private Vector2 Gaze(Vector3 from, Vector3 to, float s) { var d = to - from; return new Vector2(Mathf.Clamp(Vector3.Dot(d, _right) / (3f * s), -1f, 1f), Mathf.Clamp(Vector3.Dot(d, _up) / (3f * s), -1f, 1f)); }

        private bool StepSight(Cast c, float dt, Vector3 fwd)
        {
            float s = c.Size, t = c.T; Vector3 brow = c.Hand(), feet = c.Owner is Component o ? o.transform.position : brow, up = Vector3.up; const float Hit = 0.62f, Blink = 1.06f;
            if (c.Step == 0) { c.Step = 1; Say("sfx_sight_gather"); c.Last = feet; Haze(feet, s * 0.25f, s * 0.60f, 0.40f, 0.8f, 0f, true); }
            if (t < 0.36f && !Light) for (c.Next -= dt; c.Next <= 0f; c.Next += 0.012f) { var d = Ball3(); d.y = Mathf.Abs(d.y); var p = brow + d * s * Rnd(0.45f, 0.85f); Spark(p, (brow - p) / 0.22f, Arcane, s * Rnd(0.006f, 0.011f), 0.22f, 0f, 0f, 0f); }   // a luz corre para a testa
            float open = Ease01((t - 0.24f) / 0.20f) * (1f - Ease01((t - 1.18f) / 0.18f)); if (Light) open = 0f;
            // runas no chão, sob o corpo que flutua
            float ring = Ease01((t - 0.10f) / 0.35f), fade = 1f - Ease01((t - 1.12f) / 0.30f); if (!Light) { float r = s * 0.62f * (0.7f + 0.3f * ring); Sheet(c.Last + up * 0.05f, Vector3.right * r, Vector3.forward * r, Fk.Runes, c.Seed, 0f, ring, 0.35f, Arcane.Outer, Arcane.Core, fade); }
            // o grande olho, atrás e acima, com o anel de runas em volta
            Vector3 big = c.Last + up * s * (1.66f + 0.03f * Mathf.Sin(t * 3f)) + fwd * s * 0.45f; float wide = s * 1.35f, shut = t > Blink && t < Blink + 0.14f ? Mathf.Abs((t - Blink) / 0.07f - 1f) : 1f, lids = open * shut; float sweep = Mathf.Sin(Mathf.Clamp01((t - 0.50f) / 0.52f) * 6.2832f);
            if (!Light)
            {
                Sheet(big + fwd * 0.05f, _right * wide * 0.98f * open, _up * wide * 0.98f * open, Fk.Runes, c.Seed + 4f, 0f, Mathf.Clamp01((t - 0.20f) / 0.30f), 1f, Arcane.Outer, Arcane.Core, 0.90f * fade * open); Sheet(big, _right * wide * 1.3f, _up * wide * 1.3f, Fk.Glow, 0f, 0f, 0.2f, 1f, Arcane.Outer, Arcane.Core, 0.55f * open * fade);
                DrawEye(big, wide * 0.88f, lids, new Vector2(sweep, -0.35f + 0.25f * Mathf.Cos(t * 5f)), Mathf.Clamp01(open * 1.6f), c.Seed, fwd);
            }
            // o terceiro olho, em pé na testa, e os olhos acesos
            DrawEye(brow - fwd * 0.6f, s * 0.115f, Light ? Ease01((t - 0.1f) / 0.1f) : lids, new Vector2(sweep * 0.8f, 0f), fade, c.Seed + 2f, fwd); if (open > 0.05f) { Sheet(brow - fwd * 0.55f, _right * s * 0.24f, _up * s * 0.24f, Fk.Glow, 0f, 0f, 0.7f, 1f, Arcane.Outer, Arcane.Core, 0.7f * open); Glim(brow, s * 2.2f, 0.9f * open, Arcane.Outer); }
            if (!c.Landed && t >= Hit)
            {   // o pulso: o anel de luz varre o chão e o campo inteiro pisca violeta
                c.Landed = true; Say("sfx_sight_open"); Ground(c.Last, s, 0.4f, 3.4f, 0.045f, 0.70f, 0f, Arcane.Outer, 1f, 0.004f); Ground(c.Last, s, 0.4f, 3.4f, 0.014f, 0.70f, 0f, Arcane.Core, 1f, 0.004f); Ground(c.Last, s, 0.2f, 2.6f, 0.022f, 0.62f, 0.10f, Arcane.Outer, 0.9f, 0.004f); Lamp(c.Last + up * s, s * 6f, 1.3f, 0.6f, Arcane.Outer); Halo(brow, Arcane, s * 0.5f, s * 0.9f, 0.3f, 0.9f, 0.9f);
                for (int i = 0; i < (Light ? 3 : 22); i++) { var d = Flat3(6.2832f * i / 22f); Spark(c.Last + d * s * 0.3f + up * s * 0.05f, (d * Rnd(1.8f, 3.4f) + up * Rnd(0.3f, 1.2f)) * s, Arcane, s * Rnd(0.007f, 0.013f), Rnd(0.4f, 0.8f), s * 1.2f); }
            }
            return t < (Light ? Hit + 0.1f : SightEnd);
        }

        // ---------------------------------------------------------------- o olho de quem está vendo

        private sealed class Watch { public object Key; public Vector3 At, Look; public float Size, Level, Fed, Age, Seed, Blink; public Vector2 Eyes; }
        private readonly List<Watch> _eyes = new List<Watch>();
        /// <summary>Mantém neste quadro o olho sobre a cabeça de quem tem a Visão arcana.</summary>
        public void KeepEye(object key, Vector3 at, float size, float level, Vector3 look)
        {
            var e = _eyes.Find(x => x.Key == key); if (e == null) _eyes.Add(e = new Watch { Key = key, Seed = Rnd(0f, 9f), Blink = Rnd(1.5f, 3.5f), At = at }); e.At = at; e.Size = size; e.Level = level; e.Look = look; e.Fed = 0f;
        }
        private readonly List<(List<Vector3> pts, float width, Color color, float alpha, float seed, bool flat)> _threads = new List<(List<Vector3>, float, Color, float, float, bool)>();
        /// <summary>Fio de luz deste quadro só: o caminho de um fantasma (no chão) ou a linha até o alvo dele.</summary>
        public void PlanThread(List<Vector3> pts, float width, Color color, float alpha, float seed, bool flat) { if (pts != null && pts.Count > 1 && alpha > 0.02f) _threads.Add((pts, width, color, Mathf.Clamp01(alpha), seed, flat)); }

        private void StepEyes(float dt, Vector3 fwd)
        {
            foreach (var w in _threads) Streamer(w.pts, w.width * 2.4f, 0f, w.flat ? 0f : 1f, Mathf.Clamp(LengthOf(w.pts) / Mathf.Max(1e-3f, w.width * 4.8f), 2f, 60f), new Tone(w.color, Color.Lerp(w.color, Color.white, 0.55f)), w.alpha, w.seed, fwd, w.flat ? 0.05f : 0.6f, 1f, Fk.Thread, w.flat); _threads.Clear();
            for (int i = _eyes.Count - 1; i >= 0; i--)
            {
                var e = _eyes[i]; if ((e.Fed += dt) > 0.12f) { _eyes.RemoveAt(i); continue; } e.Age += dt; e.Blink -= dt; if (e.Blink < -0.16f) e.Blink = Rnd(1.8f, 4.2f); float lid = e.Blink < 0f ? Mathf.Abs(e.Blink / 0.08f + 1f) : 1f, s = e.Size; Vector3 at = e.At + Vector3.up * s * 0.025f * Mathf.Sin(e.Age * 2.3f + e.Seed);
                var want = e.Look != Vector3.zero ? Gaze(at, e.Look, s) : new Vector2(Mathf.Sin(e.Age * 0.9f + e.Seed) * 0.8f, 0.2f * Mathf.Sin(e.Age * 0.6f)); e.Eyes = Vector2.Lerp(e.Eyes, want, 1f - Mathf.Exp(-9f * dt));
                Sheet(at - fwd * 0.9f, _right * s * 0.21f, _up * s * 0.21f, Fk.Glow, 0f, 0f, 0.4f, 1f, Arcane.Outer, Arcane.Core, 0.55f * e.Level); DrawEye(at - fwd, s * 0.145f, e.Level * lid, e.Eyes, e.Level, e.Seed, fwd);
            }
        }
    }
}
