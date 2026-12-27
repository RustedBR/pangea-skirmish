using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Um passo do plano de outro corpo, pronto para o campo (Visão arcana). Só exibição: nunca volta para a regra.</summary>
    public sealed class GhostStep
    {
        public int Index, Tick0, Ticks = 1; public ActionType Type; public SpellDef Spell; public bool Power, HasAim, Moves;
        /// <summary>De onde sai e onde fica depois.</summary>
        public Vector2Int At, Pos, Aim;
        /// <summary>Casas que ela pega. null = nada no chão, ou a regra não a deixa sair daqui (alvo longe, parede no caminho).</summary>
        public List<Vector2Int> Route, Cells; public Unit Target; public string Name;
        /// <summary>A ação do round em que ela acontece de fato: a última que ela ocupa, a mesma do aviso do planejamento (EnemyIntel.AttackTick).</summary>
        public int Lands => Tick0 + Ticks;
        /// <summary>Quando, como o selo escreve: "2", ou "1-2" para a que leva duas ações.</summary>
        public string When => Ticks > 1 ? $"{Tick0 + 1}-{Lands}" : $"{Lands}";
    }

    /// <summary>
    /// Lê o rascunho que a Visão arcana recebe (PlanDraft) ou a fila de verdade no meio do round e diz onde cada ação acontece, em quem e em quais casas. As contas são
    /// as da prévia do próprio jogador (PlanSimulator.Single): o fantasma não promete nada que a regra não faça.
    /// </summary>
    public static class GhostSteps
    {
        private struct Act { public ActionType Type; public int Ticks, Tiles; public Vector2Int Dest; public PlannedSpell Spell; public PlannedAttack Attack; public Unit Target; public bool Power, Aimed; }

        /// <summary>O plano que está sendo montado agora (rascunho).</summary>
        public static List<GhostStep> From(PlanDraft d, Unit u, List<Unit> all)
        {
            var acts = new List<Act>(); if (d == null || u == null) return new List<GhostStep>();
            foreach (var b in d.Blocks)
            {
                var t = b.TargetUnitId != 0 ? UnitRegistry.Get(b.TargetUnitId) : null; var aim = b.HasTargetTile ? b.TargetTile : t != null ? t.anchor : b.Dest;
                acts.Add(new Act { Type = b.Type, Ticks = b.Ticks, Tiles = b.Tiles, Dest = b.Dest, Power = b.Power, Target = t, Aimed = t != null || b.HasTargetTile,
                    Spell = new PlannedSpell { SpellId = b.SpellId, Boosts = b.Boosts, TargetUnit = t, TargetTile = aim, WallAct = b.WallAct, WallId = b.WallId, WallDir = b.WallDir, Pieces = b.Pieces },
                    Attack = new PlannedAttack { Mode = t != null ? AttackMode.Unit : AttackMode.Tile, TargetUnit = t, TargetTile = aim, Vertical = b.Vertical } });
            }
            return Follow(acts, u, all, d.StartTick);
        }

        /// <summary>
        /// O que ele já começou e ainda vai terminar neste round: a fila de verdade. Fera ocupada não planeja e não manda rascunho, e é isto que ela vai fazer
        /// (2026-12-27, achado do Marcus: a visão não mostrava nada no round em que a fera terminava uma magia).
        /// </summary>
        public static List<GhostStep> FromQueue(Unit u, List<Unit> all)
        {
            var acts = new List<Act>(); if (u == null || u.IsDead || u.queue == null) return new List<GhostStep>(); var at = u.anchor;
            foreach (var q in u.queue)
            {
                if (q == null) continue; bool idle = q.Type == ActionType.Wait || q.IsReaction || q.IsLost; if (idle && q.Remaining <= 0) continue;
                acts.Add(new Act { Type = idle ? ActionType.Wait : q.Type, Ticks = q.Remaining, Tiles = ReachSearch.Chebyshev(at, q.Dest), Dest = q.Dest, Power = q.IsBonus && q.Type == ActionType.Attack, Aimed = true, Spell = q.Spell, Attack = q.Attack, Target = TargetOf(q) }); if (q.Type == ActionType.Move) at = q.Dest;
            }
            return Follow(acts, u, all, 0);
        }
        private static Unit TargetOf(QueuedAction q) => q.Type == ActionType.Attack ? q.Attack.TargetUnit : q.Type == ActionType.Spell ? q.Spell.TargetUnit : null;

        private static List<GhostStep> Follow(List<Act> acts, Unit u, List<Unit> all, int tick)
        {
            var list = new List<GhostStep>(); var bodies = PlanPreview.Bodies(all, u, out int me); var at = u.anchor; int haste = u.hasteRounds > 0 ? u.hasteStep : 0; bool curve = u.curveReady;
            bool walls = u.Grid != null && acts.Exists(a => a.Type == ActionType.Spell && SpellCatalog.Get(a.Spell.SpellId)?.effect == SpellEffect.Barrier); using var field = walls ? u.Grid.DreamWalls() : null;   // o plano já conta com a parede que ele mesmo ergue
            for (int i = 0; i < acts.Count; i++)
            {
                var a = acts[i]; var s = new GhostStep { Index = i, Type = a.Type, Tick0 = tick, Ticks = Mathf.Max(1, a.Ticks), Power = a.Power, Target = a.Target }; tick += s.Ticks;
                Fill(s, u, all, bodies, me, at, a.Dest, a.Spell, a.Attack, a.Aimed, a.Tiles, haste, curve, field, walls); at = s.Pos; list.Add(s);
                if (s.Spell != null) { haste = Mathf.Max(haste, WindRule.HasteOf(s.Spell)); if (s.Spell.effect == SpellEffect.PrepCurve) curve = true; else if (s.Spell.range > 0 && a.Target != null) curve = false; }
            }
            return list;
        }

        /// <summary>A próxima ação da fila que mexe com o campo, e quantas ações faltam para ela começar. null = nada a mostrar.</summary>
        public static QueuedAction Head(Unit u, out int index, out int wait)
        {
            index = -1; wait = 0; if (u == null || u.IsDead || u.queue == null) return null;
            for (int i = 0; i < u.queue.Count; i++) { var q = u.queue[i]; if (q == null) continue; if (q.Type == ActionType.Wait || q.IsReaction || q.IsLost) { wait += q.Remaining; continue; } index = i; return q; }
            return null;
        }

        /// <summary>No round: a próxima ação de verdade, com todos os corpos onde vão estar quando a andada deste tick acabar.</summary>
        public static GhostStep Next(Unit u, List<Unit> all)
        {
            var q = Head(u, out int i, out int wait); if (q == null) return null; var here = Settled(u); var bodies = PlanPreview.Bodies(all, u, out int me); int k = 0;
            foreach (var o in all) { if (o == null || o.IsDead) continue; var b = bodies[k]; b.Anchor = Settled(o); bodies[k++] = b; }
            var s = new GhostStep { Index = i, Type = q.Type, Tick0 = wait, Ticks = Mathf.Max(1, q.Remaining), Power = q.IsBonus && q.Type == ActionType.Attack, Target = TargetOf(q) };
            Fill(s, u, all, bodies, me, here, q.Dest, q.Spell, q.Attack, true, ReachSearch.Chebyshev(here, q.Dest), u.hasteRounds > 0 ? u.hasteStep : 0, u.curveReady, null, false); return s;
        }

        /// <summary>Onde o corpo fica quando a andada deste tick acabar.</summary>
        public static Vector2Int Settled(Unit u) => u.pendingMoveThisTick ? u.pendingMoveDest : u.anchor;

        private static void Fill(GhostStep s, Unit u, List<Unit> all, List<PlanBody> bodies, int me, Vector2Int at, Vector2Int dest, PlannedSpell sp, PlannedAttack atk, bool aimed, int tiles, int haste, bool curve, GridManager.WallDream field, bool walls)
        {
            s.At = s.Pos = at; if (me >= 0) { var mine = bodies[me]; mine.Anchor = at; bodies[me] = mine; }   // a cura em si mesmo acompanha o plano
            int walk = u.WalkFrom(haste, at); Vector2Int Where(Unit o) { int k = 0; foreach (var x in all) { if (x == null || x.IsDead) continue; if (x == o) return bodies[k].Anchor; k++; } return o.anchor; }
            switch (s.Type)
            {
                case ActionType.Move: s.Name = tiles > 0 ? $"Andar {tiles}" : "Andar"; s.Moves = true; s.Pos = dest; s.Route = u.Grid != null && dest != at ? WalkRoute.Preview(u, at, dest, all, u.Grid, walk, Where) : null; return;
                case ActionType.Attack: s.Name = s.Power ? "Golpe forte" : "Atacar"; if (!aimed || (atk.Mode == AttackMode.Unit && (atk.TargetUnit == null || atk.TargetUnit.IsDead))) return; break;
                case ActionType.Spell: s.Spell = sp.Def; s.Name = s.Spell != null ? s.Spell.displayName : "Magia"; if (s.Spell == null || !aimed) return; break;
                case ActionType.Concentrate: s.Name = "Concentrar"; return;
                case ActionType.Breathe: s.Name = "Respirar"; return;
                case ActionType.UseItem: s.Name = "Poção"; return;
                default: s.Name = "Esperar"; return;
            }
            var p = PlanSimulator.Single(u, all, bodies, me, at, s.Type, sp, atk, walk, curve, field, walls); s.Pos = p.Pos; s.Moves = p.Moves; s.HasAim = p.HasAim; s.Aim = p.Aim; if (!p.Blocked) s.Cells = p.Cells;
            if (s.Spell != null && s.Spell.effect == SpellEffect.Barrier && s.Cells != null && s.Cells.Count > 0) { s.HasAim = true; s.Aim = s.Cells[s.Cells.Count / 2]; }
        }

        /// <summary>O mesmo, para a fila que atravessou o round.</summary>
        public static int QueueKey(Unit u) { int h = 17; unchecked { h = h * 31 + u.anchor.x; h = h * 31 + u.anchor.y; foreach (var q in u.queue) if (q != null) { h = h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(q); h = h * 31 + q.Remaining; } } return h; }

        /// <summary>O que muda o desenho: dois rascunhos com as mesmas ações não refazem nada, mesmo que a confiança da fera, a postura ou quem o confirmou mude.</summary>
        public static int Key(PlanDraft d)
        {
            if (d == null) return 0; var c = d.Clone(); c.Source = DraftSource.HumanDraft; c.ConfidencePct = 0; c.Posture = default; c.DefaultReaction = default; return c.ContentHash();
        }
    }
}
