# GDD-016: Atributos e Intenções de Planejamento

| Campo | Valor |
|-------|-------|
| **Status** | Aprovado (2026-11-10) — em implementação |
| **Substitui** | Fórmulas de atributo do GDD-002; menus de planejamento (Ações > Mover/Atacar) do GDD-008 |
| **Depende de** | GDD-013 (Corpo/Mente, Stamina/Mana), GDD-014 (ticks) |

> **[CANON]** = decidido pelo Marcus. **[PROPOSTA]** = regra ou número sugerido, a confirmar.

---

# Parte 1 — Atributos

## 1. Estrutura **[CANON]**

Quatro atributos do **Corpo** (STR, VIT, AGI, DEX), que alimentam a **Stamina**, e dois da **Mente** (INT, WIS), que alimentam a **Mana**.

| Corpo (Stamina) | Mente (Mana) |
|---|---|
| **STR** — força do golpe | **INT** — potência da magia |
| **VIT** — vida e resistência | **WIS** — reserva e defesa mental |
| **AGI** — esquiva, alcance da andada, iniciativa | |
| **DEX** — precisão e rapidez das ações (inclusive conjurar) | |

## 2. O que cada atributo faz

| Atributo | Efeito | Origem |
|---|---|---|
| **STR** | Dano físico: +1 por ponto, somado ao dano da arma (1:1). O golpe cheio é repartido pelas células da forma (`AttributeStats.DamagePerTile`) | código 2026-12-12 |
| **STR** | Stamina máxima: +1 por ponto (`staminaPerBodyPoint` = 1) | código 2026-12-12 |
| **VIT** | Vida: 1 + VIT × 3 no tamanho Médio (×1 a ×6 pelo tamanho, `UnitSize.Table`). Armadura: −1 de dano por ponto (`armorPerVIT` = 1; a % está desligada, `armorPctPerVIT` = 0) | código 2026-12-12 |
| **VIT** | Defesa do Bloquear: dureza da arma/escudo + VIT × 1 (fixa, não bloqueia magia) *(2026-12-12; antes era % por ponto)* | **[CANON]** |
| **VIT** | Stamina máxima: +1 por ponto (igual ao STR) | código 2026-12-12 |
| **AGI** | Esquiva: 1% por ponto × multiplicador de tamanho (Médio ×1), menos peso. Quando a esquiva natural sai, tira AGI × 5% dos tiles do golpe, teto 80% (`dodgeFracPerAGI`, `dodgeFracCap`, `GameTuning.cs:73-74`; `AttackResolver.cs:242-254`). Reação Esquivar contra arma: a unidade anda (1 + AGI/`dodgeAgiPerMoveTile`) × 3 sub-tiles para fora da forma (`RoundManager.cs:2983-2986`; `dodgeReactTiles` zera quando há forma, `RoundManager.cs:2868`). Contra magia de alvo único, o Esquivar tira AGI × 5% dos tiles (`SpellResolver.cs:620`) *(2026-12-12: antes dizia que a reação sempre tirava a fração)* | código 2026-12-12 |
| **AGI** | Tiles por andada: `moveTilesBase` (12) + AGI × 1, teto `maxTilesPerMove` (24), menos peso; Encharcado −1 | código 2026-12-12 (`BattleTypes.cs`, MoveStep) |
| **AGI** | Iniciativa: d20 + AGI + DEX | **[CANON]** como hoje |
| **DEX** | Acerto: base 90% + 1% por ponto. Crítico: +2% por ponto. Dano extra do Mirar: DEX × 1 (`aimDexMultiplier`) | código 2026-12-12 |
| **DEX** | **Rapidez:** −1 tick a cada 10 de DEX (mínimo 1) em magias, Concentrar e Respirar (`TickRules.DexShortened`). Ataque e andar não mudam: o ataque tem ticks fixos pela arma (§2.1) | código 2026-12-12 |
| **DEX** | Iniciativa (junto com a AGI) | **[CANON]** como hoje |
| **DEX** | Stamina máxima: mesmo ganho por ponto de STR e VIT (é atributo do Corpo) | **[CANON]** 2026-11-12 |
| **INT** | Potência da magia: POT = INT × `spellPotPerINT` (`SpellResolver.cs:253`) | código 2026-12-12 (antes: "espera a magia nova") |
| **WIS** | Mana máxima: 1 + WIS × `manaPerWIS` × fator de tamanho (Médio ×2) (`BattleTypes.cs:120`); resistência mágica: `magicResistBase` + WIS × `magicResistPerWIS` (`BattleTypes.cs:227`). A Mana não regenera sozinha (ver §3) | código 2026-12-12 (antes: "espera a magia nova") |

