// Net/PlanWire.cs
// DTOs serializáveis para transmissão de planos de round via rede (LockstepBattleSync).
// TargetUnit é substituído por uint targetUnitId para serialização JSON plana.
// Conversores: FromUnit / ApplyToUnit via UnitRegistry.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    [Serializable]
    public class AttackWire
    {
        /// <summary>AttackMode cast para int: 0=Auto, 1=Unit, 2=Tile</summary>
        public int mode;
        /// <summary>UnitRegistry id do alvo (mode==Unit); 0 = sem alvo.</summary>
        public uint targetUnitId;
        public int  targetTileX;
        public int  targetTileY;
        public bool vertical;
    }

    [Serializable]
    public class SpellWire
    {
        public string spellId;
        public int    boosts;
        public uint   targetUnitId;
        public int    targetTileX;
        public int    targetTileY;
        public List<int> pieces = new List<int>();   // Muralha: x,y,x,y...
        public int wallAct, wallId, wallDir;         // Muralha: formato ou uso, parede e lado
        public bool hasEnd; public int endX, endY;   // Dash e Passo do vento: onde o corpo para, se não é o ponto mirado (os vãos da andada seguinte contam dali)
    }

    [Serializable]
    public class ScheduledWire
    {
        /// <summary>ActionType cast para int.</summary>
        public int  type;
        public int  index;
        public bool isBonus;
        public bool isAimed;
        public int  bonusStepX;
        public int  bonusStepY;
        // Ação que veio do round anterior (2026-11-30)
        public bool carried;
        public int  carriedElapsed;
        public bool carriedPaid;
        public int  carriedPaidStamina;
        public int  carriedDuration;
    }

    [Serializable]
    public class UnitPlanWire
    {
        public uint   unitId;
        public int    plannedMoveCount;
        public int    plannedAnchorX;
        public int    plannedAnchorY;
        public int    plannedBonusAnchorX;
        public int    plannedBonusAnchorY;
        public bool   hasPlannedBonus;
        public int    concentrations;
        public int    reservedMana;
        public int    posture;            // GDD-020 §8.1 (Posture)
        public bool   aiPlanned;          // plano feito pela IA do host (dono caído): todas as máquinas zeram o dano registrado
        public int    defaultReaction;    // reação usada se o menu esgotar (ReactionKind)
        /// <summary>2026-12-06: plano da IA ESPERTA calculado no host (fera). A máquina que recebe marca
        /// Unit.hostPlanned só se BeastAI.IsSmartPlanned(u) valer lá. Envelopes antigos: false (JsonUtility).</summary>
        public bool   hostAi;
        /// <summary>2026-12-06: BeastReactionMode (int) da fera, junto do defaultReaction.</summary>
        public int    reactionMode;

        /// <summary>Caminho planejado (posições X serializado em paralelo a pathY).</summary>
        public List<int> pathX = new List<int>();
        public List<int> pathY = new List<int>();

        public List<AttackWire>    attacks  = new List<AttackWire>();
        public List<SpellWire>     spells   = new List<SpellWire>();
        public List<ScheduledWire> sequence = new List<ScheduledWire>();
        public List<string>        items    = new List<string>();   // poções planejadas (UseItem)

        // ---- Conversores -------------------------------------------------------

        /// <summary>Serializa o plano atual de uma unidade para transmissão.</summary>
        public static UnitPlanWire FromUnit(Unit u)
        {
            var w = new UnitPlanWire
            {
                unitId               = UnitRegistry.GetId(u),
                plannedMoveCount     = u.plannedMoveCount,
                plannedAnchorX       = u.plannedAnchor.x,
                plannedAnchorY       = u.plannedAnchor.y,
                plannedBonusAnchorX  = u.plannedBonusAnchor.x,
                plannedBonusAnchorY  = u.plannedBonusAnchor.y,
                hasPlannedBonus      = u.hasPlannedBonus,
                concentrations       = u.plannedConcentrations,
                reservedMana         = u.reservedMana,
                posture              = (int)u.plannedPosture,
                defaultReaction      = (int)u.defaultReaction,
                reactionMode         = (int)u.reactionMode,
            };

            foreach (var p in u.plannedPath)
            {
                w.pathX.Add(p.x);
                w.pathY.Add(p.y);
            }

            foreach (var atk in u.plannedAttacks)
            {
                w.attacks.Add(new AttackWire
                {
                    mode         = (int)atk.Mode,
                    targetUnitId = atk.TargetUnit != null ? UnitRegistry.GetId(atk.TargetUnit) : 0u,
                    targetTileX  = atk.TargetTile.x,
                    targetTileY  = atk.TargetTile.y,
                    vertical     = atk.Vertical,
                });
            }

            w.items.AddRange(u.plannedItems);
            foreach (var sp in u.plannedSpells)
            {
                w.spells.Add(new SpellWire
                {
                    spellId      = sp.SpellId,
                    boosts       = sp.Boosts,
                    targetUnitId = sp.TargetUnit != null ? UnitRegistry.GetId(sp.TargetUnit) : 0u,
                    targetTileX  = sp.TargetTile.x,
                    targetTileY  = sp.TargetTile.y,
                    pieces       = RoundPlansWire.PackPieces(sp.Pieces),
                    wallAct = sp.WallAct, wallId = sp.WallId, wallDir = sp.WallDir,
                    hasEnd = sp.PlanEnd.HasValue, endX = sp.PlanEnd.GetValueOrDefault().x, endY = sp.PlanEnd.GetValueOrDefault().y,
                });
            }

            foreach (var act in u.actionSequence)
            {
                w.sequence.Add(new ScheduledWire
                {
                    type       = (int)act.Type,
                    index      = act.Index,
                    isBonus    = act.IsBonus,
                    isAimed    = act.IsAimed,
                    bonusStepX = act.BonusStep.x,
                    bonusStepY = act.BonusStep.y,
                    carried            = act.Carried,
                    carriedElapsed     = act.CarriedElapsed,
                    carriedPaid        = act.CarriedPaid,
                    carriedPaidStamina = act.CarriedPaidStamina,
                    carriedDuration    = act.CarriedDuration,
                });
            }

            return w;
        }

        /// <summary>Aplica o plano serializado a uma unidade local (via UnitRegistry).</summary>
        public static void ApplyToUnit(UnitPlanWire w, Unit u)
        {
            if (u == null) return;
            // GDD-014: unidade ocupada mantém a fila comprometida (carry-over). Toda máquina
            // calcula IsBusy igual (mesma simulação), então ignorar aqui é determinístico.
            // (2026-11-14) ocupada também planeja: o plano novo entra DEPOIS da fila que veio do round anterior.
            if (!u.CanPlanThisRound) return;

            u.plannedMoveCount     = w.plannedMoveCount;
            u.plannedAnchor        = new Vector2Int(w.plannedAnchorX, w.plannedAnchorY);
            u.plannedBonusAnchor   = new Vector2Int(w.plannedBonusAnchorX, w.plannedBonusAnchorY);
            u.hasPlannedBonus      = w.hasPlannedBonus;
            u.plannedConcentrations = w.concentrations;
            u.reservedMana         = w.reservedMana;
            u.plannedPosture       = (Posture)w.posture;
            u.defaultReaction      = (ReactionKind)w.defaultReaction;
            u.reactionMode         = (BeastReactionMode)w.reactionMode;

            u.plannedPath.Clear();
            int n = Mathf.Min(w.pathX.Count, w.pathY.Count);
            for (int i = 0; i < n; i++)
                u.plannedPath.Add(new Vector2Int(w.pathX[i], w.pathY[i]));

            u.plannedAttacks.Clear();
            foreach (var aw in w.attacks)
            {
                Unit target = aw.targetUnitId != 0 ? UnitRegistry.Get(aw.targetUnitId) : null;
                u.plannedAttacks.Add(new PlannedAttack
                {
                    Mode       = (AttackMode)aw.mode,
                    TargetUnit = target,
                    TargetTile = new Vector2Int(aw.targetTileX, aw.targetTileY),
                    Vertical   = aw.vertical,
                });
            }

            u.plannedSpells.Clear();
            u.plannedItems.Clear();
            if (w.items != null) u.plannedItems.AddRange(w.items);
            if (w.spells != null)
                foreach (var sw in w.spells)
                    u.plannedSpells.Add(new PlannedSpell
                    {
                        SpellId    = sw.spellId,
                        Boosts     = sw.boosts,
                        TargetUnit = sw.targetUnitId != 0 ? UnitRegistry.Get(sw.targetUnitId) : null,
                        TargetTile = new Vector2Int(sw.targetTileX, sw.targetTileY),
                        Pieces     = RoundPlansWire.UnpackPieces(sw.pieces),
                        WallAct = sw.wallAct, WallId = sw.wallId, WallDir = sw.wallDir,
                        PlanEnd = sw.hasEnd ? new Vector2Int(sw.endX, sw.endY) : (Vector2Int?)null,
                    });

            u.actionSequence.Clear();
            foreach (var seq in w.sequence)
            {
                u.actionSequence.Add(new ScheduledAction
                {
                    Type      = (ActionType)seq.type,
                    Index     = seq.index,
                    IsBonus   = seq.isBonus,
                    IsAimed   = seq.isAimed,
                    BonusStep = new Vector2Int(seq.bonusStepX, seq.bonusStepY),
                    Carried            = seq.carried,
                    CarriedElapsed     = seq.carriedElapsed,
                    CarriedPaid        = seq.carriedPaid,
                    CarriedPaidStamina = seq.carriedPaidStamina,
                    CarriedDuration    = seq.carriedDuration,
                });
            }
            u.RefreshSqueeze();   // os vãos não vão pela rede: cada máquina deriva o mesmo valor do plano e do mapa
        }
    }

    [Serializable]
    public class RoundPlansWire
    {
        public int roundSeed;
        /// <summary>Número do round (definido pelo host). O cliente sincroniza seu contador
        /// local com este valor — sem isso, o cliente nunca incrementava _currentRound
        /// (só o host faz isso em BroadcastRound), então o cliente sempre reportava
        /// "round 0" e o hash dele nunca caía no mesmo "balde" do round real do host.</summary>
        public int roundNum;
        public List<UnitPlanWire> plans = new List<UnitPlanWire>();

        internal static List<int> PackPieces(List<Vector2Int> p)
        {
            var l = new List<int>();
            if (p != null) foreach (var c in p) { l.Add(c.x); l.Add(c.y); }
            return l;
        }
        internal static List<Vector2Int> UnpackPieces(List<int> l)
        {
            if (l == null || l.Count < 2) return null;
            var p = new List<Vector2Int>();
            for (int i = 0; i + 1 < l.Count; i += 2) p.Add(new Vector2Int(l[i], l[i + 1]));
            return p;
        }
    }
}
