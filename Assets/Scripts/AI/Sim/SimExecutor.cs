// AI/Sim/SimExecutor.cs
// Executa um round inteiro sobre um SimState (2026-12-06), espelhando RoundManager.ActionRoutine (RoundManager.cs:642-1055)
// tick a tick, na MESMA ordem: paga magias (704) → golpe de oportunidade no começo da conjuração (722) → avança as
// cabeças (744) → Muralha barra andadas (793) → fuga por AGI (826) → magias com Esquivar (837) → ataques (921,
// ResolveAttackSlot 2227) → andadas (925, ResolveMovementSlot 1961) → esquivas perfeitas (950) → efeitos de tick (959) →
// atraso/interrupção (965). Cascata de iniciativa: RoundManager.cs:1683-1791.
// Valor esperado: o golpe sai por SimRules.ExpectHit; ramos binários (acertou → atrasa, gastou a carga, bloqueou tudo)
// são decididos em P ≥ 50% e o risco fica no resultado. Determinístico, sem RNG e sem alocação no laço quente.

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Um round em andamento. Reutilizável: Begin → Step… (ou RunToEnd). Para prefixos: RunUntilActionStart e então
    /// SimState.Clone(pool) — o estado do round (tick, ordem, ticks próprios) vive no SimState, o clone continua igual.
    /// </summary>
    public sealed partial class SimRun
    {
        public SimState S;
        public OpponentPolicySet Opp;

        // listas do tick (índices + itens), sem alocar
        private int[] _mvIdx = new int[8]; private Vector2Int[] _mvDest = new Vector2Int[8]; private bool[] _mvBonus = new bool[8]; private int _mvN;
        private int[] _earlyIdx = new int[8]; private Vector2Int[] _earlyDest = new Vector2Int[8]; private bool[] _earlyBonus = new bool[8]; private int _earlyN;
        private int[] _atIdx = new int[8]; private SimQueueItem[] _atItem = new SimQueueItem[8]; private int _atN;
        private int[] _spIdx = new int[8]; private SimQueueItem[] _spItem = new SimQueueItem[8]; private int _spN;
        private int[] _tick = new int[8]; private int _tickN;
        private int[] _adT = new int[8], _adA = new int[8]; private int _adN;          // esquivas perfeitas pendentes
        private int[] _tiles = new int[8];
        private int[] _defFix = new int[8], _defBlock = new int[8];
        private bool[] _only = new bool[8];
        private bool[] _escaped = new bool[8];
        private int[] _order = new int[8];
        private Vector2Int[] _wFrom = new Vector2Int[8]; private bool[] _wStop = new bool[8]; private Vector2Int[][] _wRoute = new Vector2Int[8][], _wAround = new Vector2Int[8][];
        private int _missed0; private bool _anyHit, _emptyMiss, _curvedShot, _teleRetry; private int _missedN; private Vector2Int _emptyMissAim;
        private int _blockedBy = -1;      // AttackResolver.Last.BlockedBy: quem segurou o golpe inteiro (-1 = ninguém)
        private bool[] _hitT = new bool[8];  // AttackResolver.Last.Hit: quem levou dano no último Strike
        private bool _vertical;           // swingVertical do ataque em resolução
        private bool[] _pendingMove = new bool[8];
        private readonly SimDashWorld _dash = new SimDashWorld();

        private SimConsts C => S.Shared.Consts;
        private SimShared Sh => S.Shared;

        private void Ensure(int n)
        {
            if (_mvIdx.Length >= n) return;
            int m = Mathf.Max(n, _mvIdx.Length * 2);
            _mvIdx = new int[m]; _mvDest = new Vector2Int[m]; _mvBonus = new bool[m];
            _earlyIdx = new int[m]; _earlyDest = new Vector2Int[m]; _earlyBonus = new bool[m];
            _atIdx = new int[m]; _atItem = new SimQueueItem[m]; _spIdx = new int[m]; _spItem = new SimQueueItem[m];
            _tick = new int[m]; _adT = new int[m * 4]; _adA = new int[m * 4]; _tiles = new int[m]; _defFix = new int[m]; _defBlock = new int[m];
            _only = new bool[m]; _escaped = new bool[m]; _order = new int[m]; _wFrom = new Vector2Int[m]; _wStop = new bool[m]; _wRoute = new Vector2Int[m][]; _wAround = new Vector2Int[m][];
            _pendingMove = new bool[m];
            _hitT = new bool[m];
        }

        // ================================================================ início do round

        /// <summary>
        /// Monta as filas e começa o round (RoundManager.ActionRoutine passo 1, RoundManager.cs:652; Unit.BuildQueueFromPlan,
        /// Unit.cs:313). <paramref name="order"/> = índices na ordem de iniciativa (null = ordem esperada).
        /// </summary>
        public void Begin(SimState s, SimPlan[] beastPlans, OpponentPolicySet opp, int[] order)
        {
            S = s; Opp = opp; Ensure(s.Count);
            var c = C;
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                u.OwnTicks = 0; u.Released = false; u.ProvokedTick = -1; u.PolicyDriven = false; u.PolicyTicks = 0;
                u.HpStart = u.Hp; u.AccTaken = u.AccDealt = u.AccHeal = u.AccAooTaken = u.AccFromBeasts = u.AccFromOpp = u.AccReactions = 0;
                u.AccVar = 0; u.AccInterrupts = u.AccInterruptRisk = u.AccDelays = u.AccLostTicks = 0;
                u.PendingAutoDodgeFrom = -1;
                if (u.IsDead) continue;
                SimPlan plan = FindPlan(beastPlans, u.Info.Id);
                if (plan != null && u.Info.IsBeast)
                {
                    ApplyPlan(u, plan, true);
                    continue;
                }
                var fixedPlan = opp != null ? opp.FixedOf(i) : null;
                if (fixedPlan != null) { ApplyPlan(u, fixedPlan, false); continue; }
                // Fera sem plano esperto ocupada: segue a fila (RoundManager.cs:666). Livre: o legado planeja → política.
                // Humano: marcas + prefixo carregado; o resto (oculto) vem da política, até maxQueueTicks.
                u.PolicyDriven = !u.Info.IsBeast || u.QCount == 0;
                u.PolicyTicks = u.QueueTicksRemaining();
                u.PolicyArchetype = (int)(opp != null ? opp.Of(i) : OpponentArchetype.Aggressor);
            }
            s.Segment = c.TicksPerRound;
            s.TickInRound = 0;
            s.RoundActive = true;
            if (order == null) { order = _order; ExpectedOrder(s, order); }
            s.OrderCount = 0;
            if (s.Order.Length < s.Count) s.Order = new int[s.Count];
            for (int k = 0; k < order.Length && k < s.Count; k++)
            {
                int i = order[k];
                if (i < 0 || i >= s.Count || s.Units[i].IsDead) continue;
                s.Units[i].InitRank = s.OrderCount;
                s.Order[s.OrderCount++] = i;
            }
        }

        private static SimPlan FindPlan(SimPlan[] plans, uint id)
        {
            if (plans == null) return null;
            for (int i = 0; i < plans.Length; i++) if (plans[i] != null && plans[i].UnitId == id) return plans[i];
            return null;
        }

        /// <summary>Unit.BuildQueueFromPlan (Unit.cs:313): postura primeiro, Stamina dos bônus na hora, plano vazio = Esperar.</summary>
        private void ApplyPlan(SimUnit u, SimPlan p, bool own)
        {
            var c = C;
            if (u.CarriedTicks <= 0) u.QClear();
            if (own)
            {
                u.ApplyPosture(p.Posture);
                u.DefaultReaction = p.DefaultReaction;
                u.ReactionMode = p.ReactionMode;
            }
            int upfront = 0;
            for (int k = 0; k < p.Count; k++) upfront += SimRules.UpfrontStamina(c, p.Actions[k].Type, p.Actions[k].Bonus, p.Actions[k].Aimed);
            u.Sta = Mathf.Max(0, u.Sta - upfront);
            for (int k = 0; k < p.Count; k++) u.QAdd(ToItem(u, p.Actions[k], k));
            if (u.QCount == 0) u.QAdd(new SimQueueItem { Type = ActionType.Wait, Duration = Mathf.Max(1, c.TicksWait), TargetIdx = -1, PlanIndex = -1 });
        }

        private SimQueueItem ToItem(SimUnit u, in SimAction a, int planIndex)
        {
            var it = new SimQueueItem
            {
                Type = a.Type, Dest = a.Dest, Bonus = a.Bonus, Aimed = a.Aimed, Mode = a.Mode, TargetIdx = a.TargetIdx, TargetTile = a.TargetTile,
                Vertical = a.Vertical, SpellId = a.SpellId, Boosts = a.Boosts, Pieces = a.Pieces, PlanIndex = planIndex, WallAct = a.WallAct, WallId = a.WallId, WallDir = a.WallDir,
            };
            if (a.Type == ActionType.Spell) it.Def = a.Def ?? SpellBoosts.Apply(SpellCatalog.Get(a.SpellId), a.Boosts);
            if (a.TargetId != 0 && it.TargetIdx < 0) it.TargetIdx = S.IndexOf(a.TargetId);
            it.Duration = a.Type == ActionType.Wait ? Mathf.Max(1, a.WaitTicks > 0 ? a.WaitTicks : Mathf.Max(1, C.TicksWait))
                                                    : SimRules.ActionTicks(C, u.Info, u.S, a.Type, a.Bonus, it.Def);
            if (a.Type == ActionType.Move && !a.Bonus) it.Duration = Mathf.Max(it.Duration, a.Ticks);   // 1 + vãos (SimPlan.AddMove)
            return it;
        }

        /// <summary>
        /// Troca o resto do plano de uma fera a partir da ação <paramref name="fromAction"/> (prefixo compartilhado).
        /// Só as entradas ainda não começadas mudam; a Stamina dos bônus é acertada pela diferença.
        /// </summary>
        public void ReplacePlanTail(int unitIdx, SimPlan p, int fromAction)
        {
            var u = S.Units[unitIdx];
            if (u.IsDead) return;
            int cut = u.QCount;
            for (int k = 0; k < u.QCount; k++) if (u.Q[k].PlanIndex >= fromAction) { cut = k; break; }
            if (cut < u.QCount && u.Q[cut].Elapsed > 0) cut++;
            int refund = 0;
            for (int k = cut; k < u.QCount; k++) refund += SimRules.UpfrontStamina(C, u.Q[k].Type, u.Q[k].Bonus, u.Q[k].Aimed);
            u.QCount = cut;
            int cost = 0;
            for (int k = fromAction; k < p.Count; k++)
            {
                cost += SimRules.UpfrontStamina(C, p.Actions[k].Type, p.Actions[k].Bonus, p.Actions[k].Aimed);
                u.QAdd(ToItem(u, p.Actions[k], k));
            }
            u.Sta = Mathf.Clamp(u.Sta + refund - cost, 0, u.S.MaxSta);
        }

        /// <summary>Ordem esperada: maior modificador de iniciativa primeiro, desempate por id (índice).</summary>
        public static void ExpectedOrder(SimState s, int[] order)
        {
            int n = s.Count;
            for (int i = 0; i < n; i++) order[i] = i;
            for (int i = 1; i < n; i++)
            {
                int v = order[i], j = i - 1;
                while (j >= 0 && Before(s, v, order[j])) { order[j + 1] = order[j]; j--; }
                order[j + 1] = v;
            }
            for (int i = n; i < order.Length; i++) order[i] = -1;
        }

        private static bool Before(SimState s, int a, int b)
        {
            int ma = s.Units[a].S.IniMod, mb = s.Units[b].S.IniMod;
            return ma != mb ? ma > mb : a < b;
        }

        // ================================================================ laço

        public void RunToEnd() { while (Step()) { } }

        /// <summary>
        /// Avança até o tick em que a ação <paramref name="planIndex"/> da unidade começaria (ela é a cabeça e ainda não
        /// andou), sem rodar esse tick. Devolve false se a ação nunca começa neste round (round acabou/morreu).
        /// </summary>
        public bool RunUntilActionStart(uint unitId, int planIndex)
        {
            int idx = S.IndexOf(unitId);
            if (idx < 0) return false;
            while (S.RoundActive)
            {
                var u = S.Units[idx];
                if (u.IsDead) return false;
                if (u.QCount > 0 && u.Q[0].PlanIndex == planIndex && u.Q[0].Elapsed == 0 && !u.Q[0].IsLost && !u.Q[0].IsReaction) return true;
                if (!Step()) return false;
            }
            return false;
        }

        private bool Active(SimUnit u) => u.Released && u.OwnTicks < S.Segment;

        private bool IsFinished(SimUnit u) =>
            u.IsDead || u.OwnTicks >= S.Segment || (u.QCount == 0 && !(u.PolicyDriven && u.PolicyTicks < C.MaxQueueTicks));

        /// <summary>RoundManager.UpdateCascadeRelease (RoundManager.cs:1748): o próximo entra quando o anterior fez 2 ações ou acabou.</summary>
        private void UpdateRelease()
        {
            for (int k = 0; k < S.OrderCount; k++)
            {
                var u = S.Units[S.Order[k]];
                if (u.Released) continue;
                if (k > 0)
                {
                    var pred = S.Units[S.Order[k - 1]];
                    if (!pred.Released) break;
                    if (!(pred.OwnTicks >= 2 || IsFinished(pred))) break;
                }
                u.Released = true;
            }
        }

        private void RefillPolicies()
        {
            for (int i = 0; i < S.Count; i++)
            {
                var u = S.Units[i];
                if (u.IsDead || u.QCount > 0 || !u.PolicyDriven || u.PolicyTicks >= C.MaxQueueTicks || !Active(u)) continue;
                var it = OpponentPolicy.Next(S, i, (OpponentArchetype)u.PolicyArchetype);
                u.QAdd(it);
                u.PolicyTicks += Mathf.Max(1, it.Duration);
            }
        }

        /// <summary>Um tick global. false = o round acabou (efeitos de fim de round já aplicados).</summary>
        public bool Step()
        {
            if (!S.RoundActive) return false;
            int t = S.TickInRound, seg = S.Segment, n = S.Count;
            RefillPolicies();
            if (t >= seg && AllDone()) { EndRound(); return false; }
            if (t > seg * (n + 4)) { EndRound(); return false; }
            UpdateRelease();
            RefillPolicies();
            var c = C;

            // 1) Magia paga no tick em que começa (RoundManager.cs:704); sem recurso, sai da fila.
            for (int i = 0; i < n; i++)
            {
                var u = S.Units[i];
                if (u.IsDead || !Active(u)) continue;
                while (u.QCount > 0)
                {
                    ref var q = ref u.Q[0];
                    if (q.Type != ActionType.Spell || q.Elapsed > 0 || q.Paid) break;
                    var d = q.Def;
                    if (d != null && d.effect == SpellEffect.Leap && u.Info.IsBeast && !CheckAiDash(i)) continue;
                    if (d != null && (u.Mana < d.ManaPart || u.Sta < d.StaminaPart)) { u.QRemoveAt(0); continue; }
                    if (d != null) { u.Mana -= d.ManaPart; u.Sta -= d.StaminaPart; }
                    q.Paid = true;
                    break;
                }
            }
            // 2) Conjurar (não física) no alcance de inimigo provoca (RoundManager.cs:722); acerto atrasa 1 tick.
            for (int i = 0; i < n; i++)
            {
                var u = S.Units[i];
                if (u.IsDead || u.QCount == 0 || !Active(u) || u.Q[0].Type != ActionType.Spell || u.Q[0].Elapsed != 0) continue;
                if (!SimRules.ProvokesOnCast(u.Q[0].Def)) continue;
                Provoke(i, u.Anchor, false);
                if (u.CounterInterrupted && u.QCount > 0 && u.Q[0].Type == ActionType.Spell)
                {
                    u.CounterInterrupted = false;
                    u.DelayOneTick();
                    u.ProvokeImmuneTick = S.GlobalTick + 1;
                    u.AccDelays++;
                }
            }
            // 3) Avança as cabeças (RoundManager.cs:744).
            _mvN = _atN = _spN = _tickN = 0;
            for (int i = 0; i < n; i++)
            {
                var u = S.Units[i];
                if (u.IsDead || u.QCount == 0 || !Active(u)) continue;
                _tick[_tickN++] = i;
                ref var h = ref u.Q[0];
                h.Elapsed++;
                if (h.Elapsed < h.Duration) continue;
                var head = h;
                u.QRemoveAt(0);
                switch (head.Type)
                {
                    case ActionType.Move: _mvIdx[_mvN] = i; _mvDest[_mvN] = head.Dest; _mvBonus[_mvN] = head.Bonus; _mvN++; break;
                    case ActionType.Attack: _atIdx[_atN] = i; _atItem[_atN] = head; _atN++; break;
                    case ActionType.Concentrate: u.GainMana(u.S.ConcentrateMana); break;
                    case ActionType.Breathe: u.GainStamina(c.BreatheStamina); break;
                    case ActionType.Spell: _spIdx[_spN] = i; _spItem[_spN] = head; _spN++; u.PendingLeap = Leaps(head); break;
                }
            }
            for (int k = 0; k < _tickN; k++) S.Units[_tick[k]].OwnTicks++;

            // 4) Muralha barra andadas: conferida na hora de cada uma, como no jogo (RoundManager, Walled): uma magia do tick pode abrir ou fechar o caminho.
            // 5) Fuga por AGI (RoundManager.SplitEarlyMoves, RoundManager.cs:2748).
            _earlyN = 0;
            for (int k = _mvN - 1; k >= 0; k--)
            {
                int m = _mvIdx[k]; var mover = S.Units[m];
                float threat = float.MinValue; bool any = false;
                for (int a = 0; a < _atN; a++) { var x = S.Units[_atIdx[a]]; if (!x.IsDead && Sh.Hostile(_atIdx[a], m)) { any = true; threat = Mathf.Max(threat, x.S.AGI); } }
                for (int a = 0; a < _spN; a++) { var x = S.Units[_spIdx[a]]; if (!x.IsDead && Sh.Hostile(_spIdx[a], m)) { any = true; threat = Mathf.Max(threat, x.S.AGI); } }
                if (any && mover.S.AGI > threat)
                {
                    for (int e = _earlyN; e > 0; e--) { _earlyIdx[e] = _earlyIdx[e - 1]; _earlyDest[e] = _earlyDest[e - 1]; _earlyBonus[e] = _earlyBonus[e - 1]; }
                    _earlyIdx[0] = m; _earlyDest[0] = _mvDest[k]; _earlyBonus[0] = _mvBonus[k]; _earlyN++;
                    RemoveMove(k);
                }
            }
            if (_earlyN > 0 && S.Field.AnyBarrier())
            {
                int kept = 0; for (int e = 0; e < _earlyN; e++) if (!WalledOff(_earlyIdx[e], _earlyDest[e])) { _earlyIdx[kept] = _earlyIdx[e]; _earlyDest[kept] = _earlyDest[e]; _earlyBonus[kept] = _earlyBonus[e]; kept++; }
                _earlyN = kept;
            }
            if (_earlyN > 0) ResolveMoves(_earlyIdx, _earlyDest, _earlyBonus, _earlyN);
            for (int i = 0; i < n; i++) { S.Units[i].PendingMove = false; S.Units[i].MoveCancelled = false; }
            for (int k = 0; k < _mvN; k++) { var pu = S.Units[_mvIdx[k]]; pu.PendingMove = true; pu.PendingMoveDest = _mvDest[k]; }

            // 6) Magias (RoundManager.cs:837), ordem por id.
            for (int k = 0; k < _spN; k++)
            {
                int ci = _spIdx[k];
                S.Units[ci].PendingLeap = false;
                if (S.Units[ci].IsDead) continue;
                SpellDodges(ci, _spItem[k]);
                ResolveSpell(ci, _spItem[k]);
                FlushAutoDodges(false);
            }
            // 7) Ataques (RoundManager.cs:921).
            if (_atN > 0) ResolveAttackSlot();
            // 8) Andadas (RoundManager.cs:925): sem as canceladas/mortas; empurrado segue o Dest deslocado.
            for (int k = _mvN - 1; k >= 0; k--)
            {
                var u = S.Units[_mvIdx[k]];
                if (u.MoveCancelled || u.IsDead) { RemoveMove(k); continue; }
                if (u.PendingMoveDest != _mvDest[k]) _mvDest[k] = u.PendingMoveDest;
                if (S.Field.AnyBarrier() && WalledOff(_mvIdx[k], _mvDest[k])) { u.PendingMove = false; RemoveMove(k); }
            }
            if (_mvN > 0) ResolveMoves(_mvIdx, _mvDest, _mvBonus, _mvN);
            for (int i = 0; i < n; i++) S.Units[i].PendingMove = false;   // como o jogo: a marca vale só até a andada do tick
            // 9) Esquivas perfeitas andam (RoundManager.cs:950).
            FlushAutoDodges(false);
            S.GlobalTick++;
            // 10) Efeitos de tick (RoundManager.cs:959): cheios até o fim do round; depois só de quem ainda age, sem zonas.
            if (t < seg) TickEffects(false, true); else TickEffects(true, false);
            // 11) Atraso / interrupção (RoundManager.cs:965). Bloqueio que segura o golpe inteiro não interrompe (ver o golpe).
            for (int i = 0; i < n; i++)
            {
                var u = S.Units[i];
                if (u.CounterInterrupted)
                {
                    if (!u.IsDead && u.QCount > 0) { u.DelayOneTick(); u.AccDelays++; }
                    u.CounterInterrupted = false; continue;
                }
                if (u.IsDead || u.QCount == 0 || !u.Q[0].Interrupted) continue;
                u.AccLostTicks += u.Q[0].Remaining;
                u.CutCurrentAction();
                u.AccInterrupts++;
            }
            S.TickInRound++;
            return true;
        }

        // ---------------------------------------------------------------- Dash conferido na hora (AiDash, a mesma conta do jogo)
        private readonly List<(Vector2Int at, int fp)> _dashFoes = new List<(Vector2Int, int)>();
        private readonly List<int> _dashFoeIdx = new List<int>();
        private int _dashSelf; private System.Func<int, bool> _dashFoeBody, _dashCovered; private System.Func<Vector2Int, int, int> _dashFar, _dashRange;

        /// <summary>RoundManager.CheckAiDash / AiDash.Apply. false = o Dash saiu da frente da fila.</summary>
        private bool CheckAiDash(int i)
        {
            var u = S.Units[i]; var c = C; _dashSelf = i;
            if (_dashFoeBody == null)
            {
                _dashFoeBody = b => Sh.Hostile(b, _dashSelf);
                _dashCovered = k => { var me = S.Units[_dashSelf]; return Sh.Terrain.ShotBlocked(me.Anchor, me.Fp, _dashFoes[k].at, _dashFoes[k].fp); };
                _dashFar = (a, k) => Sh.Terrain.GoalDist(a, _dashFoes[k].at, _dashFoes[k].fp, S.Units[_dashSelf].Fp);
                _dashRange = (a, k) => S.Units[_dashSelf].RangeFrom(C, Sh.Terrain, a, _dashFoes[k].at, _dashFoes[k].fp);
            }
            _dashFoes.Clear(); _dashFoeIdx.Clear();
            for (int e = 0; e < S.Count; e++)
                if (e != i && !S.Units[e].IsDead && Sh.Hostile(e, i)) { _dashFoes.Add((S.Units[e].Anchor, S.Units[e].Fp)); _dashFoeIdx.Add(e); }
            ref var q = ref u.Q[0];
            var p0 = u.Info.P[0]; int step = Mathf.Max(1, u.MoveStep(S.Field));
            var ask = new AiDash.Ask
            {
                From = u.Anchor, Aim = q.TargetTile, Fp = u.Fp, Reach = SimRules.SpellReach(c, u, S.Field, q.Def), Range = u.AttackRange(c), RangeTo = _dashRange, Step = step,
                Frail = AiDash.Frail(u.Info.AiRole, p0.INT, p0.STR), Low = u.Hp < u.S.MaxHp * c.RetreatHpPct,
                Impact = q.Def.BoostLevel(SpellBoost.Impact) > 0, Strikes = AiDash.StrikeFits(u.Info.AttackTicks, q.Duration, StrikeLater(u), S.Segment - u.OwnTicks),
            };
            var use = AiDash.Decide(ask, _dash.Set(S, i, true), _dashFoes, _dashFoeBody, _dashCovered, _dashFar, out var aim, out int foe);
            switch (use)
            {
                case DashUse.Keep: return true;
                case DashUse.Aim: q.TargetTile = aim; q.TargetIdx = -1; return true;
                case DashUse.Strike:
                {
                    int e = _dashFoeIdx[foe]; bool longer = u.Info.AttackTicks > q.Duration;
                    u.Q[0] = new SimQueueItem { Type = ActionType.Attack, Mode = AttackMode.Unit, TargetIdx = e, TargetTile = S.Units[e].Anchor, Duration = u.Info.AttackTicks, PlanIndex = q.PlanIndex };
                    if (longer) u.QCount = AiDash.KeepInRound(u.QCount, S.Segment - u.OwnTicks, k => Mathf.Max(0, u.Q[k].Duration - u.Q[k].Elapsed));
                    return false;
                }
                case DashUse.Walk:
                {
                    var T = Sh.Terrain; int fp = u.Fp;
                    var way = WalkRoute.Closest(u.Anchor, _dashFoes[foe].at, u.Anchor, step, step, a => T.Stands(a, fp) && !T.TopBars(u.Anchor, a, fp) && !S.Field.WallBars(u.Anchor, a, fp),
                                                a => { for (int o = 0; o < S.Count; o++) if (o != i && !S.Units[o].IsDead && SimRules.Overlap(S.Units[o].Anchor, S.Units[o].Fp, a, fp)) return false; return true; }, T.CanStep, a => _dashFar(a, foe));
                    if (way == null) { u.QRemoveAt(0); return false; }
                    u.Q[0] = new SimQueueItem { Type = ActionType.Move, Dest = way[way.Count - 1], Duration = Mathf.Max(1, c.TicksMove), TargetIdx = -1, PlanIndex = q.PlanIndex };
                    return false;
                }
                default: u.QRemoveAt(0); return false;
            }
        }

        private static bool StrikeLater(SimUnit u) { for (int k = 1; k < u.QCount; k++) if (u.Q[k].Type == ActionType.Attack) return true; return false; }

        private bool AllDone()
        {
            for (int i = 0; i < S.Count; i++) if (!IsFinished(S.Units[i])) return false;
            return true;
        }

        /// <summary>Fim da cascata (RoundManager.cs:1046): relógio volta ao múltiplo do round; RoundEndEffects (1806).</summary>
        private void EndRound()
        {
            int per = Mathf.Max(1, C.TicksPerRound);
            int before = S.GlobalTick;
            S.GlobalTick = ((S.GlobalTick + per - 1) / per) * per;
            for (int i = 0; i < S.Count; i++)
            {
                var u = S.Units[i];
                if (u.ProvokeImmuneTick >= before) u.ProvokeImmuneTick = S.GlobalTick;
                if (u.IsDead) continue;
                if (C.PassiveRegen) { u.GainStamina(u.S.StaRegenRound); if (u.S.MaxMana > 0) u.GainMana(u.S.ManaRegenRound); }
                u.EndRoundBuffs();
                u.ReactionsLeft = 1 + (u.ForesightRounds > 0 ? u.ForesightReactions : 0);   // Unit.ResetReactionsForRound
                u.CarriedTicks = Mathf.Min(u.QueueTicksRemaining(), C.MaxQueueTicks);
            }
            EndRoundWalls();
            S.RoundActive = false;
        }

        /// <summary>RoundManager.RouteBlockedByBarrier: nenhuma rota até o destino por causa da Muralha.</summary>
        private bool WalledOff(int m, Vector2Int dest) { var u = S.Units[m]; return !u.Info.IsBeast && Sh.Terrain.Route(u.Anchor, dest, u.Fp, WalkRoute.Limit(Mathf.Max(1, u.MoveStep(S.Field)), u.Fp), S.Field) == null; }

        private void RemoveMove(int k)
        {
            for (int j = k; j < _mvN - 1; j++) { _mvIdx[j] = _mvIdx[j + 1]; _mvDest[j] = _mvDest[j + 1]; _mvBonus[j] = _mvBonus[j + 1]; }
            _mvN--;
        }

        // ================================================================ dano

        /// <summary>Unit.TakeDamage (Unit.cs:1611) em centi-HP: conjuração não física acumula e interrompe no limite.</summary>
        private void TakeDamage(int idx, long centi, double var, int src)
        {
            if (centi <= 0) return;
            var u = S.Units[idx];
            if (u.IsDead) return;
            int d = (int)Mathf.Min(centi, int.MaxValue / 4);
            u.Hp -= d; u.AccTaken += d; u.AccVar += (long)var;
            if (src >= 0 && src != idx)
            {
                var su = S.Units[src];
                su.AccDealt += d;
                if (su.Info.IsBeast) u.AccFromBeasts += d; else u.AccFromOpp += d;
            }
            if (u.QCount > 0 && u.Q[0].Type == ActionType.Spell && SimRules.ProvokesOnCast(u.Q[0].Def) && u.Q[0].Def != null)
            {
                ref var q = ref u.Q[0];
                q.DamageTaken += d;
                int limit = u.S.InterruptThreshold * 100;
                if (q.DamageTaken >= limit) q.Interrupted = true;
                int risk = SimRules.DeathPermille(limit, q.DamageTaken, var);
                if (risk > u.AccInterruptRisk) u.AccInterruptRisk = risk;
            }
            if (u.Hp <= 0) { u.QClear(); u.CarriedTicks = 0; }
        }

        // ================================================================ reações

        /// <summary>RoundManager.ApplyReaction (RoundManager.cs:3320): gasta a reação e a fila anda 1 tick.</summary>
        private void ApplyReaction(int idx, ReactionKind k)
        {
            var u = S.Units[idx];
            u.Sta = Mathf.Max(0, u.Sta - C.ReactionCost(k));
            u.ReactionsLeft = Mathf.Max(0, u.ReactionsLeft - 1);
            u.ReactionPush();
            u.AccReactions++;
        }

        private int DefenseMask(int idx)
        {
            var u = S.Units[idx]; int m = 0;
            if (!u.PerfectDodged && u.CanReact(C, ReactionKind.Dodge)) m |= SimReactions.Bit(ReactionKind.Dodge);
            if (u.CanReact(C, ReactionKind.Block)) m |= SimReactions.Bit(ReactionKind.Block);
            return m;
        }

        /// <summary>Reage (Esquivar/Bloquear) a um golpe de <paramref name="from"/> com forma em <paramref name="aim"/> (shape = null: sem forma).</summary>
        private void DefendAgainst(int idx, int from, Vector2Int[] shape, Vector2Int aim, int areaR, Vector2Int areaCenter, int expectedCenti, bool preDodge = true)
        {
            var u = S.Units[idx];
            if (u.IsDead) return;
            // RoundManager.PerfectPreDodge (RoundManager.cs:2555): sai antes do golpe; só defende quem continuou na forma.
            // O protegido e o protetor de um Interpor não pré-esquivam (preDodge = false).
            var fu = S.Units[from];
            if (preDodge && shape != null && u.PerfectDodges > 0 && Sh.Hostile(idx, from))
            {
                u.PerfectDodges--; u.PerfectDodged = true;
                u.AutoDodgeExtra = Mathf.Max(0, Mathf.FloorToInt(u.S.AGI + u.S.DEX) - u.DodgeMoveTiles());
                DodgeMove(idx, shape, aim, -1, default, from);
                if (ShapeTable.TilesOn(shape, aim, u.Anchor, u.Fp) == 0) return;
            }
            if (!u.CanReactAny(C)) return;
            int mask = DefenseMask(idx);
            if (mask == 0) return;
            var k = SimReactions.Pick(S, idx, mask, -1, expectedCenti);
            if (k != ReactionKind.Dodge && k != ReactionKind.Block) return;
            ApplyReaction(idx, k);
            if (k == ReactionKind.Block) { u.BlockFlat = u.S.BlockAmount; return; }
            u.DodgeReactTiles = 1;
            DodgeMove(idx, shape, aim, areaR, areaCenter, from);
        }

        /// <summary>
        /// RoundManager.DodgeMove (RoundManager.cs:2649): anda até DodgeMoveTiles (+ extra da esquiva perfeita) para a âncora
        /// com menos corpo dentro da forma (empate: mais perto, depois y, x); sem forma, a mais longe de quem atacou.
        /// </summary>
        private void DodgeMove(int idx, Vector2Int[] shape, Vector2Int aim, int areaR, Vector2Int areaCenter, int from)
        {
            var u = S.Units[idx];
            int nTiles = u.DodgeMoveTiles() + u.AutoDodgeExtra;
            u.AutoDodgeExtra = 0;
            int fp = u.Fp;
            bool cells = shape != null || areaR >= 0;
            var reach = Sh.Terrain.OnTop(u.Anchor, fp) ? Sh.Terrain.ReachableMove(u.Anchor, nTiles, fp) : Sh.Terrain.Reachable(u.Anchor, nTiles, fp);   // em cima da Muralha, de uma crista ou de um objeto dá para pular fora
            var start = u.Anchor;
            Vector2Int best = start; int bestIn = int.MaxValue, bestD = int.MaxValue, bestFar = int.MinValue;
            var fu = from >= 0 ? S.Units[from] : null;
            bool startSeen = false;
            for (int r = 0; r <= reach.Length; r++)
            {
                Vector2Int a;
                if (r < reach.Length) { a = reach[r]; if (a == start) startSeen = true; }
                else { if (startSeen) break; a = start; }
                if (!C.UnitsOverlapInAction && a != start && BlockedByUnit(idx, a)) continue;
                int inside = shape != null ? ShapeTable.TilesOn(shape, aim, a, fp) : areaR >= 0 ? SimRules.TilesInArea(a, fp, areaCenter, areaR) : 0;
                int d = Mathf.Abs(a.x - start.x) + Mathf.Abs(a.y - start.y);
                int far = fu != null ? SimRules.Gap(a, fp, fu.Anchor, fu.Fp) : 0;
                bool better = cells
                    ? (inside < bestIn || (inside == bestIn && (d < bestD || (d == bestD && (a.y < best.y || (a.y == best.y && a.x < best.x))))))
                    : (far > bestFar || (far == bestFar && (d < bestD || (d == bestD && (a.y < best.y || (a.y == best.y && a.x < best.x))))));
                if (better) { best = a; bestIn = inside; bestD = d; bestFar = far; }
            }
            if (best == start && fu != null)
            {
                int bestFar2 = SimRules.Gap(start, fp, fu.Anchor, fu.Fp);
                for (int r = 0; r < reach.Length; r++)
                {
                    var a = reach[r];
                    if (!C.UnitsOverlapInAction && a != start && BlockedByUnit(idx, a)) continue;
                    int far = SimRules.Gap(a, fp, fu.Anchor, fu.Fp);
                    if (far > bestFar2 || (far == bestFar2 && best != start && (a.y < best.y || (a.y == best.y && a.x < best.x)))) { bestFar2 = far; best = a; }
                }
            }
            if (cells) u.DodgeReactTiles = 0;
            u.Anchor = best;
        }

        /// <summary>Corpo de 'fp' na célula 'c' encosta em alguma unidade viva que não seja 'g' nem 'target'.</summary>
        private bool OverlapsOthers(Vector2Int c, int fp, int g, int target)
        {
            for (int j = 0; j < S.Count; j++)
            {
                if (j == g || j == target || S.Units[j].IsDead) continue;
                if (SimRules.Overlap(c, fp, S.Units[j].Anchor, S.Units[j].Fp)) return true;
            }
            return false;
        }

        private bool BlockedByUnit(int idx, Vector2Int a)
        {
            var u = S.Units[idx];
            for (int j = 0; j < S.Count; j++)
            {
                if (j == idx || S.Units[j].IsDead) continue;
                if (SimRules.Overlap(a, u.Fp, S.Units[j].Anchor, S.Units[j].Fp)) return true;
            }
            return false;
        }

        private void QueueAutoDodge(int t, int attacker)
        {
            if (_adN >= _adT.Length) return;
            _adT[_adN] = t; _adA[_adN] = attacker; _adN++;
        }

        /// <summary>RoundManager.PlayAutoDodges (RoundManager.cs:2689): extra = round((AGI+DEX)/4), anda para longe do atacante.</summary>
        private void FlushAutoDodges(bool onlyEscaped)
        {
            for (int i = 0; i < _adN;)
            {
                int t = _adT[i], a = _adA[i];
                if (onlyEscaped && !_escaped[t]) { i++; continue; }
                for (int j = i; j < _adN - 1; j++) { _adT[j] = _adT[j + 1]; _adA[j] = _adA[j + 1]; }
                _adN--;
                var u = S.Units[t];
                if (u.IsDead) continue;
                u.AutoDodgeExtra = Mathf.RoundToInt((u.S.AGI + u.S.DEX) / 4f);
                DodgeMove(t, null, default, -1, default, a);
            }
        }

        // ================================================================ golpe de oportunidade

        /// <summary>
        /// RoundManager.Provoke (RoundManager.cs:2533): só o inimigo corpo a corpo de maior DEX (empate: menor id) com reação
        /// e alcance; ele aceita (política), gasta a reação (a fila dele anda 1 tick), o provocador pode Esquivar/Bloquear e o
        /// golpe sai centrado nele. Acertou → CounterInterrupted (quem chamou decide o atraso).
        /// </summary>
        private bool Provoke(int p, Vector2Int at, bool useOnly)
        {
            var pu = S.Units[p];
            if (pu.IsDead || pu.ProvokedTick == S.GlobalTick || pu.ProvokeImmuneTick == S.GlobalTick) return false;
            int best = -1;
            for (int e = 0; e < S.Count; e++)
            {
                if (e == p || (useOnly && !_only[e])) continue;
                var eu = S.Units[e];
                if (eu.IsDead || !Sh.Hostile(e, p) || !eu.CanReact(C, ReactionKind.CounterAttack) || !eu.Info.Melee) continue;
                if (SimRules.Gap(at, pu.Fp, eu.Anchor, eu.Fp) > eu.OppRangeTo(C, Sh.Terrain, at, pu.Fp)) continue;
                if (best < 0 || eu.S.DEX > S.Units[best].S.DEX) best = e;
            }
            if (best < 0) return false;
            pu.ProvokedTick = S.GlobalTick;
            if (SimReactions.Pick(S, best, SimReactions.Bit(ReactionKind.CounterAttack), -1, 0) != ReactionKind.CounterAttack) return false;
            ApplyReaction(best, ReactionKind.CounterAttack);
            var striker = S.Units[best];
            if (striker.IsDead || pu.IsDead) return false;
            // O provocador pode Esquivar/Bloquear o contra-golpe (2026-12-05). O golpe mira o corpo onde ele estiver; na Esquiva perfeita, onde ele estava.
            var offs = striker.Info.Shape.For(SimRules.Center(striker.Anchor, striker.Fp), SimRules.Center(pu.Anchor, pu.Fp), false);
            var oppAim = SimRules.Center(pu.Anchor, pu.Fp);   // mira travada antes da esquiva
            DefendAgainst(p, best, offs, oppAim, -1, default, 0);
            if (pu.CounterInterrupted) { pu.CounterInterrupted = false; pu.DodgeReactTiles = 0; pu.BlockFlat = 0; }
            float mult = C.AooDamageMult * (striker.Info.SharpCounter ? 1.3f : 1f);
            bool saveV = _vertical; _vertical = false;
            ResetDefense();
            Strike(best, pu.PerfectDodged ? oppAim : SimRules.Center(pu.Anchor, pu.Fp), false, p, mult, -1, -1, default, false, true, false, false, false);
            pu.PerfectDodged = false;
            _vertical = saveV;
            bool hit = _anyHit;
            if (hit) pu.AccAooTaken++;
            if (hit && !pu.IsDead) pu.CounterInterrupted = true;
            return hit;
        }

        // ================================================================ golpe

        private void ResetDefense()
        {
            for (int i = 0; i < S.Count; i++) { _defFix[i] = -1; _defBlock[i] = -1; }
        }

        /// <summary>AttackResolver.Catches: a altura deixa a forma da arma pegar este corpo? (o alvo do clique não passa por aqui)</summary>
        private bool Catches(SimUnit a, Vector2Int body, int fp, bool offhand = false) =>
            HighGround.Catches(offhand ? a.Info.OffReach : a.AttackRange(C), offhand ? a.Info.Offhand.KindRange > 1 : !a.Info.Melee, Sh.Terrain.HighLevels(a.Anchor, a.Fp, body, fp), SimRules.Gap(a.Anchor, a.Fp, body, fp));

        /// <summary>
        /// AttackResolver.Strike (AttackResolver.cs:277) em valor esperado. Resultado em _anyHit/_blockedBy/_hitT/_missed*/_emptyMiss.
        /// </summary>
        private void Strike(int a, Vector2Int aim, bool freeAim, int primary, float dmgMult, int interceptor, int guarded, Vector2Int guardedFrom,
                            bool forceHit, bool opportunity, bool power, bool aimed, bool offhand)
        {
            _anyHit = false; _blockedBy = -1; _emptyMiss = false; _missedN = 0; _missed0 = -1;
            // A 2ª arma soma os acertos ao golpe (AttackResolver.cs:136-139: main.Hit.AddRange(second.Hit)); não zera.
            if (!offhand) System.Array.Clear(_hitT, 0, _hitT.Length);
            var au = S.Units[a];
            var c = C;
            bool curve = !opportunity && !_teleRetry && au.CurveReady;
            if (!offhand) _curvedShot = curve;
            if (curve && primary >= 0 && !S.Units[primary].IsDead && !S.Units[primary].PerfectDodged) aim = SimRules.Center(S.Units[primary].Anchor, S.Units[primary].Fp);
            var table = offhand ? au.Info.OffShape : au.Info.Shape;
            if (table == null) return;
            var offs = table.For(SimRules.Center(au.Anchor, au.Fp), aim, _vertical);
            int shapeTiles = offhand ? AttackShape.CenteredTiles(au.Info.Offhand) : au.Info.ShapeTiles;
            var curve0 = offhand ? au.S.OffCurve : au.S.Curve;
            int first = -1, count = 0;
            for (int i = 0; i < S.Count; i++)
            {
                _tiles[i] = 0;
                var u = S.Units[i];
                if (i == a || u.IsDead || !Sh.Hostile(i, a)) continue;
                int nT = ShapeTable.TilesOn(offs, aim, u.Anchor, u.Fp);
                if (nT <= 0 || (!_teleRetry && i != primary && !Catches(au, u.Anchor, u.Fp, offhand))) continue;
                _tiles[i] = curve0.Count(SimRules.EffectiveTiles(shapeTiles, u.Fp, nT));
                if (first < 0) first = i;
                count++;
            }
            // Interpor: o protetor fica com os tiles do protegido (contados de onde ele estava).
            if (interceptor >= 0 && guarded >= 0 && !S.Units[guarded].IsDead)
            {
                int n0 = ShapeTable.TilesOn(offs, aim, guardedFrom, S.Units[guarded].Fp);
                if (n0 > 0 && (guarded == primary || Catches(au, guardedFrom, S.Units[guarded].Fp, offhand))) { if (_tiles[guarded] == 0) count++; _tiles[guarded] = curve0.Count(SimRules.EffectiveTiles(shapeTiles, S.Units[guarded].Fp, n0)); if (first < 0 || guarded < first) first = guarded; }
            }
            if (interceptor >= 0 && guarded >= 0 && _tiles[guarded] > 0 && !S.Units[interceptor].IsDead)
            {
                if (_tiles[interceptor] == 0) count++;
                _tiles[interceptor] = _tiles[guarded]; _tiles[guarded] = 0;
            }
            int aimDmg = !opportunity && aimed ? Mathf.RoundToInt(au.S.DEX * c.AimDexMultiplier) : 0;
            int fury = opportunity ? 0 : au.FuryPotency;
            bool furyBurn = fury > 0 && au.FuryBurn;
            if (!opportunity) au.SpendFury();
            power = power && !opportunity;

            // Golpe em tile fere a Muralha: dano por célula × células da forma sobre cada bloco (GridManager.HitCells).
            if (freeAim && !opportunity)
            {
                int perCell = Mathf.Max(1, Mathf.RoundToInt(au.S.DamagePerTile)); bool wallHit = Sh.Terrain.HitBlocks(offs, aim, perCell, S.Field);   // crista e objeto também
                for (int z = S.Field.Count - 1; z >= 0; z--)
                {
                    if (S.Field.Zones[z].Kind != SpellEffect.Barrier) continue;
                    int on = 0; for (int k = 0; k < offs.Length; k++) if (S.Field.Zones[z].ContainsCell(aim.x + offs[k].x, aim.y + offs[k].y)) on++;
                    if (on > 0) { wallHit = true; S.Field.DamageWall(z, perCell * on); }
                }
                if (wallHit && count == 0) return;
            }
            if (count == 0)
            {
                if (curve && !au.IsDead) { au.SpendCurve(); _emptyMiss = true; _emptyMissAim = aim; }
                return;
            }
            int lineT = primary >= 0 && !S.Units[primary].IsDead ? primary : first;
            var lu = S.Units[lineT];
            bool ranged = SimRules.Gap(au.Anchor, au.Fp, lu.Anchor, lu.Fp) > 1;
            bool ricochet = false;
            if (curve && ranged) { ricochet = au.CurveRicochet; au.SpendCurve(); }
            else if (curve && freeAim) { au.SpendCurve(); curve = false; }
            else curve = false;
            if (!offhand) _curvedShot = curve;   // colado não é teleguiado: o Hit Again volta a medir o alcance
            int scale = 1000;   // ‰ de o golpe sair (Tempestade de areia: 50%)
            if (!curve && !_teleRetry && ranged && Sh.Terrain.ShotStop(au.Anchor, au.Fp, lu.Anchor, lu.Fp) is Vector2Int stop)
            {   // prop alto, parede ou Muralha segura o tiro; a Muralha apanha
                S.Field.DamageWall(S.Field.BarrierAt(stop.x, stop.y), Mathf.Max(1, Mathf.RoundToInt(curve0.PerTile(_tiles[lineT]) * _tiles[lineT]))); return;
            }
            if (!curve && !_teleRetry && ranged)
            {
                int wall = S.Field.BarrierOnLine(au.Anchor, au.Fp, lu.Anchor, lu.Fp);
                if (wall >= 0) { S.Field.DamageWall(wall, Mathf.RoundToInt(curve0.PerTile(_tiles[lineT]) * _tiles[lineT])); return; }
                if (S.Field.SandstormOnLine(au.Anchor, lu.Anchor)) scale = 500;
            }
            float strikeMult = dmgMult * (power ? c.PowerStrikeMult : 1f) * (freeAim ? c.FreeAimDamageMult : 1f);
            float hit = au.HitChance(c, S.Field) + (freeAim ? c.FreeAimHitBonus : 0f);
            bool ricocheted = false;
            for (int i = 0; i < S.Count; i++)
            {
                int tiles = _tiles[i];
                if (tiles <= 0) continue;
                var t = S.Units[i];
                if (_defFix[i] < 0) { _defFix[i] = Mathf.Max(0, t.S.PhysDef); _defBlock[i] = Mathf.Max(0, t.BlockFlat); }
                var si = new StrikeIn
                {
                    Tiles = tiles, PerTile = curve0.PerTile(tiles) * strikeMult,
                    AimDmg = aimDmg, High = Sh.Terrain.HighLevels(au.Anchor, au.Fp, t.Anchor, t.Fp),
                    FuryDmg = fury > 0 ? Mathf.RoundToInt((au.S.STR + au.S.VIT) * fury) : 0,
                    HitChance = hit, CritChance = au.S.CritChance, ForceHit = forceHit, NoRemoval = curve || forceHit || t.PerfectDodged,
                    Perfect = t.PerfectDodges > 0 && !t.PerfectDodged, PerfectTiles = SimRules.PerfectDodgeTiles(t.S.AGI, t.S.DEX, tiles),
                    ReactDodge = t.DodgeReactTiles > 0, DodgeFrac = t.S.DodgeFrac, DodgeChance = t.S.DodgeChance,
                    PhysReduction = t.S.PhysReduction, Variance = c.DamageVariance, CritMul = c.CritDamageMul,
                    Fix = _defFix[i], Block = _defBlock[i], Floor = c.MinDamageFloor, Barrier = t.PhysBarrier, BlockFlatOn = t.BlockFlat > 0,
                };
                var o = SimRules.ExpectHit(si);
                long exp = o.ExpCenti * scale / 1000;
                double var = o.VarCenti2 * scale / 1000.0;
                int pDmg = o.PDamage * scale / 1000, pEsc = 1000 - (1000 - o.PEscape) * scale / 1000;
                if (si.Perfect && !si.NoRemoval && o.PNonMiss * scale / 1000 >= 500) { t.PerfectDodges--; QueueAutoDodge(i, a); }
                if (pEsc >= 500) { if (_missedN == 0) _missed0 = i; _missedN++; _escaped[i] = true; }
                t.PhysBarrier = Mathf.Max(0, t.PhysBarrier - (int)((o.ExpBarrierCenti * scale / 1000 + 50) / 100));
                _defFix[i] = Mathf.Max(0, _defFix[i] - (int)((o.ExpFixUsedCenti + 50) / 100));
                // DefensePool: o bloqueio gasto aqui sai do pool; a 2ª arma recebe o resto (AttackResolver.cs:463).
                _defBlock[i] = Mathf.Max(0, _defBlock[i] - (int)((o.ExpBlockUsedCenti + 50) / 100));
                // Last.BlockedBy = t só pelo Bloquear que segurou tudo (AttackResolver.cs:469); a barreira não empurra o atacante.
                if (o.PAbsBlock * scale / 1000 >= 500) _blockedBy = i;
                TakeDamage(i, exp, var, a);
                if (o.PStruck * scale / 1000 >= 500 && t.Thorns > 0 && t.StoneSkinRounds > 0 && !ranged && !au.IsDead) TakeDamage(a, t.Thorns * 100, 0, i);   // Espinhos: vale mesmo com a barreira segurando
                if (pDmg >= 500)
                {
                    _anyHit = true; _hitT[i] = true;
                    if (furyBurn && !t.IsDead)
                    {
                        int bt = c.TicksPerRound;
                        t.BurnTicks = Mathf.Max(t.BurnTicks, t.Info.FireResist ? Mathf.Max(1, bt / 2) : bt);
                        t.BurnDmg = Mathf.Max(t.BurnDmg, 1);
                    }
                    if (ricochet && !ricocheted)
                    {
                        ricocheted = true;
                        int bestR = -1, bestGap = int.MaxValue;
                        for (int j = 0; j < S.Count; j++)
                        {
                            var oj = S.Units[j];
                            if (j == i || oj.IsDead || !Sh.Hostile(j, a)) continue;
                            int g = SimRules.Gap(t.Anchor, t.Fp, oj.Anchor, oj.Fp);
                            if (g <= 2 && g < bestGap) { bestR = j; bestGap = g; }
                        }
                        if (bestR >= 0) TakeDamage(bestR, System.Math.Max(100L, exp / 2), var / 4, a);
                    }
                }
                t.DodgeReactTiles = 0; t.BlockFlat = 0;
            }
        }

        // ================================================================ ataques

        /// <summary>RoundManager.RetargetAi: o alvo da fera fugiu do alcance ou caiu (ou o bloco mirado já caiu), e outro inimigo está ao alcance com o caminho livre: o golpe
        /// vai nele. Sem outro, bate no que sustenta quem está no alto de crista ou objeto.</summary>
        private void RetargetAi()
        {
            for (int k = 0; k < _atN; k++)
            {
                int a = _atIdx[k]; var u = S.Units[a]; ref var it = ref _atItem[k];
                bool tile = it.Mode == AttackMode.Tile;
                if ((it.Mode != AttackMode.Unit && !tile) || u.IsDead || !u.Info.IsBeast) continue;
                if (tile ? SimRules.Gap(u.Anchor, u.Fp, it.TargetTile, 1) <= u.AimRangeFrom(C, Sh.Terrain, u.Anchor, it.TargetTile) && (BlockStands(it.TargetTile) || AnyInShape(a, it.TargetTile, it.Vertical)) : it.TargetIdx >= 0 && Strikes(u, S.Units[it.TargetIdx], out _)) continue;
                int best = -1, bestGap = int.MaxValue, above = -1, aboveGap = int.MaxValue;   // o mais perto; empate: o de menor id, que é a ordem da lista
                for (int o = 0; o < S.Count; o++)
                {
                    if (o == a || !Sh.Hostile(o, a) || S.Units[o].IsDead) continue; var e = S.Units[o];
                    if (Strikes(u, e, out int g) && g < bestGap) { best = o; bestGap = g; }
                    if (g < aboveGap && Sh.Terrain.LeavesTop(e.Anchor, e.Fp)) { above = o; aboveGap = g; }
                }
                if (best >= 0) { it.Mode = AttackMode.Unit; it.TargetIdx = best; it.TargetTile = S.Units[best].Anchor; }
                else if (above >= 0 && Sh.Terrain.BreakAim(a, u.Anchor, u, u.S.DamagePerTile, u.AttackRange(C), S.Units[above].Anchor, S.Units[above].Fp, null, S.Field, out var stone)) { it.Mode = AttackMode.Tile; it.TargetIdx = -1; it.TargetTile = stone; it.Vertical = false; }
            }
        }

        /// <summary>GridManager.TryBlockAt no estado simulado: Muralha pelas zonas; crista e objeto, se este round ainda não os derrubou.</summary>
        private bool BlockStands(Vector2Int c)
        {
            if (S.Field.BarrierAt(c.x, c.y) >= 0) return true; if (!Sh.Terrain.BlockAt(c, out var id)) return false;
            for (int i = 0; i < S.Field.BlockCount; i++) if (S.Field.Blocks[i].Id.Equals(id)) return S.Field.Blocks[i].Lost < S.Field.Blocks[i].Hp; return true;
        }

        private bool Strikes(SimUnit u, SimUnit e, out int gap)
        {
            gap = SimRules.Gap(u.Anchor, u.Fp, e.Anchor, e.Fp); if (e.IsDead || gap > u.RangeTo(C, Sh.Terrain, e)) return false;
            return gap <= 1 || (!Sh.Terrain.ShotBlocked(u.Anchor, u.Fp, e.Anchor, e.Fp) && S.Field.BarrierOnLine(u.Anchor, u.Fp, e.Anchor, e.Fp) < 0);
        }

        /// <summary>RoundManager.ResolveAttackSlot (RoundManager.cs:2227). Ordem: iniciativa ESPERADA (mod desc, id).</summary>
        private void ResolveAttackSlot()
        {
            var c = C; RetargetAi();
            // ordem
            for (int i = 1; i < _atN; i++)
            {
                int vi = _atIdx[i]; var vit = _atItem[i]; int j = i - 1;
                while (j >= 0 && Before(S, vi, _atIdx[j])) { _atIdx[j + 1] = _atIdx[j]; _atItem[j + 1] = _atItem[j]; j--; }
                _atIdx[j + 1] = vi; _atItem[j + 1] = vit;
            }
            for (int k = 0; k < _atN; k++)
            {
                int a = _atIdx[k]; var it = _atItem[k];
                var u = S.Units[a];
                if (u.IsDead) continue;
                // Fora do alcance: golpe sai no campo, no alcance máximo (AttackResolver.ClampIfOutOfRange, AttackResolver.cs:94).
                if (it.Mode == AttackMode.Unit && it.TargetIdx >= 0 && !S.Units[it.TargetIdx].IsDead)
                {
                    var tu = S.Units[it.TargetIdx];
                    var tc = SimRules.Center(tu.Anchor, tu.Fp);
                    if (SimRules.Gap(u.Anchor, u.Fp, tu.Anchor, tu.Fp) > u.RangeTo(c, Sh.Terrain, tu))
                    { it.Mode = AttackMode.Tile; it.Clamped = true; it.TargetTile = Sh.Terrain.ClampAim(u.Anchor, u.Fp, u.AttackRange(c), !u.Info.Melee, tc); }
                }
                bool willHit, reaches = true;
                if (it.Mode == AttackMode.Unit)
                {
                    willHit = it.TargetIdx >= 0 && !S.Units[it.TargetIdx].IsDead;   // já está no alcance (clamp acima)
                    if (!willHit)
                    {
                        // alvo morto: ataque perdido, Stamina dos bônus volta (RoundManager.cs:2307)
                        if (it.Bonus) u.GainStamina(c.StaminaPowerStrike);
                        if (it.Aimed) u.GainStamina(c.StaminaAim);
                        continue;
                    }
                }
                else { reaches = SimRules.Gap(u.Anchor, u.Fp, it.TargetTile, 1) <= u.AimRangeFrom(c, Sh.Terrain, u.Anchor, it.TargetTile); willHit = reaches && AnyInShape(a, it.TargetTile, it.Vertical); }
                int target = it.Mode == AttackMode.Unit ? it.TargetIdx : -1;
                _vertical = it.Vertical;
                Vector2Int aim = it.Mode == AttackMode.Tile ? it.TargetTile : SimRules.Center(S.Units[target].Anchor, S.Units[target].Fp);
                var offs = u.Info.Shape.For(SimRules.Center(u.Anchor, u.Fp), aim, it.Vertical);
                bool freeAim = it.Mode == AttackMode.Tile && !it.Clamped;
                // quem está na forma (Preview, AttackResolver.cs:206)
                int inShape = 0;
                for (int i = 0; i < S.Count; i++)
                {
                    _escaped[i] = false;
                    var x = S.Units[i];
                    _only[i] = i != a && !x.IsDead && Sh.Hostile(i, a) && ShapeTable.TilesOn(offs, aim, x.Anchor, x.Fp) > 0 && (i == target || Catches(u, x.Anchor, x.Fp));
                    if (_only[i]) inShape++;
                }
                // Tiro à distância provoca (RoundManager.cs:2363): acerto atrasa o tiro 1 tick.
                if (!u.Info.Melee && inShape > 0)
                {
                    Provoke(a, u.Anchor, false);
                    if (u.IsDead) continue;
                    if (u.CounterInterrupted)
                    {
                        u.CounterInterrupted = false;
                        int d = Mathf.Max(1, u.Info.AttackTicks + (it.Bonus ? c.TicksPowerStrikeExtra : 0));
                        var back = it; back.Duration = d; back.Elapsed = d - 1; back.Paid = true; back.Mode = _atItem[k].Mode; back.Clamped = false;
                        back.TargetTile = _atItem[k].TargetTile;
                        u.QInsert(0, back);
                        u.ProvokeImmuneTick = S.GlobalTick + 1;
                        u.AccDelays++;
                        continue;
                    }
                    // Provoke reusa _only: refaz a marcação de quem está na forma
                    for (int i = 0; i < S.Count; i++) { var x = S.Units[i]; _only[i] = i != a && !x.IsDead && Sh.Hostile(i, a) && ShapeTable.TilesOn(offs, aim, x.Anchor, x.Fp) > 0 && (i == target || Catches(u, x.Anchor, x.Fp)); }
                }
                bool power = it.Bonus && willHit;
                // Interpor (RoundManager.cs:2393): o 1º aliado que topa, por atingido.
                int guardUnit = -1, guarded = -1; Vector2Int guardedFrom = default;
                for (int h = 0; h < S.Count && guardUnit < 0; h++)
                {
                    if (!_only[h]) continue;
                    int g = FindInterceptor(h, a, out var guardAt);
                    if (g < 0) continue;
                    guardedFrom = S.Units[h].Anchor;
                    ApplyReaction(g, ReactionKind.Intercept);
                    // Só o protetor anda (MoveToGuard); o protegido fica onde está e só recua se o golpe conectar.
                    S.Units[g].Anchor = guardAt;
                    guardUnit = g; guarded = h;
                }
                // Defesas de quem está na forma (o protegido não defende).
                // (RoundManager.cs:2555-2561: o protetor não pré-esquiva, mas reage na lista e de novo logo depois.)
                for (int h = 0; h < S.Count; h++)
                    if (_only[h] && h != guarded && !S.Units[h].IsDead) DefendAgainst(h, a, offs, aim, -1, default, 0, preDodge: h != guardUnit);
                if (guardUnit >= 0 && !S.Units[guardUnit].IsDead) DefendAgainst(guardUnit, a, offs, aim, -1, default, 0, preDodge: false);
                // Golpe (mira travada no ponto planejado): mão principal + 2ª arma com a mesma defesa.
                ResetDefense();
                if (reaches) Strike(a, aim, freeAim, target, 1f, guardUnit, guarded, guardedFrom, false, false, power, it.Aimed, false);
                else { _anyHit = _emptyMiss = _curvedShot = false; _blockedBy = -1; _missedN = 0; System.Array.Clear(_hitT, 0, _hitT.Length); }   // mira em célula fora do alcance: o jogo recusa o golpe (AttackResolver.ResolveMainHand)
                bool anyMain = _anyHit || _missedN > 0 || _emptyMiss, emptyMiss = _emptyMiss;
                // AttackResolver.Last é o golpe principal: quem segurou tudo (BlockedBy) é só o da mão principal (a 2ª arma não o troca).
                int blockedBy = _blockedBy;
                int missedN = _missedN, missed0 = _missed0; bool curvedShot = _curvedShot; var emptyAim = _emptyMissAim;
                if (u.Info.Offhand != null && !u.IsDead && anyMain && (_anyHit || _missedN > 0)
                    && SimRules.Gap(u.Anchor, u.Fp, aim, 1) <= HighGround.Range(u.Info.OffReach, u.Info.Offhand.KindRange > 1, it.Mode == AttackMode.Tile ? Sh.Terrain.AimLevels(u.Anchor, u.Fp, aim) : Sh.Terrain.TopLevels(u.Anchor, u.Fp, aim)))
                {
                    Strike(a, aim, freeAim && !it.Clamped, -1, c.OffhandDamageMult, -1, -1, default, false, false, false, false, true);
                }
                // Quem levou dano no golpe inteiro, 2ª arma inclusa (AttackResolver.cs:136-139 mescla Hit em Last).
                bool guardHit = guardUnit >= 0 && _hitT[guardUnit];
                for (int i = 0; i < S.Count; i++) S.Units[i].PerfectDodged = false;
                // Interpor que conecta (RoundManager.cs:2585): o protegido vai 3 células para longe do atacante; se o golpe
                // encostar no protetor, o atacante recua 1 célula dele. Os empurrões valem depois dos dois golpes.
                if (guardUnit >= 0 && guardHit && !S.Units[guardUnit].IsDead && !S.Units[guarded].IsDead && !u.IsDead)
                {
                    Push(guarded, u.Anchor, SpellResolver.PushStrong);
                    if (SimRules.Gap(u.Anchor, u.Fp, S.Units[guardUnit].Anchor, S.Units[guardUnit].Fp) <= 1)
                        Push(a, S.Units[guardUnit].Anchor, SpellResolver.PushWeak);
                    LandSpikes();
                }
                // Bloqueio que segurou o golpe inteiro (RoundManager.cs:2598): o atacante é empurrado 3 células pelo bloqueador
                // e NÃO perde a ação; a fila dele anda 1 ação para frente, como uma reação.
                if (blockedBy >= 0 && !S.Units[blockedBy].IsDead && !u.IsDead)
                {
                    Push(a, S.Units[blockedBy].Anchor, SpellResolver.PushStrong);
                    u.ReactionPush(); LandSpikes();
                }
                // Hit Again (RoundManager.cs:2433): quem escapou anda primeiro; depois re-mira sem errar.
                if (missedN > 0) FlushAutoDodges(true);
                if ((missedN > 0 || emptyMiss) && !u.IsDead && u.CanReact(c, ReactionKind.HitAgain)
                    && SimReactions.Pick(S, a, SimReactions.Bit(ReactionKind.HitAgain), -1, 0) == ReactionKind.HitAgain)
                {
                    ApplyReaction(a, ReactionKind.HitAgain);
                    Vector2Int hitAim = emptyMiss ? emptyAim : SimRules.Center(S.Units[missed0].Anchor, S.Units[missed0].Fp);
                    // Teleguiado: volta do ponto do erro, sempre perto dele. Senão, AttackResolver.CanAim: a célula, ou o corpo de quem escapou.
                    if (curvedShot || emptyMiss || SimRules.Gap(u.Anchor, u.Fp, hitAim, 1) <= u.AimRangeFrom(c, Sh.Terrain, u.Anchor, hitAim)
                        || SimRules.Gap(u.Anchor, u.Fp, S.Units[missed0].Anchor, S.Units[missed0].Fp) <= u.RangeTo(c, Sh.Terrain, S.Units[missed0]))
                    {
                        ResetDefense();
                        _teleRetry = curvedShot;   // volta do ponto do erro, como no jogo
                        Strike(a, hitAim, true, -1, 1f, -1, -1, default, true, false, false, false, false);
                        _teleRetry = false;
                    }
                }
                FlushAutoDodges(false);
            }
        }

        private bool AnyInShape(int a, Vector2Int aim, bool vertical)
        {
            var u = S.Units[a];
            var offs = u.Info.Shape.For(SimRules.Center(u.Anchor, u.Fp), aim, vertical);
            for (int i = 0; i < S.Count; i++)
            {
                var x = S.Units[i];
                if (i == a || x.IsDead || !Sh.Hostile(i, a)) continue;
                if (ShapeTable.TilesOn(offs, aim, x.Anchor, x.Fp) > 0 && Catches(u, x.Anchor, x.Fp)) return true;
            }
            return false;
        }

        /// <summary>
        /// RoundManager.FindInterceptors + GuardPlan (RoundManager.cs:3199/3438): aliado com reação que alcança uma célula
        /// colada ao atingido; mais vida primeiro. Devolve o 1º que a política aceita.
        /// </summary>
        private int FindInterceptor(int target, int attacker, out Vector2Int guardAt)
        {
            guardAt = default;
            int lastHp = int.MaxValue, lastIdx = -1;
            for (int pass = 0; pass < S.Count; pass++)
            {
                // próximo candidato por (HP desc, id asc), sem alocar
                int cand = -1;
                for (int g = 0; g < S.Count; g++)
                {
                    var gu = S.Units[g];
                    if (g == target || g == attacker || gu.IsDead || Sh.Hostile(g, target) || !gu.CanReact(C, ReactionKind.Intercept)) continue;
                    if (!(gu.Hp < lastHp || (gu.Hp == lastHp && g > lastIdx))) continue;
                    if (cand < 0 || gu.Hp > S.Units[cand].Hp) cand = g;
                }
                if (cand < 0) return -1;
                lastHp = S.Units[cand].Hp; lastIdx = cand;
                if (!GuardPlan(cand, target, attacker, out guardAt)) continue;
                if (SimReactions.Pick(S, cand, SimReactions.Bit(ReactionKind.Intercept), target, 0) == ReactionKind.Intercept) return cand;
            }
            return -1;
        }

        /// <summary>
        /// GuardPlan (RoundManager.cs:3438, 2026-12-09): o protetor anda até 1 andada + VIT (budget) e fica na célula
        /// encostada no protegido mais perto do atacante; empate: a alinhada na linha atacante-protegido (Manhattan).
        /// O protegido não se mexe aqui: só recua depois, se o golpe conectar.
        /// </summary>
        private bool GuardPlan(int g, int target, int attacker, out Vector2Int guardAt)
        {
            var gu = S.Units[g]; var tu = S.Units[target]; var au = S.Units[attacker];
            int fp = gu.Fp, tfp = tu.Fp;
            int budget = Mathf.Max(1, Mathf.RoundToInt(gu.MoveStep(S.Field) + gu.S.VIT));
            var reach = Sh.Terrain.Reachable(gu.Anchor, budget, fp);
            guardAt = default;
            int bestDist = int.MaxValue, bestTie = int.MaxValue;
            // A própria posição do protetor também conta (já pode estar encostado no protegido).
            for (int i = -1; i < reach.Length; i++)
            {
                var cc = i < 0 ? gu.Anchor : reach[i];
                if (SimRules.Gap(cc, fp, tu.Anchor, tfp) > 1) continue;
                // GuardPlan (RoundManager.cs:3438) passa as outras unidades como bloqueios, mas o GridManager só as usa com
                // unitsOverlapInAction desligado (GridManager.cs:1315). Com a flag ligada (padrão), pode terminar em cima de alguém.
                if (i >= 0 && !C.UnitsOverlapInAction && OverlapsOthers(cc, fp, g, target)) continue;
                int d = SimRules.Gap(cc, fp, au.Anchor, au.Fp);
                int tie = Mathf.Abs(cc.x - au.Anchor.x) + Mathf.Abs(cc.y - au.Anchor.y);
                if (d < bestDist || (d == bestDist && tie < bestTie)) { bestDist = d; bestTie = tie; guardAt = cc; }
            }
            return bestDist != int.MaxValue;
        }

        // ================================================================ andadas

        /// <summary>
        /// RoundManager.ResolveMovementSlot (RoundManager.cs:1961): limite de sobreposição (1/3 do menor, LimitOverlap:1915),
        /// golpe de oportunidade na hora para quem fica na metade do alcance (PathStaysInReach:2820) e na borda ao sair
        /// (BorderStrike:2832), andando célula a célula no mesmo relógio (WalkClock).
        /// </summary>
        private void ResolveMoves(int[] idx, Vector2Int[] dest, bool[] bonus, int n)
        {
            var c = C;
            // ordem por id
            for (int i = 1; i < n; i++)
            {
                int vi = idx[i]; var vd = dest[i]; var vb = bonus[i]; int j = i - 1;
                bool byIni = !c.UnitsOverlapInAction;
                while (j >= 0 && (byIni ? Before(S, vi, idx[j]) : vi < idx[j])) { idx[j + 1] = idx[j]; dest[j + 1] = dest[j]; bonus[j + 1] = bonus[j]; j--; }
                idx[j + 1] = vi; dest[j + 1] = vd; bonus[j + 1] = vb;
            }
            for (int i = 0; i < S.Count; i++) _pendingMove[i] = false;
            for (int k = 0; k < n; k++) _pendingMove[idx[k]] = true;
            for (int k = 0; k < n; k++)
            {
                var u = S.Units[idx[k]];
                _wAround[k] = null;
                if (u.IsDead) { dest[k] = u.Anchor; continue; }
                dest[k] = c.UnitsOverlapInAction ? LimitOverlap(idx[k], u.Anchor, dest[k], idx, dest, k) : PartialDest(idx[k], dest[k], idx, dest, k);
            }
            // Só termina em <paramref name="dest"/> quem tem rota real (BFS): obstáculos, altura e Muralha (desvio).
            for (int k = 0; k < n; k++)
            {
                var u = S.Units[idx[k]];
                if (u.IsDead || dest[k] == u.Anchor) { _wRoute[k] = null; _wStop[k] = true; _wFrom[k] = u.Anchor; continue; }
                var route = _wAround[k] ?? Sh.Terrain.Route(u.Anchor, dest[k], u.Fp, Mathf.Max(1, u.MoveStep(S.Field)), S.Field);
                _wRoute[k] = route;
                if (route == null || route.Length == 0) { dest[k] = u.Anchor; _wStop[k] = true; }
                else _wStop[k] = false;
            }
            // golpe na hora (andada inteira na metade do alcance)
            for (int k = 0; k < n; k++)
            {
                int m = idx[k]; var u = S.Units[m];
                _wStop[k] = _wStop[k] || u.IsDead;
                _wFrom[k] = u.Anchor;
                if (_wStop[k] || u.ProvokeImmuneTick == S.GlobalTick || u.ProvokedTick == S.GlobalTick) continue;
                bool any = false;
                for (int e = 0; e < S.Count; e++)
                {
                    _only[e] = false;
                    var eu = S.Units[e];
                    if (e == m || eu.IsDead || !Sh.Hostile(e, m) || !eu.CanReact(c, ReactionKind.CounterAttack) || !eu.Info.Melee) continue;
                    if (SimRules.Gap(u.Anchor, u.Fp, eu.Anchor, eu.Fp) > eu.OppRangeTo(c, Sh.Terrain, u.Anchor, u.Fp)) continue;
                    if (!PathStaysInReach(u.Anchor, _wRoute[k], u.Fp, eu)) continue;
                    _only[e] = true; any = true;
                }
                if (!any) continue;
                Provoke(m, u.Anchor, true);
                if (u.IsDead || !u.CounterInterrupted) continue;
                u.CounterInterrupted = false;
                DelayMove(m, dest[k], bonus[k]);
                _wStop[k] = true;
            }
            // andada célula a célula pela rota real (WalkClock com Cells do GridManager.GetRoute) com o golpe na borda
            int M = 0;
            for (int k = 0; k < n; k++) if (!_wStop[k] && _wRoute[k] != null) M = Mathf.Max(M, _wRoute[k].Length);
            for (int step = 1; step <= M; step++)
                for (int k = 0; k < n; k++)
                {
                    if (_wStop[k]) continue;
                    int m = idx[k]; var u = S.Units[m];
                    if (u.IsDead) { _wStop[k] = true; continue; }
                    var route = _wRoute[k];
                    if (route == null || step > route.Length) continue;
                    var next = route[step - 1];
                    if (BorderStrike(m, next, dest[k], bonus[k])) { _wStop[k] = true; continue; }
                    u.Anchor = next;
                }
            // Espremer: parou dentro de um vão (golpe na borda): volta ao último encaixe inteiro (RoundManager.SettleOnFullAnchor).
            for (int k = 0; k < n; k++)
            {
                var u = S.Units[idx[k]];
                var route = _wRoute[k];
                if (u.IsDead || route == null || Sh.Terrain.Stands(u.Anchor, u.Fp)) continue;
                int at = System.Array.IndexOf(route, u.Anchor);
                var to = _wFrom[k];
                for (int i = at - 1; i >= 0; i--) if (Sh.Terrain.Stands(route[i], u.Fp)) { to = route[i]; break; }
                u.Anchor = to;
            }
        }

        private bool PathStaysInReach(Vector2Int from, Vector2Int[] route, int fp, SimUnit e)
        {
            bool In(Vector2Int a) => SimRules.Gap(a, fp, e.Anchor, e.Fp) <= Mathf.Max(1, e.OppRangeTo(C, Sh.Terrain, a, fp) / 2);
            if (!In(from)) return false;
            for (int i = 0; i < route.Length; i++) if (!In(route[i])) return false;
            return true;
        }

        /// <summary>RoundManager.BorderStrike (RoundManager.cs:2832). true = parou (golpe acertou).</summary>
        private bool BorderStrike(int m, Vector2Int next, Vector2Int dest, bool bonus)
        {
            var u = S.Units[m]; var c = C;
            if (u.IsDead || u.ProvokeImmuneTick == S.GlobalTick || u.ProvokedTick == S.GlobalTick) return false;
            bool any = false;
            for (int e = 0; e < S.Count; e++)
            {
                _only[e] = false;
                var eu = S.Units[e];
                if (e == m || eu.IsDead || !Sh.Hostile(e, m) || !eu.CanReact(c, ReactionKind.CounterAttack) || !eu.Info.Melee) continue;
                if (!HighGround.Leaves(SimRules.Gap(u.Anchor, u.Fp, eu.Anchor, eu.Fp), eu.OppRangeTo(c, Sh.Terrain, u.Anchor, u.Fp), SimRules.Gap(next, u.Fp, eu.Anchor, eu.Fp), eu.OppRangeTo(c, Sh.Terrain, next, u.Fp))) continue;
                _only[e] = true; any = true;
            }
            if (!any) return false;
            Provoke(m, u.Anchor, true);
            if (!u.CounterInterrupted || u.IsDead) return false;
            u.CounterInterrupted = false;
            DelayMove(m, dest, bonus);
            return true;
        }

        /// <summary>Unit.DelayAction com a andada (Duration d, Elapsed d−1) e imunidade no tick seguinte.</summary>
        private void DelayMove(int m, Vector2Int dest, bool bonus)
        {
            var u = S.Units[m];
            int d = Mathf.Max(1, C.TicksMove);
            u.QInsert(0, new SimQueueItem { Type = ActionType.Move, Dest = dest, Bonus = bonus, Duration = d, Elapsed = d - 1, TargetIdx = -1, PlanIndex = -1 });
            u.ProvokeImmuneTick = S.GlobalTick + 1;
            u.AccDelays++;
        }

        /// <summary>RoundManager.LimitOverlap: limita a sobreposição andando pelas células da rota real (BFS), sem o empurrão.</summary>
        private Vector2Int LimitOverlap(int m, Vector2Int from, Vector2Int to, int[] idx, Vector2Int[] dest, int k)
        {
            var u = S.Units[m]; int fp = u.Fp;
            var route = Sh.Terrain.Route(from, to, fp, Mathf.Max(1, u.MoveStep(S.Field)), S.Field);
            if (route == null || route.Length == 0) return Closer(m, from, to, from, idx, dest, k);
            var best = from;
            for (int i = 0; i < route.Length; i++)
            {
                var p = route[i];
                if (!Fits(m, fp, p, from, idx, dest, k)) break;
                if (Sh.Terrain.Stands(p, fp)) best = p;   // só para num encaixe inteiro
            }
            // Contorna quem está no caminho (RoundManager.LimitOverlap, 2026-12-25).
            if (best != to && !Sh.Terrain.Flat && Sh.Terrain.InBounds(to, fp) && Fits(m, fp, to, from, idx, dest, k))
            {
                var T = Sh.Terrain;
                var around = ReachSearch.Path(from, to, a => T.InBounds(a, fp) && !S.Field.WallBars(from, a, fp) && Fits(m, fp, a, from, idx, dest, k), (a, b) => T.CanStep(a, b) && !T.WallBars(a, b, fp), WalkRoute.Limit(Mathf.Max(1, u.MoveStep(S.Field)), fp));
                if (around != null && around.Count > 0) { _wAround[k] = around.ToArray(); return to; }
            }
            return best != to ? Closer(m, from, to, best, idx, dest, k) : best;
        }

        /// <summary>RoundManager.LimitOverlap, caso da IA: a casa livre de onde falta menos até o destino, no lugar de encostar e parar (WalkRoute.Closest).</summary>
        private Vector2Int Closer(int m, Vector2Int from, Vector2Int to, Vector2Int than, int[] idx, Vector2Int[] dest, int k)
        {
            var u = S.Units[m]; int fp = u.Fp, step = Mathf.Max(1, u.MoveStep(S.Field)); var T = Sh.Terrain;
            if (!u.Info.IsBeast || T.Flat || from == to) return than;
            var way = WalkRoute.Closest(from, to, than, step, WalkRoute.Limit(step, fp), a => T.Stands(a, fp) && !T.TopBars(from, a, fp) && !S.Field.WallBars(from, a, fp), a => Fits(m, fp, a, from, idx, dest, k), T.CanStep);
            if (way == null) return than;
            _wAround[k] = way.ToArray();
            return way[way.Count - 1];
        }

        private bool Fits(int m, int wfp, Vector2Int at, Vector2Int prev, int[] idx, Vector2Int[] dest, int k)
        {
            for (int o = 0; o < S.Count; o++)
            {
                if (o == m) continue;
                var ou = S.Units[o];
                if (ou.IsDead) continue;
                // quem anda neste slot e ainda não foi colocado não conta; quem já foi conta no destino limitado
                Vector2Int oa = ou.Anchor;
                if (_pendingMove[o])
                {
                    int pos = -1;
                    for (int q = 0; q < k; q++) if (idx[q] == o) { pos = q; break; }
                    if (pos < 0) continue;
                    oa = dest[pos];
                }
                int ofp = ou.Fp;
                float lim = Mathf.Min(wfp, ofp) / 3f * (wfp < ofp ? (float)wfp / ofp : 1f);
                int pen = SimRules.Penetration(at, wfp, oa, ofp);
                if (pen > lim + 0.001f && pen > SimRules.Penetration(prev, wfp, oa, ofp) + 0.001f) return false;
            }
            return true;
        }

        /// <summary>RoundManager.FindPartialDestination: para no último tile livre da rota real (BFS).</summary>
        private Vector2Int PartialDest(int m, Vector2Int to, int[] idx, Vector2Int[] dest, int k)
        {
            var u = S.Units[m]; var from = u.Anchor; int fp = u.Fp;
            if (from == to) return from;
            var route = Sh.Terrain.Route(from, to, fp, Mathf.Max(1, u.MoveStep(S.Field)), S.Field);
            if (route == null || route.Length == 0) return from;
            var best = from;
            for (int i = 0; i < route.Length; i++)
            {
                var cand = route[i];
                bool free = true;
                for (int o = 0; o < S.Count && free; o++)
                {
                    if (o == m || S.Units[o].IsDead) continue;
                    Vector2Int oa = S.Units[o].Anchor;
                    if (_pendingMove[o]) { int pos = -1; for (int q = 0; q < k; q++) if (idx[q] == o) { pos = q; break; } if (pos < 0) continue; oa = dest[pos]; }
                    if (SimRules.Overlap(cand, fp, oa, S.Units[o].Fp)) free = false;
                }
                if (!free) break;
                if (Sh.Terrain.Stands(cand, fp)) best = cand;   // só para num encaixe inteiro
            }
            return best;
        }

        // ================================================================ magias

        /// <summary>Esquivar também vale contra magia de dano (RoundManager.cs:849): área → sai da área; alvo único → se afasta.</summary>
        private void SpellDodges(int ci, in SimQueueItem it)
        {
            var s = it.Def; var cu = S.Units[ci];
            if (s == null || s.IsPhysical) return;
            if (s.effect != SpellEffect.Damage && s.effect != SpellEffect.Push && s.effect != SpellEffect.CancelMove) return;
            var center = AimCenter(ci, it);
            int r = s.area > 0 ? SimRules.AreaRadius(C, s) : -1;
            for (int i = 0; i < S.Count; i++)
            {
                if (!IsSpellTarget(ci, it, i, center)) continue;
                var tu = S.Units[i];
                if (!tu.CanReact(C, ReactionKind.Dodge)) continue;
                if (SimReactions.Pick(S, i, SimReactions.Bit(ReactionKind.Dodge), -1, 0) != ReactionKind.Dodge) continue;
                ApplyReaction(i, ReactionKind.Dodge);
                tu.DodgeReactTiles = 1;
                DodgeMove(i, null, default, r, center, ci);
            }
        }

        /// <summary>SpellResolver.AimCenter (SpellResolver.cs:928).</summary>
        private Vector2Int AimCenter(int ci, in SimQueueItem it)
        {
            var cu = S.Units[ci];
            if (it.TargetIdx >= 0 && !S.Units[it.TargetIdx].IsDead)
            {
                var t = S.Units[it.TargetIdx];
                var cc = SimRules.Center(t.Anchor, t.Fp);
                if (it.Def == null || it.Def.range <= 0) return cc; int reach = SimRules.SpellReach(C, cu, S.Field, it.Def);   // SpellResolver.ClampFrom
                return SpellResolver.UsesHeight(it.Def) ? Sh.Terrain.ClampAim(cu.Anchor, cu.Fp, reach, true, cc) : SimRules.ClampToReach(cu.Anchor, cu.Fp, reach, cc);
            }
            return it.TargetTile + new Vector2Int(cu.Fp / 2, cu.Fp / 2);
        }

        /// <summary>SpellResolver.HostileTargets (SpellResolver.cs:976) para uma unidade.</summary>
        private bool IsSpellTarget(int ci, in SimQueueItem it, int i, Vector2Int center)
        {
            var s = it.Def; var cu = S.Units[ci]; var u = S.Units[i];
            if (u.IsDead || !Sh.Hostile(i, ci)) return false;
            if (s.area > 0) return SimRules.Gap(u.Anchor, u.Fp, center, 1) <= SimRules.AreaRadius(C, s);
            return SingleTarget(ci, it) == i;
        }

        private int SingleTarget(int ci, in SimQueueItem it)
        {
            var cu = S.Units[ci]; var s = it.Def;
            int t = -1;
            if (it.TargetIdx >= 0 && !S.Units[it.TargetIdx].IsDead)
            {
                var tu = S.Units[it.TargetIdx];
                if (SimRules.Gap(cu.Anchor, cu.Fp, tu.Anchor, tu.Fp) <= SimRules.SpellReachTo(C, cu, S.Field, Sh.Terrain, s, cu.Anchor, tu.Anchor, tu.Fp)) t = it.TargetIdx;
            }
            if (t < 0 && it.TargetIdx < 0) t = UnitAt(it.TargetTile, cu.Fp);
            else if (t < 0 && it.TargetIdx >= 0) t = UnitAt(AimCenter(ci, it), 1);
            if (t >= 0 && t != ci && Sh.Hostile(t, ci)) return t;
            return -1;
        }

        private int UnitAt(Vector2Int a, int fp)
        {
            for (int i = 0; i < S.Count; i++) if (!S.Units[i].IsDead && SimRules.Overlap(S.Units[i].Anchor, S.Units[i].Fp, a, fp)) return i;
            return -1;
        }

        /// <summary>SpellResolver.Resolve (SpellResolver.cs:350).</summary>
        private void ResolveSpell(int ci, SimQueueItem it) { Cast(ci, it); LandSpikes(); }
        private void Cast(int ci, SimQueueItem it)
        {
            var s = it.Def; var cu = S.Units[ci]; var c = C;
            if (s == null || cu.IsDead) return;
            if (SpellResolver.IsPrep(s.effect))
            {
                ApplyPrep(cu, cu, s);
                int share = s.BoostLevel(SpellBoost.Share);
                if (share > 0)
                    for (int i = 0; i < S.Count; i++)
                    {
                        var al = S.Units[i];
                        if (i == ci || al.IsDead || Sh.Hostile(i, ci)) continue;
                        if (SimRules.Gap(cu.Anchor, cu.Fp, al.Anchor, al.Fp) > share) continue;
                        ApplyPrep(cu, al, s);
                    }
                return;
            }
            if (s.effect == SpellEffect.Leap) { Leap(ci, it); return; }
            int stone = 1 + Mathf.RoundToInt(cu.S.INT);   // SpellResolver.ObjectDamage
            if (s.range > 0 && s.effect != SpellEffect.Teleport && s.effect != SpellEffect.Barrier && it.TargetIdx != ci)
            {   // Linha de visão, como no jogo (SpellResolver.StopCell): área, zona e cura também param na parede. O Teleguiado contorna.
                bool on = it.TargetIdx >= 0 && !S.Units[it.TargetIdx].IsDead, homes = cu.CurveReady && it.TargetIdx >= 0 && SpellResolver.Follows(s);
                var to = on ? S.Units[it.TargetIdx].Anchor : it.TargetTile; int tfp = on ? S.Units[it.TargetIdx].Fp : 1;
                if (!homes)
                {
                    var at = Sh.Terrain.ShotStop(cu.Anchor, cu.Fp, to, tfp, tile: !on); int w = at.HasValue ? S.Field.BarrierAt(at.Value.x, at.Value.y) : S.Field.BarrierOnLine(cu.Anchor, cu.Fp, to, tfp);
                    if (at.HasValue || w >= 0) { if (SpellResolver.HurtsObjects(s)) S.Field.DamageWall(w, stone, s.elements); return; }
                }
            }
            bool locked = it.TargetIdx >= 0 && !S.Units[it.TargetIdx].IsDead;
            bool curved = cu.CurveReady && it.TargetIdx >= 0 && SpellResolver.Follows(s);   // alvo que já caiu: vale o chão mirado, como no jogo
            if (curved) { if (locked) it.TargetTile = S.Units[it.TargetIdx].Anchor; cu.SpendCurve(); }
            var center = AimCenter(ci, it);
            if (s.id == "Explosion" && s.BoostLevel(SpellBoost.Element) > 0)
                S.Field.Add(new SimZone { Kind = SpellEffect.ZoneLava, X0 = center.x, Y0 = center.y, X1 = center.x, Y1 = center.y, TicksLeft = c.TicksPerRound, TickDamage = 1, CasterIdx = ci });
            int amount = SimRules.SpellAmountFor(c, cu.Info, cu.S, s, it.TargetIdx >= 0);
            int radius = SimRules.AreaRadius(c, s);
            if (SpellResolver.HurtsObjects(s) && s.area > 0) S.Field.DamageWallsInRect(center.x - radius, center.y - radius, center.x + radius, center.y + radius, stone, s.elements);
            switch (s.effect)
            {
                case SpellEffect.Foresight:
                    cu.ForesightRounds = Mathf.Max(cu.ForesightRounds, SpellResolver.DurationRounds(s)); cu.FreshBuffs |= Unit.RoundBuff.Sight;
                    cu.ForesightPlans = Mathf.Max(cu.ForesightPlans, Mathf.Max(1, s.durationRounds)); int react = SightRule.ReactionsOf(s), cells = SightRule.ShareOf(s);
                    cu.ReactionsLeft += SightRule.Gain(cu.ForesightReactions, react); cu.ForesightReactions = Mathf.Max(cu.ForesightReactions, react);
                    for (int i = 0; i < S.Count; i++)
                    {
                        var u = S.Units[i]; if (i == ci || u.IsDead || Sh.Hostile(i, ci) || !SightRule.Reaches(cu.Anchor, cu.Fp, u.Anchor, u.Fp, cells)) continue;
                        u.ForesightRounds = Mathf.Max(u.ForesightRounds, SpellResolver.DurationRounds(s)); u.ForesightPlans = Mathf.Max(u.ForesightPlans, Mathf.Max(1, s.durationRounds)); u.FreshBuffs |= Unit.RoundBuff.Sight;
                    }
                    return;
                case SpellEffect.Teleport:
                {
                    var land = WindRule.Landing(cu.Anchor, it.TargetTile, SimRules.SpellReach(c, cu, S.Field, s), a => LandFor(ci, a), a => Sh.Terrain.OnTop(a, cu.Fp) || S.Field.BarrierOverlaps(a, cu.Fp));
                    if (!land.HasValue) return;
                    cu.Anchor = land.Value; int haste = WindRule.HasteOf(s), wave = WindRule.WaveOf(s);
                    if (haste > 0) { cu.HasteStep = Mathf.Max(cu.HasteRounds > 0 ? cu.HasteStep : 0, haste); cu.HasteRounds = 1; cu.FreshBuffs |= Unit.RoundBuff.Haste; }
                    if (wave > 0)
                    {   // SpellResolver.Wave: quem estava encostado na queda, em ordem de id
                        _swept.Clear(); for (int i = 0; i < S.Count; i++) if (!S.Units[i].IsDead && Sh.Hostile(i, ci) && SimRules.Gap(cu.Anchor, cu.Fp, S.Units[i].Anchor, S.Units[i].Fp) <= 1) _swept.Add(i);
                        foreach (int i in _swept) PushDir(i, WindRule.Away(cu.Anchor, cu.Fp, S.Units[i].Anchor, S.Units[i].Fp), wave);
                    }
                    return;
                }
                case SpellEffect.Heal:
                {   // SpellResolver.HealArea: o corpo mirado e a área em volta dele
                    var tu = it.TargetIdx >= 0 && !S.Units[it.TargetIdx].IsDead ? S.Units[it.TargetIdx] : null; var out_ = new Vector2Int(radius, radius); Vector2Int healAt; int healSize;
                    if (tu != null && (it.TargetIdx == ci || SimRules.Gap(cu.Anchor, cu.Fp, tu.Anchor, tu.Fp) <= SimRules.SpellReachTo(c, cu, S.Field, Sh.Terrain, s, cu.Anchor, tu.Anchor, tu.Fp))) { healAt = tu.Anchor - out_; healSize = tu.Fp + 2 * radius; }
                    else if (tu != null) { healAt = center - out_; healSize = 2 * radius + 1; } else { healAt = it.TargetTile - out_; healSize = cu.Fp + 2 * radius; }
                    // Bálsamo: aliados (não hostis) na área do centro — travado num aliado, o centro segue o corpo dele;
                    // quem conjura só cura se estiver dentro da área (SpellResolver.cs:483).
                    for (int i = 0; i < S.Count; i++)
                    {
                        var u = S.Units[i];
                        if (u.IsDead || Sh.Hostile(i, ci) || !SimRules.Overlap(u.Anchor, u.Fp, healAt, healSize)) continue;
                        int before = u.Hp;
                        u.Hp = Mathf.Min(u.S.MaxHp * 100, u.Hp + SpellResolver.HealShare(amount, u.Anchor, u.Fp, healAt, healSize) * 100);
                        u.AccHeal += u.Hp - before;
                        u.BurnTicks = 0; u.SoakRounds = 0;
                    }
                    return;
                }
                case SpellEffect.ZoneLava: case SpellEffect.ZoneMud: case SpellEffect.ZoneSteam: case SpellEffect.ZoneSandstorm:
                {
                    var nz = new SimZone
                    {
                        Kind = s.effect, X0 = center.x - radius, Y0 = center.y - radius, X1 = center.x + radius, Y1 = center.y + radius,
                        TicksLeft = SimRules.DurationTicks(c, s), TickDamage = SimRules.TickDamage(c, s), CasterIdx = ci,
                    };
                    S.Field.Add(nz);
                    // SpellResolver.LavaLanding: o Magma fere quem já está embaixo, uma ação, ao cair (menos quem conjurou).
                    if (nz.Kind == SpellEffect.ZoneLava && nz.TickDamage > 0)
                        for (int i = 0; i < S.Count; i++)
                            if (!S.Units[i].IsDead && i != ci && nz.Touches(S.Units[i].Anchor, S.Units[i].Fp)) TakeDamage(i, nz.TickDamage * 100, 0, ci);
                    return;
                }
                case SpellEffect.Barrier:
                {
                    ResolveWall(ci, it, s);
                    return;
                }
            }
            // Dano / Empurrar / Cancelar / Drenar
            int single = s.area > 0 ? -1 : SingleTarget(ci, it);
            int scale = 1000;
            if (!curved && s.area == 0 && single >= 0)
            {
                var t = S.Units[single];
                if (single != ci && Sh.Terrain.ShotStop(cu.Anchor, cu.Fp, t.Anchor, t.Fp) is Vector2Int stop) { if (SpellResolver.HurtsObjects(s)) S.Field.DamageWall(S.Field.BarrierAt(stop.x, stop.y), stone, s.elements); return; }   // prop alto, parede ou Muralha segura a magia
                int wall = S.Field.BarrierOnLine(cu.Anchor, cu.Fp, t.Anchor, t.Fp);
                if (wall >= 0) { if (SpellResolver.HurtsObjects(s)) S.Field.DamageWall(wall, stone, s.elements); return; }
                if (S.Field.SandstormOnLine(cu.Anchor, t.Anchor)) scale = 500;
            }
            float pierce = SpellCatalog.ArmorPierce(s);
            for (int i = 0; i < S.Count; i++)
            {
                if (s.area > 0 ? !IsSpellTarget(ci, it, i, center) : i != single) continue;
                var t = S.Units[i];
                if (s.effect == SpellEffect.DrainMana)
                {
                    int drained = Mathf.Min(t.Mana, Mathf.Max(0, s.Amount(cu.S.INT)));
                    t.Mana -= drained; cu.GainMana(drained / 2);
                    continue;
                }
                int full = t.Fp * t.Fp;
                int tiles = s.area > 0 ? SimRules.TilesInArea(t.Anchor, t.Fp, center, radius) : full;
                int dodged = 0; long pKeep = 1000;
                if (t.PerfectDodges > 0 && i != ci) { t.PerfectDodges--; dodged = curved ? tiles : SimRules.PerfectDodgeTiles(t.S.AGI, t.S.DEX, tiles); QueueAutoDodge(i, ci); }
                else if (t.DodgeReactTiles > 0 && !curved)
                {
                    // AttackResolver.DodgeTilesFor: 1 tile vira chance (valor esperado); senão fração da AGI, mínimo 1.
                    if (tiles <= 1) pKeep = 1000 - Mathf.RoundToInt(t.S.DodgeFrac * 1000f);
                    else dodged = Mathf.Clamp(Mathf.RoundToInt(tiles * t.S.DodgeFrac), 1, tiles);
                }
                t.DodgeReactTiles = 0;
                int left = tiles - dodged;
                if (left <= 0) continue;
                int def = Mathf.RoundToInt(t.S.MagDef * (1f - pierce));
                int whole = s.area > 0 ? Mathf.Max(1, Mathf.Min(full, (2 * radius + 1) * (2 * radius + 1))) : full;
                int raw = Mathf.RoundToInt(amount * Mathf.Min(left, whole) / (float)whole);
                if (s.range > 0) raw = HighGround.Damage(raw, Sh.Terrain.HighLevels(cu.Anchor, cu.Fp, t.Anchor, t.Fp));   // terreno alto
                int dmg = Mathf.Max(c.MinDamageFloor, raw - def);
                if (t.MagicShieldRounds > 0 && t.MagicBarrier > 0)
                {
                    int used = Mathf.Min(dmg, t.MagicBarrier);
                    t.MagicBarrier -= used; dmg -= used;
                    if (t.ShieldAbsorb && used >= 2) t.Mana = Mathf.Min(t.S.MaxMana, t.Mana + used / 2);
                }
                long exp = (long)dmg * 100 * scale / 1000 * pKeep / 1000;
                TakeDamage(i, exp, 0, ci);
                bool lands = scale * pKeep / 1000 >= 500;
                if (!lands) continue;
                if (s.id == "StoneShard" && s.BoostLevel(SpellBoost.Element) > 0)   // Estilhaços: SpellResolver.ShardNeighbours
                    for (int j = 0; j < S.Count; j++)
                    {
                        var o = S.Units[j]; if (j == i || j == ci || o.IsDead || !Sh.Hostile(j, ci) || SimRules.Gap(t.Anchor, t.Fp, o.Anchor, o.Fp) > 1) continue;
                        int shard = (Mathf.Max(c.MinDamageFloor, raw - def) + 1) / 2; if (o.MagicShieldRounds > 0 && o.MagicBarrier > 0) { int held = Mathf.Min(shard, o.MagicBarrier); o.MagicBarrier -= held; shard -= held; }
                        if (shard > 0) TakeDamage(j, (long)shard * 100 * scale / 1000, 0, ci);
                    }
                if (!t.IsDead && s.appliesStatus == "Burning")
                {
                    int dt = SimRules.DurationTicks(c, s);
                    t.BurnTicks = Mathf.Max(t.BurnTicks, t.Info.FireResist ? Mathf.Max(1, dt / 2) : dt);
                    t.BurnDmg = Mathf.Max(t.BurnDmg, SimRules.TickDamage(c, s));
                }
                if (!t.IsDead && s.appliesStatus == "Soaked")
                {
                    if (!t.Info.Dry) { t.SoakRounds = Mathf.Max(t.SoakRounds, SpellResolver.DurationRounds(s)); t.FreshBuffs |= Unit.RoundBuff.Soaked; }
                    if (t.BurnTicks > 0) t.BurnTicks = 0;
                }
                if (!t.IsDead && s.effect == SpellEffect.CancelMove)
                {
                    t.MoveCancelled = true;
                    if (t.QCount > 0 && t.Q[0].Type == ActionType.Move) t.QRemoveAt(0);
                }
                if (s.effect == SpellEffect.Push) Blow(ci, SimPush.Moves(S, ci, cu.Anchor, s, i));   // mesmo com o alvo morto: o Furacão segue
                else if (!t.IsDead && s.pushTiles > 0)
                {
                    int pushN = SpellResolver.PushTilesFor(s, cu.S.INT);
                    var from = s.area > 0 ? center - new Vector2Int(t.Fp / 2, t.Fp / 2) : cu.Anchor;
                    Push(i, from, pushN);
                }
            }
        }

        /// <summary>SpellResolver.ApplyPrep (SpellResolver.cs:735): números do atributo de quem RECEBE.</summary>
        private void ApplyPrep(SimUnit caster, SimUnit u, SpellDef s)
        {
            int echo = s.BoostLevel(SpellBoost.Echo), elem = s.BoostLevel(SpellBoost.Element);
            switch (s.effect)
            {
                case SpellEffect.PrepFury:
                    u.FuryPotency = Mathf.Min(3, 1 + s.BoostLevel(SpellBoost.Power)); u.FuryCharges = echo; u.FuryBurn = elem > 0; break;
                case SpellEffect.PrepCurve:
                    u.CurveReady = true; u.CurveCharges = echo; u.CurveRicochet = elem > 0; break;
                case SpellEffect.PrepStoneSkin:
                    u.StoneSkinRounds = SpellResolver.PrepRounds(s); u.FreshBuffs |= Unit.RoundBuff.Stone;
                    u.PhysBarrier = Mathf.RoundToInt((u.S.STR + u.S.VIT) * s.multiplier);
                    u.Thorns = elem; break;
                case SpellEffect.PrepMagicShield:
                    u.MagicShieldRounds = SpellResolver.PrepRounds(s); u.FreshBuffs |= Unit.RoundBuff.Magic;
                    u.MagicBarrier = Mathf.RoundToInt((u.S.VIT + u.S.WIS) * s.multiplier);
                    u.ShieldAbsorb = elem > 0; break;
                case SpellEffect.PrepFlow:
                    u.PerfectDodges = 2 + s.BoostLevel(SpellBoost.Power);
                    u.PerfectRounds = SpellResolver.PrepRounds(s); u.FreshBuffs |= Unit.RoundBuff.Dodge;
                    u.FlowDodgeBonus = elem; break;
            }
        }

        /// <summary>
        /// SpellResolver.Resolve, caso Leap = Dash (2026-12-08): anda em linha reta até o alcance, para antes de
        /// obstáculo; se um inimigo bloquear, para antes dele e o empurra 1 célula. Só o Impacto causa dano de chegada.
        /// </summary>
        private void Leap(int ci, in SimQueueItem it)
        {
            var cu = S.Units[ci]; var s = it.Def; var c = C;
            int reach = SimRules.SpellReach(c, cu, S.Field, s);
            var from = cu.Anchor;
            if (it.TargetTile == from) return;
            // A conta é a DashRule (2026-12-20), a mesma do jogo: corpos barram, parede/penhasco/Muralha param o corpo.
            var trace = DashRule.Trace(from, it.TargetTile, cu.Fp, reach, _dash.Set(S, ci, true));
            var end = trace.End; int blocker = trace.Blocker;
            if (end == from && blocker < 0) return;
            cu.Anchor = end;
            if (blocker >= 0 && Sh.Hostile(blocker, ci))
            {
                // Impacto: dano no bloqueador no contato, antes do empurrão (mesma conta do jogo, sem esquiva)
                if (s.BoostLevel(SpellBoost.Impact) > 0)
                {
                    var e = S.Units[blocker];
                    int dmgI = Mathf.Max(1, Mathf.RoundToInt((cu.S.STR + cu.S.AGI) * SpellResolver.DashImpactAgiPerPoint));
                    int tilesI = e.Fp * e.Fp;
                    int takenI = Mathf.Max(c.MinDamageFloor, dmgI - e.S.PhysDef);
                    int heldI = Mathf.Min(e.PhysBarrier, takenI); e.PhysBarrier -= heldI; takenI -= heldI;
                    if (takenI > 0) TakeDamage(blocker, takenI * 100, 0, ci);
                }
                // Como no jogo: empurra na direção do Dash (Push tira a direção de "de onde").
                Push(blocker, S.Units[blocker].Anchor - SpellResolver.DashPushDir(from, it.TargetTile), SpellResolver.DashPushCells);
            }
        }

        private readonly List<int> _swept = new List<int>();   // quem a Onda pega
        /// <summary>SpellResolver.WindLanding: dá para cair aqui? A Muralha erguida neste round só existe nas zonas, então entra por fora (inteiro sobre ela ou inteiro fora).</summary>
        private bool LandFor(int m, Vector2Int a)
        {
            int fp = S.Units[m].Fp, fresh = S.Field.FreshUnder(a, fp);
            return Sh.Terrain.LandFits(a, fp) && (fresh == 0 || fresh == fp * fp) && Vacant(m, a);
        }

        /// <summary>SpellResolver.Blow: todos andam, depois todas as batidas.</summary>
        private void Blow(int ci, List<PushMove> moves)
        {
            foreach (var m in moves) if (m.To != m.From) { S.Units[m.Who].Anchor = m.To; ShiftQueue(m.Who, m.From); }
            foreach (var m in moves)
            {
                bool wall = Sh.Terrain.WallBars(m.From, m.Into, m.Fp) || S.Field.WallBars(m.From, m.Into, m.Fp); int hurt = m.Crash + (wall ? SpikesOn(m.Who) : 0); if (hurt <= 0) continue;
                TakeDamage(m.Who, hurt * 100, 0, ci);
                if (m.Struck >= 0 && Sh.Hostile(m.Struck, ci)) TakeDamage(m.Struck, m.Crash * 100, 0, ci);
            }
        }

        /// <summary>SpellResolver.Push: a direção sai do sinal da diferença.</summary>
        private void Push(int i, Vector2Int from, int tiles)
        {
            var a = S.Units[i].Anchor; PushDir(i, new Vector2Int(System.Math.Sign(a.x - from.x), System.Math.Sign(a.y - from.y)), tiles);
        }

        /// <summary>SpellResolver.Shove + ShiftQueuedMoves.</summary>
        private void PushDir(int i, Vector2Int dir, int tiles)
        {
            if (dir == Vector2Int.zero) return; dir = new Vector2Int(System.Math.Sign(dir.x), System.Math.Sign(dir.y));
            var t = S.Units[i]; var start = t.Anchor; Vector2Int end = start, cur = start; int code = SqueezeRule.FitFull, spikes = 0; bool bumped = false;
            for (int k = 0; k < tiles; k++)
            {
                var next = cur + dir; int fit = S.Field.WallBars(start, next, t.Fp) ? SqueezeRule.FitNo : Sh.Terrain.PushFit(start, cur, code, next, t.Fp);
                bool vacant = Vacant(i, next);
                if (fit == SqueezeRule.FitNo || !vacant)
                {
                    if (Sh.Terrain.WallBars(start, next, t.Fp) || S.Field.WallBars(start, next, t.Fp)) { t.Anchor = end; spikes = SpikesOn(i); }   // os espinhos contam de onde ele parou, como em SpellResolver.Shove
                    bumped = !vacant || SimPush.Step(S, start, cur, next, t.Fp) == PushStep.Hit;   // batida (2026-12-30): parede, Muralha, objeto, borda ou corpo; a beira não
                    break;
                }
                cur = next; code = fit; if (fit == SqueezeRule.FitFull) end = cur;
            }
            t.Anchor = end; int crash = bumped ? Mathf.Max(0, tiles - ReachSearch.Chebyshev(start, end)) * C.PushCrashPerCell : 0;
            if (spikes + crash > 0) _spiked.Add((i, spikes + crash));   // contra a Muralha com espinhos e/ou a batida: dói no contato (SpellResolver.Land). O corpo em que bateu não entra aqui
            ShiftQueue(i, start);
        }

        private readonly List<(int i, int hurt)> _spiked = new List<(int, int)>();
        /// <summary>Os espinhos doem no contato, depois de todos os empurrões da magia ou do golpe (SpellResolver.Land).</summary>
        private void LandSpikes() { foreach (var (i, hurt) in _spiked) if (!S.Units[i].IsDead) TakeDamage(i, hurt * 100, 0, -1); _spiked.Clear(); }

        /// <summary>Unit.SpellMoveDest: esta ação leva o corpo a um ponto fixo?</summary>
        private static bool Leaps(in SimQueueItem it) => it.Type == ActionType.Spell && it.Def != null && (it.Def.effect == SpellEffect.Leap || it.Def.effect == SpellEffect.Teleport);

        /// <summary>SpellResolver.ShiftQueuedMoves: as andadas da fila acompanham quem foi tirado do lugar.</summary>
        private void ShiftQueue(int i, Vector2Int start)
        {
            var t = S.Units[i]; var delta = t.Anchor - start;
            if (delta == Vector2Int.zero || t.PendingLeap) return;
            var prev = t.Anchor;
            if (t.PendingMove && !t.MoveCancelled)
            {
                var pd = t.PendingMoveDest + delta;
                bool pok = Sh.Terrain.Stands(pd, t.Fp) && (pd == prev || Sh.Terrain.Route(prev, pd, t.Fp, 0, S.Field) != null);
                t.PendingMoveDest = pok ? pd : prev;
                prev = t.PendingMoveDest;
            }
            for (int k = 0; k < t.QCount; k++)
            {
                if (Leaps(t.Q[k])) break;   // dali em diante a fila parte de onde o Dash ou o Passo do vento cai
                if (t.Q[k].Type != ActionType.Move) continue;
                var nd = t.Q[k].Dest + delta;
                bool ok = Sh.Terrain.Stands(nd, t.Fp) && (nd == prev || Sh.Terrain.Route(prev, nd, t.Fp, 0, S.Field) != null);
                t.Q[k].Dest = ok ? nd : prev;
                prev = t.Q[k].Dest;
            }
        }

        // ================================================================ efeitos de tick

        /// <summary>SpellResolver.TickEffects (SpellResolver.cs:692): Queimando e lava ignoram a Defesa mágica; a lava não fere quem a fez.</summary>
        private void TickEffects(bool onlyActive, bool zones)
        {
            for (int i = 0; i < S.Count; i++)
            {
                var u = S.Units[i];
                if (u.IsDead || (onlyActive && !Active(u))) continue;
                if (u.BurnTicks > 0) { TakeDamage(i, u.BurnDmg * 100, 0, -1); u.BurnTicks--; }
            }
            if (!zones) return;
            for (int z = S.Field.Count - 1; z >= 0; z--)
            {
                var zz = S.Field.Zones[z];
                if (zz.Kind == SpellEffect.ZoneLava && zz.TickDamage > 0)
                    for (int i = 0; i < S.Count; i++)
                    {
                        var u = S.Units[i];
                        if (u.IsDead || i == zz.CasterIdx || !zz.Touches(u.Anchor, u.Fp)) continue;
                        TakeDamage(i, zz.TickDamage * 100, 0, zz.CasterIdx);
                    }
                S.Field.Zones[z].TicksLeft--;
                if (S.Field.Zones[z].TicksLeft <= 0) S.Field.RemoveAt(z);
            }
        }
    }

    /// <summary>Execução de rounds inteiros com as ordens de iniciativa ponderadas.</summary>
    public static class SimExecutor
    {
        // scratch estático (main thread, sem alocar depois de aquecido)
        private static readonly SimPool _pool = new SimPool();
        private static readonly SimRun _run = new SimRun();
        private static int[][] _orders = new int[3][];
        private static readonly int[] _weights = new int[3];
        private static int[] _mods = new int[0];

        public static SimPool Pool => _pool;

        /// <summary>
        /// Roda um round a partir de <paramref name="s"/> (que NÃO muda) com os planos das feras e as políticas dos
        /// oponentes, em até <paramref name="maxOrders"/> ordens de iniciativa (esperada, feras primeiro, humanos primeiro)
        /// ponderadas pela probabilidade analítica do d20; acumula a média em <paramref name="outcome"/>.
        /// </summary>
        public static void RunRound(SimState s, SimPlan[] beastPlans, OpponentPolicySet opp, SimOutcome outcome, int maxOrders = 3)
        {
            if (s == null || outcome == null) return;
            outcome.Reset(s.Count);
            int n = BuildOrders(s, beastPlans, maxOrders);
            for (int k = 0; k < n; k++)
            {
                if (_weights[k] <= 0) continue;
                var w = s.Clone(_pool);
                _run.Begin(w, beastPlans, opp, _orders[k]);
                _run.RunToEnd();
                outcome.AddWeighted(w, _weights[k]);
                _pool.Return(w);
            }
            outcome.Finish();
        }

        /// <summary>Roda UMA ordem (null = esperada) direto em <paramref name="s"/> (muda o estado). Útil para prefixos.</summary>
        public static SimRun Start(SimState s, SimPlan[] beastPlans, OpponentPolicySet opp, int[] order = null)
        {
            var r = new SimRun();
            r.Begin(s, beastPlans, opp, order);
            return r;
        }

        /// <summary>Modificador de iniciativa com a postura do plano (feras) ou a atual (outros) — RoundManager.RollInitiative:2201.</summary>
        private static int ModOf(SimState s, SimPlan[] plans, int i)
        {
            var u = s.Units[i];
            if (plans != null && u.Info.IsBeast)
                for (int k = 0; k < plans.Length; k++)
                    if (plans[k] != null && plans[k].UnitId == u.Info.Id) return u.Info.P[(int)plans[k].Posture].IniMod;
            return u.S.IniMod;
        }

        /// <summary>
        /// Monta até 3 ordens distintas e seus pesos (‰): esperada 500; feras-primeiro 500·pB; humanos-primeiro 500·(1−pB),
        /// pB = média de P(fera antes do humano) sobre os pares (triangular do d20, SimRules.InitBeforePermille).
        /// Ordens iguais somam o peso. Devolve quantas.
        /// </summary>
        public static int BuildOrders(SimState s, SimPlan[] plans, int maxOrders)
        {
            int n = s.Count;
            _sortState = s;
            for (int k = 0; k < 3; k++) if (_orders[k] == null || _orders[k].Length != n) _orders[k] = new int[n];
            if (_mods.Length < n) _mods = new int[n];
            for (int i = 0; i < n; i++) _mods[i] = ModOf(s, plans, i);
            SortBy(_orders[0], n, -1);
            int beasts = 0, others = 0; long sum = 0; int pairs = 0;
            for (int i = 0; i < n; i++)
            {
                if (s.Units[i].IsDead) continue;
                if (s.Units[i].Info.IsBeast) beasts++; else others++;
            }
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    if (s.Units[i].IsDead || s.Units[j].IsDead || !s.Units[i].Info.IsBeast || s.Units[j].Info.IsBeast) continue;
                    sum += SimRules.InitBeforePermille(_mods[i], _mods[j], i < j); pairs++;
                }
            if (maxOrders <= 1 || beasts == 0 || others == 0) { _weights[0] = 1000; _weights[1] = _weights[2] = 0; return 1; }
            int pB = pairs > 0 ? (int)(sum / pairs) : 500;
            SortBy(_orders[1], n, 1);
            SortBy(_orders[2], n, 0);
            _weights[0] = 500; _weights[1] = 500 * pB / 1000; _weights[2] = 500 - _weights[1];
            int count = Mathf.Min(3, maxOrders);
            if (count == 2) { _weights[0] += _weights[2]; _weights[2] = 0; }
            // ordens iguais: soma o peso na primeira
            for (int a = 1; a < count; a++)
                for (int b = 0; b < a; b++)
                    if (_weights[a] > 0 && _weights[b] > 0 && Same(_orders[a], _orders[b], n)) { _weights[b] += _weights[a]; _weights[a] = 0; }
            return count;
        }

        private static bool Same(int[] a, int[] b, int n) { for (int i = 0; i < n; i++) if (a[i] != b[i]) return false; return true; }

        /// <summary>Ordem por (grupo, mod desc, id). group: −1 = sem grupo; 1 = feras primeiro; 0 = humanos primeiro.</summary>
        private static void SortBy(int[] order, int n, int beastsFirst)
        {
            for (int i = 0; i < n; i++) order[i] = i;
            for (int i = 1; i < n; i++)
            {
                int v = order[i], j = i - 1;
                while (j >= 0 && Less(v, order[j], beastsFirst)) { order[j + 1] = order[j]; j--; }
                order[j + 1] = v;
            }
        }

        private static SimState _sortState;
        private static bool Less(int a, int b, int beastsFirst)
        {
            if (beastsFirst >= 0 && _sortState != null)
            {
                bool ba = _sortState.Units[a].Info.IsBeast, bb = _sortState.Units[b].Info.IsBeast;
                if (ba != bb) return beastsFirst == 1 ? ba : bb;
            }
            return _mods[a] != _mods[b] ? _mods[a] > _mods[b] : a < b;
        }
    }
}
