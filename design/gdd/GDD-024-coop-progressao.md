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

## Modo exploração (2026-12-27)

Pedidos do Marcus no dia: "rework do pós-batalha para ser uma parte em que a fase de planejamento e ação acontecem ao mesmo
tempo, os jogadores podem colocar duas ações e se mexer por aí ao mesmo tempo"; depois, por voz: três modos como no PF2e
(batalha = encounter, exploração, cidade = downtime); "na exploration você vai ter duas ações, mas vai poder castar magia e
ataques como se fosse uma batalha normal; se a ação for mais de três ações, você fica preso"; "mexer no inventário, falar,
abrir o baú, interagir com o ambiente vão ser ações só da exploration"; "durante a exploração também deveria ser possível
descansar e upar, com informação para o jogador de que dá para upar quando descansa".

- Vencida a camada, o grupo **anda livre pelo mapa ao mesmo tempo**, no mesmo mapa contínuo. Sem timer, iniciativa nem Confirmar.
- **Duas ações por jogador**: a que está acontecendo e a próxima. Um clique novo troca a próxima; o botão direito a limpa.
- **1 ação = 1 segundo** (`ExploreRules.ActionSeconds`). Ação que custa **mais de 3 ações prende** o personagem: nada entra na
  fila até ela acabar (`ExploreRules.LockAbove`).
- Ações:
  - **Andar**: um trecho de até o dobro da andada de combate (mínimo 4 casas); destino mais longe, segue sozinho se a fila
    estiver vazia. Velocidade constante (anda; corre acima de `runFromTiles`).
  - **Atacar**: a arma, como na batalha, numa célula; custa `attackTicks` ações.
  - **Magia**: as da batalha, menos Muralha (precisa dos blocos) e Visão arcana (vê a fila inimiga); custa `ticksBase` ações e
    a Mana/Stamina de sempre.
  - Magias e ataques da exploração acertam o mapa (objetos, árvores, pedras) e quem conjura, nunca os outros jogadores.
  - **Abrir o baú**: anda até o lado do baú e abre o inventário na aba do baú. 1 ação.
  - **Mexer no inventário**: 1 ação parado; o inventário abre de lado e o mapa continua clicável.
  - **Falar**: frases prontas sobre o personagem, para todos. 1 ação.
  - **Interagir**: anda até o objeto e o examina (o nome aparece para todos). 1 ação. Interações mais ricas ficam para depois.
  - **Descansar** ("8 horas"): 8 ações parado (prende), vida/Mana/Stamina cheias e a ficha de subir de nível, se houver pontos.
    Uma vez por camada por personagem. A barra avisa "você pode subir de nível: descanse" quando há pontos. As 8 horas do
    relógio passam quando todos os vivos tiverem descansado (sozinho, na hora); veja "Dia e noite na exploração".
- O **descanso do grupo** (votação: cura todos, levanta os caídos e o tempo passa) virou **Acampar**, ao lado de Descer e Recuar.
- O **baú do grupo** aparece no mapa. A votação Preciso/Quero/Passo continua abrindo sozinha no fim da luta.
- Rede: o host é dono da fila de cada um (PlacementSync.Explore). Cada ação começa com um RPC que já traz destino, alvo e custo;
  toda máquina executa a mesma ação, em ordem. Ao descer, cada unidade vai ao destino do último começo recebido.
- Código: `ExploreRules.cs` (regras puras, testes em `ExploreRulesTests`), `RoundManager.Explore.cs`,
  `Net/PlacementSync.Explore.cs`, `BattleHUD.Explore.cs`.
- A música não muda: a exploração segue no estado `FimDeBatalha`.
- Em aberto: dar item só de perto, troca com os dois aceitando, emotes, marcar ponto no mapa, interações com o ambiente além de
  examinar, e o mapa crescer durante a exploração (hoje cresce no começo de cada round e na descida).

## Dia e noite na exploração (2026-12-27)

Pedido do Marcus (por voz): "a gente pode ter um sistema de dia e noite. Que descansar, na verdade, você passa, em teoria,
mais ou menos 8 horas"; "tem que lembrar que isso vai ser algo da Exploration primeiro".

- **Relógio de 24 h** (`DayNight.Hour`) no lugar dos três passos. A partida começa às **10h** (`GameTuning.startHour`).
- O relógio **só anda na exploração**, em tempo real: **24 minutos reais por dia** (`GameTuning.dayRealMinutes`), ou seja,
  uma hora de jogo por minuto. Na batalha ele fica parado.
- **Descanso = 8 horas** (`ExploreRules.RestHours`). **Acampar** (votação do grupo) passa as 8 h na hora. O **Descansar** de cada um
  passa as 8 h quando todos os vivos já descansaram na camada (jogando sozinho, é na hora); o relógio é um só para o grupo.
  Depois de um descanso, o relógio corre na tela até a hora nova em 3 s (`restFastForwardSeconds`).
- Com o começo às 10h, cada descanso sem exploração no meio repete os três passos antigos: 10h dia → 18h entardecer → 2h noite → 10h.
- **Fases** (para as feras e as telas): dia 7h–17h; entardecer 17h–20h; amanhecer 5h–7h (conta como entardecer); noite 20h–5h.
  As feras da próxima camada continuam × 1,15 no entardecer e × 1,30 à noite; a barra avisa isso quando não é dia.
- **Visual (só na exploração por enquanto):** o cenário e as unidades usam shaders sem luz de cena, então o escuro é uma cor que
  multiplica a cor final (`_PangeaNightTint`, `PgDayNight` em PangeaNoise.hlsl), com tom quente no amanhecer e no entardecer e
  azul-escuro à noite; o fundo da câmera e o sol (materiais Lit) acompanham. À noite cada jogador vivo leva uma **luz quente em
  volta** (raio 4,5 casas, `torchRadiusTiles`), até quatro. Ao entrar ou sair da exploração o visual troca em 1,5 s; na batalha
  o cenário fica como sempre foi.
- Rede: o host é dono da hora. Ela vai no RPC de Acampar, de descer e do descanso de todos, e a cada 5 s na exploração
  (`clockSyncSeconds`); as outras máquinas andam o relógio sozinhas entre um aviso e outro. A ressincronia leva o relógio
  (`StateSnapshot.clock`).
- Código: `DayNight.cs` (regras puras, testes em `DayNightTests`), `RoundManager.DayNight.cs`, `Net/PlacementSync.DayNight.cs`.
- Para depois: dia e noite na batalha (visual e regras), efeitos da noite na própria exploração (visão, feras no mundo).
