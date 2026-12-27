// AI/Search/CandidateGen.cs
// Próximas ações LEGAIS de uma fera no fim de um prefixo de plano (2026-12-06). Cada candidato traz um prior inteiro
// (centi-pontos) usado só para PODAR e ORDENAR; o valor de verdade vem da simulação + Evaluator.
//  • ANDAR: âncoras alcançáveis (cache do SimTerrain), podadas às top-M por prior de papel (Bruto → foco/vaga de frente;
//    Conjurador → anel fora do alcance corpo a corpo e dentro do alcance da magia; Suporte → alcance do Bálsamo do
//    aliado mais ferido; HP baixo → longe das ameaças). Reservas do quadro são DURAS (corpo de aliada, área de aliada).
//  • ATACAR: cada hostil ao alcance (ou quase: o ataque espera o alvo entrar); golpe poderoso / mirar com Stamina.
//  • MAGIA: grimório (Unit.Knows) × alvos × receitas de incremento (teto por tier). Preferência (DECISIONS): físicas,
//    BUFFS COMPARTILHADOS (Compartilhar com aliadas perto), CURA (Bálsamo), magias que IGNORAM DEFESA (Queimando, lava,
//    Chama arcana, Maré mental, Perfurante); dano que escala só com INT tem prior negativo.
//  • Concentrar/Respirar abaixo da meta do papel; Esperar 1; Salto/Passo do vento para aproximar ou fugir.
// Determinístico: ordem fixa (índices, x/y) e desempate estável.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public enum CandKind : byte { Move, Attack, Spell, Concentrate, Breathe, Wait }

    public struct Cand
    {
        public CandKind Kind;
        public Vector2Int Dest;           // Move
        public int TargetIdx;             // Attack/Spell
        public Vector2Int Tile;           // Attack (mira) / Spell (tile)
        public bool Power, Aimed;         // Attack
        public string SpellId; public int Boosts;
        public int Prior;                 // centi-pontos (só ordenação)
        public int Key;                   // desempate estável

        public bool ApplyTo(SimPlan p)
        {
            switch (Kind)
            {
                case CandKind.Move: if (!p.CanAddMove(Dest)) return false; p.AddMove(Dest); return true;
                case CandKind.Attack when TargetIdx < 0: if (!p.CanAddAttack(AttackMode.Tile, -1, Power, Aimed)) return false; p.AddAttack(AttackMode.Tile, -1, Tile, false, Power, Aimed); return true;   // golpe na Muralha
                case CandKind.Attack: if (!p.CanAddAttack(AttackMode.Unit, TargetIdx, Power, Aimed)) return false; p.AddAttack(AttackMode.Unit, TargetIdx, Tile, false, Power, Aimed); return true;
                case CandKind.Spell: if (!p.CanAddSpell(SpellId, Boosts, TargetIdx, Tile)) return false; p.AddSpell(SpellId, Boosts, TargetIdx, Tile); return true;
                case CandKind.Concentrate: if (!p.CanAddConcentrate()) return false; p.AddConcentrate(); return true;
                case CandKind.Breathe: if (!p.CanAddBreathe()) return false; p.AddBreathe(); return true;
                default: if (!p.CanAddWait()) return false; p.AddWait(1); return true;
            }
        }
    }

    public sealed class CandidateGen
    {
        private SimState _s;
        private AiConfig _cfg;
        private OpponentModel _opp;
        private TeamBlackboard _bb;
        private readonly List<Cand> _moves = new List<Cand>(64);
        private readonly List<Cand> _others = new List<Cand>(128);
        private readonly List<SpellDef> _known = new List<SpellDef>(24);
        private int _knownFor = -1;
        private static readonly Dictionary<long, SpellDef> _defCache = new Dictionary<long, SpellDef>();
        private static readonly Comparison<Cand> ByPrior = (a, b) => a.Prior != b.Prior ? b.Prior.CompareTo(a.Prior) : a.Key.CompareTo(b.Key);

        public void Setup(SimState s, AiConfig cfg, OpponentModel opp, TeamBlackboard bb)
        {
            _s = s; _cfg = cfg; _opp = opp; _bb = bb; _knownFor = -1;
        }

        // ================================================================ papel e metas

        public static BeastRole RoleOf(SimUnitInfo i)
        {
            var r = (BeastRole)i.AiRole;
            if (r != BeastRole.None) return r;
            var p = i.P[0];
            return p.INT > p.STR ? BeastRole.Caster : BeastRole.Brute;
        }

        /// <summary>Mana que o papel quer guardar no fim do round (2 conjurações para Conjurador; um Bálsamo para Suporte).</summary>
        public static int ManaTarget(SimUnit u)
        {
            int max = u.S.MaxMana;
            switch (RoleOf(u.Info))
            {
                case BeastRole.Caster: return Mathf.Min(max, 4);
                case BeastRole.Support: return Mathf.Min(max, 3);
                default: return Mathf.Min(max, 2);
            }
        }

        /// <summary>Stamina que o papel quer guardar (golpe poderoso + Bloquear no Bruto; uma reação nos outros).</summary>
        public static int StaTarget(SimUnit u, SimConsts c)
        {
            int max = u.S.MaxSta;
            if (RoleOf(u.Info) == BeastRole.Brute) return Mathf.Min(max, c.StaminaPowerStrike + c.ReactCostBlock);
            return Mathf.Min(max, Mathf.Max(c.ReactCostDodge, c.ReactCostBlock) + c.ReactionStaminaReserve);
        }

        public static SpellDef Def(string id, int boosts)
        {
            long key = ((long)id.GetHashCode() << 32) ^ (uint)boosts;
            if (_defCache.TryGetValue(key, out var d) && d != null && d.id == id) return d;
            d = SpellBoosts.Apply(SpellCatalog.Get(id), boosts);
            _defCache[key] = d;
            return d;
        }

        /// <summary>Magia que escala com INT e não fura defesa (a IA evita quando dá). A Rajada fica fora (2026-12-27): vale pelo lugar e pela batida, que é dano fixo.</summary>
        public static bool IsIntScalingDamage(SpellDef d) =>
            d != null && !d.IsPhysical && d.potFactor > 0f && (d.effect == SpellEffect.Damage || d.effect == SpellEffect.CancelMove)
            && !IgnoresDefense(d);

        /// <summary>Queimando, lava, Chama arcana (perfura 50%), Maré mental, incremento Perfurante.</summary>
        public static bool IgnoresDefense(SpellDef d) =>
            d != null && (d.appliesStatus == "Burning" || d.effect == SpellEffect.ZoneLava || d.effect == SpellEffect.DrainMana
                          || SpellCatalog.ArmorPierce(d) >= 0.5f || d.BoostLevel(SpellBoost.Pierce) > 0);

        private void LoadKnown(int self)
        {
            if (_knownFor == self) return;
            _knownFor = self;
            _known.Clear();
            var info = _s.Units[self].Info;
            foreach (var sd in SpellCatalog.All())
                if (sd != null && info.Knows(sd.id) && sd.effect != SpellEffect.PrepTrueAim) _known.Add(sd);
        }

        // ================================================================ geração

        /// <summary>
        /// Enche <paramref name="output"/> com até <paramref name="cap"/> candidatos legais para estender <paramref name="p"/>
        /// (ordenados por prior). <paramref name="ignoreFocus"/>: erro proposital (tier baixo).
        /// </summary>
        public void Generate(SimPlan p, int self, List<Cand> output, int cap, bool ignoreFocus = false)
        {
            output.Clear(); _moves.Clear(); _others.Clear();
            var s = _s; var u = s.Units[self]; var c = s.Consts;
            if (p.TicksLeft <= 0 || p.Count >= SimPlan.MaxActions) return;
            LoadKnown(self);
            var role = RoleOf(u.Info);
            int startT = p.StartTicks + p.TicksUsed;
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            bool low = u.Hp * 100L < maxC * (_cfg.T != null ? _cfg.T.aiRetreatHpPct : 35);
            int focus = ignoreFocus ? -1 : _bb.FocusTarget;
            int nearest = NearestHostile(self, p.ProjAnchor, u.Fp, out int nearGap);
            int goal = OnFoot(s, self, p.ProjAnchor, focus >= 0 && !s.Units[focus].IsDead ? focus : nearest);

            GenMoves(p, self, role, low, goal, startT);
            GenAttacks(p, self, goal, low);
            GenSpells(p, self, role, low, goal, startT);

            // Concentrar / Respirar abaixo da meta; Esperar
            int manaT = ManaTarget(u), staT = StaTarget(u, c);
            if (p.ProjMana < manaT && p.CanAddConcentrate())
                _others.Add(new Cand { Kind = CandKind.Concentrate, TargetIdx = -1, Prior = 150 + (manaT - p.ProjMana) * 40 - (nearGap <= 1 ? 200 : 0), Key = 1 });
            if (p.ProjSta < staT && p.CanAddBreathe())
                _others.Add(new Cand { Kind = CandKind.Breathe, TargetIdx = -1, Prior = 80 + (staT - p.ProjSta) * 30 - (nearGap <= 1 ? 200 : 0), Key = 2 });
            if (p.CanAddWait()) _others.Add(new Cand { Kind = CandKind.Wait, TargetIdx = -1, Prior = -50, Key = 3 });

            _moves.Sort(ByPrior);
            int m = Mathf.Min(_moves.Count, Mathf.Max(1, _cfg.MovePrune));
            _others.Sort(ByPrior);
            int o = Mathf.Min(_others.Count, Mathf.Max(1, cap - m));
            // intercala: garante andadas e ações; o total respeita o teto
            for (int i = 0; i < m && output.Count < cap; i++) output.Add(_moves[i]);
            for (int i = 0; i < o && output.Count < cap; i++) output.Add(_others[i]);
            output.Sort(ByPrior);
        }

        private int NearestHostile(int self, Vector2Int a, int fp, out int gap)
        {
            var s = _s; int best = -1; gap = int.MaxValue;
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(self, i)) continue;
                int g = SimRules.Gap(a, fp, e.Anchor, e.Fp);
                if (g < gap || (g == gap && i < best)) { gap = g; best = i; }
            }
            return best;
        }

        private int MostWoundedAlly(int self)
        {
            var s = _s; int best = -1; long bestMiss = 0;
            for (int i = 0; i < s.Count; i++)
            {
                var a = s.Units[i];
                if (a.IsDead || s.Shared.Hostile(self, i)) continue;
                long maxC = Mathf.Max(1, a.S.MaxHp) * 100L;
                long miss = (maxC - a.Hp) * 1000 / maxC + (i < _bb.HealRequest.Length ? _bb.HealRequest[i] : 0);
                if (miss > bestMiss) { bestMiss = miss; best = i; }
            }
            return bestMiss >= 150 ? best : -1;
        }

        /// <summary>O corpo pode ficar em <paramref name="a"/> de <paramref name="t0"/> em diante (reservas e lava de aliadas)?</summary>
        public bool CellAllowed(int self, Vector2Int a, int fp, int t0)
        {
            if (_bb.CellConflict(self, a, fp, t0, TeamBlackboard.Forever)) return false;
            if (_bb.HazardAt(self, a, fp, t0) > 0) return false;
            return true;
        }

        private void GenMoves(SimPlan p, int self, BeastRole role, bool low, int goal, int startT)
        {
            var s = _s; var u = s.Units[self]; var c = s.Consts;
            var from = p.ProjAnchor;
            var reach = s.Shared.Terrain.ReachableMove(from, p.ProjMoveStep(), u.Fp);
            int moveT = Mathf.Max(1, c.TicksMove);
            int myRange = u.AttackRange(c);
            int spellReach = 0;
            var best = u.Info.BestDamageSpell;
            if (best != null) spellReach = p.ReachAtEnd(best);
            for (int k = 0; k < _known.Count; k++) if (_known[k].range > 0) spellReach = Mathf.Max(spellReach, p.ReachAtEnd(_known[k]));
            int hurt = role == BeastRole.Support ? MostWoundedAlly(self) : -1;
            var slot = self < _bb.FrontSlot.Length ? _bb.FrontSlot[self] : new Vector2Int(int.MinValue, int.MinValue);
            _canLeaveMelee = false;
            for (int i = 0; i < reach.Length; i++)
            {
                var a = reach[i];
                if (a == from) continue;
                int moveTa = moveT + (s.Shared.Terrain.HasSqueeze(u.Fp) ? Mathf.Max(0, s.Shared.Terrain.MoveGaps(from, a, u.Fp, p.ProjMoveStep())) : 0);   // espremer: +1 tick por vão
                if (!CellAllowed(self, a, u.Fp, startT + moveTa - 1)) continue;
                if (!_canLeaveMelee && !OpponentModel.InHostileMeleeReach(s, self, a, u.Fp)) _canLeaveMelee = true;
                int prior = 0;
                int threat = _opp.Threat(self, a, u.Fp);
                int gGoal = goal >= 0 ? SimRules.Gap(a, u.Fp, s.Units[goal].Anchor, s.Units[goal].Fp) : 0;
                int gRoute = goal >= 0 ? RouteGap(a, u.Fp, s.Units[goal]) : 0;   // por onde se anda (parede entre os dois não some com a distância)
                int nearGap; NearestHostile(self, a, u.Fp, out nearGap);
                if (nearGap <= 0) continue;   // em cima de um inimigo: o round corta a andada antes, e o resto do plano partiria de um lugar em que ela não está (2026-12-27)
                bool inMelee = OpponentModel.InHostileMeleeReach(s, self, a, u.Fp);
                // Terreno alto (2026-12-27): patamares com sinal até o alvo; o alcance já é o que esta casa dá.
                int hs = goal >= 0 ? s.Shared.Terrain.HighLevels(a, u.Fp, s.Units[goal].Anchor, s.Units[goal].Fp) : 0;
                int reachHere = HighGround.Range(myRange, !u.Info.Melee, hs);
                if (low)
                {
                    prior = Mathf.Min(nearGap, 30) * 60 - threat * 30;
                    if (hurt < 0 && role == BeastRole.Support) prior += 0;
                }
                else switch (role)
                {
                    case BeastRole.Caster:
                    {
                        int want = spellReach > 0 ? HighGround.Range(spellReach, true, hs) : reachHere;
                        int gEff = gRoute > want + p.ProjMoveStep() ? gRoute : gGoal;   // longe: a rota; perto: a linha de tiro
                        prior = -Mathf.Abs(gEff - Mathf.Max(2, want)) * 50 - (inMelee ? 400 : 0) - threat * 10 + hs * 80;
                        break;
                    }
                    case BeastRole.Support:
                    {
                        if (hurt >= 0)
                        {
                            var h = s.Units[hurt];
                            int gh = SimRules.Gap(a, u.Fp, h.Anchor, h.Fp);
                            prior = -Mathf.Max(0, gh - HighGround.Range(Mathf.Max(1, spellReach), true, s.Shared.Terrain.HighLevels(a, u.Fp, h.Anchor, h.Fp))) * 60 - gh * 5;
                        }
                        else prior = -Mathf.Abs(gGoal - Mathf.Max(2, spellReach)) * 30;
                        prior -= (inMelee ? 300 : 0) + threat * 15;
                        break;
                    }
                    default:
                    {
                        int gEff = gRoute > reachHere + p.ProjMoveStep() ? gRoute : gGoal;   // longe: a rota; perto: a linha
                        prior = -Mathf.Max(0, gEff - reachHere) * 60 - gEff * 4 + hs * (u.Info.Melee ? 20 : 60);   // corpo a corpo: de cima só o dano melhora
                        if (slot.x != int.MinValue && goal < 0) prior -= Cheb(a, slot) * 20;
                        prior -= threat * 3;
                        break;
                    }
                }
                prior += GuardPrior(self, a, u.Fp);
                if (_bb.OnAllyLane(self, a, u.Fp, startT, TeamBlackboard.Forever)) prior -= 60;
                _moves.Add(new Cand { Kind = CandKind.Move, Dest = a, TargetIdx = -1, Prior = prior, Key = (a.x & 0xFFFF) << 16 | (a.y & 0xFFFF) });
            }
        }

        private bool _canLeaveMelee;

        /// <summary>
        /// Gap por ROTA até <paramref name="goal"/> (1 = colado): passos de andada (parede, prop, altura, rampa) + 1. Em tabuleiro
        /// plano é o gap em linha reta; sem rota, o gap em linha reta + 60 (pior que qualquer caminho).
        /// </summary>
        private int RouteGap(Vector2Int a, int fp, SimUnit goal)
        {
            int line = SimRules.Gap(a, fp, goal.Anchor, goal.Fp);
            var t = _s.Shared.Terrain;
            if (t.Flat) return line;
            int d = t.GoalDist(a, goal.Anchor, goal.Fp, fp);
            return d >= SimTerrain.Unreachable ? line + 60 : Mathf.Max(line, d + 1);
        }

        private static int Cheb(Vector2Int a, Vector2Int b) => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

        /// <summary>
        /// Interpor no planejamento (2026-12-13). A regra de reação está em BeastReactionPolicy.PickPure: fera de frente
        /// (Bruto ou Escaramuçador) com mais da metade do HP intercepta por uma aliada frágil (Conjuradora ou Suporte)
        /// ferida (≤ 75%). Esta prioridade leva a andada para a célula de guarda: encostada na aliada e mais perto do
        /// inimigo mais próximo dela do que a aliada está. A reação em si continua sendo decidida no golpe, pela
        /// mesma regra do jogo (SimReactions.Pick); o planejador só posiciona a fera para ela poder interceptar.
        /// </summary>
        private int GuardPrior(int self, Vector2Int a, int fp)
        {
            var s = _s; var u = s.Units[self];
            var role = RoleOf(u.Info);
            if (role != BeastRole.Brute && role != BeastRole.Skirmisher) return 0;
            if (u.HpPoints * 2 <= u.S.MaxHp) return 0;   // precisa estar inteira: a regra pede mais da metade do HP
            for (int i = 0; i < s.Count; i++)
            {
                var ally = s.Units[i];
                if (i == self || ally.IsDead || s.Shared.Hostile(self, i)) continue;
                var allyRole = RoleOf(ally.Info);
                if (allyRole != BeastRole.Caster && allyRole != BeastRole.Support) continue;
                if (ally.HpPoints * 4 > ally.S.MaxHp * 3) continue;   // ferida: até 75% do HP
                int threat = NearestHostile(self, ally.Anchor, ally.Fp, out _);
                if (threat < 0) continue;
                var e = s.Units[threat];
                int gapAllyEnemy = SimRules.Gap(ally.Anchor, ally.Fp, e.Anchor, e.Fp);
                bool adjacentToAlly = SimRules.Gap(a, fp, ally.Anchor, ally.Fp) <= 1;
                bool closerToEnemy = SimRules.Gap(a, fp, e.Anchor, e.Fp) < gapAllyEnemy;
                // 800: acima da faixa de prioridade do avanço (−60 por célula até o inimigo), para a célula entrar no corte
                // de MovePrune. Só decide quais andadas são avaliadas; quem escolhe o plano é a simulação.
                if (adjacentToAlly && closerToEnemy) return 800;
            }
            return 0;
        }

        /// <summary>A Muralha fecha esta fera: nenhum inimigo é alcançável andando nem pode levar um golpe daqui.</summary>
        public static bool Caged(SimState s, int self, Vector2Int at)
        {
            if (!s.Field.AnyBarrier() || s.Shared.Terrain.Flat) return false;
            var u = s.Units[self]; var T = s.Shared.Terrain; bool any = false;
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i]; if (e.IsDead || !s.Shared.Hostile(self, i)) continue; any = true; int g = SimRules.Gap(at, u.Fp, e.Anchor, e.Fp);
                int r = u.RangeFrom(s.Consts, T, at, e.Anchor, e.Fp);   // no alto de uma parede grossa ele não está "quase ao alcance": a folga de 2 é de quem anda até lá
                if (g <= r + (r < u.AttackRange(s.Consts) ? 0 : 2) && (g <= 1 || !T.ShotBlocked(at, u.Fp, e.Anchor, e.Fp))) return false;
                if (T.GoalDist(at, e.Anchor, e.Fp, u.Fp) < SimTerrain.Unreachable) return false;
            }
            return any;
        }

        // ---- embaixo de quem está no alto (2026-12-27)
        /// <summary>O inimigo <paramref name="i"/> está no meio de uma crista larga (ou de um objeto) e a arma desta fera não o pega de nenhum lugar do chão?</summary>
        public static bool Above(SimState s, int self, int i)
        {
            var u = s.Units[self]; var e = s.Units[i]; return !s.Shared.Terrain.Flat && s.Shared.Terrain.Perched(e.Anchor, e.Fp, u.Fp, u.AttackRange(s.Consts), !u.Info.Melee);
        }

        private static bool FightsBySpell(SimUnit u) { var role = RoleOf(u.Info); return u.Info.BestDamageSpell != null && (role == BeastRole.Caster || role == BeastRole.Support); }

        /// <summary>O alvo pretendido, ou, se ele está no alto fora do alcance da arma, o inimigo mais perto (por rota) que dá para alcançar. Sem outro, fica nele.</summary>
        public static int OnFoot(SimState s, int self, Vector2Int at, int goal)
        {
            if (goal < 0 || !Above(s, self, goal)) return goal; var u = s.Units[self]; int best = goal, near = SimTerrain.Unreachable;
            if (FightsBySpell(u)) return goal;   // a magia o alcança
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i]; if (i == goal || e.IsDead || !s.Shared.Hostile(self, i) || Above(s, self, i)) continue;
                int d = s.Shared.Terrain.GoalDist(at, e.Anchor, e.Fp, u.Fp); if (d < near) { near = d; best = i; }
            }
            return best;
        }

        /// <summary>Embaixo de um inimigo no alto (<paramref name="foe"/> = o mais perto) e sem ninguém que dê para golpear, daqui ou andando: o jeito é derrubar o que o sustenta.</summary>
        public static bool Under(SimState s, int self, Vector2Int at, out int foe)
        {
            foe = -1; var u = s.Units[self]; var T = s.Shared.Terrain; if (T.Flat || T.OnTop(at, u.Fp) || FightsBySpell(u)) return false; int near = int.MaxValue;
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i]; if (e.IsDead || !s.Shared.Hostile(self, i)) continue; int g = SimRules.Gap(at, u.Fp, e.Anchor, e.Fp);
                if (g <= u.RangeFrom(s.Consts, T, at, e.Anchor, e.Fp) && (g <= 1 || !T.ShotBlocked(at, u.Fp, e.Anchor, e.Fp))) return false;
                if (!Above(s, self, i)) { if (T.GoalDist(at, e.Anchor, e.Fp, u.Fp) < SimTerrain.Unreachable) return false; continue; }
                if (g < near) { near = g; foe = i; }
            }
            return foe >= 0;
        }

        /// <summary>A célula a golpear, no fim do plano, para derrubar o que sustenta <paramref name="foe"/>; conta os golpes em célula que o plano já deu dali.</summary>
        public static bool PerchToBreak(SimState s, SimPlan p, int self, int foe, out Vector2Int cell)
        {
            var u = s.Units[self]; var e = s.Units[foe]; List<Vector2Int> done = null;
            for (int k = p.Count - 1; k >= 0 && p.Actions[k].Type == ActionType.Attack; k--) if (p.Actions[k].Mode == AttackMode.Tile) (done ??= new List<Vector2Int>()).Add(p.Actions[k].TargetTile);
            return s.Shared.Terrain.BreakAim(self, p.ProjAnchor, u, u.Info.P[(int)p.Posture].DamagePerTile, u.AttackRange(s.Consts), e.Anchor, e.Fp, done, null, out cell);
        }

        /// <summary>
        /// Passo do vento para o alto (2026-12-27): Muralha, crista ou objeto de onde quem atira ou conjura fica em patamar melhor sobre o alvo e ainda o
        /// alcança, sem nada no caminho. Quem decide se vale é a simulação do round, que já conta alcance e dano da altura.
        /// </summary>
        private bool HighSpot(SimPlan p, int self, int goal, int reach, int startT, out Vector2Int best, out int up)
        {
            var s = _s; var u = s.Units[self]; var g = s.Units[goal]; var T = s.Shared.Terrain; best = p.ProjAnchor; up = 0; if (T.Flat) return false;
            int now = T.HighLevels(p.ProjAnchor, u.Fp, g.Anchor, g.Fp), far = Mathf.Max(u.Info.Melee ? 0 : u.AttackRange(s.Consts), u.Info.BestDamageSpell != null ? p.ReachAtEnd(u.Info.BestDamageSpell) : 0); if (far <= 0) return false;
            long bestV = long.MinValue;
            for (int dx = -reach; dx <= reach; dx++)
            for (int dy = -reach; dy <= reach; dy++)
            {
                var a = new Vector2Int(p.ProjAnchor.x + dx, p.ProjAnchor.y + dy);
                if (a == p.ProjAnchor || !T.OnTop(a, u.Fp) || !T.LandFits(a, u.Fp)) continue;
                int lv = T.HighLevels(a, u.Fp, g.Anchor, g.Fp);
                if (lv <= now || SimRules.Gap(a, u.Fp, g.Anchor, g.Fp) > HighGround.Range(far, true, lv) || !CellAllowed(self, a, u.Fp, startT) || BodyOverlapsAnyone(self, a, u.Fp)) continue;
                long v = Shorter((lv - now) * 300 - _opp.Threat(self, a, u.Fp) * 20, dx, dy);
                if (v <= bestV || T.ShotBlocked(a, u.Fp, g.Anchor, g.Fp)) continue;
                bestV = v; best = a; up = lv - now;
            }
            return up > 0;
        }

        /// <summary>Lugar livre fora da parede, ao alcance do Passo do vento, de onde falta menos caminho até o alvo (empate: menos deslocamento, depois x e y).</summary>
        private bool WayOut(SimPlan p, int self, int goal, int reach, int startT, out Vector2Int best)
        {
            var s = _s; var u = s.Units[self]; var T = s.Shared.Terrain; best = p.ProjAnchor; int left = SimTerrain.Unreachable, moved = int.MaxValue;
            for (int dx = -reach; dx <= reach; dx++)   // alcance pelo deslocamento do corpo, como a regra (WindRule.Landing)
            for (int dy = -reach; dy <= reach; dy++)
            {
                var a = new Vector2Int(p.ProjAnchor.x + dx, p.ProjAnchor.y + dy); int step = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
                if (step == 0 || !T.InBounds(a, u.Fp) || T.WallBars(p.ProjAnchor, a, u.Fp) || s.Field.WallBars(p.ProjAnchor, a, u.Fp)) continue;
                int d = SimTerrain.Unreachable;
                if (goal >= 0) d = T.GoalDist(a, s.Units[goal].Anchor, s.Units[goal].Fp, u.Fp);
                else for (int i = 0; i < s.Count; i++) if (!s.Units[i].IsDead && s.Shared.Hostile(self, i)) d = Mathf.Min(d, T.GoalDist(a, s.Units[i].Anchor, s.Units[i].Fp, u.Fp));
                if (d > left || (d == left && step >= moved) || d >= SimTerrain.Unreachable || !CellAllowed(self, a, u.Fp, startT) || BodyOverlapsAnyone(self, a, u.Fp)) continue;
                left = d; moved = step; best = a;
            }
            return left < SimTerrain.Unreachable;
        }

        /// <summary>Célula do bloco de menor vida ao alcance (empate: o mais perto, depois x e y). O alcance é o da mira naquela célula.</summary>
        private static bool WallToBreak(SimState s, SimUnit u, Vector2Int at, out Vector2Int cell)
        {
            cell = default; int hp = int.MaxValue, gap = int.MaxValue, best = -1; var mid = SimRules.Center(at, u.Fp);
            for (int i = 0; i < s.Field.Count; i++)
            {
                ref var z = ref s.Field.Zones[i]; if (z.Kind != SpellEffect.Barrier) continue; var q = Brick(z); int g = SimRules.Gap(at, u.Fp, q, 1);
                if (g > u.AimRangeFrom(s.Consts, s.Shared.Terrain, at, q) || z.Hp > hp || (z.Hp == hp && (g > gap || (g == gap && best >= 0 && (z.X0 > s.Field.Zones[best].X0 || (z.X0 == s.Field.Zones[best].X0 && z.Y0 >= s.Field.Zones[best].Y0)))))) continue;
                hp = z.Hp; gap = g; best = i;
            }
            if (best < 0) return false; cell = Brick(s.Field.Zones[best]); return true;
            Vector2Int Brick(in SimZone b) => new Vector2Int(Mathf.Clamp(mid.x, b.X0 + 1, b.X1 - 1), Mathf.Clamp(mid.y, b.Y0 + 1, b.Y1 - 1));   // 1 casa para dentro do bloco
        }

        /// <summary>Alcance da magia no fim do plano até um corpo, com o terreno alto (SpellResolver.ReachTo).</summary>
        private int ReachTo(SimPlan p, SimUnit u, SpellDef d, Vector2Int at, int fp) =>
            SpellResolver.UsesHeight(d) ? HighGround.Range(p.ReachAtEnd(d), true, _s.Shared.Terrain.HighLevels(p.ProjAnchor, u.Fp, at, fp)) : p.ReachAtEnd(d);

        private void GenAttacks(SimPlan p, int self, int goal, bool low)
        {
            var s = _s; var u = s.Units[self]; var c = s.Consts;
            bool tier2 = _cfg.Tier >= 2;
            // 2026-12-07 (Marcus): conjurador alcançável é sempre o alvo.
            bool casterFirst = EnemyProfile.CasterInReach(s, self, p.ProjAnchor) >= 0;
            if (Caged(s, self, p.ProjAnchor) && WallToBreak(s, u, p.ProjAnchor, out var brick))
            {   // fechada pela Muralha e sem ninguém ao alcance: abre caminho no bloco mais fraco (2026-12-26)
                _others.Add(new Cand { Kind = CandKind.Attack, TargetIdx = -1, Tile = brick, Prior = 420, Key = 996 });
                if (p.CanAddAttack(AttackMode.Tile, -1, true, false)) _others.Add(new Cand { Kind = CandKind.Attack, TargetIdx = -1, Tile = brick, Power = true, Prior = 400, Key = 997 });
            }
            if (Under(s, self, p.ProjAnchor, out int perched) && PerchToBreak(s, p, self, perched, out var stone))
                _others.Add(new Cand { Kind = CandKind.Attack, TargetIdx = -1, Tile = stone, Prior = 420, Key = 995 });   // golpe poderoso não racha mais: só o comum
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(self, i)) continue;
                int g = SimRules.Gap(p.ProjAnchor, u.Fp, e.Anchor, e.Fp);
                int range = u.RangeFrom(c, s.Shared.Terrain, p.ProjAnchor, e.Anchor, e.Fp);   // com o terreno alto
                if (g > range + (Above(s, self, i) ? 0 : 2)) continue;   // o ataque espera o alvo entrar; longe demais não vale, nem quem está no alto e não vem
                if (casterFirst && !EnemyProfile.Of(s, i, self, p.ProjAnchor).Caster) continue;
                long maxC = Mathf.Max(1, e.S.MaxHp) * 100L;
                int prior = 300 - (g > range ? 150 : 0) + (int)((maxC - e.Hp) * 200 / maxC) + (i == goal ? 120 : 0) - (low ? 250 : 0);
                var tile = e.Anchor;
                int key = 1000 + i * 8;
                _others.Add(new Cand { Kind = CandKind.Attack, TargetIdx = i, Tile = tile, Prior = prior, Key = key });
                if (p.CanAddAttack(AttackMode.Unit, i, true, false))
                    _others.Add(new Cand { Kind = CandKind.Attack, TargetIdx = i, Tile = tile, Power = true, Prior = prior - 40 + (g <= range ? 60 : -100), Key = key + 1 });
                if (tier2 && p.CanAddAttack(AttackMode.Unit, i, false, true))
                    _others.Add(new Cand { Kind = CandKind.Attack, TargetIdx = i, Tile = tile, Aimed = true, Prior = prior - 60, Key = key + 2 });
            }
        }

        // 2026-12-06 (Marcus: "não estão pensando nos incrementos"): receitas em PARES de incrementos. Cada par gera
        // todos os níveis combinados (0..máx × 0..máx), cortados pelo teto do tier, pelo máximo da magia e pelo que a
        // Mana/Stamina pagam (CanAddSpell). Ex.: Salto com Alcance 3 + Impacto 2.
        private static readonly SpellBoost None = (SpellBoost)(-1);
        private static readonly SpellBoost[][] DamagePairs = { new[] { SpellBoost.Power, SpellBoost.Pierce }, new[] { SpellBoost.Power, SpellBoost.Quick },
                                                               new[] { SpellBoost.Element, SpellBoost.Power }, new[] { SpellBoost.Area, SpellBoost.Power }, new[] { SpellBoost.Range, SpellBoost.Pierce } };
        private static readonly SpellBoost[][] PrepPairs = { new[] { SpellBoost.Share, SpellBoost.Power }, new[] { SpellBoost.Share, SpellBoost.Effect },
                                                             new[] { SpellBoost.Element, SpellBoost.Power }, new[] { SpellBoost.Echo, SpellBoost.Power }, new[] { SpellBoost.Share, SpellBoost.Element } };
        private static readonly SpellBoost[][] HealPairs = { new[] { SpellBoost.Power, SpellBoost.Area }, new[] { SpellBoost.Quick, SpellBoost.Power } };
        private static readonly SpellBoost[][] ZonePairs = { new[] { SpellBoost.Area, SpellBoost.Effect } };
        private static readonly SpellBoost[][] RangePairs = { new[] { SpellBoost.Range, None } };
        private static readonly SpellBoost[][] PushPairs = { new[] { SpellBoosts.StrongWind, SpellBoosts.Hurricane }, new[] { SpellBoosts.Pull, SpellBoosts.StrongWind },
                                                             new[] { SpellBoost.Power, SpellBoosts.StrongWind }, new[] { SpellBoosts.Hurricane, SpellBoosts.Pull }, new[] { SpellBoost.Range, None } };

        /// <summary>Rajada neste alvo: quanto vale um nível de Furacão, Puxar e Vento forte (−1000 = não serve), e se afastá-lo já protege quem conjura.</summary>
        private int _windMore, _windPull, _windFar; private bool _windAway;

        /// <summary>O que a Rajada faz com este alvo daqui (SimPush, a conta da regra): devolve a batida sem incremento, somada em todos os inimigos, e prepara o valor de cada incremento.</summary>
        private int Wind(SimPlan p, int self, SpellDef d, int target)
        {
            var s = _s; var u = s.Units[self]; var e = s.Units[target];
            int Hit(List<PushMove> moves) { int sum = 0; foreach (var m in moves) sum += m.Crash * (m.Struck >= 0 && s.Shared.Hostile(self, m.Struck) ? 2 : 1); return sum; }
            List<PushMove> Try(SpellBoost b) => SimPush.Moves(s, self, p.ProjAnchor, (int)b < 0 ? d : Def(d.id, SpellBoosts.WithLevel(0, b, 1)), target);
            Vector2Int End(List<PushMove> moves) { foreach (var m in moves) if (m.Who == target) return m.To; return e.Anchor; }
            var plain = Try(None); int hit = Hit(plain); var role = RoleOf(u.Info); bool frail = role == BeastRole.Caster || role == BeastRole.Support || !u.Info.Melee;   // o alcance do corpo a corpo já passa de 1: quem diz é a arma
            _windAway = frail && e.Info.Melee && End(plain) != e.Anchor && SimRules.Gap(p.ProjAnchor, u.Fp, e.Anchor, e.Fp) <= e.AttackRange(s.Consts) + Mathf.Max(1, e.MoveStep(s.Field));
            _windFar = Hit(Try(SpellBoosts.StrongWind)) > hit ? 45 : _windAway ? 20 : -15;
            var gale = Try(SpellBoosts.Hurricane); _windMore = gale.Count > 1 ? 50 + 25 * Mathf.Max(0, Hit(gale) - hit) : -1000;
            var pull = Try(SpellBoosts.Pull); int brings = PullGain(s, self, p.ProjAnchor, target, End(pull)); _windPull = brings > 0 ? brings + 25 * (Hit(pull) - hit) : -1000;
            return hit;
        }

        /// <summary>Quem ganha com o alvo puxado até <paramref name="to"/>: 60 por aliada de corpo a corpo que passa a alcançá-lo numa andada, 40 se é a própria fera que passa a bater nele. 0 = ninguém.</summary>
        public static int PullGain(SimState s, int self, Vector2Int at, int target, Vector2Int to)
        {
            var e = s.Units[target]; int v = 0; if (to == e.Anchor) return 0;
            for (int j = 0; j < s.Count; j++)
            {
                var a = s.Units[j]; if (a.IsDead || s.Shared.Hostile(self, j) || !a.Info.Melee || (j == self && (RoleOf(a.Info) == BeastRole.Caster || RoleOf(a.Info) == BeastRole.Support))) continue;
                int range = a.AttackRange(s.Consts) + (j == self ? 0 : Mathf.Max(1, a.MoveStep(s.Field))); var from = j == self ? at : a.Anchor;
                if (SimRules.Gap(from, a.Fp, e.Anchor, e.Fp) > range && SimRules.Gap(from, a.Fp, to, e.Fp) <= range) v += j == self ? 40 : 60;
            }
            return v;
        }

        private int MaxLv(SpellDef d, SpellBoost b, BeastRole role)
        {
            if ((int)b < 0) return 0;
            int cap = _cfg.MaxBoostLevel;
            if (cap <= 0 && b == SpellBoost.Share && role == BeastRole.Support) cap = 1;
            return Mathf.Min(cap, SpellBoosts.MaxLevel(d, b));
        }

        private void AddSpell(SimPlan p, SpellDef baseDef, int boosts, int tgt, Vector2Int tile, int prior, int key)
        {
            if (!p.CanAddSpell(baseDef.id, boosts, tgt, tile)) return;
            _others.Add(new Cand { Kind = CandKind.Spell, SpellId = baseDef.id, Boosts = boosts, TargetIdx = tgt, Tile = tile, Prior = prior, Key = key });
        }

        /// <summary>Receptores do Compartilhar por nível (índice = nível 1..2; [0] sem uso).</summary>
        private readonly int[] _shareRecv = new int[4];
        private static readonly int[] NoShare = new int[4];
        private readonly HashSet<int> _seenPacked = new HashSet<int>();

        /// <summary>Valor de prior de UM nível do incremento (ordem do beam; a nota final vem da simulação).</summary>
        private int LevelPrior(SpellDef d, SpellBoost b, int lv, int[] shareRecv, SimPlan p, int clustered)
        {
            switch (b)
            {
                case SpellBoost.Power:   return 45;
                case SpellBoost.Pierce:  return 40;
                case SpellBoost.Quick:   return p.TicksLeft >= 2 ? 25 : -40;
                case SpellBoost.Element: return d.effect == SpellEffect.Push ? _windMore : 35;
                case SpellBoost.Element2: return d.effect == SpellEffect.Push ? _windPull : 0;
                case SpellBoost.Element3: return d.effect == SpellEffect.Push ? _windFar : 0;
                case SpellBoost.Echo:    return 40;
                case SpellBoost.Effect:  return 15;
                case SpellBoost.Area:    return clustered > 1 ? 40 : -10;
                case SpellBoost.Range:   return -10;
                case SpellBoost.Share:
                {
                    int here = lv < shareRecv.Length ? shareRecv[lv] : 0;
                    int below = lv - 1 >= 1 && lv - 1 < shareRecv.Length ? shareRecv[lv - 1] : 0;
                    return here > below ? 120 * Mathf.Min(here - below, 3) : -1000;   // nível que não alcança ninguém novo: inútil
                }
            }
            return 0;
        }

        private void AddRecipes(SimPlan p, SpellDef d, SpellBoost[][] pairs, BeastRole role, int tgt, Vector2Int tile, int prior, int key, int[] shareRecv, int clustered = 0)
        {
            _seenPacked.Clear();
            _seenPacked.Add(0);
            AddSpell(p, d, 0, tgt, tile, prior, key);
            for (int r = 0; r < pairs.Length; r++)
            {
                var ba = pairs[r][0]; var bb = pairs[r][1];
                int maxA = MaxLv(d, ba, role), maxB = MaxLv(d, bb, role);
                for (int la = 0; la <= maxA; la++)
                for (int lb = 0; lb <= maxB; lb++)
                {
                    if (la == 0 && lb == 0) continue;
                    int packed = 0, pr = prior;
                    bool useless = false;
                    for (int l = 1; l <= la; l++) { int v = LevelPrior(d, ba, l, shareRecv, p, clustered); if (v <= -1000) useless = true; pr += v - 12; }
                    for (int l = 1; l <= lb; l++) { int v = LevelPrior(d, bb, l, shareRecv, p, clustered); if (v <= -1000) useless = true; pr += v - 12; }
                    if (useless) continue;
                    if (la > 0) packed = SpellBoosts.WithLevel(packed, ba, la);
                    if (lb > 0) packed = SpellBoosts.WithLevel(packed, bb, lb);
                    if (!_seenPacked.Add(packed)) continue;
                    AddSpell(p, d, packed, tgt, tile, pr, key ^ (packed * 7919));
                }
            }
        }

        /// <summary>Entre pousos que valem o mesmo, o trajeto mais curto (2026-12-25). Antes ganhava o menor x: quem vinha da direita passava do alvo.</summary>
        private static long Shorter(int value, int dx, int dy)
        {
            int ax = Mathf.Abs(dx), ay = Mathf.Abs(dy);
            return value * 65536L - Mathf.Max(ax, ay) * 256L - (ax + ay);
        }

        /// <summary>Melhor pouso do Salto colado em <paramref name="goal"/> com o alcance <paramref name="reach"/> (ou o mais perto dele).</summary>
        private bool BestLeapLanding(SimPlan p, int self, int goal, int reach, int startT, out Vector2Int best, out int gapAfter, out int adjEnemies)
        {
            var s = _s; var u = s.Units[self];
            best = p.ProjAnchor; gapAfter = int.MaxValue; adjEnemies = 0;
            long bestV = long.MinValue;
            var g = s.Units[goal];
            for (int dx = -reach; dx <= reach; dx++)
            for (int dy = -reach; dy <= reach; dy++)
            {
                var a = new Vector2Int(p.ProjAnchor.x + dx, p.ProjAnchor.y + dy);
                if (a == p.ProjAnchor || !s.Shared.Terrain.InBounds(a, u.Fp)) continue;
                if (!CellAllowed(self, a, u.Fp, startT)) continue;
                if (BodyOverlapsAnyone(self, a, u.Fp)) continue;
                int gap = RouteGap(a, u.Fp, g);   // pousar atrás do penhasco não "chega perto": conta a rota que falta andar
                int adj = 0;
                for (int i = 0; i < s.Count; i++)
                    if (!s.Units[i].IsDead && s.Shared.Hostile(self, i) && SimRules.Gap(a, u.Fp, s.Units[i].Anchor, s.Units[i].Fp) <= 1) adj++;
                long v = Shorter(-gap * 1000 + adj * 200 - _opp.Threat(self, a, u.Fp) * 5, dx, dy);
                if (v <= bestV) continue;
                // Só pousa onde a reta chega (2026-12-20): parede, penhasco, árvore ou Muralha no caminho param o corpo antes
                // (DashRule). Conferido só para quem ganharia, que é barato: o trajeto que falha para cedo.
                if (p.LeapLandingBodies(p.ProjAnchor, a, reach) != a) continue;
                bestV = v; best = a; gapAfter = gap; adjEnemies = adj;
            }
            return best != p.ProjAnchor;
        }

        /// <summary>
        /// 2026-12-07 (Marcus: "defesa mágica contra dano físico" e "demoram muito para atacar"): regras fixas, não pontos.
        /// Escudo só com quem causa aquele dano; um preparo por plano; com alvo ao alcance, bate antes de se defender.
        /// </summary>
        private bool PrepAllowed(SimPlan p, int self, SpellEffect fx)
        {
            var s = _s; var u = s.Units[self];
            bool anyMage = false, anyPhysical = false, inReach = false, attacked = false;
            for (int k = 0; k < p.Count; k++)
            {
                var a = p.Actions[k];
                if (a.Type == ActionType.Attack) attacked = true;
                else if (a.Type == ActionType.Spell && a.Def != null && SpellResolver.IsPrep(a.Def.effect) && a.Def.BoostLevel(SpellBoost.Share) == 0) return false;
            }
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(self, i)) continue;
                if (EnemyProfile.Of(s, i, self, p.ProjAnchor).Caster) anyMage = true; else anyPhysical = true;
                if (SimRules.Gap(p.ProjAnchor, u.Fp, e.Anchor, e.Fp) <= u.RangeFrom(s.Consts, s.Shared.Terrain, p.ProjAnchor, e.Anchor, e.Fp)) inReach = true;
            }
            if (fx == SpellEffect.PrepMagicShield && !anyMage) return false;
            if (fx == SpellEffect.PrepStoneSkin && !anyPhysical) return false;
            bool defensive = fx == SpellEffect.PrepStoneSkin || fx == SpellEffect.PrepMagicShield || fx == SpellEffect.PrepFlow;
            return !(defensive && inReach && !attacked);
        }

        private void GenSpells(SimPlan p, int self, BeastRole role, bool low, int goal, int startT)
        {
            var s = _s; var u = s.Units[self]; var c = s.Consts;
            bool inMelee = OpponentModel.InHostileMeleeReach(s, self, p.ProjAnchor, u.Fp);
            int nearest = NearestHostile(self, p.ProjAnchor, u.Fp, out int nearGap);
            for (int k = 0; k < _known.Count; k++)
            {
                var d = _known[k];
                if (p.ProjMana < d.ManaPart || p.ProjSta < d.StaminaPart) continue;
                if (SpellResolver.IsPrep(d.effect) && !PrepAllowed(p, self, d.effect)) continue;
                int key = 5000 + k * 64;
                int style = d.IsPhysical ? 80 : 0;
                if (IgnoresDefense(d)) style += 60;
                if (IsIntScalingDamage(d)) style -= 70;
                // conjuração não física no alcance corpo a corpo provoca (e pode ser interrompida): conjuradora/suporte
                // com saída (andar para fora ou Salto) não conjura dano/controle ali; a cura fica (pode salvar alguém)
                if (!d.IsPhysical && inMelee)
                {
                    style -= 250;
                    bool fragile = role == BeastRole.Caster || role == BeastRole.Support;
                    if (fragile && d.effect != SpellEffect.Heal && d.effect != SpellEffect.Push && (_canLeaveMelee || KnowsEscape(p))) continue;   // a Rajada é a ferramenta dela para se livrar de quem colou
                }
                switch (d.effect)
                {
                    case SpellEffect.Damage: case SpellEffect.Push: case SpellEffect.CancelMove: case SpellEffect.DrainMana:
                    {
                        for (int i = 0; i < s.Count; i++)
                        {
                            var e = s.Units[i];
                            if (e.IsDead || !s.Shared.Hostile(self, i)) continue;
                            if (d.effect == SpellEffect.DrainMana && e.Mana <= 0) continue;
                            int reach = ReachTo(p, u, d, e.Anchor, e.Fp);
                            int g = SimRules.Gap(p.ProjAnchor, u.Fp, e.Anchor, e.Fp);
                            if (g > reach) continue;
                            // 2026-12-06 (Marcus): magia de dano que escala com INT só quando passa bem da defesa mágica
                            // (com o Perfurante que a fera pode pagar). Bruto/Escaramuçador nunca: usam físicas.
                            // (no teste de jogo o Bruto jogava Brasa: 0 de dano + Queimando. Qualquer dano mágico que cresce
                            // com INT, mesmo com queimadura, conta aqui; Bruto/Escaramuçador nunca usam.)
                            bool intDamage = !d.IsPhysical && d.potFactor > 0f
                                && (d.effect == SpellEffect.Damage || d.effect == SpellEffect.Push || d.effect == SpellEffect.CancelMove);
                            // Rajada (2026-12-27): vale pela batida, por puxar para quem bate e por afastar quem colou, também no Bruto e no Escaramuçador.
                            bool wind = d.effect == SpellEffect.Push; int blow = wind ? Wind(p, self, d, i) : 0; bool worth = wind && (blow >= 3 || _windPull > 0);
                            if (intDamage && !worth)
                            {
                                if (role == BeastRole.Brute || role == BeastRole.Skirmisher || role == BeastRole.None) continue;
                                int amount = SimRules.SpellAmount(c, u.Info, u.S, d);
                                int pierceLv = MaxLv(d, SpellBoost.Pierce, role);
                                int def = Mathf.RoundToInt(e.S.MagDef * Mathf.Max(0f, 1f - SpellBoosts.PiercePart * pierceLv));
                                // queimadura ainda vale para a conjuradora mesmo sem passar da defesa (o DoT ignora defesa)
                                if (amount - def + blow < 3 && d.appliesStatus != "Burning" && !(wind && _windAway)) continue;
                            }
                            int clustered = 0;
                            if (d.area > 0)
                            {
                                var ce = SimRules.Center(e.Anchor, e.Fp);
                                int r = SimRules.AreaRadius(c, d);
                                for (int j = 0; j < s.Count; j++)
                                    if (!s.Units[j].IsDead && s.Shared.Hostile(self, j) && SimRules.Gap(s.Units[j].Anchor, s.Units[j].Fp, ce, 1) <= r) clustered++;
                            }
                            int prior = 200 + style + (i == goal ? 80 : 0) + clustered * 60 - (low ? 100 : 0);
                            if (d.effect == SpellEffect.DrainMana) prior += e.Info.BestDamageSpell != null ? 60 : -100;
                            AddRecipes(p, d, wind ? PushPairs : DamagePairs, role, i, e.Anchor, prior + 25 * blow, key + i, NoShare, clustered);
                        }
                        break;
                    }
                    case SpellEffect.Heal:
                    {
                        for (int i = 0; i < s.Count; i++)
                        {
                            var a = s.Units[i];
                            if (a.IsDead || s.Shared.Hostile(self, i)) continue;
                            long maxC = Mathf.Max(1, a.S.MaxHp) * 100L;
                            long miss = maxC - a.Hp;
                            if (miss * 100 < maxC * 15 && a.BurnTicks <= 0) continue;   // ninguém ferido o bastante
                            if (i < _bb.HealCommittedBy.Length && _bb.HealCommittedBy[i] >= 0 && _bb.HealCommittedBy[i] != self) continue;
                            // 2026-12-06: em si mesma, a âncora é a do FIM do plano (recuar e depois curar); aliada: a
                            // âncora dela no tick da conjuração segundo a reserva no quadro (ela pode estar andando), senão a de agora.
                            var at = i == self ? p.ProjAnchor : _bb.PositionAt(i, startT, a.Anchor);
                            if (i != self && SimRules.Gap(p.ProjAnchor, u.Fp, at, a.Fp) > ReachTo(p, u, d, at, a.Fp)) continue;
                            int near = 0; for (int j = 0; j < s.Count; j++) { var o = s.Units[j]; if (j != i && !o.IsDead && !s.Shared.Hostile(self, j) && o.Hp * 100 < Mathf.Max(1, o.S.MaxHp) * 8500L && SimRules.Gap(j == self ? p.ProjAnchor : o.Anchor, o.Fp, at, a.Fp) <= SimRules.AreaRadius(c, d)) near++; }   // aliada ferida encostada no alvo também é curada
                            int prior = 250 + (int)(miss * 400 / maxC) + style + (low && i == self ? 200 : 0) + near * 30;
                            AddRecipes(p, d, HealPairs, role, i, at, prior, key + i, NoShare);
                        }
                        break;
                    }
                    case SpellEffect.PrepFury: case SpellEffect.PrepStoneSkin: case SpellEffect.PrepMagicShield: case SpellEffect.PrepFlow: case SpellEffect.PrepCurve:
                    {
                        if (AlreadyHas(u, d.effect) || PlanHas(p, d.effect)) break;
                        // 2026-12-06: o Compartilhar de uma aliada já cobre esta fera — não repete o buff em si
                        if (_bb.BuffCommittedByOther(self, self, d.effect)) break;
                        if (d.effect == SpellEffect.PrepCurve && u.AttackRange(c) <= 1) break;
                        if (d.effect == SpellEffect.PrepFury && nearGap > u.AttackRange(c) + 2 * p.ProjMoveStep()) break;
                        // receptores por nível de Compartilhar (nível N alcança aliadas a Gap ≤ N: SpellResolver/SimExecutor)
                        _shareRecv[0] = 0; _shareRecv[1] = 0; _shareRecv[2] = 0; _shareRecv[3] = 0;
                        for (int j = 0; j < s.Count; j++)
                        {
                            var al = s.Units[j];
                            if (j == self || al.IsDead || s.Shared.Hostile(j, self)) continue;
                            if (_bb.BuffCommittedByOther(j, self, d.effect)) continue;   // o próprio compromisso não conta
                            int g = SimRules.Gap(p.ProjAnchor, u.Fp, al.Anchor, al.Fp);
                            for (int lv = Mathf.Max(1, g); lv <= 3; lv++) _shareRecv[lv]++;
                        }
                        int threat = _opp.Threat(self, p.ProjAnchor, u.Fp);
                        int prior = 120 + style + (threat > 0 ? 80 : -80) + _shareRecv[2] * 40;
                        AddRecipes(p, d, PrepPairs, role, -1, p.ProjAnchor, prior, key, _shareRecv);
                        break;
                    }
                    case SpellEffect.Leap: case SpellEffect.Teleport:
                    {
                        if (d.effect == SpellEffect.Teleport && Caged(s, self, p.ProjAnchor))
                        {   // presa pela Muralha (2026-12-26, Marcus): quem sabe o Passo do vento sai por ele, para onde volta a alcançar alguém
                            for (int rg = 0, maxRg = MaxLv(d, SpellBoost.Range, role); rg <= maxRg; rg++)
                            {
                                int packed = rg > 0 ? SpellBoosts.WithLevel(0, SpellBoost.Range, rg) : 0;
                                if (!WayOut(p, self, goal, p.ReachAtEnd(Def(d.id, packed)), startT, out var free)) continue;
                                AddSpell(p, d, packed, -1, free, 520 + style - rg * 15, key + rg); break;
                            }
                            break;
                        }
                        bool escape = low || ((role == BeastRole.Caster || role == BeastRole.Support) && inMelee);
                        if (escape)
                        {
                            // fugir: o ponto alcançável mais longe dos inimigos (Alcance amplia a fuga)
                            int maxRg = MaxLv(d, SpellBoost.Range, role);
                            for (int rg = 0; rg <= maxRg; rg++)
                            {
                                int packed = rg > 0 ? SpellBoosts.WithLevel(0, SpellBoost.Range, rg) : 0;
                                var bd = Def(d.id, packed);
                                int reach = d.effect == SpellEffect.Leap ? Mathf.Max(1, Mathf.RoundToInt(p.ProjMoveStep() * bd.multiplier)) : p.ReachAtEnd(bd);
                                Vector2Int bestA = p.ProjAnchor; long bestV = long.MinValue;
                                for (int dx = -reach; dx <= reach; dx++)
                                for (int dy = -reach; dy <= reach; dy++)
                                {
                                    var a = new Vector2Int(p.ProjAnchor.x + dx, p.ProjAnchor.y + dy);
                                    if (a == p.ProjAnchor || !(d.effect == SpellEffect.Teleport ? s.Shared.Terrain.LandFits(a, u.Fp) : s.Shared.Terrain.InBounds(a, u.Fp))) continue;
                                    if (!CellAllowed(self, a, u.Fp, startT)) continue;
                                    if (BodyOverlapsAnyone(self, a, u.Fp)) continue;
                                    NearestHostile(self, a, u.Fp, out int ng);
                                    long v = Shorter(Mathf.Min(ng, 30) * 100 - _opp.Threat(self, a, u.Fp) * 20, dx, dy);
                                    if (v <= bestV) continue;
                                    // Dash só foge por onde a reta chega (DashRule); o Passo do vento atravessa.
                                    if (d.effect == SpellEffect.Leap && p.LeapLandingBodies(p.ProjAnchor, a, reach) != a) continue;
                                    bestV = v; bestA = a;
                                }
                                if (bestA == p.ProjAnchor) continue;
                                AddSpell(p, d, packed, -1, bestA, 350 + style - rg * 15, key + rg);
                            }
                            break;
                        }
                        if (d.effect == SpellEffect.Teleport)
                        {   // subir numa pedra, Muralha ou crista para atirar de cima (2026-12-27)
                            if (goal >= 0 && (role == BeastRole.Caster || !u.Info.Melee) && HighSpot(p, self, goal, p.ReachAtEnd(d), startT, out var peak, out int up)) AddSpell(p, d, 0, -1, peak, 220 + style + up * 60, key);
                            break;
                        }
                        // 2026-12-06 (Marcus): Salto OFENSIVO com incrementos — o Alcance que falta para pousar colado no
                        // alvo e o Impacto (dano de pouso STR+AGI + trava o passo).
                        if (d.effect != SpellEffect.Leap || goal < 0 || role == BeastRole.Caster || role == BeastRole.Support) break;
                        int gNow = SimRules.Gap(p.ProjAnchor, u.Fp, s.Units[goal].Anchor, s.Units[goal].Fp);
                        // Já alcança com a arma (2026-12-25; antes só parava colado): golpear basta, o Dash gastaria Mana para nada.
                        if (gNow <= u.RangeFrom(c, s.Shared.Terrain, p.ProjAnchor, s.Units[goal].Anchor, s.Units[goal].Fp)) break;
                        int maxR = MaxLv(d, SpellBoost.Range, role), maxI = MaxLv(d, SpellBoost.Impact, role);
                        bool landed = false;
                        for (int rg = 0; rg <= maxR && !landed; rg++)
                        {
                            int baseP = rg > 0 ? SpellBoosts.WithLevel(0, SpellBoost.Range, rg) : 0;
                            var bd = Def(d.id, baseP);
                            int reach = Mathf.Max(1, Mathf.RoundToInt(p.ProjMoveStep() * bd.multiplier));
                            if (!BestLeapLanding(p, self, goal, reach, startT, out var land, out int gapAfter, out int adj)) continue;
                            landed = gapAfter <= 1;
                            // não colou nem com o alcance máximo: só vale para encurtar uma distância grande (como antes)
                            if (!landed && (rg < maxR || gNow <= u.AttackRange(c) + p.ProjMoveStep())) continue;
                            for (int im = 0; im <= (landed ? maxI : 0); im++)
                            {
                                int packed = im > 0 ? SpellBoosts.WithLevel(baseP, SpellBoost.Impact, im) : baseP;
                                int prior = 200 + style - rg * 12 + (landed ? 120 : 0) + (im > 0 ? 90 + adj * 50 : 0) + (goal == _bb.FocusTarget ? 40 : 0);
                                AddSpell(p, d, packed, -1, land, prior, key + rg * 4 + im);
                            }
                        }
                        break;
                    }
                    case SpellEffect.ZoneLava: case SpellEffect.ZoneMud: case SpellEffect.ZoneSteam: case SpellEffect.ZoneSandstorm:
                    {
                        int r = SimRules.AreaRadius(c, d);
                        for (int i = 0; i < s.Count; i++)
                        {
                            var e = s.Units[i];
                            if (e.IsDead || !s.Shared.Hostile(self, i)) continue;
                            var center = SimRules.Center(e.Anchor, e.Fp);
                            if (SimRules.Gap(p.ProjAnchor, u.Fp, center, 1) > ReachTo(p, u, d, e.Anchor, e.Fp)) continue;
                            // nunca jogar zona em cima de aliada (nem da linha dela, nem de quem conjura no caso da lama/tempestade)
                            if (_bb.AreaHitsAllies(self, center.x - r, center.y - r, center.x + r, center.y + r, false, startT)) continue;
                            if (d.effect != SpellEffect.ZoneLava && SimRules.Gap(p.ProjAnchor, u.Fp, center, 1) <= r) continue;
                            if (d.effect == SpellEffect.ZoneSandstorm && e.AttackRange(c) <= 1 && e.Info.BestDamageSpell == null) continue;
                            if (d.effect == SpellEffect.ZoneSteam && !e.Info.Melee) continue;
                            var tile = center - new Vector2Int(u.Fp / 2, u.Fp / 2);   // AimCenter = tile + fp/2
                            int prior = 140 + style + (i == goal ? 40 : 0);
                            AddRecipes(p, d, ZonePairs, role, -1, tile, prior, key + i, NoShare);
                        }
                        break;
                    }
                    case SpellEffect.Foresight:
                    {
                        if (_cfg.Tier < 3 || u.ForesightPlans > 0 || PlanHas(p, SpellEffect.Foresight)) break;
                        if (p.ProjMana - d.ManaPart < ManaTarget(u) || inMelee) break;
                        AddSpell(p, d, 0, -1, p.ProjAnchor, 60 + style, key);
                        break;
                    }
                    // Muralha (Barrier): não gerada — linha de tiro das aliadas e esmagamento exigem peças planejadas.
                }
            }
        }

        private bool KnowsEscape(SimPlan p)
        {
            for (int k = 0; k < _known.Count; k++)
                if (_known[k].effect == SpellEffect.Leap && p.ProjMana >= _known[k].ManaPart && p.ProjSta >= _known[k].StaminaPart) return true;
            return false;
        }

        private bool BodyOverlapsAnyone(int self, Vector2Int a, int fp)
        {
            var s = _s;
            for (int i = 0; i < s.Count; i++)
            {
                if (i == self || s.Units[i].IsDead) continue;
                if (SimRules.Overlap(a, fp, s.Units[i].Anchor, s.Units[i].Fp)) return true;
            }
            return false;
        }

        private static bool AlreadyHas(SimUnit u, SpellEffect e)
        {
            switch (e)
            {
                case SpellEffect.PrepFury: return u.FuryPotency > 0;
                case SpellEffect.PrepStoneSkin: return u.StoneSkinRounds > 0 && u.PhysBarrier > 0;
                case SpellEffect.PrepMagicShield: return u.MagicShieldRounds > 0 && u.MagicBarrier > 0;
                case SpellEffect.PrepFlow: return u.PerfectDodges > 0;
                case SpellEffect.PrepCurve: return u.CurveReady;
            }
            return false;
        }

        private static bool PlanHas(SimPlan p, SpellEffect e)
        {
            for (int i = 0; i < p.Count; i++) if (p.Actions[i].Type == ActionType.Spell && p.Actions[i].Def != null && p.Actions[i].Def.effect == e) return true;
            return false;
        }
    }
}
