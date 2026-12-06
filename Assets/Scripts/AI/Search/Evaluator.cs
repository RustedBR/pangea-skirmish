// AI/Search/Evaluator.cs
// Nota INTEIRA do TIME das feras para um round simulado (2026-12-06), em centi-pontos, pesos do GameTuning.
// SOBREVIVÊNCIA PRIMEIRO (×aiSurvivalMulPct): dano recebido (pesa mais em quem já está ferido), morte de QUALQUER
// fera do time (aliada = própria), cura útil. Depois ATAQUE: dano nos hostis × prioridade (vida baixa, conjurador),
// chance de abate, bônus de foco até o limiar de morte (excesso não conta). TEMPO: diferença de fração de vida entre
// os times no fim do round — sem isso a fera "tartaruga" (só se defende) parece boa. RECURSOS: Mana/Stamina até a
// meta do papel (retorno decrescente acima), embotado é ruim. POSIÇÃO/FORMAÇÃO (desempates pequenos): conjuradora
// fora do corpo a corpo, frente na frente, flanco, recuo com HP baixo só quando de fato saiu do alcance, linha de tiro
// de aliada, área de aliada. ESTILO (DECISIONS): magia física +, buff COMPARTILHADO com aliadas perto +, magia que
// ignora defesa +, dano que só escala com INT − (a menos que o dano simulado pague), Neutra −.
//
// σ (desvio) da morte: a simulação acumula a variância do dano de cada golpe (±variância do RollGross, crítico,
// ramos de esquiva — SimRules.ExpectHit); P(morte) = P(dano ≥ HP) com o dano deslocado por k·σ, k = aversão ao risco
// do tier (aiRiskAversionPctByTier/100).

using UnityEngine;

namespace PangeaSkirmish
{
    public sealed class Evaluator
    {
        private SimState _s;
        private AiConfig _cfg;
        private GameTuning _t;
        private TeamBlackboard _bb;
        private OpponentModel _opp;
        private long[] _tmpHp = new long[0];

        // pesos (cópia, sem ler o asset no laço quente)
        private int wDeath, wHp, survMul, wDmg, wKill, wFocus, wTempo, wMana, wSta, wDull, wForm, wFlank, wControl;
        private int wShared, wIgnore, wPhys, wHeal, pIntScaling, pNeutral, wSwap, retreatPct;

        public void Setup(SimState s, AiConfig cfg, TeamBlackboard bb, OpponentModel opp)
        {
            _s = s; _cfg = cfg; _bb = bb; _opp = opp;
            _t = cfg.T ?? Tuning.Get();
            var t = _t;
            wDeath = t.aiWDeath; wHp = t.aiWHpPerPt; survMul = t.aiSurvivalMulPct; wDmg = t.aiWDmgPerPt; wKill = t.aiWKill;
            wFocus = t.aiWFocus; wTempo = t.aiWTempo; wMana = t.aiWManaPt; wSta = t.aiWStaPt; wDull = t.aiWDull;
            wForm = t.aiWFormation; wFlank = t.aiWFlank; wControl = t.aiWControl; wShared = t.aiWSharedBuff; wIgnore = t.aiWIgnoreDefense;
            wPhys = t.aiWPhysicalSpell; wHeal = t.aiWHealPt; pIntScaling = t.aiPenaltyIntScaling; pNeutral = t.aiPenaltyNeutralPosture;
            wSwap = t.aiWPostureSwap; retreatPct = t.aiRetreatHpPct;
        }

        /// <summary>‰ de morte com o dano deslocado por k·σ (k = aversão a risco do tier).</summary>
        public int DeathAdjusted(long hpStart, long net, long var)
        {
            if (hpStart <= 0) return 1000;
            double sd = System.Math.Sqrt(System.Math.Max(0, (double)var));
            long shifted = net + (long)(sd * _cfg.RiskAversionPct / 100.0);
            return SimRules.DeathPermille(hpStart, shifted, var);
        }