**O que muda em relação a hoje:**

- A rapidez das ações **passa da AGI para a DEX**. Um mago com DEX alta conjura mais rápido que um sem. **[CANON]**
- A DEX **deixa de dar pontos de ação bônus** (a Stamina assume esse papel).
- O teto fixo de 4 tiles por andada vira a fórmula da AGI.

### 2.1 Duração das ações **[CANON + PROPOSTA]**

**[CANON]** A DEX encurta magias, Concentrar e Respirar: `ticks = max(1, base − floor(DEX / dexPointsPerTick))`, com `dexPointsPerTick` = 10 (`TickRules.DexShortened`). *(2026-12-12: a fórmula `base × 10 / (10 + DEX)` não existe no código.)* Ataque: ticks fixos pela arma (1 mão = 1; 2 mãos = mínimo 2; Arco Longo 3); golpe poderoso +1 (`ticksPowerStrikeExtra`); desarmado 2 (`ticksUnarmed`). Andar e Esperar não mudam com a DEX (o alcance da andada é da AGI).

**[PROPOSTA]** O **peso da arma** define a base do ataque:

| Ação | Ticks base | Com DEX 5 | Com DEX 10 |
|---|---|---|---|
| Andar | 1 | 1 | 1 |
| Atacar com arma leve (adaga, arco curto) | 1 | 1 | 1 |
| Atacar com arma média (espada, cajado) | 2 | 1 | 1 |
| Atacar com arma pesada (machado, arco longo) | 3 | 2 | 2 |
| Golpe poderoso | +1 sobre a base da arma | | |
| Concentrar | 2 | 1 | 1 |
| Conjurar magia (quando existir) | pela magia | | |

Arma leve bate mais vezes, pesada bate mais forte, e a DEX aproxima as pesadas das leves.

*(2026-12-12: a tabela acima não é o que roda. No código, a DEX não encurta o ataque e o ataque é 1 tick com arma de 1 mão, ou no mínimo 2 com arma de 2 mãos.)*

## 3. Stamina **[CANON + PROPOSTA]**

**[CANON]** A Stamina é a reserva do Corpo, como a Mana é a da Mente. Ele **substitui os pontos de ação bônus (PAB)** e paga ações bônus e reações.

**[PROPOSTA]** Números:

- **Máximo:** `1 + (STR + VIT + DEX)` (`staminaBase` 1 + 1 por ponto de Corpo). *(2026-12-12: é o que o código faz; a fórmula de §13 também não bate.)*
- **Regeneração:** não há regeneração passiva. `passiveRegen` = false (`GameTuning.cs:52`; `GameTuning.asset`), e a reposição automática no fim do round fica atrás dessa chave (`RoundManager.cs:1897`). A Stamina volta por **Respirar** (`breatheStamina` = 3, `RoundManager.cs:844-845`) e a Mana por **Concentrar** (`concentrateMana` = 3). O HUD mostra "Não volta sozinha" (`BattleHUD.cs:937-939`). *(2026-12-12: antes dizia "1 a cada 3 ticks, AGI acima de 6 acelera"; `staminaRegenTicks`, `agiRegenFrom` e `agiRegenStep` só valem com `passiveRegen` ligado.)*
- **Custos:**

| Uso | Stamina |
|---|---|
| Golpe poderoso | 2 |
| Mirar | 1 |
| Passo rápido | 1 |
| Reação (por tipo, `reactCost*`) | Esquivar 2, Bloquear 1, Contra-atacar 3, Interpor 2, Hit Again 1 |

- A unidade começa a batalha com a Stamina cheia.
- No Coop, descer uma camada **não recupera Stamina** (o peso de descer, GDD-015 §3.2).

