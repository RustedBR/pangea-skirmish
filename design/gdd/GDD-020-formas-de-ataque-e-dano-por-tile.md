# GDD-020 — Formas de ataque, dano por tile e projeção do turno

| Campo | Valor |
|---|---|
| **Status** | Aprovado para implementação (2026-11-12) |
| **Depende de** | GDD-016 (atributos), GDD-018/019 (magias), GDD-017 (reações) |
| **Substitui** | Ataque por tile do `AttackResolver` (linha reta / 1 tile) e dano fixo por acerto |

Legenda: **[CANON]** decidido pelo Marcus. **[PROPOSTA]** número inicial, ajustável no próximo teste.

---

## 1. Toda arma tem forma **[CANON]**

Cada arma define três coisas: **dano por tile**, **alcance** e **forma** (quais tiles o golpe pega).
A forma gira para a direção do golpe.

| Forma | Desenho (`@` = quem ataca, `X` = tiles pegos) |
|---|---|
| Arco 3×1 | `X X X` logo à frente |
| Varredura 3×2 | duas fileiras de 3 à frente |
| Linha N | N tiles em linha reta |
| Quadrado 2×2 | 2×2 no ponto mirado |
| 1 tile | só o tile mirado |

### Tabela inicial **[CANON — aprovada como ponto de partida]**

~~"Total" = contra um alvo 3×3 com a forma inteira dentro dele, antes de atributos.~~ *(2026-12-12: a coluna Total saiu da tabela; o alvo padrão é 4×4, `BattleTypes.cs:103`.)*
*(2026-12-12: valores do `GameTuning.asset` (`weapons`). O dano base é 4 para todas as armas. Não há mais dano por tile fixo por arma: o golpe cheio é arma + STR (corpo a corpo) ou DEX (distância), repartido pelas células da forma (`AttributeStats.DamagePerTile`). As colunas de Total e de dano por tile antigas não batem com o código.)*

| Arma | Forma (`AttackShapeKind`) | Dano base (arma + STR ou DEX, repartido pelas células da forma) | Ticks | `range` no asset |
|---|---|---|---|---|
| Machado | arco (Arc) | 4 | 1 | 0 (corpo a corpo) |
| Machado de Ferro | semicírculo (Semicircle) | 4 | 2 | 0 |
| Espada de Madeira | linha 9 (Line) | 4 | 1 | 0 |
| Espada de Ferro | arco (Arc) | 4 | 1 | 0 |
| Cajado | losango (Diamond) | 4 | 2 | 20 |
| Cetro | quadrado (Square) | 4 | 1 | 20 |
| Varinha (`ApprenticeWand`) | quadrado (Square) | 4 | 1 | 19 |
| Cajado Arcano | losango (Diamond) | 4 | 2 | 21 |
| Arco Curto | quadrado 3×3 (Square) | 4 | 2 | 21 |
| Arco Longo | quadrado 3×3 (Square) | 4 | 3 | 25 |

*(2026-12-12: a coluna `range` é o `WeaponDef.range` do asset, não o alcance final. O alcance real é `baseAttackRange` + `range` + `meleeReachBonus` (só corpo a corpo) + reach do tamanho, mínimo 1 (`BattleTypes.cs:335`).)*

~~Armas de 1 tile ficam viáveis pelo **dano por tile alto** **[CANON]**, não por regra especial.~~ *(2026-12-12: obsoleto. No `GameTuning.asset` (bloco `weapons`) toda arma tem dano 4 e a menor forma tem 9 tiles; nenhuma arma ocupa 1 tile. O "1 tile" só aparece no golpe desarmado (sem arma: `ShapeTiles` = `ShapeCells` = 1, `BattleTypes.cs:339-342`) e em golpes reduzidos por esquiva. A forma `Single` existe (`BattleTypes.cs:620`), mas nenhuma arma do asset a usa.)*

## 2. Dano por tile **[CANON]**

- Uma unidade padrão ocupa 4×4 = 16 tiles (tamanho Médio; `DefaultFootprint` = 4; escala 2 a 7 em `UnitSize.cs`). *(2026-12-12: o texto antigo dizia 3×3.)*
- **Dano = dano por tile × tiles da unidade dentro da forma.**
- Vale para **armas e magias**. Explosão 3×3 em cheio pega 9 tiles; de raspão, 1.
- STR (corpo a corpo) e DEX (distância) aumentam o dano em **1 por ponto**, somado à arma e repartido pelas células da forma (1:1, GDD-028). *(2026-12-12: a porcentagem de +6% por ponto não está no código.)*
- Golpes de arma com área **não acertam aliados**, como as magias de área **[CANON]**.
- Armadura e bloqueio se aplicam ao total, depois de somar os tiles.

