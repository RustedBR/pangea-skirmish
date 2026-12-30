// AI/Sim/SimExecutor.Walls.cs
// A Muralha no round simulado (2026-12-26): as mesmas contas da WallPlan e a mesma ordem de SpellResolver.Walls. O terreno capturado não muda
// dentro do round, então a parede erguida aqui só existe como zona (InTerrain = false): barra corpo e tiro, mas não dá altura.

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public sealed partial class SimRun
    {
        private bool Vacant(int m, Vector2Int a, List<int> skip = null)
        {
            int fp = S.Units[m].Fp;
            for (int i = 0; i < S.Count; i++) if (i != m && !S.Units[i].IsDead && (skip == null || !skip.Contains(i)) && SimRules.Overlap(S.Units[i].Anchor, S.Units[i].Fp, a, fp)) return false;
            return true;
        }

        private Vector2Int? Aside(int m, Vector2Int near, System.Func<Vector2Int, bool> also, List<int> skip = null)
        {
            var u = S.Units[m]; var T = Sh.Terrain; int fp = u.Fp, h = T.Height(u.Anchor.x, u.Anchor.y);
            return WallPlan.NearestOut(near, fp, a => T.InBounds(a, fp) && !S.Field.BarrierOverlaps(a, fp) && !T.OnWall(a, fp) && Mathf.Abs(T.Height(a.x, a.y) - h) <= C.MaxStepClimb && also(a) && Vacant(m, a, skip));
        }

        /// <summary>SpellResolver.ResolveWall.</summary>
        private void ResolveWall(int ci, in SimQueueItem it, SpellDef s)
        {
            var cu = S.Units[ci]; int crush = SimRules.WallCrush(cu.S.INT), reach = SimRules.SpellReach(C, cu, S.Field, s);
            if (WallPlan.Reuses(it.WallAct)) { ReuseWall(ci, it, crush, reach); return; }
            int max = SimRules.WallPieces(cu.S.INT, s), hp = WallPlan.BlockHp(SimRules.WallHp(cu.S.INT, s), it.WallAct, max), id = 0; var target = it.TargetTile;
            if (it.WallAct == (int)WallAct.Ring && it.TargetIdx >= 0 && !S.Units[it.TargetIdx].IsDead) target = WallPlan.RingAt(target, S.Units[it.TargetIdx].Anchor, S.Units[it.TargetIdx].Fp, cu.Anchor, cu.Fp, reach);
            var up = WallPlan.Valid(WallPlan.PiecesOf(it.WallAct, it.Pieces, target), it.WallAct, target, cu.Anchor, cu.Fp, reach, max, p => Sh.Terrain.CanRaiseWall(p) && !S.Field.BarrierOverlaps(p, WallPlan.Size));
            var out_ = new List<(int i, Vector2Int to)>();
            for (bool again = true; again;)
            {
                again = false; out_.Clear(); var shoved = new List<int>(); for (int i = 0; i < S.Count; i++) if (!S.Units[i].IsDead && Sh.Hostile(i, ci) && WallPlan.Touches(up, S.Units[i].Anchor, S.Units[i].Fp)) shoved.Add(i);
                foreach (int i in shoved)
                {
                    var u = S.Units[i]; var to = Aside(i, u.Anchor, a => !WallPlan.Touches(up, a, u.Fp) && !out_.Exists(o => SimRules.Overlap(a, u.Fp, o.to, S.Units[o.i].Fp)), shoved);
                    if (to.HasValue) { out_.Add((i, to.Value)); continue; }
                    up.RemoveAll(p => SimRules.Overlap(p, WallPlan.Size, u.Anchor, u.Fp)); again = true; break;
                }
            }
            foreach (var (i, to) in out_) { var from = S.Units[i].Anchor; S.Units[i].Anchor = to; TakeDamage(i, crush * 100, 0, ci); if (!S.Units[i].IsDead) ShiftQueue(i, from); }
            for (int z = 0; z < S.Field.Count; z++) id = Mathf.Max(id, S.Field.Zones[z].WallId);
            foreach (var p in up)
                S.Field.Add(new SimZone { Kind = SpellEffect.Barrier, X0 = p.x, Y0 = p.y, X1 = p.x + WallPlan.Size - 1, Y1 = p.y + WallPlan.Size - 1, Hp = hp, HpMax = hp, TicksLeft = int.MaxValue / 2, CasterIdx = ci,
                                          WallId = id + 1, RoundsLeft = SpellResolver.WallRounds(s), Spikes = s.BoostLevel(SpellBoost.Element), Foes = FoesOf(ci) });
            var wait = new List<int>(); for (int i = 0; i < S.Count; i++) if (!S.Units[i].IsDead && !Sh.Hostile(i, ci) && WallPlan.Touches(up, S.Units[i].Anchor, S.Units[i].Fp)) wait.Add(i);
            foreach (int i in wait.ToArray())
            {
                wait.Remove(i); var u = S.Units[i]; var from = u.Anchor; var to = WallPlan.Seat(from, u.Fp, up, a => Vacant(i, a, wait)) ?? Aside(i, from, a => true, wait);
                if (to.HasValue && to.Value != from) { u.Anchor = to.Value; if (i != ci) ShiftQueue(i, from); }
            }
        }

        private void ReuseWall(int ci, in SimQueueItem it, int crush, int reach)
        {
            var cu = S.Units[ci]; var zs = new List<int>(); bool near = false; int wall = it.WallId;
            for (int z = 0; z < S.Field.Count; z++) if (wall != 0 && S.Field.Zones[z].Kind == SpellEffect.Barrier && S.Field.Zones[z].WallId == wall && S.Field.Zones[z].CasterIdx == ci) zs.Add(z);
            Vector2Int At(int z) => new Vector2Int(S.Field.Zones[z].X0, S.Field.Zones[z].Y0);
            zs.Sort((a, b) => At(a).x != At(b).x ? At(a).x.CompareTo(At(b).x) : At(a).y.CompareTo(At(b).y));
            var at = zs.ConvertAll(At); foreach (var p in at) if (SimRules.Gap(cu.Anchor, cu.Fp, p, WallPlan.Size) <= reach) near = true;
            if (!near) return;
            if (it.WallAct == (int)WallAct.Burst)
            {
                var hit = new List<int>(); for (int i = 0; i < S.Count; i++) if (!S.Units[i].IsDead && Sh.Hostile(i, ci)) foreach (var p in at) if (SimRules.Gap(S.Units[i].Anchor, S.Units[i].Fp, p, WallPlan.Size) <= 1) { hit.Add(i); break; }
                for (int z = S.Field.Count - 1; z >= 0; z--) if (S.Field.Zones[z].Kind == SpellEffect.Barrier && S.Field.Zones[z].WallId == wall) S.Field.RemoveAt(z);
                foreach (int i in hit) TakeDamage(i, crush * 100, 0, ci);
                return;
            }
            var dir = WallPlan.Dir(it.WallDir); var T = Sh.Terrain;
            for (int n = WallPlan.Slide(at, dir, (p, q) => T.CanShiftWall(p, q, wall)); n > 0; n--)
            {
                var plan = PushPlan(ci, at, dir, n, zs); if (plan == null) continue;
                foreach (int z in zs) { ref var w = ref S.Field.Zones[z]; w.X0 += dir.x * n; w.X1 += dir.x * n; w.Y0 += dir.y * n; w.Y1 += dir.y * n; w.InTerrain = false; }
                var from = plan.ConvertAll(m => S.Units[m.i].Anchor); foreach (var (i, to, _, _) in plan) S.Units[i].Anchor = to;
                foreach (var (i, _, front, bump) in plan) if (front && Sh.Hostile(i, ci)) TakeDamage(i, (crush + bump * C.PushCrashPerCell) * 100, 0, ci);   // + a batida de quem algo segurou (SpellResolver.PushWall)
                for (int k = 0; k < plan.Count; k++) if (!S.Units[plan[k].i].IsDead && plan[k].i != ci) ShiftQueue(plan[k].i, from[k]);
                return;
            }
        }

        /// <summary>SpellResolver.PushPlan. O terreno capturado ainda tem a parede no lugar velho, então aqui só o chão livre fora dela é conferido.</summary>
        private List<(int i, Vector2Int to, bool front, int bump)> PushPlan(int ci, List<Vector2Int> at, Vector2Int dir, int n, List<int> zs)
        {
            var final = at.ConvertAll(p => p + dir * n); var plan = new List<(int i, Vector2Int to, bool front, int bump)>(); var spots = new List<(Vector2Int a, int fp)>(); var riders = new List<int>(); var front = new List<int>();
            for (int i = 0; i < S.Count; i++)
            {
                var u = S.Units[i]; if (u.IsDead) continue;
                if (WallPlan.Touches(at, u.Anchor, u.Fp)) riders.Add(i); else if (WallPlan.Touches(final, u.Anchor, u.Fp)) front.Add(i); else spots.Add((u.Anchor, u.Fp));
            }
            bool Empty(Vector2Int a, int fp) { foreach (var (b, bfp) in spots) if (SimRules.Overlap(a, fp, b, bfp)) return false; return true; }
            int Lead(int i) { var u = S.Units[i]; return dir.x * u.Anchor.x + dir.y * u.Anchor.y + (dir.x + dir.y > 0 ? u.Fp : 0); }
            front.Sort((a, b) => Lead(a) != Lead(b) ? Lead(b).CompareTo(Lead(a)) : a.CompareTo(b));
            var T = Sh.Terrain; bool Ground(Vector2Int a, int fp) => T.InBounds(a, fp) && !T.OnWall(a, fp) && !WallPlan.Touches(final, a, fp);
            Vector2Int? Beside(int i, Vector2Int by) { var u = S.Units[i]; return WallPlan.NearestOut(by, u.Fp, a => Ground(a, u.Fp) && Empty(a, u.Fp)); }
            foreach (int i in front)
            {
                var u = S.Units[i]; int fp = u.Fp; var end = WallPlan.Drag(u.Anchor, fp, dir, n, final, (a, b) => T.InBounds(b, fp) && !T.OnWall(b, fp) && T.CanStep(a, b), out bool free);
                bool clear = free && Empty(end, fp); var to = clear ? end : Beside(i, end); if (!to.HasValue) return null;
                plan.Add((i, to.Value, true, clear ? 0 : WallPlan.DragBump(u.Anchor, end, n))); spots.Add((to.Value, fp));
            }
            foreach (int i in riders)
            {
                var u = S.Units[i]; int fp = u.Fp; var want = u.Anchor + dir * n; Vector2Int? to = Empty(want, fp) ? want : WallPlan.Seat(want, fp, final, a => Empty(a, fp)) ?? Beside(i, want);
                if (!to.HasValue) return null; plan.Add((i, to.Value, false, 0)); spots.Add((to.Value, fp));
            }
            return plan;
        }

        private ulong FoesOf(int ci) { ulong m = 0; for (int i = 0; i < S.Count && i < 64; i++) if (Sh.Hostile(i, ci)) m |= 1UL << i; return m; }

        /// <summary>SpellResolver.SpikesOn: a parede guarda quem é inimigo de quem a ergueu, mesmo que ele já tenha caído.</summary>
        private int SpikesOn(int i)
        {
            int best = 0; var u = S.Units[i];
            for (int z = 0; z < S.Field.Count; z++)
            {
                ref var w = ref S.Field.Zones[z];
                if (w.Kind == SpellEffect.Barrier && w.Spikes > best && (i < 64 ? (w.Foes >> i & 1UL) != 0 : w.CasterIdx >= 0 && Sh.Hostile(i, w.CasterIdx)) && SimRules.Gap(u.Anchor, u.Fp, new Vector2Int(w.X0, w.Y0), WallPlan.Size) <= 1) best = w.Spikes;
            }
            return best;
        }

        /// <summary>SpellResolver.EndRoundWalls: espinhos, tempo e queda.</summary>
        private void EndRoundWalls()
        {
            if (!S.Field.AnyBarrier()) return;
            for (int i = 0; i < S.Count; i++) if (!S.Units[i].IsDead) { int d = SpikesOn(i); if (d > 0) TakeDamage(i, d * 100, 0, -1); }
            for (int z = S.Field.Count - 1; z >= 0; z--)
            {
                ref var w = ref S.Field.Zones[z]; if (w.Kind != SpellEffect.Barrier) continue;
                w.Heat = 0; if (w.WallId != 0 && --w.RoundsLeft <= 0) S.Field.RemoveAt(z);
            }
        }
    }
}