        /// <summary>‰ de morte de <paramref name="i"/> no resultado (com o deslocamento de risco).</summary>
        public int DeathOf(SimOutcome o, int i)
        {
            long net = o.HpStart[i] - o.HpEnd[i];
            int adj = DeathAdjusted(o.HpStart[i], Mathf.Max(0, (int)Mathf.Min(net, int.MaxValue)), o.DmgVar[i]);
            return (int)Mathf.Max(adj, (int)o.DeathPermille[i]);
        }

        /// <summary>
        /// Nota do time do ponto de vista de <paramref name="self"/> (índice da fera cuja busca chamou), para o resultado
        /// <paramref name="o"/> (média das ordens). Não inclui o estilo do plano (ver <see cref="PlanStyle"/>).
        /// </summary>
        public long Score(SimOutcome o, int self)
        {
            var s = _s; var c = s.Consts;
            long surv = 0, off = 0, res = 0;
            long allyFrac = 0, hostFrac = 0; int nAlly = 0, nHost = 0;
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                long hpStart = o.HpStart[i];
                if (hpStart <= 0) continue;
                long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
                long hpEnd = o.HpEnd[i];
                if (!s.Shared.Hostile(self, i))
                {
                    // ---- sobrevivência (aliada = própria)
                    long taken = o.DmgTaken[i];
                    long missingPm = Mathf.Clamp((int)((maxC - hpStart) * 1000 / maxC), 0, 1000);
                    surv -= wHp * taken / 100 * (1000 + missingPm) / 1000;
                    long useful = System.Math.Min(o.Heal[i], System.Math.Max(0, maxC - hpStart + taken));
                    surv += (long)wHeal * useful / 100;
                    surv -= (long)wDeath * DeathOf(o, i) / 1000;
                    // ---- recursos (só feras do time)
                    if (u.Info.IsBeast)
                    {
                        int mt = CandidateGen.ManaTarget(u), st = CandidateGen.StaTarget(u, c);
                        long m = o.ManaEnd[i], sta = o.StaEnd[i];
                        res += wMana * System.Math.Min(m, mt) + wMana * System.Math.Max(0, m - mt) / 3;
                        res += wSta * System.Math.Min(sta, st) + wSta * System.Math.Max(0, sta - st) / 3;
                        if (u.S.MaxMana > 0 && m < Mathf.CeilToInt(u.S.MaxMana * c.DullManaFraction)) res -= wDull;
                        // interrupção / oportunidade sofridas (o dano já está em DmgTaken)
                        res -= o.Interrupts[i] * wControl * 3 / 1000 + o.AooTaken[i] * wControl / 1000 + o.Delays[i] * wControl / 2000;
                    }
                    allyFrac += System.Math.Max(0, hpEnd) * 1000 / maxC; nAlly++;
                }
                else
                {
                    // ---- ataque: dano das feras (excesso além da vida não conta) × prioridade
                    long dealt = System.Math.Min(o.DmgFromBeasts[i], hpStart);
                    long prio = 1000 + (1000 - hpStart * 1000 / maxC) / 2;
                    if (u.Info.BestDamageSpell != null && u.S.INT >= u.S.STR) prio += 200;
                    off += wDmg * dealt / 100 * prio / 1000;
                    off += (long)wKill * o.DeathPermille[i] / 1000;
                    if (i == _bb.FocusTarget)
                    {
                        // foco até o limiar de morte: o que as outras feras já põem conta como comprometido
                        long others = System.Math.Max(0, _bb.DamageCommitted.Length > i ? _bb.DamageCommitted[i] - dealt : 0);
                        long room = System.Math.Max(0, hpStart - others);
                        off += wFocus * System.Math.Min(dealt, room) / 100;
                    }
                    hostFrac += System.Math.Max(0, hpEnd) * 1000 / maxC; nHost++;
                }
            }
            long tempo = 0;
            if (nAlly > 0 && nHost > 0) tempo = (long)wTempo * (allyFrac / nAlly - hostFrac / nHost) / 10;
            long score = surv * survMul / 100 + off + res + tempo + Position(o, self);
            return score;
        }

