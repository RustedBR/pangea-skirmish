// AI/Sim/SimUnit.cs
// Unidade em dados puros para o simulador da IA (2026-12-06).
//  • SimUnitInfo: o que NÃO muda durante a simulação (id, corpo, arma, grimório, atributos por postura). Compartilhado
//    entre todos os clones de um SimState (nunca alterar depois da captura).
//  • SimUnit: o que muda (posição, HP em centi-pontos, Mana, Stamina, estados, fila). Vive em arrays reaproveitados.
// HP é guardado ×100 (centi-HP) porque o simulador trabalha com VALOR ESPERADO; Mana e Stamina são inteiros exatos.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Números derivados de UMA postura (atributos já com a postura aplicada). Pré-calculados na captura.</summary>
    public struct PostureStats
    {
        public float STR, VIT, DEX, AGI, INT, WIS;
        public int MaxHp, MaxMana, MaxSta;
        public int PhysDef, MagDef;
        public float PhysReduction;
        public int AttackRange;          // stats.AttackRange (sem embotamento)
        public int WeaponReach;          // stats.WeaponReach (golpe de oportunidade)
        public float HitChance, Crit, DodgeChance;
        public int MoveStep;
        public float DamagePerTile;      // mão principal
        public float OffDamagePerTile;   // 2ª arma (0 = sem)
        public StrikeCurve Curve, OffCurve;   // curva de dano da mão principal e da 2ª arma
        public int IniMod;               // round(AGI·iniPerAGI) + round(DEX·iniPerDEX) (RoundManager.RollInitiative:2201)
        public int InterruptThreshold;   // SpellResolver.InterruptThreshold (SpellResolver.cs:347)
        public int BlockAmount;          // RoundManager.BlockAmount (RoundManager.cs:3185)
        public int DodgeMoveBase;        // 1 + ⌊AGI/dodgeAgiPerMoveTile⌋ − peso + LightFeet (RoundManager.DodgeMoveTiles:2764, sem o ×3)
        public float DodgeFrac;          // AttackResolver.DodgeFrac (AttackResolver.cs:241)
        public float CritChance;
        public int ConcentrateMana;
        public int StaRegenRound, ManaRegenRound;   // AttributeStats.StaminaPerRound/ManaPerRound (RoundEndEffects, RoundManager.cs:1806)
    }

    /// <summary>Forma de golpe de uma arma em 9 direções × (normal, girada): deslocamentos relativos à mira.</summary>
    public sealed class ShapeTable
    {
        public readonly Vector2Int[][] Offsets = new Vector2Int[18][];
        private static readonly Dictionary<WeaponDef, ShapeTable> _cache = new Dictionary<WeaponDef, ShapeTable>();
        private static ShapeTable _single;

        /// <summary>Índice da direção do golpe (AttackShape.Direction, BattleTypes.cs:629): 0..8, 4 = sem direção (vira "para cima").</summary>
        public static int DirIndex(Vector2Int fromCell, Vector2Int aim)
        {
            var d = AttackShape.Direction(fromCell, aim);
            return (d.x + 1) * 3 + (d.y + 1);
        }

        public Vector2Int[] For(Vector2Int fromCell, Vector2Int aim, bool vertical) =>
            Offsets[DirIndex(fromCell, aim) * 2 + (vertical ? 1 : 0)];

        /// <summary>Tabela da arma (cacheada por referência; null = golpe de 1 tile). Aloca só na 1ª vez.</summary>
        public static ShapeTable Of(WeaponDef w)
        {
            if (w == null) { if (_single == null) _single = Build(null); return _single; }
            if (_cache.TryGetValue(w, out var t)) return t;
            t = Build(w);
            _cache[w] = t;
            return t;
        }

        private static ShapeTable Build(WeaponDef w)
        {
            var t = new ShapeTable();
            var aim = new Vector2Int(100, 100);
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                int di = (dx + 1) * 3 + (dy + 1);
                var from = (dx == 0 && dy == 0) ? aim : aim - new Vector2Int(dx, dy) * 20;
                for (int v = 0; v < 2; v++)
                {
                    var cells = AttackShape.Cells(w, from, aim, v == 1);   // espelho exato (mesma função)
                    var arr = new Vector2Int[cells.Count];
                    for (int i = 0; i < cells.Count; i++) arr[i] = cells[i] - aim;
                    t.Offsets[di * 2 + v] = arr;
                }
            }
            return t;
        }

        /// <summary>Quantas células da forma (mirada em <paramref name="aim"/>) caem no corpo (AttackShape.TilesOn).</summary>
        public static int TilesOn(Vector2Int[] offs, Vector2Int aim, Vector2Int anchor, int fp)
        {
            int n = 0;
            for (int i = 0; i < offs.Length; i++)
            {
                int x = aim.x + offs[i].x - anchor.x, y = aim.y + offs[i].y - anchor.y;
                if (x >= 0 && y >= 0 && x < fp && y < fp) n++;
            }
            return n;
        }
    }

    /// <summary>Parte imutável de uma unidade simulada (compartilhada entre clones).</summary>
    public sealed class SimUnitInfo
    {
        public uint Id;
        public int Index;                 // posição em SimState.Units (ordem por Id)
        public string Name;
        public Team Team;                 // time visual (Compartilhar e pouso do Salto usam isto: SpellResolver.cs:366/800)
        public bool IsBeast;              // BeastAI.Controls
        public bool IsSmart;              // fera com aiTier > 0 (plano vem da busca)
        public int AiTier, AiRole;
        public int Fp;
        public WeaponDef Weapon, Offhand;
        public ShapeTable Shape, OffShape;
        public int ShapeTiles;            // stats.ShapeTiles (teto do EffectiveTiles)
        public int OffReach;              // baseAttackRange + off.range (AttackResolver.cs:125)
        public bool Melee;                // RoundManager.CanCounterWith (RoundManager.cs:2611)
        public int AttackTicks;           // TickRules.AttackTicks(arma, stats.AttackTicks)
        public float ConduitMult;         // arma.spellPowerMult (só magias não físicas)
        public int SpellRangeBonus;
        public bool FireResist, Dry, LightFeet, SharpCounter;
        public int OverWeight;
        /// <summary>Grimório (null = conhece tudo, como os jogadores).</summary>
        public string[] Grimoire;
        public bool Large;                // fera grande (AutoPickReaction, RoundManager.cs:3287)
        public SpellDef BestDamageSpell;  // política Conjurador: magia de dano mais barata que cabe na Mana máxima
        public readonly PostureStats[] P = new PostureStats[7];

        public bool Knows(string id)
        {
            if (Grimoire == null) return true;
            for (int i = 0; i < Grimoire.Length; i++) if (Grimoire[i] == id) return true;
            return false;
        }
    }

    /// <summary>Uma entrada da fila simulada (espelho de QueuedAction, BattleTypes.cs:397), por valor.</summary>
    public struct SimQueueItem
    {
        public ActionType Type;
        public Vector2Int Dest;
        public bool Bonus, Aimed;
        public Vector2Int BonusStep; public bool HasBonusStep;
        // ataque
        public AttackMode Mode; public int TargetIdx; public Vector2Int TargetTile; public bool Vertical; public bool Clamped;
        // magia
        public string SpellId; public SpellDef Def; public int Boosts; public List<Vector2Int> Pieces; public int WallAct, WallId, WallDir;
        public int Duration, Elapsed;
        public bool Paid, Interrupted, IsReaction, IsLost;
        public int DamageTaken;           // centi-HP recebido durante a conjuração (TakeDamage, Unit.cs:1618)
        public int PlanIndex;             // índice da ação no SimPlan (−1 = política/captura)
        public int Remaining => Mathf.Max(0, Duration - Elapsed);
    }

    /// <summary>Estado mutável de uma unidade simulada. Copiar com CopyFrom (sem alocar).</summary>
    public sealed class SimUnit
    {
        public const int QueueCap = 16;

        public SimUnitInfo Info;
        public Vector2Int Anchor;
        public Posture Posture;
        public int Hp;                    // centi-HP (×100)
        public int Mana, Sta;
        public int ReactionsLeft;
        public int CarriedTicks;
        public ReactionKind DefaultReaction;
        public BeastReactionMode ReactionMode;
        // Estados de magia (Unit.cs:549-596)
        public int FuryPotency, FuryCharges; public bool FuryBurn;   // furyReady (Unit.cs:549) é sempre inteiro 1..3
        public bool CurveReady; public int CurveCharges; public bool CurveRicochet;
        public int StoneSkinRounds, PhysBarrier, Thorns;
        public int MagicShieldRounds, MagicBarrier; public bool ShieldAbsorb;
        public int PerfectDodges, PerfectRounds, FlowDodgeBonus, FlowRounds;
        public int BurnTicks, BurnDmg, SoakRounds, HasteRounds, HasteStep;
        public int ForesightRounds, ForesightPlans, ForesightReactions;
        public Unit.RoundBuff FreshBuffs;   // entraram neste round: o fim dele não os gasta

        /// <summary>Espelho de Unit.EndRoundBuffs.</summary>
        public void EndRoundBuffs()
        {
            bool stone = StoneSkinRounds > 0, magic = MagicShieldRounds > 0, dodge = PerfectRounds > 0; var f = FreshBuffs;
            StoneSkinRounds = Unit.RoundsLeft(StoneSkinRounds, f, Unit.RoundBuff.Stone); MagicShieldRounds = Unit.RoundsLeft(MagicShieldRounds, f, Unit.RoundBuff.Magic); PerfectRounds = Unit.RoundsLeft(PerfectRounds, f, Unit.RoundBuff.Dodge);
            ForesightRounds = Unit.RoundsLeft(ForesightRounds, f, Unit.RoundBuff.Sight); if (ForesightRounds == 0) ForesightReactions = 0; SoakRounds = Unit.RoundsLeft(SoakRounds, f, Unit.RoundBuff.Soaked); FlowRounds = Unit.RoundsLeft(FlowRounds, f, Unit.RoundBuff.Flow);
            HasteRounds = Unit.RoundsLeft(HasteRounds, f, Unit.RoundBuff.Haste); if (HasteRounds == 0) HasteStep = 0;
            FreshBuffs = Unit.RoundBuff.None;
            if (stone && StoneSkinRounds == 0) { Thorns = 0; PhysBarrier = 0; }
            if (magic && MagicShieldRounds == 0) { ShieldAbsorb = false; MagicBarrier = 0; }
            if (dodge && PerfectRounds == 0) { PerfectDodges = 0; FlowDodgeBonus = 0; }
        }
        // Reações/tick (RoundManager)
        public int DodgeReactTiles, BlockFlat;
        public bool CounterInterrupted, PendingMove, MoveCancelled;
        public bool PendingLeap;          // Unit.pendingLeapThisTick
        /// <summary>Destino da andada que a unidade faz neste tick (Unit.pendingMoveDest): o empurrão o desloca.</summary>
        public Vector2Int PendingMoveDest;
        public int ProvokeImmuneTick;
        public int AutoDodgeExtra;
        public bool PerfectDodged;       // Unit.perfectDodged
        public int PendingAutoDodgeFrom;  // índice do atacante da esquiva perfeita pendente (−1 = nenhuma)
        // Cascata
        public int OwnTicks; public bool Released; public int InitRank;
        public int ProvokedTick = -1;     // _provokedThisTick (RoundManager.cs:2531): 1 provocação por tick
        // Acumuladores do round simulado (clonados junto: prefixos continuam certos)
        public int HpStart; public int AccTaken, AccDealt, AccHeal, AccAooTaken, AccFromBeasts, AccFromOpp, AccReactions;
        public long AccVar;               // variância do dano recebido (centi²)
        public int AccInterrupts, AccInterruptRisk, AccDelays, AccLostTicks;
        // Política (oponentes): ticks já enfileirados pela política neste round
        public int PolicyTicks; public bool PolicyDriven; public int PolicyArchetype;
        // Fila
        public readonly SimQueueItem[] Q = new SimQueueItem[QueueCap];
        public int QCount;

        public PostureStats S => Info.P[(int)Posture];
        public bool IsDead => Hp <= 0;
        public int Fp => Info.Fp;
        public int MaxHpCenti => S.MaxHp * 100;
        public int HpPoints => (Hp + 99) / 100;

        public void CopyFrom(SimUnit o)
        {
            Info = o.Info; Anchor = o.Anchor; Posture = o.Posture; Hp = o.Hp; Mana = o.Mana; Sta = o.Sta;
            ReactionsLeft = o.ReactionsLeft; CarriedTicks = o.CarriedTicks; DefaultReaction = o.DefaultReaction; ReactionMode = o.ReactionMode;
            FuryPotency = o.FuryPotency; FuryCharges = o.FuryCharges; FuryBurn = o.FuryBurn;
            CurveReady = o.CurveReady; CurveCharges = o.CurveCharges; CurveRicochet = o.CurveRicochet;
            StoneSkinRounds = o.StoneSkinRounds; PhysBarrier = o.PhysBarrier; Thorns = o.Thorns;
            MagicShieldRounds = o.MagicShieldRounds; MagicBarrier = o.MagicBarrier; ShieldAbsorb = o.ShieldAbsorb;
            PerfectDodges = o.PerfectDodges; PerfectRounds = o.PerfectRounds; FlowDodgeBonus = o.FlowDodgeBonus; FlowRounds = o.FlowRounds;
            BurnTicks = o.BurnTicks; BurnDmg = o.BurnDmg; SoakRounds = o.SoakRounds; HasteRounds = o.HasteRounds; HasteStep = o.HasteStep;
            ForesightRounds = o.ForesightRounds; ForesightPlans = o.ForesightPlans; ForesightReactions = o.ForesightReactions; FreshBuffs = o.FreshBuffs;
            DodgeReactTiles = o.DodgeReactTiles; BlockFlat = o.BlockFlat;
            CounterInterrupted = o.CounterInterrupted; PendingMove = o.PendingMove; MoveCancelled = o.MoveCancelled; PendingMoveDest = o.PendingMoveDest; PendingLeap = o.PendingLeap;
            ProvokeImmuneTick = o.ProvokeImmuneTick; AutoDodgeExtra = o.AutoDodgeExtra; PerfectDodged = o.PerfectDodged; PendingAutoDodgeFrom = o.PendingAutoDodgeFrom;
            OwnTicks = o.OwnTicks; Released = o.Released; InitRank = o.InitRank; ProvokedTick = o.ProvokedTick;
            HpStart = o.HpStart; AccTaken = o.AccTaken; AccDealt = o.AccDealt; AccHeal = o.AccHeal; AccAooTaken = o.AccAooTaken;
            AccFromBeasts = o.AccFromBeasts; AccFromOpp = o.AccFromOpp; AccReactions = o.AccReactions; AccVar = o.AccVar;
            AccInterrupts = o.AccInterrupts; AccInterruptRisk = o.AccInterruptRisk; AccDelays = o.AccDelays; AccLostTicks = o.AccLostTicks;
            PolicyTicks = o.PolicyTicks; PolicyDriven = o.PolicyDriven; PolicyArchetype = o.PolicyArchetype;
            QCount = o.QCount;
            Array.Copy(o.Q, Q, o.QCount);
        }

        // ---------------------------------------------------------------- regras de leitura (espelhos de Unit)

        /// <summary>Unit.IsDulled (Unit.cs:635).</summary>
        public bool IsDulled(SimConsts c)
        {
            int max = S.MaxMana;
            if (max <= 0) return false;
            return Mana < Mathf.CeilToInt(max * c.DullManaFraction);
        }

        /// <summary>Unit.EffectiveAttackRange (Unit.cs:646).</summary>
        public int AttackRange(SimConsts c) => IsDulled(c) ? Mathf.Max(1, S.AttackRange - c.DullRangePenalty) : S.AttackRange;

        /// <summary>Unit.OpportunityRange: só o alcance da arma (golpe de oportunidade).</summary>
        public int OppRange(SimConsts c)
        {
            int r = S.WeaponReach > 0 ? S.WeaponReach : S.AttackRange;
            return IsDulled(c) ? Mathf.Max(1, r - c.DullRangePenalty) : r;
        }

        /// <summary>Unit.RangeTo: alcance da arma até um corpo, com o terreno alto (HighGround). Info.Melee é a mesma pergunta de Unit.IsRanged.</summary>
        public int RangeTo(SimConsts c, SimTerrain t, SimUnit e) => RangeFrom(c, t, Anchor, e.Anchor, e.Fp);
        /// <summary>Unit.RangeTo, de uma posição projetada (busca da IA).</summary>
        public int RangeFrom(SimConsts c, SimTerrain t, Vector2Int from, Vector2Int at, int fp) => HighGround.Range(AttackRange(c), !Info.Melee, t != null ? t.HighLevels(from, Fp, at, fp) : 0);
        /// <summary>Unit.AimRangeTo: mira em célula.</summary>
        public int AimRangeFrom(SimConsts c, SimTerrain t, Vector2Int from, Vector2Int cell) => HighGround.Range(AttackRange(c), !Info.Melee, t != null ? t.AimLevels(from, Fp, cell) : 0);
        /// <summary>Unit.OpportunityRangeTo.</summary>
        public int OppRangeTo(SimConsts c, SimTerrain t, Vector2Int at, int fp) => HighGround.Range(OppRange(c), false, t != null ? t.HighLevels(Anchor, Fp, at, fp) : 0);

        /// <summary>Unit.EffectiveHitChance (Unit.cs:650): embotado −dullHitPenalty; no Vapor −10%.</summary>
        public float HitChance(SimConsts c, SimField f) =>
            Mathf.Clamp01(S.HitChance - (IsDulled(c) ? c.DullHitPenalty : 0f) - (f != null && f.InZone(Anchor, Fp, SpellEffect.ZoneSteam) ? 0.10f : 0f));

        /// <summary>Unit.EffectiveMoveStep (Unit.cs:599): Lama = 1; Encharcado −1; Fluxo +1; Pressa +3 por nível.</summary>
        public int MoveStep(SimField f)
        {
            if (f != null && f.InZone(Anchor, Fp, SpellEffect.ZoneMud)) return 1;
            return Mathf.Max(1, S.MoveStep - (SoakRounds > 0 ? 1 : 0) + (FlowRounds > 0 ? 1 : 0) + (HasteRounds > 0 ? HasteStep : 0));
        }

        /// <summary>RoundManager.DodgeMoveTiles (RoundManager.cs:2764): (1 + AGI/x − peso + LightFeet + Correnteza) × 3.</summary>
        public int DodgeMoveTiles() => Mathf.Max(1, S.DodgeMoveBase + (PerfectRounds > 0 ? FlowDodgeBonus : 0)) * 3;

        /// <summary>Unit.CanReact(k) (Unit.cs:485), com o custo da SimConsts. Esquiva perfeita tira o Esquivar.</summary>
        public bool CanReact(SimConsts c, ReactionKind k) =>
            !IsDead && ReactionsLeft > 0 && Sta >= c.ReactionCost(k) && !(k == ReactionKind.Dodge && PerfectDodges > 0);

        /// <summary>Unit.CanReact() (Unit.cs:482): tem Stamina para a reação mais barata.</summary>
        public bool CanReactAny(SimConsts c) => !IsDead && Sta >= Mathf.Min(c.ReactCostDodge, c.ReactCostBlock);

        public int QueueTicksRemaining()
        {
            int t = 0;
            for (int i = 0; i < QCount; i++) t += Q[i].Remaining;
            return t;
        }

        // ---------------------------------------------------------------- fila

        public void QInsert(int at, in SimQueueItem it)
        {
            if (QCount >= QueueCap) { QCount = QueueCap - 1; }   // nunca estoura (descarta a cauda; não acontece em planos de ≤ 8 ações)
            for (int i = QCount; i > at; i--) Q[i] = Q[i - 1];
            Q[at] = it; QCount++;
        }

        public void QAdd(in SimQueueItem it) { if (QCount < QueueCap) Q[QCount++] = it; }

        public void QRemoveAt(int at)
        {
            for (int i = at; i < QCount - 1; i++) Q[i] = Q[i + 1];
            QCount--;
        }

        public void QClear() => QCount = 0;

        /// <summary>Unit.ReactionPushQueue (Unit.cs:391): a ação em andamento recomeça do zero, ou entra 1 tick de espera.</summary>
        public void ReactionPush()
        {
            if (QCount > 0 && Q[0].Elapsed > 0) { Q[0].Elapsed = 0; return; }
            QInsert(0, new SimQueueItem { Type = ActionType.Wait, Duration = 1, IsReaction = true, TargetIdx = -1, PlanIndex = -1 });
        }

        /// <summary>Unit.DelayOneTick (Unit.cs:423): 1 tick perdido na frente da fila.</summary>
        public void DelayOneTick() =>
            QInsert(0, new SimQueueItem { Type = ActionType.Wait, Duration = 1, IsLost = true, TargetIdx = -1, PlanIndex = -1 });

        /// <summary>RoundManager.CutCurrentAction (RoundManager.cs:3308): tira a ação atual (e andadas seguidas); o resto vira tempo perdido.</summary>
        public void CutCurrentAction()
        {
            if (QCount == 0) return;
            var cut = Q[0];
            int lost = cut.Remaining;
            QRemoveAt(0);
            if (cut.Type == ActionType.Move)
                while (QCount > 0 && Q[0].Type == ActionType.Move) { lost += Q[0].Remaining; QRemoveAt(0); }
            if (lost > 0) QInsert(0, new SimQueueItem { Type = ActionType.Wait, Duration = lost, IsLost = true, TargetIdx = -1, PlanIndex = -1 });
        }

        /// <summary>Unit.SpendFury (Unit.cs:558).</summary>
        public void SpendFury() { if (FuryCharges > 0) FuryCharges--; else { FuryPotency = 0; FuryBurn = false; } }
        /// <summary>Unit.SpendCurve (Unit.cs:560).</summary>
        public void SpendCurve() { if (CurveCharges > 0) CurveCharges--; else { CurveReady = false; CurveRicochet = false; } }

        /// <summary>
        /// Espelho EXATO de Unit.SetPosture (Unit.cs:504): troca os atributos; ganho de máximo entra no atual
        /// (vida só se viva); depois corta no novo máximo. HP em centi-pontos (o ganho é ×100).
        /// </summary>
        public void ApplyPosture(Posture p)
        {
            if (p == Posture) return;
            var a = S; var b = Info.P[(int)p];
            Posture = p;
            if (b.MaxHp > a.MaxHp && !IsDead) Hp += (b.MaxHp - a.MaxHp) * 100;
            if (b.MaxMana > a.MaxMana) Mana += b.MaxMana - a.MaxMana;
            if (b.MaxSta > a.MaxSta) Sta += b.MaxSta - a.MaxSta;
            Hp = Mathf.Min(Hp, b.MaxHp * 100);
            Mana = Mathf.Min(Mana, b.MaxMana);
            Sta = Mathf.Min(Sta, b.MaxSta);
        }

        /// <summary>Unit.GainMana (Unit.cs:628).</summary>
        public void GainMana(int n) => Mana = Mathf.Clamp(Mana + n, 0, S.MaxMana);
        /// <summary>Unit.GainStamina (Unit.cs:291).</summary>
        public void GainStamina(int n) => Sta = Mathf.Clamp(Sta + n, 0, S.MaxSta);
    }
}
