// AI/Search/TeamPlanner.cs
// Melhor resposta iterada (Gauss–Seidel) sobre todas as feras espertas (2026-12-06).
//  0. Baseline guloso para cada fera (sempre existe um plano desde a 1ª fatia).
//  1. Passada 1: cada fera, na ordem de urgência (E[dano recebido]/HP ↓, papel Suporte>Conjurador>Bruto>Escaramuçador,
//     id), é buscada com os planos das anteriores fixos. Passadas 2..N: todas de novo com as outras fixas; para cedo se
//     a nota do time melhora < 1%. Entre passadas: quadro refeito (foco, pedidos de cura, reservas, formação) a partir
//     do resultado CONJUNTO; rascunhos vistos (Visão arcana) entram só aqui (limite de passada, determinístico).
//  2. Validação conjunta final (uma simulação com todas juntas).
//  3. Finalize: reação padrão + modo de reação, erros propositais por tier (System.Random(hash(seed, round, id)),
//     nunca acima do teto de morte), plano sempre legal e com postura.
// Orçamento por fera = cfg.NodeBudget folhas no total: 1/8 numa passada 0 rápida (toda fera buscada cedo), o resto
// dividido entre as passadas. Fera com Visão arcana: rebusca curta a cada rascunho novo até a coleta fechar (2026-12-06).

