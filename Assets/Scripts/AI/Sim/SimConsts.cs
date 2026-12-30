// AI/Sim/SimConsts.cs
// Foto dos números do GameTuning que o simulador usa (2026-12-06). Lida UMA vez na captura: o laço quente nunca chama
// Tuning.Get() (Resources.Load) nem lê o asset de novo. Só leitura depois de criada.

using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Constantes de regra copiadas do GameTuning/StatFormulas no momento da captura.</summary>
    public sealed class SimConsts
    {
        public int TicksPerRound, MaxQueueTicks;
        public int TicksMove, TicksUnarmed, TicksPowerStrikeExtra, TicksConcentrate, TicksWait, DexPointsPerTick;
        public int StaminaPowerStrike, StaminaAim, StaminaQuickStep;
        public int ConcentrateMana, BreatheStamina;
        public float PowerStrikeMult, FreeAimDamageMult, FreeAimHitBonus, AooDamageMult, AimDexMultiplier;
        public float CritDamageMul, DamageVariance;
        public int MinDamageFloor;
        public float DodgeFracCap, DodgeFracPerAGI, DodgeAgiPerMoveTile;
        public float SpellPotPerINT, SpellBaseMult, SpellValueMult, SpellTickDamageMult, SpellAreaMult, SpellRangeMult, SpellRangePerINT;
        public int DullRangePenalty; public float DullHitPenalty, DullManaFraction;
        public float SpellInterruptHpFraction;
        public int ReactCostDodge, ReactCostBlock, ReactCostCounter, ReactCostIntercept, ReactCostHitAgain, ReactCostDefault;
        public bool UnitsOverlapInAction, PassiveRegen, PushStandingInAction;
        public int MaxStepClimb;
        /// <summary>GameTuning.pushCrashDamagePerCell: batida por casa que faltava no empurrão sem Rajada (Dash, Bloquear, Explosão, Onda, Muralha).</summary>
        public int PushCrashPerCell;
        public float OneHandDamageMult, OffhandDamageMult;
        public int BaseAttackRange;
        /// <summary>HP (em %) abaixo do qual a fera recua: um Dash que afasta é fuga (AiDash).</summary>
        public int RetreatHpPct;
        public int ReactionStaminaReserve;
        /// <summary>Tuning de origem (só para quem precisa de algo raro; NUNCA no laço quente).</summary>
        public GameTuning Source;

        public static SimConsts From(GameTuning t)
        {
            if (t == null) t = Tuning.Get();
            var F = AttributeStats.Formulas ?? new StatFormulas();
            return new SimConsts
            {
                Source = t, RetreatHpPct = t.aiRetreatHpPct,
                TicksPerRound = Mathf.Max(1, t.ticksPerRound), MaxQueueTicks = t.maxQueueTicks,
                TicksMove = t.ticksMove, TicksUnarmed = t.ticksUnarmed, TicksPowerStrikeExtra = t.ticksPowerStrikeExtra,
                TicksConcentrate = t.ticksConcentrate, TicksWait = t.ticksWait, DexPointsPerTick = Mathf.Max(1, t.dexPointsPerTick),
                StaminaPowerStrike = t.staminaPowerStrike, StaminaAim = t.staminaAim, StaminaQuickStep = t.staminaQuickStep,
                ConcentrateMana = Mathf.Max(0, t.concentrateMana), BreatheStamina = Mathf.Max(0, t.breatheStamina),
                PowerStrikeMult = t.powerStrikeMult, FreeAimDamageMult = t.freeAimDamageMult, FreeAimHitBonus = t.freeAimHitBonus,
                AooDamageMult = t.aooDamageMult, AimDexMultiplier = t.aimDexMultiplier,
                CritDamageMul = F.critDamageMul, DamageVariance = F.damageVariance,
                MinDamageFloor = t.minDamageFloor,
                DodgeFracCap = t.dodgeFracCap, DodgeFracPerAGI = t.dodgeFracPerAGI, DodgeAgiPerMoveTile = t.dodgeAgiPerMoveTile,
                SpellPotPerINT = t.spellPotPerINT, SpellBaseMult = t.spellBaseMult, SpellValueMult = t.spellValueMult,
                SpellTickDamageMult = t.spellTickDamageMult, SpellAreaMult = t.spellAreaMult, SpellRangeMult = t.spellRangeMult,
                SpellRangePerINT = t.spellRangePerINT,
                DullRangePenalty = t.dullRangePenalty, DullHitPenalty = t.dullHitPenalty, DullManaFraction = t.dullManaFraction,
                SpellInterruptHpFraction = t.spellInterruptHpFraction,
                ReactCostDodge = t.reactCostDodge, ReactCostBlock = t.reactCostBlock, ReactCostCounter = t.reactCostCounter,
                ReactCostIntercept = t.reactCostIntercept, ReactCostHitAgain = t.reactCostTrueAim, ReactCostDefault = t.staminaReaction,
                UnitsOverlapInAction = t.unitsOverlapInAction, PassiveRegen = t.passiveRegen, PushStandingInAction = t.pushStandingInAction,
                MaxStepClimb = t.maxStepClimb, PushCrashPerCell = Mathf.Max(0, t.pushCrashDamagePerCell),
                OneHandDamageMult = t.oneHandDamageMult, OffhandDamageMult = t.offhandDamageMult,
                BaseAttackRange = t.baseAttackRange,
                ReactionStaminaReserve = Mathf.Max(0, t.aiReactionStaminaReserve),
            };
        }

        /// <summary>Espelho de Unit.ReactionCost (Unit.cs:468).</summary>
        public int ReactionCost(ReactionKind k)
        {
            switch (k)
            {
                case ReactionKind.HitAgain: return ReactCostHitAgain;
                case ReactionKind.Dodge: return ReactCostDodge;
                case ReactionKind.Block: return ReactCostBlock;
                case ReactionKind.CounterAttack: return ReactCostCounter;
                case ReactionKind.Intercept: return ReactCostIntercept;
                default: return ReactCostDefault;
            }
        }

    }
}
