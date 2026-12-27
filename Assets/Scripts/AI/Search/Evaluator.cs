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
        private int wShared, wIgnore, wPhys, wHeal, pIntScaling, pNeutral, wSwap, retreatPct, wApproach;

        private int _cagedFor = -1, _perched = -1; private bool _caged, _under;

        public void Setup(SimState s, AiConfig cfg, TeamBlackboard bb, OpponentModel opp)
        {
            _s = s; _cfg = cfg; _bb = bb; _opp = opp; _cagedFor = -1;
            _t = cfg.T ?? Tuning.Get();
            var t = _t;
            wDeath = t.aiWDeath; wHp = t.aiWHpPerPt; survMul = t.aiSurvivalMulPct; wDmg = t.aiWDmgPerPt; wKill = t.aiWKill;
            wFocus = t.aiWFocus; wTempo = t.aiWTempo; wMana = t.aiWManaPt; wSta = t.aiWStaPt; wDull = t.aiWDull;
            wForm = t.aiWFormation; wFlank = t.aiWFlank; wControl = t.aiWControl; wShared = t.aiWSharedBuff; wIgnore = t.aiWIgnoreDefense;
            wPhys = t.aiWPhysicalSpell; wHeal = t.aiWHealPt; pIntScaling = t.aiPenaltyIntScaling; pNeutral = t.aiPenaltyNeutralPosture;
            wSwap = t.aiWPostureSwap; retreatPct = t.aiRetreatHpPct; wApproach = t.aiWApproach;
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
                    // alvo pela ficha: conjurador e atirador primeiro, depois quem bate mais forte e quem tem pouca vida
                    // (a defesa dele já entra no dano simulado)
                    var foe = EnemyProfile.Of(s, i, self, s.Units[self].Anchor);
                    if (foe.Caster) prio += 300; else if (foe.Ranged) prio += 200;
                    prio += Mathf.Min(200, Mathf.Max(foe.Physical, foe.Magical) * 10);   // vale golpe e magia
                    prio += Mathf.Max(0, 200 - u.S.MaxHp * 8);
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
            if (_cagedFor != self) { _cagedFor = self; _caged = CandidateGen.Caged(s, self, s.Units[self].Anchor); _under = CandidateGen.Under(s, self, s.Units[self].Anchor, out _perched); }
            if (_under) off += (long)wDmg * o.TopCut / 2;   // o inimigo está no alto e ninguém o alcança: rachar o que o sustenta é abrir caminho
            if (_caged) off += (long)wDmg * System.Math.Max(0, s.Field.BarrierHp() - o.WallHp) / 2;   // presa: tirar vida da parede é abrir caminho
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
                if (e.Info.Melee && g <= e.RangeFrom(c, s.Shared.Terrain, ea, end, u.Fp)) inMelee = true;
            }
            if (nearIdx < 0) return 0;
            v += Approach(o, self, end, role);
            // posição contra cada inimigo: frágil se cola; de quem bate no corpo a corpo, o atirador mantém distância
            bool shooter = role == BeastRole.Caster || role == BeastRole.Support || u.AttackRange(c) > 1;
            for (int i = 0; i < s.Count; i++)
            {
                if (o.HpEnd[i] <= 0 || !s.Shared.Hostile(self, i)) continue;
                var foe = EnemyProfile.Of(s, i, self, end);
                int g = SimRules.Gap(end, u.Fp, o.EndAnchor[i], s.Units[i].Fp);
                if (!shooter && foe.Fragile && g <= 1) v += wForm * 2;
                if (shooter && !foe.Fragile && foe.Reaches) v -= wForm;
            }
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            bool low = o.HpEnd[self] * 100 < maxC * retreatPct;
            if (role == BeastRole.Caster || role == BeastRole.Support)
            {
                if (inMelee) v -= wForm * 2;
                else if (u.Info.BestDamageSpell != null && nearGap <= SimRules.SpellReachTo(c, u, s.Field, s.Shared.Terrain, u.Info.BestDamageSpell, end, o.EndAnchor[nearIdx], s.Units[nearIdx].Fp) + 2) v += wForm;
            }
            else
            {
                if (nearGap <= u.RangeFrom(c, s.Shared.Terrain, end, o.EndAnchor[nearIdx], s.Units[nearIdx].Fp)) v += wForm;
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
        /// Aproximação (2026-12-20). Longe de todo mundo (mais de uma andada além do alcance de bater), vale cada passo de
        /// ROTA que o corpo encurta até o inimigo mais perto (o mesmo BFS da andada: parede, prop, altura, rampa), medido do
        /// lugar onde ele está AGORA. Sem isso a única nota por chegar perto era binária (dentro do alcance no fim): a fera que
        /// começa a 30 células não via diferença entre andar e esperar e ficava na zona de nascimento (logs de 2026-12-20).
        /// Não vale com HP baixo (recuo) nem para o Suporte (segue as aliadas); para no alcance de bater, então o conjurador
        /// e o atirador não passam do ponto de onde acertam.
        /// </summary>
        private long Approach(SimOutcome o, int self, Vector2Int end, BeastRole role)
        {
            if (wApproach <= 0) return 0;
            var s = _s; var u = s.Units[self]; var c = s.Consts;
            if (_caged && _cagedFor == self)
            {   // presa pela Muralha: terminar o round do lado de fora vale mais do que qualquer golpe na pedra
                int near = SimTerrain.Unreachable; for (int i = 0; i < s.Count; i++) if (!s.Units[i].IsDead && s.Shared.Hostile(self, i)) near = Mathf.Min(near, s.Shared.Terrain.GoalDist(end, s.Units[i].Anchor, s.Units[i].Fp, u.Fp));
                if (near < SimTerrain.Unreachable) return (long)wApproach * Mathf.Max(20, 60 - near);
                // Sem caminho nenhum (o alvo está no alto da parede): vale chegar perto, para bater na parede em que ele está.
                int was = int.MaxValue, now = int.MaxValue;
                for (int i = 0; i < s.Count; i++) if (!s.Units[i].IsDead && s.Shared.Hostile(self, i)) { was = Mathf.Min(was, SimRules.Gap(u.Anchor, u.Fp, s.Units[i].Anchor, s.Units[i].Fp)); now = Mathf.Min(now, SimRules.Gap(end, u.Fp, s.Units[i].Anchor, s.Units[i].Fp)); }
                return (long)wApproach * (was - now);
            }
            if (role == BeastRole.Support) return 0;
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            if ((long)u.Hp * 100 < maxC * retreatPct) return 0;
            int hold = u.AttackRange(c);
            if (role == BeastRole.Caster && u.Info.BestDamageSpell != null)
                hold = Mathf.Max(hold, SimRules.SpellReach(c, u, s.Field, u.Info.BestDamageSpell));
            int holdSteps = Mathf.Max(0, hold - 1);
            var terrain = s.Shared.Terrain;
            if (_under && _cagedFor == self)
            {   // embaixo de quem está no alto: vale chegar até o que o sustenta ficar ao alcance da mira (o vão do pé até ele é de 2 ou 3 casas)
                var up = s.Units[_perched]; int foot = Mathf.Max(0, u.AttackRange(c) - 3);
                return (long)wApproach * (Mathf.Max(foot, terrain.GoalDist(u.Anchor, up.Anchor, up.Fp, u.Fp)) - Mathf.Max(foot, terrain.GoalDist(end, up.Anchor, up.Fp, u.Fp)));
            }
            int d0 = int.MaxValue, d1 = int.MaxValue;
            for (int i = 0; i < s.Count; i++)
            {
                var h = s.Units[i];
                if (h.IsDead || !s.Shared.Hostile(self, i)) continue;
                d0 = Mathf.Min(d0, terrain.GoalDist(u.Anchor, h.Anchor, h.Fp, u.Fp));
                d1 = Mathf.Min(d1, terrain.GoalDist(end, h.Anchor, h.Fp, u.Fp));
            }
            if (d0 >= SimTerrain.Unreachable) return 0;
            if (d0 - holdSteps <= Mathf.Max(1, u.MoveStep(s.Field))) return 0;   // a uma andada de bater: vale a lógica de combate
            if (d1 >= SimTerrain.Unreachable) d1 = d0 + 60;                       // acabou onde não chega no inimigo
            return (long)wApproach * (Mathf.Max(holdSteps, d0) - Mathf.Max(holdSteps, d1));
        }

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
            Vector2Int at = p.StartAnchor;   // depois da fila carregada (andada, Dash cortado pela regra, Passo do vento)
            bool acts = false; int concentrates = 0, preps = 0; bool helpsAllies = false;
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
                        // Dash/Passo do vento: o corpo fica onde PARA (a.Dest: DashRule), não onde mirou. Não ganham o bônus de magia física
                        // (2026-12-25): eram 120 pontos por qualquer Dash, até o que só colava em quem já estava no alcance. O valor deles é chegar.
                        bool relocates = d.effect == SpellEffect.Leap || d.effect == SpellEffect.Teleport;
                        if (relocates) at = a.Dest;
                        if (d.IsPhysical && !relocates && (!SpellResolver.IsPrep(d.effect) || d.BoostLevel(SpellBoost.Share) > 0)) v += wPhys;   // preparo só em si não ganha pontos por conjurar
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
                            helpsAllies |= recv > 0;
                        }
                        if (SpellResolver.IsPrep(d.effect))
                        {
                            // valor do buff que sobra para o próximo round (a simulação só vê o round atual)
                            int threat = _opp.Threat(self, at, u.Fp);
                            // 2026-12-07 (Marcus): escudo pela ficha de quem de fato alcança esta fera.
                            Incoming(self, at, out int phys, out int mag);
                            bool wrongShield = (d.effect == SpellEffect.PrepStoneSkin && mag > phys)
                                            || (d.effect == SpellEffect.PrepMagicShield && phys >= mag);
                            if (wrongShield) v -= wDull * 3;
                            if (!wrongShield && threat > 0 && (d.effect == SpellEffect.PrepStoneSkin || d.effect == SpellEffect.PrepMagicShield))
                                v += (long)wHp * Mathf.Min(threat, Mathf.RoundToInt((u.S.STR + u.S.VIT) * d.multiplier)) / 3;
                            if (d.effect == SpellEffect.PrepFlow && threat > 0) v += wHp * 2;
                            // 2026-12-07 (Marcus: "gastando recurso demais e não atacando"): defesa sem ninguém para bater,
                            // Fúria sem golpe depois e o 2º preparo do mesmo plano são desperdício.
                            if (threat <= 0 && share == 0 && (d.effect == SpellEffect.PrepStoneSkin || d.effect == SpellEffect.PrepMagicShield || d.effect == SpellEffect.PrepFlow)) v -= wDull;
                            if (d.effect == SpellEffect.PrepFury && share == 0 && !HasLaterAttack(p, k)) v -= wDull;
                            if (share == 0 && ++preps >= 2) v -= wDull;
                        }
                        v += Neutralize(d, self, at);
                        if (d.effect == SpellEffect.Push && a.TargetIdx >= 0 && !s.Units[a.TargetIdx].IsDead) v += Wind(d, self, at, a.TargetIdx);
                        if (d.effect == SpellEffect.Foresight) v += wControl * 3;
                        if (d.effect == SpellEffect.ZoneMud || d.effect == SpellEffect.ZoneSteam || d.effect == SpellEffect.ZoneSandstorm) v += wControl;
                        if (d.effect == SpellEffect.Damage || d.effect == SpellEffect.Push || d.effect == SpellEffect.CancelMove || d.effect == SpellEffect.DrainMana
                            || d.effect == SpellEffect.Heal || d.effect == SpellEffect.ZoneLava) acts = true;
                        break;
                    }
                }
            }
            // longe e sem ação útil: quem não se aproxima está jogando o round fora
            if (!acts && !helpsAllies && u.Hp * 100 >= Mathf.Max(1, u.S.MaxHp) * 100L * 50 && CandidateGen.RoleOf(u.Info) != BeastRole.Caster && CandidateGen.RoleOf(u.Info) != BeastRole.Support)
            {
                OpponentModelNearest(self, u.Anchor, out int before);
                OpponentModelNearest(self, at, out int after);
                if (before > u.AttackRange(c) && after >= before) v -= wDull;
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

        /// <summary>O maior golpe físico e a maior magia entre quem alcança a fera (sem ninguém perto: entre todos).</summary>
        private void Incoming(int self, Vector2Int at, out int phys, out int mag)
        {
            int p = 0, m = 0, pAll = 0, mAll = 0;
            for (int i = 0; i < _s.Count; i++)
            {
                if (_s.Units[i].IsDead || !_s.Shared.Hostile(self, i)) continue;
                var foe = EnemyProfile.Of(_s, i, self, at);
                pAll = Mathf.Max(pAll, foe.Physical); mAll = Mathf.Max(mAll, foe.Magical);
                if (foe.Reaches) { p = Mathf.Max(p, foe.Physical); m = Mathf.Max(m, foe.Magical); }
            }
            bool near = p > 0 || m > 0;
            phys = near ? p : pAll; mag = near ? m : mAll;
        }

        /// <summary>Controle vale pelo perigo que neutraliza: dreno em conjurador; terreno/trava em quem precisa chegar.</summary>
        private long Neutralize(SpellDef d, int self, Vector2Int at)
        {
            bool drain = d.effect == SpellEffect.DrainMana;
            bool hold = d.effect == SpellEffect.ZoneMud || d.effect == SpellEffect.Barrier || d.effect == SpellEffect.CancelMove;
            if (!drain && !hold) return 0;
            for (int i = 0; i < _s.Count; i++)
            {
                if (_s.Units[i].IsDead || !_s.Shared.Hostile(self, i)) continue;
                var foe = EnemyProfile.Of(_s, i, self, at);
                if (drain ? foe.Caster : !foe.Fragile) return wControl * 3;
            }
            return -wControl * 3;
        }

        /// <summary>
        /// O lugar em que a Rajada deixa o alvo (a batida já está no dano simulado). Afastar quem precisa chegar vale; afastar atirador ou conjurador dá a ele a
        /// distância que quer. Puxar vale por aliada de corpo a corpo que passa a alcançá-lo, e custa a quem é frágil e o traz para si.
        /// </summary>
        private long Wind(SpellDef d, int self, Vector2Int at, int target)
        {
            var s = _s; var u = s.Units[self]; var e = s.Units[target]; var to = e.Anchor;
            foreach (var m in SimPush.Moves(s, self, at, d, target)) if (m.Who == target) to = m.To;
            if (to == e.Anchor) return 0;
            if (d.BoostLevel(SpellBoosts.Pull) <= 0) return !e.Info.Melee || EnemyProfile.Of(s, target, self, at).Caster ? -wControl * 3 : wControl * 3;
            var role = CandidateGen.RoleOf(u.Info); bool frail = role == BeastRole.Caster || role == BeastRole.Support || !u.Info.Melee;
            bool hugs = frail && e.Info.Melee && SimRules.Gap(at, u.Fp, to, e.Fp) <= e.AttackRange(s.Consts) + Mathf.Max(1, e.MoveStep(s.Field));
            return (long)wControl * 2 * CandidateGen.PullGain(s, self, at, target, to) / 60 - (hugs ? wForm * 4 : 0);
        }

        private static bool HasLaterAttack(SimPlan p, int k)
        {
            for (int j = k + 1; j < p.Count; j++) if (p.Actions[j].Type == ActionType.Attack) return true;
            return false;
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
