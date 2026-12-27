// Net/LockstepBattleSync.Ai.cs
// IA nova das feras no lockstep + Visão arcana ao vivo (2026-12-06, WP-E).
//
// Ciclo (só no HOST):
//   BeginCollection → StartAiSearch: cancela a busca anterior, captura o estado JUSTO (SimState.Capture) e roda o
//     AiDirector em corrotina com a fatia CHEIA durante todo o planejamento.
//   BroadcastRound → fecha a coleta → AiStatusClientRpc (todos escondem o Desfazer; "Inimigos pensando…" se a busca
//     não acabou) → WaitAi (até Done, ou até max(início+mínimo, fechamento+folga), com teto DURO de 4 s depois do
//     fechamento) → ForceFinish (emite a foto TRAVADA, montada dos wires, ANTES do envelope) → AppendBeastPlans
//     (ordenado por id, só BeastAI.IsSmartPlanned, fera sem resultado fica de fora = legado em toda máquina).
//   Fim de batalha / troca de camada / despawn / nova coleta → CancelAi.
//
// Rascunhos (Visão arcana):
//   • Um só caminho por destino: os ClientRpc vão para VisionRecipients SEM o id do host; o host se alimenta
//     localmente (IngestDrafts) quando ele mesmo tem visão. Nunca os dois.
//   • SubmitDraftServerRpc valida remetente (dono de todas as unidades, não espectador), round (= o planejado; aceito
//     antes de a coleta abrir), rev monotônica por unidade e limite de frequência (balde de fichas por remetente).
//   • Feras com visão recebem os rascunhos (AiDirector.FeedDraft) — inclusive os que chegaram antes da busca começar.
//   • "Travado" de humano não viaja: cada máquina deriva de _submittedOnClient (DraftStream.HumanLockedOf).