## 3. Mira: dois jeitos, dois resultados **[CANON]**

| Jeito | Como | Resultado |
|---|---|---|
| Clique na unidade | a forma centraliza no inimigo sozinha | dano comum |
| Livre, tile a tile | o jogador posiciona a forma | **+15% de acerto**; dano × `freeAimDamageMult`, que é 1 no asset (sem bônus de dano hoje; o texto antigo dizia +25%) |

Intenção: métodos diferentes para problemas diferentes, e espaço para habilidade do jogador.
A mira livre mostra antes quais tiles cada unidade vai perder e o dano previsto.

## 4. Esquiva tira tiles **[CANON]**

- Acerto/esquiva continua rolando uma vez por unidade.
- Se a esquiva funciona, em vez de anular o golpe ela **remove tiles** da unidade dentro da forma,
  em quantidade que **escala com AGI**.
- Código (2026-12-12): fração = AGI × 5% dos tiles (`dodgeFracPerAGI`), teto 80% (`dodgeFracCap`), mínimo 1 tile (`AttackResolver.DodgeTilesFor`). Golpe de 1 tile: a fração vira chance de errar.
- Se sobrarem 0 tiles, é erro. Um golpe de 1 tile não vira erro "sempre": a esquiva vira um sorteio com chance igual à fração (`AttackResolver.cs:249-254`; 2026-12-12: não há arredondamento para zero, e o texto antigo dizia "sempre").

## 5. Projeção do turno **[CANON]**

Tudo ligado enquanto o jogador planeja:

1. **Fantasma no destino:** cópia translúcida do modelo 3D onde a unidade vai parar, virada para o lado certo.
2. **Fantasma a cada parada** do caminho, não só no final.
3. **Alcance a partir do fantasma:** o alcance de ataque é desenhado da posição final planejada.
4. **Movimento e ataque distintos:** movimento preenchido em azul; alcance de ataque só com contorno
   vermelho; os tiles que o golpe vai pegar ficam destacados, com o dano previsto.

## 6. Custo misto das magias físicas **[CANON]** (substitui "sem mistura" do GDD-018)

- Magia Física gasta metade Mana e metade Stamina; o custo total não muda.
- **Stamina = metade arredondada para baixo; a Mana fica com o resto.**

| Magia | Custo | Mana | Stamina |
|---|---|---|---|
| Fúria | 1 | 1 | 0 |
| Pele de pedra | 1 | 1 | 0 |
| Dash (Salto) | 1 | 1 | 0 |
| Teleguiado, Escudo mágico, Esquiva perfeita | 1 | 1 | 0 |

*(2026-12-12: números do código. Custo base 1: a metade arredondada para baixo é 0, então o custo base é só Mana. Os incrementos pagam Stamina. Olho certeiro não é magia; ver GDD-019.)*

Magia Elemental continua só com Mana.

## 7. Defesa da VIT fixa **[CANON]**

- Sai a redução em porcentagem (8% por ponto, até 60%).
- **Cada ponto de VIT tira 1 de dano físico**, descontado **uma vez no total** do golpe,
  depois de somar os tiles. O golpe nunca cai abaixo do dano mínimo (`minDamageFloor`).

## 8. Revisão das reações **[CANON]**

### Golpe de oportunidade
- Dispara contra o inimigo que, **dentro do alcance da arma**, **anda ou começa a conjurar**
  (hoje só contra quem entra no alcance e sai sem atacar). *(2026-12-12: reagir não provoca mais, `RoundManager.cs:2819`.)*
- **No máximo um golpe por inimigo provocador a cada tick.**
- Se várias unidades podem punir o mesmo gatilho, **só a mais rápida (maior DEX) golpeia**.
  Empate: decide a semente da rodada (determinístico no lockstep) **[PROPOSTA]**.

### Confirmação
- O jogador tem **8 segundos** para confirmar uma reação (`reactionChoiceTime`; 2026-12-12). No solo, sem resposta, não reage (`RoundManager.cs:3163-3175`); no multiplayer, idem ("sem reação padrão", `RoundManager.cs:3242`). `defaultReaction` não é lido em nenhum dos dois; só as feras a usam (§8.1).