        /// <summary>Formação e posição da fera <paramref name="self"/> no fim (desempates pequenos).</summary>
        private long Position(SimOutcome o, int self)
        {
            var s = _s; var u = s.Units[self]; var c = s.Consts;
            if (o.HpEnd[self] <= 0) return 0;
            var end = o.EndAnchor[self];
            var role = CandidateGen.RoleOf(u.Info);
            long v = 0;
            int nearGap = int.MaxValue, nearIdx = -1;
            bool inMelee = false;
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (o.HpEnd[i] <= 0 || !s.Shared.Hostile(self, i)) continue;
                var ea = o.EndAnchor[i];
                int g = SimRules.Gap(end, u.Fp, ea, e.Fp);
                if (g < nearGap) { nearGap = g; nearIdx = i; }
                if (e.Info.Melee && g <= e.AttackRange(c)) inMelee = true;
            }
            if (nearIdx < 0) return 0;
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            bool low = o.HpEnd[self] * 100 < maxC * retreatPct;
            if (role == BeastRole.Caster || role == BeastRole.Support)
            {
                if (inMelee) v -= wForm * 2;
                else if (u.Info.BestDamageSpell != null && nearGap <= SimRules.SpellReach(c, u, s.Field, u.Info.BestDamageSpell) + 2) v += wForm;
            }
            else
            {
                if (nearGap <= u.AttackRange(c)) v += wForm;
                // na frente das conjuradoras: mais perto da ameaça que elas
                if (_bb.HasThreats)
                {
                    int mine = Cheb(SimRules.Center(end, u.Fp), _bb.ThreatCentroid), theirs = Cheb(_bb.CasterCentroid, _bb.ThreatCentroid);
                    if (mine < theirs) v += wForm / 2;
                }
                // flanco: outra fera colada no mesmo hostil, de outro octante
                if (nearGap <= 1)
                {
                    var ec = SimRules.Center(o.EndAnchor[nearIdx], s.Units[nearIdx].Fp);
                    var myDir = AttackShape.Direction(ec, SimRules.Center(end, u.Fp));
                    for (int j = 0; j < s.Count; j++)
                    {
                        if (j == self || o.HpEnd[j] <= 0 || !s.Units[j].Info.IsBeast || s.Shared.Hostile(self, j)) continue;
                        if (SimRules.Gap(o.EndAnchor[j], s.Units[j].Fp, o.EndAnchor[nearIdx], s.Units[nearIdx].Fp) > 1) continue;
                        if (AttackShape.Direction(ec, SimRules.Center(o.EndAnchor[j], s.Units[j].Fp)) != myDir) { v += wFlank; break; }
                    }
                }
            }
            // recuo com HP baixo: só vale se saiu MESMO do alcance (limite de 3 células)
            if (low && !inMelee) v += wForm * Mathf.Min(3, Mathf.Max(0, nearGap - 1));
            // área perigosa / linha de tiro de aliada
            if (_bb.HazardAt(self, end, u.Fp, TeamBlackboard.Forever - 1) > 0) v -= wControl * 3;
            if (_bb.OnAllyLane(self, end, u.Fp, 0, TeamBlackboard.Forever)) v -= wForm / 2;
            // olhar 2 rounds (tier ≥ 4): ameaça estática na âncora final
            if (_cfg.LookaheadRounds >= 2) v -= (long)_opp.Threat(self, end, u.Fp) * wHp / 4;
            return v;
        }

        private static int Cheb(Vector2Int a, Vector2Int b) => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

        /// <summary>
        /// Termos do PLANO (independentes da ordem de iniciativa): postura, estilo de magia (DECISIONS), buff
        /// compartilhado com quem de fato recebe, desperdício de Concentrar, plano parado com inimigo perto.
        /// </summary>
        public long PlanStyle(SimPlan p, int self)
        {
            var s = _s; var u = s.Units[self]; var c = s.Consts;
            long v = 0;
            if (p.Posture == Posture.Neutral) v -= pNeutral;
            if (p.Posture != u.Posture) v -= wSwap;
            Vector2Int at = p.Count > 0 ? StartAnchor(u) : u.Anchor;
            bool acts = false; int concentrates = 0;
            int manaT = CandidateGen.ManaTarget(u);
            int mana = 0; SimPlan.PostureValues(u, p.Posture, out mana, out _, out _);
            for (int k = 0; k < p.Count; k++)
            {
                var a = p.Actions[k];
                switch (a.Type)
                {
                    case ActionType.Move: at = a.Dest; break;
                    case ActionType.Attack: acts = true; break;
                    case ActionType.Concentrate:
                        concentrates++;
                        if (mana >= manaT) v -= wDull / 2;   // Concentrar com a Mana já na meta: tempo jogado fora
                        mana += c.ConcentrateMana;
                        break;
                    case ActionType.Spell:
                    {
                        var d = a.Def;
                        if (d == null) break;
                        mana -= d.ManaPart;
                        if (d.IsPhysical) v += wPhys;
                        if (CandidateGen.IgnoresDefense(d)) v += wIgnore;
                        if (CandidateGen.IsIntScalingDamage(d)) v -= pIntScaling;
                        int share = d.BoostLevel(SpellBoost.Share);
                        if (share > 0)
                        {
                            int recv = 0;
                            for (int j = 0; j < s.Count; j++)
                            {
                                var al = s.Units[j];
                                if (j == self || al.IsDead || al.Info.Team != u.Info.Team) continue;
                                // 2026-12-06: compromisso da PRÓPRIA fera (passada anterior) não tira receptor
                                if (SimRules.Gap(at, u.Fp, al.Anchor, al.Fp) <= share
                                    && !_bb.BuffCommittedByOther(j, self, d.effect)) recv++;
                            }
                            v += recv > 0 ? (long)wShared * recv : -wShared;
                        }
                        if (SpellResolver.IsPrep(d.effect))
                        {
                            // valor do buff que sobra para o próximo round (a simulação só vê o round atual)
                            int threat = _opp.Threat(self, at, u.Fp);
                            if (threat > 0 && (d.effect == SpellEffect.PrepStoneSkin || d.effect == SpellEffect.PrepMagicShield))
                                v += (long)wHp * Mathf.Min(threat, Mathf.RoundToInt((u.S.STR + u.S.VIT) * d.multiplier)) / 3;
                            if (d.effect == SpellEffect.PrepFlow && threat > 0) v += wHp * 2;
                            if (d.effect == SpellEffect.PrepFury && !HasLaterAttack(p, k)) v += wDmg * 2;
                        }
                        if (d.effect == SpellEffect.Foresight) v += wControl * 3;
                        if (d.effect == SpellEffect.ZoneMud || d.effect == SpellEffect.ZoneSteam || d.effect == SpellEffect.ZoneSandstorm) v += wControl;
                        if (d.effect == SpellEffect.Damage || d.effect == SpellEffect.Push || d.effect == SpellEffect.CancelMove || d.effect == SpellEffect.DrainMana
                            || d.effect == SpellEffect.Heal || d.effect == SpellEffect.ZoneLava) acts = true;
                        break;
                    }
                }
            }
            // plano sem ação útil com HP bom e inimigo perto = tartaruga
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            if (!acts && u.Hp * 100 >= maxC * 50)
            {
                OpponentModelNearest(self, at, out int g);
                if (g <= u.AttackRange(c) + 2 * Mathf.Max(1, u.MoveStep(s.Field))) v -= wDull;
            }
            if (concentrates >= 2) v -= wDull / 2;
            return v;
        }

        private static bool HasLaterAttack(SimPlan p, int k)
        {
            for (int j = k + 1; j < p.Count; j++) if (p.Actions[j].Type == ActionType.Attack) return true;
            return false;
        }

        private static Vector2Int StartAnchor(SimUnit u)
        {
            var at = u.Anchor;
            for (int i = 0; i < u.QCount; i++) if (u.Q[i].Type == ActionType.Move) at = u.Q[i].Dest;
            return at;
        }

        private void OpponentModelNearest(int self, Vector2Int a, out int gap)
        {
            var s = _s; var u = s.Units[self]; gap = int.MaxValue;
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(self, i)) continue;
                gap = Mathf.Min(gap, SimRules.Gap(a, u.Fp, e.Anchor, e.Fp));
            }
        }
    }
}
