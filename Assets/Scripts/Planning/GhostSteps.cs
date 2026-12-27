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
        public static List<GhostStep> From(PlanDraft d, Unit u, List<Unit> all)
        {
            var list = new List<GhostStep>(); if (d == null || u == null) return list; var bodies = PlanPreview.Bodies(all, u, out int me); var at = u.anchor; int tick = d.StartTick, haste = u.hasteRounds > 0 ? u.hasteStep : 0; bool curve = u.curveReady;
            bool walls = u.Grid != null && d.Blocks.Exists(b => b.Type == ActionType.Spell && SpellCatalog.Get(b.SpellId)?.effect == SpellEffect.Barrier); using var field = walls ? u.Grid.DreamWalls() : null;   // o plano já conta com a parede que ele mesmo ergue
            for (int i = 0; i < d.Blocks.Count; i++)
            {
                var b = d.Blocks[i]; var t = b.TargetUnitId != 0 ? UnitRegistry.Get(b.TargetUnitId) : null; var aim = b.HasTargetTile ? b.TargetTile : t != null ? t.anchor : b.Dest;
                var s = new GhostStep { Index = i, Type = b.Type, Tick0 = tick, Ticks = Mathf.Max(1, b.Ticks), Power = b.Power, Target = t }; tick += s.Ticks;
                var sp = new PlannedSpell { SpellId = b.SpellId, Boosts = b.Boosts, TargetUnit = t, TargetTile = aim, WallAct = b.WallAct, WallId = b.WallId, WallDir = b.WallDir, Pieces = b.Pieces };
                var atk = new PlannedAttack { Mode = t != null ? AttackMode.Unit : AttackMode.Tile, TargetUnit = t, TargetTile = aim, Vertical = b.Vertical };
                Fill(s, u, all, bodies, me, at, b.Dest, sp, atk, t != null || b.HasTargetTile, b.Tiles, haste, curve, field, walls); at = s.Pos; list.Add(s);
                if (s.Spell != null) { haste = Mathf.Max(haste, WindRule.HasteOf(s.Spell)); if (s.Spell.effect == SpellEffect.PrepCurve) curve = true; else if (s.Spell.range > 0 && t != null) curve = false; }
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
            var s = new GhostStep { Index = i, Type = q.Type, Tick0 = wait, Ticks = Mathf.Max(1, q.Remaining), Power = q.IsBonus && q.Type == ActionType.Attack, Target = q.Type == ActionType.Attack ? q.Attack.TargetUnit : q.Type == ActionType.Spell ? q.Spell.TargetUnit : null };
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

        /// <summary>O que muda o desenho: dois rascunhos com as mesmas ações não refazem nada, mesmo que a confiança da fera, a postura ou quem o confirmou mude.</summary>
        public static int Key(PlanDraft d)
        {
            if (d == null) return 0; var c = d.Clone(); c.Source = DraftSource.HumanDraft; c.ConfidencePct = 0; c.Posture = default; c.DefaultReaction = default; return c.ContentHash();
        }
    }
}
