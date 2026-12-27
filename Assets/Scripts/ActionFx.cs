using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Efeitos 3D das ações (GDD-019): projéteis, impactos, a alma que desce. Só visual — nada
    /// aqui altera o estado do jogo, então não entra na simulação determinística do lockstep.
    /// Os modelos vêm de Resources/Models/Base (scripts/gen_models.py).
    /// </summary>
    public class ActionFx : MonoBehaviour
    {
        private static ActionFx _runner;
        /// <summary>Quantos efeitos foram disparados desde o último reset (testes).</summary>
        public static int Spawned { get; private set; }
        /// <summary>Nome do último modelo de efeito disparado (testes).</summary>
        public static string LastModel { get; private set; }
        public static void ResetCounters() { Spawned = 0; LastModel = null; }

        private static ActionFx Runner
        {
            get
            {
                if (_runner == null)
                {
                    var go = new GameObject("ActionFx");
                    _runner = go.AddComponent<ActionFx>();
                }
                return _runner;
            }
        }

        private static readonly Dictionary<string, Color> _tintColors = new Dictionary<string, Color>();

        /// <summary>Pinta o material "element" (e clareia o miolo) com a cor do elemento.</summary>
        public static void Tint(Transform root, Color c)
        {
            _tintColors.Clear();
            _tintColors["element"] = c;
            _tintColors["element_core"] = Color.Lerp(c, Color.white, 0.75f);
            World3D.Paint(root, _tintColors, Color.white);
        }

        /// <summary>Modelo de projétil/impacto de cada elemento.</summary>
        public static string ModelFor(SpellElement e)
        {
            switch (e)
            {
                case SpellElement.Fire:  return "Flame";
                case SpellElement.Water: return "WaterDrop";
                case SpellElement.Earth: return "RockShard";
                case SpellElement.Air:   return "Gust";
                default:                 return "SpellOrb";
            }
        }

        /// <summary>
        /// Lança um modelo de <paramref name="from"/> a <paramref name="to"/> em <paramref name="duration"/> s,
        /// com arco opcional; some ao chegar. <paramref name="tint"/> pinta o material "element".
        /// </summary>
        public static Transform Projectile(string model, Vector3 from, Vector3 to, float duration, Color? tint,
                                      float arc = 0f, float scale = 1f, System.Action onArrive = null)
        {
            if (!Application.isPlaying || !World3D.Has(model)) { onArrive?.Invoke(); return null; }
            var go = World3D.Spawn(model, Runner.transform);
            if (go == null) { onArrive?.Invoke(); return null; }
            Spawned++; LastModel = model;
            if (tint.HasValue) Tint(go.transform, tint.Value);
            VisualAudit.FxStart(model, go.transform, from, to, Mathf.Max(0.03f, duration));
            Runner.StartCoroutine(Runner.Fly(go, model, from, to, Mathf.Max(0.03f, duration), arc, scale, onArrive));
            return go.transform;
        }

        /// <summary>
        /// Voo teleguiado (2026-12-25, Marcus): sai reto para o lugar ERRADO (<paramref name="wrong"/>), faz a curva passando por
        /// <paramref name="via"/> e chega em <paramref name="to"/> (lido a cada quadro: segue quem ainda anda). Deixa um rastro de luz.
        /// Devolve quem voa, para a câmera seguir.
        /// </summary>
        public static Transform Homing(string model, Vector3 from, Vector3 wrong, Vector3 via, System.Func<Vector3> to, float duration, Color glow, float scale, Color? tint = null, System.Action<Vector3> onArrive = null)
        {
            if (!Application.isPlaying || !World3D.Has(model)) return null;
            var go = World3D.Spawn(model, Runner.transform);
            if (go == null) return null;
            Spawned++; LastModel = model;
            if (tint.HasValue) Tint(go.transform, tint.Value);
            go.transform.position = from;
            Runner.StartCoroutine(Runner.FlyHoming(go, from, wrong, via, to, Mathf.Max(0.05f, duration), glow, scale, onArrive));
            return go.transform;
        }

        /// <summary>Ponto do voo teleguiado em <paramref name="k"/> (0..1): quase metade do tempo indo para o lugar errado, depois a curva.</summary>
        public static Vector3 HomingPoint(Vector3 from, Vector3 wrong, Vector3 via, Vector3 to, float k)
        {
            const float a = 0.45f, b = 0.72f;
            if (k <= a) return Spline(from + (from - wrong), from, wrong, via, k / a);
            if (k <= b) return Spline(from, wrong, via, to, (k - a) / (b - a));
            return Spline(wrong, via, to, to + (to - via), Mathf.Clamp01((k - b) / (1f - b)));
        }

        private static Vector3 Spline(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t) =>
            0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * (t * t) + (3f * p1 - p0 - 3f * p2 + p3) * (t * t * t));

        private IEnumerator FlyHoming(GameObject go, Vector3 from, Vector3 wrong, Vector3 via, System.Func<Vector3> to, float dur, Color glow, float scale, System.Action<Vector3> onArrive)
        {
            var t = go.transform; t.localScale = Vector3.one * scale;
            var prev = from; float puff = 0f;
            for (float e = 0f; e < dur; e += Time.deltaTime)
            {
                var p = HomingPoint(from, wrong, via, to(), e / dur); var d = p - prev;
                t.position = p;
                if (d.sqrMagnitude > 1e-8f) t.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
                prev = p; puff += Time.deltaTime;
                if (puff >= dur * 0.04f) { puff = 0f; Burst("SpellOrb", p, dur * 0.35f, glow, scale * 0.35f, 0f); }
                yield return null;
            }
            if (onArrive != null) onArrive(to()); else Burst("SpellOrb", to(), 0.25f, glow, scale * 1.4f, 0f);
            Destroy(go);
        }

        /// <summary>Impacto no lugar: o modelo cresce, gira e encolhe.</summary>
        public static void Burst(string model, Vector3 at, float duration, Color? tint, float scale = 1f, float rise = 0.2f)
        {
            if (!Application.isPlaying || !World3D.Has(model)) return;
            var go = World3D.Spawn(model, Runner.transform);
            if (go == null) return;
            Spawned++; LastModel = model;
            if (tint.HasValue) Tint(go.transform, tint.Value);
            VisualAudit.FxStart(model, go.transform, at, at + Vector3.up * rise, Mathf.Max(0.05f, duration));
            Runner.StartCoroutine(Runner.Pop(go, model, at, Mathf.Max(0.05f, duration), scale, rise));
        }

        /// <summary>A alma sai da cabeça, paira um instante e desce para dentro do planeta (GDD-013).</summary>
        public static void SoulDescent(Vector3 head, float scale = 1f)
        {
            AudioManager.I?.PlayNamed("sfx_soul", null, 0.8f);
            if (!Application.isPlaying || !World3D.Has("Soul")) return;
            var go = World3D.Spawn("Soul", Runner.transform);
            if (go == null) return;
            Spawned++; LastModel = "Soul";
            Runner.StartCoroutine(Runner.Soul(go, head, scale));
        }

        private IEnumerator Fly(GameObject go, string model, Vector3 from, Vector3 to, float dur, float arc, float scale, System.Action onArrive)
        {
            var t = go.transform;
            t.localScale = Vector3.one * scale;
            Vector3 prev = from;
            for (float e = 0f; e < dur; e += Time.deltaTime)
            {
                float k = e / dur;
                var p = Vector3.Lerp(from, to, k);
                p.y += Mathf.Sin(k * Mathf.PI) * arc;
                t.position = p;
                var d = p - prev;
                if (d.sqrMagnitude > 1e-8f) t.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
                prev = p;
                yield return null;
            }
            t.position = to;   // a última posição é o destino, não o quadro anterior
            VisualAudit.FxEnd(model, t, to);
            Destroy(go);
            onArrive?.Invoke();
        }

        private IEnumerator Pop(GameObject go, string model, Vector3 at, float dur, float scale, float rise)
        {
            var t = go.transform;
            float spin = Random.Range(0f, 360f);
            for (float e = 0f; e < dur; e += Time.deltaTime)
            {
                float k = e / dur;
                float s = Mathf.Sin(k * Mathf.PI);                       // cresce e encolhe
                t.position = at + Vector3.up * rise * k;
                t.rotation = Quaternion.Euler(0f, spin + k * 200f, 0f);
                t.localScale = Vector3.one * scale * Mathf.Lerp(0.2f, 1.25f, s);
                yield return null;
            }
            VisualAudit.FxEnd(model, t, at + Vector3.up * rise);
            Destroy(go);
        }

        private IEnumerator Soul(GameObject go, Vector3 head, float scale)
        {
            var t = go.transform;
            // 1) sai da cabeça e paira
            for (float e = 0f; e < 0.45f; e += Time.deltaTime)
            {
                float k = e / 0.45f;
                t.position = head + Vector3.up * 0.35f * scale * k;
                t.localScale = Vector3.one * scale * Mathf.Lerp(0.2f, 1f, k);
                t.rotation = Quaternion.Euler(0f, 135f + Mathf.Sin(e * 9f) * 12f, 0f);
                yield return null;
            }
            // 2) desce para dentro do planeta, acelerando
            Vector3 top = t.position;
            for (float e = 0f; e < 0.9f; e += Time.deltaTime)
            {
                float k = e / 0.9f;
                t.position = top + Vector3.down * (k * k) * 3.2f * scale;
                t.localScale = Vector3.one * scale * Mathf.Lerp(1f, 0.55f, k);
                yield return null;
            }
            Destroy(go);
        }

        // ---------------------------------------------------------------- marcas no chão

        /// <summary>Marcas de chão criadas desde o último reset (testes).</summary>
        public static int GroundMarks { get; private set; }
        public static void ResetGroundMarks() => GroundMarks = 0;
        public static IEnumerable<Vector2Int> FootprintCells(Vector2Int anchor, int fp)
        {
            foreach (var c in GridManager.FootprintCellsOf(anchor, fp)) yield return c;   // círculo
        }

        /// <summary>
        /// Altura em que a marca de uma célula aparece: a do corpo que está ali em cima de um objeto, senão o chão (0). null = célula fechada sem
        /// ninguém em cima, onde não há o que marcar. <paramref name="lift"/> maior que 0 (quem chama já sabe a altura) vale para todas.
        /// </summary>
        public static float? MarkLift(GridManager grid, Vector2Int c, float lift = 0f)
        {
            if (lift > 0f) return lift;
            if (grid.PropAt(c.x, c.y) != null)
                foreach (var u in UnitRegistry.Tracked)
                    if (u != null && !u.IsDead && GridManager.InFootprint(u.anchor, u.stats.Footprint, c) && grid.BodyLift(u.anchor, u.stats.Footprint) is float up && up > 0f) return up;
            return grid.IsAnchorInBounds(c, 1) ? 0f : (float?)null;
        }

        /// <summary>
        /// Acende células da grade na cor dada, pulsa e apaga em <paramref name="duration"/> s.
        /// É o "onde aconteceu" de um ataque ou magia enquanto a ação é executada.
        /// </summary>
        /// <param name="lift">Altura acima do chão de todas elas. 0 = cada célula na altura do corpo que está nela (<see cref="MarkLift"/>).</param>
        public static void GroundFlash(GridManager grid, IEnumerable<Vector2Int> cells, Color color, float duration = 0.8f, float peakAlpha = 0.70f, float lift = 0f)
        {
            if (grid == null || cells == null || !Application.isPlaying) return;
            var quads = new List<SpriteRenderer>();
            foreach (var c in cells)
            {
                if (!(MarkLift(grid, c, lift) is float up)) continue;
                var g = new GameObject("GroundMark");
                g.transform.SetParent(Runner.transform, false);
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = World3D.CellDiamondSprite(); sr.sortingOrder = 4950;
                sr.color = new Color(color.r, color.g, color.b, 0f);
                g.transform.localScale = new Vector3(1f, World3D.GroundStretch, 1f);
                g.transform.rotation = World3D.GroundRotation;
                GridAnchored.AttachGround(g, c, up);
                g.SetActive(true);
                quads.Add(sr);
                GroundMarks++;
            }
            if (quads.Count > 0) Runner.StartCoroutine(Runner.FlashQuads(quads, color, Mathf.Max(0.15f, duration), peakAlpha));
        }

        /// <summary>Marcas fixas (sem fade) até <see cref="ClearMarks"/>: mira do Hit Again e o chão de cada corpo. <paramref name="lift"/>: como em <see cref="GroundFlash"/>.</summary>
        public static List<GameObject> HoldMarks(GridManager grid, IEnumerable<Vector2Int> cells, Color color, float lift = 0f)
        {
            var list = new List<GameObject>();
            if (grid == null || cells == null || !Application.isPlaying) return list;
            foreach (var c in cells)
            {
                if (!(MarkLift(grid, c, lift) is float up)) continue;
                var g = new GameObject("AimMark");
                g.transform.SetParent(Runner.transform, false);
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = World3D.CellDiamondSprite(); sr.sortingOrder = 4960; sr.color = color;
                g.transform.localScale = new Vector3(1f, World3D.GroundStretch, 1f);
                g.transform.rotation = World3D.GroundRotation;
                GridAnchored.AttachGround(g, c, up);
                list.Add(g);
            }
            return list;
        }
        public static void ClearMarks(List<GameObject> marks)
        {
            if (marks == null) return;
            foreach (var g in marks) if (g != null) Destroy(g);
            marks.Clear();
        }

        private IEnumerator FlashQuads(List<SpriteRenderer> quads, Color color, float dur, float peak)
        {
            for (float e = 0f; e < dur; e += Time.unscaledDeltaTime)
            {
                float k = e / dur;
                // sobe rápido, dois pulsos, some
                float a = (k < 0.12f ? k / 0.12f : 1f - (k - 0.12f) / 0.88f) * (0.75f + 0.25f * Mathf.Cos(k * Mathf.PI * 4f));
                var col = new Color(color.r, color.g, color.b, Mathf.Clamp01(a) * peak);
                foreach (var q in quads) if (q != null) q.color = col;
                yield return null;
            }
            foreach (var q in quads) if (q != null) Destroy(q.gameObject);
        }

        /// <summary>
        /// Marca onde um ataque acontece: as células do alvo (vermelho) e, à distância, a trilha
        /// do golpe do atacante até ele (claro). Ataque em tile marca a área golpeada.
        /// </summary>
        public static void MarkAttack(GridManager grid, Unit attacker, PlannedAttack atk)
        {
            if (grid == null || attacker == null) return;
            int afp = attacker.stats.Footprint;
            // GDD-020: marca exatamente os tiles que a FORMA da arma pega.
            Vector2Int aim;
            if (atk.Mode == AttackMode.Unit && atk.TargetUnit != null && !atk.TargetUnit.IsDead)
                aim = AttackShape.Center(atk.TargetUnit.anchor, atk.TargetUnit.stats.Footprint);
            else if (atk.Mode == AttackMode.Tile) aim = atk.TargetTile;
            else return;

            var cells = AttackResolver.CellsFor(attacker, aim);
            Unit tgt = atk.Mode == AttackMode.Unit ? atk.TargetUnit : null;
            // Marcas mais longas para dar tempo de ler (pedido 2026-11-13): 1,9 s ataques.
            float dur = Tuning.Get().attackMarkSeconds;
            GroundFlash(grid, cells, new Color(1f, 0.26f, 0.20f), dur, 0.72f);

            // Trilha: só quando há chão entre os dois (ataque à distância ou de alcance longo).
            var from = attacker.anchor + new Vector2Int(afp / 2, afp / 2);
            var trail = new List<Vector2Int>();
            foreach (var c in SpellField.LineCells(from, aim, includeEnds: false))
            {
                if (GridManager.FootprintsOverlap(attacker.anchor, afp, c, 1) || cells.Contains(c)) continue;
                if (tgt != null && GridManager.FootprintsOverlap(tgt.anchor, tgt.stats.Footprint, c, 1)) continue;   // dentro do alvo não é trilha
                trail.Add(c);
            }
            if (trail.Count > 0) GroundFlash(grid, trail, new Color(1f, 0.90f, 0.75f), dur * 0.75f, 0.45f);
        }

        /// <summary>Marca onde uma magia cai: a área (ou o alvo) na cor do elemento, e a trilha até lá.</summary>
        /// <param name="all">As unidades da batalha: o Passo do vento marca onde o corpo vai mesmo cair (null = todas as da cena).</param>
        public static void MarkSpell(GridManager grid, Unit caster, PlannedSpell ps, List<Unit> all = null)
        {
            var s = ps.Def;
            if (grid == null || caster == null || s == null) return;
            if (s.range < 0 && s.effect != SpellEffect.Leap) return;          // sem alvo no chão
            if (s.IsPhysical && s.effect != SpellEffect.Leap) return;
            int fp = caster.stats.Footprint;
            Color col = ElementInfo.Color(s.PrimaryElement);
            if (s.effect == SpellEffect.Barrier) return;                       // a própria Muralha já marca o chão
            // Mesmo centro e células da resolução (2026-11-14): alvo travado = onde ele está agora.
            bool moves = s.effect == SpellEffect.Leap || s.effect == SpellEffect.Teleport;
            var to = ps.TargetTile; if (s.effect == SpellEffect.Teleport) { if (!(SkyLanding(caster, ps, grid, all) is Vector2Int land)) return; to = land; }   // sem lugar não há salto
            var center = moves ? to + new Vector2Int(fp / 2, fp / 2) : SpellResolver.AimCenter(caster, ps);
            var cells = new List<Vector2Int>();
            if (moves) cells.AddRange(FootprintCells(to, fp));
            else if (s.area <= 0)
            {
                var aim = SpellResolver.VisualAim(caster, ps);
                if (SpellResolver.ObjectAim(caster, ps, out _, out var held) && !held.HasValue) cells.AddRange(SpellResolver.PreviewCells(caster, ps));
                else cells.AddRange(FootprintCells(aim.anchor, aim.footprint));
            }
            else cells.AddRange(SpellResolver.PreviewCells(caster, ps));
            // 2,4 s para magias (pedido 2026-11-13).
            float dur = Tuning.Get().spellMarkSeconds;
            GroundFlash(grid, cells, col, dur, 0.75f, s.effect == SpellEffect.Teleport ? grid.BodyLift(to, fp) : 0f);

            var from = caster.anchor + new Vector2Int(fp / 2, fp / 2);
            var trail = new List<Vector2Int>();
            foreach (var c in SpellField.LineCells(from, center, includeEnds: false))
            {
                if (GridManager.FootprintsOverlap(caster.anchor, fp, c, 1) || cells.Contains(c)) continue;
                trail.Add(c);
            }
            if (trail.Count > 0) GroundFlash(grid, trail, Color.Lerp(col, Color.white, 0.5f), dur * 0.7f, 0.40f);
        }

        // ---------------------------------------------------------------- magias

        /// <summary>
        /// Visual de uma magia resolvendo (chamado pelo RoundManager junto do SpellResolver):
        /// pose de soltar, projétil na cor do elemento e impacto no alvo, ou efeito no próprio corpo.
        /// </summary>
        /// <summary>Som de uma magia: pelo efeito (Salto, Muralha, Física) ou pelo elemento principal.</summary>
        public static string SfxFor(SpellDef s)
        {
            if (s == null) return null;
            if (s.effect == SpellEffect.Leap) return "sfx_leap";
            if (s.IsPhysical) return "sfx_flex";
            if (s.effect == SpellEffect.Barrier) return "sfx_wall";
            switch (s.PrimaryElement)
            {
                case SpellElement.Fire:  return "sfx_spell_fire";
                case SpellElement.Water: return "sfx_spell_water";
                case SpellElement.Earth: return "sfx_spell_earth";
                case SpellElement.Air:   return "sfx_spell_air";
                default:                 return "sfx_spell_magic";
            }
        }

        /// <summary>A magia teleguiada que está fazendo a curva agora (a câmera a segue), e quanto falta para ela chegar.</summary>
        public static Transform CurvingSpell { get; private set; }
        public const float CurveSpellSeconds = 0.30f;

        /// <summary>A magia de fogo que está saindo agora; a batalha espera ela chegar para aplicar o dano.</summary>
        public static DashFx.Cast LastFire { get; private set; }

        /// <summary>Medidas de uma magia de fogo no mundo: onde cai, altura do alvo, meia largura da área e tamanho (área e Potência).</summary>
        public static void FireSize(Unit caster, PlannedSpell ps, GridManager grid, out Vector3 feet, out float mass, out float reach, out float grow, out bool onBody)
        {
            var s = ps.Def; var aim = SpellResolver.VisualAim(caster, ps); var foe = ps.TargetUnit; onBody = s.area <= 0 && foe != null && !foe.IsDead && aim.anchor == foe.anchor && aim.footprint == foe.stats.Footprint;
            float cell = Vector3.Distance(grid.AnchorToWorldCenter(Vector2Int.zero, 1), grid.AnchorToWorldCenter(Vector2Int.right, 1)); int r = SpellResolver.AreaRadius(s);
            bool stopped = aim.footprint == 1 && SpellResolver.StopCell(caster, ps, grid).HasValue && !SpellResolver.Homes(caster, ps);
            feet = s.area > 0 && !stopped ? HitPoint(caster, grid, SpellResolver.AimCenter(caster, ps)) : aim.footprint == 1 ? HitPoint(caster, grid, aim.anchor) : grid.AnchorToWorldCenter(aim.anchor, aim.footprint);
            if (foe != null && !foe.IsDead && aim.anchor == foe.anchor && aim.footprint == foe.stats.Footprint) feet.y = Mathf.Max(feet.y, grid.AnchorToWorldCenter(foe.anchor, foe.stats.Footprint).y);   // alvo em cima de um objeto: o efeito é no alto, não dentro dele
            float own = caster.Model3D != null ? caster.Model3D.ModelScale : 1f; mass = onBody && foe.Model3D != null ? foe.Model3D.ModelScale : own;
            reach = s.area > 0 ? (stopped ? 0.5f : r + 0.5f) * cell : 0f; grow = DashFx.FireGrow(r, s.BoostLevel(SpellBoost.Power), s.BoostLevel(SpellBoost.Range));
        }

        /// <summary>O tiro se perdeu na tempestade: a areia o engole no primeiro ponto em que ele a cruza. Só desenho, depois de a regra decidir.</summary>
        public static void SandMiss(Unit from, Unit to, SpellField field)
        {
            if (!Application.isPlaying || from == null || to == null || field == null || from.Grid == null) return;
            foreach (var c in SpellField.LineCells(from.anchor, to.anchor, includeEnds: true))
                foreach (var z in field.Zones) if (z.Kind == SpellEffect.ZoneSandstorm && z.Contains(c)) { float s = from.Model3D != null ? from.Model3D.ModelScale : 1f; DashFx.Runner.Swallow(from.Grid.AnchorToWorldCenter(c, 1) + Vector3.up * s * 0.45f, s); return; }
        }

        /// <summary>Onde o efeito bate: na parede de terreno é no pé dela, do lado de quem conjura (2026-12-26); o centro da célula fica no topo. Só desenho.</summary>
        private static Vector3 HitPoint(Unit caster, GridManager grid, Vector2Int cell)
        {
            var at = grid.AnchorToWorldCenter(cell, 1); var from = AttackShape.Center(caster.anchor, caster.stats.Footprint); int own = grid.GetHeight(from.x, from.y);
            if (!grid.IsRidgeCell(cell.x, cell.y) || grid.GetHeight(cell.x, cell.y) < own + ShotLine.WallShotRise) return at;
            var front = from; foreach (var c in SpellField.LineCells(from, cell, includeEnds: false)) if (!grid.IsRidgeCell(c.x, c.y)) front = c;
            var foot = grid.AnchorToWorldCenter(front, 1); at.y = foot.y; return Vector3.Lerp(foot, at, 0.35f);
        }

        /// <summary>Onde o Passo do vento vai cair, pela conta da regra: o desenho sai antes dela, no mesmo instante, então dá o mesmo lugar.</summary>
        private static Vector2Int? SkyLanding(Unit caster, PlannedSpell ps, GridManager grid, List<Unit> all) =>
            SpellResolver.WindLanding(caster, ps, all ?? new List<Unit>(UnitRegistry.Tracked), grid);

        private static void PlayFire(Unit caster, PlannedSpell ps, GridManager grid, FireKind kind, List<Unit> all)
        {
            FireSize(caster, ps, grid, out var feet, out float mass, out float reach, out float grow, out bool onBody); var foe = ps.TargetUnit; var model = caster.Model3D;
            if (kind == FireKind.Step)
            {   // o corpo cai no lugar de verdade, na altura do que houver embaixo; sem lugar, nada de salto (a regra só avisa)
                if (!(SkyLanding(caster, ps, grid, all) is Vector2Int land)) return;
                var step = grid.AnchorToWorldCenter(Vector2Int.right, 1) - grid.AnchorToWorldCenter(Vector2Int.zero, 1); step.y = 0f;
                feet = grid.AnchorToWorldCenter(land, caster.stats.Footprint); onBody = false; grow = 1f; reach = WindRule.WaveOf(ps.Def) * step.magnitude;   // reach: quanto a Onda alarga a queda
            }
            List<(System.Func<Vector3>, float)> folk = null;
            if (kind == FireKind.Cure)
            {   // Bálsamo: uma fita dupla para cada aliado que a regra vai curar
                folk = new List<(System.Func<Vector3>, float)>(); SpellResolver.HealArea(caster, ps, out _, out int side); reach = side * 0.5f * Vector3.Distance(grid.AnchorToWorldCenter(Vector2Int.zero, 1), grid.AnchorToWorldCenter(Vector2Int.right, 1));
                bool held = ps.TargetUnit != caster && SpellResolver.StopCell(caster, ps, grid).HasValue;   // parada no caminho: a regra não cura ninguém
                if (!held) foreach (var u in UnitRegistry.Tracked) if (SpellResolver.Heals(caster, u, ps)) { var who = u; folk.Add((() => who != null ? who.transform.position : feet, who.Model3D != null ? who.Model3D.ModelScale : mass)); }
            }
            if (kind == FireKind.Shard && foe != null)
            {   // Estilhaços: as lascas saltam exatamente para quem a regra vai ferir
                foreach (var u in SpellResolver.ShardNeighbours(caster, ps.Def, foe, UnitRegistry.Tracked)) { var who = u; folk = folk ?? new List<(System.Func<Vector3>, float)>(); folk.Add((() => who != null ? who.transform.position : feet, who.Model3D != null ? who.Model3D.ModelScale : mass)); }
            }
            int extra = kind == FireKind.Wall ? ps.WallAct : kind == FireKind.Jet ? ps.Def.BoostLevel(SpellBoost.Element) : kind == FireKind.Tide && SpellResolver.WouldDrain(caster, ps, UnitRegistry.Tracked) ? 1 : kind == FireKind.Shard && folk != null ? 1 : 0;
            if (kind == FireKind.Gust)
            {   // Rajada: com Furacão a broca segue até o fim do trecho em que a regra leva gente (PushRule.Line)
                extra = (ps.Def.BoostLevel(SpellBoosts.Hurricane) > 0 ? DashFx.GustThrough : 0) | (ps.Def.BoostLevel(SpellBoosts.Pull) > 0 ? DashFx.GustPull : 0);
                if ((extra & DashFx.GustThrough) != 0)
                {
                    int own = caster.stats.Footprint, body = onBody ? foe.stats.Footprint : own; var at = onBody ? foe.anchor : ps.TargetTile;
                    var run = grid.AnchorToWorldCenter(SpellResolver.DashCell(at, at + PushRule.Aim(caster.anchor, own, at, body), SpellResolver.PushTilesFor(ps.Def, caster.stats.INT) + body), body) - grid.AnchorToWorldCenter(at, body);
                    run.y = 0f; reach = run.magnitude;
                }
            }
            if (kind == FireKind.Wall)
            {   // Muralha: um círculo por bloco que vai subir; usada de novo, a parede acende até a hora
                feet = WallFx.Middle(caster, ps, feet); onBody = false; folk = WallFx.Marks(caster, ps); reach = SpellResolver.WallSize * Vector3.Distance(grid.AnchorToWorldCenter(Vector2Int.zero, 1), grid.AnchorToWorldCenter(Vector2Int.right, 1)); grow = 1f;
                if (WallPlan.Reuses(ps.WallAct)) WallFx.Charge(ps.WallId);
            }
            LastFire = model.PlayFire(kind, () => onBody && foe != null ? foe.transform.position : feet, mass, reach, grow, extra, folk); Spawned++; LastModel = kind.ToString();
            if (LastFire == null || !SpellResolver.Homes(caster, ps)) return;
            // Teleguiado: o vento vai junto e, com cobertura no caminho, a magia faz a curva (mesma conta da flecha)
            var up = Vector3.up * 0.45f * mass; Vector3 from = model.SpellWorld, turn = from, via = from; int fp = caster.stats.Footprint;
            bool bent = !ArmyScenario.Running && ShotLine.Blocked(grid, caster.anchor, fp, foe.anchor, foe.stats.Footprint) is Vector2Int wall && Bend(grid, from, grid.AnchorToWorldCenter(wall, 1) + up, feet + up, wall, out turn, out via);
            DashFx.Runner.Home(LastFire, bent, turn, via);
        }
        private static bool Bend(GridManager grid, Vector3 from, Vector3 wrong, Vector3 to, Vector2Int wall, out Vector3 turn, out Vector3 via) { (turn, via) = RoundManager.HomingWay(grid, from, wrong, to, wall); return true; }

        /// <summary>A curva começou: a câmera pode seguir a magia.</summary>
        public static bool FollowFire() { if (LastFire == null || LastFire.Landed || LastFire.Head == null) return false; CurvingSpell = LastFire.Head; return true; }

        /// <param name="all">As unidades da batalha (ver <see cref="MarkSpell"/>).</param>
        public static void PlaySpell(Unit caster, PlannedSpell ps, GridManager grid, List<Unit> all = null)
        {
            CurvingSpell = null; LastFire = null;
            var s = ps.Def;
            if (s == null || caster == null || !Application.isPlaying) return;
            var model = caster.Model3D;
            if (!(model != null && ((s.effect == SpellEffect.Leap && model.HasDash) || UnitModel3D.TryPrep(s.effect, out _) || UnitModel3D.TryFire(s, out _)))) AudioManager.I?.PlayNamed(SfxFor(s));   // o dash novo toca o seu no arranque e no contato
            Color col = ElementInfo.Color(s.PrimaryElement);
            float sc = model != null ? model.ModelScale : 1f;
            Vector3 muzzle = model != null ? model.SpellWorld : caster.transform.position + Vector3.up * 0.6f;

            if (s.IsPhysical)
            {
                // Preparos (2026-12-26): gesto e efeito próprios, com o som na hora do estouro ou da batida.
                if (model != null && UnitModel3D.TryPrep(s.effect, out var prep)) { model.PlayPrep(prep); return; }
                if (s.effect != SpellEffect.Leap && model != null) model.PlayFlex();
                if (s.effect != SpellEffect.Leap)
                    Burst("SpellOrb", caster.transform.position + Vector3.up * 0.5f * sc, 0.45f, col, sc * 1.6f, 0.5f * sc);
                return;
            }

            if (model != null && grid != null && UnitModel3D.TryFire(s, out var fire)) { PlayFire(caster, ps, grid, fire, all); return; }
            if (model != null) model.PlayCastRelease(col);
            if (s.range < 0 || grid == null)        // sem alvo (Visão arcana): pulso no conjurador
            {
                Burst("SpellOrb", muzzle, 0.5f, col, sc * 1.4f, 0.4f * sc);
                return;
            }

            int fp = caster.stats.Footprint;
            // Alvo travado: o projétil segue a unidade enquanto ela está ao alcance; fora dele, cai onde a regra diz.
            var aim = s.effect != SpellEffect.Leap && s.effect != SpellEffect.Teleport ? SpellResolver.VisualAim(caster, ps) : (ps.TargetTile, fp);
            Vector3 target = aim.Item2 == 1 ? HitPoint(caster, grid, aim.Item1) : grid.AnchorToWorldCenter(aim.Item1, aim.Item2);
            string proj = ModelFor(s.PrimaryElement);
            string second = s.IsPair ? ModelFor(s.elements[1]) : null;
            Color? tint = proj == "SpellOrb" ? col : (Color?)null;

            switch (s.effect)
            {
                case SpellEffect.Teleport:
                    Burst("Gust", muzzle, 0.4f, null, sc * 1.4f);
                    Burst("SpellOrb", target + Vector3.up * 0.4f * sc, 0.5f, col, sc * 1.5f, 0.5f * sc);
                    return;
                case SpellEffect.Heal:
                    Projectile("WaterDrop", muzzle, target + Vector3.up * 0.4f * sc, 0.22f, null, 0.5f, sc,
                               () => Burst("HealLeaf", target, 0.8f, null, sc * 2.2f, 0.5f * sc));
                    return;
                case SpellEffect.Barrier:
                case SpellEffect.ZoneLava:
                case SpellEffect.ZoneMud:
                case SpellEffect.ZoneSteam:
                case SpellEffect.ZoneSandstorm:
                    Projectile(proj, muzzle, target + Vector3.up * 0.1f, 0.25f, tint, 0.7f, sc,
                               () => { if (second != null) Burst(second, target, 0.6f, second == "SpellOrb" ? col : (Color?)null, sc * 2.4f, 0.3f * sc); });
                    return;
            }

            // Dano / empurrão / cancelar / drenar: projétil reto e impacto. Par mostra o segundo elemento no impacto.
            float area = 1f + s.area * 0.9f;
            void Impact(Vector3 at)
            {
                Burst(proj, at + Vector3.up * 0.2f * sc, 0.45f, tint, sc * 1.8f * area, 0.3f * sc);
                if (second != null) Burst(second, at + Vector3.up * 0.3f * sc, 0.55f, second == "SpellOrb" ? col : (Color?)null, sc * 1.4f * area, 0.5f * sc);
            }
            bool homing = SpellResolver.Homes(caster, ps);
            if (homing && !ArmyScenario.Running && ShotLine.Blocked(grid, caster.anchor, fp, ps.TargetUnit.anchor, ps.TargetUnit.stats.Footprint) is Vector2Int wall)
            {   // Teleguiado com cobertura no caminho: a magia ia bater nela, faz a curva e chega no alvo, como a flecha
                var up = Vector3.up * 0.45f * sc; var (turn, via) = RoundManager.HomingWay(grid, muzzle, grid.AnchorToWorldCenter(wall, 1) + up, target + up, wall); var foe = ps.TargetUnit;
                bool follows = SpellResolver.LockedInReach(caster, ps);   // alvo que já saiu do alcance: a magia cai onde a regra diz, não no corpo dele
                CurvingSpell = Homing(proj, muzzle, turn, via, () => (follows && foe != null ? foe.transform.position : target) + up, CurveSpellSeconds, tint ?? col, sc, tint, at => Impact(at - up));
                DashFx.Runner.Escort(CurvingSpell, sc, 0.70f);
                return;
            }
            var flying = Projectile(proj, muzzle, target + Vector3.up * 0.45f * sc, 0.20f, tint, 0.05f, sc * (s.area > 0 ? 1.3f : 1f), () => Impact(target));
            if (homing) DashFx.Runner.Escort(flying, sc, 0.70f);   // o vento do Teleguiado vai junto
        }
    }
}