---

# Parte 2 — Intenções de planejamento

## 4. Ideia **[CANON]**

Em vez de montar a fila ação por ação em menus, o jogador dá uma **intenção** e o jogo monta a fila. Poucos cliques para o caso comum, mais cliques só quando o jogador quer controle fino.

## 5. Intenções prontas **[CANON]**

| # | Intenção | O que monta |
|---|---|---|
| 1 | **Investir** | Vai até o alvo e gasta todo o tempo restante atacando |
| 2 | **Golpear e recuar** | Vai até o alvo, ataca uma vez e volta gastando o movimento que sobrar |
| 3 | **Recuar** | Gasta todo o movimento se afastando dos inimigos, ou até um ponto clicado |
| 4 | **Proteger** | Com um aliado clicado: fica entre ele e o inimigo mais próximo dele. Sem alvo: fica entre o grupo aliado e o grupo inimigo |

## 6. Gestos **[CANON + PROPOSTA]**

**[CANON]** O jogo usa as quatro variações juntas, mais modificadores de teclado como atalhos extras:

- **A. Contexto decide** — o que foi clicado define a intenção.
- **B. Intenção primeiro** — teclas 1 a 4 (ou botões) armam a intenção; o próximo clique aplica.
- **C. Clicar e arrastar** — arrastar a partir do inimigo escolhe o tile onde a unidade termina.
- **E. Fila por cliques** — cada clique acrescenta um passo; duplo clique preenche o resto.

**[PROPOSTA]** Como A e E dão significados diferentes ao mesmo clique, o planejamento tem **dois modos**, trocados por um botão ou pela tecla `Tab`:

### Modo Intenção (padrão)

Um clique monta a fila inteira e **substitui** a prévia anterior.

| Clique em | Sem intenção armada | Com intenção armada (teclas 1–4) |
|---|---|---|
| Inimigo | Investir | A intenção armada contra esse inimigo |
| Chão | Andar até lá | Recuar até lá, se a armada for Recuar |
| Aliado | Proteger esse aliado | Proteger esse aliado |
| A própria unidade | Nada | A intenção armada sem alvo (ex.: Proteger = segurar a linha) |

### Modo Livre

Cada clique **acrescenta** um passo à fila.

| Gesto | Efeito |
|---|---|
| Clique no chão | Acrescenta uma andada |
| Clique no inimigo | Anda o necessário e acrescenta **um** ataque |
| Duplo clique no inimigo | Ataca até acabar o tempo |
| Botão Desfazer ou `Backspace` | Remove o último passo |

### Nos dois modos

- **Arrastar a partir do inimigo até um tile:** ataca e termina naquele tile (golpear e recuar com destino escolhido).
- **Atalhos de teclado:** `Shift`+clique = atacar uma vez. `Ctrl`+clique = golpear e recuar. Botão direito no chão = recuar até ali.
- No celular valem os botões, o toque e o arrasto; os modificadores não existem.

## 7. Prévia e confirmação **[CANON + PROPOSTA]**

- **[CANON]** O gesto mostra uma **prévia** e precisa de confirmação.
- **[PROPOSTA]** A prévia mostra o caminho com os fantasmas de cada andada, os alvos marcados e uma **barra de ticks** com a fila (ex.: `[Andar][Andar][Atacar 2][Atacar 2]`).
- **[PROPOSTA]** Confirmam: `Enter`, `Espaço`, o botão Confirmar, ou um **segundo clique no mesmo alvo**.
- **[PROPOSTA]** Se o tempo de decisão acabar com uma prévia montada, ela é confirmada como está.

## 8. Posturas (intenções condicionais) **[CANON + PROPOSTA]**

**[CANON]** Reações disparam **sozinhas por padrão**, com uma opção por unidade para **pedir confirmação** (o sim/não de 3 segundos). *(2026-12-12, não implementado como escrito: no código o jogador escolhe no menu de reação, com 8 s; sem escolha, não reage. Ver GDD-020 §8.)*

**[PROPOSTA]** Cada unidade tem uma **postura**, escolhida no planejamento e mantida até ser trocada:

