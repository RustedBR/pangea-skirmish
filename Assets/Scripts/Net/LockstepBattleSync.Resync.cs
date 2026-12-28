// Net/LockstepBattleSync.Resync.cs
// O estado do anfitrião indo para quem precisa: o hash do round divergiu, alguém reconectou, ou o jogador apertou
// "Ressincronizar" no menu do Esc (2026-12-27, pedido do Marcus).
//
//   • O que vai: BattleSnapshot. O que cada lado decide: ResyncRules, ResyncDesk (anfitrião) e ResyncAsk (quem pediu).
//   • O estado do anfitrião só sai com ele PLANEJANDO ou com o round resolvido (ResyncRules.Ready). Pedido no meio de um round
//     espera o próximo planejamento, ou o fim da luta (AnswerWaiting), e quem espera não segura o round: o hash dele não conta (TrySettle).
//   • Todos os pedaços saem no mesmo quadro. Os RPCs chegam na ordem em que saem, então nenhum envelope de round nem outro
//     estado entra no meio, e quem recebe nunca aplica um planejamento que já acabou.

using System;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using UnityEngine;

namespace PangeaSkirmish
{
    public partial class LockstepBattleSync
    {
        private readonly ResyncDesk _desk = new ResyncDesk();   // só no anfitrião
        private readonly ResyncAsk _ask = new ResyncAsk();      // esta máquina
        private readonly HashSet<ulong> _left = new HashSet<ulong>();   // ids que caíram (o NGO nunca reaproveita um id)
        private float _collectionStart;
        private readonly RoundChunkAssembler _stateChunks = new RoundChunkAssembler();

        /// <summary>Testes: quem recebe o estado, em vez da rede.</summary>
        public static Action<ulong[], StateSnapshot> StateSink;
        /// <summary>Testes: quem está conectado, em vez do NetworkManager.</summary>
        public static Func<ulong, bool> ReachableOverride;

        private static float Clock => Time.realtimeSinceStartup;

        internal bool IsReachable(ulong id)
        {
            if (ReachableOverride != null) return ReachableOverride(id);
            return !_left.Contains(id) && NetworkManager != null && NetworkManager.ConnectedClients.ContainsKey(id);
        }

        private void Notice(string text) { if (!string.IsNullOrEmpty(text) && EnsureWired()) _round.ShowNotice(text); }

        private void Update() => Notice(_ask.Tick(Clock));

        // =========================================================================
        // O botão
        // =========================================================================

        /// <summary>Botão do menu do Esc: o cliente pede o estado do anfitrião; o anfitrião manda o dele para todos.</summary>
        public void RequestResync()
        {
            if (!RuntimeMultiplayerSession.IsMultiplayer || !EnsureWired()) return;
            if (IsServer) { HostResyncAll(); return; }
            bool go = _ask.TryAsk(Clock, out string note);
            Notice(note);
            if (go) RequestResyncServerRpc();
        }

        [ServerRpc(RequireOwnership = false)]
        private void RequestResyncServerRpc(ServerRpcParams rpc = default) => HostAsked(rpc.Receive.SenderClientId, SyncReason.Asked);

        private void HostResyncAll()
        {
            var ids = new List<ulong>();
            foreach (var id in NetworkManager.ConnectedClientsIds) if (id != NetworkManager.ServerClientId) ids.Add(id);
            if (ids.Count == 0) { Notice("Não há outro jogador para ressincronizar"); return; }
            int sent = 0, later = 0;
            foreach (var id in ids)
                switch (HostAsked(id, SyncReason.HostAll))
                {
                    case ResyncDesk.Answer.Now: sent++; break;
                    case ResyncDesk.Answer.Later: later++; break;
                }
            Notice(sent > 0 ? $"Seu estado foi enviado a {sent} jogador{(sent == 1 ? "" : "es")}"
                 : later > 0 ? "Ressincronizando todos: assim que este round acabar" : $"Espere {Mathf.CeilToInt(ResyncDesk.Gap)} s para ressincronizar de novo");
        }

        // =========================================================================
        // Anfitrião
        // =========================================================================

