using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Fogo (2026-12-26): as peças que as magias de fogo usam, desenhadas numa segunda malha com o sombreador Pangea/Fire. Cada peça é um
    /// quadro virado para a câmera (ou deitado no chão) com um tipo; o desenho dela sai do sombreador. As magias em si estão em DashFx.FireSpells.cs.
    /// Só desenho: nada aqui é lido pela regra.
    /// </summary>
    public sealed partial class DashFx
    {
        internal enum Fk { Flame, Ball, Smoke, Glow, Circle, Lava, Ribbon, Drop, Scorch, Shell, Spear, Spark, Stream, Splash, Pool, Mud, Bubble, Whip, Cross, Gale, Dune, Crack, Dust, Wind, Leaf, Feather, Warp, Eye, Thread, Runes }
        /// <summary>Do fundo para a frente: chão, fumaça, bolas de fogo, labaredas, luz e faíscas.</summary>
        private enum Fl { Floor, Back, Mid, Front, Light }

        private sealed class Bit
        {
            public Fk Kind; public Fl Layer; public Vector3 Pos, Vel, Off; public Transform Body;
            public float W0, W1, H0, H1, Age, Life = 0.4f, Wait, Seed, Drag, Fall, Turn, Spin, Heat = 1f, Alpha = 1f, Near = 0.3f, Asp = 1f, FadeIn = 0.06f, Stretch, Opens;
            public Color Outer, Core; public bool Flat, Foot;   // Foot: a posição é a base (labareda)
        }

        /// <summary>Par de cores de uma chama: a borda e o miolo.</summary>
        public struct Tone { public Color Outer, Core; public Tone(Color o, Color c) { Outer = o; Core = c; } }
        public static readonly Tone Flames = new Tone(new Color(1f, 0.27f, 0.05f), new Color(1f, 0.82f, 0.28f)), Violet = new Tone(new Color(0.46f, 0.14f, 1f), new Color(0.95f, 0.62f, 1f));
        private static readonly Tone Vapor = new Tone(new Color(0.76f, 0.82f, 0.88f), new Color(0.98f, 0.99f, 1f)), Soot = new Tone(new Color(0.13f, 0.11f, 0.11f), new Color(0.30f, 0.26f, 0.25f)), Pond = new Tone(new Color(0.16f, 0.50f, 0.90f), new Color(0.72f, 0.94f, 1f));

        private readonly List<Bit>[] _bits = { new List<Bit>(), new List<Bit>(), new List<Bit>(), new List<Bit>(), new List<Bit>() };
        private Mesh _fireMesh; private Material _fireMaterial;
        private readonly List<Vector3> _fv = new List<Vector3>();
        private readonly List<Color> _fc = new List<Color>();
        private readonly List<Vector4> _f0 = new List<Vector4>(), _f1 = new List<Vector4>(), _f2 = new List<Vector4>();
        private readonly List<int> _ft = new List<int>();
        private float _fireClock; private bool _fireShown;

        private int BitCount { get { int n = 0; foreach (var l in _bits) n += l.Count; return n; } }
        private int FireCount => BitCount + _casts.Count + _embers.Count + _zones.Count + _blades.Count + _damps.Count + _rocks.Count + _pins.Count + _thorns.Count + AirCount + _eyes.Count + _threads.Count;
        /// <summary>Peças de fogo na tela agora (testes).</summary>
        public int FireBits => BitCount;

        private void BuildFire()
        {
            if (_fireMesh != null) return;
            _fireMesh = new Mesh { name = "Fogo" }; _fireMesh.MarkDynamic();
            var shader = Resources.Load<Shader>("Shaders/PangeaFire"); if (shader == null) shader = Shader.Find("Pangea/Fire");
            _fireMaterial = new Material(shader) { name = "Fogo" };
            var go = new GameObject("Fogo"); go.transform.SetParent(transform, false); go.AddComponent<MeshFilter>().sharedMesh = _fireMesh;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = _fireMaterial; r.sortingOrder = World3D.MeshSortingOrder + 24;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
        }

        // ---------------------------------------------------------------- luz da chama no cenário

        private static readonly int FirePosId = Shader.PropertyToID("_PangeaFirePos"), FireColorId = Shader.PropertyToID("_PangeaFireColor");
        private Vector3 _lampAt; private float _lampRange, _lampPower, _lampAge, _lampLife; private Color _lampColor; private Vector3 _glimAt; private float _glimRange, _glimPower; private Color _glimColor;

        /// <summary>Clarão que ilumina o chão e os corpos e apaga em <paramref name="life"/> s. O mais forte vence.</summary>
        private void Lamp(Vector3 at, float range, float power, float life, Color color)
        {
            if (_lampLife > 0f && _lampPower * (1f - _lampAge / _lampLife) > power) return;
            _lampAt = at; _lampRange = range; _lampPower = power; _lampAge = 0f; _lampLife = life; _lampColor = color.linear;
        }
        /// <summary>Luz deste quadro só (a chama na mão, a esfera, a lança voando).</summary>
        private void Glim(Vector3 at, float range, float power, Color color) { if (power <= _glimPower) return; _glimAt = at; _glimRange = range; _glimPower = power; _glimColor = color.linear; }

        private void StepLamp(float dt)
        {
            float p = 0f; if (_lampLife > 0f) { _lampAge += dt; float k = _lampAge / _lampLife; if (k >= 1f) _lampLife = 0f; else p = _lampPower * (1f - k) * (1f - k) * (0.88f + 0.12f * Mathf.Sin(_fireClock * 47f)); }
            bool glim = _glimPower > p; Vector3 at = glim ? _glimAt : _lampAt; float power = glim ? _glimPower : p;
            Shader.SetGlobalVector(FirePosId, new Vector4(at.x, at.y, at.z, power > 0f ? (glim ? _glimRange : _lampRange) : 0f));
            Shader.SetGlobalColor(FireColorId, (glim ? _glimColor : _lampColor) * power); _glimPower = 0f;
        }

        // ---------------------------------------------------------------- peças

        private Bit Put(Fk kind, Fl layer, Vector3 at, Tone tone, float w0, float w1, float life, float wait = 0f)
        {
            var b = new Bit { Kind = kind, Layer = layer, Pos = at, Outer = tone.Outer, Core = tone.Core, W0 = w0, W1 = w1, H0 = w0, H1 = w1, Life = life, Wait = wait, Seed = Rnd(0f, 9f) };
            _bits[(int)layer].Add(b); return b;
        }
        /// <summary>Labareda em pé, com a base em <paramref name="at"/>.</summary>
        private Bit Lick(Vector3 at, Tone tone, float w, float h, float life, float wait = 0f)
        {
            var b = Put(Fk.Flame, Fl.Front, at, tone, w * 0.65f, w, life, wait); b.H0 = h * 0.35f; b.H1 = h; b.Asp = h / Mathf.Max(0.01f, w) * 0.5f; b.Foot = true; b.Turn = Rnd(-0.12f, 0.12f); return b;
        }
        private Bit Fire(Vector3 at, Vector3 vel, Tone tone, float w0, float w1, float life, float wait = 0f, float drag = 4f)
        {
            var b = Put(Fk.Ball, Fl.Mid, at, tone, w0, w1, life, wait); b.Vel = vel; b.Drag = drag; b.Turn = Rnd(-0.6f, 0.6f); return b;
        }
        private Bit Smog(Vector3 at, Vector3 vel, Tone tone, float w0, float w1, float life, float alpha, float wait = 0f)
        {
            var b = Put(Fk.Smoke, Fl.Back, at, tone, w0, w1, life, wait); b.Vel = vel; b.Drag = 1.6f; b.Alpha = alpha; b.FadeIn = 0.16f; b.Turn = Rnd(-0.5f, 0.5f); return b;
        }
        /// <summary>Faísca: gota de luz esticada na direção em que voa.</summary>
        private Bit Spark(Vector3 at, Vector3 vel, Tone tone, float w, float life, float fall, float wait = 0f, float drag = 1.8f)
        {
            var b = Put(Fk.Spark, Fl.Light, at, tone, w, w * 0.25f, life, wait); b.Vel = vel; b.Fall = fall; b.Drag = drag; b.Stretch = 0.035f; b.Near = 0.6f; return b;
        }
        private Bit Halo(Vector3 at, Tone tone, float w0, float w1, float life, float alpha, float heat = 0.6f)
        {
            var b = Put(Fk.Glow, Fl.Light, at, tone, w0, w1, life); b.Alpha = alpha; b.Heat = heat; b.FadeIn = 0f; b.Near = 1.2f; return b;
        }
        private Bit Burnt(Vector3 at, Tone tone, float w, float life, float heat = 1f)
        {
            var b = Put(Fk.Scorch, Fl.Floor, at + Vector3.up * 0.03f, tone, w * 0.9f, w, life); b.Flat = true; b.Heat = heat; b.FadeIn = 0.02f; b.Near = 0f; return b;
        }

        private static Color L(Color c, float a) { c = c.linear; c.a = a; return c; }
        private static Vector4 L4(Color c, float w) { c = c.linear; return new Vector4(c.r, c.g, c.b, w); }

        /// <summary>Um quadro da malha de fogo: centro, meia largura e meia altura já como vetores.</summary>
        private void Sheet(Vector3 at, Vector3 x, Vector3 y, Fk kind, float seed, float k, float heat, float asp, Color outer, Color core, float alpha)
        {
            int n = _fv.Count; _fv.Add(at - x - y); _fv.Add(at + x - y); _fv.Add(at + x + y); _fv.Add(at - x + y);
            var c = L(outer, alpha); var m = L4(core, 0f); var u = new Vector4(k, _fireClock + seed, heat, asp);
            for (int i = 0; i < 4; i++) { _fc.Add(c); _f0.Add(new Vector4(i == 1 || i == 2 ? 1f : -1f, i >= 2 ? 1f : -1f, (int)kind, seed)); _f1.Add(u); _f2.Add(m); }
            _ft.Add(n); _ft.Add(n + 1); _ft.Add(n + 2); _ft.Add(n); _ft.Add(n + 2); _ft.Add(n + 3);
        }

        /// <summary>Fita de fogo por uma lista de pontos (0 = cauda, último = ponta), virada para a câmera.</summary>
        private void Streamer(List<Vector3> pts, float width, float k, float heat, float asp, Tone tone, float alpha, float seed, Vector3 fwd, float near = 0.4f, float tail = 0.25f, Fk kind = Fk.Ribbon, bool flat = false)
        {
            int m = pts.Count; if (m < 2) return; int n = _fv.Count; var c = L(tone.Outer, alpha); var core = L4(tone.Core, 0f); var u = new Vector4(k, _fireClock + seed, heat, asp); Vector3 side = _up;
            for (int i = 0; i < m; i++)
            {
                Vector3 d = pts[Mathf.Min(m - 1, i + 1)] - pts[Mathf.Max(0, i - 1)]; var s = Vector3.Cross(d, flat ? Vector3.down : fwd); if (s.sqrMagnitude > 1e-10f) side = s.normalized; float x = i / (float)(m - 1), w = width * Mathf.Lerp(tail, 1f, x);
                _fv.Add(pts[i] - side * w - fwd * near); _fv.Add(pts[i] + side * w - fwd * near);
                for (int j = 0; j < 2; j++) { _fc.Add(c); _f0.Add(new Vector4(x * 2f - 1f, j == 0 ? -1f : 1f, (int)kind, seed)); _f1.Add(u); _f2.Add(core); }
                if (i > 0) { int a = n + i * 2; _ft.Add(a - 2); _ft.Add(a - 1); _ft.Add(a + 1); _ft.Add(a - 2); _ft.Add(a + 1); _ft.Add(a); }
            }
        }

        private void DrawBit(Bit b, Vector3 fwd)
        {
            float k = b.Age / b.Life, grow = 1f - (1f - k) * (1f - k), w = Mathf.Lerp(b.W0, b.W1, grow) , h = Mathf.Lerp(b.H0, b.H1, b.Kind == Fk.Flame ? Mathf.Min(1f, grow * 1.35f) : grow), a = b.Alpha * (b.FadeIn > 0f ? Mathf.Clamp01(k / b.FadeIn) : 1f);
            Vector3 at = b.Body != null ? b.Body.position + b.Off : b.Pos;
            if (b.Kind == Fk.Flame) h *= 1f - 0.45f * Ease01((k - 0.45f) / 0.55f);   // baixa enquanto apaga
            if (b.Kind == Fk.Glow) a *= (1f - k) * (1f - k);
            if (b.Kind == Fk.Smoke) a *= 1f - k * k;
            if (b.Flat) { Sheet(at, Vector3.right * w, Vector3.forward * w, b.Kind, b.Seed, k, b.Opens > 0f ? b.Heat * Mathf.Clamp01(b.Age / b.Opens) : b.Heat, b.Asp, b.Outer, b.Core, a); return; }
            Vector3 x = _right, y = _up;
            if (b.Kind == Fk.Spark)
            {
                Vector3 v = b.Vel - fwd * Vector3.Dot(b.Vel, fwd); float sp = v.magnitude; a *= Mathf.Clamp01((1f - k) * 3f);
                if (sp > 0.05f) { y = v / sp; x = Vector3.Cross(y, fwd); h = w + Mathf.Min(sp * b.Stretch, w * 7f); }
            }
            else if (b.Turn != 0f) { float s = Mathf.Sin(b.Turn), c = Mathf.Cos(b.Turn); Vector3 r = x * c + y * s; y = y * c - x * s; x = r; }
            if (b.Foot) at += y * h * 0.86f;
            Sheet(at - fwd * (b.Near + (b.Kind == Fk.Flame || b.Kind == Fk.Ball ? w * 0.5f : 0f)), x * w, y * h, b.Kind, b.Seed, k, b.Heat, b.Asp, b.Outer, b.Core, a);
        }

        /// <summary>Quadro a quadro do fogo; roda mesmo sem poeira nem linhas na tela.</summary>
        private void StepFire(float dt, Vector3 fwd)
        {
            bool any = FireCount > 0 || _lampLife > 0f;
            if (!any) { if (_fireShown) { _fireShown = false; _fireMesh.Clear(); StepRocks(dt); StepLamp(dt); } return; }
            BuildFire(); _fireShown = true; _fireClock += dt; _fv.Clear(); _fc.Clear(); _f0.Clear(); _f1.Clear(); _f2.Clear(); _ft.Clear();
            StepZones(dt, fwd);                     // a poça fica embaixo de tudo
            StepDamps(dt, fwd); StepEmbers(dt); StepBlades(dt, fwd);
            for (int l = 0; l < _bits.Length; l++)
            {
                var list = _bits[l];
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var b = list[i];
                    if (b.Wait > 0f) { b.Wait -= dt; continue; }
                    if ((b.Age += dt) >= b.Life || (b.Body == null && !ReferenceEquals(b.Body, null))) { list.RemoveAt(i); continue; }
                    b.Vel += Vector3.down * b.Fall * dt; if (b.Drag > 0f) b.Vel *= Mathf.Exp(-b.Drag * dt);
                    if (b.Body != null) b.Off += b.Vel * dt; else b.Pos += b.Vel * dt; b.Turn += b.Spin * dt;
                }
                for (int i = 0; i < list.Count; i++) if (list[i].Wait <= 0f) DrawBit(list[i], fwd);
                if (l == (int)Fl.Mid) StepCasts(dt, fwd);      // esfera, gota, lança e fitas: na frente das bolas de fogo, atrás das labaredas
            }
            StepPins(dt); StepThorns(dt); StepAir(dt, fwd); StepEyes(dt, fwd); StepRocks(dt); StepLamp(dt);
            _fireMesh.Clear(); if (_fv.Count == 0) return;
            _fireMesh.indexFormat = _fv.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            _fireMesh.SetVertices(_fv); _fireMesh.SetColors(_fc); _fireMesh.SetUVs(0, _f0); _fireMesh.SetUVs(1, _f1); _fireMesh.SetUVs(2, _f2); _fireMesh.SetTriangles(_ft, 0); _fireMesh.RecalculateBounds();
        }

        private void DropFire()
        {
            foreach (var c in _casts) c.End(); _casts.Clear(); Kill(_fireMesh); Kill(_fireMaterial); Kill(_fistMaterial); Kill(_rockMesh); Kill(_rockMaterial); _rocks.Clear(); DropWallsFx();
            Shader.SetGlobalVector(FirePosId, Vector4.zero); Shader.SetGlobalColor(FireColorId, Color.clear);
        }

        // ---------------------------------------------------------------- som

        /// <summary>Quando não é nulo, recebe o nome e o volume de cada som das magias (gravação de vídeo e testes).</summary>
        public static System.Action<string, float> Heard;
        private static void Say(string sfx, float volume = 1f) { Heard?.Invoke(sfx, volume); AudioManager.I?.PlayNamed(sfx, null, volume); }
    }
}