| Postura | Gatilho | Efeito |
|---|---|---|
| **Esquivar** | Vai ser atacada | Bônus de esquiva naquele ataque |
| **Bloquear** | Vai ser atacada | Defesa fixa = dureza da arma/escudo + VIT × 1; não bloqueia magia. Se absorver TUDO, o atacante é empurrado forte (3 células) para longe e não perde a ação nem o resto da fila (a ação em andamento recomeça ou a fila anda 1 tick) *(2026-12-12)* |
| **Contra-atacar** | Um inimigo que entrou andando no alcance sai sem atacá-la | Golpe de oportunidade (regra atual) |
| **Interpor** | Um aliado protegido vai ser atacado e ela alcança a posição (1 andada + VIT) | Fica entre o atacante e o protegido, encostada nele, e leva todos os tiles do golpe que pegariam o protegido (ele fica com 0 e não defende nem esquiva). Depois do golpe, o protegido recua 3 (forte) e, se o golpe for corpo a corpo, o atacante recua 1 (fraco) para longe dela *(2026-12-12)* |

- Toda reação custa **1 tick** na fila de quem reage e Stamina conforme o tipo (ver §3). Sem Stamina, não reage.
- Uma reação por unidade por round (4 ticks), renovada a cada round (`ResetReactionsForRound`). *(2026-12-12: a Stamina também limita, mas o teto por round continua no código.)*
- **Proteger** = posicionar-se e usar a reação Interpor. *(2026-12-12: Afastar-se e Manter distância saíram do jogo, ver GDD-020.)*
- As feras do Coop escolhem a reação pelo `BeastReactionPolicy` (`RoundManager.cs:3477-3479`), que com `aiTier` > 0 usa `SimReactions.PickBeast` (`BeastReactionPolicy.cs:26-36`; `SimReactions.cs:40-70`): HP, Stamina e reserva, modo e `defaultReaction`; AGI ≥ VIT só desempata no fim (`SimReactions.cs:68`). Com `aiTier` 0 vale a regra antiga (`BeastReactionPolicy.cs:92-108`): escolhe Contra-atacar e Interpor antes e, entre Esquivar e Bloquear, AGI ≥ VIT esquiva, senão bloqueia. *(2026-12-12: antes dizia que a escolha era só pelo atributo e citava `RoundManager.cs:2694`.)*
- *(2026-12-12, não implementado: a postura como reação automática. No código, `Posture` é um bônus de atributo com troca, ver GDD-020 §8.1.)*

## 9. Ordem de implementação **[PROPOSTA]**

1. **Atributos:** fórmulas novas, rapidez pela DEX, duração por peso da arma.
2. **Stamina:** reserva, regeneração e custos; remover os PAB.
3. **Montador de intenções:** funções que geram a fila para Investir, Golpear e recuar e Recuar (as feras passam a usar o mesmo montador).
4. **Modo Intenção:** clique por contexto, intenção armada, prévia com barra de ticks e confirmação.
5. **Posturas:** reação automática com opção de confirmar; Interpor.
6. **Proteger.**
7. **Modo Livre, arrastar e atalhos de teclado.**

## 10. Fora do escopo

- Os papéis de INT e WIS (aguardam a magia nova).
- Rebalancear os números de dano e vida das armas.

## 11. Notas de implementação (2026-11-10)

Feito (passos 1 a 4 da seção 9):

- **Atributos e Stamina:** como especificado. O custo de Stamina do plano é calculado a partir da fila e descontado quando a fila é comprometida, então vale igual em todas as máquinas.
- **Montador (`IntentBuilder`):** Investir, Golpear e recuar, Andar até e Recuar. As feras usam o mesmo montador (Investir com 1 andada + 1 ataque).
- **Golpear e recuar já no alcance:** se a unidade não precisou andar para bater, ela se afasta dos inimigos depois do golpe, em vez de "voltar" para onde já está.
- **Modo Intenção:** clique no inimigo = Investir; clique no chão = andar; teclas `1` Investir, `2` Golpear e recuar, `3` Recuar (monta a fuga na hora; um clique no chão escolhe o destino). `Shift`+clique ataca uma vez, `Ctrl`+clique golpeia e recua. `Enter`, `Espaço` ou um segundo clique no mesmo alvo confirma.
- **Botão direito:** não virou atalho de recuar, porque já é o arrasto da câmera.
- Os menus antigos (Ações > Mover/Atacar) continuam funcionando como controle manual até o Modo Livre existir.