### Custo e frequência
- Cada reação tem custo próprio e **1 tick** de atraso na fila de quem reage.
- **Limite de uma reação por round (4 ticks) continua no código** (`ResetReactionsForRound`, `Unit.cs:540`); a Stamina é um limite adicional. *(2026-12-12: o texto antigo dizia que o limite tinha saído.)*

### As quatro reações (decididas uma a uma, 2026-11-12)

| Reação | Gatilho | Efeito | Stamina | Ticks |
|---|---|---|---|---|
| **Esquivar** | vai ser atacada (arma ou magia) | esquiva **garantida**, sem rolagem. Contra golpe de arma (forma) ou magia de área: anda 1 + AGI/5 (em sub-tiles ×3) para o lugar que deixa menos do corpo na forma (`RoundManager.cs:2838-2874`, `2983-2986`). Contra magia de alvo único e Impacto do Dash: tira a fração AGI × 5% dos tiles (teto 80%), mínimo 1; golpe de 1 tile vira chance de errar (`SpellResolver.cs:620`, `992`; `AttackResolver.cs:249-254`). *(2026-12-12: o texto dizia que a reação tirava a fração também contra arma.)* | 2 | 1 |
| **Bloquear** | vai ser atacada **por arma** | soma dureza da arma/escudo **+ VIT × 1** à defesa fixa daquele golpe (`blockFlatPerVIT = 1`; 2026-12-12). Se absorver tudo, o atacante é **empurrado forte (3 células)** para longe do bloqueador e **não perde a ação nem o resto da fila**: a ação em andamento recomeça do zero ou a fila anda 1 tick (`Unit.ReactionPushQueue`). **Não bloqueia magia** | 1 | 1 |
| **Contra-atacar** | golpe de oportunidade (anda ou conjura no alcance; reagir não provoca mais, `RoundManager.cs:2819`; um por provocador por tick; só o de maior DEX) | golpe comum da arma, centralizado no provocador; se acertar, **interrompe a ação que provocou** (o passo ou a magia não acontece) | 3 | 1 |
| **Interpor** | **aliado ao alcance do protetor** vai ser atacado | o protetor (alcance: 1 andada + VIT) fica **entre** o atacante e o protegido, encostado no protegido, e leva **todos os tiles do golpe** que pegariam no protegido (o protegido fica com 0 e não defende nem esquiva). Após o golpe conectar, o protegido recua 3 (forte) e, se o golpe encostar no protetor (distância ≤ 1, `RoundManager.cs:2589-2592`), o atacante recua 1 (fraco) para longe do protetor (2026-12-12) | 2 | 1 |

### Removidos
- **Afastar-se** sai do jogo: a Esquivar já faz esse papel (tirar tiles do golpe).
- **Desequilibrar** (bloqueio que absorve tudo e faz o atacante perder o resto da fila) sai do jogo; ver Bloquear (2026-12-12).
- A ideia de postura = reação automática (Manter distância, Proteger etc.) sai; ver §8.1.

### Interpor: quando dispara
Sempre que um **aliado ao alcance do protetor (1 andada + VIT)** é atacado e o protetor tem Stamina (antes: só aliado "em risco" e protetor com mais vida).

## 8.1 Posturas **[CANON]**

Como era (2026-11-12): não havia postura escolhível. A cada gatilho abria um menu de **3 s**; sem clique,
a unidade **não reagia**. Só as feras escolhiam sozinhas (AGI ≥ VIT esquiva, senão bloqueia;
contra-ataque sempre).

Agora a postura é um **bônus de atributo com troca** e **não limita as reações** (qualquer reação em qualquer postura).

| Postura | Bônus | Custo |
|---|---|---|
| Neutra | — | — |
| Agressiva | +2 STR | −1 VIT |
| Defensiva | +2 VIT | −1 AGI |
| Ágil | +2 AGI | −1 STR |
| Focada | +2 DEX | −1 AGI |
| Concentrada | +2 INT | −1 VIT |
| Serena | +2 WIS | −1 STR |

Números no código (2026-12-12): bônus `postureBonus` = 2, penalidade `posturePenalty` = 1.

- Escolhida em cada **ponto de decisão**, de graça, e vale desde o primeiro tick do plano; lembra a última escolha.
- Os atributos alterados mudam tudo que deriva deles enquanto a postura vale (dano, defesa, esquiva, Mana etc.).
- **Recursos máximos mudam com a postura [CANON]:** ao entrar, a postura soma o ganho ao **máximo e ao atual**
  (Serena: Mana; Defensiva: Vida; Stamina pelos atributos do Corpo). Ao trocar, **só o máximo volta**; o atual
  é cortado no novo máximo se passar dele. Ex.: Mana 16/16 na Serena → troca → 13/13; se já tinha gasto até 10/16 → 10/13.
  Assim nunca se perde recurso que estava abaixo do máximo normal.