using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace PangeaSkirmish
{
    public partial class LockstepBattleSync
    {
        // ---- Busca da IA (host) ----
        private AiDirector _ai;
        private Coroutine _aiCo;
        /// <summary>Semente da batalha para os erros propositais da IA (só host; o resultado vai no envelope).</summary>
        private int _aiBattleSeed;
        private bool _aiSeeded;

        /// <summary>Diretor atual (testes/depuração). Null fora do planejamento ou sem feras espertas.</summary>
        public AiDirector Director => _ai;

        /// <summary>Testes: força o diretor (ex.: para checar o envelope em pedaços). Não inicia corrotina.</summary>
        public void SetDirectorForTests(AiDirector d) { CancelAi(); _ai = d; }

        // ---- Rascunhos (host) ----
        private readonly Dictionary<uint, PlanDraft> _hostDrafts = new Dictionary<uint, PlanDraft>();   // último por unidade
        private readonly Dictionary<uint, (int round, int rev)> _hostDraftRev = new Dictionary<uint, (int, int)>();
        private readonly Dictionary<ulong, (float tokens, float at)> _draftBucket = new Dictionary<ulong, (float, float)>();
        private const float DraftBurst = 4f;

        // =========================================================================
        // Ciclo da busca
        // =========================================================================

        /// <summary>Host: começa a busca do round que vai ser planejado (chamado de BeginCollection).</summary>
        private void StartAiSearch()
        {
            CancelAi();
            if (!IsServer || !EnsureWired() || _round == null || _round.Grid == null) return;
            int tier = 0;
            foreach (var u in _units) if (BeastAI.IsSmartPlanned(u)) tier = Mathf.Max(tier, u.aiTier);
            if (tier <= 0) return;   // sem fera esperta: tudo no legado (BeastAI.Plan em toda máquina)
            if (!_aiSeeded) { _aiBattleSeed = Environment.TickCount; _aiSeeded = true; }
            int roundNum = _currentRound + 1;
            try
            {
                var state = SimState.Capture(_units, _round.Grid, roundNum, _aiBattleSeed);
                _ai = new AiDirector(state, AiConfig.ForTier(tier));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[IA] não deu para iniciar a busca do round {roundNum}: {e.Message} — feras no legado.");
                _ai = null;
                return;
            }
            var director = _ai;
            director.Snapshot += (drafts, locked) => OnAiSnapshot(director, drafts, locked);
            // Rascunhos que chegaram antes da coleta abrir (cliente mais rápido que o host).
            if (AnyBeastWithVision())
                foreach (var d in _hostDrafts.Values)
                    if (d.RoundNum == roundNum) director.FeedDraft(d.UnitId, d);
            _aiCo = StartCoroutine(director.Run());
            Debug.Log($"[IA] busca do round {roundNum} iniciada (tier {tier}).");
        }

        /// <summary>Para a busca sem resultado (fim de batalha, troca de camada, despawn, nova coleta). Idempotente.</summary>
        public void CancelAi()
        {
            if (_aiCo != null) { StopCoroutine(_aiCo); _aiCo = null; }
            if (_ai != null) { _ai.Cancel(); _ai = null; }
        }

        /// <summary>Fim de batalha / troca de camada: para a busca e zera os rascunhos guardados no host.</summary>
        public void OnBattleFlowReset()
        {
            CancelAi();
            _hostDrafts.Clear();
            _hostDraftRev.Clear();
            AnswerWaiting();   // a luta acabou no anfitrião: quem esperava o próximo planejamento recebe o fim dela
        }

        /// <summary>Host: esquece a última rev de rascunho da unidade (dono reconectou com contador novo). 2026-12-06</summary>
        public void ForgetDraftRev(uint unitId)
        {
            _hostDraftRev.Remove(unitId);
            _hostDrafts.Remove(unitId);
        }

        /// <summary>Host: espera a busca depois do fechamento da coleta (teto duro de 4 s).</summary>
        private IEnumerator WaitAi(float closeTime)
        {
            var ai = _ai;
            if (ai == null || ai.Cancelled) yield break;
            ai.CloseDrafts();   // 2026-12-06: para de esperar rascunhos e acelera a fatia enquanto o host só espera
            var cfg = AiConfig.ForTier(1);
            float minThink = Mathf.Max(0f, cfg.MinThinkSeconds), grace = Mathf.Max(0f, cfg.GraceAfterCloseSeconds);
            float hardCap = Mathf.Clamp(cfg.MaxExtraSeconds, 0f, 4f);
            float hard = closeTime + hardCap;
            float until = Mathf.Min(hard, Mathf.Max(ai.StartTime + minThink, closeTime + grace));
            while (ai == _ai && !ai.Done && !ai.Cancelled && Time.realtimeSinceStartup < until) yield return null;
            if (ai != _ai || ai.Cancelled) yield break;
            bool lockedNow = !ai.Done;
            SafeForceFinishAi();   // idempotente; emite a foto travada (antes do envelope) se ainda não emitiu
            if (ai != _ai || ai.Cancelled) yield break;
            // Quem tem Visão arcana vê o "decidido" por um instante antes de o round começar (sem passar do teto).
            if (lockedNow && (VisionRecipients(ulong.MaxValue).Length > 0 || LocalHasVision(ulong.MaxValue, allies: false)))
            {
                float dwellUntil = Mathf.Min(hard, Time.realtimeSinceStartup + LockDwellSeconds);
                while (Time.realtimeSinceStartup < dwellUntil) yield return null;
            }
        }

        /// <summary>Tempo mínimo do "decidido" na barra de quem tem visão quando o prazo trava a busca.</summary>
        private const float LockDwellSeconds = 0.5f;

        /// <summary>
        /// Host: planos das feras espertas no envelope (ordenado por id; só BeastAI.IsSmartPlanned). Fera sem plano
        /// no resultado (falha da busca) fica FORA: toda máquina roda o legado BeastAI.Plan no ActionRoutine.
        /// </summary>
        private void AppendBeastPlans(RoundPlansWire envelope)
        {
            var ai = _ai;
            if (ai == null || ai.Cancelled || !ai.Done || !EnsureWired()) return;
            var res = ai.Result;
            if (res == null || res.Count == 0) { Debug.Log("[IA] busca sem resultado — feras no legado neste round."); return; }
            var list = new List<Unit>(_units);
            list.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            int added = 0, omitted = 0;
            foreach (var u in list)
            {
                if (!BeastAI.IsSmartPlanned(u)) continue;
                uint id = UnitRegistry.GetId(u);
                SimPlan plan = null;
                for (int i = 0; i < res.Count; i++) if (res[i] != null && res[i].UnitId == id) { plan = res[i]; break; }
                if (plan == null) { omitted++; continue; }
                try
                {
                    var w = PlanMaterializer.ToWire(plan, u);
                    w.unitId = id;
                    w.aiPlanned = true;
                    w.hostAi = true;
                    envelope.plans.Add(w);
                    added++;
                }
                catch (Exception e)
                {
                    omitted++;
                    Debug.LogWarning($"[IA] falha ao materializar o plano de {u.unitName}: {e.Message} — fica no legado.");
                }
            }
            Debug.Log($"[IA] round {envelope.roundNum}: {added} plano(s) de fera no envelope, {omitted} no legado{(ai.CutByDeadline ? " (busca cortada pelo prazo)" : "")}.");
        }

        private bool AnyBeastWithVision()
        {
            if (_units == null) return false;
            foreach (var u in _units) if (BeastAI.IsSmartPlanned(u) && u.HasPlanningVision) return true;
            return false;
        }

        // =========================================================================
        // Aviso "Inimigos pensando…" (todos)
        // =========================================================================

        /// <summary>A coleta fechou: esconde o Desfazer (o plano enviado é o que vale) e, se a IA ainda pensa, avisa.</summary>
        [ClientRpc]
        private void AiStatusClientRpc(bool thinking)
        {
            EnsureWired();
            _round?.OnCollectionClosed(thinking);
        }

        // =========================================================================
        // Fotos do pensamento (Visão arcana)
        // =========================================================================

        private void OnAiSnapshot(AiDirector src, List<PlanDraft> drafts, bool locked)
        {
            // 2026-12-06: só exibição — nunca deixa exceção (wire, RPC, HUD) subir para a busca/broadcast.
            try { OnAiSnapshotCore(src, drafts, locked); }
            catch (Exception e) { Debug.LogWarning($"[IA] falha ao repassar o pensamento das feras: {e}"); }
        }

        private void OnAiSnapshotCore(AiDirector src, List<PlanDraft> drafts, bool locked)
        {
            if (src != _ai || src.Cancelled || drafts == null || drafts.Count == 0) return;
            int round = src.RoundNum;
            for (int i = drafts.Count - 1; i >= 0; i--) if (drafts[i] == null || drafts[i].RoundNum != round) drafts.RemoveAt(i);
            if (drafts.Count == 0) return;
            int rev = 0;
            foreach (var d in drafts) rev = Mathf.Max(rev, d.Rev);
            var env = DraftEnvelopeWire.FromDrafts(round, rev, drafts);
            var targets = VisionRecipients(ulong.MaxValue, allies: false);
            if (targets.Length > 0)
                AiThinkingClientRpc(DraftEnvelopeWire.ToGz(env), new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = targets } });
            if (LocalHasVision(ulong.MaxValue, allies: false)) IngestDrafts(env);
        }

        [ClientRpc]
        private void AiThinkingClientRpc(byte[] gz, ClientRpcParams p = default)
        {
            if (IsServer) return;   // host se alimenta localmente (nunca recebe pelos dois caminhos)
            IngestDrafts(DraftEnvelopeWire.FromGz(gz));
        }

        /// <summary>Entrada única dos rascunhos nesta máquina (RPC ou alimentação local do host).</summary>
        private void IngestDrafts(DraftEnvelopeWire env)
        {
            if (env == null) return;
            DraftStream.HumanLockedOf = IsUnitOwnerSubmitted;
            DraftStream.OnRemoteDrafts(env);
        }

        /// <summary>O dono desta unidade já confirmou o plano (visto desta máquina)?</summary>
        public bool IsUnitOwnerSubmitted(uint unitId)
        {
            var u = UnitRegistry.Get(unitId);
            return u != null && _submittedOnClient.Contains(u.ownerId);
        }

        // =========================================================================
        // Rascunhos humanos
        // =========================================================================

        /// <summary>Cliente: envia o rascunho do plano local (DraftStream decide quando).</summary>
        public void SendDraft(int roundNum, int rev, byte[] gz)
        {
            if (!RuntimeMultiplayerSession.IsMultiplayer || gz == null || gz.Length == 0) return;
            if (!IsSpawned) return;
            SubmitDraftServerRpc(roundNum, rev, gz);
        }

        [ServerRpc(RequireOwnership = false)]
        private void SubmitDraftServerRpc(int roundNum, int rev, byte[] gz, ServerRpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (!AcceptDraftFrom(sender, roundNum, gz, out var env)) return;
            HostRelayDraft(sender, env);
        }

        /// <summary>Host: validações do rascunho recebido (sem efeito colateral além do limite de frequência).</summary>
        private bool AcceptDraftFrom(ulong sender, int roundNum, byte[] gz, out DraftEnvelopeWire env)
        {
            env = null;
            if (!IsServer || gz == null || gz.Length == 0 || gz.Length > 16 * 1024) return false;
            if (RoomManager.Instance != null && RoomManager.Instance.IsSpectator(sender)) return false;
            // Só o round sendo planejado; aceito mesmo antes de a coleta abrir (cliente mais rápido que o host).
            // Depois do fechamento, _currentRound já subiu e o rascunho velho cai aqui.
            // 2026-12-06: coleta fechada (inclusive durante a espera da IA): rascunho nenhum entra nem é repassado.
            if (_broadcasting || roundNum != _currentRound + 1) return false;
            if (!TakeDraftToken(sender)) return false;
            env = DraftEnvelopeWire.FromGz(gz);
            if (env == null || env.drafts == null || env.drafts.Count == 0 || env.roundNum != roundNum) return false;
            foreach (var w in env.drafts)
            {
                if (w == null) return false;
                var u = UnitRegistry.Get(w.unitId);
                if (u == null || u.ownerId != sender || BeastAI.Controls(u)) return false;   // dono de todas as unidades
                if (_hostDraftRev.TryGetValue(w.unitId, out var last) && last.round == roundNum && w.rev <= last.rev) return false;
                w.source = (byte)DraftSource.HumanDraft;   // nunca "IA" vindo de um cliente
                w.locked = false;                          // travado é derivado de _submittedOnClient em cada máquina
            }
            foreach (var w in env.drafts) _hostDraftRev[w.unitId] = (roundNum, w.rev);
            return true;
        }

        /// <summary>Balde de fichas por remetente: rajada de 4, recarga de 1 a cada draftSendIntervalMs/2.</summary>
        private bool TakeDraftToken(ulong sender)
        {
            float now = Time.realtimeSinceStartup;
            float refill = Mathf.Max(0.02f, Tuning.Get().draftSendIntervalMs / 2000f);
            if (!_draftBucket.TryGetValue(sender, out var b)) b = (DraftBurst, now);
            float tokens = Mathf.Min(DraftBurst, b.tokens + (now - b.at) / refill);
            if (tokens < 1f) { _draftBucket[sender] = (tokens, now); return false; }
            _draftBucket[sender] = (tokens - 1f, now);
            return true;
        }

        private void HostRelayDraft(ulong sender, DraftEnvelopeWire env)
        {
            var drafts = env.ToDrafts();
            foreach (var d in drafts) _hostDrafts[d.UnitId] = d;
            // Fera com Visão arcana lê o rascunho (só muda o modelo do oponente dela; aplicado em limite de passada).
            if (_ai != null && !_ai.Cancelled && !_ai.Done && AnyBeastWithVision())
                foreach (var d in drafts) _ai.FeedDraft(d.UnitId, d);
            var targets = VisionRecipients(sender, allies: true, allySender: sender);
            if (targets.Length > 0)
                DraftClientRpc(DraftEnvelopeWire.ToGz(env), new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = targets } });
            if (LocalHasVision(sender, allies: true, allySender: sender)) IngestDrafts(env);
        }

        [ClientRpc]
        private void DraftClientRpc(byte[] gz, ClientRpcParams p = default)
        {
            if (IsServer) return;   // host se alimenta localmente
            IngestDrafts(DraftEnvelopeWire.FromGz(gz));
        }

        // =========================================================================
        // Quem recebe
        // =========================================================================

        /// <summary>
        /// Ids (sem o do host, que se alimenta localmente) que podem ver rascunhos: donos de uma unidade viva com
        /// Visão arcana no planejamento (HasPlanningVision). Com <paramref name="allies"/> e visionDraftsToAllies,
        /// também os aliados de <paramref name="allySender"/>. Nunca espectadores; nunca <paramref name="exceptOwner"/>.
        /// </summary>
        public ulong[] VisionRecipients(ulong exceptOwner, bool allies = false, ulong allySender = ulong.MaxValue)
        {
            var set = new SortedSet<ulong>();
            if (!EnsureWired()) return new ulong[0];
            foreach (var id in ViewerIds(allies, allySender)) set.Add(id);
            set.Remove(exceptOwner);
            set.Remove(NetworkManager.ServerClientId);
            var res = new ulong[set.Count];
            set.CopyTo(res);
            return res;
        }

        /// <summary>O host (máquina local) pode ver estes rascunhos? (mesma regra de VisionRecipients)</summary>
        private bool LocalHasVision(ulong exceptOwner, bool allies, ulong allySender = ulong.MaxValue)
        {
            ulong me = LocalId;
            if (me == exceptOwner || RuntimeMultiplayerSession.IsSpectator) return false;
            foreach (var id in ViewerIds(allies, allySender)) if (id == me) return true;
            return false;
        }

        /// <summary>Host: o dono está conectado e não foi substituído pela IA?</summary>
        private bool IsOwnerReachable(ulong ownerId)
        {
            if (_aiOwners.Contains(ownerId)) return false;
            var nm = NetworkManager;
            if (nm == null || !nm.IsServer) return true;
            return nm.ConnectedClients.ContainsKey(ownerId);
        }

        private HashSet<ulong> ViewerIds(bool allies, ulong allySender)
        {
            var ids = new HashSet<ulong>();
            if (_units == null) return ids;
            bool toAllies = allies && Tuning.Get().visionDraftsToAllies && allySender != ulong.MaxValue;
            var senderTeams = new HashSet<int>();
            if (toAllies) foreach (var u in _units) if (u != null && u.ownerId == allySender) senderTeams.Add(u.teamId);
            foreach (var u in _units)
            {
                if (u == null || u.IsDead || BeastAI.Controls(u)) continue;
                if (RoomManager.Instance != null && RoomManager.Instance.IsSpectator(u.ownerId)) continue;
                // 2026-12-06: dono que caiu (voto pendente) ou foi trocado pela IA não recebe RPC (NGO reclamaria
                // "non-observer" a cada foto/rascunho).
                if (!IsOwnerReachable(u.ownerId)) continue;
                if (u.HasPlanningVision || (toAllies && senderTeams.Contains(u.teamId))) ids.Add(u.ownerId);
            }
            return ids;
        }

        // =========================================================================
        // Envelope do round em pedaços (recebido em TODA máquina, inclusive o host)
        // =========================================================================

        /// <summary>Testes: limite de bytes acima do qual o envelope vai em pedaços (0 = ChunkSize).</summary>
        public static int RoundChunkThresholdOverride;
        /// <summary>Limite atual (o mesmo ChunkSize do snapshot: margem abaixo do MTU do Relay).</summary>
        public static int RoundChunkThreshold => RoundChunkThresholdOverride > 0 ? RoundChunkThresholdOverride : ChunkSize;

        private readonly RoundChunkAssembler _roundChunks = new RoundChunkAssembler();
        /// <summary>Último round executado a partir de pedaços nesta máquina (testes).</summary>
        public int LastChunkedRound { get; private set; }

        /// <summary>Host: manda o envelope (gz) do round, em pedaços se passar do limite.</summary>
        private void SendRoundEnvelope(int roundNum, byte[] gz)
        {
            int threshold = RoundChunkThreshold;
            if (gz.Length <= threshold) { ExecuteRoundClientRpc(gz); return; }
            var chunks = RoundChunkAssembler.Split(gz, Mathf.Clamp(threshold, 16, ChunkSize));
            Debug.Log($"[Lockstep] envelope do round {roundNum} em pedaços: {gz.Length} bytes, {chunks.Count} pedaço(s)");
            for (int i = 0; i < chunks.Count; i++)
                RoundChunkClientRpc(roundNum, i, gz.Length, i == chunks.Count - 1, chunks[i]);
        }

        [ClientRpc]
        private void RoundChunkClientRpc(int roundNum, int seq, int totalBytes, bool last, byte[] chunk)
        {
            // SEM "if (IsServer) return": o host também precisa do envelope para rodar o round.
            if (!_roundChunks.Add(roundNum, seq, totalBytes, last, chunk, out var gz)) return;
            LastChunkedRound = roundNum;
            ExecuteRoundFromGz(gz);
        }
    }

    /// <summary>
    /// Remonta o envelope do round mandado em pedaços (2026-12-06). Buffer por round; um seq 0 de round novo (ou
    /// repetido) descarta os parciais antigos; pedaço fora de ordem/tamanho descarta o round. Sem rede (testável).
    /// </summary>
    public sealed class RoundChunkAssembler
    {
        private sealed class Buf { public byte[] Data; public int Filled; public int Next; }
        private readonly Dictionary<int, Buf> _bufs = new Dictionary<int, Buf>();

        /// <summary>Rounds com envelope parcial guardado.</summary>
        public int Pending => _bufs.Count;

        /// <summary>Corta <paramref name="gz"/> em pedaços de até <paramref name="size"/> bytes (≥ 1 pedaço).</summary>
        public static List<byte[]> Split(byte[] gz, int size)
        {
            size = Mathf.Max(1, size);
            var l = new List<byte[]>();
            for (int off = 0; off < gz.Length; off += size)
            {
                int len = Mathf.Min(size, gz.Length - off);
                var c = new byte[len];
                Array.Copy(gz, off, c, 0, len);
                l.Add(c);
            }
            if (l.Count == 0) l.Add(new byte[0]);
            return l;
        }

        /// <summary>Junta um pedaço; true (com o envelope inteiro) quando o último completa o round.</summary>
        public bool Add(int roundNum, int seq, int totalBytes, bool last, byte[] chunk, out byte[] complete)
        {
            complete = null;
            if (chunk == null || totalBytes <= 0) return false;
            if (seq == 0)
            {
                List<int> old = null;
                foreach (var k in _bufs.Keys) if (k <= roundNum) (old ??= new List<int>()).Add(k);
                if (old != null) foreach (var k in old) _bufs.Remove(k);
                _bufs[roundNum] = new Buf { Data = new byte[totalBytes] };
            }
            if (!_bufs.TryGetValue(roundNum, out var b)) return false;
            if (seq != b.Next || b.Data.Length != totalBytes || b.Filled + chunk.Length > totalBytes)
            {
                Debug.LogError($"[Lockstep] pedaço fora de ordem/tamanho no round {roundNum} (seq {seq}, esperado {b.Next}) — descartado");
                _bufs.Remove(roundNum);
                return false;
            }
            Array.Copy(chunk, 0, b.Data, b.Filled, chunk.Length);
            b.Filled += chunk.Length;
            b.Next++;
            if (!last) return false;
            _bufs.Remove(roundNum);
            if (b.Filled != totalBytes) { Debug.LogError($"[Lockstep] envelope do round {roundNum} incompleto ({b.Filled}/{totalBytes})"); return false; }
            complete = b.Data;
            return true;
        }
    }
}
