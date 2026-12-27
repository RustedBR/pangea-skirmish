using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Pedras facetadas das magias de terra (2026-12-26, escolha do Marcus: "Pedra facetada"). Lascas pontudas e blocos tortos em 3D, todos numa malha só,
    /// montada a cada quadro. Soltas, elas caem, quicam e encolhem; presas a uma magia, são desenhadas quadro a quadro com <see cref="Stone"/>. Só desenho.
    /// </summary>
    public sealed partial class DashFx
    {
        /// <summary>Tons da pedra e da areia.</summary>
        public static readonly Color Granite = new Color(0.44f, 0.37f, 0.30f), Slate = new Color(0.31f, 0.28f, 0.26f);
        public static readonly Tone Grit = new Tone(new Color(0.56f, 0.46f, 0.33f), new Color(0.80f, 0.71f, 0.56f)), Sand = new Tone(new Color(0.74f, 0.54f, 0.27f), new Color(0.98f, 0.83f, 0.52f));

        private const int Chunks = 6, Spikes = 4;
        private sealed class Cut { public Vector3[] V, N; }
        private static Cut[] _cuts;
        private sealed class Rock
        {
            public int Shape; public Vector3 Pos, Vel, Size, Spin; public Quaternion Rot; public Color Tint, Glow; public float Age, Life, Wait, Fall, Drag, Floor = float.NegativeInfinity, Light0, Light1, Seed, Pop = 0.05f; public bool Lift;
        }
        private readonly List<Rock> _rocks = new List<Rock>();
        private Mesh _rockMesh; private Material _rockMaterial; private bool _rockShown;
        private readonly List<Vector3> _rv = new List<Vector3>(), _rn = new List<Vector3>(), _r0 = new List<Vector3>(); private readonly List<Color> _rc = new List<Color>(); private readonly List<Vector4> _r1 = new List<Vector4>(), _r2 = new List<Vector4>(); private readonly List<int> _rt = new List<int>();
        /// <summary>Pedras soltas na tela agora (testes).</summary>
        public int RockCount => _rocks.Count;

        // ---------------------------------------------------------------- formas

        private static void Shapes()
        {
            if (_cuts != null) return; _cuts = new Cut[Chunks + Spikes]; var r = new System.Random(4021); float R(float a, float b) => a + (float)r.NextDouble() * (b - a);
            float g = 1.618f; var ico = new[] { new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0), new Vector3(0, -1, g), new Vector3(0, 1, g), new Vector3(0, -1, -g), new Vector3(0, 1, -g), new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1) };
            int[] f = { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            for (int i = 0; i < Chunks; i++)
            {   // bloco torto: icosaedro com cantos puxados e achatado para os lados
                var v = new Vector3[12]; var flat = new Vector3(R(0.80f, 1.10f), R(0.65f, 0.95f), R(0.80f, 1.10f)); for (int j = 0; j < 12; j++) v[j] = Vector3.Scale(ico[j].normalized * R(0.40f, 0.60f), flat); _cuts[i] = Make(v, f);
            }
            for (int i = 0; i < Spikes; i++)
            {   // lasca: ponta comprida em +z, cinco lados irregulares e um pé quebrado
                const int S = 5; var v = new Vector3[S * 2 + 2]; float bend = R(-0.05f, 0.05f); for (int j = 0; j < S; j++) { float a = 6.2832f * (j + R(-0.22f, 0.22f)) / S, w = R(0.13f, 0.20f); v[j] = new Vector3(Mathf.Cos(a) * w, Mathf.Sin(a) * w, R(-0.42f, -0.30f)); v[S + j] = new Vector3(Mathf.Cos(a) * w * 1.18f + bend, Mathf.Sin(a) * w * 1.18f, R(-0.12f, 0.10f)); }
                v[S * 2] = new Vector3(bend * 2f, 0f, 0.62f); v[S * 2 + 1] = new Vector3(0f, 0f, -0.50f); var t = new List<int>();
                for (int j = 0; j < S; j++) { int k = (j + 1) % S; t.AddRange(new[] { S * 2, S + j, S + k, S + j, j, k, S + j, k, S + k, S * 2 + 1, k, j }); } _cuts[Chunks + i] = Make(v, t.ToArray());
            }
        }
        private static Cut Make(Vector3[] v, int[] f)
        {
            var c = new Cut { V = new Vector3[f.Length], N = new Vector3[f.Length / 3] };
            for (int i = 0; i < f.Length; i += 3) { Vector3 a = v[f[i]], b = v[f[i + 1]], d = v[f[i + 2]], n = Vector3.Cross(b - a, d - a).normalized; if (Vector3.Dot(n, a + b + d) < 0f) { (b, d) = (d, b); n = -n; } c.V[i] = a; c.V[i + 1] = b; c.V[i + 2] = d; c.N[i / 3] = n; }
            return c;
        }

        // ---------------------------------------------------------------- desenho

        /// <summary>Desenha uma pedra neste quadro. <paramref name="shape"/>: 0..5 bloco, 6..9 lasca (ponta em +z).</summary>
        private void Stone(int shape, Vector3 at, Quaternion rot, Vector3 size, Color tint, Color glow, float power, float seed)
        {
            Shapes(); var cut = _cuts[Mathf.Clamp(shape, 0, _cuts.Length - 1)]; var c = tint.linear; var g = glow.linear; var g4 = new Vector4(g.r, g.g, g.b, power); int n0 = _rv.Count;
            var inv = new Vector3(1f / Mathf.Max(1e-4f, size.x), 1f / Mathf.Max(1e-4f, size.y), 1f / Mathf.Max(1e-4f, size.z));
            for (int i = 0; i < cut.V.Length; i++)
            {
                _rv.Add(at + rot * Vector3.Scale(cut.V[i], size)); _rn.Add(rot * Vector3.Scale(cut.N[i / 3], inv).normalized); _rc.Add(c); _r0.Add(i % 3 == 0 ? Vector3.right : i % 3 == 1 ? Vector3.up : Vector3.forward); _r1.Add(new Vector4(cut.V[i].x, cut.V[i].y, cut.V[i].z, seed)); _r2.Add(g4); _rt.Add(n0 + i);
            }
        }
        private int AnyChunk => (int)Rnd(0f, Chunks - 0.01f);
        private int AnySpike => Chunks + (int)Rnd(0f, Spikes - 0.01f);
        private Quaternion AnyTurn => Quaternion.Euler(Rnd(0f, 360f), Rnd(0f, 360f), Rnd(0f, 360f));

        /// <summary>Solta uma pedra: voa, cai, quica no chão dado e encolhe no fim.</summary>
        private Rock Toss(int shape, Vector3 at, Vector3 vel, float size, float life, float fall, float floor, Color tint, float wait = 0f)
        {
            var r = new Rock { Shape = shape, Pos = at, Vel = vel, Size = Vector3.one * size, Rot = AnyTurn, Spin = new Vector3(Rnd(-420f, 420f), Rnd(-420f, 420f), Rnd(-420f, 420f)), Life = life, Wait = wait, Fall = fall, Floor = floor, Tint = tint * Rnd(0.88f, 1.10f), Seed = Rnd(0f, 9f), Drag = 0.4f }; _rocks.Add(r); return r;
        }

        private void BuildRocks()
        {
            if (_rockMesh != null) return; _rockMesh = new Mesh { name = "Pedras" }; _rockMesh.MarkDynamic(); var sh = Resources.Load<Shader>("Shaders/PangeaRock"); if (sh == null) sh = Shader.Find("Pangea/Rock"); _rockMaterial = new Material(sh) { name = "Pedras" };
            var go = new GameObject("Pedras"); go.transform.SetParent(transform, false); go.AddComponent<MeshFilter>().sharedMesh = _rockMesh; var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = _rockMaterial; r.sortingOrder = World3D.MeshSortingOrder + 12; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
        }

        /// <summary>Anda as pedras soltas e as põe na malha. As presas às magias já entraram neste quadro.</summary>
        private void StepRocks(float dt)
        {
            for (int i = _rocks.Count - 1; i >= 0; i--)
            {
                var r = _rocks[i]; if (r.Wait > 0f) { r.Wait -= dt; continue; } if ((r.Age += dt) >= r.Life) { _rocks.RemoveAt(i); continue; }
                r.Vel += Vector3.down * r.Fall * dt; if (r.Drag > 0f) r.Vel *= Mathf.Exp(-r.Drag * dt); r.Pos += r.Vel * dt; r.Rot = Quaternion.Euler(r.Spin * dt) * r.Rot; float low = r.Floor + r.Size.y * 0.30f;
                if (r.Pos.y < low && r.Vel.y < 0f) { r.Pos.y = low; r.Vel = new Vector3(r.Vel.x * 0.55f, -r.Vel.y * 0.32f, r.Vel.z * 0.55f); r.Spin *= 0.45f; if (r.Vel.y < 0.4f) { r.Vel = Vector3.zero; r.Spin = Vector3.zero; } }
                float k = r.Age / r.Life, s = Mathf.Clamp01(r.Age / r.Pop) * (1f - Ease01((k - 0.78f) / 0.22f)); if (s > 0.01f) Stone(r.Shape, r.Pos, r.Rot, r.Size * s, r.Tint, r.Glow, Mathf.Lerp(r.Light0, r.Light1, k), r.Seed);
            }
            if (_rv.Count == 0) { if (_rockShown) { _rockShown = false; _rockMesh.Clear(); } return; }
            BuildRocks(); _rockShown = true; _rockMesh.Clear(); _rockMesh.indexFormat = _rv.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            _rockMesh.SetVertices(_rv); _rockMesh.SetNormals(_rn); _rockMesh.SetColors(_rc); _rockMesh.SetUVs(0, _r0); _rockMesh.SetUVs(1, _r1); _rockMesh.SetUVs(2, _r2); _rockMesh.SetTriangles(_rt, 0); _rockMesh.RecalculateBounds();
            _rv.Clear(); _rn.Clear(); _rc.Clear(); _r0.Clear(); _r1.Clear(); _r2.Clear(); _rt.Clear();
        }

        // ---------------------------------------------------------------- poeira e rachadura

        private Bit Billow3(Vector3 at, Vector3 vel, Tone tone, float w0, float w1, float life, float alpha = 0.9f, float wait = 0f)
        {
            var b = Put(Fk.Dust, Fl.Back, at, tone, w0, w1, life, wait); b.Vel = vel; b.Drag = 3.2f; b.Alpha = alpha; b.FadeIn = 0.05f; b.Turn = Rnd(-0.5f, 0.5f); b.Spin = Rnd(-0.5f, 0.5f); return b;
        }
        /// <summary>Rachadura no chão; <paramref name="glow"/> = Mana nas frestas.</summary>
        private Bit Rift(Vector3 at, float r, float life, float glow = 0f, float wait = 0f, Color? light = null)
        {
            var b = Put(Fk.Crack, Fl.Floor, at + Vector3.up * 0.045f, new Tone(Grit.Core, light ?? Mana.Core), r, r, life, wait); b.Flat = true; b.Asp = glow; b.Heat = 1f; b.FadeIn = 0.01f; b.Near = 0f; b.Opens = 0.12f; return b;
        }
    }
}
