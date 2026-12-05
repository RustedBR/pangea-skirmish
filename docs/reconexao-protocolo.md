# Reconexão por sala — protocolo (2026-12-05)

Decisões: host-authoritative, sem migração de host (se o host cai, a partida acaba). Identidade = `PlayerKey` (`AuthenticationService.PlayerId`).

## Queda de um cliente
1. `RoomManager.ServerOnClientDisconnected` remove o slot e, em batalha, abre uma **vaga** (`DroppedSlot`, prazo `RejoinPolicy.GraceSeconds` = 300 s, relógio UTC do host).
2. O host abre a **votação** (`LockstepBattleSync.HostBeginDropVote`, 20 s) entre os jogadores vivos e conectados: *Esperar voltar* ou *IA assume*. Maioria decide (`RejoinPolicy.Tally`); empate ou ninguém = esperar.
3. Esperar: as unidades do caído ficam com plano vazio (Esperar). IA: a cada round o host chama `BeastAI.Plan` para essas unidades e põe os planos no `RoundPlansWire` (uma única fonte para todos).
4. Fim do prazo: sem IA, as unidades são eliminadas (`EliminateDisconnectedPlayer`); com IA, seguem jogando.

## Volta do jogador
- Menu principal → **Voltar à partida** (`ReconnectController.StartManualResume`) ou lista de salas ("Em partida · Camada N · Round R", "Vagas: Nome m:ss").
- `PlacementSync.HostSyncClient`: chave com vaga válida → **reassume** (remapeia o dono das unidades, desconecta o clientId antigo, `HostDropperReturned` solta a IA no próximo round). Sem vaga em batalha → **espectador**. Fora de batalha → jogador novo.
- A reconexão espera a conexão do Relay (até 20 s) antes de contar a tentativa; entre tentativas mostra "Vaga ocupada, tentando de novo em Xs".

## Lobby (UGS)
`RoomManager.PublishLobbyState` → `LobbyService.RequestMatchStatePublish` (debounce 5 s): chaves `state`, `layer`, `round`, `open` (`LobbyMatchState`). A vaga some do Lobby quando `_dropped` muda.

## Logs
Tag `MpDiag`: `Reconnect`, `RoomManager`, `DropVote`, `Replay`.
