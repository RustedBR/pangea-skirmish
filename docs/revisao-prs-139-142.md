# Revisão das PRs #139, #141 e #142 (2026-12-27)

Código revisado: `origin/master` em 1b39814, comparado com e2475eb (antes das três PRs).
As linhas citadas são do `origin/master`. A #141 é só documentação.

## Situação (2026-12-27)

- Os 10 itens de "Corrigir primeiro" foram corrigidos na `rusted`, sobre o master 1b39814.
- O baú ganhou modelo novo, virado para a tela, que escurece à noite.
- "Reconectar no meio de uma andada" (em "Menores") também foi corrigido.
- Duas revisões sobre as correções acharam pontas, já corrigidas: Dash clicado na borda parava antes; Dash passava do
  lugar reservado se um objeto da reta caísse no meio; Rastro de fogo fora do centro da explosão; ressincronizar na
  exploração podia perder a cura do Descansar ou a magia em andamento; objeto queimado voltava para quem reconectava;
  o pedido de estado sumia se o grupo descesse na hora.
- Testes depois das correções: EditMode 1561 de 1562 (1 pulado); PlayMode 68 de 77, as mesmas falhas de antes;
  shaders 56 de 56; testes de partida 22 de 23 (só a lista de magias no celular). Compila no editor sem erro.
- Testes novos no repositório: `Assets/Tests/EditMode/ExploreFixTests.cs`.