### Escolher a reação
- A cada gatilho aparece o **menu de 8 s** (`reactionChoiceTime`) com as reações possíveis.
- ~~No plano, o jogador marca uma reação padrão, usada se o tempo esgotar.~~ *(2026-12-12: não implementado para o jogador. Se o tempo acaba, ninguém reage ("sem reação padrão", `RoundManager.cs:3242`). O campo `defaultReaction` (`Unit.cs:451`) é copiado em `PlanDraft`, `PlanWire` e no simulador, e só é lido pelas feras (`BeastReactionPolicy`).)*
- As feras seguem `BeastReactionPolicy` (`AI/BeastReactionPolicy.cs`; ver GDD-005): a fera esperta (aiTier ≥ 1) usa `PickPure` (`BeastReactionPolicy.cs:68-88`); a fera legada (aiTier 0, tutorial) ainda usa a regra de atributo AGI ≥ VIT (`BeastReactionPolicy.cs:106-107`). *(2026-12-12)*

### Clareza na tela
- Antes: aviso de que a reação vai disparar, qual e quanto custa.
- Depois: o que ela evitou (tiles tirados, dano absorvido, golpe de oportunidade causado).

## 9. Barra de ações e intenções **[CANON]**

Problema: o menu das intenções deixa fácil andar e bater, mas esconde Concentrar, Esperar e magia.

- **Barra fixa de ícones** embaixo, acima da barra de ticks, sempre visível quando é a vez de planejar.
  Cada ícone tem tecla; o **hover** mostra nome, custo (ticks e recurso) e explicação.
- Ações: Mover, Atacar, Magia (abre o catálogo), Concentrar, **Respirar**, Esperar, mais as
  intenções prontas (Investir, Golpear e recuar, Recuar).
- **Clique direto no mapa continua como atalho:** inimigo = Investir, chão = andar.
- Ações sem alvo (Concentrar, Respirar, Esperar): **clique = 1 vez na fila; Shift+clique = até encher**
  (até o próximo ponto de decisão ou até o recurso encher).

### Respirar (ação nova) **[CANON]**
Espelho do Concentrar para o Corpo: parado por alguns ticks, recupera Stamina.
Concentrar continua só para Mana. Valores iniciais iguais aos do Concentrar **[PROPOSTA]**.

## 10. Nome do recurso **[CANON]**
"Stamina" passa a se chamar **Stamina** em todo o jogo e nos documentos (substitui a decisão do GDD-018).

## 11. O que muda no código

- `WeaponDef`: forma (tipo + dimensões) e dano por tile no lugar de `damage`.
- `AttackResolver`: um caminho só por forma (substitui "linha reta" e "1 tile"); contagem de tiles
  por unidade; esquiva por AGI; bônus da mira livre.
- `SpellResolver`: dano/cura por tile de unidade dentro da área.
- `PlannedAttack`: guarda se a mira foi livre e a rotação da forma (vai no `PlanWire` do lockstep).
- `PlanningController`: fantasmas 3D, alcance a partir do destino, contorno de ataque e prévia de tiles/dano.
- Ficha da criação de personagem e ajuda das armas: mostrar forma, tiles e dano por tile.

## 12. Notas de implementação (2026-11-12)

Feito:
- **Formas e dano por tile:** `AttackShape` (BattleTypes.cs) com arco, linha, quadrado, semicírculo, losango, cruz e 1 tile (2026-12-12; `BattleTypes.cs:620`, `654-717`), girando em 8 direções.
  `AttributeStats.DamagePerTile` (hoje, 1:1: (dano da arma + atributo) ÷ células da forma; a versão com 6% saiu); `PhysicalDamage` passou a ser o golpe
  centralizado num alvo padrão 4×4 (`CenteredTiles`, `BattleTypes.cs:744-750`; 2026-12-12: o texto antigo dizia 3×3). A tabela aprovada está no `GameTuning.asset`.
