// AI/Search/BeastSearch.cs
// Busca em feixe ("anytime", orçada) para UMA fera, dado o quadro do time (2026-12-06).
//  • Raízes = posturas (Neutra só no tier ≥ 3 e penalizada; tier 1 = 3 melhores pelo papel + a atual).
//  • Camadas: profundidade 1, 2, … (aprofundamento iterativo): cada plano do feixe é estendido pelos candidatos do
//    CandidateGen; cada filho é uma FOLHA = SimExecutor.RunRound com os planos provisórios das aliadas + oponentes
//    reativos (variante principal), nota do Evaluator. Os melhores de cada camada são reavaliados com TODAS as
//    variantes de oponente (mistura de arquétipos só no topo do feixe).
//  • Orçamento em FOLHAS (cada ordem de iniciativa e cada variante simulada conta 1). Para EXATAMENTE no orçamento:
//    mesmo estado → mesmo plano (determinístico; o tempo só decide QUANDO termina, nunca O QUE acha).
//  • Run() é um iterador: cada MoveNext faz no máximo uma folha (o diretor fatia por tempo de quadro).
//  • Guarda o melhor plano e até 3 alternativas distintas (para os erros propositais dos tiers baixos).

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public struct ScoredAlt
    {
        public SimPlan Plan;
        public long Score;
        public int SelfDeath;             // ‰
        public int Hash;
    }

    public sealed class BeastSearch
    {
        private SimState _s;
        private AiConfig _cfg;
        private CandidateGen _gen;
        private Evaluator _ev;
        private OpponentModel _opp;
        private TeamBlackboard _bb;
        private readonly SimOutcome _out = new SimOutcome();
        private readonly List<Cand> _cands = new List<Cand>(64);
        private readonly Stack<SimPlan> _free = new Stack<SimPlan>();
        private readonly List<Node> _layer = new List<Node>();
        private readonly List<Node> _next = new List<Node>();
        private readonly HashSet<int> _seen = new HashSet<int>();
        private readonly List<ScoredAlt> _alts = new List<ScoredAlt>(4);

        private struct Node
        {
            public SimPlan Plan;
            public long Score;            // nota rápida (variante principal) + estilo
            public int Root;
            public int Death;             // ‰ de morte própria (nota rápida)
        }

        public int Self { get; private set; }
        public uint UnitId { get; private set; }
        public int LeavesUsed { get; private set; }
        public int Budget { get; private set; }
        /// <summary>Melhor plano achado (cópia própria; nunca null depois de Seed).</summary>
        public SimPlan Best { get; private set; }
        public long BestScore { get; private set; } = long.MinValue;
        public int BestDeath { get; private set; }
        /// <summary>Muda a cada troca do melhor (para a reprodução do pensamento).</summary>
        public int BestVersion { get; private set; }
        public IReadOnlyList<ScoredAlt> Alternatives => _alts;
        public bool IgnoreFocus;          // erro proposital: não coordena o foco

        public void Setup(SimState s, AiConfig cfg, CandidateGen gen, Evaluator ev, OpponentModel opp, TeamBlackboard bb)
        {
            _s = s; _cfg = cfg; _gen = gen; _ev = ev; _opp = opp; _bb = bb;
        }

        // ================================================================ avaliação

        /// <summary>Nota de um plano: média ponderada das variantes de oponente (todas se <paramref name="full"/>).</summary>
        public long Evaluate(SimPlan p, SimPlan[] team, int slot, bool full, out int selfDeath)
        {
            // 2026-12-06: reação padrão/modo escolhidos ANTES de simular (a mesma regra do Finalize) — senão a folha
            // simulava Default/None e a fera reagia diferente no jogo (ex.: ProtectCast numa conjuração longa).
            TeamPlanner.ChooseReaction(_s, _opp, Self, p);
            team[slot] = p;
            bool vision = _s.Units[Self].ForesightPlans > 0;
            var vars = _opp.Variants(vision);
            int orders = _cfg.Tier >= 2 ? 3 : 1;
            long sum = 0; long wsum = 0; long death = 0;
            int nv = full ? vars.Count : 1;
            for (int v = 0; v < nv; v++)
            {
                var vr = vars[v];
                int w = nv == 1 ? 1000 : vr.Weight;
                if (w <= 0) continue;
                SimExecutor.RunRound(_s, team, vr.Set, _out, orders);
                LeavesUsed += Mathf.Max(1, _out.Orders);
                sum += _ev.Score(_out, Self) * w;
                death += (long)_ev.DeathOf(_out, Self) * w;
                wsum += w;
            }
            if (wsum <= 0) wsum = 1;
            selfDeath = (int)(death / wsum);
            return sum / wsum + _ev.PlanStyle(p, Self);
        }

        private SimPlan Rent() => _free.Count > 0 ? _free.Pop() : new SimPlan();
        private void Return(SimPlan p) { if (p != null && p != Best) _free.Push(p); }

        private void Offer(SimPlan p, long score, int death)
        {
            int h = p.ComputeHash();
            p.Score = score; if (!p.Idle && (_full == null || score > _fullScore || (score == _fullScore && h < _full.StableHash))) { _full = p.CopyTo(_full ?? new SimPlan()); _full.StableHash = h; _fullScore = score; _fullDeath = death; }
            bool better = Best == null || score > BestScore || (score == BestScore && h < Best.StableHash);
            if (better)
            {
                if (Best == null || Best.StableHash != h) BestVersion++;
                Best = p.CopyTo(Best ?? new SimPlan());
                Best.StableHash = h; Best.Score = score;
                BestScore = score; BestDeath = death;
            }
            // alternativas: top-3 distintas por nota
            for (int i = 0; i < _alts.Count; i++)
                if (_alts[i].Hash == h)
                {
                    if (score > _alts[i].Score) { var a = _alts[i]; a.Score = score; a.SelfDeath = death; _alts[i] = a; SortAlts(); }
                    return;
                }
            if (_alts.Count < 3 || score > _alts[_alts.Count - 1].Score)
            {
                var copy = p.CopyTo(new SimPlan()); copy.StableHash = h; copy.Score = score;
                if (_alts.Count >= 3) _alts.RemoveAt(_alts.Count - 1);
                _alts.Add(new ScoredAlt { Plan = copy, Score = score, SelfDeath = death, Hash = h });
                SortAlts();
            }
        }

        private void SortAlts() => _alts.Sort((a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Hash.CompareTo(b.Hash));

        // ================================================================ raízes

        /// <summary>Posturas candidatas (ordem fixa). Tier 1: 3 pelo papel + a atual (se não Neutra).</summary>
        public static List<Posture> Roots(SimUnit u, AiConfig cfg)
        {
            var list = new List<Posture>(8);
            var prior = RolePostures(u);
            if (cfg.Tier <= 1)
            {
                for (int i = 0; i < prior.Length && list.Count < 3; i++) if (!list.Contains(prior[i])) list.Add(prior[i]);
                if (u.Posture != Posture.Neutral && !list.Contains(u.Posture)) list.Add(u.Posture);
                return list;
            }
            for (int i = 0; i < prior.Length; i++) if (!list.Contains(prior[i])) list.Add(prior[i]);
            for (int p = 1; p < 7; p++) if (!list.Contains((Posture)p)) list.Add((Posture)p);
            if (cfg.Tier >= 3) list.Add(Posture.Neutral);   // penalizada no Evaluator
            return list;
        }

        /// <summary>Posturas preferidas do papel, já ajustadas pelo estado (HP baixo → Defensiva; Mana baixa → Serena).</summary>
        public static Posture[] RolePostures(SimUnit u)
        {
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            bool hurt = u.Hp * 2 < maxC;
            bool lowMana = u.S.MaxMana > 0 && u.Mana * 2 < u.S.MaxMana;
            switch (CandidateGen.RoleOf(u.Info))
            {
                case BeastRole.Caster:
                    return lowMana ? new[] { Posture.Serene, Posture.Concentrated, Posture.Defensive }
                                   : new[] { Posture.Concentrated, Posture.Serene, Posture.Defensive };
                case BeastRole.Support:
                    return hurt ? new[] { Posture.Defensive, Posture.Serene, Posture.Concentrated }
                                : new[] { Posture.Serene, Posture.Concentrated, Posture.Defensive };
                case BeastRole.Skirmisher:
                    return hurt ? new[] { Posture.Defensive, Posture.Agile, Posture.Focused }
                                : new[] { Posture.Agile, Posture.Focused, Posture.Aggressive };
                default:
                    return hurt ? new[] { Posture.Defensive, Posture.Aggressive, Posture.Focused }
                                : new[] { Posture.Aggressive, Posture.Defensive, Posture.Focused };
            }
        }

        // ================================================================ baseline

        /// <summary>
        /// Plano guloso barato (legado BeastCharge em SimPlan): postura do papel, Bálsamo em si se muito ferida,
        /// aproxima do alvo guardando um golpe e golpeia o que couber. Sempre legal.
        /// </summary>
        public static SimPlan Greedy(SimState s, int self, AiConfig cfg, TeamBlackboard bb, SimPlan into = null)
        {
            var u = s.Units[self]; var c = s.Consts;
            var p = (into ?? new SimPlan()).Begin(s, self, RolePostures(u)[0]);
            int target = bb != null && bb.FocusTarget >= 0 && !s.Units[bb.FocusTarget].IsDead ? bb.FocusTarget : -1;
            if (target < 0) target = OpponentPolicy.NearestHostile(s, self, out _);
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            if (u.Hp * 100 < maxC * 35 && p.CanAddSpell("Balm", 0, self, p.ProjAnchor)) p.AddSpell("Balm", 0, self, p.ProjAnchor);
            if (target < 0) { TopUp(s, self, p, bb); return p; }
            int caster = EnemyProfile.CasterInReach(s, self, p.ProjAnchor);
            if (caster >= 0) target = caster;
            target = CandidateGen.OnFoot(s, self, p.ProjAnchor, target); bool above = CandidateGen.Above(s, self, target);
            var t = s.Units[target];
            int Short(Vector2Int a) => SimRules.Gap(a, u.Fp, t.Anchor, t.Fp) - u.RangeFrom(c, s.Shared.Terrain, a, t.Anchor, t.Fp);   // quanto falta para bater dali, com o terreno alto
            int atk = SimRules.ActionTicks(c, u.Info, u.Info.P[(int)p.Posture], ActionType.Attack, false, null);
            int moveT = Mathf.Max(1, c.TicksMove);
            for (int guard = 0; guard < 8 && p.TicksLeft - atk >= moveT; guard++)
            {
                int here = Short(p.ProjAnchor);
                if (here <= 0) break;
                var r = s.Shared.Terrain.ReachableMove(p.ProjAnchor, p.ProjMoveStep(), u.Fp);
                Vector2Int best = p.ProjAnchor; int bg = here;
                for (int i = 0; i < r.Length; i++)
                {
                    var a = r[i];
                    if (BodyAt(s, self, a)) continue;
                    if (bb != null && (bb.CellConflict(self, a, u.Fp, p.StartTicks + p.TicksUsed, TeamBlackboard.Forever) || bb.HazardAt(self, a, u.Fp, p.StartTicks + p.TicksUsed) > 0)) continue;
                    int g = Short(a);
                    if (g < bg || (g == bg && best != p.ProjAnchor && (a.x < best.x || (a.x == best.x && a.y < best.y)))) { bg = g; best = a; }
                }
                if (best == p.ProjAnchor || !p.CanAddMove(best)) break;
                p.AddMove(best);
            }
            if (Short(p.ProjAnchor) <= (above ? 0 : 1))   // quem está no alto não vem até a arma: esperar por ele é bater no vazio
            {
                for (int guard = 0; guard < 8 && p.CanAddAttack(AttackMode.Unit, target, false, false); guard++)
                    p.AddAttack(AttackMode.Unit, target, t.Anchor, false, false, false);
            }
            else
            {
                for (int guard = 0; guard < 8 && p.TicksLeft >= moveT; guard++)
                {
                    var r = s.Shared.Terrain.ReachableMove(p.ProjAnchor, p.ProjMoveStep(), u.Fp);
                    Vector2Int best = p.ProjAnchor; int bg = Short(p.ProjAnchor);
                    for (int i = 0; i < r.Length; i++)
                    {
                        if (BodyAt(s, self, r[i])) continue; int g = Short(r[i]);
                        if (bb != null && (bb.CellConflict(self, r[i], u.Fp, p.StartTicks + p.TicksUsed, TeamBlackboard.Forever) || bb.HazardAt(self, r[i], u.Fp, p.StartTicks + p.TicksUsed) > 0)) continue;
                        if (g < bg) { bg = g; best = r[i]; }
                    }
                    if (best == p.ProjAnchor || !p.CanAddMove(best)) break;
                    p.AddMove(best);
                }
                for (int guard = 0; above && guard < 8 && p.CanAddAttack(AttackMode.Tile, -1, false, false) && CandidateGen.PerchToBreak(s, p, self, target, out var stone); guard++)
                    p.AddAttack(AttackMode.Tile, -1, stone, false, false, false);
            }
            TopUp(s, self, p, bb); return p;
        }

        /// <summary>
        /// Nenhuma fera fica parada (2026-12-27, Marcus): o que sobrou do round vira golpe em quem está ao alcance, passo na direção do alvo, ou Concentrar e Respirar. Conta
        /// barata, sem simular, para o plano guloso, a alternativa do erro proposital e a busca cortada pelo prazo; a busca inteira escolhe o preenchimento simulando (Run).
        /// Não anda para a lava nem para o lugar de outra fera (<paramref name="bb"/>), e muito ferida não anda na direção de ninguém: junta recurso onde o plano a deixou.
        /// </summary>
        public static void TopUp(SimState s, int self, SimPlan p, TeamBlackboard bb = null)
        {
            p.TrimWaits(); var u = s.Units[self]; bool low = u.Hp < (long)u.S.MaxHp * s.Consts.RetreatHpPct;
            for (int guard = 0; guard < SimPlan.MaxActions && p.TicksLeft > 0 && p.Count < SimPlan.MaxActions; guard++)
            {
                if (StrikeFrom(s, self, p, bb) is int foe && foe >= 0) { p.AddAttack(AttackMode.Unit, foe, s.Units[foe].Anchor, false, false, false); continue; }
                if (!low && Approach(s, self, p, bb) is Vector2Int to && p.CanAddMove(to)) { p.AddMove(to); continue; }
                if (p.NeedsMana && p.CanAddConcentrate()) p.AddConcentrate(); else if (p.CanAddBreathe()) p.AddBreathe(); else break;
            }
            if (p.Count == 0 && p.CanAddWait()) p.AddWait(1);
        }

        /// <summary>Casas que faltam para o golpe pegar o alvo saindo de <paramref name="a"/> (0 ou menos = pega), já com o terreno alto.</summary>
        private static int ShortOf(SimState s, SimUnit u, Vector2Int a, int target) { var t = s.Units[target]; return SimRules.Gap(a, u.Fp, t.Anchor, t.Fp) - u.RangeFrom(s.Consts, s.Shared.Terrain, a, t.Anchor, t.Fp); }
        /// <summary>Há outro corpo neste lugar agora? O round corta a andada nele.</summary>
        private static bool BodyAt(SimState s, int self, Vector2Int a) { var u = s.Units[self]; for (int i = 0; i < s.Count; i++) if (i != self && !s.Units[i].IsDead && SimRules.Overlap(a, u.Fp, s.Units[i].Anchor, s.Units[i].Fp)) return true; return false; }
        /// <summary>O golpe chega nele saindo de onde o plano termina? Mesma conta do simulador (SimExecutor.Strikes): alcance, cobertura e Muralha no caminho.</summary>
        private static bool Lands(SimState s, int self, Vector2Int a, int i)
        {
            var u = s.Units[self]; var t = s.Units[i]; if (t.IsDead || !s.Shared.Hostile(self, i) || ShortOf(s, u, a, i) > 0) return false;
            return SimRules.Gap(a, u.Fp, t.Anchor, t.Fp) <= 1 || (!s.Shared.Terrain.ShotBlocked(a, u.Fp, t.Anchor, t.Fp) && s.Field.BarrierOnLine(a, u.Fp, t.Anchor, t.Fp) < 0);
        }
        /// <summary>Em quem bater do lugar em que o plano termina: quem ele já vinha batendo, o alvo do time, ou o mais perto dali. −1 = ninguém.</summary>
        private static int StrikeFrom(SimState s, int self, SimPlan p, TeamBlackboard bb)
        {
            var a = p.ProjAnchor; int pick = -1, gap = int.MaxValue; for (int k = p.Count - 1; k >= 0 && pick < 0; k--) if (p.Actions[k].Type == ActionType.Attack && p.Actions[k].TargetIdx >= 0 && Lands(s, self, a, p.Actions[k].TargetIdx)) pick = p.Actions[k].TargetIdx;
            if (pick < 0 && bb != null && bb.FocusTarget >= 0 && bb.FocusTarget < s.Count && Lands(s, self, a, bb.FocusTarget)) pick = bb.FocusTarget;
            if (pick < 0) for (int i = 0; i < s.Count; i++) if (Lands(s, self, a, i)) { int g = SimRules.Gap(a, s.Units[self].Fp, s.Units[i].Anchor, s.Units[i].Fp); if (g < gap) { gap = g; pick = i; } }
            return pick >= 0 && p.CanAddAttack(AttackMode.Unit, pick, false, false) ? pick : -1;
        }
        /// <summary>O passo que mais aproxima do inimigo mais perto de onde o plano termina, pelo caminho mais curto, numa casa livre e sem perigo. null = já está ao alcance, ou nada aproxima.</summary>
        private static Vector2Int? Approach(SimState s, int self, SimPlan p, TeamBlackboard bb)
        {
            var u = s.Units[self]; int target = -1, far = int.MaxValue; for (int i = 0; i < s.Count; i++) if (!s.Units[i].IsDead && s.Shared.Hostile(self, i)) { int g = SimRules.Gap(p.ProjAnchor, u.Fp, s.Units[i].Anchor, s.Units[i].Fp); if (g < far) { far = g; target = i; } }
            if (target < 0) return null; target = CandidateGen.OnFoot(s, self, p.ProjAnchor, target); if (target < 0 || Lands(s, self, p.ProjAnchor, target)) return null; var t = s.Units[target];
            // Por onde se anda, não em linha reta: atrás de uma parede, a casa mais perto em linha reta não leva a lugar nenhum.
            int Left(Vector2Int a) { int d = s.Shared.Terrain.GoalDist(a, t.Anchor, t.Fp, u.Fp); return d < SimTerrain.Unreachable ? d : SimTerrain.Unreachable + SimRules.Gap(a, u.Fp, t.Anchor, t.Fp); }
            int here = Left(p.ProjAnchor), bg = here, bd = 0, at = p.StartTicks + p.TicksUsed; Vector2Int? best = null;
            foreach (var a in s.Shared.Terrain.ReachableMove(p.ProjAnchor, p.ProjMoveStep(), u.Fp))
            {
                if (BodyAt(s, self, a)) continue; int g = Left(a), d = ReachSearch.Chebyshev(p.ProjAnchor, a); if (g >= here || g > bg || (g == bg && best is Vector2Int b && (d > bd || (d == bd && (a.x > b.x || (a.x == b.x && a.y >= b.y)))))) continue;
                if (bb != null && (bb.CellConflict(self, a, u.Fp, at, TeamBlackboard.Forever) || bb.HazardAt(self, a, u.Fp, at) > 0)) continue; bg = g; bd = d; best = a;
            }
            return best;
        }

        // ================================================================ busca

        /// <summary>
        /// Prepara a busca de <paramref name="self"/> com o plano atual <paramref name="seed"/> (entra como candidato:
        /// a busca nunca piora o que já tinha) e o orçamento de folhas.
        /// </summary>
        public void Begin(int self, SimPlan seed, int budget)
        {
            Self = self; UnitId = _s.Units[self].Info.Id;
            LeavesUsed = 0; Budget = Mathf.Max(1, budget);
            Best = null; BestScore = long.MinValue; BestDeath = 0; BestVersion = 0;
            _alts.Clear(); _layer.Clear(); _next.Clear(); _full = null;
            _seedPlan = seed;
        }

        private SimPlan _seedPlan;
        // O melhor plano que já usa o round inteiro.
        private SimPlan _full; private long _fullScore; private int _fullDeath;

        /// <summary>Iterador: uma folha por MoveNext. Termina no orçamento ou quando não há mais o que expandir.</summary>
        public IEnumerator<bool> Run(SimPlan[] team, int slot)
        {
            var u = _s.Units[Self];
            // semente (plano atual / baseline)
            if (_seedPlan != null)
            {
                var sp = Rent(); _seedPlan.CopyTo(sp);
                long sc = Evaluate(sp, team, slot, true, out int sd);
                Offer(sp, sc, sd);
                Return(sp);
                team[slot] = Best;
                yield return true;
            }
            var roots = Roots(u, _cfg);
            bool mixed = _opp.Variants(u.ForesightPlans > 0).Count > 1;
            // largura efetiva do feixe: cabe no orçamento (≈ raízes × feixe × candidatos × profundidade)
            int depthMax = Mathf.Max(1, _s.Consts.MaxQueueTicks - u.CarriedTicks);
            int cap = Mathf.Max(6, _cfg.MovePrune + 6 + 2 * _cfg.Tier);
            int orders = _cfg.Tier >= 2 ? 3 : 1;
            long perLayer = (long)roots.Count * cap * orders;
            int beam = (int)Mathf.Clamp(Budget / Mathf.Max(1, perLayer * Mathf.Min(depthMax, 4)), 1, _cfg.Beam);
            int fullTop = Mathf.Max(1, beam / 3);
            if (_rootRank.Length < roots.Count) _rootRank = new int[roots.Count];

            // camada 0: só a postura (plano vazio = Esperar)
            for (int r = 0; r < roots.Count; r++)
            {
                if (LeavesUsed >= Budget) break;
                var p = Rent().Begin(_s, Self, roots[r]);
                p.ComputeHash();
                long sc = Evaluate(p, team, slot, false, out int sd);
                if (!mixed) Offer(p, sc, sd);
                _layer.Add(new Node { Plan = p, Score = sc, Root = r, Death = sd });
                yield return true;
            }
            for (int depth = 1; depth <= depthMax && LeavesUsed < Budget && _layer.Count > 0; depth++)
            {
                _next.Clear(); _seen.Clear();
                SortNodes(_layer);
                // reavalia o topo de cada raiz com todas as variantes (mistura de arquétipos só no topo do feixe)
                // 2026-12-06: não na camada 0 (planos vazios de TODAS as raízes: custava 3×variantes folhas cada e comia o
                // orçamento curto antes de expandir qualquer filho — a busca devolvia o plano vazio).
                if (mixed && depth > 1)
                {
                    System.Array.Clear(_rootRank, 0, _rootRank.Length);
                    for (int i = 0; i < _layer.Count && LeavesUsed < Budget; i++)
                    {
                        var nd = _layer[i];
                        if (_rootRank[nd.Root]++ >= fullTop) continue;
                        long sc = Evaluate(nd.Plan, team, slot, true, out int sd);
                        Offer(nd.Plan, sc, sd);
                        yield return true;
                    }
                }
                // expande o feixe de cada raiz
                System.Array.Clear(_rootRank, 0, _rootRank.Length);
                for (int i = 0; i < _layer.Count && LeavesUsed < Budget; i++)
                {
                    var parent = _layer[i];
                    if (_rootRank[parent.Root]++ >= beam) continue;
                    if (parent.Plan.TicksLeft <= 0) continue;
                    _gen.Generate(parent.Plan, Self, _cands, cap, IgnoreFocus);
                    for (int k = 0; k < _cands.Count && LeavesUsed < Budget; k++)
                    {
                        var child = Rent();
                        parent.Plan.CopyTo(child);
                        if (!_cands[k].ApplyTo(child) || !child.ProjOk) { _free.Push(child); continue; }
                        int h = child.ComputeHash();
                        if (!_seen.Add(h)) { _free.Push(child); continue; }
                        long sc = Evaluate(child, team, slot, false, out int sd);
                        if (!mixed) Offer(child, sc, sd);
                        _next.Add(new Node { Plan = child, Score = sc, Root = parent.Root, Death = sd });
                        yield return true;
                    }
                }
                // troca de camada (devolve os planos que saem)
                for (int i = 0; i < _layer.Count; i++) Return(_layer[i].Plan);
                _layer.Clear();
                _layer.AddRange(_next);
                _next.Clear();
            }
            // última camada: reavaliação cheia do topo (folga de 10% só para fechar a camada)
            if (mixed && _layer.Count > 0)
            {
                SortNodes(_layer);
                System.Array.Clear(_rootRank, 0, _rootRank.Length);
                // 2026-12-06: os 3 melhores da camada SEMPRE ganham a nota cheia (mesmo sem folga de orçamento): no modo
                // misto os filhos só têm nota rápida e nunca eram oferecidos — com orçamento curto (passada rápida) a
                // busca devolvia o plano vazio da raiz (nota cheia) e descartava Pele de pedra/Salto bem melhores.
                int finals = 0;
                for (int i = 0; i < _layer.Count && (finals < 3 || LeavesUsed < Budget + Budget / 10); i++)
                {
                    var nd = _layer[i];
                    if (_rootRank[nd.Root]++ >= fullTop) continue;
                    finals++;
                    long sc = Evaluate(nd.Plan, team, slot, true, out int sd);
                    Offer(nd.Plan, sc, sd);
                    yield return true;
                }
            }
            for (int i = 0; i < _layer.Count; i++) Return(_layer[i].Plan);
            _layer.Clear();
            // Nenhuma ação sobra (2026-12-27, Marcus: "planejou somente 2 ações invés de 4"): a nota de não fazer nada às vezes empatava ou ganhava por pouco. O que falta é
            // escolhido simulando, ação por ação, e o melhor deles fica, mesmo valendo um pouco menos que ficar parado.
            bool filled = false;
            while (Best != null && Best.Idle)
            {
                var basis = Best.CopyTo(Rent()); basis.TrimWaits(); if (basis.TicksLeft <= 0 || basis.Count >= SimPlan.MaxActions) { _free.Push(basis); break; }
                SimPlan pick = null; long top = long.MinValue; int risk = 0, foe = StrikeFrom(_s, Self, basis, _bb), swing = SimRules.ActionTicks(_s.Consts, u.Info, u.Info.P[(int)basis.Posture], ActionType.Attack, false, null);
                _cands.Clear(); if (foe >= 0 && swing > basis.TicksLeft) _cands.Add(new Cand { Kind = CandKind.Attack, TargetIdx = foe, Tile = _s.Units[foe].Anchor });   // termina no round seguinte: a simulação de um round não vê o acerto, e perderia para qualquer coisa
                else
                {
                    _gen.Generate(basis, Self, _cands, FillCap, IgnoreFocus); _cands.RemoveAll(x => x.Kind == CandKind.Wait || x.Kind == CandKind.Move);
                    if (Approach(_s, Self, basis, _bb) is Vector2Int near) _cands.Add(new Cand { Kind = CandKind.Move, Dest = near, TargetIdx = -1, Key = 0 });   // andar, só para chegar perto: rodear o alvo é escolha da busca
                    if (basis.NeedsMana && !_cands.Exists(x => x.Kind == CandKind.Concentrate)) _cands.Add(new Cand { Kind = CandKind.Concentrate, TargetIdx = -1, Key = 1 });
                    if (!_cands.Exists(x => x.Kind == CandKind.Breathe)) _cands.Add(new Cand { Kind = CandKind.Breathe, TargetIdx = -1, Key = 2 });
                }
                for (int k = 0; k < _cands.Count; k++)
                {
                    var child = basis.CopyTo(Rent()); if (!_cands[k].ApplyTo(child) || !child.ProjOk) { _free.Push(child); continue; }
                    child.ComputeHash(); long sc = Evaluate(child, team, slot, false, out int sd); if (pick == null || sc > top || (sc == top && child.StableHash < pick.StableHash)) { if (pick != null) _free.Push(pick); pick = child; top = sc; risk = sd; } else _free.Push(child);
                    yield return true;
                }
                _free.Push(basis); if (pick == null) break;
                Best = pick.CopyTo(Best); Best.ComputeHash(); Best.Score = top; BestScore = top; BestDeath = risk; BestVersion++; _free.Push(pick); filled = true;
            }
            if (filled)
            {   // a nota final com todas as variantes de oponente, como a dos outros; se a busca já tinha um plano cheio melhor (o da passada anterior, por exemplo), fica ele
                BestScore = Evaluate(Best, team, slot, true, out int fd); BestDeath = fd; Best.Score = BestScore; Best.ComputeHash(); yield return true;
                if (_full != null && _fullScore > BestScore) { Best = _full.CopyTo(Best); Best.ComputeHash(); Best.Score = BestScore = _fullScore; BestDeath = _fullDeath; BestVersion++; }
            }
            team[slot] = Best;
        }

        /// <summary>Quantos candidatos o preenchimento do fim do round compara por ação.</summary>
        private const int FillCap = 8;

        private int[] _rootRank = new int[8];

        private static void SortNodes(List<Node> l) =>
            l.Sort((a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Plan.StableHash.CompareTo(b.Plan.StableHash));

    }
}
