using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Uma casa da fileira de um inimigo na linha do tempo do planejamento.</summary>
    public struct IntelStep
    {
        public bool Known;                // false = "?" (uma casa)
        public ActionType Type;
        public int Ticks;
        public Unit Target;               // quem ele ataca ou enfeitiça (null = sem alvo de unidade)
        public SpellDef Spell;
        public bool IsReaction, IsLost;
    }

    /// <summary>
    /// O que dá para saber de um inimigo ao planejar (redesenho, etapa 8): só o que já está na fila dele
    /// (a ação em curso, ou tudo com Visão). O resto das casas do round é "?". Não lê os rascunhos: esses têm
    /// fileira própria na barra.
    /// </summary>
    public static class EnemyIntel
    {
        /// <summary>
        /// A ação do round (coluna 1..) em que este inimigo acerta VOCÊ, se isso já for conhecido: a ação em
        /// curso dele (primeiro bloco) ou, com Visão arcana, qualquer bloco da fila. 0 = nenhum ataque conhecido.
        /// Mesma regra da fileira (<see cref="KnownSteps"/>), para a placa e o aviso do planejamento não
        /// contarem diferente.
        /// </summary>
        public static int AttackTick(Unit enemy, Unit me, bool seeAll)
        {
            if (enemy == null || me == null) return 0;
            // Com Visão arcana, o que o inimigo está montando agora (rascunho) vale mais que a fila dele.
            uint id = UnitRegistry.GetId(enemy), meId = UnitRegistry.GetId(me);
            if (seeAll && id != 0 && meId != 0 && DraftStream.Drafts.TryGetValue(id, out var draft) && draft != null)
            {
                int end = draft.StartTick;   // o que veio do round anterior já está nos blocos
                foreach (var b in draft.Blocks)
                {
                    end += b.Ticks;
                    if (b.Type == ActionType.Attack && b.TargetUnitId == meId) return end;
                }
                return 0;
            }
            int at = 0, index = 0;
            foreach (var q in enemy.queue)
            {
                if (index > 0 && !seeAll) break;   // sem Visão, só a ação em curso é conhecida
                int ticks = q.Remaining;
                if (ticks <= 0) continue;
                index++;
                at += ticks;
                if (q.Type == ActionType.Attack && q.Attack.TargetUnit == me) return at;   // quando o golpe cai
            }
            return 0;
        }

        /// <summary>
        /// Dano que os golpes e magias JÁ CONHECIDOS dos inimigos fariam em você neste round (cartão da unidade).
        /// Mesma visibilidade de <see cref="AttackTick"/>. É estimativa: conta o golpe em cheio, com a defesa da sua
        /// postura planejada; não conta esquiva, bloqueio, barreira nem você sair do lugar.
        /// </summary>
        public static int ExpectedDamage(Unit me, IEnumerable<Unit> all, bool seeAll)
        {
            if (me == null || me.stats == null || all == null) return 0;
            var mine = PlanMaterializer.PlannedStats(me, me.plannedPosture, out _, out _, out _);
            uint meId = UnitRegistry.GetId(me);
            int cap = Tuning.Get().maxQueueTicks, total = 0;
            foreach (var enemy in all)
            {
                if (enemy == null || enemy == me || enemy.IsDead || enemy.stats == null || !enemy.IsHostileTo(me)) continue;
                uint id = UnitRegistry.GetId(enemy);
                if (seeAll && id != 0 && DraftStream.Drafts.TryGetValue(id, out var draft) && draft != null)
                {
                    int end = draft.StartTick;   // o que veio do round anterior já está nos blocos
                    foreach (var b in draft.Blocks)
                    {
                        end += b.Ticks;
                        if (end > cap) break;
                        bool atMe = meId != 0 && b.TargetUnitId == meId;
                        if (b.Type == ActionType.Attack)
                        {
                            if (atMe) total += WeaponHit(enemy, me, mine, null);
                            else if (b.TargetUnitId == 0 && b.HasTargetTile) total += WeaponHit(enemy, me, mine, b.TargetTile);
                        }
                        else if (b.Type == ActionType.Spell)
                        {
                            var def = SpellBoosts.Apply(SpellCatalog.Get(b.SpellId), b.Boosts);
                            if (def != null && def.effect == SpellEffect.Barrier) total += WallHit(enemy, me, b.WallAct, b.WallId);
                            else total += SpellHit(enemy, me, mine, def, atMe, b.HasTargetTile ? b.TargetTile : (Vector2Int?)null);
                        }
                    }
                    continue;
                }
                int at = 0, index = 0;
                foreach (var q in enemy.queue)
                {
                    if (index > 0 && !seeAll) break;
                    if (q.Remaining <= 0) continue;
                    index++;
                    at += q.Remaining;
                    if (at > cap) break;
                    if (q.Type == ActionType.Attack)
                    {
                        if (q.Attack.TargetUnit == me) total += WeaponHit(enemy, me, mine, null);
                        else if (q.Attack.TargetUnit == null) total += WeaponHit(enemy, me, mine, q.Attack.TargetTile);
                    }
                    else if (q.Type == ActionType.Spell && q.Spell.Def != null && q.Spell.Def.effect == SpellEffect.Barrier) total += WallHit(enemy, me, q.Spell.WallAct, q.Spell.WallId);
                    else if (q.Type == ActionType.Spell)
                        total += SpellHit(enemy, me, mine, q.Spell.Def, q.Spell.TargetUnit == me, q.Spell.TargetTile);
                }
            }
            return total;
        }

        /// <summary>Golpe de arma: mirado em você (tile nulo) ou numa célula (mira livre, só se pegar o seu corpo).</summary>
        private static int WeaponHit(Unit enemy, Unit me, AttributeStats mine, Vector2Int? tile)
        {
            var aim = tile ?? AttackShape.Center(me.anchor, me.stats.Footprint);
            foreach (var hit in AttackResolver.Preview(enemy, enemy.anchor, aim, tile.HasValue, new[] { me }, tile.HasValue ? null : me))
            {
                int raw = HighGround.Damage(Mathf.RoundToInt(enemy.stats.PerTileFor(hit.tiles) * (tile.HasValue ? Tuning.Get().freeAimDamageMult : 1f) * hit.tiles), HighGround.Levels(enemy, me));
                return Mathf.Max(Tuning.Get().minDamageFloor, raw - mine.PhysicalDefense);
            }
            return 0;
        }

        /// <summary>Muralha: erguer e empurrar não miram em ninguém; explodir fere quem está encostado na parede.</summary>
        private static int WallHit(Unit enemy, Unit me, int act, int wallId) =>
            act == (int)WallAct.Burst && SpellResolver.BurstTargets(enemy, SpellResolver.CellsAt(SpellResolver.WallsOf(me.Grid, wallId)), new[] { me }).Count > 0 ? SpellResolver.WallCrush(enemy) : 0;

        private static int SpellHit(Unit enemy, Unit me, AttributeStats mine, SpellDef def, bool atMe, Vector2Int? tile)
        {
            if (def == null || (def.baseAmount <= 0f && def.potFactor <= 0f)) return 0;
            if (def.effect == SpellEffect.Heal || def.effect == SpellEffect.DrainMana || def.range == 0) return 0;
            bool onTile = !atMe && def.area > 0 && tile.HasValue
                          && GridManager.FootprintGap(me.anchor, me.stats.Footprint, tile.Value, 1) <= SpellResolver.AreaRadius(def);
            if (!atMe && !onTile) return 0;
            int defense = def.IsPhysical ? mine.PhysicalDefense : mine.MagicDefense;
            return Mathf.Max(Tuning.Get().minDamageFloor, HighGround.Damage(SpellResolver.Amount(enemy, def), def.range > 0 ? HighGround.Levels(enemy, me) : 0) - defense);
        }

        public static List<IntelStep> KnownSteps(Unit enemy, int columns, bool seeCurrent, bool seeAll)
        {
            var list = new List<IntelStep>();
            int used = 0, index = 0;
            if (enemy != null)
                foreach (var q in enemy.queue)
                {
                    if (used >= columns || !(seeAll || (seeCurrent && index == 0))) break;
                    index++;
                    int ticks = Mathf.Min(q.Remaining, columns - used);
                    if (ticks <= 0) continue;
                    bool spell = q.Type == ActionType.Spell;
                    list.Add(new IntelStep
                    {
                        Known = true, Type = q.Type, Ticks = ticks,
                        Target = q.Type == ActionType.Attack ? q.Attack.TargetUnit : spell ? q.Spell.TargetUnit : null,
                        Spell = spell ? q.Spell.Def : null,
                        IsReaction = q.IsReaction, IsLost = q.IsLost,
                    });
                    used += ticks;
                }
            for (; used < columns; used++) list.Add(new IntelStep { Ticks = 1 });
            return list;
        }
    }
}
