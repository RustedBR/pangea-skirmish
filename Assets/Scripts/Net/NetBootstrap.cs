// Net/NetBootstrap.cs
// Singleton DontDestroyOnLoad que monta o NetworkManager + UnityTransport por código
// e gerencia o ciclo de vida NGO + UGS (Relay, Auth).
// Criado on-demand via NetBootstrap.EnsureExists().

using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace PangeaSkirmish
{
    // -------------------------------------------------------------------------
    // Contrato de estratégia de transporte (extensível: DirectUtp no futuro)
    // -------------------------------------------------------------------------
    public interface ITransportStrategy
    {
        Task ConfigureHostAsync(UnityTransport transport);
        Task ConfigureClientAsync(UnityTransport transport, string connectParam);
    }

    /// <summary>Log de diagnóstico multiplayer — evita abort silencioso no WebGL
    /// (exceptionSupport=None remove blocos catch, mas Debug.Log NÃO é removido).
    /// Classe estática acessível de RelayWssStrategy e NetBootstrap.</summary>
    internal static class MpDiag
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void MpDiagLogJS(string msg);
#endif
        public static void Log(string tag, string msg)
        {
            var line = $"[MP-DIAG][{tag}] {msg}";
            Debug.Log(line);
#if UNITY_WEBGL && !UNITY_EDITOR
            // Espelha no <pre id="mpdiag"> do index.html (legível via screenshot headless).
            try { MpDiagLogJS(line); } catch (System.Exception) {}
#endif
        }
    }

    /// <summary>Relay via WebSocket — padrão para WebGL.</summary>
    public class RelayWssStrategy : ITransportStrategy
    {
        // A alocação do Relay não muda depois de criada, e o host pode subir o máximo de jogadores
        // DENTRO da sala (2026-12-05: com 8 escolhidos a sala ainda parava em 4). Então reserva sempre
        // o teto da sala (8 = host + 7); quem limita quantos entram é o lobby (MaxPlayers).
        public const int RoomCap = 8;
        // 2026-12-05: folga para espectadores e para conexões antigas de quem caiu (o Relay só solta a vaga depois de um tempo,
        // e sem folga o retorno falhava com "limit reached"). O limite de jogadores continua sendo política do host/lobby.
        private static int MaxConnections => RoomCap * 2 - 1;

        public async Task ConfigureHostAsync(UnityTransport transport)
        {
            MpDiag.Log("Host", $"CreateAllocationAsync(Max={MaxConnections})...");
            Allocation allocation = null;
            try
            {
                allocation = await RelayService.Instance.CreateAllocationAsync(MaxConnections);
            }
            catch (Exception ex)
            {
                MpDiag.Log("Host", $"CreateAllocationAsync FAILED: {ex.GetType().FullName}: {ex.Message}");
                throw;
            }

            MpDiag.Log("Host", $"Allocation OK id={allocation.AllocationId} #endpoints={allocation.ServerEndpoints.Count}");
            foreach (var e in allocation.ServerEndpoints)
                MpDiag.Log("Host", $"  endpoint: type='{e.ConnectionType}' host={e.Host} port={e.Port} secure={e.Secure}");

            string joinCode = null;
            try
            {
                joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
            }
            catch (Exception ex)
            {
                MpDiag.Log("Host", $"GetJoinCodeAsync FAILED: {ex.GetType().FullName}: {ex.Message}");
                throw;
            }

            RuntimeMultiplayerSession.JoinCode = joinCode;
            MpDiag.Log("Host", $"JoinCode={joinCode}");

            var relayData = BuildRelayData(allocation.ServerEndpoints,
                allocation.AllocationIdBytes, allocation.ConnectionData,
                allocation.ConnectionData, allocation.Key);
            transport.UseWebSockets = true;
            MpDiag.Log("Host", $"UseWebSockets={transport.UseWebSockets}");
            transport.SetRelayServerData(relayData);
            MpDiag.Log("Host", "SetRelayServerData OK");
        }

        public async Task ConfigureClientAsync(UnityTransport transport, string joinCode)
        {
            MpDiag.Log("Client", $"JoinAllocationAsync(code={joinCode})...");

            JoinAllocation allocation = null;
            try
            {
                allocation = await RelayService.Instance.JoinAllocationAsync(joinCode);
            }
            catch (Exception ex)
            {
                MpDiag.Log("Client", $"JoinAllocationAsync FAILED: {ex.GetType().FullName}: {ex.Message}");
                throw;
            }

            MpDiag.Log("Client", $"Join OK #endpoints={allocation.ServerEndpoints.Count}");
            foreach (var e in allocation.ServerEndpoints)
                MpDiag.Log("Client", $"  endpoint: type='{e.ConnectionType}' host={e.Host} port={e.Port} secure={e.Secure}");

            var relayData = BuildRelayData(allocation.ServerEndpoints,
                allocation.AllocationIdBytes, allocation.ConnectionData,
                allocation.HostConnectionData, allocation.Key);
            transport.UseWebSockets = true;
            MpDiag.Log("Client", $"UseWebSockets={transport.UseWebSockets}");
            transport.SetRelayServerData(relayData);
            MpDiag.Log("Client", "SetRelayServerData OK");
        }

        /// <summary>Monta RelayServerData escolhendo o endpoint wss (fallback ws → primeiro).</summary>
        private static RelayServerData BuildRelayData(
            System.Collections.Generic.List<RelayServerEndpoint> endpoints,
            byte[] allocationIdBytes, byte[] connectionData, byte[] hostConnectionData, byte[] key)
        {
            RelayServerEndpoint chosen = null;
            foreach (var e in endpoints) if (e.ConnectionType == "wss") { chosen = e; break; }
            if (chosen == null)
                foreach (var e in endpoints) if (e.ConnectionType == "ws") { chosen = e; break; }
            if (chosen == null) chosen = endpoints[0];
            MpDiag.Log("BuildRelayData", $"chosen: type='{chosen.ConnectionType}' host={chosen.Host} port={chosen.Port} secure={chosen.Secure}");

            // WebGL/Relay SEMPRE usa WebSocket (wss). O navegador nao tem UDP, entao
            // IsWebSocket PRECISA ser 1 no RelayServerData — caso contrario o UnityTransport
            // dispara "Relay server data isn't WebSocket" e o wasm da abort() silencioso no
            // browser. Forcamos true independente do ConnectionType retornado pelo Relay
            // (que as vezes vem "dtls"/"udp" mas o Relay aceita wss sob demanda).
            bool isWebSocket = true;
            var data = new Unity.Networking.Transport.Relay.RelayServerData(chosen.Host, (ushort)chosen.Port, allocationIdBytes,
                connectionData, hostConnectionData, key, chosen.Secure, isWebSocket);
            MpDiag.Log("BuildRelayData", $"RelayServerData criado: isWebSocket={isWebSocket} secure={chosen.Secure}");
            return data;
        }
    }

    /// <summary>Stub de conexão direta IPv6 — futuro desktop. Não implementado.</summary>
    // public class DirectStrategy : ITransportStrategy { ... }

    // -------------------------------------------------------------------------
    // Bootstrap principal
    // -------------------------------------------------------------------------
    public class NetBootstrap : MonoBehaviour
    {
        // 2026-12-05: enquanto o cliente está na sala, a sessão guardada é "vista viva" a cada 20 s; assim o botão
        // "Voltar à partida" sabe há quanto tempo a conexão caiu (a vaga dura 5 minutos).
        private float _nextSeenTouch;
        private void Update()
        {
            if (Time.unscaledTime < _nextSeenTouch) return;
            _nextSeenTouch = Time.unscaledTime + 20f;
            var nm = Unity.Netcode.NetworkManager.Singleton;
            if (nm != null && nm.IsConnectedClient && !nm.IsServer && RuntimeMultiplayerSession.HasPendingSession)
                RuntimeMultiplayerSession.TouchPendingSession();
        }

        // Singleton
        private static NetBootstrap _instance;
        public static NetBootstrap Instance => _instance;

        // ---- Componentes NGO ------------------------------------------------
        private NetworkManager _networkManager;
        private UnityTransport _transport;

        // ---- Modo loopback local (sem UGS, para testes rápidos) -------------
        public bool useLoopback = false;
        private const string LoopbackAddress = "127.0.0.1";
        private const ushort LoopbackPort = 7777;

        // ---- Estratégia de transporte ----------------------------------------
        private ITransportStrategy _strategy = new RelayWssStrategy();

        // ---- Eventos de conexão/desconexão -----------------------------------
        public Action<ulong> OnClientConnected;
        public Action<ulong> OnClientDisconnected;

        // ---- Criação on-demand -----------------------------------------------
        public static NetBootstrap EnsureExists()
        {
            if (_instance != null) return _instance;

            var go = new GameObject("NetBootstrap");
            DontDestroyOnLoad(go);

            var nm = go.AddComponent<NetworkManager>();

            var transport = go.AddComponent<UnityTransport>();
            transport.UseWebSockets = true;
            // Celular (2026-11-14): o Chrome do Android pausa a aba num print ou na barra de notificações;
            // 30 s sem sinal derrubavam a partida. 60 s cobre essas pausas curtas.
            transport.DisconnectTimeoutMS = 60000;

            // NGO 2.x: um NetworkManager criado por AddComponent em runtime NÃO instancia o
            // NetworkConfig (é campo serializado, só preenchido pelo Inspector) — criar na mão.
            // A inicialização de UGS/Relay fica em InitUgsAsync (só o caminho relay a usa;
            // loopback dispensa UGS), mantendo este método síncrono e sem risco de deadlock.
            nm.NetworkConfig = new NetworkConfig
            {
                NetworkTransport      = transport,
                EnableSceneManagement = true,
                ConnectionApproval    = true,
                // 2026-12-07 (issue #110): o lockstep só funciona com o MESMO build dos dois lados.
                ConnectionData        = System.Text.Encoding.UTF8.GetBytes(BuildId),
                TickRate              = 60,
                ForceSamePrefabs      = false,
            };

            nm.ConnectionApprovalCallback = ApproveSameBuild;

            // Registra os prefabs de rede dos managers (spawnados em runtime pelo host).
            // SEM isto, o host spawna mas os CLIENTES não conseguem instanciar o objeto
            // replicado (hash não registrado) → exceção em SynchronizeSceneNetworkObjects e
            // "[Deferred OnSpawn] NetworkObject not received" no cliente. Registrar em ambos
            // (host e cliente) ANTES de StartHost/StartClient.
            RegisterNetPrefab(nm, "Net/RoomManagerNet");
            RegisterNetPrefab(nm, "Net/PlacementSyncNet");
            RegisterNetPrefab(nm, "Net/LockstepBattleSyncNet");

            var bootstrap = go.AddComponent<NetBootstrap>();
            bootstrap._networkManager = nm;
            bootstrap._transport = transport;

            _instance = bootstrap;
            // IMPORTANTE: Awake/OnEnable rodam DURANTE o AddComponent acima — antes de
            // _networkManager ser atribuído. Assinar os callbacks explicitamente agora,
            // senão HandleClientConnected/Disconnected nunca disparam (LocalClientId do
            // cliente ficava 0 e a detecção de queda do host não funcionava).
            bootstrap.SubscribeCallbacks();
            var rc = go.AddComponent<ReconnectController>();  // cria antes, reusa o DontDestroyOnLoad
            DontDestroyOnLoad(rc.gameObject);
            return bootstrap;
        }

        /// <summary>Identifica o build (muda a cada publicação; no Editor não há GUID).</summary>
        public static string BuildId => string.IsNullOrEmpty(Application.buildGUID) ? "editor" : Application.buildGUID;

        private const string VersionMismatch = "Sua versão do jogo é diferente da do anfitrião. Recarreguem a página nos dois aparelhos.";

        private static void ApproveSameBuild(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            var theirs = request.Payload != null ? System.Text.Encoding.UTF8.GetString(request.Payload) : "";
            response.Approved = request.ClientNetworkId == NetworkManager.ServerClientId || theirs == BuildId;
            response.CreatePlayerObject = false;
            if (response.Approved) return;
            response.Reason = VersionMismatch;
            Debug.LogWarning($"[NetBootstrap] Recusado cliente {request.ClientNetworkId}: build '{theirs}' ≠ '{BuildId}'.");
        }

        // ---- Log de diagnostico multiplayer (abort silencioso no WebGL) ----------
        // (agora em MpDiag.Log, classe estatica — veja acima)

        private bool _callbacksSubscribed;
        private void SubscribeCallbacks()
        {
            if (_callbacksSubscribed || _networkManager == null) return;
            _networkManager.OnClientConnectedCallback += HandleClientConnected;
            _networkManager.OnClientDisconnectCallback += HandleClientDisconnected;
            _callbacksSubscribed = true;
        }

        private static void RegisterNetPrefab(NetworkManager nm, string resPath)
        {
            var prefab = Resources.Load<GameObject>(resPath);
            if (prefab != null) nm.AddNetworkPrefab(prefab);
            else Debug.LogError($"[NetBootstrap] Prefab de rede nao encontrado em Resources: {resPath}");
        }

        private void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(gameObject); return; }
            _instance = this;
        }

        private void OnEnable() => SubscribeCallbacks();

        private void OnDisable()
        {
            if (!_callbacksSubscribed || _networkManager == null) return;
            _networkManager.OnClientConnectedCallback -= HandleClientConnected;
            _networkManager.OnClientDisconnectCallback -= HandleClientDisconnected;
            _callbacksSubscribed = false;
        }

        private void HandleClientConnected(ulong clientId)
        {
            // Atualiza o id local com o valor REAL do NGO (no cliente, StartClient captura 0
            // cedo demais; o id verdadeiro só existe após conectar).
            RuntimeMultiplayerSession.LocalClientId = _networkManager.LocalClientId;
            OnClientConnected?.Invoke(clientId);
        }

        private void HandleClientDisconnected(ulong clientId)
        {
            OnClientDisconnected?.Invoke(clientId);

            // Somente no CLIENTE (não estamos mais escutando como host p/ algo próprio).
            if (_networkManager.IsServer) return;

            // Recusado por versão diferente: não adianta reconectar; volta ao menu com o motivo.
            if (_networkManager.DisconnectReason == VersionMismatch)
            {
                PangeaSkirmish.UI.MainMenuScreen.PendingNotice = VersionMismatch;
                RuntimeMultiplayerSession.ClearPendingSession();
                RuntimeMultiplayerSession.Reset();
                _networkManager.Shutdown();
                _ = LobbyService.LeaveAsync();
                UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
                return;
            }

            // A reconexão já desistiu e resetou a sessão (e voltou ao menu): o Shutdown que ela
            // disparou não deve recarregar o menu de novo (isso apagava o aviso da primeira carga).
            if (!RuntimeMultiplayerSession.IsMultiplayer && !RuntimeMultiplayerSession.HasPendingSession) return;

            // Reconectando: cada tentativa que falha (ex.: Relay sem vaga livre) dispara este callback com o id do
            // host. Não é o host caindo — o ReconnectController decide sozinho quando desistir.
            if (ReconnectController.IsReconnecting) return;

            // 1) Host caiu → não há como reconectar (sem migração de host). Volta ao menu.
            if (clientId == Unity.Netcode.NetworkManager.ServerClientId)
            {
                Debug.LogWarning("[NetBootstrap] Host desconectou — voltando ao menu principal.");
                RuntimeMultiplayerSession.Reset();
                _networkManager.Shutdown();
                UnityEngine.SceneManagement.SceneManager.LoadScene("MainMenu");
                return;
            }

            // 2) O CLIENTE local perdeu a conexão com o Relay (queda) mas o host vive.
            //    Se havia uma partida pendente gravada, tenta reconectar em vez de
            //    resetar. O ReconnectController re-join no lobby/relay + re-entrega de
            //    estado (o host mantém as unidades por uma janela de graça).
            if (RuntimeMultiplayerSession.HasPendingSession && !RuntimeMultiplayerSession.IsHost)
            {
                Debug.LogWarning("[NetBootstrap] Conexão perdida — tentando reconectar à partida.");
                // Guarda o clientId que o cliente TINHA (NGO dá um novo na reconexão).
                RuntimeMultiplayerSession.PreviousClientId = _networkManager.LocalClientId;
                RuntimeMultiplayerSession.TouchPendingSession();   // a contagem de 5 min do "Voltar à partida" começa agora
                RuntimeMultiplayerSession.IsMultiplayer = false; // evita tratamentos de 'host caiu' duplicado
                ReconnectController.EnsureExists().NotifyConnectionLost();
                return;
            }

            // 3) Outros casos (ex.: caiu mas sem sessão pendente) — volta ao menu.
            RuntimeMultiplayerSession.Reset();
        }

        // -------------------------------------------------------------------------
        // UGS: inicializa serviços + autenticação anônima
        // -------------------------------------------------------------------------
        public async Task InitUgsAsync(string playerName)
        {
            RuntimeMultiplayerSession.PlayerName = playerName;
            MpDiag.Log("InitUgs", $"UnityServices.State={UnityServices.State}");

            if (UnityServices.State == ServicesInitializationState.Uninitialized)
            {
                MpDiag.Log("InitUgs", "UnityServices.InitializeAsync()...");
                await UnityServices.InitializeAsync();
                MpDiag.Log("InitUgs", "UnityServices.InitializeAsync() OK");
            }

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                MpDiag.Log("InitUgs", "AuthenticationService.SignInAnonymouslyAsync()...");
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
                MpDiag.Log("InitUgs", $"SignIn OK playerId={AuthenticationService.Instance.PlayerId}");
            }
        }

        // -------------------------------------------------------------------------
        // Host: configura Relay + StartHost
        // -------------------------------------------------------------------------
        public async Task<string> HostRelayAsync()
        {
            UseNetwork();
            MpDiag.Log("HostRelay", "ConfigureHostAsync...");
            await _strategy.ConfigureHostAsync(_transport);
            MpDiag.Log("HostRelay", "ConfigureHostAsync OK. StartHost()...");
            _networkManager.StartHost();
            MpDiag.Log("HostRelay", "StartHost() retornou (host iniciado, conexao Relay assincrona em andamento).");
            RuntimeMultiplayerSession.IsMultiplayer = true;
            RuntimeMultiplayerSession.IsHost = true;
            RuntimeMultiplayerSession.LocalClientId = _networkManager.LocalClientId;
            SpawnRoomManager();
            return RuntimeMultiplayerSession.JoinCode;
        }

        // -------------------------------------------------------------------------
        // Client: configura Relay + StartClient
        // -------------------------------------------------------------------------
        public async Task JoinRelayAsync(string joinCode)
        {
            UseNetwork();
            MpDiag.Log("JoinRelay", "ConfigureClientAsync...");
            await _strategy.ConfigureClientAsync(_transport, joinCode);
            MpDiag.Log("JoinRelay", "ConfigureClientAsync OK. StartClient()...");
            _networkManager.StartClient();
            MpDiag.Log("JoinRelay", "StartClient() retornou (cliente iniciado, conexao Relay assincrona em andamento).");
            RuntimeMultiplayerSession.IsMultiplayer = true;
            RuntimeMultiplayerSession.IsHost = false;
            RuntimeMultiplayerSession.JoinCode = joinCode;
            // LocalClientId será atualizado após OnClientConnected
        }

        // -------------------------------------------------------------------------
        // Loopback local (sem UGS) — para testes no Editor
        // -------------------------------------------------------------------------
        /// <summary>Sandbox: anfitrião sem ninguém do outro lado e sem abrir porta. Na web o UnityTransport não pode ser anfitrião; este pode.</summary>
        public void HostSolo(string code)
        {
            var solo = GetComponent<Unity.Netcode.Transports.SinglePlayer.SinglePlayerTransport>();
            if (solo == null) solo = gameObject.AddComponent<Unity.Netcode.Transports.SinglePlayer.SinglePlayerTransport>();
            _networkManager.NetworkConfig.NetworkTransport = solo;
            _networkManager.StartHost();
            RuntimeMultiplayerSession.IsMultiplayer = true;
            RuntimeMultiplayerSession.IsHost = true;
            RuntimeMultiplayerSession.JoinCode = code;
            RuntimeMultiplayerSession.LocalClientId = _networkManager.LocalClientId;
            SpawnRoomManager();
        }

        /// <summary>Volta ao transporte de rede (o Sandbox usa outro).</summary>
        private void UseNetwork() => _networkManager.NetworkConfig.NetworkTransport = _transport;

        /// <summary>Nada rodando nem se desligando: pode abrir outra partida.</summary>
        public bool Idle => _networkManager == null || (!_networkManager.IsListening && !_networkManager.ShutdownInProgress);

        public void HostLoopback()
        {
            UseNetwork();
            _transport.UseWebSockets = false;
            _transport.SetConnectionData(LoopbackAddress, LoopbackPort);
            _networkManager.StartHost();
            RuntimeMultiplayerSession.IsMultiplayer = true;
            RuntimeMultiplayerSession.IsHost = true;
            RuntimeMultiplayerSession.JoinCode = "LOOPBACK";
            RuntimeMultiplayerSession.LocalClientId = _networkManager.LocalClientId;
            SpawnRoomManager();
        }

        public void JoinLoopback()
        {
            UseNetwork();
            _transport.UseWebSockets = false;
            _transport.SetConnectionData(LoopbackAddress, LoopbackPort);
            _networkManager.StartClient();
            RuntimeMultiplayerSession.IsMultiplayer = true;
            RuntimeMultiplayerSession.IsHost = false;
            RuntimeMultiplayerSession.JoinCode = "LOOPBACK";
        }

        // -------------------------------------------------------------------------
        // Spawn do RoomManager (chamado pelo host após StartHost)
        // -------------------------------------------------------------------------
        public void SpawnRoomManager()
        {
            if (!_networkManager.IsHost) return;

            // Instancia os PREFABS registrados (ver RegisterNetPrefab). Assim o cliente
            // consegue instanciar o objeto replicado a partir do hash do prefab.
            SpawnNetManager("Net/RoomManagerNet");
            SpawnNetManager("Net/PlacementSyncNet");
        }

        private static void SpawnNetManager(string resPath)
        {
            var prefab = Resources.Load<GameObject>(resPath);
            if (prefab == null) { Debug.LogError($"[NetBootstrap] prefab nulo no spawn: {resPath}"); return; }
            var go = UnityEngine.Object.Instantiate(prefab);
            DontDestroyOnLoad(go);
            go.GetComponent<NetworkObject>().Spawn();
        }

        // -------------------------------------------------------------------------
        // Shutdown limpo
        // -------------------------------------------------------------------------
        public void Shutdown()
        {
            if (_networkManager != null && _networkManager.IsListening)
                _networkManager.Shutdown();
            RuntimeMultiplayerSession.Reset();
        }
    }
}
