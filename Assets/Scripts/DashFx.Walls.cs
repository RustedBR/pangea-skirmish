using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Por que um bloco da Muralha saiu do campo (só muda o desenho).</summary>
    public enum WallEnd { Silent, Break, Time, Burst }

    /// <summary>
    /// A ponte da regra da Muralha para o desenho: a regra avisa o que aconteceu, já acontecido, e nada volta de lá. Fora do jogo e dos vídeos fica desligada.
    /// </summary>
    public static class WallFx
    {
        public static bool On => Application.isPlaying || UnitModel3D.DashFxInEditor;

        /// <summary>Onde os corpos estão na tela antes de a regra mexer neles.</summary>
        public static Dictionary<Unit, Vector3> Where(IEnumerable<Unit> units)
        {
            if (!On) return null; var d = new Dictionary<Unit, Vector3>(); foreach (var u in units) if (u != null && !u.IsDead) d[u] = u.transform.position; return d;
        }
        public static Dictionary<Unit, Vector3> WhoIsOn(GridManager grid, List<SpellResolver.WallBlockData> bs)
        {
            if (!On || grid == null) return null; var l = new List<Unit>(); var at = SpellResolver.CellsAt(bs);
            foreach (var u in UnitRegistry.Tracked) if (u != null && !u.IsDead && u.Grid == grid && WallPlan.Touches(at, u.anchor, u.stats.Footprint)) l.Add(u);
            return Where(l);
        }

        /// <summary>De pé, sem animação (quem reconecta).</summary>
        public static void Stand(List<SpellResolver.WallBlockData> bs) { if (On) foreach (var b in bs) DashFx.Runner.WallAdd(b); }
        public static void Raised(List<SpellResolver.WallBlockData> bs, Dictionary<Unit, Vector3> was, Vector3 from) { if (On) DashFx.Runner.WallRise(bs, was, from); }
        public static void Pushed(List<SpellResolver.WallBlockData> bs, Dictionary<Unit, Vector3> was, Vector2Int by) { if (On) DashFx.Runner.WallSlide(bs, was, by); }
        public static void Gone(List<SpellResolver.WallBlockData> bs, Dictionary<Unit, Vector3> was, WallEnd how) { if (On) DashFx.Runner.WallGone(bs, was, how); }
        public static void Hurt(SpellResolver.WallBlockData b, Vector2Int cell, bool cured) { if (On) DashFx.Runner.WallHurt(b, cell, cured); }

        /// <summary>Quem ergueu chama a parede de novo: ela acende até a hora de andar ou explodir.</summary>
        public static void Charge(int wallId) { if (On) DashFx.Runner.WallCharge(wallId, DashFx.FireContact(FireKind.Wall)); }

        /// <summary>Lugares da magia no chão, para os círculos de Mana: onde os blocos vão subir, do mais perto para o mais longe.</summary>
        public static List<(System.Func<Vector3>, float)> Marks(Unit caster, PlannedSpell ps)
        {
            var l = new List<(System.Func<Vector3>, float)>(); var grid = caster.Grid; if (grid == null || WallPlan.Reuses(ps.WallAct)) return l; var s = ps.Def; var target = SpellResolver.WallTarget(caster, ps);
            var up = WallPlan.Valid(WallPlan.PiecesOf(ps.WallAct, ps.Pieces, target), ps.WallAct, target, caster.anchor, caster.stats.Footprint, SpellResolver.Reach(caster, s), SpellResolver.WallPieces(caster, s), p => grid.CanRaiseWall(p));
            foreach (var p in up) { var at = grid.AnchorToWorldCenter(p, SpellResolver.WallSize); l.Add((() => at, 0f)); }
            return l;
        }
        /// <summary>Meio da magia, para o corpo de quem conjura e a câmera olharem.</summary>
        public static Vector3 Middle(Unit caster, PlannedSpell ps, Vector3 other)
        {
            var at = WallPlan.Reuses(ps.WallAct) ? SpellResolver.CellsAt(SpellResolver.WallsOf(caster.Grid, ps.WallId)) : WallPlan.PiecesOf(ps.WallAct, ps.Pieces, SpellResolver.WallTarget(caster, ps)); if (at.Count == 0) return other;
            var sum = Vector3.zero; foreach (var p in at) sum += caster.Grid.AnchorToWorldCenter(p, SpellResolver.WallSize); return sum / at.Count;
        }
    }

    /// <summary>
    /// A Muralha na tela (2026-12-26, escolhas do Marcus: placas com peso e pedras que se montam em Mana). Cada bloco é uma malha própria: quatro colunas de
    /// placas que sobem do chão e pedras de Mana que giram em volta e se encaixam nas frestas. O terreno por baixo não muda na tela: a altura da regra muda
    /// na hora, e aqui o bloco e quem está em cima chegam lá no tempo do desenho. Só desenho.
    /// </summary>
    public sealed partial class DashFx
    {
        private const int WallStill = 0, WallUp = 1, WallSink = 2; private const float SlabTime = 0.30f, KeyTime = 0.46f, SlideTime = 0.42f, SinkTime = 0.55f;
        private sealed class Piece { public int From, Count; public Vector3 Center; public bool Key; public float Order, Turn; }
        private sealed class WallVis
        {
            public SpellResolver.WallBlockData B; public GameObject Go; public Mesh Mesh; public MeshRenderer R; public readonly List<Piece> Pieces = new List<Piece>();
            public Vector3[] V, N, V1, N1; public Vector4[] U1; public float H, Size, T, Glow, Flash, Crack, Charge, Slide = -1f; public int State; public Vector3 By, At; public bool Last, Locked, Loose;   // Loose: sem regra por trás (Ver animações)
            /// <summary>Quanto o topo ainda falta subir (≤ 0): quem está em cima acompanha.</summary>
            public float Top;
        }
        private sealed class Rider { public Unit U; public Vector3 Off; public float T, Life, Arc; public int Mode; public WallVis On; }   // 0 pula para o lado, 1 sobe com o bloco, 2 cai, 3 desliza junto, 4 desce com o bloco
        private readonly List<WallVis> _walls = new List<WallVis>(); private readonly List<Rider> _riders = new List<Rider>(); private Material _wallMaterial; private MaterialPropertyBlock _wallProps;
        private static readonly int CrackId = Shader.PropertyToID("_Crack"), GlowId = Shader.PropertyToID("_Glow"), FlashId = Shader.PropertyToID("_Flash");
        /// <summary>Blocos de Muralha desenhados agora (testes).</summary>
        public int WallCount => _walls.Count;
        /// <summary>Segundos até a última parede terminar de subir ou deslizar.</summary>
        public float WallBusy { get { float t = 0f; foreach (var w in _walls) { if (w.State == WallUp) t = Mathf.Max(t, SlabTime + 0.10f - w.T); if (w.Slide >= 0f) t = Mathf.Max(t, SlideTime - w.Slide); } return t; } }

        // ---------------------------------------------------------------- montar

        private static float R01(System.Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);
        private static readonly float[][] Glyphs =
        {
            new[] { 0f, -1f, 0f, 1f, 0f, 0.9f, 0.6f, 0.3f, 0f, 0.2f, 0.6f, -0.4f }, new[] { -0.5f, -1f, -0.5f, 1f, -0.5f, 0f, 0.5f, 0.6f, 0.5f, 0.6f, 0.5f, -1f }, new[] { 0f, -1f, 0f, 1f, -0.6f, 0.4f, 0f, 1f, 0.6f, 0.4f, 0f, 1f },
            new[] { -0.6f, 0f, 0f, 0.9f, 0f, 0.9f, 0.6f, 0f, 0.6f, 0f, 0f, -0.9f, 0f, -0.9f, -0.6f, 0f, -0.25f, 0f, 0.25f, 0f }, new[] { -0.5f, 1f, 0.5f, 0.3f, 0.5f, 0.3f, -0.5f, -0.3f, -0.5f, -0.3f, 0.5f, -1f },
        };

        private void BuildWall(WallVis w)
        {
            var g = w.B.grid; const int S = SpellResolver.WallSize; int low = int.MaxValue; foreach (int h in w.B.baseHeights) low = Mathf.Min(low, h); var b = w.B.Cell;
            Vector3 o = g.AnchorToWorldCenter(b, S), a00 = g.AnchorToWorldCenter(b, 1), ex = g.AnchorToWorldCenter(b + Vector2Int.right, 1) - a00, ez = g.AnchorToWorldCenter(b + Vector2Int.up, 1) - a00; ex.y = ez.y = 0f;
            BuildWall(w, ex, ez, Mathf.Max(ex.magnitude, (g.GetHeight(b.x, b.y) - low) * g.HeightStep) + 0.02f, b.x * 7919 + b.y * 104729 + 17);
        }

        /// <summary><paramref name="ex"/> e <paramref name="ez"/> = uma célula para cada lado do mapa; <paramref name="H"/> = altura no mundo. O zero da malha é o meio do topo.</summary>
        private void BuildWall(WallVis w, Vector3 ex, Vector3 ez, float H, int seedOf)
        {
            Shapes(); const float half = SpellResolver.WallSize * 0.5f; float cell = ex.magnitude; w.Size = cell * SpellResolver.WallSize; w.H = H; var r = new System.Random(seedOf);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var u0 = new List<Vector4>(); var u1 = new List<Vector4>();
            Vector3 P(float x, float y, float z) => ex * x + ez * z + Vector3.up * y;
            void Tri(Vector3 a, Vector3 b, Vector3 d, Vector3 from, Color tint, float bevel, float seed, float rune)
            {
                var m = Vector3.Cross(b - a, d - a); if (m.sqrMagnitude < 1e-12f) return; m.Normalize(); if (Vector3.Dot(m, (a + b + d) / 3f - from) < 0f) m = -m; var k = tint.linear; k.a = bevel;
                foreach (var p in new[] { a, b, d }) { v.Add(p); n.Add(m); c.Add(k); u0.Add(new Vector4(p.x / cell, (p.y + H) / cell, p.z / cell, seed)); u1.Add(new Vector4(rune, Mathf.Clamp01((p.y + H) / H), 0f, 0f)); }
            }
            Color Tint() => Color.Lerp(Granite, Slate, R01(r, 0.05f, 0.95f)) * R01(r, 0.92f, 1.12f);
            void Slab(float x0, float x1, float z0, float z1, float y0, float y1, bool cap, float order)
            {
                var piece = new Piece { From = v.Count, Center = P((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), Order = order }; var tint = Tint(); float seed = R01(r, 0f, 9f), b = 0.075f, by = 0.075f * cell; var mid = piece.Center;
                if (x0 <= -half) x0 += R01(r, 0f, 0.20f); if (x1 >= half) x1 -= R01(r, 0f, 0.20f); if (z0 <= -half) z0 += R01(r, 0f, 0.20f); if (z1 >= half) z1 -= R01(r, 0f, 0.20f);   // relevo: nenhuma placa no mesmo plano
                var pt = new Vector3[8, 3];   // canto → ponto na face x, y e z
                for (int i = 0; i < 8; i++)
                {
                    int sx = (i & 1) * 2 - 1, sy = (i >> 1 & 1) * 2 - 1, sz = (i >> 2 & 1) * 2 - 1; float x = sx > 0 ? x1 : x0, y = sy > 0 ? y1 : y0, z = sz > 0 ? z1 : z0, jx = R01(r, 0f, 0.13f) * sx, jz = R01(r, 0f, 0.13f) * sz; x -= jx; z -= jz;
                    pt[i, 0] = P(x, y - sy * by, z - sz * b); pt[i, 1] = P(x - sx * b, y, z - sz * b); pt[i, 2] = P(x - sx * b, y - sy * by, z);
                }
                void Face(int a, int i0, int i1, int i2, int i3, bool flat)
                {
                    Vector3 q0 = pt[i0, a], q1 = pt[i1, a], q2 = pt[i2, a], q3 = pt[i3, a], m = (q0 + q1 + q2 + q3) * 0.25f; if (!flat) { var dir = Vector3.Cross(q1 - q0, q3 - q0).normalized; if (Vector3.Dot(dir, m - mid) < 0f) dir = -dir; m += (q0 - m) * R01(r, -0.45f, 0.45f) + (q1 - m) * R01(r, -0.45f, 0.45f) + dir * R01(r, 0.05f, 0.24f) * cell; }
                    Tri(q0, q1, m, mid, tint, 0f, seed, 0f); Tri(q1, q2, m, mid, tint, 0f, seed, 0f); Tri(q2, q3, m, mid, tint, 0f, seed, 0f); Tri(q3, q0, m, mid, tint, 0f, seed, 0f);
                }
                Face(0, 0, 2, 6, 4, false); Face(0, 1, 3, 7, 5, false); Face(2, 0, 1, 3, 2, false); Face(2, 4, 5, 7, 6, false); if (cap) Face(1, 2, 3, 7, 6, true);
                void Edge(int i, int j, int a, int d) { Tri(pt[i, a], pt[j, a], pt[j, d], mid, tint, 1f, seed, 0f); Tri(pt[i, a], pt[j, d], pt[i, d], mid, tint, 1f, seed, 0f); }
                Edge(0, 2, 0, 2); Edge(1, 3, 0, 2); Edge(4, 6, 0, 2); Edge(5, 7, 0, 2); Edge(2, 6, 0, 1); Edge(3, 7, 0, 1); Edge(2, 3, 2, 1); Edge(6, 7, 2, 1); Edge(0, 4, 0, 1); Edge(1, 5, 0, 1); Edge(0, 1, 2, 1); Edge(4, 5, 2, 1);
                for (int i = 0; i < 8; i++) Tri(pt[i, 0], pt[i, 1], pt[i, 2], mid, tint, 1f, seed, 0f);
                piece.Count = v.Count - piece.From; w.Pieces.Add(piece);
            }
            // quatro colunas em cata-vento, cada uma com uma emenda a uma altura
            float sx0 = R01(r, -0.45f, 0.45f), za = R01(r, -0.5f, 0.5f), zb = R01(r, -0.5f, 0.5f); var cols = new[] { (-half, sx0, -half, za), (-half, sx0, za, half), (sx0, half, -half, zb), (sx0, half, zb, half) }; int k0 = 0;
            foreach (var (x0, x1, z0, z1) in cols) { float cut = -H * R01(r, 0.36f, 0.62f), order = k0++ * 0.03f; Slab(x0, x1, z0, z1, -H, cut, false, order); Slab(x0, x1, z0, z1, cut, 0f, true, order); }
            // runas entalhadas nas quatro faces
            for (int f = 0; f < 4; f++)
            {
                var piece = new Piece { From = v.Count, Center = P(0f, -H * 0.5f, 0f), Order = 0.10f }; /* depois da última coluna: a runa nunca aparece sem a placa dela */ var gl = Glyphs[r.Next(Glyphs.Length)]; float at = R01(r, -0.9f, 0.9f), up = -H * R01(r, 0.30f, 0.44f), s = 0.62f * cell, wide = 0.075f; int side = f < 2 ? 1 : -1; bool onX = (f & 1) == 0;
                Vector3 Q(float a, float y) => onX ? P(side * (half + 0.065f), up + y * s, at + a * 0.62f) : P(at + a * 0.62f, up + y * s, side * (half + 0.065f));
                for (int i = 0; i + 3 < gl.Length; i += 4)
                {
                    Vector2 a = new Vector2(gl[i], gl[i + 1]), b = new Vector2(gl[i + 2], gl[i + 3]), d = (b - a).normalized * wide, t = new Vector2(-d.y, d.x); a -= d; b += d;
                    Vector3 q0 = Q(a.x - t.x, a.y - t.y), q1 = Q(a.x + t.x, a.y + t.y), q2 = Q(b.x + t.x, b.y + t.y), q3 = Q(b.x - t.x, b.y - t.y); Tri(q0, q1, q2, piece.Center, Slate, 0f, 0f, 1f); Tri(q0, q2, q3, piece.Center, Slate, 0f, 0f, 1f);
                }
                piece.Count = v.Count - piece.From; w.Pieces.Add(piece);
            }
            // pedras de Mana: encaixam nas frestas, meio para fora
            for (int j = 0; j < 7; j++)
            {
                bool onX = (j & 1) == 0; int side = (j & 2) == 0 ? 1 : -1; float along = R01(r, -1.4f, 1.4f), y = -H * (j < 4 ? R01(r, 0.62f, 0.95f) : R01(r, 0.18f, 0.55f)); var at = onX ? P(side * (half - 0.16f), y, along) : P(along, y, side * (half - 0.16f)); if (j == 6) at = P((half - 0.2f) * side, -H * 0.82f, (half - 0.2f) * -side); var press = (onX ? ex : ez).normalized;
                var piece = new Piece { From = v.Count, Center = at, Key = true, Order = 0.03f + j * 0.022f, Turn = R01(r, 0f, 6.28f) }; var cut = _cuts[r.Next(Chunks)]; var rot = Quaternion.Euler(R01(r, 0f, 360f), R01(r, 0f, 360f), R01(r, 0f, 360f)); float size = cell * (j < 4 || j == 6 ? R01(r, 1.15f, 1.7f) : R01(r, 0.8f, 1.15f)), seed = R01(r, 0f, 9f); var tint = Tint(); Vector3 Q(int i) { var q = rot * cut.V[i] * size; return at + q - press * Vector3.Dot(q, press) * 0.42f; }
                for (int i = 0; i < cut.V.Length; i += 3) Tri(Q(i), Q(i + 1), Q(i + 2), at, tint, 0f, seed, 0f);
                piece.Count = v.Count - piece.From; w.Pieces.Add(piece);
            }
            w.V = v.ToArray(); w.N = n.ToArray(); w.V1 = (Vector3[])w.V.Clone(); w.N1 = (Vector3[])w.N.Clone(); w.U1 = u1.ToArray(); var t0 = new int[v.Count]; for (int i = 0; i < t0.Length; i++) t0[i] = i;
            w.Mesh = new Mesh { name = "Muralha" }; w.Mesh.MarkDynamic(); w.Mesh.SetVertices(w.V); w.Mesh.SetNormals(w.N); w.Mesh.SetColors(c); w.Mesh.SetUVs(0, u0); w.Mesh.SetUVs(1, w.U1); w.Mesh.SetTriangles(t0, 0);
            w.Mesh.bounds = new Bounds(new Vector3(0f, -H * 0.5f, 0f), new Vector3(w.Size * 4f, H * 4f, w.Size * 4f));
            if (_wallMaterial == null) { var sh = Resources.Load<Shader>("Shaders/PangeaWall"); if (sh == null) sh = Shader.Find("Pangea/Wall"); _wallMaterial = new Material(sh) { name = "Muralha" }; _wallMaterial.SetColor("_Mana", Mana.Outer); _wallMaterial.SetColor("_ManaCore", Mana.Core); _wallProps = new MaterialPropertyBlock(); }
            w.Go = new GameObject("Muralha"); w.Go.transform.SetParent(transform, false); w.Go.AddComponent<MeshFilter>().sharedMesh = w.Mesh; w.R = w.Go.AddComponent<MeshRenderer>(); w.R.sharedMaterial = _wallMaterial; w.R.sortingOrder = World3D.MeshSortingOrder + 1; w.R.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; w.R.receiveShadows = false;
        }

        private WallVis VisOf(SpellResolver.WallBlockData b) => _walls.Find(w => w.B == b);
        /// <summary>Um bloco já de pé.</summary>
        internal void WallAdd(SpellResolver.WallBlockData b) { if (b.grid == null || VisOf(b) != null) return; var w = new WallVis { B = b, Crack = Worn(b) }; BuildWall(w); Place(w); Paint(w); _walls.Add(w); }
        /// <summary>Um bloco sem regra por trás (Ver animações): sobe em <paramref name="at"/>, fica <paramref name="stay"/> segundos e afunda.</summary>
        internal void WallShow(Vector3 at, Vector3 ex, Vector3 ez, float height, float wait, bool last)
        {
            var w = new WallVis { B = new SpellResolver.WallBlockData { hp = 1, hpMax = 1 }, Loose = true, State = WallUp, T = -wait, Last = last, At = at + Vector3.up * height }; BuildWall(w, ex, ez, height, _walls.Count * 31 + 5); Pose(w); Place(w); Paint(w); _walls.Add(w); if (wait <= 0f) Say("sfx_wall_rise");
        }
        internal void WallHide() { foreach (var w in _walls) if (w.Loose && w.State != WallSink) { w.State = WallSink; w.T = 0f; Dust4(w, 0.7f); } }
        private static float Worn(SpellResolver.WallBlockData b) => b.hpMax > 0 ? 1f - Mathf.Clamp01((float)b.hp / b.hpMax) : 0f;

        // ---------------------------------------------------------------- o que aconteceu

        internal void WallRise(List<SpellResolver.WallBlockData> bs, Dictionary<Unit, Vector3> was, Vector3 from)
        {
            var l = new List<WallVis>(); foreach (var b in bs) { WallAdd(b); var w = VisOf(b); if (w != null) l.Add(w); } if (l.Count == 0) return;
            l.Sort((a, b) => (a.At - from).sqrMagnitude.CompareTo((b.At - from).sqrMagnitude)); float gap = Mathf.Min(0.07f, 0.50f / l.Count);
            for (int i = 0; i < l.Count; i++) { l[i].State = WallUp; l[i].T = -i * gap; l[i].Last = i == l.Count - 1; Pose(l[i]); }
            Say("sfx_wall_rise");
            if (was != null) foreach (var kv in was)
            {
                var u = kv.Key; if (u == null) continue; var on = l.Find(w => GridManager.FootprintsOverlap(w.B.Cell, SpellResolver.WallSize, u.anchor, u.stats.Footprint));
                if (on != null) Carry(u, kv.Value, 1, SlabTime + 0.6f, 0f, on); else if ((u.WorldOf(u.anchor) - kv.Value).sqrMagnitude > 1e-4f && !u.BodyMoving) Carry(u, kv.Value, 0, 0.32f, on == null ? 0.22f * l[0].Size : 0f);
            }
        }

        internal void WallSlide(List<SpellResolver.WallBlockData> bs, Dictionary<Unit, Vector3> was, Vector2Int by)
        {
            var move = Vector3.zero; foreach (var b in bs) { var w = VisOf(b); if (w == null) continue; var to = b.grid.AnchorToWorldCenter(b.Cell, SpellResolver.WallSize); move = b.grid.AnchorToWorldCenter(b.Cell - by, SpellResolver.WallSize) - to; move.y = w.At.y - to.y; w.By = move; w.Slide = 0f; w.Glow = Mathf.Max(w.Glow, 0.8f); Place(w); }
            Say("sfx_wall_push"); if (was == null) return;
            foreach (var kv in was) if (kv.Key != null && (kv.Key.WorldOf(kv.Key.anchor) - kv.Value).sqrMagnitude > 1e-4f && !kv.Key.BodyMoving) Carry(kv.Key, kv.Value, 3, SlideTime, 0f);
        }

        internal void WallGone(List<SpellResolver.WallBlockData> bs, Dictionary<Unit, Vector3> was, WallEnd how)
        {
            bool any = false; float s = 1f;
            foreach (var b in bs)
            {
                var w = VisOf(b); if (w == null) continue; any = true; s = w.Size;
                if (how == WallEnd.Time) { w.State = WallSink; w.T = 0f; w.Slide = -1f; Dust4(w, 0.7f); continue; }
                if (how != WallEnd.Silent) Shatter(w, how == WallEnd.Burst); Kill(w.Mesh); Kill(w.Go); _walls.Remove(w);
            }
            if (!any) return; if (how == WallEnd.Time) Say("sfx_wall_rise", 0.7f); else if (how != WallEnd.Silent) Say("sfx_wall_fall"); if (how == WallEnd.Burst) Say("sfx_wall_slam", 0.9f);
            if (was != null) foreach (var kv in was) if (kv.Key != null && !kv.Key.BodyMoving) Carry(kv.Key, kv.Value, how == WallEnd.Time ? 4 : 2, how == WallEnd.Time ? SinkTime : 0.30f, how == WallEnd.Burst ? 0.18f * s : 0f);
        }

        /// <summary>Levou dano (racha, solta lascas) ou foi consertada pela Terra (as frestas acendem).</summary>
        internal void WallHurt(SpellResolver.WallBlockData b, Vector2Int cell, bool cured)
        {
            var w = VisOf(b); if (w == null) return; if (cured) { w.Glow = 0.9f; Say("sfx_wall_lock", 0.8f); return; }
            w.Flash = 1f; Say("sfx_wall_crack"); var out_ = b.grid.AnchorToWorldCenter(cell, 1) - w.At; out_.y = 0f; out_ = out_.sqrMagnitude > 1e-4f ? out_.normalized : Vector3.back; float c = w.Size * 0.25f; var at = w.At + out_ * w.Size * 0.5f - Vector3.up * w.H * 0.4f; float floor = w.At.y - w.H;
            for (int i = 0; i < (Light ? 2 : 9); i++) Toss(AnyChunk, at + Vector3.up * Rnd(-0.3f, 0.3f) * w.H, (out_ * Rnd(1.2f, 3f) + Vector3.up * Rnd(0.6f, 2.4f) + Ball3() * 0.7f) * c * 1.6f, c * Rnd(0.14f, 0.34f), Rnd(0.55f, 0.9f), c * 14f, floor, Granite);
            for (int i = 0; i < (Light ? 1 : 4); i++) Billow3(at, (out_ + Ball3() * 0.6f) * c * 2f, Grit, c * 0.25f, c * Rnd(0.6f, 0.9f), Rnd(0.3f, 0.5f), 0.8f);
        }

        /// <summary>Quem conjura chama a parede de novo: as runas e as frestas acendem até a hora.</summary>
        internal void WallCharge(int wallId, float seconds) { foreach (var w in _walls) if (w.B.wallId == wallId) w.Charge = Mathf.Max(0.05f, seconds); }

        // ---------------------------------------------------------------- pedaços

        private void Dust4(WallVis w, float force)
        {
            float c = w.Size * 0.25f, floor = w.At.y - w.H; for (int i = 0; i < (Light ? 2 : 9); i++) { var d = Flat3(6.2832f * (i + Rnd(-0.3f, 0.3f)) / 9f); Billow3(new Vector3(w.At.x, floor, w.At.z) + d * w.Size * 0.52f + Vector3.up * c * 0.2f, (d * Rnd(1.2f, 2.4f) + Vector3.up * Rnd(0.3f, 0.9f)) * c * 2f * force, Grit, c * 0.3f, c * Rnd(0.8f, 1.35f), Rnd(0.35f, 0.65f), 0.85f); }
        }

        private void Shatter(WallVis w, bool burst)
        {
            float c = w.Size * 0.25f, floor = w.At.y - w.H; int n = Light ? 1 : 3; Dust4(w, burst ? 1.7f : 1f);
            foreach (var p in w.Pieces)
            {
                if (p.Count == 0 || (p.Count < 60 && !p.Key)) continue; var at = w.At + p.Center; var d = new Vector3(p.Center.x, 0f, p.Center.z).normalized; bool floats = p.Key && !Light;
                for (int i = 0; i < (p.Key ? 1 : n); i++)
                {
                    var q = at + Ball3() * c * 0.7f; q.y = Mathf.Max(floor + c * 0.3f, q.y);
                    var r = Toss(AnyChunk, q, burst ? (d * Rnd(2.6f, 5.2f) + Vector3.up * Rnd(1.6f, 4.6f) + Ball3()) * c * 2f : (d * Rnd(0.2f, 1.1f) + Vector3.up * Rnd(-0.4f, 0.8f)) * c * 2f, c * (p.Key ? Rnd(0.5f, 0.9f) : Rnd(0.45f, 1.7f)), Rnd(0.8f, 1.3f), c * 22f, floor, Granite);
                    if (floats) { r.Fall = burst ? c * 4f : -c * 2.2f; r.Life = Rnd(0.9f, 1.4f); r.Light0 = 0.55f; r.Light1 = 0.55f; r.Glow = Mana.Outer; r.Drag = 1.4f; } else { r.Size = Vector3.Scale(r.Size, new Vector3(Rnd(0.7f, 1.3f), Rnd(0.55f, 0.95f), Rnd(0.7f, 1.3f))); if (burst) { r.Glow = Mana.Outer; r.Light0 = 0.10f; r.Light1 = 0f; } }
                }
            }
            if (!burst) return; var mid = new Vector3(w.At.x, floor + w.H * 0.4f, w.At.z); Halo(mid, Mana, w.Size * 0.4f, w.Size * 1.1f, 0.22f, 0.9f, 1f); Rift(new Vector3(w.At.x, floor, w.At.z), w.Size * 0.75f, 2.2f, 1f); Lamp(mid, w.Size * 2.2f, 1.1f, 0.25f, Mana.Outer);
            for (int i = 0; i < (Light ? 2 : 10); i++) Spark(mid, (Ball3() + Vector3.up * 0.3f) * c * Rnd(6f, 12f), Mana, c * 0.05f, Rnd(0.2f, 0.4f), c * 8f);
        }

        // ---------------------------------------------------------------- quadro a quadro

        /// <summary>Leva o corpo do lugar em que ele estava na tela até onde a regra o pôs.</summary>
        private void Carry(Unit u, Vector3 from, int mode, float life, float arc, WallVis on = null)
        {
            _riders.RemoveAll(r => r.U == u); _riders.Add(new Rider { U = u, Off = from - u.WorldOf(u.anchor), Mode = mode, Life = life, Arc = arc, On = on });
        }

        private static float Back(float k) { k = Mathf.Clamp01(k) - 1f; return 1f + k * k * (2.1f * k + 1.1f); }

        private void Place(WallVis w)
        {
            var g = w.B.grid; if (!w.Loose && w.State != WallSink && g != null) w.At = g.AnchorToWorldCenter(w.B.Cell, SpellResolver.WallSize); var off = Vector3.zero;
            if (w.Slide >= 0f) off = w.By * (1f - Ease01(w.Slide / SlideTime)); if (w.State == WallSink) off.y = -w.H * Ease01(w.T / SinkTime);
            if (w.Go != null) w.Go.transform.position = w.At + off;
        }

        private void Paint(WallVis w) { _wallProps.SetFloat(CrackId, w.Crack); _wallProps.SetFloat(GlowId, w.Glow); _wallProps.SetFloat(FlashId, w.Flash); w.R.SetPropertyBlock(_wallProps); }

        /// <summary>Subindo: cada coluna de placas no seu tempo, e as pedras de Mana em volta até se encaixarem.</summary>
        private bool Pose(WallVis w)
        {
            bool done = true; float c = w.Size * 0.25f; w.Top = -w.H * (1f - Mathf.Min(1f, Back(w.T / SlabTime)));
            foreach (var p in w.Pieces)
            {
                Vector3 move; var turn = Quaternion.identity; float size = 1f, mana = 0f, t = w.T - p.Order;
                if (!p.Key) { float k = Mathf.Clamp01(t / SlabTime); if (k < 1f) done = false; move = Vector3.up * (-w.H * (1f - Back(k)) - (k <= 0f ? w.H * 0.1f : 0f)); }
                else
                {
                    float k = Light ? (t > 0f ? 1f : 0f) : Mathf.Clamp01(t / KeyTime), e = k * k * (3f - 2f * k); if (k < 1f) done = false; var flat = new Vector3(p.Center.x, 0f, p.Center.z); float a = p.Turn + 7.5f * k, far = w.Size * (0.95f - 0.25f * e);
                    var orbit = new Vector3(Mathf.Cos(a) * far, -w.H * Mathf.Lerp(0.95f, 0.35f, k) , Mathf.Sin(a) * far); move = Vector3.Lerp(orbit - p.Center, Vector3.zero, e * e); turn = Quaternion.Euler(500f * (1f - e), 380f * (1f - e), 0f); size = Mathf.Clamp01(k * 7f); mana = Mathf.Clamp01(1f - (t - KeyTime) / 0.45f); if (mana > 0f) done = false; if (t <= 0f) size = 0f;
                }
                for (int i = p.From; i < p.From + p.Count; i++)
                {
                    if (p.Key) { w.V1[i] = p.Center + move + turn * (w.V[i] - p.Center) * size; w.N1[i] = turn * w.N[i]; } else w.V1[i] = w.V[i] + move;
                    var u = w.U1[i]; u.z = mana; w.U1[i] = u;
                }
            }
            w.Mesh.SetVertices(w.V1, 0, w.V1.Length, UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds); w.Mesh.SetNormals(w.N1); w.Mesh.SetUVs(1, w.U1); return done;
        }

        private void StepWalls(float dt)
        {
            for (int i = _walls.Count - 1; i >= 0; i--)
            {
                var w = _walls[i]; if (w.Go == null || (!w.Loose && w.State != WallSink && (w.B.grid == null || !SpellResolver.WallBlocks.Contains(w.B)))) { Kill(w.Mesh); if (w.Go != null) Kill(w.Go); _walls.RemoveAt(i); continue; }
                if (w.State == WallUp)
                {
                    float before = w.T; w.T += dt; if (before <= 0f && w.T > 0f) { Dust4(w, 1f); float c = w.Size * 0.25f, floor = w.At.y - w.H; for (int j = 0; j < (Light ? 1 : 7); j++) { var d = Flat3(Rnd(0f, 6.2832f)); Toss(AnyChunk, new Vector3(w.At.x, floor, w.At.z) + d * w.Size * 0.5f, (d * Rnd(0.4f, 1.6f) + Vector3.up * Rnd(1.6f, 3.6f)) * c * 2f, c * Rnd(0.16f, 0.40f), Rnd(0.6f, 0.95f), c * 16f, floor, Granite); } }
                    bool done = Pose(w); w.Glow = Mathf.Max(w.Glow, Ease01((w.T - 0.34f) / 0.16f)); if (!w.Locked && w.T >= 0.03f + KeyTime + 0.10f) { w.Locked = true; if (w.Last) Say("sfx_wall_lock"); }
                    if (done) { w.State = WallStill; w.Top = 0f; }
                }
                else if (w.Charge > 0f) { w.Glow = Mathf.MoveTowards(w.Glow, 1f, dt / w.Charge); w.Flash = Mathf.Max(w.Flash, w.Glow * 0.6f); w.Charge = w.Glow >= 1f ? 0f : w.Charge; }
                else if (w.Glow > 0f) w.Glow = Mathf.MoveTowards(w.Glow, 0f, dt / 1.3f);
                if (w.State == WallSink) { w.T += dt; if (w.T >= SinkTime) { Kill(w.Mesh); Kill(w.Go); _walls.RemoveAt(i); continue; } }
                if (w.Slide >= 0f)
                {
                    w.Slide += dt; if (!Light && Rnd(0f, 1f) < dt * 22f) { float c = w.Size * 0.25f; var d = -w.By.normalized; Billow3(w.Go.transform.position + d * w.Size * 0.5f + Flat3(Rnd(0f, 6.28f)) * c - Vector3.up * (w.H - c * 0.2f), (d + Vector3.up * 0.5f) * c * 2f, Grit, c * 0.3f, c * Rnd(0.8f, 1.2f), Rnd(0.3f, 0.5f), 0.85f); }
                    if (w.Slide >= SlideTime) w.Slide = -1f;
                }
                w.Flash = Mathf.MoveTowards(w.Flash, 0f, dt / 0.45f); w.Crack = Mathf.MoveTowards(w.Crack, Worn(w.B), dt * 2.5f); Place(w); Paint(w);
            }
            for (int i = _riders.Count - 1; i >= 0; i--)
            {
                var r = _riders[i]; if (r.U == null || r.U.BodyMoving) { _riders.RemoveAt(i); continue; }   // já começou a andar: o corpo é da andada
                r.T += dt; float k = Mathf.Clamp01(r.T / r.Life), side = 1f - Ease01(r.T / 0.24f); Vector3 off;
                switch (r.Mode)
                {
                    case 1: off = new Vector3(r.Off.x * side, r.On != null ? r.On.Top : 0f, r.Off.z * side); if (r.On == null || r.On.State != WallUp) k = 1f; else k = 0f; break;
                    case 2: off = new Vector3(r.Off.x * side, r.Off.y * (1f - k * k), r.Off.z * side) + Vector3.up * r.Arc * 4f * k * (1f - k); break;
                    case 3: off = r.Off * (1f - Ease01(k)); break;
                    case 4: off = new Vector3(r.Off.x * (1f - Ease01(k)), r.Off.y * (1f - Ease01(k)), r.Off.z * (1f - Ease01(k))); break;
                    default: { float e = 1f - (1f - k) * (1f - k); off = r.Off * (1f - e) + Vector3.up * r.Arc * 4f * k * (1f - k); break; }
                }
                r.U.transform.position = r.U.WorldOf(r.U.anchor) + (k >= 1f ? Vector3.zero : off); if (k >= 1f) _riders.RemoveAt(i);
            }
        }

        private void DropWallsFx() { foreach (var w in _walls) { Kill(w.Mesh); if (w.Go != null) Kill(w.Go); } _walls.Clear(); _riders.Clear(); Kill(_wallMaterial); }

        // ---------------------------------------------------------------- a magia

        /// <summary>Círculos de Mana no chão onde os blocos vão subir, pedrinhas tremendo e o golpe de quem conjura. Na hora certa a regra ergue a parede.</summary>
        private bool StepWall(Cast c, float dt, Vector3 fwd)
        {
            float t = c.T, go = FireLaunch(FireKind.Wall), hit = FireContact(FireKind.Wall), s = c.Size; var hand = c.Hand(); var foot = c.Owner is Component o ? o.transform.position : hand; bool again = c.Extra >= (int)WallAct.Push;
            if (!Light && !again && c.Folk != null)
            {
                float fade = 1f - Ease01((t - hit) / 0.28f);
                for (int i = 0; i < c.Folk.Count && fade > 0.01f; i++)
                {
                    float open = Ease01((t - 0.05f - 0.018f * i) / 0.24f); if (open <= 0f) continue; var at = c.Folk[i].Item1() + Vector3.up * 0.05f; float R = c.Reach * 0.62f * open; Sheet(at, Vector3.right * R, Vector3.forward * R, Fk.Circle, c.Seed + i, 0f, open, 1f, Mana.Outer, Mana.Core, 0.95f * fade);
                }
                if (t < hit && (c.Next -= dt) <= 0f && c.Folk.Count > 0)
                {   // o chão treme: pedrinhas pulam dentro dos círculos
                    c.Next = 0.022f; var at = c.Folk[(int)Rnd(0f, c.Folk.Count - 0.01f)].Item1(); float a = Rnd(0f, 6.2832f), r = c.Reach * Rnd(0.05f, 0.5f), q = c.Reach * 0.25f; Toss(AnyChunk, at + Flat3(a) * r, Vector3.up * q * Rnd(1.6f, 3.4f) * (0.5f + t / hit), q * Rnd(0.09f, 0.20f), 0.45f, q * 16f, at.y, Granite);
                }
            }
            if (c.Step == 0 && t >= go)
            {   // a mão ou a arma bate no chão
                c.Step = 1; Say("sfx_wall_slam"); var at = new Vector3(hand.x, foot.y, hand.z); Rift(at, s * 0.42f, 1.6f, 0.9f); Halo(at + Vector3.up * s * 0.08f, Mana, s * 0.10f, s * 0.36f, 0.16f, 0.8f, 1f); for (int i = 0; i < (Light ? 1 : 6); i++) { var d = Flat3(6.2832f * i / 6f); Billow3(at + d * s * 0.1f, (d + Vector3.up * 0.35f) * s, Grit, s * 0.05f, s * Rnd(0.12f, 0.18f), Rnd(0.3f, 0.5f), 0.75f); }
            }
            if (t >= hit) c.Landed = true; return t < hit + 0.30f;
        }
    }
}
