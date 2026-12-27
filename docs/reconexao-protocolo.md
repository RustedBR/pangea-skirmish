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

## Ressincronizar com o anfitrião (2026-12-27)
Botão no menu do Esc de uma partida em rede. Quem aperta recebe o estado inteiro do anfitrião; o anfitrião, se apertar, manda o dele para todos.

- **O que vai:** `Net/BattleSnapshot.cs` leva tudo o que a regra lê entre um round e outro (vida, efeitos com o tempo de cada um, fila que atravessou o round, zonas, blocos da Muralha, terreno e objetos quebrados, equipamento, mochila). A mesma fotografia serve para a correção automática do hash e para a reconexão. Criou um campo de regra no `Unit`, na fila ou na zona? Leve em `From` e `ApplyTo`: o `BattleSnapshotTests` falha se esquecer.
- **Quando vai:** só com o anfitrião planejando ou com o round resolvido (`ResyncRules.Ready`). Pedido no meio do round espera ele acabar, e quem espera não segura os outros: o hash dele não conta para fechar o round.
- **O que acontece com o plano** (`ResyncRules.Decide`): quem planejava continua com o plano na tela; quem já tinha confirmado continua confirmado; quem estava travado ou em outro round corta tudo e entra no planejamento do anfitrião. Plano confirmado que o anfitrião não recebeu vai de novo.
- **Camada vencida:** o estado também sai nessa hora, inclusive para quem voltou de uma queda, porque a votação da descida espera o voto dele. A tela aberta (baú, inventário, DESCANSO) continua; a recompensa sai uma vez por camada.
- **Limites:** um pedido a cada poucos segundos. Os avisos na tela dizem se havia diferença ("Ressincronizado: 2 diferenças corrigidas") ou não ("Você já estava igual ao anfitrião"), e o registro lista cada campo diferente.
- **Teste com duas Unitys:** `TwoMachinesHostTests` (PlayMode, uma cópia do projeto) e `TwoMachinesClientTests` (EditMode, outra cópia), ligados pela variável `PANGEA_DUAS_MAQUINAS`, que aponta para uma pasta vazia. Sem ela, os dois são ignorados.

## Lobby (UGS)
`RoomManager.PublishLobbyState` → `LobbyService.RequestMatchStatePublish` (debounce 5 s): chaves `state`, `layer`, `round`, `open` (`LobbyMatchState`). A vaga some do Lobby quando `_dropped` muda.

## Logs
Tag `MpDiag`: `Reconnect`, `RoomManager`, `DropVote`, `Replay`.