        /// <summary>Alguém precisa do estado: vai agora, ou espera o próximo planejamento.</summary>
        public ResyncDesk.Answer HostAsked(ulong client, SyncReason reason)
        {
            if (!IsServer || !EnsureWired()) return ResyncDesk.Answer.Ignore;
            var stage = _round.Stage;
            var answer = _desk.Ask(client, reason, stage, Clock);
            MpDiag.Log("Resync", $"pedido de {client} ({reason}), anfitrião em {stage}: {answer}");
            if (answer == ResyncDesk.Answer.Now)
            {
                if (stage == HostStage.BetweenLayers && _round.ExploreResolving) StartCoroutine(SendSettled(client, reason));
                else { Serve(client, stage); SendState(new[] { client }, reason); }
            }
            else if (answer == ResyncDesk.Answer.Later && StateSink == null && IsReachable(client))
                ResyncLaterClientRpc(new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { client } } });
            // Quem espera o estado não segura mais o round: se só faltava o hash dele, fecha já.
            if (answer == ResyncDesk.Answer.Later) TrySettle(_currentRound);
            return answer;
        }

        /// <summary>Pedidos de estado esperando uma magia ou um golpe da exploração fazer efeito.</summary>
        private readonly List<(ulong client, SyncReason reason)> _settling = new List<(ulong, SyncReason)>();

        /// <summary>Na exploração, uma magia ou um golpe que começou e ainda não fez efeito se perderia no corte: o estado sai logo depois.</summary>
        private System.Collections.IEnumerator SendSettled(ulong client, SyncReason reason)
        {
            var ask = (client, reason); _settling.Add(ask);
            for (float t = 3f; t > 0f && _round != null && _round.ExploreResolving; t -= Time.unscaledDeltaTime) yield return null;
            if (_settling.Remove(ask)) SendOwed(client, reason);
        }

        /// <summary>Host: o grupo vai descer. Quem ainda espera o estado recebe agora, antes da camada nova; a descida corta o que estava pendente.</summary>
        public void HostFlushSettling()
        {
            if (!IsServer) return;
            foreach (var (client, reason) in _settling) SendOwed(client, reason);
            _settling.Clear();
        }

        private void SendOwed(ulong client, SyncReason reason)
        {
            if (_round == null || !IsReachable(client)) return;
            var stage = _round.Stage; Serve(client, stage); SendState(new[] { client }, reason);
        }

        /// <summary>Host: um cliente caiu. Ninguém espera pelo hash dele.</summary>
        public void HostClientGone(ulong client)
        {
            if (!IsServer) return;
            _left.Add(client); _desk.Forget(client);
            TrySettle(_currentRound);
            PlacementSync.Instance?.HostVoterGone();   // nem a votação de descida nem as horas do descanso
        }

        /// <summary>O planejamento abriu no anfitrião, ou a luta acabou: o estado está bom de novo, e quem esperava recebe.</summary>
        private void AnswerWaiting()
        {
            if (!IsServer || _round == null) return;
            var stage = _round.Stage; foreach (var (client, reason) in _desk.TakeWaiting(stage, IsReachable)) { Serve(client, stage); SendState(new[] { client }, reason); }
        }

        /// <summary>Quem recebeu pronto o resultado do round que ainda não fechou: a execução dele foi cortada e o hash não vem. Zera a cada round.</summary>
        private readonly HashSet<ulong> _served = new HashSet<ulong>();
        private void Serve(ulong client, HostStage stage) { if (stage != HostStage.Planning) _served.Add(client); }
        /// <summary>Por quem o anfitrião não espera para fechar o round.</summary>
        private ICollection<ulong> NotReporting() { if (_served.Count == 0) return _desk.Waiting; var all = new HashSet<ulong>(_desk.Waiting); all.UnionWith(_served); return all; }

        /// <summary>Tira o estado de agora. Só faz sentido planejando ou com o round resolvido.</summary>
        public StateSnapshot CaptureState(SyncReason reason)
        {
            var s = BattleSnapshot.Capture(_units, _round != null ? _round.Grid : null, SpellField.Current);
            s.roundNum = _currentRound; s.reason = (int)reason;
            s.collecting = _collectingPlans;
            foreach (var id in _receivedPlans.Keys) s.submitted.Add(id);
            s.timeLeft = ResyncRules.TimeLeft(_round != null ? _round.planningTime : 0f, Time.time - _collectionStart, 0f);
            _round?.StampState(s);
            if (PlacementSync.Instance != null) { s.stash.AddRange(PlacementSync.Instance.Stash); PlacementSync.Instance.StampExplore(s); PlacementSync.Instance.StampVotes(s); }
            return s;
        }

        /// <param name="targets">null = todos os clientes.</param>
        private void SendState(ulong[] targets, SyncReason reason)
        {
            var s = CaptureState(reason);
            if (StateSink != null) { StateSink(targets, s); return; }
            byte[] gz = NetCompression.GzipCompress(Encoding.UTF8.GetBytes(JsonUtility.ToJson(s)));
            var chunks = RoundChunkAssembler.Split(gz, ChunkSize);
            var to = targets == null ? default : new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = targets } };
            for (int i = 0; i < chunks.Count; i++) StateSnapshotChunkClientRpc(chunks[i], i, gz.Length, i == chunks.Count - 1, to);
            MpDiag.Log("Resync", $"estado do round {s.roundNum} ({(HostStage)s.stage}, {reason}) para {(targets == null ? "todos" : string.Join(",", targets))}: {gz.Length} bytes, {chunks.Count} pedaço(s)");
        }

        [ClientRpc]
        private void ResyncLaterClientRpc(ClientRpcParams target = default) => Notice(_ask.OnLater(Clock));

        // =========================================================================
        // Quem recebe
        // =========================================================================

        [ClientRpc]
        private void StateSnapshotChunkClientRpc(byte[] chunk, int seq, int totalBytes, bool last, ClientRpcParams target = default)
        {
            if (IsServer) return; // host não precisa aplicar
            if (!_stateChunks.Add(0, seq, totalBytes, last, chunk, out var gz)) return;   // um estado por vez: o primeiro pedaço de outro descarta o que ficou pela metade
            try { TakeState(JsonUtility.FromJson<StateSnapshot>(Encoding.UTF8.GetString(NetCompression.GzipDecompress(gz)))); }
            catch (Exception e)
            {
                Debug.LogError($"[Lockstep] Falha ao aplicar snapshot: {e}");
            }
        }

        /// <summary>O estado do anfitrião chegou inteiro: o RoundManager corta o que estiver rodando aqui, copia tudo e entra onde o anfitrião está.</summary>
        public void TakeState(StateSnapshot s)
        {
            if (s == null || !EnsureWired() || !_round.InBattle) return;   // a cena ainda não montou a batalha: ela pede de novo quando montar
            var take = _round.DecideState(s, _currentRound);
            if (take == ResyncRules.Take.Drop) { Debug.Log($"[Lockstep] estado do round {s.roundNum} descartado: aqui já é o {_currentRound}"); return; }

            // Envelope guardado de um round que o anfitrião já tinha resolvido: o resultado dele veio pronto.
            for (int n = _heldRounds.Count; n > 0; n--) { var e = _heldRounds.Dequeue(); if (e.roundNum > s.roundNum) _heldRounds.Enqueue(e); }
            // Quem reconecta/entra no meio nasce com _currentRound = 0: sem isto os rascunhos iam com o round errado e o anfitrião os recusava.
            _currentRound = s.roundNum;
            _submittedOnClient.Clear(); foreach (var id in s.submitted) _submittedOnClient.Add(id);

            var r = _round.TakeHostState(s, take, () => BattleSnapshot.Apply(s, _units, _round.Grid, SpellField.Current, Recreate, RemoveSurplus), out int lost);
            if (r.Count > 0) Debug.LogWarning($"[Lockstep] {r.Count} diferença(s) em relação ao host (round {_currentRound}, {(SyncReason)s.reason}, {take}):\n{r.Text}");
            else Debug.Log($"[Lockstep] estado do host igual ao local (round {_currentRound}, {(SyncReason)s.reason}, {take}).");
            Notice(_ask.OnApplied((SyncReason)s.reason, r.Count, lost));
        }

        private Unit Recreate(UnitStateEntry e) =>
            PlacementSync.Instance != null && !string.IsNullOrEmpty(e.presetJson)
                ? PlacementSync.Instance.CreateUnitLocally(e.unitId, e.owner, e.team, e.presetJson, e.anchorX, e.anchorY) : null;

        private void RemoveSurplus(Unit u) => PlacementSync.Instance?.RemoveUnitLocally(u);
    }
}
