// AI/Net/DraftStream.cs
// Buffer dos rascunhos/pensamento recebidos (Visão arcana) e envio do rascunho local com limite de frequência
// (2026-12-06). SÓ EXIBIÇÃO: nada daqui é aplicado a uma Unit nem entra na simulação.
// Envio (WP-E): o PlanningController avisa a cada mudança do plano (NotifyLocalPlanChanged); o rascunho só sai se o
// ContentHash mudou, no máximo a cada draftSendIntervalMs, com envio atrasado no Tick (chamado todo quadro pelo
// PlanningController). FlushNow manda o rascunho final, sem limite, antes do SubmitPlanServerRpc.
// Recebimento: rascunhos humanos ganham uma revisão LOCAL de exibição (monotônica), porque o "travado" de um humano
// vem do _submittedOnClient na máquina que recebe (RefreshHumanLocks), não do rascunho.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public static class DraftStream
    {
        private static readonly Dictionary<uint, PlanDraft> _drafts = new Dictionary<uint, PlanDraft>();

        /// <summary>Rascunhos atuais por UnitId (cada um carrega o próprio RoundNum).</summary>
        public static IReadOnlyDictionary<uint, PlanDraft> Drafts => _drafts;

        /// <summary>Um rascunho entrou/mudou no buffer (a HUD repassa para BattleHUD.SetDraftPlan).</summary>
        public static event Action<PlanDraft> Changed;

        /// <summary>Maior round já visto no buffer (Clear nunca apaga rodada mais nova que a pedida).</summary>
        public static int LatestRound { get; private set; }

        // ── Recebimento de rascunhos humanos ──
        /// <summary>Travado (confirmou o plano) do dono desta unidade, na máquina local. Ligado pelo LockstepBattleSync.</summary>
        public static Func<uint, bool> HumanLockedOf;
        private static readonly Dictionary<uint, (int round, int rev)> _humanWireRev = new Dictionary<uint, (int, int)>();
        private static int _displayRev;

        // ── Envio do rascunho local ──
        private sealed class Outgoing
        {
            public Unit U;
            public int Round = int.MinValue;
            public int Rev;
            public int LastHash;
            public bool HasSent;
            public bool Pending;
            public float LastSendAt = -1000f;
        }
        private static readonly Dictionary<uint, Outgoing> _out = new Dictionary<uint, Outgoing>();

        /// <summary>Testes: substitui o envio pela rede (roundNum, rev, gz). Null = LockstepBattleSync.SendDraft.</summary>
        public static Action<int, int, byte[]> SendOverride;
        /// <summary>Testes: relógio (segundos). Null = Time.realtimeSinceStartup.</summary>
        public static Func<float> Clock;
        /// <summary>Testes: round planejado. Null = LockstepBattleSync.CurrentRound + 1.</summary>
        public static Func<int> PlannedRoundOverride;

        private static float Now => Clock != null ? Clock() : Time.realtimeSinceStartup;
        private static float Interval => Mathf.Max(0.05f, Tuning.Get().draftSendIntervalMs / 1000f);

        /// <summary>Round sendo planejado agora (o host incrementa CurrentRound ao fechar a coleta).</summary>
        public static int PlannedRound()
        {
            if (PlannedRoundOverride != null) return PlannedRoundOverride();
            var s = LockstepBattleSync.Instance;
            return s != null ? s.CurrentRound + 1 : 0;
        }

        private static bool CanSend(Unit u)
        {
            if (u == null || u.IsDead || BeastAI.Controls(u)) return false;
            if (SendOverride != null) return true;
            if (!RuntimeMultiplayerSession.IsMultiplayer || RuntimeMultiplayerSession.IsSpectator) return false;
            var s = LockstepBattleSync.Instance;
            if (s == null) return false;
            var nm = Unity.Netcode.NetworkManager.Singleton;
            ulong me = nm != null ? nm.LocalClientId : RuntimeMultiplayerSession.LocalClientId;
            return u.ownerId == me;
        }

        private static Outgoing OutFor(Unit u, int round)
        {
            uint id = UnitRegistry.GetId(u);
            if (id == 0) return null;
            if (!_out.TryGetValue(id, out var o)) { o = new Outgoing(); _out[id] = o; }
            if (o.Round != round) { o.Round = round; o.Rev = 0; o.HasSent = false; o.Pending = false; o.LastHash = 0; o.LastSendAt = -1000f; }
            o.U = u;
            return o;
        }

        /// <summary>
        /// O plano local mudou (PlanningController.RefreshSequenceVisuals / troca de postura). Envia
        /// PlanDraft.FromUnit se o ContentHash mudou e passou draftSendIntervalMs; senão agenda envio no Tick.
        /// </summary>
        public static void NotifyLocalPlanChanged(Unit u)
        {
            if (!CanSend(u)) return;
            var o = OutFor(u, PlannedRound());
            if (o == null) return;
            int hash;
            try { hash = PlanDraft.FromUnit(u).ContentHash(); }
            catch (Exception e) { Debug.LogWarning($"[Rascunho] falha ao montar o rascunho de {u.unitName}: {e.Message}"); return; }
            if (o.HasSent && hash == o.LastHash) { o.Pending = false; return; }
            o.Pending = true;
            if (Now - o.LastSendAt >= Interval) Send(o);
        }

        /// <summary>Envia AGORA o rascunho atual da unidade (sem limite). Chamar antes do SubmitPlanServerRpc.</summary>
        public static void FlushNow(Unit u)
        {
            if (!CanSend(u)) return;
            var o = OutFor(u, PlannedRound());
            if (o != null) Send(o);
        }

        /// <summary>Envio atrasado pendente (chamar todo quadro, ex.: PlanningController.Update).</summary>
        public static void Tick()
        {
            if (_out.Count == 0) return;
            float now = Now, iv = Interval;
            foreach (var o in _out.Values)
            {
                if (!o.Pending || now - o.LastSendAt < iv) continue;
                if (o.U == null || !CanSend(o.U) || o.Round != PlannedRound()) { o.Pending = false; continue; }
                Send(o);
            }
        }

        private static void Send(Outgoing o)
        {
            o.Pending = false;
            PlanDraft d;
            try { d = PlanDraft.FromUnit(o.U); }
            catch (Exception e) { Debug.LogWarning($"[Rascunho] falha ao montar o rascunho: {e.Message}"); return; }
            d.RoundNum = o.Round;
            d.Rev = ++o.Rev;
            d.AssignIds();
            o.LastHash = d.ContentHash();
            o.HasSent = true;
            o.LastSendAt = Now;
            var gz = DraftEnvelopeWire.ToGz(DraftEnvelopeWire.FromDrafts(o.Round, d.Rev, new[] { d }));
            if (SendOverride != null) { SendOverride(o.Round, d.Rev, gz); return; }
            LockstepBattleSync.Instance?.SendDraft(o.Round, d.Rev, gz);
        }

        /// <summary>
        /// Envelope recebido (pensamento da IA ou rascunho humano). Descarta round velho, Rev ≤ atual, e não-travado
        /// depois de travado no mesmo round. Dispara Changed para cada rascunho aceito.
        /// Humano: confere a rev do fio por unidade/rodada, depois troca por uma rev local de exibição e deriva
        /// Locked de HumanLockedOf (quem já confirmou o plano nesta máquina).
        /// </summary>
        public static void OnRemoteDrafts(DraftEnvelopeWire env)
        {
            if (env == null || env.drafts == null) return;
            if (env.roundNum < LatestRound) return;
            if (env.roundNum > LatestRound) LatestRound = env.roundNum;
            foreach (var d in env.ToDrafts())
            {
                if (d.Source == DraftSource.AiThinking) { Accept(d); continue; }
                if (_humanWireRev.TryGetValue(d.UnitId, out var last) && last.round == d.RoundNum && d.Rev <= last.rev) continue;
                if (_humanWireRev.TryGetValue(d.UnitId, out last) && last.round > d.RoundNum) continue;
                _humanWireRev[d.UnitId] = (d.RoundNum, d.Rev);
                bool locked = HumanLockedOf != null ? HumanLockedOf(d.UnitId) : d.Locked;
                d.Locked = locked;
                d.Source = locked ? DraftSource.HumanConfirmed : DraftSource.HumanDraft;
                d.Rev = ++_displayRev;
                Accept(d);
            }
        }

        /// <summary>Entrada direta (host alimentando a própria HUD). Mesmas regras de OnRemoteDrafts.</summary>
        public static bool Accept(PlanDraft d)
        {
            if (d == null) return false;
            if (d.RoundNum < LatestRound) return false;
            if (d.RoundNum > LatestRound) LatestRound = d.RoundNum;
            if (_drafts.TryGetValue(d.UnitId, out var cur) && cur.RoundNum == d.RoundNum)
            {
                if (d.Rev <= cur.Rev) return false;
                if (cur.Locked && !d.Locked && d.Source == DraftSource.AiThinking) return false;
            }
            _drafts[d.UnitId] = d;
            Changed?.Invoke(d);
            return true;
        }

        /// <summary>
        /// Alguém confirmou/desfez o plano (SubmittedStatusClientRpc): reemite os rascunhos humanos cujo "travado"
        /// mudou, com nova rev local (a HUD ignora rev ≤ atual).
        /// </summary>
        public static void RefreshHumanLocks()
        {
            if (HumanLockedOf == null || _drafts.Count == 0) return;
            List<PlanDraft> changed = null;
            foreach (var d in _drafts.Values)
            {
                if (d.Source == DraftSource.AiThinking) continue;
                bool l = HumanLockedOf(d.UnitId);
                if (l == d.Locked) continue;
                var c = d.Clone();
                c.Locked = l;
                c.Source = l ? DraftSource.HumanConfirmed : DraftSource.HumanDraft;
                c.Rev = ++_displayRev;
                (changed ??= new List<PlanDraft>()).Add(c);
            }
            if (changed == null) return;
            foreach (var c in changed) { _drafts[c.UnitId] = c; Changed?.Invoke(c); }
        }

        /// <summary>Apaga rascunhos de rounds ANTERIORES a <paramref name="roundNum"/> (nunca os mais novos).</summary>
        public static void Clear(int roundNum)
        {
            if (_drafts.Count == 0) return;
            List<uint> dead = null;
            foreach (var kv in _drafts)
                if (kv.Value.RoundNum < roundNum) (dead ??= new List<uint>()).Add(kv.Key);
            if (dead != null) foreach (var id in dead) _drafts.Remove(id);
        }

        /// <summary>Zera tudo (fim de batalha / troca de cena).</summary>
        public static void Reset()
        {
            _drafts.Clear();
            _humanWireRev.Clear();
            _out.Clear();
            LatestRound = 0;
        }
    }
}
