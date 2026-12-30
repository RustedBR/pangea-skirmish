using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// A Muralha (redesenho de 2026-12-26, Marcus). Blocos 4×4 que sobem do chão em linha, anel ou pilares e barram todo mundo, corpo e tiro.
    /// Aliado sobe junto; inimigo é empurrado e leva o esmagamento. Dura alguns rounds, apanha como objeto, e quem ergueu pode usar de novo
    /// numa parede sua: empurrar (3 células) ou explodir. As contas de lugar são da <see cref="WallPlan"/>; o terreno, do GridManager.
    /// </summary>
    public static partial class SpellResolver
    {
        /// <summary>Lado de cada bloco, em células: o corpo de um jogador cabe em cima.</summary>
        public const int WallSize = 4;

        /// <summary>Um bloco de pé. Vai no snapshot de reconexão.</summary>
        [System.Serializable]
        public class WallBlockData
        {
            public int x, y, hp, hpMax, height;
            /// <summary>A parede a que pertence (todos os blocos de uma conjuração) e quem ergueu (id do UnitRegistry; 0 = ninguém).</summary>
            public int wallId; public uint caster;
            /// <summary>Fins de round até cair, e o dano dos Espinhos (0 = sem).</summary>
            public int roundsLeft, spikes;
            /// <summary>Quente (1) ou molhado (2) neste round, para o choque térmico; anda com o bloco e zera no fim do round.</summary>
            [System.NonSerialized] public int heat;
            public List<int> baseHeights = new List<int>();   // o chão de antes: 16 valores, linha a linha
            [System.NonSerialized] public SpellZone zone; [System.NonSerialized] public GridManager grid; [System.NonSerialized] public SpellField field;

            public Vector2Int Cell => new Vector2Int(x, y);
            public WallBlockData Clone() { var c = (WallBlockData)MemberwiseClone(); c.baseHeights = new List<int>(baseHeights); c.zone = null; c.grid = null; c.field = null; return c; }
        }

        /// <summary>Muralhas vivas, na ordem em que foram erguidas.</summary>
        public static readonly List<WallBlockData> WallBlocks = new List<WallBlockData>();
        /// <summary>Número da última parede erguida. Só muda dentro de Resolve; vai no snapshot.</summary>
        public static int NextWallId;

        public static IEnumerable<Vector2Int> BlockCells(int x, int y)
        {
            for (int dy = 0; dy < WallSize; dy++) for (int dx = 0; dx < WallSize; dx++) yield return new Vector2Int(x + dx, y + dy);
        }

        // ------------------------------------------------------------------ números (o simulador usa os mesmos, por INT)

        /// <summary>Blocos: três quartos de (3 + INT, de 4 a 20), para cima: 3 a 15. Mais blocos: +2 por nível.</summary>
        public static int WallPiecesFor(int intel, int more) => (Mathf.Clamp(3 + intel, 4, 20) * 3 + 3) / 4 + 2 * more;
        /// <summary>Vida de cada bloco: 20 + 4×INT, +50% por nível de Potência.</summary>
        public static int WallHpFor(int intel, int power) => (20 + 4 * intel) * (2 + power) / 2;
        /// <summary>Esmagamento de quem é empurrado, arrastado ou pego na explosão: 2 + INT.</summary>
        public static int WallCrushFor(int intel) => 2 + intel;
        private static int Int(Unit u) => Mathf.FloorToInt(u.stats.INT);
        public static int WallPieces(Unit u, SpellDef s) => WallPiecesFor(Int(u), s == null ? 0 : s.BoostLevel(SpellBoost.Pieces));
        public static int WallHp(Unit u, SpellDef s) => WallHpFor(Int(u), s == null ? 0 : s.BoostLevel(SpellBoost.Power));
        public static int WallCrush(Unit u) => WallCrushFor(Int(u));
        /// <summary>Altura: 8 a 10 níveis, a de um corpo em pé: lê como parede que segura gente e tiro. Quem está em cima ganha o terreno alto de sempre.</summary>
        public static int WallHeight(Unit u) => Mathf.Clamp(8 + Int(u) / 8, 8, 10);
        /// <summary>Fins de round que ela aguenta: a duração mais o round em que sobe, que não conta.</summary>
        public static int WallRounds(SpellDef s) => DurationRounds(s) + 1;

        // ------------------------------------------------------------------ dono e consulta

        /// <summary>A parede é desta unidade?</summary>
        public static bool OwnsWall(Unit u, WallBlockData b) => u != null && b != null && ((b.zone != null && b.zone.Caster == u) || (b.caster != 0 && b.caster == UnitRegistry.GetId(u)));

        /// <summary>Blocos de pé de uma parede, por lugar (x, depois y).</summary>
        public static List<WallBlockData> WallsOf(GridManager grid, int wallId)
        {
            var l = new List<WallBlockData>(); if (wallId != 0) foreach (var b in WallBlocks) if (b.grid == grid && b.wallId == wallId) l.Add(b);
            l.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y)); return l;   // a ordem não pode vir da lista: quem reconecta pode tê-la diferente
        }

        /// <summary>A parede que <paramref name="ps"/> usa de novo, se ainda dá: de pé, de quem conjura e com algum bloco ao alcance. Senão, por quê.</summary>
        public static List<WallBlockData> ReusedWall(Unit caster, PlannedSpell ps, SpellDef s, GridManager grid, out string why, Vector2Int? from = null)
        {
            var l = WallsOf(grid, ps.WallId); why = null;
            if (l.Count == 0) { why = "a parede já caiu"; return l; }
            if (!OwnsWall(caster, l[0])) { why = "a parede não é sua"; l.Clear(); return l; }
            int reach = Reach(caster, s), fp = caster.stats.Footprint; var at = from ?? caster.anchor;
            foreach (var b in l) if (GridManager.FootprintGap(at, fp, b.Cell, WallSize) <= reach) return l;
            why = "a parede está fora do alcance"; l.Clear(); return l;
        }

        public static List<Vector2Int> CellsAt(List<WallBlockData> bs) { var l = new List<Vector2Int>(); foreach (var b in bs) l.Add(b.Cell); return l; }

        // ------------------------------------------------------------------ subir e cair

        /// <summary>Põe os blocos de pé: terreno num lote só e uma zona por bloco. Não mexe em unidade (a regra faz isso antes e depois).</summary>
        public static void RaiseWalls(GridManager grid, SpellField field, List<WallBlockData> bs, Unit caster)
        {
            if (grid == null) return;
            grid.RaiseWalls(bs);
            foreach (var b in bs)
            {
                b.field = field; if (field == null) continue;
                var z = new SpellZone { Kind = SpellEffect.Barrier, TicksLeft = int.MaxValue / 2, Hp = b.hp, Caster = caster, Name = "Muralha" };
                z.Cells.AddRange(BlockCells(b.x, b.y)); var one = b; z.OnBroken = () => DropWalls(grid, field, new List<WallBlockData> { one });
                b.zone = z; field.Zones.Add(z);   // sem SpellField.Add: o desenho é da WallFx
            }
            WallFx.Stand(bs);
        }

        /// <summary>Derruba os blocos num lote só: o chão volta e quem estava em cima desce sem dano.</summary>
        public static void DropWalls(GridManager grid, SpellField field, List<WallBlockData> bs, WallEnd how = WallEnd.Break)
        {
            bs = bs.FindAll(b => WallBlocks.Contains(b)); if (bs.Count == 0) return; var was = WallFx.WhoIsOn(grid, bs);
            foreach (var b in bs) { var z = b.zone; b.zone = null; if (z != null) { z.OnBroken = null; field?.Remove(z); } }
            if (grid == null) { foreach (var b in bs) WallBlocks.Remove(b); WallFx.Gone(bs, was, how); return; }
            grid.LowerWalls(bs, true); grid.AfterFall(() => WallFx.Gone(bs, was, how));   // o desenho parte de onde o corpo ficou
        }

        // ------------------------------------------------------------------ a magia

        private static void ResolveWall(Unit caster, PlannedSpell ps, SpellDef s, List<Unit> all, GridManager grid, SpellField field, string head, List<string> log)
        {
            if (grid == null) return;
            var ordered = new List<Unit>(); foreach (var u in all) if (u != null && !u.IsDead) ordered.Add(u);
            ordered.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            var moved = new List<(Unit u, Vector2Int from)>();   // as andadas da fila acompanham só no fim, já com o terreno pronto
            if (ps.WallAct == (int)WallAct.Push) PushWall(caster, ps, s, ordered, grid, moved, head, log);
            else if (ps.WallAct == (int)WallAct.Burst) BurstWall(caster, ps, s, ordered, grid, field, head, log);
            else RaiseWall(caster, ps, s, ordered, grid, field, moved, head, log);
            moved.Sort((a, b) => UnitRegistry.GetId(a.u).CompareTo(UnitRegistry.GetId(b.u)));
            foreach (var (u, from) in moved) if (!u.IsDead && u != caster) ShiftQueuedMoves(u, from, grid);   // quem conjura planejou já contando com a parede (PlanSimulator): o destino dele é onde ele clicou
        }

        /// <summary>Onde o plano manda erguer, agora: o anel mirado num corpo segue esse corpo ao alcance.</summary>
        public static Vector2Int WallTarget(Unit caster, PlannedSpell ps, Vector2Int? from = null, Vector2Int? bodyAt = null)
        {
            var t = ps.TargetUnit; if (ps.WallAct != (int)WallAct.Ring || t == null || t.IsDead || caster == null) return ps.TargetTile;
            return WallPlan.RingAt(ps.TargetTile, bodyAt ?? t.anchor, t.stats.Footprint, from ?? caster.anchor, caster.stats.Footprint, Reach(caster, ps.Def));
        }

        private static void RaiseWall(Unit caster, PlannedSpell ps, SpellDef s, List<Unit> ordered, GridManager grid, SpellField field, List<(Unit u, Vector2Int from)> moved, string head, List<string> log)
        {
            int max = WallPieces(caster, s), h = WallHeight(caster), hp = WallPlan.BlockHp(WallHp(caster, s), ps.WallAct, max), crush = WallCrush(caster), hurt = 0; var was = WallFx.Where(ordered);
            var target = WallTarget(caster, ps); var pieces = WallPlan.PiecesOf(ps.WallAct, ps.Pieces, target);
            var up = WallPlan.Valid(pieces, ps.WallAct, target, caster.anchor, caster.stats.Footprint, Reach(caster, s), max, p => grid.CanRaiseWall(p));
            // Inimigo em cima do lugar sai para o lado e se machuca. Sem lugar por perto para ele, o bloco é que não sobe.
            // Todos os lugares são achados antes: ninguém é empurrado nem ferido por um bloco que acaba não subindo.
            var out_ = new List<(Unit u, Vector2Int to)>();
            for (bool again = true; again;)
            {
                again = false; out_.Clear(); var shoved = ordered.FindAll(u => u.IsHostileTo(caster) && WallPlan.Touches(up, u.anchor, u.stats.Footprint)); var stay = ordered.FindAll(u => !shoved.Contains(u));
                foreach (var u in shoved)
                {
                    int fp = u.stats.Footprint; var to = Aside(u, u.anchor, a => !WallPlan.Touches(up, a, fp) && !out_.Exists(o => GridManager.FootprintsOverlap(a, fp, o.to, o.u.stats.Footprint)), stay, grid);
                    if (to.HasValue) { out_.Add((u, to.Value)); continue; }
                    up.RemoveAll(p => GridManager.FootprintsOverlap(p, WallSize, u.anchor, fp)); again = true; break;
                }
            }
            foreach (var (u, to) in out_) { var from = u.anchor; u.TeleportTo(to); moved.Add((u, from)); u.TakeDamage(crush); hurt++; BattleFeedback.Status(u, "Empurrado pela Muralha", WallTint); }
            if (up.Count == 0) { BattleFeedback.Status(caster, "Sem lugar para a Muralha", WallTint); log.Add($"{head}: <color=#6f6a5e>nenhum bloco tem lugar para subir</color>"); return; }
            int id = ++NextWallId, spikes = s.BoostLevel(SpellBoost.Element); var done = new List<WallBlockData>();
            foreach (var p in up) done.Add(new WallBlockData { x = p.x, y = p.y, hp = hp, hpMax = hp, height = h, wallId = id, caster = UnitRegistry.GetId(caster), roundsLeft = WallRounds(s), spikes = spikes });
            RaiseWalls(grid, field, done, caster);
            // Aliado (e quem conjura) sobe junto, encaixado num bloco; quem não cabe sai para o lado sem dano. Sem lugar nenhum, o bloco dele volta.
            var riders = ordered.FindAll(u => !u.IsDead && !u.IsHostileTo(caster) && WallPlan.Touches(up, u.anchor, u.stats.Footprint)); var still = ordered.FindAll(u => !riders.Contains(u));
            foreach (var u in riders)
            {
                int fp = u.stats.Footprint; var from = u.anchor; var to = WallPlan.Seat(from, fp, up, a => grid.IsAnchorInBounds(a, fp) && Vacant(u, a, still)) ?? Aside(u, from, a => true, still, grid);
                if (!to.HasValue) { DropWalls(grid, field, done.FindAll(b => GridManager.FootprintsOverlap(b.Cell, WallSize, from, fp)), WallEnd.Silent); done.RemoveAll(b => !WallBlocks.Contains(b)); }
                else if (to.Value != from) { u.TeleportTo(to.Value); moved.Add((u, from)); }
                else u.SnapToAnchor();
                still.Add(u);
            }
            WallFx.Raised(done, was, caster.transform.position);
            log.Add($"{head}: ergue {done.Count} bloco(s) 4×4 ({hp} HP cada) por {DurationText(s)}" + (riders.Count > 0 ? $"; {riders.Count} em cima" : "") + (hurt > 0 ? $"; {hurt} empurrado(s) (−{crush})" : ""));
        }

        private static void PushWall(Unit caster, PlannedSpell ps, SpellDef s, List<Unit> ordered, GridManager grid, List<(Unit u, Vector2Int from)> moved, string head, List<string> log)
        {
            var bs = ReusedWall(caster, ps, s, grid, out string why); if (bs.Count == 0) { BattleFeedback.Status(caster, why, WallTint); log.Add($"{head}: <color=#6f6a5e>{why}</color>"); return; }
            var at = CellsAt(bs); var dir = WallPlan.Dir(ps.WallDir); int n = WallPlan.Slide(at, dir, (p, q) => grid.CanShiftWall(p, q, ps.WallId)), crush = WallCrush(caster), hurt = 0; var was = WallFx.Where(ordered);
            // Todos os destinos são decididos antes de alguém sair do lugar; se alguém não tem para onde ir, a parede para uma célula antes.
            List<(Unit u, Vector2Int to, bool front, int bump)> plan = null;
            for (; n > 0 && plan == null; n--)
            {
                grid.MoveWalls(bs, dir * n); plan = PushPlan(at, dir, n, ps.WallId, ordered, grid);
                if (plan == null) grid.MoveWalls(bs, -dir * n); else break;
            }
            if (plan == null) { BattleFeedback.Status(caster, "A Muralha está presa", WallTint); log.Add($"{head}: <color=#6f6a5e>algo segura a parede e ela não sai do lugar</color>"); return; }
            foreach (var b in bs) if (b.zone != null) { b.zone.Cells.Clear(); b.zone.Cells.AddRange(BlockCells(b.x, b.y)); }
            int bumped = 0;
            foreach (var (u, to, front, bump) in plan)
            {
                var from = u.anchor; if (to != from) { u.TeleportTo(to); moved.Add((u, from)); } else u.SnapToAnchor();
                if (!front || !u.IsHostileTo(caster)) continue;
                // Batida (2026-12-30): arrastado contra algo que o segura (árvore, rocha, parede, borda, outro corpo), soma a batida dos empurrões ao esmagamento.
                int crash = CrashDamage(bump);
                u.TakeDamage(crush + crash); hurt++; BattleFeedback.Status(u, crash > 0 ? "Esmagado contra o obstáculo" : "Arrastado pela Muralha", WallTint);
                if (crash > 0) { bumped++; log.Add($"  ↳ batida: {u.unitName} −{crash} contra o que segurou o arrasto ({(u.IsDead ? "MORTO" : $"{u.currentHP}/{u.stats.MaxHP} HP")})"); }
            }
            WallFx.Pushed(bs, was, dir * n);
            log.Insert(log.Count - bumped, $"{head}: empurra a parede {n} célula(s)" + (hurt > 0 ? $"; {hurt} arrastado(s) (−{crush})" : ""));
        }

        /// <summary>Para onde vai cada corpo com a parede já <paramref name="n"/> células adiante: primeiro quem está na frente, do mais adiantado para trás; depois quem está em cima. null = alguém não tem lugar.
        /// bump = casas que faltavam quando quem está na frente não conseguiu sair do caminho da parede (algo o segurou): é a batida.</summary>
        private static List<(Unit u, Vector2Int to, bool front, int bump)> PushPlan(List<Vector2Int> at, Vector2Int dir, int n, int wallId, List<Unit> ordered, GridManager grid)
        {
            var final = at.ConvertAll(p => p + dir * n); var plan = new List<(Unit u, Vector2Int to, bool front, int bump)>(); var spots = new List<(Vector2Int a, int fp)>();
            var riders = ordered.FindAll(u => WallPlan.Touches(at, u.anchor, u.stats.Footprint)); var front = ordered.FindAll(u => !riders.Contains(u) && WallPlan.Touches(final, u.anchor, u.stats.Footprint));
            foreach (var u in ordered) if (!riders.Contains(u) && !front.Contains(u)) spots.Add((u.anchor, u.stats.Footprint));
            bool Empty(Vector2Int a, int fp) { foreach (var (b, bfp) in spots) if (GridManager.FootprintsOverlap(a, fp, b, bfp)) return false; return true; }
            int climb = Tuning.Get().maxStepClimb; int Lead(Unit u) => dir.x * u.anchor.x + dir.y * u.anchor.y + (dir.x + dir.y > 0 ? u.stats.Footprint : 0);
            bool Step(Vector2Int a, Vector2Int b, int fp) => grid.GroundFits(b, fp, wallId) && Mathf.Abs(grid.GroundHeight(b.x, b.y) - grid.GroundHeight(a.x, a.y)) <= climb;
            front.Sort((a, b) => Lead(a) != Lead(b) ? Lead(b).CompareTo(Lead(a)) : UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            Vector2Int? Beside(Unit u, Vector2Int near) { int fp = u.stats.Footprint, h = grid.GroundHeight(u.anchor.x, u.anchor.y); return WallPlan.NearestOut(near, fp, a => grid.GroundFits(a, fp, 0) && Mathf.Abs(grid.GroundHeight(a.x, a.y) - h) <= climb && Empty(a, fp)); }
            foreach (var u in front)
            {
                int fp = u.stats.Footprint; var end = WallPlan.Drag(u.anchor, fp, dir, n, final, (a, b) => Step(a, b, fp), out bool free);
                bool clear = free && Empty(end, fp); Vector2Int? to = clear ? end : Beside(u, end); if (!to.HasValue) return null;
                plan.Add((u, to.Value, true, clear ? 0 : WallPlan.DragBump(u.anchor, end, n))); spots.Add((to.Value, fp));
            }
            foreach (var u in riders)
            {
                int fp = u.stats.Footprint; var want = u.anchor + dir * n; bool Ok(Vector2Int a) => grid.IsAnchorInBounds(a, fp) && Empty(a, fp);
                Vector2Int? to = Ok(want) ? want : WallPlan.Seat(want, fp, final, Ok) ?? Beside(u, want); if (!to.HasValue) return null;
                plan.Add((u, to.Value, false, 0)); spots.Add((to.Value, fp));
            }
            return plan;
        }

        private static void BurstWall(Unit caster, PlannedSpell ps, SpellDef s, List<Unit> ordered, GridManager grid, SpellField field, string head, List<string> log)
        {
            var bs = ReusedWall(caster, ps, s, grid, out string why); if (bs.Count == 0) { BattleFeedback.Status(caster, why, WallTint); log.Add($"{head}: <color=#6f6a5e>{why}</color>"); return; }
            var hit = BurstTargets(caster, CellsAt(bs), ordered); int crush = WallCrush(caster); DropWalls(grid, field, bs, WallEnd.Burst);
            foreach (var u in hit) { u.TakeDamage(crush); log.Add($"  ↳ {u.unitName}: −{crush}"); }
            log.Insert(log.Count - hit.Count, $"{head}: explode a parede" + (hit.Count == 0 ? "" : $" em {hit.Count} inimigo(s)"));
        }

        /// <summary>Quem a explosão pega: inimigo a até 1 célula de qualquer bloco, uma vez só. A mira usa a mesma conta.</summary>
        public static List<Unit> BurstTargets(Unit caster, List<Vector2Int> blocks, IEnumerable<Unit> all)
        {
            var l = new List<Unit>();
            foreach (var u in all) if (u != null && !u.IsDead && u.IsHostileTo(caster)) foreach (var p in blocks) if (GridManager.FootprintGap(u.anchor, u.stats.Footprint, p, WallSize) <= 1) { l.Add(u); break; }
            return l;
        }

        private static readonly Color WallTint = new Color(0.72f, 0.58f, 0.36f);

        /// <summary>Nenhum destes corpos vivos ocupa o lugar?</summary>
        private static bool Vacant(Unit u, Vector2Int a, List<Unit> others)
        {
            int fp = u.stats.Footprint; foreach (var o in others) if (o != u && !o.IsDead && GridManager.FootprintsOverlap(a, fp, Where(o), o.stats.Footprint)) return false;
            return true;
        }

        /// <summary>Lugar livre mais perto de <paramref name="near"/>, no chão e fora de qualquer Muralha, sem degrau alto demais. null = nada por perto.</summary>
        private static Vector2Int? Aside(Unit u, Vector2Int near, System.Func<Vector2Int, bool> also, List<Unit> others, GridManager grid)
        {
            int fp = u.stats.Footprint, h = grid.GroundHeight(u.anchor.x, u.anchor.y), climb = Tuning.Get().maxStepClimb;
            return WallPlan.NearestOut(near, fp, a => grid.GroundFits(a, fp, 0) && Mathf.Abs(grid.GroundHeight(a.x, a.y) - h) <= climb && also(a) && Vacant(u, a, others));
        }

        // ------------------------------------------------------------------ espinhos e fim de round

        /// <summary>Espinhos na parede: o maior nível entre os blocos inimigos encostados neste corpo (0 = nenhum).</summary>
        public static int SpikesOn(Unit u, Vector2Int at, GridManager grid)
        {
            int best = 0; if (grid == null || !grid.AnyWall) return 0;
            foreach (var b in WallBlocks)
                if (b.spikes > best && b.grid == grid && b.zone != null && b.zone.Caster != null && u.IsHostileTo(b.zone.Caster) && GridManager.FootprintGap(at, u.stats.Footprint, b.Cell, WallSize) <= 1) best = b.spikes;
            return best;
        }

        /// <summary>
        /// Fim de round: primeiro os Espinhos ferem quem está encostado, depois cada bloco perde um round e os que acabaram caem juntos.
        /// Devolve as linhas do histórico.
        /// </summary>
        public static List<string> EndRoundWalls(List<Unit> all, GridManager grid, SpellField field)
        {
            var log = new List<string>(); if (grid == null || !grid.AnyWall) return log;
            var ordered = new List<Unit>(); foreach (var u in all) if (u != null && !u.IsDead) ordered.Add(u);
            ordered.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            foreach (var u in ordered)
            {
                int d = SpikesOn(u, u.anchor, grid); if (d <= 0) continue;
                u.TakeDamage(d); BattleFeedback.Status(u, "Espinhos", WallTint); log.Add($"Os espinhos da Muralha ferem {u.unitName} (−{d})");
            }
            var over = new List<WallBlockData>(); foreach (var b in WallBlocks) { if (b.grid != grid) continue; b.heat = 0; if (--b.roundsLeft <= 0) over.Add(b); }
            if (over.Count > 0) { DropWalls(grid, field, over, WallEnd.Time); log.Add(over.Count == 1 ? "Um bloco da Muralha volta para o chão" : $"{over.Count} blocos da Muralha voltam para o chão"); }
            return log;
        }
    }
}
