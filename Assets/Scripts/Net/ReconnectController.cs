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
        // 2026-12-05: o Relay segura a vaga de cada tentativa/conexão antiga até expirar ("allocation maximum
        // connected players limit reached"); mais tentativas e pausa maior dão tempo de as vagas liberarem.
        private const int MaxAttempts = 8;
        private const float DelayBetweenAttempts = 6f;
        private const float ElementRejoinTimeout = 4f;
        private const float ConnectWaitTimeout = 20f;
        private const float AttemptTimeout = 45f;       // entrar no lobby e no Relay não tem prazo próprio
        private const float SceneReadyTimeout = 30f;    // conectado, mas a cena da partida ainda carregando (celular, web)
        private static readonly string[] Scenes = { "MainMenu", "Lobby", "Room", "Battle" };

        private bool _active;
        /// <summary>true enquanto tenta voltar à partida: falhas de conexão nesse período não significam 'host caiu'.</summary>
        public static bool IsReconnecting => Instance != null && Instance._active;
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

        /// <summary>
        /// "Voltar à partida" (menu principal): retoma a sessão guardada, mesmo depois de recarregar a página.
        /// Usa o mesmo laço da reconexão automática (lobby → Relay → espera a conexão → pede a reentrada ao host).
        /// </summary>
        public bool StartManualResume()
        {
            if (_active) return false;
            if (!RuntimeMultiplayerSession.CanOfferResume()) return false;
            _relayCode = RuntimeMultiplayerSession.PendingRelayCode;
            _lobbyId   = RuntimeMultiplayerSession.PendingLobbyId;
            _active    = true;
            _attempts  = 0;
            _hostGone  = false;
            OnReconnecting?.Invoke();
            MpDiag.Log("Reconnect", $"Voltar à partida (manual) — relay={_relayCode}");
            StartCoroutine(RetryLoop());
            return true;
        }

        /// <summary>Cancela a retomada manual em andamento (o jogador desistiu no menu). Mantém a sessão guardada.</summary>
        public void CancelResume()
        {
            if (!_active) return;
            _active = false;
            _rejoining = false;
            StatusText = "";
            StopAllCoroutines();
            if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
                NetworkManager.Singleton.Shutdown();
            MpDiag.Log("Reconnect", "Retomada cancelada pelo jogador.");
        }

        public bool IsActive => _active;

        /// <summary>Texto curto do que a reconexão está fazendo (menu "Voltar à partida"). Vazio quando parada.</summary>
        public string StatusText { get; private set; } = "";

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
                StatusText = $"Reconectando… tentativa {_attempts}/{MaxAttempts}";
                _rejoining = true;
                // A corrotina não espera um Task: sem este laço, "a sala acabou" só era lido depois de 20 s e duas tentativas podiam correr juntas.
                var attempt = TryRejoin();
                for (float ran = 0f; _active && !attempt.IsCompleted && ran < AttemptTimeout; ran += Time.unscaledDeltaTime) yield return null;
                _rejoining = false;

                if (!_active) yield break;          // conseguiu ou cancelado

                // Lobby sumiu = o anfitrião fechou a sala. Tentar re-join não tem como dar certo
                // (issues #86-#88: 5 tentativas, "lobby not found", jogador preso na batalha morta).
                if (_hostGone)
                {
                    FailTerminal("Lobby não existe mais — o anfitrião encerrou a partida.");
                    yield break;
                }

                // 2026-12-05: JoinRelayAsync só dispara StartClient(); o WSS do Relay conecta depois. Esperamos a conexão
                // (até ConnectWaitTimeout) em vez de testar na hora e abrir outro join por cima — cada join extra
                // prendia uma vaga do Relay ("allocation maximum connected players limit reached").
                float waited = 0f;
                while (_active && waited < ConnectWaitTimeout && NetworkManager.Singleton != null
                       && !NetworkManager.Singleton.IsConnectedClient)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                if (!_active) yield break;
                if (NetworkManager.Singleton != null && NetworkManager.Singleton.IsConnectedClient)
                {
                    MpDiag.Log("Reconnect", "NGO reconectado; aguardando elementos da cena...");
                    yield return new WaitForSecondsRealtime(ElementRejoinTimeout);
                    // A cena da partida carrega depois da conexão. Sem o RoomManager o pedido de reentrada não saía, e a volta era dada como concluída.
                    for (float w = 0f; _active && w < SceneReadyTimeout && RoomManager.Instance == null
                         && NetworkManager.Singleton != null && NetworkManager.Singleton.IsConnectedClient; w += Time.unscaledDeltaTime) yield return null;
                    if (!_active) yield break;
                    if (RoomManager.Instance != null && NetworkManager.Singleton != null && NetworkManager.Singleton.IsConnectedClient) { FinishReconnect(); yield break; }
                }

                // A vaga do Relay do cliente que caiu pode demorar a liberar: avisa e conta até a próxima tentativa.
                MpDiag.Log("Reconnect", $"Tentativa {_attempts} não conectou; nova em {DelayBetweenAttempts:0}s (vaga do Relay pode estar ocupada).");
                for (float w = DelayBetweenAttempts; w > 0f && _active; w -= 1f)
                {
                    StatusText = $"Vaga ocupada, tentando de novo em {Mathf.CeilToInt(w)}s (tentativa {_attempts}/{MaxAttempts})";
                    yield return new WaitForSecondsRealtime(1f);
                }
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
                var nm0 = NetworkManager.Singleton;
                if (nm0 != null && nm0.IsConnectedClient) return;   // já voltou: não derruba a conexão boa
                if (nm0 != null && nm0.IsListening)
                {
                    nm0.Shutdown();
                    float sd = 0f;
                    while (nm0 != null && nm0.ShutdownInProgress && sd < 5f) { await Task.Yield(); sd += Time.unscaledDeltaTime; }
                }

                // Queda dentro da batalha: o cliente continua na cena e o NGO não religa o jogo sozinho.
                // Leva ao menu, como o "Voltar à partida" manual, e refaz a entrada a partir de lá.
                if (Application.CanStreamedLevelBeLoaded("MainMenu") && SceneManager.GetActiveScene().name != "MainMenu")
                {
                    MpDiag.Log("Reconnect", "Levando ao menu antes de religar a partida.");
                    SceneManager.LoadScene("MainMenu");
                    await Task.Yield();
                }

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

                if (!_active) return;   // cancelado enquanto entrava no lobby: não deixa uma conexão órfã na sala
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
            _active = false; StatusText = "";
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