Ainda não feito (passos 5 a 7, situação de 2026-11-10; *2026-12-12: Interpor já existe como reação, `RoundManager.cs:2528-2599`, `FindInterceptors` em `RoundManager.cs:3418-3430`*): posturas automáticas com opção de confirmar, Proteger, Modo Livre, arrastar a partir do inimigo, e os botões de intenção na tela (hoje só teclado e uma linha de dica).

## 12. Incrementar durante os ticks e planejamento mais longo (2026-11-11)

- **Planejamento:** o padrão sobe de 8s para **15s** (na sala, de 5 a 60s). *(2026-12-12: hoje `planningTime` = 60 s no GameTuning.asset, mais 2 s de tolerância; ver GDD-001.)* O relógio **pausa** enquanto há intenção armada ou prévia na tela, por no máximo `planningPauseBudget` (12s) por ponto de decisão. O host espera esse teto a mais antes de fechar a coleta.
- **Janela de incremento:** entre dois ticks, se algum jogador tem a **próxima ação** (que ainda não começou) como ataque e Stamina suficiente, abre uma janela de `incrementWindowSeconds` (1,8 s) *(2026-12-12: o código usa 5 s, `GameTuning.cs:26`)*. Teclas `1` Golpe poderoso (−2 Stamina, +1 tick) e `2` Mirar (−1 Stamina).
- **Rede:** o host abre e fecha a janela para todos. Os pedidos viajam como RPC e ficam em buffer; só são aplicados, na mesma ordem, quando a janela fecha. Nenhuma máquina muda a fila no meio de um tick. Pedido fora da janela, ou de quem não é dono da unidade, é ignorado.
- **Fora desta etapa:** passo rápido durante os ticks (precisa de destino) e botões clicáveis na janela (hoje só teclado).

## 13. Revisão do Corpo após testes (2026-11-11)

> **Estado atual (código, 2026-12-12):** os valores "Agora" desta seção, de §13.1 e de §13.2 não são os que o jogo usa. Em uso: vida 1 + VIT × 3 (Médio); dano de STR 1 por ponto; bloqueio = VIT × 1 fixo + dureza; armadura 1 por VIT, sem %; esquiva 1% por AGI (Médio); andada 12 + AGI (teto 24); Stamina 1 + (STR+VIT+DEX); golpe poderoso sem bônus de dano (`powerStrikeMult` = 1 no asset). Os valores de §2 e §3 são os atuais.

Queixas jogando com intenções e ticks: STR quase não muda o dano; VIT quase não defende no bloqueio; AGI acima de 6 não serve para nada; Stamina sobrava.

**Diagnóstico por simulação** (`scripts/balance_sim.py`, 1x1 corpo a corpo, 20 pontos de corpo): com as fórmulas antigas o Tanque extremo vencia 92% em média, o Bruto extremo só 37% e o Ágil extremo 26%; as lutas duravam 2 a 7 ticks.

| Item | Antes | Agora |
|---|---|---|
| Vida | 5 + 3·VIT | **20 + 4·VIT** |
| Dano de STR | 2 por ponto | **2,5 por ponto** |
| Golpe poderoso | +3 de dano | **dano base ×1,5** *(alinhado ao código 2026-11-22)* |
| Bloqueio (VIT) | 3% por ponto | **5% por ponto** (teto 60%) |
| Esquiva (AGI) | 2% por ponto; reação +3% | **5% por ponto; reação +5%** |
| Andada (AGI) | 2 + AGI/2, teto 6 | **4 + 0,67·AGI, teto 8** *(alinhado ao código 2026-11-22)* |
| Teto da AGI | 20 | **6** (acima não rende) |
| Stamina máxima | 3 + 0,5·(STR+VIT) | **1 + 0,25·(STR+VIT)** |
| Regeneração de Stamina | 1 a cada 2 ticks | **1 a cada 3 ticks** |

