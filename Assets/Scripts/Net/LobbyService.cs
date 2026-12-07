// Net/LobbyService.cs
// Wrapper do Unity Lobby UGS.
// Responsabilidade: criar/entrar em lobby como porta de entrada (troca de join code Relay).
// Após conexão NGO estabelecida, o Lobby é secundário — estado vivo é o NGO.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;

namespace PangeaSkirmish
{
    public static class LobbyService
    {
        private const string RelayCodeKey = "relayCode";
        private const float HeartbeatInterval = 15f;

        private static Lobby _currentLobby;
        private static string _currentLobbyId;
        private static bool _isHost;

        // Heartbeat cancelation
        private static bool _heartbeatActive;

        /// <summary>ID (GUID) do lobby ativo; usado para persistir a reconexão.</summary>
        public static string CurrentLobbyId => _currentLobbyId;

        // -------------------------------------------------------------------------
        // Criar lobby (host)
        // -------------------------------------------------------------------------
        public static async Task<(string lobbyCode, string error)> CreateLobbyAsync(
            string roomName, int maxPlayers, string relayJoinCode)
        {
            try
            {
                var options = new CreateLobbyOptions
                {
                    IsPrivate = false,
                    Data = new Dictionary<string, DataObject>
                    {
                        [RelayCodeKey] = new DataObject(DataObject.VisibilityOptions.Public, relayJoinCode),
                        // 2026-12-06: versão do protocolo de rede (cliente de outro build é recusado antes de conectar).
                        [NetProtocol.LobbyKey] = new DataObject(DataObject.VisibilityOptions.Public, NetProtocol.Version.ToString()),
                    }
                };

                _currentLobby = await Unity.Services.Lobbies.LobbyService.Instance
                    .CreateLobbyAsync(roomName, maxPlayers, options);
                _currentLobbyId = _currentLobby.Id;   // ← GUID do lobby (JoinLobbyByIdAsync usa isso)
                _isHost = true;

                Debug.Log($"[LobbyService] Lobby criado: Id={_currentLobby.Id} Code={_currentLobby.LobbyCode} Nome={roomName} Max={maxPlayers} RelayNoData={(relayJoinCode ?? "NULL")}");

                StartHeartbeat();
                return (_currentLobby.LobbyCode, null);
            }
            catch (LobbyServiceException ex)
            {
                Debug.LogWarning($"[LobbyService] Erro ao criar lobby: {ex.Message}");
                return (null, ex.Message);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LobbyService] Erro inesperado ao criar lobby: {ex.Message}");
                return (null, ex.Message);
            }
        }

