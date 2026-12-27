# GDD-024 — Coop: progressão, descanso, dia/noite e loot

Frente 3 do backlog (2026-11-14). Expande o GDD-015 (Coop) e o GDD-021 (equipamentos).

## Decisões do Marcus

| Tema | Decisão |
|---|---|
| Modo principal | Só o padrão: a sala abre com o Coop selecionado. |
| Personagem novo | **15 pontos** de atributo (eram 30). Todos ficam mais fracos, feras inclusive. |
| Nível | Cada nível dá **+5 pontos** para distribuir. XP fica salvo no personagem. |
| Curva | Linear, não exponencial: o custo do nível cresce, e as recompensas crescem com a camada no mesmo passo. |
| Feras | Acompanham os pontos médios do grupo (não mais o orçamento fixo de 30). |
| Descanso | 3ª opção entre camadas: cura e reanima tudo, mas o tempo avança (dia → entardecer → noite → dia). À noite as feras são mais fortes e o mapa escurece. |
| Dinheiro | Vem de feras abatidas e de vender itens. |
| Loja | Troca dinheiro por XP. |
| Loot | Feras têm pequena chance de deixar item; baú no fim da camada; no fim da camada o grupo vê todos os itens do grupo e pode trocar, vender ou pegar. |

## Números (proposta inicial)

| Item | Valor |
|---|---|
| Pontos no nível N | 15 + 5 × (N − 1) — nível 4 = os 30 de antes |
| XP para passar do nível N | 20 × N |
| XP por fera abatida (para cada personagem do grupo) | 5 × camada |
| XP por camada vencida | 15 × camada |
| Dinheiro por fera abatida (para cada personagem) | 3 × camada |
| Loja | 2 moedas → 1 XP |
| Feras: orçamento | pontos médios do grupo × (fração do tuning + 10% por camada) |
| Feras: entardecer / noite | orçamento × 1,15 / × 1,30 |
| Descer (sem descanso) | cura 30% da vida, 50% da Mana, reanima com 25% (como hoje) |
| Descansar | cura 100%, Mana 100%, reanima com 100%; o tempo avança um passo |
| Drop de fera | 8% de chance de item da raridade da camada |
| Baú | 1 item por personagem + 1, raridade da camada |
| Venda | comum 5, raro 12, épico 25 moedas |

Recompensas por camada crescem linearmente (5 × camada), e o custo do nível também (20 × N):
o ritmo de níveis por camada fica estável.

Personagens antigos (30 pontos) migram para o nível em que os pontos cabem (30 → nível 4).
Os pontos de um nível novo se distribuem na tela do personagem; o personagem só entra
numa sala com todos os pontos gastos.

## Etapas

1. **Etapa A (este PR):** pontos 15 + 5/nível, XP e dinheiro salvos no personagem/perfil,
   recompensas no Coop, feras pelo grupo, descanso com dia/noite, loja de XP no perfil.
2. **Etapa B (feita):** drops das feras, baú, tela ITENS DO GRUPO entre as cartas e a decisão
   de descer. Pegar equipa e devolve o item antigo ao baú (é assim que o grupo troca); Deixar
   tira um item seu para outro pegar; Vender paga a quem vendeu. O host guarda o baú oficial
   e valida cada pedido (`PlacementSync.Loot*ServerRpc`); itens valem durante a descida, como as cartas.

## Ajustes de 2026-11-14

- **Descanso separado da descida:** "Descansar" (uma vez por camada vencida) cura tudo, passa o
  tempo e abre a ficha DESCANSO, onde cada um soma os pontos de nível — na unidade (vale já na
  próxima camada, sincronizado pelo host) e no personagem do perfil. Depois o host escolhe Descer ou Recuar.
- **Personagem acima do nível 2 não é mais editado:** só ganha pontos. Arma, itens, aparência, nome
  e pontos já gastos ficam (`PlayerProfile.WhyEditBlocked`, conferido também ao salvar).

## Pós-batalha em tempo real (2026-12-27)

Pedido do Marcus: "rework do pós-batalha para ser uma parte em que a fase de planejamento e ação acontecem ao mesmo tempo,
os jogadores podem colocar duas ações e se mexer por aí ao mesmo tempo". Um dos três itens para sair do alpha.

- Vencida a camada, o grupo **anda livre pelo mapa ao mesmo tempo**. Não há timer, iniciativa nem "Confirmar".
- **Duas ações por jogador**: a que está acontecendo e a próxima. Enquanto a primeira roda, o jogador já escolhe a segunda;
  um clique novo troca a segunda; o botão direito (ou "Limpar a próxima") a apaga. A ação em curso termina sozinha.
- Ações: **Andar** (clique no chão) e **Abrir o baú** (clique no baú; anda até o lado dele e abre o inventário na aba do baú).
- Uma ação de andar é um **trecho** de até o dobro da andada de combate (mínimo 4 casas). Destino mais longe: o personagem
  continua sozinho no trecho seguinte, a menos que o jogador tenha posto outra ação na fila.
- Velocidade constante (anda; corre acima de `runFromTiles` casas), sem o teto de tempo da fase de ação.
- Os corpos se atravessam no caminho, mas ninguém para em cima de outro jogador nem do baú (o host acha o lugar livre mais perto).
- O **baú do grupo** aparece no mapa perto do grupo. A votação Preciso/Quero/Passo continua abrindo sozinha no fim da luta;
  depois dela, o inventário abre pela barra, pela tecla **I** ou chegando ao baú, e fecha com "Voltar ao mapa".
- A **votação de descer/descansar/recuar** fica numa barra no pé da tela (e no rodapé do inventário, como antes).
- Rede: o host é dono da fila de cada um (PlacementSync.Explore). Cada ação começa com um RPC que já traz o destino; toda
  máquina anda a unidade até ele, na ordem de chegada, então todos terminam no mesmo lugar. Sem lockstep nesta parte.
- Código: `ExploreRules.cs` (regras puras, testes em `ExploreRulesTests`), `RoundManager.Explore.cs`,
  `Net/PlacementSync.Explore.cs`, `BattleHUD.Explore.cs`.
- A música não muda: o pós-batalha segue no estado `FimDeBatalha` que o fim da luta já liga.