**Resultado na simulação:** os quatro arquétipos principais ficam entre 45% e 57%, o Ágil extremo (AGI 14) cai para 16% e a duração média da luta sobe para ~11 ticks. A Stamina cai de 10 para 5 no mesmo build, ou seja, cerca de 4 buffs ou reações por luta.

**Limites da simulação (2026-12-12):** `scripts/balance_sim.py` não roda hoje (KeyError 'Semicircle' em `scripts/balance_sim.py:113`), então não se afirma que ele modela Bloquear e Interpor. O requisito de que as simulações de IA de balanceamento simulem Bloquear e Interpor fica. O simulador do jogo (`Assets/Scripts/AI/Sim/`) simula Bloquear e Interpor quando acontecem no combate; a IA de planejamento (`AI/Search`: `TeamPlanner`, `CandidateGen`, `Evaluator`) não escolhe Interpor, pois não há referência a Intercept ali; quando o Interpor é oferecido no combate, a reação da fera o escolhe pelo `BeastReactionPolicy`/`SimReactions` (`BeastReactionPolicy.cs:95-103`; `SimReactions.cs:52-60`), e o `SimExecutor` simula Interpor (`SimExecutor.cs:830-838, 912`) e Bloquear (`SimExecutor.cs:472`). (Antes: não considerava andar, alcance, fuga nem intenções.) AGI e DEX valem mais no jogo real do que ali, então vale reavaliar depois de jogar.

### 13.1 Correção (2026-11-11): AGI acima de 6 e simulador

- **AGI acima de 6 não é mais limitada.** A andada mantém o teto de 6 tiles, e o excedente vira **fôlego**: a cada 3 pontos de AGI acima de 6, a Stamina volta 1 tick mais cedo (AGI 6 = a cada 3 ticks, AGI 9 = a cada 2, AGI 12 = a cada tick). A esquiva continua crescendo.
- **Erro no simulador:** a regeneração de Stamina estava sob um `if` extra e rendia metade do que dizia, então os números da seção 13 foram calibrados com Stamina mais escasso que o jogo. Corrigido em `scripts/balance_sim.py` e a busca foi refeita.
- **Valores finais** *(2026-12-12: superados, histórico; não são os do código)*: dano de STR **4** por ponto (era 2,5), bloqueio **4%** por ponto de VIT, reação de esquiva **4%** por ponto de AGI. Vida 20 + 4·VIT, esquiva 5%/AGI, golpe poderoso +4 e Stamina 1 + 0,25·(STR+VIT) não mudam. No código, o bloqueio é fixo: dureza + VIT × `blockFlatPerVIT` (`RoundManager.cs:3404-3411`); `dodgeReactionPerAGI` (`GameTuning.cs:766`) não é lido por nenhum código.
- **Simulação (corrigida):** os cinco arquétipos principais, incluindo um Ágil com AGI 12, ficam entre 44% e 56%; os extremos (14/3/3, 3/14/3, 3/3/14) entre 41% e 43%. Lutas de cerca de 8,6 ticks.

### 13.2 Armadura percentual e cadência das feras (2026-11-11)

Queixas: o personagem tomava mais dano do que devia, principalmente defendendo, e os inimigos pareciam atacar mais vezes.

- **Armadura:** era um desconto **fixo** de 1 por ponto de VIT. Depois que o dano de STR subiu, ela ficou irrelevante (STR 4 e VIT 4: reduzia 31% do dano antes, 19% depois). Passa a ser **percentual**: 8% por ponto de VIT, teto de 60%. O desconto fixo foi zerado.
- **Feras atacavam o dobro:** a arma "Claws" não existe no catálogo e caía no ataque desarmado de **1 tick**, contra 2 de uma espada. O padrão desarmado (e das feras) passou a **2 ticks**.
- **Números refeitos** *(2026-12-12: superados, histórico; ver o aviso do início da §13 para o que o código usa)* com o simulador (que agora tem armadura percentual): vida 30 + 3·VIT, dano de STR 3,5 por ponto, bloqueio 2% por ponto de VIT (a defesa passiva agora vem da armadura), reação de esquiva 3% por ponto de AGI. Cinco arquétipos entre 50% e 56%, extremos entre 31% e 50%, lutas de ~13 ticks.
