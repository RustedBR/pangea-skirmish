using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    /// <summary>
    /// Os fantasmas da Visão arcana no campo (2026-12-27, escolhas do Marcus). No planejamento, cada um que você vê ganha: um fantasma que encena o plano inteiro em
    /// repetição, um parado em cada lugar em que ele vai agir, vultos pelo caminho, a fita do caminho, as casas do golpe, o fio até o alvo e um selo com o nome da ação.
    /// Todos discretos; apontar para alguém acende o plano dele. A fera que ainda pensa treme. No round, um fantasma só, na próxima ação. Só desenho: nada volta para a regra.
    /// </summary>
    [DefaultExecutionOrder(150)]   // depois dos corpos, antes do DashFx, que desenha as fitas deste quadro
    public sealed class PlanGhosts : MonoBehaviour
    {
        /// <summary>Segundos de cada ação na encenação: todos andam no mesmo relógio, como no round.</summary>
        public const float TickSeconds = 0.95f; private const float Rest = 0.8f, Discreet = 0.42f, Lit = 0.80f, Dimmed = 0.13f;
        private static readonly Color Foe = new Color(1f, 0.30f, 0.26f), Friend = new Color(0.32f, 0.66f, 1f), Violet = new Color(0.50f, 0.30f, 1f);
        private static readonly int AlphaId = Shader.PropertyToID("_Alpha"), ShowId = Shader.PropertyToID("_Show"), ShakeId = Shader.PropertyToID("_Shake"), EdgeId = Shader.PropertyToID("_Edge"), FootId = Shader.PropertyToID("_Foot");

        private static PlanGhosts _i;
        /// <summary>Um por batalha, criado quando alguém precisa dele.</summary>
        public static PlanGhosts I { get { if (_i == null) _i = new GameObject("FantasmasDoPlano").AddComponent<PlanGhosts>(); return _i; } }
        /// <summary>Há fantasmas na cena? Não cria nada.</summary>
        public static bool Any => _i != null && _i._bands.Count > 0;

        private sealed class Body { public GameObject Go; public readonly List<Renderer> Parts = new List<Renderer>(); public List<Mesh> Meshes; public Vector3 At; public float Show, Alpha = 1f, Edge = 1f; public bool Leaving; public void Kill(bool meshes) { if (meshes && Meshes != null) foreach (var m in Meshes) Drop(m); Drop(Go); Go = null; } }
        private sealed class Tag { public Vector3 At; public Unit On; public string Text, Icon; public Color Color; public VisualElement El; public int Step, Tick; }
        private sealed class Band { public Unit U; public int Key; public List<GhostStep> Steps = new List<GhostStep>(); public UnitModel3D.GhostRig Actor; public readonly List<Body> Stops = new List<Body>(), Trail = new List<Body>(); public readonly List<Tag> Tags = new List<Tag>(); public readonly List<List<Vector3>> Ways = new List<List<Vector3>>(); public float Doubt, Glow = Discreet, Born, Seed; public bool Dead, OneAhead; }
        private readonly List<Band> _bands = new List<Band>(); private readonly Dictionary<(Texture, bool), Material> _paint = new Dictionary<(Texture, bool), Material>(); private readonly List<Body> _leaving = new List<Body>();
        private Shader _shader; private MaterialPropertyBlock _block; private float _clock; private VisualElement _ui; private Camera _cam; private Unit _focus, _viewer; private GridManager _grid; private bool _dirty; private float _tagSide;
        /// <summary>Quem está vendo: o fio até ele fica vermelho.</summary>
        public Unit Viewer { get => _viewer; set => _viewer = value; }
        /// <summary>Quantos planos estão no campo e quantos corpos parados (testes).</summary>
        public int Plans => _bands.Count; public int Standing { get { int n = 0; foreach (var b in _bands) n += b.Stops.Count; return n; } }

        /// <summary>Liga os selos à tela e à câmera da batalha.</summary>
        public void Attach(VisualElement hud, Camera cam) { _cam = cam; if (_ui != null && _ui.parent == hud) return; if (_ui != null) _ui.RemoveFromHierarchy(); _ui = null; if (hud == null) return; _ui = new VisualElement { name = "fantasmas", pickingMode = PickingMode.Ignore }; _ui.style.position = Position.Absolute; _ui.style.left = _ui.style.right = _ui.style.top = _ui.style.bottom = 0; hud.Insert(0, _ui); foreach (var b in _bands) foreach (var t in b.Tags) t.El = null; }

        // ---------------------------------------------------------------- entrada

        /// <summary>O plano de alguém chegou ou mudou. Rascunho igual não refaz nada.</summary>
        public void Show(Unit u, PlanDraft d, List<Unit> all)
        {
            if (u == null || d == null || u.Model3D == null || u.IsDead) return; int key = GhostSteps.Key(d); var b = _bands.Find(x => x.U == u); float doubt = d.Source == DraftSource.AiThinking && !d.Locked ? 0.35f + 0.65f * (1f - Mathf.Clamp01(d.ConfidencePct / 100f)) : 0f;
            if (b != null && b.Key == key && !b.OneAhead) { b.Doubt = doubt; return; } Build(u, key, GhostSteps.From(d, u, all), doubt, false);
        }
        /// <summary>Planejando, quem ainda termina o que começou no round anterior: a fila de verdade, já decidida (sem dúvida).</summary>
        public void ShowQueue(Unit u, List<Unit> all)
        {
            if (u == null || u.Model3D == null || u.IsDead) return; int key = GhostSteps.QueueKey(u); var b = _bands.Find(x => x.U == u); if (b != null && b.Key == key && !b.OneAhead) return; Build(u, key, GhostSteps.FromQueue(u, all), 0f, false);
        }
        /// <summary>No round: só a próxima ação de cada um.</summary>
        public void ShowNext(Unit u, List<Unit> all)
        {
            var s = GhostSteps.Next(u, all); var b = _bands.Find(x => x.U == u); if (s == null || u.Model3D == null) { if (b != null) Drop(b); return; }
            int key; unchecked { key = (int)s.Type * 397 ^ s.Index * 31; void Mix(int v) => key = key * 31 + v; Mix(s.At.x); Mix(s.At.y); Mix(s.Pos.x); Mix(s.Pos.y); Mix(s.Aim.x); Mix(s.Aim.y); Mix(s.Spell != null ? s.Spell.id.GetHashCode() : 0); Mix(s.Target != null ? (int)UnitRegistry.GetId(s.Target) : 0); if (s.Cells != null) foreach (var c in s.Cells) Mix(c.x * 1000 + c.y); }
            if (b != null && b.OneAhead && b.Key == key) return; Build(u, key, new List<GhostStep> { s }, 0f, true);
        }
        public void Hide(Unit u) { var b = _bands.Find(x => x.U == u); if (b != null) Drop(b); }
        /// <summary>Some tudo, desmanchando no ar.</summary>
        public void Clear() { for (int i = _bands.Count - 1; i >= 0; i--) Drop(_bands[i]); }
        /// <summary>Some tudo na hora, sem desmanchar: o lugar em que estavam não vale mais.</summary>
        public void Wipe() { Clear(); foreach (var x in _leaving) x.Kill(true); _leaving.Clear(); }
        /// <summary>Celular e batalha dos exércitos: sem vultos, e só o apontado encena.</summary>
        private static bool Lean => DashFx.Light || BattleHUD.Phone;
        /// <summary>Quem está apontado: o plano dele acende e os outros apagam. null = todos discretos.</summary>
        public void Focus(Unit u) { if (_focus == u) return; _focus = u; _dirty = true; }

        private void Drop(Band b)
        {
            _bands.Remove(b); _dirty = true; foreach (var x in b.Stops) { x.Leaving = true; _leaving.Add(x); } foreach (var x in b.Trail) { x.Leaving = true; _leaving.Add(x); } b.Actor?.Kill(); foreach (var t in b.Tags) t.El?.RemoveFromHierarchy();
        }

        // ---------------------------------------------------------------- montagem

        private Material Paint(Texture tex, bool foe)
        {
            if (_paint.TryGetValue((tex, foe), out var m) && m != null) return m; if (_shader == null) { _shader = Resources.Load<Shader>("Shaders/PangeaPlanGhost"); if (_shader == null) _shader = Shader.Find("Pangea/PlanGhost"); }
            m = new Material(_shader) { name = "fantasma" }; if (tex != null) m.SetTexture("_BaseMap", tex); m.SetColor("_Tint", Violet); m.SetColor("_Rim", foe ? Foe : Friend); return _paint[(tex, foe)] = m;
        }
        private bool IsFoe(Unit u) => _viewer == null ? u.team == Team.Enemy : u.IsHostileTo(_viewer);
        private Vector3 Spot(Vector2Int a, int fp) => _grid.AnchorToWorldCenter(a, fp);

        private void Build(Unit u, int key, List<GhostStep> steps, float doubt, bool oneAhead)
        {
            _grid = u.Grid; if (_grid == null) return; var old = _bands.Find(x => x.U == u); if (old != null) Drop(old); _dirty = true; bool foe = IsFoe(u); int fp = u.stats.Footprint;
            var b = new Band { U = u, Key = key, Steps = steps, Doubt = doubt, OneAhead = oneAhead, Born = _clock, Seed = (UnitRegistry.GetId(u) * 0.37f) % 9f }; _bands.Add(b); if (steps.Count == 0) return; b.Actor = u.Model3D.MakeGhost(t => Paint(t, foe)); if (b.Actor == null) return; float s = b.Actor.Size;
            // caminho de cada andada, com a altura do chão
            foreach (var st in steps)
            {
                var way = new List<Vector3>(); if (st.Moves && st.Pos != st.At) { way.Add(Spot(st.At, fp)); if (st.Route != null) foreach (var c in st.Route) way.Add(Spot(c, fp)); if ((way[way.Count - 1] - Spot(st.Pos, fp)).sqrMagnitude > 1e-4f) way.Add(Spot(st.Pos, fp)); } b.Ways.Add(way);
            }
            // um parado em cada lugar em que ele age (ou onde termina), na pose da ação
            for (int i = 0; i < steps.Count; i++)
            {
                var st = steps[i]; bool acts = !st.Moves && st.Type != ActionType.Wait, last = i == steps.Count - 1; if (!acts && !last) continue; if (st.Pos == u.anchor && (oneAhead || i == 0)) continue; if (!acts && !st.Moves && i > 0) continue; if (acts) { int same = b.Stops.FindIndex(x => (x.At - Spot(st.Pos, fp)).sqrMagnitude < 0.01f); if (same >= 0 && !st.HasAim) continue; }
                PoseFor(b, st, 0.98f, out var name, out float at); Turn(b, i, st); b.Actor.Root.position = Spot(st.Pos, fp); if (!b.Actor.Pose(name, at)) b.Actor.Pose("idle", 0f); var body = Bake(b.Actor); body.At = Spot(st.Pos, fp); b.Stops.Add(body);
            }
            // vultos pelo caminho, cada vez mais nítidos
            Body walker = null; float all = 0f, done = 0f; foreach (var w in b.Ways) all += Span(w); if (!oneAhead && !Lean) for (int i = 0; i < steps.Count; i++)
            {
                var w = b.Ways[i]; float len = Span(w); if (len < 0.1f) continue; float gap = Mathf.Max(s * 0.55f, Mathf.Max((Spot(new Vector2Int(fp, 0), fp) - Spot(Vector2Int.zero, fp)).magnitude * 0.55f, len / 6f)); for (float q = gap; q < len - gap * 0.5f; q += gap)
                {
                    var p = Along(w, q, out var dir); if (walker == null) { b.Actor.Root.SetPositionAndRotation(Vector3.zero, Quaternion.identity); b.Actor.Pose(steps[i].Spell != null ? "dash" : "walk", 0.25f); walker = Bake(b.Actor); walker.Go.SetActive(false); } var v = Copy(walker); v.At = p; v.Go.transform.SetPositionAndRotation(p, Quaternion.LookRotation(dir)); v.Edge = 0f; v.Alpha = 0.10f + 0.30f * (done + q) / Mathf.Max(0.1f, all); b.Trail.Add(v);
                }
                done += len;
            }
            if (walker != null) { if (b.Trail.Count > 0) b.Trail[0].Meshes = walker.Meshes; walker.Kill(false); }
            for (int i = 0; i < steps.Count; i++)
            {
                var st = steps[i]; if (st.Type == ActionType.Wait) continue; string icon = BattleHUD.IconFor(st.Type, st.Spell); var c = st.Spell != null ? ElementInfo.Color(st.Spell.PrimaryElement) : foe ? Foe : Friend; b.Tags.Add(new Tag { At = Spot(st.Pos, fp) + Vector3.up * s * 1.22f, Icon = icon, Tick = st.Tick0, Color = c, Text = oneAhead ? st.Name : $"{st.When} · {st.Name}" });
                if (st.Target != null && st.Target == _viewer && st.Target != u && foe) b.Tags.Add(new Tag { On = st.Target, Icon = icon, Tick = st.Tick0, Color = Foe, Text = oneAhead ? u.unitName : $"{st.Lands} · {u.unitName}" });   // em você: quem acerta e em qual ação
            }
            if (oneAhead) { b.Actor.Kill(); b.Actor = null; }
        }

        /// <summary>O gesto e o instante dele: <paramref name="k"/> = 1 no momento em que a ação acontece.</summary>
        private static void PoseFor(Band b, GhostStep st, float k, out string clip, out float at)
        {
            float hit; switch (st.Type)
            {
                case ActionType.Move: clip = "walk"; at = 0.25f; return;
                case ActionType.Attack: clip = "slash"; hit = b.Actor.Own != null ? b.Actor.Own.StrikeTime : 0.60f; break;
                case ActionType.Spell: clip = UnitModel3D.GestureOf(st.Spell, out hit); break;
                case ActionType.Concentrate: case ActionType.Breathe: clip = "cast"; hit = 0.6f; break;
                default: clip = "idle"; at = 0f; return;
            }
            at = hit * k;
        }
        private void Turn(Band b, int i, GhostStep st)
        {
            int fp = b.U.stats.Footprint; Vector3 d = Vector3.zero; if (st.HasAim) d = _grid.AnchorToWorldCenter(st.Aim, 1) - Spot(st.Pos, fp); else for (int k = i; k >= 0; k--) if (b.Ways[k].Count > 1) { var w = b.Ways[k]; d = w[w.Count - 1] - w[w.Count - 2]; break; }   // sem mira: virado para onde andou por último
             d.y = 0f; if (d.sqrMagnitude > 1e-3f) b.Actor.Root.rotation = Quaternion.LookRotation(d);
        }

        private static float Span(List<Vector3> w) { float l = 0f; for (int i = 1; i < w.Count; i++) l += (w[i] - w[i - 1]).magnitude; return l; }
        private static Vector3 Along(List<Vector3> w, float q, out Vector3 dir)
        {
            dir = Vector3.forward; for (int i = 1; i < w.Count; i++) { var d = w[i] - w[i - 1]; float l = d.magnitude; if (l < 1e-4f) continue; dir = new Vector3(d.x, 0f, d.z); dir = dir.sqrMagnitude > 1e-5f ? dir.normalized : Vector3.forward; if (q <= l || i == w.Count - 1) return w[i - 1] + d * Mathf.Clamp01(q / l); q -= l; } return w[w.Count - 1];
        }

        /// <summary>Cópia parada da pose de agora: malha pronta, sem esqueleto, barata de desenhar.</summary>
        private static Body Bake(UnitModel3D.GhostRig rig)
        {
            var body = new Body { Go = new GameObject("FantasmaParado"), Meshes = new List<Mesh>() }; body.Go.transform.SetPositionAndRotation(rig.Root.position, rig.Root.rotation);
            foreach (var r in rig.Parts)
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue; Mesh mesh; if (r is SkinnedMeshRenderer k) { if (k.sharedMesh == null) continue; mesh = new Mesh { name = "Fantasma" }; k.BakeMesh(mesh, true); body.Meshes.Add(mesh); } else { var mf = r.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) continue; mesh = mf.sharedMesh; }
                var part = new GameObject(r.name); part.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation); part.transform.localScale = r.transform.lossyScale; part.transform.SetParent(body.Go.transform, true); part.AddComponent<MeshFilter>().sharedMesh = mesh; var m = part.AddComponent<MeshRenderer>(); m.sharedMaterials = r.sharedMaterials; m.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; m.receiveShadows = false; m.sortingOrder = r.sortingOrder; body.Parts.Add(m);
            }
            return body;
        }
        private static Body Copy(Body b) { var c = new Body { Go = Instantiate(b.Go) }; c.Go.SetActive(true); c.Parts.AddRange(c.Go.GetComponentsInChildren<Renderer>(true)); return c; }
        private static void Drop(Object o) { if (o == null) return; if (Application.isPlaying) Destroy(o); else DestroyImmediate(o); }

        // ---------------------------------------------------------------- quadro a quadro

        private void LateUpdate() => Step(Time.unscaledDeltaTime, _cam);

        /// <summary>Um quadro. Separado do relógio da Unity para testes e para gravar vídeo.</summary>
        public void Step(float dt, Camera cam)
        {
            _clock += dt; _block ??= new MaterialPropertyBlock(); for (int i = _leaving.Count - 1; i >= 0; i--) { var x = _leaving[i]; if ((x.Show -= dt * 3.2f) <= 0f || x.Go == null) { x.Kill(true); _leaving.RemoveAt(i); } else Dye(x, 0f, 0f); }
            for (int i = _bands.Count - 1; i >= 0; i--) if (_bands[i].U == null || _bands[i].U.IsDead) Drop(_bands[i]); if (_bands.Count == 0) { if (_dirty) { Cells(); if (_viewer != null && _viewer.Model3D != null) _viewer.Model3D.SightLook(Vector3.zero); } return; } if (cam != null) Point(cam);
            foreach (var b in _bands)
            {
                float want = _focus == null ? Discreet : _focus == b.U ? Lit : Dimmed; b.Glow = Mathf.MoveTowards(b.Glow, want, dt * 2.6f); float s = b.Actor != null ? b.Actor.Size : b.U.Model3D != null ? b.U.Model3D.ModelScale : 3f, breath = 0.92f + 0.08f * Mathf.Sin(_clock * 2.2f + b.Seed);
                foreach (var x in b.Stops) { x.Show = Mathf.Min(1f, x.Show + dt * 2.4f); Dye(x, b.Glow * (b.OneAhead ? 1.25f : 1f) * breath, b.Doubt); } foreach (var x in b.Trail) { x.Show = Mathf.Min(1f, x.Show + dt * 1.8f); Dye(x, b.Glow * x.Alpha * 1.4f, b.Doubt * 0.6f); }
                Act(b, s); Threads(b, s);
            }
            if (_viewer != null && _viewer.Model3D != null) { var at = _focus != null ? _focus : _bands[Mathf.FloorToInt(_clock / 2.6f) % _bands.Count].U; _viewer.Model3D.SightLook(at.transform.position); } if (_dirty) { Cells(); Stack(); } if (_ui != null && cam != null) Tags(cam);
        }

        private void Dye(Body x, float alpha, float shake)
        {
            float foot = x.Go != null ? x.Go.transform.position.y : 0f; foreach (var r in x.Parts) { if (r == null) continue; r.GetPropertyBlock(_block); if (!x.Leaving) _block.SetFloat(AlphaId, Mathf.Clamp01(alpha)); _block.SetFloat(ShowId, Mathf.Clamp01(x.Show)); _block.SetFloat(EdgeId, x.Edge); _block.SetFloat(ShakeId, shake); _block.SetVector(FootId, new Vector4(foot, 3.4f, 0f, 0f)); r.SetPropertyBlock(_block); }
        }

        /// <summary>O fantasma que encena: todos no mesmo relógio, ação por ação, e no fim recomeçam.</summary>
        private void Act(Band b, float s)
        {
            if (b.Actor == null || b.Actor.Go == null || b.Steps.Count == 0) return; bool acts = !Lean || _focus == b.U; if (b.Actor.Go.activeSelf != acts) b.Actor.Go.SetActive(acts); if (!acts) return; int ticks = 4;   // no celular, só encena o apontado
             foreach (var x in _bands) foreach (var st0 in x.Steps) ticks = Mathf.Max(ticks, st0.Tick0 + st0.Ticks); ticks = Mathf.Min(ticks, 8);
            float loop = ticks * TickSeconds + Rest, t = Mathf.Repeat(_clock, loop), tick = t / TickSeconds; int fp = b.U.stats.Footprint, i = b.Steps.FindLastIndex(x => x.Tick0 <= tick); Vector3 at = Spot(b.U.anchor, fp); string clip = "idle"; float time = _clock % 2f; float show = Mathf.Clamp01(t / 0.35f) * Mathf.Clamp01((loop - t) / 0.45f);
            if (i >= 0)
            {
                var st = b.Steps[i]; float into = (tick - st.Tick0) / Mathf.Max(1, st.Ticks); at = Spot(st.Pos, fp); var w = b.Ways[i]; float len = Span(w);
                if (len > 0.1f && into < 1f)
                {
                    bool leap = st.Spell != null; float k = leap ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((into - 0.25f) / 0.35f)) : Mathf.Clamp01(into / 0.92f); at = Along(w, len * k, out var dir); b.Actor.Root.rotation = Quaternion.Slerp(b.Actor.Root.rotation, Quaternion.LookRotation(dir), 0.35f); bool far = len > 5.5f * s * 0.4f && b.Actor.Length("run") > 0f;
                    if (leap) { clip = UnitModel3D.GestureOf(st.Spell, out _); time = into * b.Actor.Length(clip); } else { clip = far ? "run" : "walk"; float l = Mathf.Max(0.2f, b.Actor.Length(clip)); time = Mathf.Repeat(len * k / (s * (far ? 0.85f : 0.52f)), 1f) * l; }
                }
                else if (into < 1f && st.Type != ActionType.Wait) { PoseFor(b, st, 1f, out clip, out float hit); float l = b.Actor.Length(clip); time = Mathf.Clamp(into * Mathf.Max(l, hit * 1.6f), 0f, l); Turn(b, i, st); }
            }
            b.Actor.Root.position = at; if (!b.Actor.Pose(clip, time)) b.Actor.Pose("idle", 0f); foreach (var r in b.Actor.Parts) { if (r == null) continue; r.GetPropertyBlock(_block); _block.SetFloat(AlphaId, Mathf.Clamp01(b.Glow * 1.45f)); _block.SetFloat(ShowId, show); _block.SetFloat(ShakeId, b.Doubt * 0.8f); _block.SetVector(FootId, new Vector4(at.y, 3.4f, 0f, 0f)); r.SetPropertyBlock(_block); }
        }

        /// <summary>Fita do caminho e fio até o alvo, pelo mesmo desenho das magias.</summary>
        private void Threads(Band b, float s)
        {
            int fp = b.U.stats.Footprint; bool foe = IsFoe(b.U); foreach (var w in b.Ways) if (w.Count > 1) { var lift = new List<Vector3>(w.Count); foreach (var p in w) lift.Add(p + Vector3.up * s * 0.03f); DashFx.Runner.PlanThread(lift, s * 0.050f, foe ? Foe : Friend, b.Glow * 1.5f, b.Seed, true); }
            foreach (var st in b.Steps)
            {
                if (st.Target == null || st.Target == b.U || st.Target.IsDead) continue; bool me = st.Target == _viewer; Vector3 from = Spot(st.Pos, fp) + Vector3.up * s * 0.62f, to = st.Target.transform.position + Vector3.up * s * 0.62f; var arc = new List<Vector3>(); for (int j = 0; j <= 16; j++) { float u = j / 16f; arc.Add(Vector3.Lerp(from, to, u) + Vector3.up * Mathf.Sin(u * 3.1416f) * s * 0.35f); }
                DashFx.Runner.PlanThread(arc, s * (me ? 0.042f : 0.030f), me ? Foe : Violet, Mathf.Max(b.Glow * 1.5f, me ? 0.85f : 0f), b.Seed + 3f, false);
            }
        }

        /// <summary>As casas que cada golpe e magia vai pegar, na cor do elemento.</summary>
        private void Cells()
        {
            _dirty = false; if (_grid == null) return; var o = GroundOverlay.For(_grid); if (o == null) return; o.Clear(OverlayLayer.Vision);
            foreach (var b in _bands) foreach (var st in b.Steps) { if (st.Cells == null || st.Cells.Count == 0 || (_focus != null && _focus != b.U)) continue; var c = st.Spell != null ? ElementInfo.Color(st.Spell.PrimaryElement) : IsFoe(b.U) ? Foe : Friend; var fill = c; fill.a = _focus == b.U ? 0.34f : 0.16f; c.a = _focus == b.U ? 0.95f : 0.50f; o.AddCells(OverlayLayer.Vision, st.Cells.FindAll(x => _grid.IsCellDrawn(x)), fill, c, b.Doubt > 0f); }
        }

        /// <summary>Quem está sob o ponteiro: o corpo de verdade ou um fantasma dele.</summary>
        private void Point(Camera cam)
        {
            if (!Application.isPlaying || !PointerInput.Available) return; var at = PointerInput.Position; if (UI.UIHelper.IsScreenPointOverHud(at)) return;   // tocou num botão: fica quem estava aceso
            var u = Unit.HoveredUnit; if (u != null && _bands.Exists(b => b.U == u)) { Focus(u); return; }
            float best = Screen.height * 0.055f; Unit who = null; foreach (var b in _bands) { float s = b.U.Model3D != null ? b.U.Model3D.ModelScale : 3f; foreach (var x in b.Stops) { if (x.Go == null) continue; var p = cam.WorldToScreenPoint(x.Go.transform.position + Vector3.up * s * 0.5f); float d = Vector2.Distance(p, at); if (d < best) { best = d; who = b.U; } } } Focus(who);
        }

        /// <summary>Onde fica o selo: preso no lugar da ação ou sobre a cabeça de quem leva o golpe.</summary>
        private static Vector3 Place(Tag t) => t.On != null ? t.On.transform.position + Vector3.up * (t.On.Model3D != null ? t.On.Model3D.ModelScale : 3f) * 1.45f : t.At;
        private float Shine(Band b) => _focus == null ? 0.80f : _focus == b.U ? 1f : 0f;
        /// <summary>Selos no mesmo lugar viram uma pilha, na ordem das ações.</summary>
        private void Stack()
        {
            var all = new List<(Tag t, Band b)>(); foreach (var b in _bands) if (Shine(b) > 0f) foreach (var t in b.Tags) all.Add((t, b)); all.Sort((x, y) => x.t.Tick != y.t.Tick ? y.t.Tick.CompareTo(x.t.Tick) : UnitRegistry.GetId(x.b.U).CompareTo(UnitRegistry.GetId(y.b.U)));
            for (int i = 0; i < all.Count; i++) { int row = 0; var at = Place(all[i].t); for (int j = 0; j < i; j++) if ((Place(all[j].t) - at).sqrMagnitude < 0.6f) row++; all[i].t.Step = row; }
        }

        private void Tags(Camera cam)
        {
            float side = _ui.layout.height * 0.021f * UI.HudScale.Factor; if (float.IsNaN(side) || side < 1f) return;   // tamanho em fração da tela
            if (Mathf.Abs(side - _tagSide) > 0.5f) { _tagSide = side; foreach (var b in _bands) foreach (var t in b.Tags) { t.El?.RemoveFromHierarchy(); t.El = null; } }   // a tela mudou de tamanho
            foreach (var b in _bands) foreach (var t in b.Tags)
            {
                if (t.El == null)
                {
                    t.El = new VisualElement { pickingMode = PickingMode.Ignore }; var st = t.El.style; st.position = Position.Absolute; st.flexDirection = FlexDirection.Row; st.alignItems = Align.Center; st.backgroundColor = new Color(0.10f, 0.05f, 0.20f, 0.84f); st.borderLeftColor = t.Color; st.borderLeftWidth = side * 0.16f; st.paddingLeft = side * 0.25f; st.paddingRight = side * 0.4f;
                    var pic = BattleHUD.IconImage(t.Icon, side * 1.15f); pic.style.marginRight = side * 0.25f; t.El.Add(pic); var text = new Label(t.Text) { pickingMode = PickingMode.Ignore }; text.style.fontSize = side; text.style.color = Color.white; text.style.unityFontStyleAndWeight = FontStyle.Bold; text.style.whiteSpace = WhiteSpace.NoWrap; text.style.marginLeft = text.style.marginRight = text.style.paddingLeft = text.style.paddingRight = 0; t.El.Add(text); _ui.Add(t.El);
                }
                t.El.style.translate = new Translate(Length.Percent(-50), Length.Percent(-100 - 108 * t.Step)); var p = RuntimePanelUtils.CameraTransformWorldToPanel(_ui.panel, Place(t), cam); t.El.style.left = p.x; t.El.style.top = p.y; t.El.style.opacity = Shine(b);
            }
        }
        /// <summary>Os selos no mundo (texto, ícone, lugar, andar): para gravar vídeo sem a tela.</summary>
        public IEnumerable<(string text, string icon, Vector3 at, int row, Color color, float alpha)> Labels() { foreach (var b in _bands) foreach (var t in b.Tags) yield return (t.Text, t.Icon, Place(t), t.Step, t.Color, Shine(b)); }

        private void OnDestroy() { foreach (var b in _bands) { b.Actor?.Kill(); foreach (var x in b.Stops) x.Kill(true); foreach (var x in b.Trail) x.Kill(true); foreach (var t in b.Tags) t.El?.RemoveFromHierarchy(); } foreach (var x in _leaving) x.Kill(true); foreach (var m in _paint.Values) Drop(m); _ui?.RemoveFromHierarchy(); if (_i == this) _i = null; }
    }
}
