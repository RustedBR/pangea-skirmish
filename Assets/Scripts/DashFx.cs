using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Efeitos do Dash (2026-12-25, pedido do Marcus): vultos do corpo que ficam para trás, linhas de vento, poeira na saída e na
    /// freada, risco no chão e a pancada da trombada. Só desenho: nada aqui é lido pela regra.
    /// Poeira, linhas e risco saem todos numa malha só, refeita a cada quadro (cor por vértice, sombreador do desenho do chão).
    /// </summary>
    [DefaultExecutionOrder(200)]   // depois dos corpos (LateUpdate): os efeitos seguem a pose deste quadro
    public sealed partial class DashFx : MonoBehaviour
    {
        /// <summary>Batalha com muita gente: só a poeira, sem copiar o corpo.</summary>
        public static bool Light;
        /// <summary>Câmera que olha para os efeitos, quando não é a da batalha (palco do Ver animações).</summary>
        public static Camera View;
        /// <summary>Quantos vultos já foram deixados (testes).</summary>
        public static int Ghosts { get; private set; }
        /// <summary>Efeitos ainda na tela (testes).</summary>
        public int Alive => _puffs.Count + _lines.Count + _trails.Count + _ghosts.Count + SpellCount + FireCount;

        private static DashFx _runner;
        public static DashFx Runner
        {
            get
            {
                if (_runner == null) { _runner = new GameObject("DashFx").AddComponent<DashFx>(); _runner.Build(); }
                return _runner;
            }
        }

        private sealed class Puff { public Vector3 Pos, Vel; public float R0, R1, Age, Life, Wait; public float Seed; public Color Color; public float Alpha; public bool Star; }
        /// <summary>Linha de vento: a ponta acompanha o corpo e a cauda fica; depois da chegada a cauda alcança a ponta.</summary>
        private sealed class Line { public Transform Body; public Vector3 Off, Dir, Head, Tail; public float Long, Width, Age, Life, Wait, Fed; public bool Free, Front; public Color Color; }
        private sealed class Trail { public Transform Body; public List<Vector3> Pts = new List<Vector3>(); public Vector3 Side; public float Width, Age, Life, Fed; public bool Free; }
        private sealed class Ghost { public GameObject Go; public List<Mesh> Meshes = new List<Mesh>(); public List<Material> Mats = new List<Material>(); public float Age, Life, Alpha; }

        private readonly List<Puff> _puffs = new List<Puff>();
        private readonly List<Line> _lines = new List<Line>();
        private readonly List<Trail> _trails = new List<Trail>();
        private readonly List<Ghost> _ghosts = new List<Ghost>();

        private Mesh _mesh;
        private Material _material;
        private readonly List<Vector3> _v = new List<Vector3>();
        private readonly List<Color> _c = new List<Color>();
        private readonly List<int> _t = new List<int>();
        private int _seed = 7;
        private const float GhostDelay = 0.045f;
        /// <summary>Sem notícia do corpo por este tempo (morreu, sumiu, o dash foi cortado): linhas e risco se soltam e apagam.</summary>
        private const float Lost = 0.3f;

        private static readonly Color Dust = new Color(0.80f, 0.72f, 0.58f), Wind = new Color(0.92f, 0.97f, 1f), Hit = new Color(1f, 0.93f, 0.72f);
        private static Shader _ghostShader;

        private void Build()
        {
            _mesh = new Mesh { name = "DashFx" }; _mesh.MarkDynamic();
            var shader = Resources.Load<Shader>("Shaders/PangeaGroundOverlay");
            if (shader == null) shader = Shader.Find("Pangea/GroundOverlay");
            _material = new Material(shader) { name = "DashFx" };
            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var r = gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = _material;
            r.sortingOrder = World3D.MeshSortingOrder + 20;   // por cima do chão, dos corpos e dos vultos; a profundidade decide o resto
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private float Rnd(float a, float b) { _seed = _seed * 1103515245 + 12345; return Mathf.Lerp(a, b, ((_seed >> 16) & 0x7fff) / 32767f); }

        // ---------------------------------------------------------------- momentos do dash

        /// <summary>O corpo disparou: poeira para trás, linhas de vento ao lado e o risco no chão. <paramref name="size"/> = altura do corpo.</summary>
        public void Launch(Transform body, Vector3 dir, float size, float fly)
        {
            Vector3 at = body.position, side = Vector3.Cross(Vector3.up, dir);
            for (int i = 0; i < 14; i++)
            {   // sai para trás em leque, rente ao chão
                float a = Rnd(-1f, 1f), far = Rnd(0.6f, 3.4f);
                Vector3 v = (-dir * far + side * a * (0.8f + 0.6f * far) + Vector3.up * Rnd(0.10f, 0.55f)) * size;
                Add(at - dir * size * 0.10f + side * a * size * 0.10f, v, size * 0.03f, size * Rnd(0.07f, 0.14f), Rnd(0.35f, 0.65f), 0.58f, Dust, i * 0.004f);
            }
            if (Light) return;
            _trails.Add(new Trail { Body = body, Side = side, Width = size * 0.10f, Life = 0.9f, Pts = { at } });
            for (int i = 0; i < 9; i++)
            {   // em volta do corpo, nunca na frente do rosto
                float ang = Mathf.PI * (i + Rnd(0.1f, 0.9f)) / 9f;
                Vector3 off = side * Mathf.Cos(ang) * size * Rnd(0.24f, 0.36f) + Vector3.up * size * (0.16f + 0.68f * Mathf.Sin(ang) * Rnd(0.8f, 1f)) - dir * size * Rnd(0.05f, 0.35f);
                _lines.Add(new Line { Body = body, Off = off, Dir = dir, Head = at + off, Tail = at + off, Long = size * Rnd(0.7f, 1.5f), Width = size * Rnd(0.010f, 0.020f), Life = Rnd(0.16f, 0.26f), Wait = Rnd(0f, fly * 0.45f), Color = Wind });
            }
        }

        /// <summary>Durante o voo: o risco acompanha os pés e sobem tufos de poeira pelo caminho.</summary>
        public void Follow(Transform body, Vector3 dir, float size)
        {
            foreach (var l in _lines) if (l.Body == body) l.Fed = 0f;
            foreach (var t in _trails)
            {
                if (t.Free || t.Body != body) continue;
                t.Fed = 0f;
                if (Vector3.Distance(t.Pts[t.Pts.Count - 1], body.position) > size * 0.12f)
                {
                    t.Pts.Add(body.position);
                    Add(body.position - dir * size * 0.2f, Vector3.up * size * 0.12f - dir * size * 0.2f, size * 0.03f, size * Rnd(0.06f, 0.10f), Rnd(0.35f, 0.5f), 0.34f, Dust, 0f);
                }
            }
        }

        /// <summary>Fim do voo: freada (poeira para a frente) ou, com <paramref name="hit"/>, a pancada no ponto de contato, a <paramref name="reach"/> do centro do corpo. <paramref name="at"/>: onde o corpo para (ele chega um ou dois quadros depois).</summary>
        public void Land(Transform body, Vector3 at, Vector3 dir, float size, float reach, bool hit)
        {
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            foreach (var t in _trails) if (!t.Free && t.Body == body) { t.Free = true; t.Pts.Add(at); }
            foreach (var l in _lines) if (l.Body == body) l.Free = true;
            for (int i = 0; i < 12; i++)
            {
                float a = Rnd(-1f, 1f), far = Rnd(0.3f, 2.2f);
                Vector3 v = (dir * far + side * a * (0.9f + 0.5f * far) + Vector3.up * Rnd(0.08f, 0.45f)) * size;
                Add(at + dir * size * 0.16f + side * a * size * 0.16f, v, size * 0.03f, size * Rnd(0.06f, 0.12f), Rnd(0.35f, 0.6f), 0.48f, Dust, 0.02f + i * 0.004f);
            }
            if (!hit) return;
            Vector3 c = at + dir * reach + Vector3.up * size * 0.50f;
            _puffs.Add(new Puff { Pos = c, R0 = size * 0.12f, R1 = size * 0.30f, Life = 0.13f, Alpha = 0.95f, Color = Hit, Seed = Rnd(0f, 6.28f), Star = true });
            for (int i = 0; i < 10; i++)
            {   // estrela de impacto: riscos curtos que abrem do ponto de contato
                float ang = 2f * Mathf.PI * (i + Rnd(-0.25f, 0.25f)) / 10f;
                Vector3 d = (side * Mathf.Cos(ang) + Vector3.up * Mathf.Sin(ang) + dir * 0.35f).normalized;
                _lines.Add(new Line { Off = d * size * Rnd(1.6f, 2.6f), Dir = d, Head = c + d * size * 0.16f, Tail = c + d * size * 0.10f, Width = size * Rnd(0.014f, 0.024f), Life = Rnd(0.16f, 0.26f), Free = true, Front = true, Color = Hit });
            }
        }

        private void Add(Vector3 at, Vector3 vel, float r0, float r1, float life, float alpha, Color color, float wait)
        {
            _puffs.Add(new Puff { Pos = at + Vector3.up * r0, Vel = vel, R0 = r0, R1 = r1, Life = life, Alpha = alpha, Color = color, Wait = wait, Seed = Rnd(0f, 6.28f) });
        }

        /// <summary>Deixa um vulto: cópia parada do corpo na pose de agora (com armas e capa), que some em <paramref name="life"/> s.</summary>
        public void LeaveGhost(Transform root, float alpha, float life)
        {
            if (Light || root == null) return;
            if (_ghostShader == null) _ghostShader = Resources.Load<Shader>("Shaders/PangeaAfterimage");
            if (_ghostShader == null) return;
            var g = new Ghost { Go = new GameObject("Vulto"), Life = life, Alpha = alpha };
            g.Go.transform.SetParent(transform, false);
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled) continue;
                Mesh mesh; bool own = false;
                if (r is SkinnedMeshRenderer smr)
                {
                    if (smr.sharedMesh == null) continue;
                    mesh = new Mesh { name = "Vulto" }; smr.BakeMesh(mesh, true); own = true;
                }
                else if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    mesh = mf.sharedMesh;
                }
                else continue;
                if (own) g.Meshes.Add(mesh);
                var part = new GameObject(r.name); part.transform.SetParent(g.Go.transform, false);
                part.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                part.transform.localScale = r.transform.lossyScale;
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var src = r.sharedMaterials; var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    var m = new Material(_ghostShader) { name = "vulto" };
                    // corda e flecha usam material sem textura: perguntar antes, senão a Unity registra um erro por vulto
                    var tex = src[i] != null && src[i].HasProperty("_BaseMap") ? src[i].GetTexture("_BaseMap") : null;
                    if (tex != null) m.SetTexture("_BaseMap", tex);
                    m.SetFloat("_Alpha", alpha);
                    dst[i] = m; g.Mats.Add(m);
                }
                var mr = part.AddComponent<MeshRenderer>();
                mr.sharedMaterials = dst; mr.sortingOrder = World3D.MeshSortingOrder + 10;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
            }
            g.Go.SetActive(false);
            _ghosts.Add(g); Ghosts++;
        }

        // ---------------------------------------------------------------- quadro a quadro

        private void LateUpdate() => Step(Time.deltaTime, View != null ? View : Camera.main);
        private Vector3 _right = World3D.CamRotation * Vector3.right, _up = World3D.CamRotation * Vector3.up, _eye;   // a tela, no último quadro

        /// <summary>Um passo dos efeitos. Público para testes e para gravar vídeo fora do Play.</summary>
        public void Step(float dt, Camera cam)
        {
            for (int i = _ghosts.Count - 1; i >= 0; i--)
            {
                var g = _ghosts[i]; g.Age += dt;
                float k = g.Age / g.Life;
                if (k >= 1f) { Drop(g); _ghosts.RemoveAt(i); continue; }
                if (!g.Go.activeSelf && g.Age >= GhostDelay) g.Go.SetActive(true);   // o corpo já saiu de cima: não pinta ele de azul
                foreach (var m in g.Mats) m.SetFloat("_Alpha", g.Alpha * (1f - k * k));
            }
            Quaternion look = cam != null ? cam.transform.rotation : World3D.CamRotation;
            Vector3 right = _right = look * Vector3.right, up = _up = look * Vector3.up, fwd = look * Vector3.forward;
            if (cam != null) _eye = cam.transform.position;
            StepWalls(dt); StepFire(dt, fwd);
            if (_puffs.Count + _lines.Count + _trails.Count + SpellCount == 0) { if (_v.Count > 0) { _v.Clear(); _mesh.Clear(); } return; }
            _v.Clear(); _c.Clear(); _t.Clear();
            for (int i = _trails.Count - 1; i >= 0; i--)
            {
                var t = _trails[i];
                if (!t.Free && (t.Fed += dt) > Lost) t.Free = true;
                if (t.Free) t.Age += dt;
                if (t.Age >= t.Life) { _trails.RemoveAt(i); continue; }
                DrawTrail(t);
            }
            StepSpells(dt, fwd);
            for (int i = _puffs.Count - 1; i >= 0; i--)
            {
                var p = _puffs[i];
                if (p.Wait > 0f) { p.Wait -= dt; continue; }
                p.Age += dt;
                if (p.Age >= p.Life) { _puffs.RemoveAt(i); continue; }
                p.Vel *= Mathf.Exp(-5f * dt); p.Pos += p.Vel * dt;
                if (p.Star) DrawStar(p, right, up, fwd); else DrawPuff(p, right, up, fwd);
            }
            for (int i = _lines.Count - 1; i >= 0; i--)
            {
                var l = _lines[i];
                if (!l.Free && (l.Fed += dt) > Lost) l.Free = true;
                if (l.Wait > 0f && !l.Free) { l.Wait -= dt; if (l.Body != null) l.Head = l.Tail = l.Body.position + l.Off; continue; }
                if (l.Wait > 0f) { _lines.RemoveAt(i); continue; }   // o voo acabou antes de ela nascer
                if (l.Free) l.Age += dt;
                if (l.Age >= l.Life) { _lines.RemoveAt(i); continue; }
                if (!l.Free && l.Body != null)
                {
                    l.Head = l.Body.position + l.Off;
                    if (Vector3.Distance(l.Head, l.Tail) > l.Long) l.Tail = l.Head - l.Dir * l.Long;
                }
                else if (l.Front) { float s = Mathf.Exp(-9f * l.Age); l.Head += l.Off * s * dt; l.Tail += l.Off * s * dt * 0.55f; }   // estrela de impacto
                else l.Tail = Vector3.Lerp(l.Tail, l.Head, 1f - Mathf.Exp(-7f * dt));
                DrawLine(l, fwd);
            }
            _mesh.Clear();
            _mesh.SetVertices(_v); _mesh.SetColors(_c); _mesh.SetTriangles(_t, 0); _mesh.RecalculateBounds();
        }

        private static Color A(Color c, float a) { c = c.linear; c.a = a; return c; }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ca, Color cb, Color cc, Color cd)
        {
            int n = _v.Count;
            _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d); _c.Add(ca); _c.Add(cb); _c.Add(cc); _c.Add(cd);
            _t.Add(n); _t.Add(n + 1); _t.Add(n + 2); _t.Add(n); _t.Add(n + 2); _t.Add(n + 3);
        }

        /// <summary>Tufo: miolo cheio e borda irregular que some, mais claro em cima (lê como volume sem luz).</summary>
        private void DrawPuff(Puff p, Vector3 right, Vector3 up, Vector3 fwd)
        {
            const int N = 12;
            float k = p.Age / p.Life, r = Mathf.Lerp(p.R0, p.R1, 1f - (1f - k) * (1f - k)), a = p.Alpha * (1f - k) * Mathf.Clamp01(k / 0.08f);
            Vector3 at = p.Pos - fwd * r;   // um pouco para a câmera: não corta no chão
            int n = _v.Count;
            _v.Add(at + up * r * 0.12f); _c.Add(A(p.Color * 1.06f, a));
            for (int ring = 0; ring < 2; ring++)
                for (int i = 0; i < N; i++)
                {
                    float ang = 2f * Mathf.PI * i / N, bump = 1f + 0.20f * Mathf.Sin(ang * 3f + p.Seed) + 0.12f * Mathf.Sin(ang * 5f + p.Seed * 2.3f);
                    float rr = r * bump * (ring == 0 ? 0.72f : 1f), y = Mathf.Sin(ang);
                    _v.Add(at + (right * Mathf.Cos(ang) + up * y) * rr);
                    _c.Add(A(p.Color * (0.92f + 0.14f * y), ring == 0 ? a * 0.85f : 0f));
                }
            for (int i = 0; i < N; i++)
            {
                int j = (i + 1) % N, a0 = n + 1 + i, a1 = n + 1 + j, b0 = a0 + N, b1 = a1 + N;
                _t.Add(n); _t.Add(a0); _t.Add(a1);
                _t.Add(a0); _t.Add(b0); _t.Add(b1); _t.Add(a0); _t.Add(b1); _t.Add(a1);
            }
        }

        /// <summary>Clarão da pancada: estrela de pontas desiguais que abre e some num piscar.</summary>
        private void DrawStar(Puff p, Vector3 right, Vector3 up, Vector3 fwd)
        {
            const int N = 18;
            float k = p.Age / p.Life, r = Mathf.Lerp(p.R0, p.R1, Mathf.Sqrt(k)), a = p.Alpha * (1f - k * k);
            Vector3 at = p.Pos - fwd * r * 6f; int n = _v.Count;   // na frente dos corpos (câmera ortográfica: não sai do lugar na tela)
            _v.Add(at); _c.Add(A(Color.white, a));
            for (int i = 0; i < N; i++)
            {
                float ang = 2f * Mathf.PI * i / N + p.Seed, len = i % 2 == 1 ? 0.30f : 0.65f + 0.35f * Mathf.Abs(Mathf.Sin(i * 2.7f + p.Seed));
                _v.Add(at + (right * Mathf.Cos(ang) + up * Mathf.Sin(ang)) * r * len); _c.Add(A(p.Color, i % 2 == 1 ? a * 0.9f : a * 0.25f));
            }
            for (int i = 0; i < N; i++) { _t.Add(n); _t.Add(n + 1 + i); _t.Add(n + 1 + (i + 1) % N); }
        }

        /// <summary>Risco de luz fino, virado para a câmera: some na cauda e afina na ponta.</summary>
        private void DrawLine(Line l, Vector3 fwd)
        {
            Vector3 d = l.Head - l.Tail; if (d.sqrMagnitude < 1e-6f) return;
            Vector3 w = Vector3.Cross(d.normalized, fwd).normalized * l.Width, front = l.Front ? -fwd * 6f : Vector3.zero, h = l.Head + front, t = l.Tail + front;
            float a = (l.Front ? 0.95f : 0.75f) * (1f - l.Age / l.Life); Vector3 m = Vector3.Lerp(t, h, 0.7f);
            Color z = A(l.Color, 0f), c = A(l.Color, a);
            Quad(t, t, m + w, m - w, z, z, c, c);
            Quad(m - w, m + w, h, h, c, c, z, z);
        }

        /// <summary>Dois riscos de pé deitados no chão, do ponto de saída até onde o corpo está.</summary>
        private void DrawTrail(Trail t)
        {
            float fade = 1f - t.Age / t.Life; int n = t.Pts.Count;
            for (int foot = -1; foot <= 1; foot += 2)
                for (int i = 0; i + 1 < n; i++)
                {
                    float k0 = i / (float)(n - 1), k1 = (i + 1) / (float)(n - 1);
                    Vector3 o = t.Side * foot * t.Width * 0.9f + Vector3.up * 0.04f, w0 = t.Side * t.Width * Mathf.Lerp(0.55f, 0.35f, k0), w1 = t.Side * t.Width * Mathf.Lerp(0.55f, 0.35f, k1);
                    Color c0 = A(Dust * 1.08f, 0.42f * fade * Mathf.Lerp(0.35f, 1f, k0)), c1 = A(Dust * 1.08f, 0.42f * fade * Mathf.Lerp(0.35f, 1f, k1)), e0 = c0, e1 = c1; e0.a = e1.a = 0f;
                    Vector3 a = t.Pts[i] + o, b = t.Pts[i + 1] + o;
                    Quad(a - w0, a, b, b - w1, e0, c0, c1, e1);
                    Quad(a, a + w0, b + w1, b, c0, e0, e1, c1);
                }
        }

        private static void Kill(Object o) { if (o == null) return; if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }

        private static void Drop(Ghost g)
        {
            foreach (var m in g.Meshes) Kill(m);
            foreach (var m in g.Mats) Kill(m);
            Kill(g.Go);
        }

        private void OnDestroy()
        {
            foreach (var g in _ghosts) Drop(g);
            _ghosts.Clear(); Kill(_mesh); Kill(_material); DropFire();
            if (_runner == this) _runner = null;
        }
    }
}
