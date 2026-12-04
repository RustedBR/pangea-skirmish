// Net/ReconnectController.cs
// Reconexão de CLIENTE (host-authoritative). Quando o cliente perde a conexão com o
// Relay (queda de rede / aba pausada no celular / recarga da página), a partida segue
// no host. Este controller tenta voltar à MESMA partida usando a sessão persistida
// (relayCode + lobby) e re-sincroniza o estado via snapshot do host.
//
// LIMITE (documentado): migração de host NÃO é suportada (NGO host-authoritative sem
// servidor dedicado). Se o HOST cair, a partida encerra para todos — comportamento
// atual preservado.
//
// Fluxo:
//   1. NetBootstrap dispara ReconnectController.NotifyConnectionLost() (cliente, host vivo).
//   2. Tentativas: rejoin lobby → rejoin Relay → aguarda NGO reconectar → re-enter no
//      snapshot (re-entrega de unidades + estado).
//   3. Se voltou: RaiseReconnected(); senão, após N tentativas, volta ao menu.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PangeaSkirmish
{
    public class ReconnectController : MonoBehaviour
    {
        public static ReconnectController Instance { get; private set; }

        public event Action OnReconnecting;      // começou tentativa
        public event Action OnReconnected;       // voltou à partida
        public event Action OnReconnectFailed;   // desistiu

        // ---- Configuração ---------------------------------------------------
        private const int MaxAttempts = 5;
        private const float DelayBetweenAttempts = 3f;
        private const float ElementRejoinTimeout = 12f;
        private static readonly string[] Scenes = { "MainMenu", "Lobby", "Room", "Battle" };

        private bool _active;
        private bool _rejoining;
        private int _attempts;
        private bool _hostGone;   // lobby sumiu: o anfitrião encerrou a partida — não há o que reconectar

        // ---- Sessão que estamos tentando retomar --------------------------
        private string _relayCode;
        private string _lobbyId;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        /// <summary>
        /// Cliente perdeu a conexão mas o host continua vivo. Grava o ponto de parada e
        /// começa as tentativas de voltar (com pequena espera inicial para a rede acalmar).
        /// </summary>
        public void NotifyConnectionLost()
        {
            if (_active) return;
            if (!RuntimeMultiplayerSession.HasPendingSession) { FailQuietly(); return; }
            _relayCode = RuntimeMultiplayerSession.PendingRelayCode;
            _lobbyId   = RuntimeMultiplayerSession.PendingLobbyId;
            _active    = true;
            _attempts  = 0;
            _hostGone  = false;
            OnReconnecting?.Invoke();
            MpDiag.Log("Reconnect", $"Conexão perdida — iniciando reconexão (relay={_relayCode})");
            StartCoroutine(RetryLoop());
        }

        private void FailQuietly()
        {
            MpDiag.Log("Reconnect", "Sem sessão pendente para reconectar.");
            OnReconnectFailed?.Invoke();
        }

        private System.Collections.IEnumerator RetryLoop()
        {
            yield return new WaitForSecondsRealtime(1.5f);
            while (_active && _attempts < MaxAttempts)
            {
                _attempts++;
                MpDiag.Log("Reconnect", $"Tentativa {_attempts}/{MaxAttempts}...");
                _rejoining = true;
                yield return TryRejoin();
                _rejoining = false;

                if (!_active) yield break;          // conseguiu ou cancelado

                // Lobby sumiu = o anfitrião fechou a sala. Tentar re-join não tem como dar certo
                // (issues #86-#88: 5 tentativas, "lobby not found", jogador preso na batalha morta).
                if (_hostGone)
                {
                    FailTerminal("Lobby não existe mais — o anfitrião encerrou a partida.");
                    yield break;
                }

                // Se NGO já relançou a cena mas ainda não achamos unidades, pode estar
                // aplicando o snapshot em paralelo — espera um pouco antes de desistir.
                if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsClient
                    && NetworkManager.Singleton.IsConnectedClient)
                {
                    MpDiag.Log("Reconnect", "NGO reconectado; aguardando elementos da cena...");
                    yield return new WaitForSecondsRealtime(ElementRejoinTimeout);
                    if (RuntimeMultiplayerSession.IsMultiplayer) { FinishReconnect(); yield break; }
                }

                yield return new WaitForSecondsRealtime(DelayBetweenAttempts);
            }

            FailTerminal("Desistindo da reconexão (tentativas esgotadas).");
        }

        /// <summary>
        /// Fim da linha da reconexão: avisa quem escuta, apaga a sessão pendente e volta ao menu.
        /// Antes só disparava OnReconnectFailed (sem nenhum assinante) e o jogador ficava preso na
        /// batalha morta — issues #86-#88.
        /// </summary>
        private void FailTerminal(string why)
        {
            MpDiag.Log("Reconnect", why);
            _active = false;
            RuntimeMultiplayerSession.ClearPendingSession();
            RuntimeMultiplayerSession.Reset();
            PangeaSkirmish.UI.MainMenuScreen.PendingNotice =
                "A partida foi encerrada e não deu para reconectar. Você voltou ao menu.";
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                NetworkManager.Singleton.Shutdown();
            _ = LobbyService.LeaveAsync();
            OnReconnectFailed?.Invoke();
            ResetState();
            if (Application.CanStreamedLevelBeLoaded("MainMenu"))
                SceneManager.LoadScene("MainMenu");
        }

        private async Task TryRejoin()
        {
            var bootstrap = NetBootstrap.EnsureExists();
            try
            {
                if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                    NetworkManager.Singleton.Shutdown();

                string playerName = RuntimeMultiplayerSession.PlayerName;
                await bootstrap.InitUgsAsync(playerName);

                // Re-join no lobby (mantém o slot ativo no host) e pega relay code fresco.
                string code = _relayCode;
                if (!string.IsNullOrEmpty(_lobbyId))
                {
                    try
                    {
                        var (freshCode, err) = await LobbyService.JoinLobbyByIdAsync(_lobbyId);
                        if (err == null && !string.IsNullOrEmpty(freshCode)) code = freshCode;
                        else
                        {
                            MpDiag.Log("Reconnect", $"Re-join lobby avisou: {err}");
                            // O host cancela/deleta o lobby ao sair. Quando isso acontece, insistir
                            // só prende o jogador numa batalha que não existe mais.
                            if (LobbyGone(err)) { _hostGone = true; return; }
                        }
                    }
                    catch (Exception ex) { MpDiag.Log("Reconnect", $"Re-join lobby falhou: {ex.Message}"); }
                }

                if (string.IsNullOrEmpty(code)) { MpDiag.Log("Reconnect", "Sem relay code — abortando tentativa."); return; }

                await bootstrap.JoinRelayAsync(code);
                MpDiag.Log("Reconnect", "JoinRelayAsync ok — aguardando NGO conexão.");
            }
            catch (Exception ex)
            {
                MpDiag.Log("Reconnect", $"Tentativa falhou: {ex.Message}");
            }
        }

        /// <summary>Erro de lobby que significa "a sala não existe mais" (anfitrião saiu).</summary>
        private static bool LobbyGone(string err)
        {
            if (string.IsNullOrEmpty(err)) return false;
            string e = err.ToLowerInvariant();
            return e.Contains("not found") || e.Contains("does not exist") || e.Contains("não encontrad");
        }

        /// <summary>Volta a marcar a sessão como ativa e pede o snapshot de estado ao host.</summary>
        private void FinishReconnect()
        {
            MpDiag.Log("Reconnect", "Reconexão concluída.");
            _active = false;
            RuntimeMultiplayerSession.IsMultiplayer = true;
            RuntimeMultiplayerSession.IsHost = RuntimeMultiplayerSession.PendingWasHost;
            RuntimeMultiplayerSession.SavePendingSession(_relayCode, _lobbyId, RuntimeMultiplayerSession.PendingWasHost);

            // O host dispara a re-entrega de unidades + snapshot para este cliente recém-chegado.
            // Se a batalha ainda não começou, ele re-ocupa o slot e re-entra na fase atual.
            // Este código roda no CLIENTE — usa ServerRpc (OnClientRejoined é host-only).
            if (RoomManager.Instance != null)
                RoomManager.Instance.RequestRejoinServerRpc(PlacementSync.PlayerKey);

            RaiseReconnected();
        }

        public void RaiseReconnected() => OnReconnected?.Invoke();

        public void ResetState()
        {
            _active = false;
            _rejoining = false;
            _attempts = 0;
            _hostGone = false;
        }

        public static ReconnectController EnsureExists()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("ReconnectController");
            return go.AddComponent<ReconnectController>();
        }
    }
}
