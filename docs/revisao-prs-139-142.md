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

Mudanças de comportamento:

- Descer e Descansar zeram preparos e efeitos de round.
- Jogador caído ocupa o lugar dele na exploração.
- O Rastro de fogo nasce no centro da explosão, também na batalha.
- `NetProtocol.Version` 13: os dois lados precisam do build novo.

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
- As 8 h do descanso não passam se um jogador caiu (`Net/PlacementSync.DayNight.cs:41`).
- Tutorial ainda ensina "Descansar" como o do grupo (`Tutorial/TutorialScenario.cs:867`).
- GDD-024 (linhas 14 e 32) e GDD-015 (147 e 179) com trechos antigos.
- Barra nova em px fixos e botões pequenos no celular (`BattleHUD.uss:1012`).
- Não conferido: a linha de visada de uma magia é medida até a âncora do alvo, não até o centro dela (`StopCell`).
- Incerto: ação em andamento quando a votação fecha pode valer numa máquina e não em outra (`RoundManager.Explore.cs:92`). Só dá para provar com latência real.

## Anterior a estas PRs, mas grave

Se um jogador cai, a votação de descer / acampar / recuar espera o voto dele para sempre
(`Net/PlacementSync.cs:908`). A votação do baú tem prazo; esta não.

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
