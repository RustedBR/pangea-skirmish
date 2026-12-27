// AI/Sim/SimRules.cs
// Regras puras do simulador (2026-12-06): espelhos das fórmulas do jogo, sem tocar em Unit nem em BattleRng.
// Cada função cita o arquivo:linha que espelha. O golpe é resolvido em VALOR ESPERADO por enumeração exata dos ramos
// (crítico/acerto/erro × esquiva × variância), em inteiros: probabilidades ×10000 como o jogo (Roll10000) e dano em centi-HP.

using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Entrada de um golpe físico contra UM alvo (AttackResolver.Strike, AttackResolver.cs:277-536).</summary>
    public struct StrikeIn
    {
        public int Tiles;                 // tiles efetivos (EffectiveTiles) do alvo na forma
        public float PerTile;             // DamagePerTile × mult × poderoso × mira livre
        public int AimDmg, FuryDmg;       // +round(DEX×aimDexMultiplier), +round((STR+VIT)×Fúria)
        public int High;                  // patamares até o alvo, com sinal (HighGround.Levels)
        public float HitChance, CritChance;
        public bool ForceHit;             // Hit Again
        public bool NoRemoval;            // Curva / Hit Again: nenhuma esquiva tira tiles
        public bool Perfect;              // alvo com carga de Esquiva perfeita
        public int PerfectTiles;          // PerfectDodgeTilesFor
        public bool ReactDodge;           // dodgeReactTiles > 0
        public float DodgeFrac, DodgeChance;
        public float PhysReduction, Variance, CritMul;
        public int Fix, Block, Floor, Barrier;
        public bool BlockFlatOn;          // t.blockFlat > 0
    }

    /// <summary>Resultado esperado de um golpe (centi-HP e permilagens).</summary>
    public struct StrikeOut
    {
        public long ExpCenti;             // dano esperado na vida (já sem a barreira física)
        public double VarCenti2;          // variância do dano (centi²)
        public int PDamage;               // ‰ de causar dano > 0 (Last.Hit)
        public int PAbsorbAll;            // ‰ de Last.AbsorbedAll (bloqueio/barreira seguraram tudo)
        public int PAbsBlock;             // ‰ de Last.BlockedBy (só o Bloquear segurou tudo; a barreira não conta: RoundManager.cs:2598)
        public int PEscape;               // ‰ de Last.Missed (errou ou esquivou todos os tiles)
        public int PStruck;               // ‰ de o golpe acertar com dano antes da barreira (Espinhos)
        public int PNonMiss;              // ‰ de o golpe não errar (gasta a carga de Esquiva perfeita)
        public long ExpBarrierCenti;      // barreira física consumida esperada
        public long ExpFixUsedCenti;      // defesa fixa consumida esperada (2ª arma usa o resto)
        public long ExpBlockUsedCenti;    // bloqueio consumido esperado (DefensePool.block: a 2ª arma usa o resto)
    }

    public static class SimRules
    {
        // ------------------------------------------------------------------ ticks

        /// <summary>TickRules.DexShortened (BattleTypes.cs:466).</summary>
        public static int DexShortened(SimConsts c, int baseTicks, float dex) =>
            Mathf.Max(1, baseTicks - Mathf.FloorToInt(Mathf.Max(0f, dex) / c.DexPointsPerTick));

        /// <summary>TickRules.Duration(u, type, bonus, spell) (BattleTypes.cs:446) com a DEX da postura dada.</summary>
        public static int ActionTicks(SimConsts c, SimUnitInfo info, in PostureStats p, ActionType t, bool bonus, SpellDef s)
        {
            switch (t)
            {
                case ActionType.Attack: return info.AttackTicks + (bonus ? c.TicksPowerStrikeExtra : 0);
                case ActionType.Move: return Mathf.Max(1, c.TicksMove);
                case ActionType.Wait: return Mathf.Max(1, c.TicksWait);
                case ActionType.UseItem: return 1;
                case ActionType.Spell: return DexShortened(c, s != null ? Mathf.Max(1, s.ticksBase) : c.TicksConcentrate, p.DEX);
                default: return DexShortened(c, c.TicksConcentrate, p.DEX);   // Concentrar, Respirar
            }
        }

        /// <summary>TickRules.StaminaCost(ScheduledAction) (BattleTypes.cs:473), sem a parte de magia.</summary>
        public static int UpfrontStamina(SimConsts c, ActionType t, bool bonus, bool aimed)
        {
            int s = 0;
            if (t == ActionType.Attack && bonus) s += c.StaminaPowerStrike;
            if (t == ActionType.Attack && aimed) s += c.StaminaAim;
            if (t == ActionType.Move && bonus) s += c.StaminaQuickStep;
            return s;
        }

        // ------------------------------------------------------------------ magias

        /// <summary>SpellResolver.Amount (SpellResolver.cs:256).</summary>
        public static int SpellAmount(SimConsts c, SimUnitInfo i, in PostureStats p, SpellDef s)
        {
            float conduit = !s.IsPhysical ? i.ConduitMult : 1f;
            return Mathf.RoundToInt((s.baseAmount * c.SpellBaseMult + p.INT * c.SpellPotPerINT * s.potFactor) * conduit * c.SpellValueMult);
        }

        /// <summary>SpellResolver.IsFreeAim (SpellResolver.cs:302).</summary>
        public static bool IsFreeAim(SpellDef s, bool lockedOnUnit) =>
            s != null && !s.IsPhysical && !lockedOnUnit && s.range > 0
            && (s.effect == SpellEffect.Damage || s.effect == SpellEffect.Push || s.effect == SpellEffect.CancelMove);

        /// <summary>SpellResolver.AmountFor (SpellResolver.cs:310).</summary>
        public static int SpellAmountFor(SimConsts c, SimUnitInfo i, in PostureStats p, SpellDef s, bool lockedOnUnit)
        {
            int a = SpellAmount(c, i, p, s);
            return IsFreeAim(s, lockedOnUnit) ? Mathf.RoundToInt(a * c.FreeAimDamageMult) : a;
        }

        /// <summary>SpellResolver.AreaRadius (SpellResolver.cs:317).</summary>
        public static int AreaRadius(SimConsts c, SpellDef s) => s.area <= 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(s.area * c.SpellAreaMult));

        /// <summary>SpellResolver.Reach (SpellResolver.cs:323).</summary>
        public static int SpellReach(SimConsts c, SimUnit u, SimField f, SpellDef s)
        {
            if (s.effect == SpellEffect.Leap) return Mathf.Max(1, Mathf.RoundToInt(u.MoveStep(f) * s.multiplier));
            if (s.range <= 0) return s.range;
            int r = Mathf.RoundToInt(s.range * c.SpellRangeMult + u.S.INT * c.SpellRangePerINT) + u.Info.SpellRangeBonus + s.rangeCells;
            return u.IsDulled(c) ? Mathf.Max(1, r - c.DullRangePenalty) : Mathf.Max(1, r);
        }

        /// <summary>SpellResolver.ReachTo: o alcance até um corpo, com o terreno alto.</summary>
        public static int SpellReachTo(SimConsts c, SimUnit u, SimField f, SimTerrain t, SpellDef s, Vector2Int from, Vector2Int at, int fp) =>
            SpellResolver.UsesHeight(s) && t != null ? HighGround.Range(SpellReach(c, u, f, s), true, t.HighLevels(from, u.Fp, at, fp)) : SpellReach(c, u, f, s);

        /// <summary>SpellResolver.DurationTicks (SpellResolver.cs:293).</summary>
        public static int DurationTicks(SimConsts c, SpellDef s) => s == null ? 0 : Mathf.Max(0, s.durationRounds) * c.TicksPerRound;

        /// <summary>SpellResolver.TickDamage (SpellResolver.cs:298).</summary>
        public static int TickDamage(SimConsts c, SpellDef s) => Mathf.RoundToInt(s.tickDamage * c.SpellTickDamageMult * c.SpellValueMult);

        /// <summary>Os números da Muralha são os do jogo (SpellResolver.WallPiecesFor/WallHpFor/WallCrushFor).</summary>
        public static int WallPieces(float intel, SpellDef s) => SpellResolver.WallPiecesFor(Mathf.FloorToInt(intel), s.BoostLevel(SpellBoost.Pieces));
        public static int WallHp(float intel, SpellDef s) => SpellResolver.WallHpFor(Mathf.FloorToInt(intel), s.BoostLevel(SpellBoost.Power));
        public static int WallCrush(float intel) => SpellResolver.WallCrushFor(Mathf.FloorToInt(intel));

        /// <summary>Precisa do golpe de oportunidade ao começar (RoundManager.cs:722): toda magia NÃO física.</summary>
        public static bool ProvokesOnCast(SpellDef s) => s == null || !s.IsPhysical;

        // ------------------------------------------------------------------ geometria

        public static Vector2Int Center(Vector2Int a, int fp) => new Vector2Int(a.x + fp / 2, a.y + fp / 2);

        /// <summary>GridManager.FootprintGap (GridManager.cs:1179), Chebyshev.</summary>
        public static int Gap(Vector2Int a, int sA, Vector2Int b, int sB)
        {
            int h = Mathf.Max(0, Mathf.Max(a.x - (b.x + sB - 1), b.x - (a.x + sA - 1)));
            int v = Mathf.Max(0, Mathf.Max(a.y - (b.y + sB - 1), b.y - (a.y + sA - 1)));
            return h > v ? h : v;
        }

        public static bool Overlap(Vector2Int a, int sA, Vector2Int b, int sB) =>
            a.x < b.x + sB && b.x < a.x + sA && a.y < b.y + sB && b.y < a.y + sA;

        /// <summary>GridManager.FootprintPenetration (GridManager.cs:1153).</summary>
        public static int Penetration(Vector2Int a, int sA, Vector2Int b, int sB)
        {
            int ox = Mathf.Min(a.x + sA, b.x + sB) - Mathf.Max(a.x, b.x);
            int oy = Mathf.Min(a.y + sA, b.y + sB) - Mathf.Max(a.y, b.y);
            return (ox <= 0 || oy <= 0) ? 0 : Mathf.Min(ox, oy);
        }

        /// <summary>SpellResolver.TilesInArea (SpellResolver.cs:967).</summary>
        public static int TilesInArea(Vector2Int a, int fp, Vector2Int center, int r)
        {
            int x0 = Mathf.Max(a.x, center.x - r), x1 = Mathf.Min(a.x + fp - 1, center.x + r);
            int y0 = Mathf.Max(a.y, center.y - r), y1 = Mathf.Min(a.y + fp - 1, center.y + r);
            return (x1 < x0 || y1 < y0) ? 0 : (x1 - x0 + 1) * (y1 - y0 + 1);
        }

        /// <summary>AttackResolver.ClampAim (AttackResolver.cs:78) e SpellResolver.ClampToReach (SpellResolver.cs:912): mesmo passo inteiro.</summary>
        public static Vector2Int ClampToReach(Vector2Int from, int fp, int reach, Vector2Int c)
        {
            if (Gap(from, fp, c, 1) <= reach) return c;
            var cc = Center(from, fp);
            var d = c - cc;
            int steps = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            for (int i = steps; i >= 0; i--)
            {
                var q = new Vector2Int(cc.x + d.x * i / steps, cc.y + d.y * i / steps);
                if (Gap(from, fp, q, 1) <= reach) return q;
            }
            return cc;
        }

        /// <summary>AttackResolver.EffectiveTiles (AttackResolver.cs:230).</summary>
        public static int EffectiveTiles(int shapeTiles, int targetFp, int tiles)
        {
            int std = AttributeStats.DefaultFootprint;
            if (targetFp >= std || tiles <= 0) return tiles;
            int cap = Mathf.Max(1, shapeTiles);
            return Mathf.Min(cap, Mathf.CeilToInt(tiles * (std * std) / (float)(targetFp * targetFp)));
        }

        /// <summary>AttackResolver.Preview (AttackResolver.cs:206), por alvo: dano sem sorte.</summary>
        public static int PreviewDamage(SimConsts c, float perTile, bool freeAim, int tiles, int targetPhysDef, int levels = 0) =>
            Mathf.Max(c.MinDamageFloor, HighGround.Damage(Mathf.RoundToInt(perTile * (freeAim ? c.FreeAimDamageMult : 1f) * tiles), levels) - targetPhysDef);

        /// <summary>AttackResolver.PerfectDodgeTilesFor (AttackResolver.cs:256).</summary>
        public static int PerfectDodgeTiles(float agi, float dex, int tiles) =>
            tiles <= 0 ? 0 : Mathf.Clamp(Mathf.FloorToInt(agi + dex), 1, tiles);

        // ------------------------------------------------------------------ iniciativa

        /// <summary>
        /// ‰ de A ficar à frente de B numa rolagem d20 + mod (RoundManager.RollInitiative:2201, desempate por id:1691).
        /// Diferença de dois d20 tem distribuição triangular: #pares com d20a − d20b = k é 20 − |k| (de 400).
        /// </summary>
        public static int InitBeforePermille(int modA, int modB, bool aWinsTie)
        {
            int need = modB - modA;   // A vence se (d20a − d20b) > need, ou = need com desempate a favor
            int count = 0;
            for (int k = -19; k <= 19; k++)
                if (k > need || (k == need && aWinsTie)) count += 20 - (k < 0 ? -k : k);
            return count * 1000 / 400;
        }

        // ------------------------------------------------------------------ golpe esperado

        private static int P10k(float p) => Mathf.RoundToInt(Mathf.Clamp01(p) * 10000f);

        /// <summary>
        /// Valor esperado EXATO de um golpe físico num alvo (AttackResolver.Strike, AttackResolver.cs:388-470):
        /// crítico (Roll10000 &lt; crit), senão acerto (Roll10000 &lt; hit); tiles removidos NA ORDEM do código:
        /// Esquiva perfeita (AGI+DEX, sem sorteio) → reação Esquivar (fração da AGI) → esquiva natural pela AGI
        /// (crítico não se esquiva); dano = round(perTile×restantes) + mira + Fúria, com o terreno alto; variância uniforme ±round(raw×var)
        /// com redução física (RollGross, BattleTypes.cs:256); crítico ×critDamageMul; defesa fixa, Bloquear; piso;
        /// bloqueio total = 0; barreira física absorve antes da vida.
        /// </summary>
        public static StrikeOut ExpectHit(in StrikeIn s)
        {
            var o = new StrikeOut();
            if (s.Tiles <= 0) { o.PEscape = 1000; return o; }
            long pCrit = P10k(s.CritChance);
            long pHit = (10000 - pCrit) * P10k(s.HitChance);           // ×1e8
            long pMiss = (10000 - pCrit) * (10000 - P10k(s.HitChance));
            if (s.ForceHit) { pHit += pMiss; pMiss = 0; }
            const double Den = 1e12;   // res(1e8) × esquiva(1e4)
            double sumD = 0, sumD2 = 0, wDmg = 0, wAbs = 0, wAbsB = 0, wEsc = pMiss * 1e4, wBar = 0, wFix = 0, wBlk = 0, wStruck = 0;
            int frac10k = P10k(s.DodgeFrac);
            for (int r = 0; r < 2; r++)
            {
                bool crit = r == 0;
                long wRes = crit ? pCrit * 10000 : pHit;
                if (wRes == 0) continue;
                // ramos de remoção (peso ×1e4 cada)
                Span4 br = default;
                if (s.NoRemoval) br.Add(10000, 0);
                else if (s.Perfect) br.Add(10000, Mathf.Min(s.Tiles, s.PerfectTiles));
                else if (s.ReactDodge) DodgeTilesBranches(ref br, s.Tiles, s.DodgeFrac, frac10k, 10000);
                else if (!crit)
                {
                    int pd = P10k(s.DodgeChance);
                    if (pd > 0) DodgeTilesBranches(ref br, s.Tiles, s.DodgeFrac, frac10k, pd);
                    if (pd < 10000) br.Add(10000 - pd, 0);
                }
                else br.Add(10000, 0);
                for (int b = 0; b < br.N; b++)
                {
                    double w = (double)wRes * br.W(b);
                    if (w <= 0) continue;
                    int left = s.Tiles - Mathf.Min(br.T(b), s.Tiles);
                    if (left <= 0) { wEsc += w; continue; }
                    int raw = HighGround.Damage(Mathf.RoundToInt(s.PerTile * left) + s.AimDmg + s.FuryDmg, s.High);
                    int v = Mathf.RoundToInt(raw * s.Variance);
                    int nv = v > 0 ? 2 * v + 1 : 1;
                    double wv = w / nv;
                    for (int k = -v; k <= v; k++)
                    {
                        int gross = Mathf.Max(0, Mathf.RoundToInt((raw + (v > 0 ? k : 0)) * (1f - s.PhysReduction)));
                        if (crit) gross = Mathf.RoundToInt(gross * s.CritMul);
                        int before = gross;
                        int useFix = Mathf.Min(gross, s.Fix); gross -= useFix;
                        int useBlock = Mathf.Min(gross, s.Block); gross -= useBlock;
                        bool abs = (useBlock > 0 || s.BlockFlatOn) && gross == 0;
                        // RoundManager/AttackResolver.cs:466-469: só o bloqueio (antes da barreira) marca BlockedBy.
                        if (abs) wAbsB += wv;
                        wBlk += wv * useBlock;
                        int rolled = Mathf.Max(s.Floor, gross);
                        if (before == 0) rolled = 0;
                        if (gross == 0 && before > 0 && (useBlock > 0 || s.BlockFlatOn)) rolled = 0;
                        int bar = 0;
                        if (rolled > 0) wStruck += wv;
                        if (rolled > 0 && s.Barrier > 0) { bar = Mathf.Min(rolled, s.Barrier); rolled -= bar; if (rolled == 0) abs = true; }
                        sumD += wv * rolled; sumD2 += wv * (double)rolled * rolled;
                        if (rolled > 0) wDmg += wv;
                        if (abs) wAbs += wv;
                        wBar += wv * bar; wFix += wv * useFix;
                    }
                }
            }
            double mean = sumD / Den;
            o.ExpCenti = (long)System.Math.Round(mean * 100.0);
            double var = sumD2 / Den - mean * mean;
            o.VarCenti2 = var > 0 ? var * 10000.0 : 0;
            o.PDamage = (int)System.Math.Round(wDmg / Den * 1000.0);
            o.PStruck = (int)System.Math.Round(wStruck / Den * 1000.0);
            o.PAbsorbAll = (int)System.Math.Round(wAbs / Den * 1000.0);
            o.PAbsBlock = (int)System.Math.Round(wAbsB / Den * 1000.0);
            o.ExpBlockUsedCenti = (long)System.Math.Round(wBlk / Den * 100.0);
            o.PEscape = (int)System.Math.Round(wEsc / Den * 1000.0);
            o.PNonMiss = (int)System.Math.Round((1e12 - pMiss * 1e4) / Den * 1000.0);
            o.ExpBarrierCenti = (long)System.Math.Round(wBar / Den * 100.0);
            o.ExpFixUsedCenti = (long)System.Math.Round(wFix / Den * 100.0);
            return o;
        }

        /// <summary>AttackResolver.DodgeTilesFor (AttackResolver.cs:248) como ramos: 1 tile vira chance; senão fração (mín. 1).</summary>
        private static void DodgeTilesBranches(ref Span4 br, int tiles, float frac, int frac10k, int weight)
        {
            if (tiles <= 1)
            {
                br.Add(weight * frac10k / 10000, tiles);
                br.Add(weight - weight * frac10k / 10000, 0);
            }
            else br.Add(weight, Mathf.Clamp(Mathf.RoundToInt(tiles * frac), 1, tiles));
        }

        /// <summary>Até 4 ramos (peso ×1e4, tiles removidos) sem alocar.</summary>
        private struct Span4
        {
            private int _w0, _w1, _w2, _w3, _t0, _t1, _t2, _t3;
            public int N;
            public void Add(int w, int t)
            {
                switch (N) { case 0: _w0 = w; _t0 = t; break; case 1: _w1 = w; _t1 = t; break; case 2: _w2 = w; _t2 = t; break; default: _w3 = w; _t3 = t; break; }
                if (N < 4) N++;
            }
            public int W(int i) => i == 0 ? _w0 : i == 1 ? _w1 : i == 2 ? _w2 : _w3;
            public int T(int i) => i == 0 ? _t0 : i == 1 ? _t1 : i == 2 ? _t2 : _t3;
        }

        // ------------------------------------------------------------------ morte (aproximação normal)

        /// <summary>‰ de P(dano ≥ hp) com dano ~ Normal(média, var) (centi). Aproximação logística de Φ, inteira o bastante.</summary>
        public static int DeathPermille(long hpCentiStart, long expDmgCenti, double varCenti2)
        {
            if (hpCentiStart <= 0) return 1000;
            double sd = System.Math.Sqrt(System.Math.Max(0, varCenti2));
            double z = sd < 1e-6 ? (expDmgCenti >= hpCentiStart ? 50 : -50) : (expDmgCenti - hpCentiStart) / sd;
            double p = 1.0 / (1.0 + System.Math.Exp(-1.702 * z));
            return (int)System.Math.Round(p * 1000.0);
        }
    }
}