using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public sealed class TeamPlanner
    {
        private readonly SimState _s;
        private readonly AiConfig _cfg;
        public readonly TeamBlackboard Board = new TeamBlackboard();
        public readonly OpponentModel Opp = new OpponentModel();
        private readonly CandidateGen _gen = new CandidateGen();
        private readonly Evaluator _ev = new Evaluator();
        private readonly BeastSearch _search = new BeastSearch();
        private readonly SimOutcome _joint = new SimOutcome();

        /// <summary>Índices (em SimState.Units) das feras planejadas, por id.</summary>
        public readonly List<int> Beasts = new List<int>();
        /// <summary>Plano atual por fera (mesma ordem de Beasts) — o que a busca tem de melhor até agora.</summary>
        public SimPlan[] Plans = new SimPlan[0];
        public long[] Scores = new long[0];
        public int[] Deaths = new int[0];
        /// <summary>Versão do plano (muda quando o melhor muda) — reprodução do pensamento.</summary>
        public int[] Versions = new int[0];
        public bool[] Failed = new bool[0];
        private readonly List<ScoredAlt>[] _altsBy;
        private SimPlan[] _team = new SimPlan[0];
        private SimPlan[] _byUnit = new SimPlan[0];

        public bool BaselineDone { get; private set; }
        public bool SearchDone { get; private set; }
        public int Pass { get; private set; }
        /// <summary>Fera sendo buscada agora (−1 = nenhuma) — para marcar falha.</summary>
        public int Current { get; private set; } = -1;
        public long TeamScore { get; private set; }
        public int LeavesTotal { get; private set; }
        /// <summary>Rascunhos pendentes (Visão arcana), aplicados no próximo limite de passada.</summary>
        public Func<List<PlanDraft>> TakeDrafts;
        /// <summary>Registro de chegadas de rascunho (determinismo documentado: resultado com rascunho é só do host).</summary>
        public readonly List<string> DraftLog = new List<string>();

        public TeamPlanner(SimState s, AiConfig cfg)
        {
            _s = s; _cfg = cfg ?? AiConfig.ForTier(1);
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                if (u.IsDead || !u.Info.IsSmart) continue;
                if (u.QCount > 0 || u.CarriedTicks >= s.Consts.MaxQueueTicks) continue;   // IsSmartPlanned: livre e com espaço
                Beasts.Add(i);
            }
            int n = Beasts.Count;
            Plans = new SimPlan[n]; Scores = new long[n]; Deaths = new int[n]; Versions = new int[n]; Failed = new bool[n];
            _altsBy = new List<ScoredAlt>[n];
            for (int k = 0; k < n; k++) _altsBy[k] = new List<ScoredAlt>();
            _team = new SimPlan[n];
            _byUnit = new SimPlan[s.Count];
            Opp.Build(s, _cfg);
            Board.Reset(s);
            _gen.Setup(s, _cfg, Opp, Board);
            _ev.Setup(s, _cfg, Board, Opp);
            _search.Setup(s, _cfg, _gen, _ev, Opp, Board);
        }

        public SimState State => _s;
        public AiConfig Config => _cfg;
        public Evaluator Eval => _ev;
        public CandidateGen Gen => _gen;

        private void SyncTeam()
        {
            for (int k = 0; k < Beasts.Count; k++) _team[k] = Failed[k] ? null : Plans[k];
            for (int i = 0; i < _byUnit.Length; i++) _byUnit[i] = null;
            for (int k = 0; k < Beasts.Count; k++) if (!Failed[k]) _byUnit[Beasts[k]] = Plans[k];
        }

        // ================================================================ baseline

        /// <summary>Planos gulosos para todas (sem simular). Chamado também por ForceFinish se a busca nem começou.</summary>
        public void SeedBaselines()
        {
            SyncTeam();
            Board.Rebuild(_s, _byUnit, null);
            for (int k = 0; k < Beasts.Count; k++)
                if (Plans[k] == null)
                {
                    Plans[k] = BeastSearch.Greedy(_s, Beasts[k], _cfg, Board); Plans[k].ComputeHash(); Versions[k]++;
                    _byUnit[Beasts[k]] = Plans[k];
                    Board.ReservePlan(_s, Beasts[k], Plans[k]);
                }
            SyncTeam();
            Board.Rebuild(_s, _byUnit, null);
        }

        // ================================================================ trabalho (iterador: 1 folha por passo)

        /// <summary>Busca inteira. Cada MoveNext faz no máximo ~1 simulação de folha.</summary>
        public IEnumerator<bool> Work()
        {
            int n = Beasts.Count;
            if (n == 0) { BaselineDone = true; SearchDone = true; yield break; }
            // 0) baselines avaliados (o 1º plano melhor-até-agora)
            SeedBaselines();
            for (int k = 0; k < n; k++)
            {
                Current = k;
                _search.Begin(Beasts[k], null, 1);
                Scores[k] = _search.Evaluate(Plans[k], _team, k, false, out Deaths[k]);
                LeavesTotal += 1;
                SyncTeam();
            }
            Current = -1;
            RunJoint();
            Board.Rebuild(_s, _byUnit, _joint);
            BaselineDone = true;
            yield return true;

            // 2026-12-06: passada 0 rápida (Budget/8 por fera, na ordem de urgência): TODA fera ganha um plano buscado
            // nos primeiros instantes — antes, as últimas da ordem ficavam no guloso se o prazo cortasse a busca.
            int quick = Mathf.Max(1, _cfg.NodeBudget / 8);
            int rest = Mathf.Max(1, _cfg.NodeBudget - quick);
            int passes = Mathf.Max(1, _cfg.TeamPasses);
            int perPass = Mathf.Max(1, rest / passes);
            var order = new List<int>(n);
            Pass = 0;
            ApplyDrafts();
            Urgency(order);
            for (int oi = 0; oi < order.Count; oi++)
            {
                if (Failed[order[oi]]) continue;
                var sub = SearchBeast(order[oi], quick);
                while (sub.MoveNext()) yield return true;
            }
            RunJoint();
            Board.Rebuild(_s, _byUnit, _joint);
            yield return true;
            long prev = TeamScore;
            for (int pass = 1; pass <= passes; pass++)
            {
                Pass = pass;
                ApplyDrafts();
                Urgency(order);
                for (int oi = 0; oi < order.Count; oi++)
                {
                    int k = order[oi];
                    if (Failed[k]) continue;
                    var sub = SearchBeast(k, perPass + (pass == 1 ? rest - perPass * passes : 0));
                    while (sub.MoveNext()) yield return true;
                }
                RunJoint();
                Board.Rebuild(_s, _byUnit, _joint);
                yield return true;
                long gain = TeamScore - prev;
                if (pass > 1 && gain * 100 < Math.Abs(prev)) break;   // melhora < 1%: para
                prev = TeamScore;
            }
            // 2026-12-06: fera com Visão arcana lê rascunhos que chegam DEPOIS das passadas: orçamento reservado e uma
            // rebusca curta por chegada, até a coleta fechar (CloseDrafts) — antes a busca acabava cedo e ignorava tudo.
            if (HasVisionBeast() && TakeDrafts != null && HasPendingDrafts != null)
            {
                int reSearches = 0;
                int each = Mathf.Max(1, _cfg.NodeBudget / (2 * MaxDraftReSearches));
                while (true)
                {
                    if (HasPendingDrafts() && reSearches < MaxDraftReSearches)
                    {
                        reSearches++;
                        Pass++;
                        ApplyDrafts();
                        Urgency(order);
                        for (int oi = 0; oi < order.Count; oi++)
                        {
                            int k = order[oi];
                            if (Failed[k] || _s.Units[Beasts[k]].ForesightPlans <= 0) continue;
                            var sub = SearchBeast(k, each);
                            while (sub.MoveNext()) yield return true;
                        }
                        RunJoint();
                        Board.Rebuild(_s, _byUnit, _joint);
                        yield return true;
                        continue;
                    }
                    if (DraftsClosed || reSearches >= MaxDraftReSearches) break;
                    Idle = true;            // nada a fazer até chegar rascunho: o diretor não gira a fatia à toa
                    yield return true;
                    Idle = false;
                }
            }
            // 2) validação conjunta final (já feita no fim da passada): conflito de reserva → baseline da fera
            ValidateReservations();
            SearchDone = true;
        }

        /// <summary>Rebuscas por chegada de rascunho (Visão arcana) no máximo, depois das passadas.</summary>
        public const int MaxDraftReSearches = 6;
        /// <summary>Há rascunho novo esperando (ligado pelo diretor).</summary>
        public Func<bool> HasPendingDrafts;
        /// <summary>A coleta fechou: não espera mais rascunhos (o diretor liga; RunSync liga antes de começar).</summary>
        public bool DraftsClosed;
        /// <summary>Esperando rascunho (o diretor encerra a fatia do quadro).</summary>
        public bool Idle { get; private set; }

        private bool HasVisionBeast()
        {
            for (int k = 0; k < Beasts.Count; k++) if (!Failed[k] && _s.Units[Beasts[k]].ForesightPlans > 0) return true;
            return false;
        }

        /// <summary>Busca uma fera com as outras fixas (uma folha por MoveNext) e publica o melhor no quadro.</summary>
        private IEnumerator<bool> SearchBeast(int k, int budget)
        {
            Current = k;
            _search.Begin(Beasts[k], Plans[k], budget);
            var it = _search.Run(_team, k);
            int lastV = -1;
            while (it.MoveNext())
            {
                if (_search.BestVersion != lastV && _search.Best != null)
                {
                    lastV = _search.BestVersion;
                    // melhor parcial vira o plano atual (aliadas buscadas depois já veem; reprodução mostra)
                    if (Plans[k] == null || Plans[k].StableHash != _search.Best.StableHash)
                    {
                        Plans[k] = _search.Best.CopyTo(Plans[k] ?? new SimPlan());
                        Versions[k]++;
                    }
                    Scores[k] = _search.BestScore; Deaths[k] = _search.BestDeath;
                }
                yield return true;
            }
            LeavesTotal += _search.LeavesUsed;
            if (_search.Best != null)
            {
                if (Plans[k] == null || Plans[k].StableHash != _search.Best.StableHash) { Plans[k] = _search.Best.CopyTo(Plans[k] ?? new SimPlan()); Versions[k]++; }
                Scores[k] = _search.BestScore; Deaths[k] = _search.BestDeath;
                _altsBy[k].Clear();
                for (int a = 0; a < _search.Alternatives.Count; a++) _altsBy[k].Add(_search.Alternatives[a]);
            }
            SyncTeam();
            Board.Rebuild(_s, _byUnit, _joint);
            Current = -1;
        }

        private void RunJoint()
        {
            SyncTeam();
            var vars = Opp.Variants(false);
            SimExecutor.RunRound(_s, _team, vars[0].Set, _joint, _cfg.Tier >= 2 ? 3 : 1);
            LeavesTotal += Mathf.Max(1, _joint.Orders);
            long sum = 0;
            for (int k = 0; k < Beasts.Count; k++) sum += _ev.Score(_joint, Beasts[k]);
            TeamScore = Beasts.Count > 0 ? sum / Beasts.Count : 0;
        }

        /// <summary>Ordem de busca: urgência (dano recebido/HP no conjunto) ↓, papel, id.</summary>
        private void Urgency(List<int> order)
        {
            order.Clear();
            for (int k = 0; k < Beasts.Count; k++) order.Add(k);
            var key = new long[Beasts.Count];
            for (int k = 0; k < Beasts.Count; k++)
            {
                int i = Beasts[k];
                long hp = Math.Max(1, _joint.HpStart.Length > i ? _joint.HpStart[i] : _s.Units[i].Hp);
                long urg = _joint.DmgTaken.Length > i ? _joint.DmgTaken[i] * 1000 / hp : 0;
                int rolePri;
                switch (CandidateGen.RoleOf(_s.Units[i].Info))
                {
                    case BeastRole.Support: rolePri = 3; break;
                    case BeastRole.Caster: rolePri = 2; break;
                    case BeastRole.Brute: rolePri = 1; break;
                    default: rolePri = 0; break;
                }
                key[k] = urg * 16 + rolePri;
            }
            order.Sort((a, b) => key[a] != key[b] ? key[b].CompareTo(key[a]) : _s.Units[Beasts[a]].Info.Id.CompareTo(_s.Units[Beasts[b]].Info.Id));
        }

        private void ApplyDrafts()
        {
            if (TakeDrafts == null) return;
            bool anyVision = false;
            for (int k = 0; k < Beasts.Count; k++) if (_s.Units[Beasts[k]].ForesightPlans > 0) anyVision = true;
            var list = TakeDrafts();
            if (list == null || list.Count == 0 || !anyVision) return;
            list.Sort((a, b) => a.UnitId.CompareTo(b.UnitId));
            for (int i = 0; i < list.Count; i++)
            {
                Opp.SetKnownDraft(list[i]);
                DraftLog.Add($"passada {Pass}: rascunho de {list[i].UnitId} rev {list[i].Rev}{(list[i].Locked ? " (confirmado)" : "")}");
            }
        }

        /// <summary>Duas feras com corpo no mesmo lugar ao mesmo tempo (reserva dura violada): a de id maior volta ao guloso.</summary>
        private void ValidateReservations()
        {
            var bb = new TeamBlackboard();
            for (int k = 0; k < Beasts.Count; k++)
            {
                if (Failed[k] || Plans[k] == null) continue;
                bb.Reset(_s);
                for (int j = 0; j < k; j++) if (!Failed[j] && Plans[j] != null) bb.ReservePlan(_s, Beasts[j], Plans[j]);
                var p = Plans[k]; var u = _s.Units[Beasts[k]];
                if (!PlanConflicts(bb, Beasts[k], p, u)) continue;
                var g = BeastSearch.Greedy(_s, Beasts[k], _cfg, bb);
                g.ComputeHash();
                if (!PlanConflicts(bb, Beasts[k], g, u)) { Plans[k] = g; Versions[k]++; }
                else { var w = new SimPlan().Begin(_s, Beasts[k], g.Posture); w.AddWait(1); w.ComputeHash(); Plans[k] = w; Versions[k]++; }
            }
            SyncTeam();
        }

        private static bool PlanConflicts(TeamBlackboard bb, int self, SimPlan p, SimUnit u)
        {
            int t = p.StartTicks;
            for (int a = 0; a < p.Count; a++)
            {
                var x = p.Actions[a];
                int t1 = t + Mathf.Max(1, x.Ticks);
                bool moves = x.Type == ActionType.Move || (x.Type == ActionType.Spell && x.Def != null && (x.Def.effect == SpellEffect.Leap || x.Def.effect == SpellEffect.Teleport));
                if (moves)
                {
                    var dest = x.Dest;   // Move: destino; Dash: onde o corpo para (DashRule); Passo do vento: o ponto
                    if (bb.CellConflict(self, dest, u.Fp, t1 - 1, TeamBlackboard.Forever)) return true;
                }
                t = t1;
            }
            return false;
        }

        // ================================================================ final

        /// <summary>
        /// Fecha o resultado: plano para toda fera não falha (baseline se faltar), reação padrão/modo, erros por tier.
        /// Devolve ordenado por UnitId. Idempotente o bastante para ser chamado uma vez por diretor.
        /// </summary>
        public List<SimPlan> Finalize()
        {
            var res = new List<SimPlan>(Beasts.Count);
            for (int k = 0; k < Beasts.Count; k++)
            {
                if (Failed[k]) continue;
                int i = Beasts[k];
                var u = _s.Units[i];
                var p = Plans[k] ?? BeastSearch.Greedy(_s, i, _cfg, null);
                p = p.CopyTo(new SimPlan());
                p = ApplyMistake(k, p);
                if (p.Posture == Posture.Neutral && _cfg.Tier < 3) p.Posture = BeastSearch.RolePostures(u)[0];
                ChooseReaction(i, p);
                p.ComputeHash();
                res.Add(p);
            }
            res.Sort((a, b) => a.UnitId.CompareTo(b.UnitId));
            return res;
        }

        /// <summary>Semente fixa por (batalha, round, fera): o mesmo estado erra igual em qualquer máquina/execução.</summary>
        public static int MistakeSeed(int battleSeed, int round, uint unitId)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)battleSeed) * 16777619u;
                h = (h ^ (uint)round) * 16777619u;
                h = (h ^ unitId) * 16777619u;
                h ^= h >> 15; h *= 0x2c1b3c6du; h ^= h >> 12;
                return (int)(h & 0x7FFFFFFF);
            }
        }

        /// <summary>
        /// Erro proposital (tier baixo): com chance aiMistakePermille, troca pelo 2º/3º plano (dentro da folga de nota e
        /// com morte própria abaixo do teto) ou desperdiça um Concentrar (vira Esperar). Nunca tira a postura.
        /// </summary>
        private SimPlan ApplyMistake(int k, SimPlan p)
        {
            if (_cfg.MistakePermille <= 0) return p;
            var t = _cfg.T ?? Tuning.Get();
            var rng = new System.Random(MistakeSeed(_s.BattleSeed, _s.RoundNum, p.UnitId));
            if (rng.Next(1000) >= _cfg.MistakePermille) return p;
            int kind = rng.Next(3);
            int deathCap = Mathf.Clamp(t.aiMistakeMaxDeathPct, 0, 100) * 10;
            long best = Scores[k];
            long gap = Math.Abs(best) * Mathf.Clamp(t.aiMistakeScoreGapPct, 0, 100) / 100 + 1;
            var alts = _altsBy[k];
            if (kind < 2 && alts.Count > 1)
            {
                // alternativa #2/#3 (kind 1: prefere uma com outro alvo = "ignora o foco")
                int pick = -1;
                for (int a = 1; a < alts.Count; a++)
                {
                    var alt = alts[a];
                    if (alt.Hash == p.StableHash || alt.Score < best - gap || alt.SelfDeath > deathCap) continue;
                    if (pick < 0) pick = a;
                    if (kind == 0) break;
                    if (FirstTarget(alt.Plan) != FirstTarget(p)) { pick = a; break; }
                }
                if (pick > 0)
                {
                    var q = alts[pick].Plan.CopyTo(new SimPlan());
                    q.Note = "erro: alternativa";
                    return q;
                }
            }
            // pula um Concentrar (gestão de recurso ruim): vira Esperar do mesmo tamanho. 2026-12-06: o plano é refeito
            // pelas regras (CanAdd*): só cai o que ficou sem recurso (ex.: a magia paga por aquele Mana), não a cauda
            // inteira; e o erro só vale se a morte própria ficar abaixo do teto.
            for (int a = 0; a < p.Count; a++)
                if (p.Actions[a].Type == ActionType.Concentrate)
                {
                    var q = RebuildSkipping(p, a);
                    if (q == null) break;
                    _search.Begin(Beasts[k], null, 1);
                    _search.Evaluate(q, _team, k, false, out int death);
                    SyncTeam();
                    if (death > deathCap) break;
                    q.Note = "erro: não concentrou";
                    return q;
                }
            return p;
        }

        /// <summary>Refaz <paramref name="p"/> trocando a ação <paramref name="skip"/> por Esperar e largando só as ações que ficaram ilegais.</summary>
        private SimPlan RebuildSkipping(SimPlan p, int skip)
        {
            var q = new SimPlan().Begin(_s, p.UnitIdx, p.Posture);
            q.UnitId = p.UnitId;
            for (int i = 0; i < p.Count; i++)
            {
                var x = p.Actions[i];
                if (i == skip)
                {
                    if (q.CanAddWait()) q.AddWait(Mathf.Max(1, x.Ticks));
                    continue;
                }
                switch (x.Type)
                {
                    case ActionType.Move: if (q.CanAddMove(x.Dest)) q.AddMove(x.Dest); break;
                    case ActionType.Attack: if (q.CanAddAttack(x.Mode, x.TargetIdx, x.Bonus, x.Aimed)) q.AddAttack(x.Mode, x.TargetIdx, x.TargetTile, x.Vertical, x.Bonus, x.Aimed); break;
                    case ActionType.Spell: if (q.CanAddSpell(x.SpellId, x.Boosts, x.TargetIdx, x.TargetTile)) q.AddSpell(x.SpellId, x.Boosts, x.TargetIdx, x.TargetTile, x.Pieces); break;
                    case ActionType.Concentrate: if (q.CanAddConcentrate()) q.AddConcentrate(); break;
                    case ActionType.Breathe: if (q.CanAddBreathe()) q.AddBreathe(); break;
                    default: if (q.CanAddWait()) q.AddWait(x.WaitTicks > 0 ? x.WaitTicks : Mathf.Max(1, x.Ticks)); break;
                }
            }
            if (q.Count == 0 || !q.ProjOk) return null;
            q.ComputeHash();
            return q;
        }

        private static uint FirstTarget(SimPlan p)
        {
            for (int a = 0; a < p.Count; a++) if (p.Actions[a].TargetId != 0) return p.Actions[a].TargetId;
            return 0;
        }

        /// <summary>
        /// Reação padrão = a que mais previne dano esperado (Esquivar: fração da AGI do golpe médio; Bloquear: valor fixo),
        /// respeitando a reserva de Stamina no fim do plano. Modo: protege conjuração longa; agressivo se inteira e de
        /// frente; defensivo se ferida ou de trás.
        /// </summary>
        public void ChooseReaction(int i, SimPlan p) => ChooseReaction(_s, Opp, i, p);

        /// <summary>
        /// Versão estática (2026-12-06): a busca aplica a MESMA escolha em todo plano antes de simulá-lo
        /// (BeastSearch.Evaluate), para a simulação reagir como o jogo vai reagir. Só depende do plano e do estado.
        /// </summary>
        public static void ChooseReaction(SimState s, OpponentModel opp, int i, SimPlan p)
        {
            var _s = s; var Opp = opp;
            var u = _s.Units[i]; var c = _s.Consts;
            var ps = u.Info.P[(int)p.Posture];
            int hit = 1; int hostiles = 0;
            int hitNear = 0;
            for (int j = 0; j < _s.Count; j++)
                if (!_s.Units[j].IsDead && _s.Shared.Hostile(i, j))
                {
                    hit = Mathf.Max(hit, Opp.HitDamage(j)); hostiles++;
                    if (EnemyProfile.Of(_s, j, i, u.Anchor).Reaches) hitNear = Mathf.Max(hitNear, Opp.HitDamage(j));
                }
            if (hitNear > 0) hit = hitNear;   // Esquivar ou Bloquear pelo golpe de quem alcança, não pelo maior do grupo
            int tilesAvg = Mathf.Max(1, Mathf.Min(4, u.Fp * u.Fp));
            long dodgePrev = (long)(hit * 100 * ps.DodgeFrac);
            long blockPrev = Mathf.Min(hit, ps.BlockAmount) * 100L;
            var pick = dodgePrev >= blockPrev ? ReactionKind.Dodge : ReactionKind.Block;
            int cost = c.ReactionCost(pick);
            if (p.ProjStaLow - cost < 0)
            {
                var other = pick == ReactionKind.Dodge ? ReactionKind.Block : ReactionKind.Dodge;
                if (p.ProjStaLow - c.ReactionCost(other) >= 0) pick = other;
            }
            p.DefaultReaction = pick;
            bool longCast = false;
            for (int a = 0; a < p.Count; a++)
                if (p.Actions[a].Type == ActionType.Spell && p.Actions[a].Def != null && !p.Actions[a].Def.IsPhysical && p.Actions[a].Ticks >= 2) longCast = true;
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            var role = CandidateGen.RoleOf(u.Info);
            if (longCast) p.ReactionMode = BeastReactionMode.ProtectCast;
            else if (u.Hp * 100 < maxC * 40 || role == BeastRole.Support || role == BeastRole.Caster) p.ReactionMode = BeastReactionMode.Defensive;
            else if (u.Hp * 2 > maxC && (role == BeastRole.Brute || role == BeastRole.Skirmisher)) p.ReactionMode = BeastReactionMode.Aggressive;
            else p.ReactionMode = BeastReactionMode.Default;
        }

        /// <summary>Melhor-até-agora de cada fera (para fotos), na ordem de Beasts. Pode ter nulls (falha).</summary>
        public SimPlan PlanOf(int k) => k >= 0 && k < Plans.Length && !Failed[k] ? Plans[k] : null;

        /// <summary>Confiança 0..100: folga da nota para a 2ª alternativa.</summary>
        public int ConfidencePct(int k)
        {
            var alts = _altsBy[k];
            if (alts.Count < 2) return SearchDone ? 100 : 60;
            long a = alts[0].Score, b = alts[1].Score;
            long d = a - b, den = Math.Max(1, Math.Abs(a));
            return Mathf.Clamp(40 + (int)(d * 600 / den), 20, 100);
        }

        public void MarkFailed(int k) { if (k >= 0 && k < Failed.Length) Failed[k] = true; SyncTeam(); }
    }
}