        // -------------------------------------------------------------------------
        // Entrar em lobby por código (cliente)
        // -------------------------------------------------------------------------
        public static async Task<(string relayCode, string error)> JoinLobbyByCodeAsync(string lobbyCode)
        {
            try
            {
                _currentLobby = await Unity.Services.Lobbies.LobbyService.Instance
                    .JoinLobbyByCodeAsync(lobbyCode);
                _currentLobbyId = _currentLobby.Id;
                _isHost = false;

                string relayCode = null;
                if (_currentLobby.Data != null && _currentLobby.Data.TryGetValue(RelayCodeKey, out var data))
                    relayCode = data.Value;
                string versionError = await CheckProtocolAsync();
                if (versionError != null) return (null, versionError);

                if (string.IsNullOrEmpty(relayCode))
                    return (null, "Lobby encontrado mas sem relay code.");

                return (relayCode, null);
            }
            catch (LobbyServiceException ex)
            {
                Debug.LogWarning($"[LobbyService] Erro ao entrar no lobby: {ex.Message}");
                return (null, ex.Message);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LobbyService] Erro inesperado ao entrar: {ex.Message}");
                return (null, ex.Message);
            }
        }

        /// <summary>
        /// 2026-12-06: compara a versão do protocolo publicada pelo host com a deste build. Diferente: sai do lobby
        /// e devolve a mensagem pt-BR (sem chave = host de build antigo, v1).
        /// </summary>
        private static async Task<string> CheckProtocolAsync()
        {
            int host = 1;
            if (_currentLobby?.Data != null && _currentLobby.Data.TryGetValue(NetProtocol.LobbyKey, out var pv))
                host = NetProtocol.ParseLobby(pv.Value);
            if (host == NetProtocol.Version) return null;
            string msg = NetProtocol.MismatchMessage(host, NetProtocol.Version);
            Debug.LogWarning($"[LobbyService] {msg}");
            try { await LeaveAsync(); } catch (Exception) { }
            return msg;
        }

        // -------------------------------------------------------------------------
        // Buscar lobbies públicos ativos (Server Browser)
        // -------------------------------------------------------------------------
        public static async Task<List<LobbyInfo>> QueryPublicLobbiesAsync(int count = 50)
        {
            try
            {
                // Sem filtros restritivos: um server browser de verdade mostra TODAS as
                // salas públicas (inclusive cheias — o jogador vê e decide). O host já cria
                // lobby IsPrivate=false, então aparece aqui.
                var response = await Unity.Services.Lobbies.LobbyService.Instance
                    .QueryLobbiesAsync(new QueryLobbiesOptions
                    {
                        Count = count
                    });

                Debug.Log($"[LobbyService] QueryLobbies retornou {response.Results.Count} sala(s)");
                foreach (var l in response.Results)
                    Debug.Log($"[LobbyService]   → Id={l.Id} Nome={l.Name} Players={l.Players?.Count ?? 0}/{l.MaxPlayers} Relay={(l.Data != null && l.Data.TryGetValue(RelayCodeKey, out var d) ? d.Value : "NULL")}");

                var result = new List<LobbyInfo>(response.Results.Count);
                foreach (var l in response.Results)
                {
                    result.Add(new LobbyInfo
                    {
                        LobbyId   = l.Id,
                        Name      = l.Name,
                        Players   = l.Players != null ? l.Players.Count : 0,
                        MaxPlayers = l.MaxPlayers,
                        RelayCode = l.Data != null && l.Data.TryGetValue(RelayCodeKey, out var d) ? d.Value : null
                    });
                    var added = result[result.Count - 1];
                    if (l.Data != null)
                    {
                        if (l.Data.TryGetValue(LobbyMatchState.StateKey, out var st)) added.InMatch = st.Value == LobbyMatchState.StateBattle;
                        if (l.Data.TryGetValue(LobbyMatchState.LayerKey, out var ly)) int.TryParse(ly.Value, out added.Layer);
                        if (l.Data.TryGetValue(LobbyMatchState.RoundKey, out var rd)) int.TryParse(rd.Value, out added.Round);
                        if (l.Data.TryGetValue(LobbyMatchState.OpenKey, out var op)) added.OpenSlots = LobbyMatchState.ParseOpen(op.Value);
                        added.Protocol = l.Data.TryGetValue(NetProtocol.LobbyKey, out var pv) ? NetProtocol.ParseLobby(pv.Value) : 1;
                    }
                }
                return result;
            }
            catch (LobbyServiceException ex)
            {
                Debug.LogWarning($"[LobbyService] Erro ao buscar lobbies: {ex.Message}");
                return new List<LobbyInfo>();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LobbyService] Erro inesperado ao buscar lobbies: {ex.Message}");
                return new List<LobbyInfo>();
            }
        }

        // -------------------------------------------------------------------------
        // Entrar em lobby por ID (clique no browser — sem digitar código)
        // -------------------------------------------------------------------------
        public static async Task<(string relayCode, string error)> JoinLobbyByIdAsync(string lobbyId)
        {
            try
            {
                _currentLobby = await Unity.Services.Lobbies.LobbyService.Instance
                    .JoinLobbyByIdAsync(lobbyId);
                _currentLobbyId = _currentLobby.Id;
                _isHost = false;

                string relayCode = null;
                if (_currentLobby.Data != null && _currentLobby.Data.TryGetValue(RelayCodeKey, out var data))
                    relayCode = data.Value;
                string versionError = await CheckProtocolAsync();
                if (versionError != null) return (null, versionError);

                if (string.IsNullOrEmpty(relayCode))
                    return (null, "Lobby encontrado mas sem relay code.");

                return (relayCode, null);
            }
            catch (LobbyServiceException ex)
            {
                Debug.LogWarning($"[LobbyService] Erro ao entrar no lobby: {ex.Message}");
                return (null, ex.Message);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LobbyService] Erro inesperado ao entrar: {ex.Message}");
                return (null, ex.Message);
            }
        }

        // -------------------------------------------------------------------------
        // Atualizar nome da sala (host, editável dentro da sala)
        // -------------------------------------------------------------------------
        public static async Task<bool> UpdateLobbyNameAsync(string newName)
        {
            if (string.IsNullOrEmpty(_currentLobbyId) || !_isHost) return false;
            try
            {
                _currentLobby = await Unity.Services.Lobbies.LobbyService.Instance
                    .UpdateLobbyAsync(_currentLobbyId, new UpdateLobbyOptions { Name = newName });
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LobbyService] Erro ao renomear lobby: {ex.Message}");
                return false;
            }
        }

        // -------------------------------------------------------------------------
        // Máximo de jogadores (host muda dentro da sala). 2026-12-05: antes só a config do jogo mudava e o
        // lobby ficava no valor da criação (4), então a sala nunca passava de 4 mesmo com 8 escolhidos.
        // -------------------------------------------------------------------------
        public static async Task<bool> UpdateLobbyMaxPlayersAsync(int maxPlayers)
        {
            if (string.IsNullOrEmpty(_currentLobbyId) || !_isHost) return false;
            try
            {
                _currentLobby = await Unity.Services.Lobbies.LobbyService.Instance
                    .UpdateLobbyAsync(_currentLobbyId, new UpdateLobbyOptions { MaxPlayers = maxPlayers });
                Debug.Log($"[LobbyService] Máximo de jogadores do lobby: {_currentLobby.MaxPlayers}");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LobbyService] Erro ao mudar o máximo de jogadores: {ex.Message}");
                return false;
            }
        }

        // -------------------------------------------------------------------------
        // Estado da partida no lobby (host). Junta várias mudanças numa só chamada: no máximo 1 envio a cada 5 s
        // (limite do UGS para UpdateLobby é apertado e divide a cota com o heartbeat); manda sempre o ÚLTIMO estado.
        // -------------------------------------------------------------------------
        private const double MatchStateMinInterval = 5.0;
        private static double _matchLastSent = -1;
        private static bool _matchPending;
        private static Func<Dictionary<string, string>> _matchSnapshot;

        /// <summary>Host: pede para publicar o estado atual (a função é lida só na hora de enviar).</summary>
        public static void RequestMatchStatePublish(Func<Dictionary<string, string>> snapshot)
        {
            if (string.IsNullOrEmpty(_currentLobbyId) || !_isHost) return;
            _matchSnapshot = snapshot;
            _matchPending = true;
            EnsureRunner();
            _runner.KickMatchState();
        }

        private static void EnsureRunner()
        {
            if (_runner != null) return;
            var go = new GameObject("LobbyHeartbeat");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<HeartbeatRunner>();
        }

        private static async Task SendMatchStateAsync()
        {
            if (!_matchPending || _matchSnapshot == null || string.IsNullOrEmpty(_currentLobbyId) || !_isHost) return;
            _matchPending = false;
            _matchLastSent = Time.realtimeSinceStartupAsDouble;
            try
            {
                var data = new Dictionary<string, DataObject>();
                foreach (var kv in _matchSnapshot())
                    data[kv.Key] = new DataObject(DataObject.VisibilityOptions.Public, kv.Value);
                _currentLobby = await Unity.Services.Lobbies.LobbyService.Instance
                    .UpdateLobbyAsync(_currentLobbyId, new UpdateLobbyOptions { Data = data });
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LobbyService] Erro ao publicar o estado da partida: {ex.Message}");
            }
        }

        /// <summary>Máximo de jogadores que o lobby aceita agora (0 = sem lobby, ex.: loopback).</summary>
        public static int CurrentLobbyMaxPlayers => _currentLobby != null ? _currentLobby.MaxPlayers : 0;

        // -------------------------------------------------------------------------
        // DTO enxuto p/ a UI (browser)
        // -------------------------------------------------------------------------
        public class LobbyInfo
        {
            public string LobbyId;
            public string Name;
            public int    Players;
            public int    MaxPlayers;
            public string RelayCode; // nulo se o host ainda não colocou (raro)
            // 2026-12-05: estado da partida publicado pelo host (selo "Em partida" e vagas de quem caiu).
            public bool   InMatch;
            public int    Layer;
            public int    Round;
            public List<OpenSlotInfo> OpenSlots = new List<OpenSlotInfo>();
            /// <summary>Versão do protocolo de rede do host (1 = build antigo, sem a chave).</summary>
            public int    Protocol = 1;
            public bool   CompatibleProtocol => Protocol == NetProtocol.Version;
        }

        // -------------------------------------------------------------------------
        // Sair do lobby
        // -------------------------------------------------------------------------
        public static async Task LeaveAsync()
        {
            StopHeartbeat();

            if (string.IsNullOrEmpty(_currentLobbyId)) return;

            try
            {
                if (_isHost)
                    await Unity.Services.Lobbies.LobbyService.Instance.DeleteLobbyAsync(_currentLobbyId);
                else
                    await Unity.Services.Lobbies.LobbyService.Instance.RemovePlayerAsync(
                        _currentLobbyId, Unity.Services.Authentication.AuthenticationService.Instance.PlayerId);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LobbyService] Erro ao sair do lobby: {ex.Message}");
            }
            finally
            {
                _currentLobby = null;
                _currentLobbyId = null;
            }
        }

        // -------------------------------------------------------------------------
        // Heartbeat — mantém o lobby ativo (host envia a cada 15s)
        // -------------------------------------------------------------------------
        // O heartbeat usava `await Task.Delay(...)`, que NUNCA retorna no WebGL (não há timer de
        // thread por trás). Sem heartbeat o UGS marca o lobby como inativo em ~30 s e ele some da
        // busca: quem abria a página depois disso não via a sala. Agora roda numa corrotina,
        // em tempo real, num objeto que sobrevive à troca de cena.
        private static HeartbeatRunner _runner;
        /// <summary>Quantos heartbeats já foram enviados com sucesso nesta sala (diagnóstico/testes).</summary>
        public static int HeartbeatsSent { get; private set; }
        public static bool HeartbeatRunning => _heartbeatActive && _runner != null;

        private static void StartHeartbeat()
        {
            _heartbeatActive = true;
            HeartbeatsSent = 0;
            if (_runner == null)
            {
                var go = new GameObject("LobbyHeartbeat");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _runner = go.AddComponent<HeartbeatRunner>();
            }
            _runner.Begin();
        }

        private static void StopHeartbeat()
        {
            _heartbeatActive = false;
        }

        private class HeartbeatRunner : MonoBehaviour
        {
            private Coroutine _co;
            private Coroutine _matchCo;

            public void KickMatchState()
            {
                if (_matchCo == null) _matchCo = StartCoroutine(MatchStateLoop());
            }

            private System.Collections.IEnumerator MatchStateLoop()
            {
                while (_matchPending)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (LobbyMatchState.CanSendNow(_matchLastSent, now, MatchStateMinInterval)) _ = SendMatchStateAsync();
                    else yield return new WaitForSecondsRealtime(0.5f);
                    yield return null;
                }
                _matchCo = null;
            }

            public void Begin()
            {
                if (_co != null) StopCoroutine(_co);
                _co = StartCoroutine(Loop());
            }

            private System.Collections.IEnumerator Loop()
            {
                while (_heartbeatActive && !string.IsNullOrEmpty(_currentLobbyId))
                {
                    yield return new WaitForSecondsRealtime(HeartbeatInterval);
                    if (!_heartbeatActive || string.IsNullOrEmpty(_currentLobbyId)) break;
                    _ = Ping(_currentLobbyId);
                }
                _co = null;
            }

            private static async Task Ping(string lobbyId)
            {
                try
                {
                    await Unity.Services.Lobbies.LobbyService.Instance.SendHeartbeatPingAsync(lobbyId);
                    HeartbeatsSent++;
                    if (HeartbeatsSent == 1 || HeartbeatsSent % 8 == 0) Debug.Log($"[LobbyService] heartbeat #{HeartbeatsSent} ok");
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[LobbyService] Heartbeat falhou: {ex.Message}");
                }
            }
        }
    }
}