Em seguida, no mesmo dia: a votação de descida e as horas do descanso deixaram de esperar por quem caiu (ver "Anterior a
estas PRs").

Mudanças de comportamento:

- Descer e Descansar zeram preparos e efeitos de round.
- Jogador caído ocupa o lugar dele na exploração.
- O Rastro de fogo nasce no centro da explosão, também na batalha.
- Quem caiu não vota nem segura a votação, e o voto que já tinha dado sai. Voltando antes da decisão, vota de novo.
- O grupo acampa uma vez por camada também no anfitrião; voto atrasado ou de outra camada é recusado.
- Montagem do time: quem cai sem ter posicionado é esperado por 60 s (`RejoinPolicy.PlacementSeconds`); depois a partida
  segue sem ele. Quem entra sem personagem, ou volta depois do prazo, só assiste.
- Uma queda leva o cliente ao menu, e a reconexão continua sozinha de lá (Marcus, 2026-12-27).
- `NetProtocol.Version` 15: os dois lados precisam do build novo.

Todo o resto deste relatório, fora os itens citados acima, continua aberto. As tabelas abaixo descrevem o master como estava.

## O que passou

- Compilação na Unity 6000.6.6f1: sem erros.
- EditMode: 1548 de 1549 passam, 1 pulado.
- PlayMode: 68 de 77. As 7 falhas e o 1 inconclusivo acontecem igual antes das PRs (rodados em e2475eb).
- Shaders: 56 variantes compiladas (WebGL e Vulkan), nenhuma falha.
- Deploy WebGL do master: concluído.
- Fluxo completo da exploração (andar, atacar, 19 magias, baú, inventário, falar, descansar, acampar, descer até a camada 3): sem exceção.

## Corrigir primeiro

| # | Problema | Onde | Correção | Como foi conferido |
|---|---|---|---|---|
| 1 | Depois de Reiniciar / Jogar de novo, "Descer para a camada 2" trava para sempre, se a partida anterior foi além da camada 1 | `Net/PlacementSync.cs:1128` | Zerar `_continuedLayer` e `_encounter` no `OnGridReady` (linha 172) | Reproduzido |
| 2 | `NetProtocol.Version` continua 12, com RPCs novas e assinaturas trocadas: build antigo entra em sala nova | `Net/NetProtocol.cs:24` | Subir para 13 | Leitura |
| 3 | Magia mirada na exploração cai meio corpo ao lado do clique (2 casas num corpo Medium): num toco, HP 18 → 18; corrigindo a célula, 18 → 15 | `RoundManager.Explore.cs:353` | Mandar a célula menos meio corpo, como `AimSpellAtObject` | Reproduzido |
| 4 | "Interagir" nunca funciona: exige nome de objeto na grade, e a floresta gerada só tem props (0 casas com nome, 159 props) | `Net/PlacementSync.Explore.cs:266` | Reconhecer props (`PropAt`) | Reproduzido |
| 5 | "Acampar" teleporta o grupo de volta ao ponto da descida anterior | `Net/PlacementSync.cs:1021` | No mapa contínuo, `spawnAnchor = anchor` antes de curar | Reproduzido |
| 6 | Dash / Passo do vento como última ação é desfeito ao descer (o recurso é gasto) | `Net/PlacementSync.Explore.cs:185` | Calcular o pouso no host e pôr em `step.Dest` | Reproduzido |
| 7 | Fúria, Pele de pedra, escudos e esquiva lançados na exploração entram na camada seguinte, mesmo depois de descansar | `Unit.cs:1971` | Zerar preparos e efeitos de round na descida | Reproduzido |
| 8 | Ressincronizar ou reconectar na exploração deixa o boneco sem agir até a descida | `RoundManager.Resync.cs:135` | Limpar `_exploreWalkers`, `_exploreRuns` e `_myCurrent` no `CutLocalAction` | Reproduzido num processo só (não com duas máquinas) |
| 9 | Quem reconecta depois de o mapa crescer replanta a faixa sem saber o que já caiu: objetos diferentes, e Ressincronizar não conserta (vale na batalha) | `Net/BattleSnapshot.cs:389`, `MapExpansion.cs:246` | Plantio independente do estado, ou mandar os props do anfitrião no estado | Leitura + simulação fora da Unity |
| 10 | Lava, lama, vapor e areia desenhados 18 casas ao lado quando o mapa cresce à esquerda ou embaixo (vale na batalha) | `MapExpansion.cs:307` | Reprender os visuais das zonas junto com as células | Reproduzido |

## Visíveis na tela

| Problema | Onde | Como foi conferido |
|---|---|---|
| Lista de MAGIA ilegível no celular (20 botões esmagados, fim cortado) | `RoundManager.Explore.cs:434` | Reproduzido |
| Barra de ticks da batalha aparece por trás da barra da exploração | barra da exploração | Captura |
| Baú não escurece à noite e sai chapado (usa URP/Lit; usar `Pangea/LowPoly`) | `RoundManager.Explore.cs:607` | Captura |
| Esc / Voltar cancela a mira e abre o menu junto | `SandboxLauncher.cs:305` | Leitura |
| Barra refeita a cada 15 quadros durante ações paradas: perde cliques | `RoundManager.Explore.cs:321` | Leitura |
| Dash na exploração teleporta sem animação nem som (não chama `PlayDash`) | `RoundManager.Explore.cs:270` | Leitura |
| Voto de "Acampar" aparece como "Descansar" | `RoundManager.cs:1709` | Leitura |
| Hora na linha de voto e no botão Acampar fica parada | `RoundManager.Explore.cs:553` | Leitura |
| Retrato 3D da ficha escurece com a noite | `CharacterPreview3D.cs:233` | Leitura |

## Menores

- Bálsamo num aliado gasta Mana e não cura (`RoundManager.Explore.cs:254`).
- Dash e Passo do vento terminam em cima de aliado ou do baú (mesma linha).
- Cache de terreno da IA não invalida quando o mapa desliza (`AI/SoldierAI.cs:26`; somar `MapBuildVersion` à chave).
- Área cortada não volta igual, ao contrário do que a PR diz; a arena original também pode ser cortada (`MapExpansion.cs:278`).
- Reconectar no meio de uma andada deixa posição intermediária (`Net/PlacementSync.Explore.cs:101`).
- Tutorial ainda ensina "Descansar" como o do grupo (`Tutorial/TutorialScenario.cs:867`).
- GDD-024 (linhas 14 e 32) e GDD-015 (147 e 179) com trechos antigos.
- Barra nova em px fixos e botões pequenos no celular (`BattleHUD.uss:1012`).
- Não conferido: a linha de visada de uma magia é medida até a âncora do alvo, não até o centro dela (`StopCell`).
- Incerto: ação em andamento quando a votação fecha pode valer numa máquina e não em outra (`RoundManager.Explore.cs:92`). Só dá para provar com latência real.

## Anterior a estas PRs, mas grave

Corrigido em 2026-12-27: se um jogador caía, a votação de descer / acampar / recuar esperava o voto dele para sempre, e as
8 h do descanso não passavam. Testes: `ExploreFixTests.DescentVote_WaitsForEveryonePresent_AndTheMajorityDecides` no
repositório e `ZzVotoTests.cs` na cópia de teste (queda antes, durante e depois do voto, volta, acampamento).

### Montagem do time e reconexão (corrigido em 2026-12-27)

- Quem cai sem ter posicionado não trava mais a partida: ela espera 60 s e segue. Voltando antes, ele posiciona com o
  mesmo nome, time e personagem, também se caiu enquanto a cena carregava.
- Quem posicionou e caiu antes de a batalha começar abre a votação (esperar ou IA) assim que ela começa.
- Clique recusado pelo anfitrião (lugar ocupado, por exemplo) avisa o motivo e libera outro clique. Antes o jogador ficava preso.
- "Jogar de novo" depois de alguém ter voltado: o personagem acompanha a pessoa, e ele consegue posicionar.
- Reconexão automática: passa pelo menu, espera a cena da partida carregar antes de pedir a reentrada, e cancelar não deixa
  uma conexão solta na sala.
- Testes: `ZzPosicionamentoTests.cs` na cópia de teste (P1 a P9). A reconexão em si só foi conferida por leitura: precisa de
  duas máquinas.

### Outras pontas com queda (achadas lendo o código; não reproduzidas nem corrigidas)

- Nos outros clientes, as unidades de quem voltou continuam com o dono antigo (`RemapOwner` só roda no anfitrião).
- As rolagens abertas do baú não são reenviadas a quem volta.
- "Jogar de novo" não devolve o lugar a quem virou espectador.
- Só atrasam: cair sendo o último que faltava no planejamento gasta o relógio inteiro, e a janela de reação de quem caiu
  gasta o tempo todo.

## Teleguiado com magias (corrigido em 2026-12-27)

- Com uma carga, a magia que errava porque o alvo saiu do alcance gastava o Teleguiado e não oferecia refazer.
- Sem clique (fera, ou tempo esgotado), o re-lançamento ia para a célula (0,0). Agora volta no alvo.
- No re-lançamento, a área saía 2 casas fora do cursor.
- Clicando no chão entre um aliado e um inimigo colados, a magia de dano podia travar no aliado e se perder.
- Com Eco, o re-lançamento que errava gastava a carga seguinte; e a magia esquivada, mirada no chão, não gastava nenhuma.
- A prévia mostrava como teleguiadas magias que já não teriam carga.
- Testes: `Assets/Tests/EditMode/HomingSpellTests.cs`.
- Magia mirada no chão também contorna cobertura e gasta a carga, como a flecha (Marcus, 2026-12-28). Mirada num objeto, ela bate nele e a carga fica.
- Aberto: a fera com pouca Stamina recusa refazer, embora seja de graça (`AI/BeastReactionPolicy.cs:60`).

## Exploração: barra nova, "node" e aperto de mão (2026-12-28)

- A barra usa a doca da batalha: seis ações (teclas 1 a 6), fila "Agora / Depois", voto do grupo e Avançar / Acampar / Recuar.
  Resolve daqui: barra de ticks por trás, barra refeita que perdia cliques, "Acampar" como "Descansar" no voto, relógio parado,
  barra em px e botões pequenos no celular.
- Os textos na tela falam em "node" e "avançar para o próximo node", e não mais em camada e descer.
- Interagir: baú (abre o do grupo), outro jogador (estende a mão; se ele também interagir, os dois apertam) e objetos do mapa.
  A mão espera 10 s e se recolhe se um dos dois fizer outra coisa. Pose em `UnitModel3D.Greet.cs`, regra em `PlacementSync.Explore.cs`.

## Duas máquinas de verdade (2026-12-28)

Duas Unitys ligadas pela rede local, cada uma no seu processo. `TwoMachinesHostTests` / `TwoMachinesClientTests` (no repositório) e
`ZzDuasHostTests` / `ZzDuasClientTests` (na cópia de teste) passam: queda e volta na montagem, na luta e no node 2; aperto de mão; magia com
incremento; pegar do baú; troca de node. O estado das duas é comparado em cada ponto.

- Achado e corrigido: quem voltava na montagem do time ficava sem área de entrada, porque o mapa ficava pronto antes da lista de jogadores.
- Fora do alcance deste teste: internet (lobby e Relay), a volta automática pelo menu, web e celular. Isso fica para jogadores reais.

## Baú e inventário na exploração (2026-12-28)

- O baú do grupo tem tela própria (`BattleHUD.Chest.cs`): baú de um lado, mochila do outro, com pegar, usar e largar em cada linha. Só abre no baú do mapa.
- O inventário ficou só com o que é do jogador; o voto mora na barra de baixo.

## Mapa na troca de node (2026-12-28)

- Ao avançar, a planta inteira do node seguinte (Covil, Portão, Ilhas...) encaixa na borda mais perto do grupo, com uma trilha de 7 casas aberta
  até ela (`MapExpansion.Dock.cs`). Antes o mapa crescia em faixas de mata fechada e a luta caía no meio das árvores.
- O mapa antigo fica ao lado e o que está longe do grupo é cortado: nunca passa de três plantas de tamanho.
- A mata que nasce na borda durante a luta tem a mesma quantidade de árvores de uma planta (eram mais que o dobro).
- O encaixe vai em `GridManager.Growths`, então quem reconecta refaz igual.

## Magia e recompensas da exploração (2026-12-28)

- Magia: a gaveta, os incrementos, a área de alcance e a prévia do combate (`PlanningController.Explore.cs`). A lista antiga saiu, e com ela os
  botões fora da tela no celular. Muralha e Visão arcana continuam fora da exploração.
- A cura vale em outro jogador. As outras magias não acertam companheiros, menos o preparo com Compartilhar.
- As recompensas do node caem direto no baú do grupo, sem a votação Preciso / Quero / Passo. Quem pegar primeiro leva; atributo e efeito
  imediato se aplicam em quem usar.

## Sandbox com modos e unidades (2026-12-28)

- O Sandbox agora abre uma partida de verdade só na máquina do jogador, sem internet (`SandboxMatch.cs`, `NetBootstrap.HostSolo`): mesmas
  regras, IA e exploração do jogo. Modos: Treino livre, Coop, Times, Todos contra todos. Sem XP nem moedas.
- Até 10 feras ou heróis da IA, inimigos ou aliados, com força de 1 a 5. Entram no próximo planejamento e continuam ao trocar de modo.
- No Coop, "Vencer e ir para a exploração". Aliados da IA não seguem para o node seguinte.
- Os cenários de depuração do editor continuam na sala antiga.

## Para decidir

"Descansar" individual enche Vida, Mana e Stamina em 8 s. Com isso, a cura parcial ao descer
perde o sentido, e "Acampar" só serve para levantar caídos. É o que o GDD-024 descreve.

## Não coberto

- Duas máquinas de verdade (toda a reprodução foi com um anfitrião só).
- Toque num celular de verdade e FPS no WebGL ao crescer o mapa.
- A #138 e anteriores ficaram fora desta revisão.

## Testes de reprodução

`~/Aplicativos/pangea-copia-teste/Assets/Tests/PlayMode/ZzExploracaoTests.cs` (fora do repositório).
Os testes dos itens 1, 3 a 8 e 10, e o da lista de magias no celular, falham enquanto o defeito existir. Hoje só o da lista falha.