- **AttackResolver** reescrito: um caminho só por forma; acerto por alvo; esquiva tira tiles (a reação anda para fora da forma; AGI rola);
  mira livre +15% de acerto (`freeAimHitBonus`) e dano × `freeAimDamageMult` (1 no asset, sem bônus; 2026-12-12: o texto antigo dizia +25%); aliados fora; defesa da VIT uma vez no total; bloqueio que absorve tudo
  desequilibrava o atacante (perdia o resto da fila); **substituído em 2026-12-12**: empurra o atacante 3 células e ele não perde a fila.
- **Magias por tile:** área conta os tiles da unidade no quadrado; alvo único pega o footprint inteiro (`Footprint²`, 16 no padrão 4×4; `SpellResolver.cs:610`; 2026-12-12: o texto antigo dizia 9). Esquivar vale contra magia.
- **Custo misto** (`SpellDef.StaminaPart/ManaPart/CostText`) e **VIT fixa** (`armorPerVIT 1`, `armorPctPerVIT 0`).
  ~~Pele de pedra passou a multiplicar a defesa fixa.~~ *(2026-12-12: superado. A Pele de pedra agora cria uma barreira física de (STR+VIT) × multiplicador (`SpellResolver.cs:756-765`) e ainda tira VIT × multiplicador do golpe (`SpellResolver.cs:815-820`).)*
- **Reações:** custos por reação, 1 por round (`ResetReactionsForRound`), menu de 8 s (`reactionChoiceTime`), Afastar-se
  removido, golpe de oportunidade ao andar/começar a conjurar no alcance (2026-12-12: reagir não provoca mais, `RoundManager.cs:2819`) (um por provocador por tick, só o de
  maior DEX, interrompe se acertar), Interpor (depois, 2026-12-12: protetor leva todos os tiles do golpe; ver §8).
- **Posturas:** `Posture`/`PostureRules`, escolhidas no plano (`plannedPosture`, vão no `PlanWire` com a reação
  padrão) e aplicadas ao comprometer a fila; máximos com a regra de §8.1.
- **Respirar** (`ActionType.Breathe`, fim do enum para não renumerar a rede).
- **Barra de ações** com ícones e teclas 4–0 e `-`, hover com nome, custo e explicação; Shift repete.
- **Projeção:** fantasmas 3D translúcidos (shader `Pangea/LowPolyGhost`) em cada parada, alcance como contorno vermelho
  a partir do destino planejado, andada em azul, formas dos ataques planejados no chão, prévia da forma sob o
  cursor com o dano esperado em cada inimigo.
- **Textos:** descrições das magias com marcadores trocados pelos números reais (`SpellResolver.Describe`),
  rótulos das reações com efeito e custo, estados com explicação curta.

Limites conhecidos:
- A prévia de dano não conta crítico, variação, esquiva nem bloqueio (mostra o dano esperado sem sorte).
- O fantasma é só o corpo, sem a arma na mão.
- A forma do golpe de oportunidade e da IA das feras é a centralizada (as feras não usam mira livre).

## 13. Empurrão e Dash (2026-12-12)

- **Empurrão genérico:** fraco 1, médio 2, forte 3 células; para antes de obstáculo, unidade ou borda.
- **Rajada:** empurra por INT: 2 com INT 0-7, 4 com INT 8-15, 6 com INT 16+; topou em algo, 1 de dano por casa que faltava (2026-12-27). **Explosão:** empurra 3 células para fora do centro. **Jato d'água:** só empurra com o boost Onda.
- **Salto (Dash):** anda em linha reta até 1,5 × MoveStep, em qualquer ângulo (2026-12-13; o empurrão usa a das 8 direções mais próxima); **para antes** de obstáculo ou unidade e nunca pousa em tile ocupado. Se um inimigo bloquear, ele é empurrado 2 células (médio), sem dano; não provoca golpe de oportunidade. Incremento **Impacto** (só Dash; custo 1 por nível, máximo 2 níveis: `Spells.cs:290`, `Spells.cs:309`): dano (STR+AGI) no bloqueador no contato, com a defesa normal de um golpe, antes do empurrão. O dano não escala com o nível: qualquer nível > 0 dispara o mesmo `DashImpact` (`SpellResolver.cs:402-406`, `989-1001`). *(2026-12-12: o texto antigo dizia custo 2.)* (Código 2026-12-12: `SpellResolver.Reach` = `EffectiveMoveStep` × 1,5, mínimo 1.)
- **Efeito de terreno Vento removido:** `TileEffectKind` tem só Fire, Water e ManaOrb. `windTileDurationRounds`, `windPushTiles`, `airProjectilePushTiles` e `wallImpactDamage` não têm mais efeito.
