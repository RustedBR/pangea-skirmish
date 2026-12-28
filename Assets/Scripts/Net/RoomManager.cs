// Net/RoomManager.cs
// NetworkBehaviour autoridade da sala.
// Spawn: host cria GameObject em runtime e chama NetworkObject.Spawn() logo após StartHost.
// NetBootstrap cria este objeto. Veja NetBootstrap.SpawnRoomManager().
//
// Escolha de spawn: objeto "spawned" (não in-scene), registrado como prefab em runtime via
// NetworkManager.Prefabs.Add() antes do Spawn(). Mais simples que prefab asset para um objeto
// criado 100% por código.

using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PangeaSkirmish
{
    // -------------------------------------------------------------------------
    // Enum de fases da sala
    // -------------------------------------------------------------------------
    public enum RoomPhase
    {
        Lobby = 0,
        // CharCreation e MapEditing saíram do fluxo (2026-11-12): o personagem vem do perfil do
        // jogador e o mapa é o padrão. Os valores ficam para não renumerar as fases na rede.
        CharCreation,
        MapEditing,
        Placement,
        Battle,
        PostGame
    }

    // -------------------------------------------------------------------------
    // Configuração serializável de rede (espelha RoomConfigData)
    // -------------------------------------------------------------------------
    public struct RoomConfigNet : INetworkSerializable, IEquatable<RoomConfigNet>
    {
        public int GameMode;        // 0 = TDM, 1 = FFA
        public int AttributeBudget;
        public float PlanningTime;
        public int MaxPlayers;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref GameMode);
            serializer.SerializeValue(ref AttributeBudget);
            serializer.SerializeValue(ref PlanningTime);
            serializer.SerializeValue(ref MaxPlayers);
        }

        public bool Equals(RoomConfigNet other) =>
            GameMode == other.GameMode &&
            AttributeBudget == other.AttributeBudget &&
            PlanningTime.Equals(other.PlanningTime) &&
            MaxPlayers == other.MaxPlayers;

        public static RoomConfigNet FromData(RoomConfigData d) => new RoomConfigNet
        {
            GameMode = d.gameMode,
            AttributeBudget = d.attributeBudget,
            PlanningTime = d.planningTime,
            MaxPlayers = d.maxPlayers
        };

        public RoomConfigData ToData() => new RoomConfigData
        {
            gameMode = GameMode,
            attributeBudget = AttributeBudget,
            planningTime = PlanningTime,
            maxPlayers = MaxPlayers
        };
    }

    // -------------------------------------------------------------------------
    // Slot de jogador
    // -------------------------------------------------------------------------
    public struct PlayerSlot : INetworkSerializable, IEquatable<PlayerSlot>
    {
        public ulong ClientId;
        public FixedString64Bytes PlayerName;
        public int Team;
        /// <summary>Nome do personagem que o jogador escolheu do perfil (vazio = ainda não enviou).</summary>
        public FixedString64Bytes CharName;
        public bool ReadyChar;
        public bool Placed;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref ClientId);
            serializer.SerializeValue(ref PlayerName);
            serializer.SerializeValue(ref Team);
            serializer.SerializeValue(ref CharName);
            serializer.SerializeValue(ref ReadyChar);
            serializer.SerializeValue(ref Placed);
        }

        public bool Equals(PlayerSlot other) =>
            ClientId == other.ClientId &&
            PlayerName.Equals(other.PlayerName) &&
            Team == other.Team &&
            CharName.Equals(other.CharName) &&
            ReadyChar == other.ReadyChar &&
            Placed == other.Placed;
    }

    // -------------------------------------------------------------------------
    // Vaga aberta de quem caiu durante a partida (2026-12-05). A chave do jogador NÃO vai para a rede.
    // -------------------------------------------------------------------------
    public struct DroppedSlot : INetworkSerializable, IEquatable<DroppedSlot>
    {
        public ulong OldClientId;
        public FixedString64Bytes PlayerName;
        public FixedString64Bytes CharName;
        /// <summary>Segundos unix (relógio do host) em que a vaga expira.</summary>
        public long ExpireAtUnix;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref OldClientId);
            serializer.SerializeValue(ref PlayerName);
            serializer.SerializeValue(ref CharName);
            serializer.SerializeValue(ref ExpireAtUnix);
        }

        public bool Equals(DroppedSlot o) => OldClientId == o.OldClientId && PlayerName.Equals(o.PlayerName)
            && CharName.Equals(o.CharName) && ExpireAtUnix == o.ExpireAtUnix;
    }

    // -------------------------------------------------------------------------
    // RoomManager — NetworkBehaviour
    // -------------------------------------------------------------------------
    public class RoomManager : NetworkBehaviour
    {
        // ---- Singleton de conveniência (existe 1 por sessão) ----------------
        public static RoomManager Instance { get; private set; }

        // ---- Dados de rede --------------------------------------------------
        // NetworkList DEVE ser inicializado no campo ou no Awake (nunca OnNetworkSpawn)
        private NetworkList<PlayerSlot> _slots;
        private NetworkList<DroppedSlot> _dropped;   // vagas abertas de quem caiu (para a UI e o selo da sala)
        private readonly HashSet<ulong> _spectators = new HashSet<ulong>();   // host: quem só assiste
        private readonly Dictionary<string, long> _expireByKey = new Dictionary<string, long>();   // só no host
        private NetworkVariable<RoomPhase> _phase;
        private NetworkVariable<RoomConfigNet> _config;

        // ---- Eventos locais (para o HUD) ------------------------------------
        public event Action OnSlotsChanged;
        public event Action<RoomPhase> OnPhaseChanged;
        public event Action OnConfigChanged; // config da sala (modo/budget/timer) mudou
        public event Action<string, string> OnChatMessage; // (senderName, msg)

        // ---- Awake: cria NetworkList/Variable antes do Spawn ----------------
        private void Awake()
        {
            _slots = new NetworkList<PlayerSlot>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

            _dropped = new NetworkList<DroppedSlot>(
                default,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

            _phase = new NetworkVariable<RoomPhase>(
                RoomPhase.Lobby,
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);

            _config = new NetworkVariable<RoomConfigNet>(
                new RoomConfigNet { GameMode = GameModes.Coop, AttributeBudget = PlayerProfile.AttributeBudget, PlanningTime = 60f, MaxPlayers = 8 },
                NetworkVariableReadPermission.Everyone,
                NetworkVariableWritePermission.Server);
        }

        public override void OnNetworkSpawn()
        {
            Instance = this;

            _slots.OnListChanged += _ => OnSlotsChanged?.Invoke();
            _dropped.OnListChanged += _ => OnSlotsChanged?.Invoke();   // na montagem do time, "aguardando" mostra também quem caiu
            _phase.OnValueChanged += (_, newVal) => OnPhaseChanged?.Invoke(newVal);
            _config.OnValueChanged += (_, newVal) =>
            {
                RuntimeMultiplayerSession.CurrentConfig = newVal.ToData();
                OnConfigChanged?.Invoke();
            };

            if (IsServer)
            {
                // Registrar callbacks de conexão
                NetworkManager.Singleton.OnClientConnectedCallback += ServerOnClientConnected;
                NetworkManager.Singleton.OnClientDisconnectCallback += ServerOnClientDisconnected;

                _phase.OnValueChanged += (_, __) => PublishLobbyState();
                _dropped.OnListChanged += _ => PublishLobbyState();

                // Adicionar slot do host
                AddSlot(NetworkManager.Singleton.LocalClientId, RuntimeMultiplayerSession.PlayerName);
            }

            // Sincronizar config atual no cliente
            RuntimeMultiplayerSession.CurrentConfig = _config.Value.ToData();

            // 2026-12-06: aperto de mão da versão do protocolo (build diferente = desync garantido).
            if (!IsServer) ReportProtocolServerRpc(NetProtocol.Version);
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer)
            {
                NetworkManager.Singleton.OnClientConnectedCallback -= ServerOnClientConnected;
                NetworkManager.Singleton.OnClientDisconnectCallback -= ServerOnClientDisconnected;
            }
            if (Instance == this) Instance = null;
        }

        // ---- Accessors públicos (leitura) ------------------------------------
        public NetworkList<PlayerSlot> Slots => _slots;
        public NetworkList<DroppedSlot> Dropped => _dropped;
        /// <summary>Segundos unix do relógio do host (autoritativo para expirar as vagas).</summary>
        public static long NowUnix => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        public RoomPhase CurrentPhase => _phase.Value;
        public RoomConfigNet CurrentConfig => _config.Value;

        // ---- Callbacks do servidor ------------------------------------------
        private void ServerOnClientConnected(ulong clientId)
        {
            // Versão do protocolo: o cliente informa em ReportProtocolServerRpc; build antigo não informa → recusado.
            if (clientId != NetworkManager.ServerClientId) StartCoroutine(ProtocolHandshakeTimeout(clientId));
            // Nome será enviado via SetPlayerNameRpc em seguida
            AddSlot(clientId, "...");
            Debug.Log($"[MP] Player conectou: clientId={clientId} | jogadores na sala={_slots.Count}");
        }

        public bool IsSpectator(ulong clientId) => _spectators.Contains(clientId);

        /// <summary>
        /// Host: <paramref name="clientId"/> entrou com a partida rodando e sem personagem (nem era quem caiu): só assiste.
        /// Perde o slot de jogador (não conta para planos, times nem "posicionados") e recebe o aviso para ficar sem plano.
        /// </summary>
        public void MarkSpectator(ulong clientId)
        {
            if (!IsServer || clientId == NetworkManager.ServerClientId || !_spectators.Add(clientId)) return;
            RemoveSlot(clientId);
            MpDiag.Log("RoomManager", $"Cliente {clientId} entrou como espectador.");
            LockstepBattleSync.Instance?.NotifySlotsChanged();
            SpectatorClientRpc(new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = new[] { clientId } } });
        }

        [ClientRpc]
        private void SpectatorClientRpc(ClientRpcParams target = default)
        {
            RuntimeMultiplayerSession.IsSpectator = true;
            PlacementSync.Instance?.WatchOnly();
            OnChatMessage?.Invoke("Sistema", "Você entrou como espectador: a partida já está em andamento.");
        }

        // Ids antigos já reassumidos (TakeOverSlot): a desconexão que o host provoca neles não abre vaga/votação.
        private readonly HashSet<ulong> _takenOver = new HashSet<ulong>();

        private void ServerOnClientDisconnected(ulong clientId)
        {
            _protocolOk.Remove(clientId);
            LockstepBattleSync.Instance?.HostClientGone(clientId);   // o round não espera o hash de quem caiu
            // Recusado por versão: nunca jogou — sai sem vaga, votação nem eliminação.
            if (_protocolRejected.Remove(clientId)) { RemoveSlot(clientId); _spectators.Remove(clientId); CheckAllPlaced(); return; }
            if (_takenOver.Remove(clientId)) { MpDiag.Log("RoomManager", $"Id antigo {clientId} solto após reassumir."); return; }
            if (_spectators.Remove(clientId)) { MpDiag.Log("RoomManager", $"Espectador {clientId} saiu."); RemoveSlot(clientId); return; }
            // Obter nome antes de remover o slot
            string playerName = $"Jogador({clientId})";
            string charName = "";
            int at = FindSlot(clientId);
            if (at >= 0) { var gone = _slots[at]; playerName = gone.PlayerName.ToString(); charName = gone.CharName.ToString(); _left[clientId] = gone; }

            RemoveSlot(clientId);

            // Toast/chat para todos
            PlayerDisconnectedClientRpc(playerName);

            if (_phase.Value == RoomPhase.Placement) HoldPlacement(clientId, playerName, charName);

            // Durante batalha: NÃO elimina na hora — dá uma janela de graça para o
            // jogador reconectar (ReconnectController). Se ele voltar dentro da janela,
            // as unidades dele são preservadas e o estado é re-entregue.
            if (_phase.Value == RoomPhase.Battle && LockstepBattleSync.Instance != null) OpenBattleDrop(clientId, playerName, charName);
        }

        /// <summary>Host: vaga aberta, votação (esperar ou IA) e prazo de eliminação para quem não está mais na batalha.</summary>
        private void OpenBattleDrop(ulong clientId, string playerName, string charName)
        {
            MpDiag.Log("RoomManager", $"Cliente {clientId} saiu — aguardando {RejoinPolicy.GraceSeconds}s p/ reconexão antes de eliminar unidades.");
            OpenDroppedSlot(clientId, playerName, charName);
            LockstepBattleSync.Instance.HostBeginDropVote(clientId, playerName);   // etapa 5: esperar ou IA assume
            var co = StartCoroutine(EliminateAfterGrace(clientId));
            if (_pendingElimination.ContainsKey(clientId)) StopCoroutine(_pendingElimination[clientId]);
            _pendingElimination[clientId] = co;
        }

        // ---- Queda na montagem do time (2026-12-27) ---------------------------
        // Host: o slot que cada um tinha ao cair. Quem volta (com outro clientId) recupera nome, time e personagem.
        private readonly Dictionary<ulong, PlayerSlot> _left = new Dictionary<ulong, PlayerSlot>();
        // Host: caiu sem ter posicionado e ainda está no prazo. A partida não começa enquanto houver alguém aqui.
        private readonly HashSet<ulong> _awaitingBack = new HashSet<ulong>();
        /// <summary>Prazo da montagem, em segundos (os testes encurtam).</summary>
        public static int PlacementWaitSeconds = RejoinPolicy.PlacementSeconds;

        /// <summary>Host: alguém caiu com a montagem aberta. Sem ter posicionado, a partida o espera um pouco; se já posicionou, a unidade fica e a votação abre com a batalha.</summary>
        private void HoldPlacement(ulong clientId, string playerName, string charName)
        {
            bool placed = PlacementSync.Instance != null && PlacementSync.Instance.HasPlaced(clientId);
            if (!placed && _submittedChars.ContainsKey(clientId))
            {
                _awaitingBack.Add(clientId);
                OpenDroppedSlot(clientId, playerName, charName, PlacementWaitSeconds);
                StartCoroutine(StopAwaiting(clientId));
                MpDiag.Log("RoomManager", $"Cliente {clientId} caiu sem posicionar — a partida espera {PlacementWaitSeconds}s.");
            }
            CheckAllPlaced();
        }

        /// <summary>Host: a montagem recomeça: ninguém é esperado, e as vagas abertas por ela saem da tela.</summary>
        private void ForgetAwaiting()
        {
            foreach (var id in _awaitingBack) CloseDroppedSlot(id);
            _awaitingBack.Clear();
        }

        private IEnumerator StopAwaiting(ulong clientId)
        {
            long deadline = NowUnix + PlacementWaitSeconds;
            while (NowUnix < deadline)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                if (!_awaitingBack.Contains(clientId)) yield break;   // voltou, ou a partida recomeçou
            }
            if (!_awaitingBack.Remove(clientId)) yield break;
            CloseDroppedSlot(clientId);
            MpDiag.Log("RoomManager", $"Cliente {clientId} não voltou a tempo — a partida segue sem ele.");
            CheckAllPlaced();
        }

        /// <summary>Host: quem posicionou e caiu antes de a batalha começar ganha a mesma votação de quem cai nela. Espera o lockstep ter as unidades: sem elas não há quem vote.</summary>
        private IEnumerator OpenDropsOfPlacement()
        {
            var gone = new List<ulong>();
            foreach (var id in _left.Keys) if (PlacementSync.Instance != null && PlacementSync.Instance.HasPlaced(id)) gone.Add(id);
            if (gone.Count == 0) yield break;
            for (float t = 20f; t > 0f && (LockstepBattleSync.Instance == null || !LockstepBattleSync.Instance.HasUnits); t -= Time.unscaledDeltaTime) yield return null;
            foreach (var id in gone)
                if (_phase.Value == RoomPhase.Battle && LockstepBattleSync.Instance != null && _left.TryGetValue(id, out var s))   // fora de _left = já voltou
                    OpenBattleDrop(id, s.PlayerName.ToString(), s.CharName.ToString());
        }

        // Armazena a corrotina pendente de eliminação por clientId (cancela se voltar).
        private readonly Dictionary<ulong, Coroutine> _pendingElimination = new Dictionary<ulong, Coroutine>();

        /// <summary>Host: registra a vaga aberta (visível a todos) com o prazo no relógio do host.</summary>
        private void OpenDroppedSlot(ulong oldId, string playerName, string charName, int seconds = RejoinPolicy.GraceSeconds)
        {
            long exp = NowUnix + seconds;
            var key = PlacementSync.Instance != null ? PlacementSync.Instance.KeyOf(oldId) : null;
            if (!string.IsNullOrEmpty(key)) _expireByKey[key] = exp;
            CloseDroppedSlot(oldId);
            _dropped.Add(new DroppedSlot { OldClientId = oldId, PlayerName = playerName, CharName = charName, ExpireAtUnix = exp });
        }

        private void CloseDroppedSlot(ulong oldId)
        {
            for (int i = _dropped.Count - 1; i >= 0; i--)
                if (_dropped[i].OldClientId == oldId) _dropped.RemoveAt(i);
        }

        /// <summary>
        /// Host: publica no Lobby o estado da sala (em partida, camada, round, vagas de quem caiu) para a lista de salas.
        /// Chamado em mudança de fase, de vagas e a cada round; o LobbyService junta tudo (máx. 1 envio / 5 s).
        /// </summary>
        public void PublishLobbyState()
        {
            if (!IsServer) return;
            LobbyService.RequestMatchStatePublish(() =>
            {
                bool battle = _phase.Value == RoomPhase.Battle;
                var open = new List<OpenSlotInfo>();
                foreach (var d in _dropped) open.Add(new OpenSlotInfo { Name = d.PlayerName.ToString(), ExpireAtUnix = d.ExpireAtUnix });
                var rm = UnityEngine.Object.FindObjectOfType<RoundManager>();
                return new Dictionary<string, string>
                {
                    [LobbyMatchState.StateKey] = battle ? LobbyMatchState.StateBattle : LobbyMatchState.StateLobby,
                    [LobbyMatchState.LayerKey] = (battle && rm != null ? rm.Layer : 0).ToString(),
                    [LobbyMatchState.RoundKey] = (battle && LockstepBattleSync.Instance != null ? LockstepBattleSync.Instance.CurrentRound : 0).ToString(),
                    [LobbyMatchState.OpenKey]  = LobbyMatchState.SerializeOpen(open),
                    [NetProtocol.LobbyKey]     = NetProtocol.Version.ToString(),
                };
            });
        }

        /// <summary>Host: o jogador que caiu com esta chave ainda tem vaga (dentro do prazo)?</summary>
        public bool HasOpenSlotFor(string playerKey) => RejoinPolicy.Decide(playerKey, true, _expireByKey, NowUnix) == RejoinDecision.Reassume;

        private IEnumerator EliminateAfterGrace(ulong clientId)
        {
            // Podar mapa já-finalizado.
            if (_pendingElimination.ContainsKey(clientId)) _pendingElimination.Remove(clientId);

            // 2026-12-05: prazo em relógio UTC do host (a aba pausada do host não estica a espera) e de 5 minutos.
            long deadline = NowUnix + RejoinPolicy.GraceSeconds;
            while (NowUnix < deadline)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                // Cliente voltou? cancela a eliminação.
                if (NetworkManager.Singleton != null && NetworkManager.Singleton.ConnectedClients.ContainsKey(clientId))
                { MpDiag.Log("RoomManager", $"Cliente {clientId} reconectou — eliminação cancelada."); CloseDroppedSlot(clientId); yield break; }
            }
            CloseDroppedSlot(clientId);
            if (LockstepBattleSync.Instance != null)
            {
                // Votaram IA assume: as unidades seguem jogando pela IA, sem eliminar.
                if (LockstepBattleSync.Instance.IsAiOwner(clientId)) yield break;
                LockstepBattleSync.Instance.EliminateDisconnectedPlayer(clientId);
            }
        }

        /// <summary>Cliente reconectou à partida: pede ao host para reentregar o estado completo
        /// (slot + unidades + snapshot) para a sessão atual. Só funciona se o RoomManager replicado
        /// ainda existe (host vivo).</summary>
        [ServerRpc(RequireOwnership = false)]
        public void RequestRejoinServerRpc(string playerKey, ServerRpcParams rpc = default)
        {
            OnClientRejoined(rpc.Receive.SenderClientId, playerKey);
        }

        /// <summary>
        /// Host: cliente voltou (reconexão). O PlacementSync reconhece o jogador pela playerKey
        /// (estável entre conexões — o clientId muda), devolve slot e unidades e reenvia o estado.
        /// Antes usava RuntimeMultiplayerSession.PreviousClientId, que no HOST é o id do próprio
        /// host, nunca o do cliente (playtest 2026-11-30: SJ voltou como clientId=3 sem slot).
        /// </summary>
        public void OnClientRejoined(ulong clientId, string playerKey)
        {
            if (!IsServer) return;
            MpDiag.Log("RoomManager", $"Cliente {clientId} reconectou (key={playerKey}).");
            if (PlacementSync.Instance != null)
                PlacementSync.Instance.HostSyncClient(clientId, playerKey);
        }

        /// <summary>Host: <paramref name="newId"/> assume o lugar de <paramref name="oldId"/> (mesmo
        /// jogador que reconectou): cancela a eliminação pendente e herda time e "posicionado".</summary>
        public void TakeOverSlot(ulong oldId, ulong newId, int team)
        {
            if (!IsServer) return;
            _takenOver.Add(oldId);
            if (_pendingElimination.TryGetValue(oldId, out var co) && co != null) StopCoroutine(co);
            _pendingElimination.Remove(oldId);
            // O slot antigo ainda pode estar na lista: numa queda silenciosa o host demora a notar.
            PlayerSlot before = default; int was = FindSlot(oldId);
            bool had = was >= 0; if (had) before = _slots[was]; else had = _left.TryGetValue(oldId, out before);
            _left.Remove(oldId); _awaitingBack.Remove(oldId);
            CloseDroppedSlot(oldId);
            RemoveSlot(oldId);

            // O personagem segue a pessoa, não o clientId. Quem saiu e entrou de novo pela sala já escolheu outro: vale o de agora.
            bool chose = _submittedChars.ContainsKey(newId);
            if (!chose && _submittedChars.TryGetValue(oldId, out var preset)) _submittedChars[newId] = preset;
            _submittedChars.Remove(oldId);

            int idx = FindSlot(newId);
            if (idx < 0) return;
            var s = _slots[idx];
            if (!chose && had) { s.PlayerName = before.PlayerName; s.CharName = before.CharName; s.Team = before.Team; }
            if (team >= 0) s.Team = team;
            // Na batalha o slot só existe para quem joga. Na montagem, quem caiu antes de posicionar volta para posicionar.
            bool battle = _phase.Value == RoomPhase.Battle;
            s.ReadyChar = battle || _submittedChars.ContainsKey(newId);
            s.Placed = battle || (PlacementSync.Instance != null && PlacementSync.Instance.HasPlaced(newId));
            _slots[idx] = s;
        }

        /// <summary>Host: está na montagem do time sem personagem (entrou depois do início): só assiste.</summary>
        public bool IsLateJoinerInPlacement(ulong clientId) =>
            IsServer && _phase.Value == RoomPhase.Placement && clientId != NetworkManager.ServerClientId
            && FindSlot(clientId) >= 0 && !_submittedChars.ContainsKey(clientId);

        /// <summary>Host: confere de novo se todos posicionaram, depois que alguém entrou ou voltou e já recebeu as unidades.</summary>
        public void RecheckPlacement() { if (IsServer) CheckAllPlaced(); }

        [ClientRpc]
        private void PlayerDisconnectedClientRpc(string playerName)
        {
            OnChatMessage?.Invoke("Sistema", $"{playerName} saiu da partida.");
        }

        // ---- Helpers de slot (servidor) -------------------------------------
        private void AddSlot(ulong clientId, string playerName)
        {
            // Evita duplicata
            for (int i = 0; i < _slots.Count; i++)
                if (_slots[i].ClientId == clientId) return;

            int team = DetermineDefaultTeam(clientId);
            _slots.Add(new PlayerSlot
            {
                ClientId = clientId,
                PlayerName = playerName,
                Team = team,
                ReadyChar = false,
                Placed = false
            });
        }

        private void RemoveSlot(ulong clientId)
        {
            for (int i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].ClientId == clientId)
                {
                    _slots.RemoveAt(i);
                    return;
                }
            }
        }

        private int DetermineDefaultTeam(ulong clientId)
        {
            // TDM: distribui alternando 0/1; FFA: índice do slot
            int idx = _slots.Count;
            if (_config.Value.GameMode == GameModes.PvpFreeForAll) return idx;
            if (_config.Value.GameMode == GameModes.Coop) return 0; // todos juntos
            return idx % 2; // PvP Times
        }

        private int FindSlot(ulong clientId)
        {
            for (int i = 0; i < _slots.Count; i++)
                if (_slots[i].ClientId == clientId) return i;
            return -1;
        }

        // =========================================================================
        // RPCs
        // =========================================================================

        // --- Versão do protocolo (2026-12-06) ------------------------------------
        private readonly HashSet<ulong> _protocolOk = new HashSet<ulong>();
        private readonly HashSet<ulong> _protocolRejected = new HashSet<ulong>();

        /// <summary>Cliente informa a versão do protocolo dele logo ao entrar (RoomManager.OnNetworkSpawn).</summary>
        [ServerRpc(RequireOwnership = false)]
        public void ReportProtocolServerRpc(int version, ServerRpcParams rpc = default)
        {
            ulong sender = rpc.Receive.SenderClientId;
            if (version == NetProtocol.Version) { _protocolOk.Add(sender); return; }
            RejectProtocol(sender, version);
        }

        private IEnumerator ProtocolHandshakeTimeout(ulong clientId)
        {
            yield return new WaitForSecondsRealtime(NetProtocol.HandshakeSeconds);
            if (_protocolOk.Contains(clientId) || _protocolRejected.Contains(clientId)) yield break;
            if (NetworkManager.Singleton == null || !NetworkManager.Singleton.ConnectedClients.ContainsKey(clientId)) yield break;
            RejectProtocol(clientId, 1);   // não informou: build anterior ao aperto de mão
        }

        /// <summary>Host: recusa o cliente de outra versão (aviso pt-BR para ele e desconexão logo depois).</summary>
        private void RejectProtocol(ulong clientId, int theirVersion)
        {
            if (!IsServer || clientId == NetworkManager.ServerClientId || !_protocolRejected.Add(clientId)) return;
            string msg = NetProtocol.MismatchMessage(NetProtocol.Version, theirVersion);
            MpDiag.Log("RoomManager", $"Cliente {clientId} recusado: protocolo v{theirVersion} ≠ v{NetProtocol.Version}.");
            ProtocolRejectedClientRpc(NetProtocol.Version, BuildTargetParams(clientId));
            StartCoroutine(DisconnectSoon(clientId, msg));
        }

        private IEnumerator DisconnectSoon(ulong clientId, string reason)
        {
            yield return new WaitForSecondsRealtime(0.5f);   // dá tempo de o aviso chegar antes da queda
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer
                && NetworkManager.Singleton.ConnectedClients.ContainsKey(clientId))
                NetworkManager.Singleton.DisconnectClient(clientId, reason);
        }

        /// <summary>Cliente: a sala tem outra versão. Sai da sala e volta ao menu com o aviso.</summary>
        [ClientRpc]
        private void ProtocolRejectedClientRpc(int hostVersion, ClientRpcParams target = default)
        {
            if (IsServer) return;
            string msg = NetProtocol.MismatchMessage(hostVersion, NetProtocol.Version);
            Debug.LogWarning("[MP] " + msg);
            OnChatMessage?.Invoke("Sistema", msg);
            PangeaSkirmish.UI.MainMenuScreen.PendingNotice = msg;
            RuntimeMultiplayerSession.ClearPendingSession();   // não tenta "voltar à partida" numa sala incompatível
            RuntimeMultiplayerSession.Reset();
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening) NetworkManager.Singleton.Shutdown();
            _ = LobbyService.LeaveAsync();
            if (Application.CanStreamedLevelBeLoaded("MainMenu")) SceneManager.LoadScene("MainMenu");
        }

        // --- Cliente envia seu nome ao conectar --------------------------------
        [ServerRpc(RequireOwnership = false)]
        public void SetPlayerNameServerRpc(string name, ServerRpcParams rpc = default)
        {
            int idx = FindSlot(rpc.Receive.SenderClientId);
            if (idx < 0) return;
            var slot = _slots[idx];
            slot.PlayerName = name;
            _slots[idx] = slot;
        }

        // --- Chat --------------------------------------------------------------
        [ServerRpc(RequireOwnership = false)]
        public void SendChatServerRpc(string msg, ServerRpcParams rpc = default)
        {
            int idx = FindSlot(rpc.Receive.SenderClientId);
            string senderName = idx >= 0 ? _slots[idx].PlayerName.ToString() : "?";
            Debug.Log($"[MP] Chat (host recebeu) {senderName}: {msg}");
            ChatMessageClientRpc(senderName, msg);
        }

        [ClientRpc]
        private void ChatMessageClientRpc(string senderName, string msg)
        {
            Debug.Log($"[MP] Chat (broadcast recebido) {senderName}: {msg}");
            OnChatMessage?.Invoke(senderName, msg);
        }

        // --- Mudar time de um jogador (host envia) ----------------------------
        [ServerRpc(RequireOwnership = false)]
        public void SetTeamServerRpc(ulong targetClientId, int team, ServerRpcParams rpc = default)
        {
            // Só o host chama; verificação por clientId
            if (rpc.Receive.SenderClientId != NetworkManager.Singleton.LocalClientId) return;
            int idx = FindSlot(targetClientId);
            if (idx < 0) return;
            var slot = _slots[idx];
            slot.Team = team;
            _slots[idx] = slot;
            Debug.Log($"[MP] Troca de time: clientId={targetClientId} -> time={team}");
        }

        // --- Configurar sala (host envia) -------------------------------------
        [ServerRpc(RequireOwnership = false)]
        public void SetConfigServerRpc(RoomConfigNet cfg, ServerRpcParams rpc = default)
        {
            if (rpc.Receive.SenderClientId != NetworkManager.Singleton.LocalClientId) return;
            Debug.Log($"[MP] Config alterada: modo={GameModes.Name(cfg.GameMode)} budget={cfg.AttributeBudget} planejamento={cfg.PlanningTime}s");
            _config.Value = cfg;
        }

        // --- Iniciar a partida (host envia) ------------------------------------
        /// <summary>
        /// Lobby → posicionamento. Não há mais fases de criação de personagem nem de mapa: cada
        /// jogador já entrou com um personagem do seu perfil. Só inicia quando todos têm um.
        /// </summary>
        [ServerRpc(RequireOwnership = false)]
        public void AdvancePhaseServerRpc(ServerRpcParams rpc = default)
        {
            if (rpc.Receive.SenderClientId != NetworkManager.Singleton.LocalClientId) return;
            if (_phase.Value != RoomPhase.Lobby) { Debug.Log($"[MP] Iniciar ignorado: fase atual {_phase.Value}"); return; }

            string missing = PlayersWithoutCharacter();
            if (missing.Length > 0)
            {
                Debug.Log($"[MP] Iniciar recusado: sem personagem -> {missing}");
                ChatMessageClientRpc("Sistema", $"Não dá para iniciar: {missing} ainda sem personagem.");
                return;
            }
            StartMatch();
        }

        /// <summary>Nomes dos jogadores que ainda não enviaram personagem (vazio = todos prontos).</summary>
        public string PlayersWithoutCharacter()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < _slots.Count; i++)
                if (!_slots[i].ReadyChar) sb.Append(sb.Length > 0 ? ", " : "").Append(_slots[i].PlayerName.ToString());
            return sb.ToString();
        }

        private void StartMatch()
        {
            RuntimeMultiplayerSession.CurrentConfig = _config.Value.ToData();
            AssignTeamsForMode();

            // O tuning que o anfitrião editou na aba da sala vai junto com o início.
            var active = RuntimeTuning.Active
                ?? Resources.Load<GameTuning>("GameTuning")
                ?? ScriptableObject.CreateInstance<GameTuning>();
            string json = JsonUtility.ToJson(active);
            RuntimeMultiplayerSession.CurrentConfig.tuningJson = json;
            SyncTuningClientRpc(json);

            _left.Clear(); ForgetAwaiting();
            for (int i = 0; i < _slots.Count; i++) { var s = _slots[i]; if (s.Placed) { s.Placed = false; _slots[i] = s; } }

            Debug.Log($"[MP] Partida iniciada: modo={GameModes.Name(_config.Value.GameMode)}, {_slots.Count} jogador(es), tuning {json.Length} bytes");
            _phase.Value = RoomPhase.Placement;
            if (NetworkManager.Singleton.SceneManager != null)
                NetworkManager.Singleton.SceneManager.LoadScene("Battle", LoadSceneMode.Single);
        }

        /// <summary>
        /// Coop: todos no time 0. Todos contra todos: um time por jogador. PvP Times: respeita o
        /// que o anfitrião montou na sala; só redistribui se algum lado ficou vazio ou inválido.
        /// </summary>
        private void AssignTeamsForMode()
        {
            int mode = _config.Value.GameMode;
            bool keep = mode == GameModes.PvpTeams;
            if (keep)
            {
                int a = 0, b = 0;
                for (int i = 0; i < _slots.Count; i++)
                {
                    if (_slots[i].Team == 0) a++; else if (_slots[i].Team == 1) b++; else keep = false;
                }
                if (_slots.Count > 1 && (a == 0 || b == 0)) keep = false;
            }
            if (keep) return;
            for (int i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i];
                slot.Team = mode == GameModes.PvpFreeForAll ? i : mode == GameModes.Coop ? 0 : (i % 2);
                _slots[i] = slot;
            }
        }

        /// <summary>
        /// Reinício rápido (só o anfitrião): mesma sala, mesmos personagens e mapa, de volta ao
        /// posicionamento. Refaz exatamente o caminho da fase Placement (recarrega a cena Battle
        /// pelo NGO, que leva todos os clientes juntos) depois de zerar o que a batalha deixou.
        /// </summary>
        [ServerRpc(RequireOwnership = false)]
        public void RestartBattleServerRpc(ServerRpcParams rpc = default)
        {
            if (rpc.Receive.SenderClientId != NetworkManager.Singleton.LocalClientId) return;
            Debug.Log($"[MP] RestartBattle pedido pelo anfitrião (fase atual {_phase.Value}, {_slots.Count} jogador(es))");

            for (int i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i];
                slot.Placed = false;
                _slots[i] = slot;
            }

            ForgetAwaiting();

            // O lockstep da batalha anterior guarda rodada, planos e hashes: sai junto com ela.
            // CheckAllPlaced cria um novo quando todos posicionarem de novo.
            if (LockstepBattleSync.Instance != null)
            {
                var nob = LockstepBattleSync.Instance.GetComponent<NetworkObject>();
                if (nob != null && nob.IsSpawned) nob.Despawn(true);
                else Destroy(LockstepBattleSync.Instance.gameObject);
            }

            RuntimeMultiplayerSession.CurrentConfig = _config.Value.ToData();
            _phase.Value = RoomPhase.Placement;
            if (NetworkManager.Singleton.SceneManager != null)
                NetworkManager.Singleton.SceneManager.LoadScene("Battle", LoadSceneMode.Single);
        }

        // -------------------------------------------------------------------------
        // Personagem do jogador (vem do perfil, enviado ao entrar na sala ou ao trocar)
        // -------------------------------------------------------------------------

        // Dicionário servidor: clientId → CharacterPreset validado
        private readonly System.Collections.Generic.Dictionary<ulong, CharacterPreset> _submittedChars
            = new System.Collections.Generic.Dictionary<ulong, CharacterPreset>();

        public System.Collections.Generic.Dictionary<ulong, CharacterPreset> SubmittedCharacters
            => _submittedChars;

        [ServerRpc(RequireOwnership = false)]
        public void SubmitCharacterServerRpc(string presetJson, ServerRpcParams rpc = default)
        {
            ulong senderId = rpc.Receive.SenderClientId;
            CharacterPreset preset;
            try { preset = JsonUtility.FromJson<CharacterPreset>(presetJson); }
            catch { CharacterRejectedClientRpc("JSON inválido", BuildTargetParams(senderId)); return; }

            if (preset == null) { CharacterRejectedClientRpc("Preset nulo", BuildTargetParams(senderId)); return; }

            // Só no lobby: depois que a partida começa, o personagem fica travado.
            if (_phase.Value != RoomPhase.Lobby)
            { CharacterRejectedClientRpc("A partida já começou", BuildTargetParams(senderId)); return; }

            // Mesma regra do perfil (orçamento fixo exato, atributos nos limites) — autoridade do servidor.
            string why = PlayerProfile.WhyInvalid(preset);
            if (why.Length > 0) { CharacterRejectedClientRpc(why, BuildTargetParams(senderId)); return; }
            int total = PlayerProfile.Points(preset), budget = PlayerProfile.AttributeBudget;

            _submittedChars[senderId] = preset;
            Debug.Log($"[MP] Personagem aceito (host): clientId={senderId} nome={preset.presetName} pts={total}/{budget}");

            // Marcar readyChar no slot
            int idx = FindSlot(senderId);
            if (idx >= 0)
            {
                var slot = _slots[idx];
                slot.ReadyChar = true;
                slot.CharName = preset.presetName ?? "";
                _slots[idx] = slot;
            }
        }

        /// <summary>Sandbox: o personagem do anfitrião entra como está, mesmo com pontos por gastar.</summary>
        public void HostSoloCharacter(CharacterPreset preset)
        {
            if (!IsServer || !SandboxMatch.Active || preset == null) return;
            ulong me = NetworkManager.LocalClientId; int i = FindSlot(me); if (i < 0) return;
            _submittedChars[me] = JsonUtility.FromJson<CharacterPreset>(JsonUtility.ToJson(preset));
            var s = _slots[i]; s.ReadyChar = true; s.CharName = preset.presetName ?? ""; _slots[i] = s;
        }

        [ClientRpc]
        private void CharacterRejectedClientRpc(string reason, ClientRpcParams target = default)
        {
            Debug.LogWarning($"[CharCreation] Personagem rejeitado: {reason}");
            OnCharacterRejected?.Invoke(reason);
        }

        public event Action<string> OnCharacterRejected;

        // -------------------------------------------------------------------------
        // Fase 5 — Placed + StartBattle
        // -------------------------------------------------------------------------
        [ServerRpc(RequireOwnership = false)]
        public void SetPlacedServerRpc(ServerRpcParams rpc = default) => MarkPlaced(rpc.Receive.SenderClientId);

        /// <summary>Marca um jogador como posicionado. Chamado DIRETO pelo servidor
        /// (PlacementSync já roda no host) — sem passar por RPC, pois o NGO sobrescreveria
        /// o SenderClientId pelo do host e marcaria sempre o slot errado.</summary>
        public void MarkPlaced(ulong clientId)
        {
            if (!IsServer) return;
            int idx = FindSlot(clientId);
            if (idx < 0) { Debug.LogWarning($"[RoomManager] MarkPlaced: slot nao encontrado p/ clientId={clientId}"); return; }
            var slot = _slots[idx];
            slot.Placed = true;
            _slots[idx] = slot;
            CheckAllPlaced();
        }

        private void CheckAllPlaced()
        {
            if (_phase.Value != RoomPhase.Placement || _slots.Count == 0 || _awaitingBack.Count > 0) return;
            if (NetworkManager.Singleton == null || NetworkManager.Singleton.ShutdownInProgress) return;   // sala fechando: as quedas em série não começam partida
            int placedCount = 0;
            for (int i = 0; i < _slots.Count; i++) if (_slots[i].Placed) placedCount++;
            Debug.Log($"[RoomManager] posicionados {placedCount}/{_slots.Count}");
            for (int i = 0; i < _slots.Count; i++)
                if (!_slots[i].Placed) return;
            Debug.Log("[RoomManager] todos posicionados — StartBattle");

            // Spawna o LockstepBattleSync (prefab registrado) ANTES do StartBattle — assim o
            // objeto replica nos clientes junto/antes do início. Criar em runtime sem prefab
            // NÃO replica no cliente (mesmo bug do RoomManager: NRE no Netcode + timeout).
            if (LockstepBattleSync.Instance == null)
            {
                var prefab = Resources.Load<GameObject>("Net/LockstepBattleSyncNet");
                if (prefab != null)
                {
                    var go = Instantiate(prefab);
                    DontDestroyOnLoad(go);
                    go.GetComponent<Unity.Netcode.NetworkObject>().Spawn();
                    Debug.Log("[MP] LockstepBattleSync spawnado (prefab) antes do StartBattle");
                }
                else Debug.LogError("[MP] prefab Net/LockstepBattleSyncNet nao encontrado!");
            }

            // Coop: as feras entram antes do início (mesmo RPC de spawn dos jogadores).
            if (_config.Value.GameMode == GameModes.Coop && PlacementSync.Instance != null)
                PlacementSync.Instance.SpawnBeastsForCoop(_slots.Count, 1);

            // Gerar seed determinístico e iniciar batalha
            int seed = UnityEngine.Random.Range(int.MinValue, int.MaxValue);
            RuntimeMultiplayerSession.BattleSeed = seed;
            // A fase nunca saía de "posicionamento": quem caía e voltava não era posto na batalha nem recebia o estado (PlacementSync.HostSyncClient),
            // e a votação de quem caiu não abria.
            _phase.Value = RoomPhase.Battle;
            StartBattleClientRpc(seed);
            StartCoroutine(OpenDropsOfPlacement());
        }

        [ClientRpc]
        private void StartBattleClientRpc(int initiativeSeed)
        {
            RuntimeMultiplayerSession.BattleSeed = initiativeSeed;
            OnBattleStart?.Invoke(initiativeSeed);
        }

        // --- Sync do GameTuning: enviado quando o anfitrião inicia a partida ----
        [ClientRpc]
        private void SyncTuningClientRpc(string tuningJson, ClientRpcParams rpc = default)
        {
            if (string.IsNullOrEmpty(tuningJson)) return;
            if (RuntimeTuning.Active == null)
                RuntimeTuning.Active = ScriptableObject.CreateInstance<GameTuning>();
            JsonUtility.FromJsonOverwrite(tuningJson, RuntimeTuning.Active);
            Debug.Log("[MP] Tuning recebido e aplicado (RuntimeTuning.Active atualizado).");
        }

        public event Action<int> OnBattleStart;

        // -------------------------------------------------------------------------
        // Utilitário: ClientRpcParams para um único cliente
        // -------------------------------------------------------------------------
        private static ClientRpcParams BuildTargetParams(ulong clientId)
        {
            return new ClientRpcParams
            {
                Send = new ClientRpcSendParams
                {
                    TargetClientIds = new[] { clientId }
                }
            };
        }
    }
}
