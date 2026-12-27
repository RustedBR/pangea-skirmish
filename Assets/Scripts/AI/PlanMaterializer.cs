// AI/PlanMaterializer.cs
// SimPlan → UnitPlanWire (o que vai no envelope do round) e wire → rascunho travado (2026-12-06).
// CONTRATO (WP-A): assinaturas fixas. ToWire/Validate/ToDraft: WP-D (2026-12-06); ToLockedDraft: WP-A.

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public static class PlanMaterializer
    {
        /// <summary>
        /// Monta o wire do plano da fera: caminho, ataques, magias (incrementos/peças), sequência, concentrações,
        /// plannedAnchor, posture, defaultReaction, reactionMode, aiPlanned=true, hostAi=true. Descarta ações ilegais
        /// do fim (ticks/custos com a postura planejada aplicada, como Unit.BuildQueueFromPlan + RoundManager:704).
        /// </summary>
        public static UnitPlanWire ToWire(SimPlan p, Unit beast)
        {
            var start = beast != null ? beast.PlanStartAnchor : Vector2Int.zero;
            var w = new UnitPlanWire
            {
                unitId = p != null ? p.UnitId : (beast != null ? UnitRegistry.GetId(beast) : 0u),
                plannedAnchorX = start.x, plannedAnchorY = start.y,
                plannedBonusAnchorX = start.x, plannedBonusAnchorY = start.y,
                posture = p != null ? (int)p.Posture : 0,
                defaultReaction = p != null ? (int)p.DefaultReaction : 0,
                reactionMode = p != null ? (int)p.ReactionMode : 0,
                aiPlanned = true,
                hostAi = true,
            };
            if (p == null || beast == null) return w;
            var steps = new List<Step>(p.Count);
            for (int i = 0; i < p.Count; i++)
            {
                var a = p.Actions[i];
                var st = new Step { Type = a.Type, Bonus = a.Bonus, Aimed = a.Aimed, TargetId = a.TargetId, SpellId = a.SpellId, Boosts = a.Boosts };
                if (a.Type == ActionType.Spell) st.Def = SpellBoosts.Apply(SpellCatalog.Get(a.SpellId), a.Boosts);
                if (a.Type == ActionType.Move && !a.Bonus) st.Gaps = Mathf.Max(0, a.Ticks - Mathf.Max(1, TickRules.Duration(beast, ActionType.Move, false)));   // espremer: o que o SimPlan cobrou a mais
                if (a.Type == ActionType.Wait)
                {
                    int per = Mathf.Max(1, TickRules.Duration(beast, ActionType.Wait, false));
                    int n = Mathf.Max(1, ((a.WaitTicks > 0 ? a.WaitTicks : a.Ticks) + per - 1) / per);
                    for (int k = 0; k < n; k++) steps.Add(st);
                    continue;
                }
                steps.Add(st);
            }
            int keep = Project(steps, beast, (Posture)w.posture, out _);
            int stepIdx = 0;
            var at = start;
            for (int i = 0; i < p.Count && stepIdx < keep; i++)
            {
                var a = p.Actions[i];
                switch (a.Type)
                {
                    case ActionType.Move:
                        w.sequence.Add(new ScheduledWire { type = (int)ActionType.Move, index = w.pathX.Count });
                        w.pathX.Add(a.Dest.x); w.pathY.Add(a.Dest.y);
                        w.plannedMoveCount++;
                        at = a.Dest;
                        stepIdx++;
                        break;
                    case ActionType.Attack:
                    {
                        var tile = a.TargetTile;
                        if (a.Mode == AttackMode.Unit && a.TargetId != 0) { var tu = UnitRegistry.Get(a.TargetId); if (tu != null) tile = tu.anchor; }
                        w.sequence.Add(new ScheduledWire { type = (int)ActionType.Attack, index = w.attacks.Count, isBonus = a.Bonus, isAimed = a.Aimed });
                        w.attacks.Add(new AttackWire { mode = (int)a.Mode, targetUnitId = a.Mode == AttackMode.Unit ? a.TargetId : 0u, targetTileX = tile.x, targetTileY = tile.y, vertical = a.Vertical });
                        stepIdx++;
                        break;
                    }
                    case ActionType.Spell:
                    {
                        w.sequence.Add(new ScheduledWire { type = (int)ActionType.Spell, index = w.spells.Count });
                        w.spells.Add(new SpellWire
                        {
                            spellId = a.SpellId, boosts = a.Boosts, targetUnitId = a.TargetId,
                            targetTileX = a.TargetTile.x, targetTileY = a.TargetTile.y, pieces = RoundPlansWire.PackPieces(a.Pieces),
                        });
                        var def = steps[stepIdx].Def;
                        if (def != null && (def.effect == SpellEffect.Leap || def.effect == SpellEffect.Teleport)) at = a.Dest;   // onde o corpo para (DashRule)
                        stepIdx++;
                        break;
                    }
                    case ActionType.Concentrate:
                        w.sequence.Add(new ScheduledWire { type = (int)ActionType.Concentrate });
                        w.concentrations++;
                        stepIdx++;
                        break;
                    case ActionType.Breathe:
                        w.sequence.Add(new ScheduledWire { type = (int)ActionType.Breathe });
                        stepIdx++;
                        break;
                    default:
                    {
                        int per = Mathf.Max(1, TickRules.Duration(beast, ActionType.Wait, false));
                        int n = Mathf.Max(1, ((a.WaitTicks > 0 ? a.WaitTicks : a.Ticks) + per - 1) / per);
                        for (int k = 0; k < n && stepIdx < keep; k++) { w.sequence.Add(new ScheduledWire { type = (int)ActionType.Wait }); stepIdx++; }
                        break;
                    }
                }
            }
            w.plannedAnchorX = at.x; w.plannedAnchorY = at.y;
            w.plannedBonusAnchorX = at.x; w.plannedBonusAnchorY = at.y;
            int mana = 0;
            for (int i = 0; i < w.spells.Count; i++) { var d = SpellBoosts.Apply(SpellCatalog.Get(w.spells[i].spellId), w.spells[i].boosts); if (d != null) mana += d.ManaPart; }
            w.reservedMana = mana;
            return w;
        }

        /// <summary>Uma ação do plano para a projeção de legalidade (vale para SimPlan e para wire).</summary>
        private struct Step
        {
            public ActionType Type; public bool Bonus, Aimed; public uint TargetId; public string SpellId; public int Boosts; public SpellDef Def; public int Gaps;
        }

        /// <summary>
        /// Valores depois de SetPosture(planned) (Unit.cs:504) sobre uma CÓPIA dos atributos: máximos e atuais.
        /// </summary>
        public static AttributeStats PlannedStats(Unit u, Posture p, out int mana, out int sta, out int hp)
        {
            var a = u.stats;
            var s = new AttributeStats
            {
                STR = a.STR, VIT = a.VIT, DEX = a.DEX, AGI = a.AGI, INT = a.INT, WIS = a.WIS, Footprint = a.Footprint,
                WeaponDamage = a.WeaponDamage, ArmorPhys = a.ArmorPhys, ArmorMag = a.ArmorMag, OverWeight = a.OverWeight,
                AttackRange = a.AttackRange, strScalesDamage = a.strScalesDamage, dexScalesDamage = a.dexScalesDamage,
                ShapeTiles = a.ShapeTiles, ShapeCells = a.ShapeCells, AttackTicks = a.AttackTicks,
            };
            mana = u.currentMana; sta = u.currentStamina; hp = u.currentHP;
            if (p == u.posture) return s;
            int hp0 = s.MaxHP, mp0 = s.MaxMana, st0 = s.MaxStamina;
            PostureRules.Apply(s, u.posture, -1);
            PostureRules.Apply(s, p, +1);
            int hp1 = s.MaxHP, mp1 = s.MaxMana, st1 = s.MaxStamina;
            if (hp1 > hp0 && !u.IsDead) hp += hp1 - hp0;
            if (mp1 > mp0) mana += mp1 - mp0;
            if (st1 > st0) sta += st1 - st0;
            hp = Mathf.Min(hp, hp1); mana = Mathf.Min(mana, mp1); sta = Mathf.Min(sta, st1);
            return s;
        }

        /// <summary>
        /// Quantas ações (do começo) são legais: cada uma começa antes de maxQueueTicks (contando carriedTicks); Stamina
        /// dos bônus cobrada no começo do round; magia paga Mana/Stamina no tick em que começa; Concentrar/Respirar
        /// devolvem ao terminar; alvo de unidade precisa existir e estar vivo. Postura planejada aplicada antes de tudo.
        /// </summary>
        private static int Project(List<Step> steps, Unit u, Posture posture, out string why)
        {
            why = null;
            var T = Tuning.Get();
            var st = PlannedStats(u, posture, out int mana, out int sta, out _);
            int cap = T.maxQueueTicks;
            // 0) o que veio do round anterior paga e recebe antes (mesma conta de SimPlan.Begin)
            int carryCost = 0, carryGain = 0;
            if (u.carriedTicks > 0) foreach (var q in u.queue)
            {
                if (q.IsLost || q.IsReaction) continue;
                if (q.Type == ActionType.Spell && !q.Paid && q.Spell.Def is SpellDef cd) { mana = Mathf.Max(0, mana - cd.ManaPart); carryCost += cd.StaminaPart; }
                else if (q.Type == ActionType.Concentrate) mana = Mathf.Min(st.MaxMana, mana + st.ConcentrateMana);
                else if (q.Type == ActionType.Breathe) carryGain += Mathf.Max(0, T.breatheStamina);
            }
            // 1) ticks
            int keep = 0, t = u.carriedTicks;
            for (int i = 0; i < steps.Count; i++)
            {
                if (t >= cap) { why = $"ação {i} começa fora do round"; break; }
                t += StepTicks(steps[i], u, st);
                keep++;
            }
            // 2) recursos (repete até estabilizar: cortar a cauda só devolve Stamina dos bônus)
            for (int guard = 0; guard < 4; guard++)
            {
                int upfront = 0;
                for (int i = 0; i < keep; i++) upfront += Upfront(steps[i], T);
                int m = mana, s = sta - upfront;
                int legal = keep;
                if (s < 0 || (upfront > 0 && s < carryCost))
                {
                    // corta do fim até caber
                    int up = upfront; while (legal > 0 && (s < 0 || (up > 0 && s < carryCost))) { legal--; int x = Upfront(steps[legal], T); s += x; up -= x; }
                    why = why ?? "Stamina dos bônus";
                }
                s = Mathf.Min(st.MaxStamina, Mathf.Max(0, s - carryCost) + carryGain);
                for (int i = 0; i < legal; i++)
                {
                    var x = steps[i];
                    if ((x.Type == ActionType.Attack || x.Type == ActionType.Spell) && x.TargetId != 0)
                    {
                        var tu = UnitRegistry.Get(x.TargetId);
                        if (tu == null || tu.IsDead) { legal = i; why = why ?? $"alvo {x.TargetId} sumiu"; break; }
                    }
                    if (x.Type == ActionType.Spell)
                    {
                        if (x.Def == null) { legal = i; why = why ?? "magia desconhecida"; break; }
                        if (m < x.Def.ManaPart || s < x.Def.StaminaPart) { legal = i; why = why ?? $"sem recurso para {x.SpellId}"; break; }
                        m -= x.Def.ManaPart; s -= x.Def.StaminaPart;
                    }
                    else if (x.Type == ActionType.Concentrate) m = Mathf.Min(st.MaxMana, m + st.ConcentrateMana);
                    else if (x.Type == ActionType.Breathe) s = Mathf.Min(st.MaxStamina, s + Mathf.Max(0, T.breatheStamina));
                }
                if (legal == keep) break;
                keep = legal;
            }
            return keep;
        }

        private static int Upfront(Step x, GameTuning T)
        {
            int c = 0;
            if (x.Type == ActionType.Attack && x.Bonus) c += T.staminaPowerStrike;
            if (x.Type == ActionType.Attack && x.Aimed) c += T.staminaAim;
            if (x.Type == ActionType.Move && x.Bonus) c += T.staminaQuickStep;
            return c;
        }

        private static int StepTicks(Step x, Unit u, AttributeStats st)
        {
            switch (x.Type)
            {
                case ActionType.Spell: return TickRules.DexShortened(x.Def != null ? Mathf.Max(1, x.Def.ticksBase) : TickRules.BaseTicks(ActionType.Spell, false), st.DEX);
                case ActionType.Concentrate: case ActionType.Breathe: return TickRules.DexShortened(TickRules.BaseTicks(x.Type, false), st.DEX);
                default: return Mathf.Max(1, TickRules.Duration(u, x.Type, x.Bonus)) + (x.Type == ActionType.Move && !x.Bonus ? x.Gaps : 0);
            }
        }

        /// <summary>Onde o corpo fica depois de um Dash (DashRule) ou Passo do vento; <paramref name="from"/> se a magia não desloca.</summary>
        private static Vector2Int MoveSpellEnd(Unit beast, SpellDef def, Vector2Int from, Vector2Int aim)
        {
            if (def == null || beast == null || beast.stats == null) return from;
            if (def.effect == SpellEffect.Teleport) return aim;
            if (def.effect != SpellEffect.Leap) return from;
            return DashRule.Trace(from, aim, beast.stats.Footprint, SpellResolver.Reach(beast, def),
                                  new GameDashWorld(beast, null, beast.Grid, SpellField.Current)).End;
        }

        /// <summary>
        /// Confere um wire contra as regras reais (ticks e recursos com a postura planejada, índices das listas, alvos).
        /// Teste/depuração; em jogo ToWire já corta a cauda ilegal.
        /// </summary>
        public static bool Validate(UnitPlanWire w, Unit beast, out string why)
        {
            why = null;
            if (w == null || beast == null) { why = "sem wire/unidade"; return false; }
            if (!w.hostAi || !w.aiPlanned) { why = "wire sem hostAi/aiPlanned"; return false; }
            var steps = new List<Step>();
            var vpos = beast.PlanStartAnchor;
            if (w.sequence != null)
                foreach (var sq in w.sequence)
                {
                    var type = (ActionType)sq.type;
                    var st = new Step { Type = type, Bonus = sq.isBonus, Aimed = sq.isAimed };
                    switch (type)
                    {
                        case ActionType.Move:
                            if (sq.index < 0 || sq.index >= w.pathX.Count || sq.index >= w.pathY.Count) { why = "índice de andada"; return false; }
                            {
                                var vd = new Vector2Int(w.pathX[sq.index], w.pathY[sq.index]);
                                if (!sq.isBonus && beast.Grid != null && beast.stats.Footprint >= 2) st.Gaps = Mathf.Max(0, beast.Grid.MoveGaps(vpos, vd, beast.stats.Footprint, beast.EffectiveMoveStep));
                                vpos = vd;
                            }
                            break;
                        case ActionType.Attack:
                            if (sq.index < 0 || sq.index >= w.attacks.Count) { why = "índice de ataque"; return false; }
                            st.TargetId = w.attacks[sq.index].targetUnitId;
                            break;
                        case ActionType.Spell:
                        {
                            if (sq.index < 0 || sq.index >= w.spells.Count) { why = "índice de magia"; return false; }
                            var sw = w.spells[sq.index];
                            st.SpellId = sw.spellId; st.Boosts = sw.boosts; st.TargetId = sw.targetUnitId;
                            st.Def = SpellBoosts.Apply(SpellCatalog.Get(sw.spellId), sw.boosts);
                            if (beast.grimoire != null && beast.grimoire.Count > 0 && !beast.Knows(sw.spellId)) { why = $"{sw.spellId} fora do grimório"; return false; }
                            vpos = MoveSpellEnd(beast, st.Def, vpos, new Vector2Int(sw.targetTileX, sw.targetTileY));   // Dash/Passo do vento mudam de onde a próxima andada parte
                            break;
                        }
                    }
                    steps.Add(st);
                }
            int keep = Project(steps, beast, (Posture)w.posture, out why);
            if (keep < steps.Count) return false;
            why = null;
            return true;
        }

        /// <summary>
        /// Rascunho de PENSAMENTO (não travado) direto do SimPlan (ticks já com a postura do plano). Ids estáveis.
        /// RoundNum/Rev ficam para quem publica.
        /// </summary>
        public static PlanDraft ToDraft(SimPlan p, SimState s, bool locked)
        {
            var d = new PlanDraft { Source = DraftSource.AiThinking, Locked = locked };
            if (p == null) return d;
            d.UnitId = p.UnitId; d.Posture = p.Posture; d.DefaultReaction = p.DefaultReaction; d.Note = p.Note;
            int idx = s != null ? s.IndexOf(p.UnitId) : -1;
            var prev = Vector2Int.zero;
            if (idx >= 0)
            {
                var u = s.Units[idx];
                if (!d.AddCarried(UnitRegistry.Get(p.UnitId))) d.StartTick = u.CarriedTicks;
                prev = p.StartAnchor;   // depois da fila carregada (andada, Dash cortado pela regra, Passo do vento)
            }
            for (int i = 0; i < p.Count; i++)
            {
                var a = p.Actions[i];
                var b = new DraftBlock { Type = a.Type, Ticks = Mathf.Max(1, a.Ticks), Bonus = a.Bonus, Aimed = a.Aimed };
                switch (a.Type)
                {
                    case ActionType.Move:
                        b.Dest = a.Dest; b.Tiles = Mathf.Max(Mathf.Abs(a.Dest.x - prev.x), Mathf.Abs(a.Dest.y - prev.y)); prev = a.Dest;
                        break;
                    case ActionType.Attack:
                        b.Power = a.Bonus;
                        if (a.Mode == AttackMode.Unit && a.TargetId != 0) b.TargetUnitId = a.TargetId;
                        else { b.TargetTile = a.TargetTile; b.HasTargetTile = true; }
                        break;
                    case ActionType.Spell:
                        b.SpellId = a.SpellId; b.Boosts = a.Boosts;
                        b.Power = SpellBoosts.Level(a.Boosts, SpellBoost.Power) > 0;
                        if (a.TargetId != 0) b.TargetUnitId = a.TargetId; else { b.TargetTile = a.TargetTile; b.HasTargetTile = true; }
                        if (a.Def != null && (a.Def.effect == SpellEffect.Leap || a.Def.effect == SpellEffect.Teleport))
                        {
                            b.Dest = a.Dest; b.Tiles = Mathf.Max(Mathf.Abs(a.Dest.x - prev.x), Mathf.Abs(a.Dest.y - prev.y)); prev = a.Dest;
                        }
                        break;
                    case ActionType.Concentrate:
                        b.Amount = s != null ? s.Consts.ConcentrateMana : 0;
                        break;
                    case ActionType.Breathe:
                        b.Amount = s != null ? s.Consts.BreatheStamina : 0;
                        break;
                    case ActionType.Wait:
                        b.Ticks = Mathf.Max(1, a.WaitTicks > 0 ? a.WaitTicks : a.Ticks);
                        break;
                }
                d.Blocks.Add(b);
            }
            d.AssignIds();
            return d;
        }

        /// <summary>
        /// Rascunho TRAVADO (Source AiThinking, Locked=true) a partir do wire JÁ materializado: o que a Visão mostra
        /// como "decidido" bate com o que vai rodar. Ticks com a postura planejada aplicada a uma cópia dos atributos
        /// (como BuildQueueFromPlan). Não altera a unidade. RoundNum/Rev ficam para quem publica.
        /// </summary>
        public static PlanDraft ToLockedDraft(UnitPlanWire w, Unit beast)
        {
            var d = new PlanDraft { Source = DraftSource.AiThinking, Locked = true, ConfidencePct = 100 };
            if (w == null) return d;
            d.UnitId = w.unitId;
            d.Posture = (Posture)w.posture;
            d.DefaultReaction = (ReactionKind)w.defaultReaction;
            if (!d.AddCarried(beast)) d.StartTick = beast != null ? Mathf.Max(0, beast.carriedTicks) : 0;
            float dex = beast != null ? PlanDraft.PlannedDex(beast, d.Posture) : 1f;
            Vector2Int prev = beast != null ? beast.PlanStartAnchor : Vector2Int.zero;
            var T = Tuning.Get();
            if (w.sequence != null)
                foreach (var s in w.sequence)
                {
                    var type = (ActionType)s.type;
                    var b = new DraftBlock { Type = type, Bonus = s.isBonus, Aimed = s.isAimed, Carried = s.carried };
                    int full;
                    switch (type)
                    {
                        case ActionType.Move:
                            full = TickRules.Duration(beast, ActionType.Move, s.isBonus);
                            if (w.pathX != null && w.pathY != null && s.index >= 0 && s.index < w.pathX.Count && s.index < w.pathY.Count)
                            {
                                var dest = new Vector2Int(w.pathX[s.index], w.pathY[s.index]);
                                b.Dest = dest;
                                b.Tiles = Mathf.Max(Mathf.Abs(dest.x - prev.x), Mathf.Abs(dest.y - prev.y));
                                // Espremer: cada vão da rota soma 1 tick (como Validate e a fila real).
                                if (!s.isBonus && !s.carried && beast != null && beast.Grid != null && beast.stats.Footprint >= 2)
                                    full += Mathf.Max(0, beast.Grid.MoveGaps(prev, dest, beast.stats.Footprint, beast.EffectiveMoveStep));
                                prev = dest;
                            }
                            break;
                        case ActionType.Attack:
                            full = TickRules.Duration(beast, ActionType.Attack, s.isBonus);
                            b.Power = s.isBonus;
                            if (w.attacks != null && s.index >= 0 && s.index < w.attacks.Count)
                            {
                                var aw = w.attacks[s.index];
                                if ((AttackMode)aw.mode == AttackMode.Unit) b.TargetUnitId = aw.targetUnitId;
                                if ((AttackMode)aw.mode == AttackMode.Tile) { b.TargetTile = new Vector2Int(aw.targetTileX, aw.targetTileY); b.HasTargetTile = true; }
                            }
                            break;
                        case ActionType.Spell:
                        {
                            SpellDef def = null;
                            if (w.spells != null && s.index >= 0 && s.index < w.spells.Count)
                            {
                                var sw = w.spells[s.index];
                                b.SpellId = sw.spellId; b.Boosts = sw.boosts;
                                b.Power = SpellBoosts.Level(sw.boosts, SpellBoost.Power) > 0;
                                if (sw.targetUnitId != 0) b.TargetUnitId = sw.targetUnitId;
                                else { b.TargetTile = new Vector2Int(sw.targetTileX, sw.targetTileY); b.HasTargetTile = true; }
                                def = SpellBoosts.Apply(SpellCatalog.Get(sw.spellId), sw.boosts);
                                if (def != null && (def.effect == SpellEffect.Leap || def.effect == SpellEffect.Teleport))
                                {
                                    var mv = new Vector2Int(sw.targetTileX, sw.targetTileY);
                                    // Dash: o corpo para onde a DashRule manda (parede, degrau, Muralha), não no ponto mirado.
                                    if (def.effect == SpellEffect.Leap && beast != null && beast.stats != null)
                                        mv = DashRule.Trace(prev, mv, beast.stats.Footprint, SpellResolver.Reach(beast, def),
                                                            new GameDashWorld(beast, null, beast.Grid, SpellField.Current)).End;
                                    b.Dest = mv; b.Tiles = Mathf.Max(Mathf.Abs(mv.x - prev.x), Mathf.Abs(mv.y - prev.y)); prev = mv;
                                }
                            }
                            full = TickRules.DexShortened(def != null ? Mathf.Max(1, def.ticksBase) : TickRules.BaseTicks(ActionType.Spell, false), dex);
                            break;
                        }
                        case ActionType.Concentrate:
                            full = TickRules.DexShortened(TickRules.BaseTicks(type, false), dex);
                            b.Amount = beast != null && beast.stats != null ? beast.stats.ConcentrateMana : 0;
                            break;
                        case ActionType.Breathe:
                            full = TickRules.DexShortened(TickRules.BaseTicks(type, false), dex);
                            b.Amount = Mathf.Max(0, T.breatheStamina);
                            break;
                        case ActionType.Wait:
                            full = s.carried && s.carriedDuration > 0 ? s.carriedDuration : TickRules.Duration(beast, ActionType.Wait, false);
                            break;
                        default:
                            full = TickRules.Duration(beast, type, s.isBonus);
                            break;
                    }
                    b.Ticks = Mathf.Max(1, full - (s.carried ? s.carriedElapsed : 0));
                    d.Blocks.Add(b);
                }
            d.AssignIds();
            return d;
        }
    }
}
