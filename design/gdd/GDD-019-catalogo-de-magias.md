# GDD-019: Catálogo de Magias — Física e Elemental

| Campo | Valor |
|-------|-------|
| **Status** | Aprovado (2026-11-11) — em implementação. Interrupção: ticks restantes saem da fila e a unidade decide no tick seguinte [CANON] |
| **Branch** | feat/magia-e-ux-intencoes |
| **Depende de** | GDD-013 (lore), GDD-014 (ticks), GDD-016 (atributos), GDD-017 (reações), GDD-018 (decisões) |
| **Substitui** | GDD-003 (magia antiga, removida) |

> **[CANON]** = decidido pelo Marcus. **[PROPOSTA]** = número ou regra a confirmar. Todos os números aqui são **[PROPOSTA]** e vão para o `GameTuning`, simulados antes do balanceamento.

---

## 1. Regras gerais

| Regra | Valor | Origem |
|---|---|---|
| Magia **Física** gasta **Stamina**; magia **Elemental** gasta **Mana**. Nunca os dois. *(2026-12-12, não implementado como escrito: no código a Física custa metade Stamina (arredondada para baixo) e o resto em Mana. O custo base 1 dá 0 Stamina e 1 Mana; a Stamina entra pelos incrementos. `Spells.cs:90-91`. **Diverge do CANON** e do comentário de `Spells.cs:7` ("Física gasta Stamina... nunca os dois"); o código foi mantido e a decisão fica com o Marcus.)* | — | [CANON] GDD-018 |
| Ticks de magia: `max(1, base − floor(DEX / 10))` (`TickRules.DexShortened`). *(2026-12-12: a fórmula `base × 10 / (10 + DEX)` não existe no código.)* | igual às outras ações | código |
| O efeito acontece **no fim** da duração. | — | [CANON] GDD-014 |
| Conjuração Elemental é **interrompida** se o conjurador tomar dano ≥ 25% do HP máximo durante a duração. A Mana é gasta mesmo assim. | 25% | [PROPOSTA] |
| Magia Física **não** é interrompida (é o próprio corpo). | — | [PROPOSTA] |
| Área **não acerta aliados**, exceto **cura**. | — | [CANON] |
| Mana regenera por tick; **Concentrar** aumenta a regeneração. *(2026-12-12: não é o que o código faz: `passiveRegen = false` (`GameTuning.cs:52`) e a regen só roda dentro de `if (passiveRegen)` (`RoundManager.cs:1897-1900`). Hoje a Mana volta por **Concentrar** (`Unit.cs:264`, `RoundManager.cs:837`).)* | ver §4 | [CANON] |
| Mágico puro ignora **metade da defesa mágica** (WIS). *(2026-12-12: `SpellCatalog.ArmorPierce`, `Spells.cs:221`, existe, mas a única magia pura de Mágico, Visão arcana, não causa dano: sem efeito atual. A Chama arcana (Fogo + Mágico) ignora a metade por ter `armorPierce` próprio, não por ser pura.)* | 50% | código |

**Potência mágica (Elemental):** `POT = INT`. Dano/cura das magias é `base + POT × fator`.

**Empurrão genérico (2026-12-12):** fraco 1, médio 2, forte 3 células; para antes de obstáculo, unidade ou borda. O efeito de terreno Vento foi removido (Ar não cria tile).

**Alcance:** em tiles, a partir do conjurador. Área em raio de tiles (0 = tile único). Código (2026-12-12): `range × spellRangeMult (6) + INT × spellRangePerINT (1)`, mais o bônus da arma (`SpellResolver.Reach`). Área: `area × spellAreaMult` (1).

---

## 2. Magia Física (Stamina) **[CANON: 4, uma por atributo; código: 6]**

*(2026-12-12: no código são 6 magias Físicas (`Spells.cs:147-163`), e a AGI aparece em 3 delas (Dash, Teleguiado, Esquiva perfeita), então não é uma por atributo. A Física sem elemento é o Dash; as outras 5 são a Física com um elemento. Números abaixo = `Spells.cs` (`SpellCatalog._defaults`).)*

O corpo fazendo o "triplo". Complementa as reações do GDD-017 (que continuam como estão).

| Magia | Atributo | Stamina | Ticks base | Efeito |
|---|---|---|---|---|
| **Fúria** (Física + Fogo) | STR | 1 (0 Stamina + 1 Mana) | 1 (preparo) | O próximo ataque soma **(STR+VIT) × Potência** ao golpe. Potência 1 (sem incremento), 2 (Potência 1), 3 (Potência 2 ou mais). Incremento Eco: vale para os próximos ataques. Soma ao Golpe poderoso (não vale o maior). *(2026-12-12: o golpe ao vivo soma: `raw += (STR+VIT) × fury`, em `AttackResolver.cs:454`, com `fury = furyReady` lido em `AttackResolver.cs:325`. `SpellResolver.ApplyFury` (`SpellResolver.cs:793-799`), que usa `Math.Max`, não tem chamadores: é código morto.)* |
| **Dash** (`Leap`, Física pura; o texto antigo diz "Salto") | AGI | 1 (0 Stamina + 1 Mana) | 1 | Anda em linha reta, **em qualquer ângulo** (2026-12-13), até **1,5 × andada** (`EffectiveMoveStep`, `SpellResolver.cs:325`). **Para antes** de obstáculo ou unidade (não ignora) e nunca pousa em tile ocupado. Se um inimigo bloquear, ele é **empurrado 2 células** (médio, `PushMedium`), sem dano. Não provoca ataque de oportunidade. Incremento **Impacto** (1 Stamina por nível, até nível 2; `Spells.cs:290, 309`): dano (STR+AGI) no bloqueador no contato, com a defesa normal de um golpe, antes do empurrão (`SpellResolver.cs:986-989`). *(2026-12-12: o custo antigo "2 Stamina" era o teto de níveis, não o custo.)* No planejamento, não sobe mais que `maxStepClimb × 2` de altura (`PlanningController.cs:1426`). |
| **Pele de pedra** (Física + Terra) | VIT | 1 (0 Stamina + 1 Mana) | 1 (preparo) | Barreira de **(STR+VIT)** contra dano físico, absorvida antes da vida; dura 2 rounds ou até quebrar. Incremento Espinhos: quem acerta de perto leva 1 de dano por nível, mesmo se a barreira segurar tudo. |
| **Teleguiado** (Física + Ar) | AGI | 1 (0 Stamina + 1 Mana) | 1 (preparo) | O próximo ataque à distância (arma ou magia) segue o alvo. Se errar, pode refazer o tiro sem custo, saindo do ponto do erro com alcance DEX+INT. Incremento Ricochete: metade do golpe pula para outro inimigo a 2 células. |
| **Escudo mágico** (Física + Mágico) | WIS | 1 (0 Stamina + 1 Mana) | 1 (preparo) | Barreira de **(VIT+WIS)** contra dano mágico, absorvida antes da vida; dura 2 rounds ou até quebrar. Incremento Absorver: metade do dano mágico segurado vira Mana. |
| **Esquiva perfeita** (Física + Água) | AGI | 1 (0 Stamina + 1 Mana) | 1 (preparo) | Esquiva automática nos próximos 2 golpes de arma ou magia de dano que acertarem: tira **AGI+DEX** tiles (mínimo 1, até o golpe todo). Dura 2 rounds. *(2026-12-12: **divergência entre caminhos**, sem lado escolhido. Contra magia, Teleguiado faz `dodged = tiles`, esquiva total (`SpellResolver.cs:613-617`). Contra arma, Teleguiado (Curva) e `forceHit` zeram a esquiva (`AttackResolver.cs:424`), e o Olho certeiro pula a esquiva automática (`AttackResolver.cs:425`). A descrição do jogo (`Spells.cs`) diz "não vale contra Olho certeiro nem Curva".)* Incremento Correnteza: +1 tile de esquiva por nível. |
| **Olho certeiro** (não é magia) | DEX | — | — | Não há magia no catálogo. `PrepTrueAim` é legado; o efeito de não errar virou a reação **Hit Again** (GDD-017). |

Notas:
- "Preparo" = a magia ocupa 1 tick e marca a unidade com o efeito, que se consome no próximo ataque/ponto. Assim ela entra na fila como qualquer ação.
- Stamina atual (código, 2026-12-12): `1 + (STR + VIT + DEX)` (`AttributeStats.MaxStamina`); o regen de 1 a cada 3 ticks (`staminaRegenTicks`) só roda com `passiveRegen` ligado, e está desligado (`GameTuning.cs:52`); a Stamina volta por Respirar. *(A nota de proposta antiga, `2 + 0,25 × (STR + VIT)`, não se aplica: a magia Física já existe.)*

---

## 3. Magia Elemental (Mana) — catálogo fixo de 15 **[CANON: 15, nomeadas]**

*(2026-12-12: os números desta seção são os do código (`Spells.cs`, `SpellCatalog._defaults`). Todas custam 1 Mana de base. Dano/cura = `base + INT × 1` (POT = INT). Duração: 1 round = 4 ticks. Os textos antigos de "POT×" e "2 de dano por tick" não batem com o código.)*

Cada magia mostra **de que foi montada** (os elementos), para abrir combinação livre no futuro. Papel de cada elemento (GDD-018 §2): Fogo = dano/área, Água = controle/cura, Terra = barreira/defesa, Ar = posição/velocidade, Mágico = direto/percepção.

### 3.1 Puras (5)

| # | Nome | Montagem | Mana | Ticks | Alc. | Área | Efeito |
|---|---|---|---|---|---|---|---|
| 1 | **Brasa** | Fogo | 1 | 1 | 6 + INT | 0 | Dano `1 + INT` de Fogo. Aplica **Queimando**: 1 de dano por ação, por 1 round (4 ticks). |
| 2 | **Jato d'água** | Água | 1 | 1 | 6 + INT | 0 | Dano `1 + INT`. Aplica **Encharcado**: −1 tile de andada por 1 round. Apaga Queimando. Empurra 1 tile só com o incremento **Onda** (+1 por nível). |
| 3 | **Lasca de pedra** | Terra | 1 | 1 | 6 + INT | 0 | Dano `1 + INT`. Se o alvo estava se movendo neste tick, **cancela** o movimento restante. Incremento Estilhaços: cada inimigo colado no alvo leva metade do dano (para cima), sem perder o passo. |
| 4 | **Rajada** | Ar | 1 | 1 | 6 + INT | 0 | Dano `1 + INT`. **Empurra** o alvo por INT: 2 casas com INT 0-7, 4 com INT 8-15, 6 com INT 16+, em linha reta de centro a centro. **Batida:** quem não anda tudo porque topou em árvore, rocha, parede, Muralha, borda do mapa ou outro corpo leva 1 de dano por casa que faltava, sem defesa; contra outro inimigo, os dois levam. Incrementos: Furacão (segue em linha e empurra também quem está atrás), Puxar (traz até encostar), Vento forte (+2 casas por nível, até 2). *(Marcus, 2026-12-27)* |
| 5 | **Visão arcana** | Mágico | 1 | 1 | — | — | Por 1 round (4 ticks): vê as filas inimigas **2 ações** à frente e, na próxima fase de planejamento, os rascunhos dos outros jogadores e as feras. No campo, os planos viram **fantasmas** (2026-12-27): no planejamento, o plano inteiro de cada um; no round, a próxima ação. Incrementos: **Visão compartilhada** (1 Mana por nível, até 2): aliados a até 6 casas por nível também veem, pelo mesmo tempo. **Premonição** (1 Mana, 1 nível): quem conjurou tem +1 reação por round enquanto a visão durar, já no round em que lançou; lançar de novo não soma. |

### 3.2 Pares (10)

| # | Nome | Montagem | Mana | Ticks | Alc. | Área | Efeito |
|---|---|---|---|---|---|---|---|
| 6 | **Explosão** | Fogo + Ar | 1 | 2 | 6 + INT | 1 (3×3) | Dano `1 + INT` em área, proporcional ao que cai no corpo. Empurra 3 tiles para fora do centro. Incremento Rastro de fogo: lava no centro por 1 round. |
| 7 | **Bálsamo** | Água + Terra | 1 | 2 | 6 + INT | 1 em volta do corpo | **Cura** `1 + INT` no corpo inteiro do alvo. A área sai do corpo dele: aliado encostado, quem conjura incluído, é curado pela parte das casas que ela cobre, com a mesma conta por sub-tiles do dano (único caso em que área toca aliado). Remove Queimando e Encharcado. *(correção pedida pelo Marcus, 2026-12-26: antes a área de 3×3 no centro não passava de um corpo de 4×4)* |
| 8 | **Vapor** | Fogo + Água | 1 | 2 | 6 + INT | 1 (3×3) | Nuvem por 1 round: quem está dentro tem −10% de acerto (`Unit.cs:661`) e não pode ser alvo de Olho certeiro (cancelamento em `SpellResolver.cs:808`; o Olho certeiro hoje é legado, ver §2). |
| 9 | **Magma** | Fogo + Terra | 1 | 2 | 6 + INT | 1 (3×3) | Zona de **lava** por 1 round: 1 de dano por ação a quem pisa nela. Não afeta o conjurador. |
| 10 | **Lama** | Água + Ar | 1 | 2 | 6 + INT | 1 (3×3) | Zona de **lama** por 1 round: andada = 1 tile dentro da área. |
| 11 | **Tempestade de areia** | Terra + Ar | 1 | 4 | 18 + INT | 4 (9×9) | Por 1 round, flecha e magia de alvo único que cruzam a área erram 50% das vezes, dos dois times. *(decisão do Marcus, 2026-12-26: 50% para tudo)* |
| 12 | **Chama arcana** | Fogo + Mágico | 1 | 2 | 6 + INT | 0 | Dano `1 + INT` de Fogo que ignora metade da defesa mágica (WIS). Sem Queimando. |
| 13 | **Maré mental** | Água + Mágico | 1 | 2 | 6 + INT | 0 | **Drena** até `1 + INT` de Mana do alvo e devolve metade ao conjurador. |
| 14 | **Muralha** | Terra + Mágico | 1 | 3 | 18 + INT | 3 a 15 blocos 4×4 | Ergue, por 2 rounds, uma parede em linha, anel ou pilares: três quartos de `3 + INT` blocos de `20 + 4 × INT` de vida, da altura de um corpo. Aliado sobe junto e anda em cima; inimigo sai para o lado e leva `2 + INT`. Usada de novo numa parede sua: empurra 3 células ou explode (`2 + INT` em quem está encostado). Ar tira o triplo, Terra conserta, Fogo e Água no mesmo round racham. Incrementos: Potência (vida), Duração, Alcance, Mais blocos, Espinhos na parede. *(redesenho do Marcus, 2026-12-26)* |
| 15 | **Passo do vento** | Ar + Mágico | 1 | 2 | 6 + INT | 0 | **Teleporta quem conjura** (não um aliado) para um lugar livre até `6 + INT` células: no chão, em cima de qualquer Muralha, no alto das paredes do mapa ou de objeto de topo firme onde couber inteiro (pedregulho e toco até corpo 4; árvores, rocha, tronco e raízes até corpo 3; pedra até corpo 2). Sem ataque de oportunidade ao chegar. Incrementos: Pressa (+3 casas de andada por nível até o fim do próximo round, até 2) e Onda (a queda empurra 2 casas por nível cada inimigo encostado, até 2). *(Marcus, 2026-12-27)* |

---

## 4. Mana e regeneração **[CANON + PROPOSTA]**

| Item | Valor atual no código | Proposta |
|---|---|---|
| Mana máxima | `manaBase (1) + WIS × manaPerWIS (1) × manaPerInt` do tamanho (Médio ×2; `BattleTypes.cs:120`, `UnitSize.cs:40`) | `6 + WIS × 1,5` (proposta, não implementada) |
| Regen por tick | Sem regen passiva: `passiveRegen = false` (`GameTuning.cs:52`); `manaRegenTicks` (2) e `wisRegenStep` (4) só entram em `ManaPerRound`, usado apenas se `passiveRegen` ligar (`RoundManager.cs:1897-1900`) (2026-12-12) | 1 a cada 2 ticks, +1 tick mais cedo a cada 4 WIS — **não implementado como regen ativa** (existe o cálculo, desligado) |
| Concentrar | existe (2 ticks) | 2 ticks, regenera **+3 Mana** imediatos (sem regen passiva: `passiveRegen = false`, `GameTuning.cs:52`) — **implementado** (`concentrateMana`, `GameTuning.cs:114`) |

**Embotamento dos sentidos (GDD-013):** com Mana abaixo de **25%** do máximo, a unidade recebe **−1 tile de alcance** em ataques à distância e magias e **−10% de acerto**, até voltar acima de 25%. Só afeta a unidade, não a tela do jogador. **Implementado:** `Unit.IsDulled`, `EffectiveAttackRange` (corpo a corpo nunca cai abaixo de 1), `EffectiveHitChance`; tuning `dullManaFraction`, `dullRangePenalty`, `dullHitPenalty`. A HUD marca "embotado" na linha de status.

---

## 5. Aprendizado e diferenciação **[PROPOSTA]**

Todas as unidades conhecem as 15 magias (inatas, [CANON]). A diferença vem de:
1. **INT/WIS** da unidade (potência e reserva).
2. **Conduítes** equipados: cada um ressoa com 1 ou 2 elementos e dá **−1 de Mana** e **+POT×0,25** nas magias que usam esses elementos. *(Não implementado: no código a arma dá só `spellPowerMult` e `spellRangeBonus`.)* Sem conduíte, tudo custa o valor da tabela.
3. **Camada de descida:** conduítes mais fundos ressoam com mais força (GDD-013 §7).

---

## 6. UI (ponte com GDD-018)

- As magias entram no **menu de bloco** como uma aba "Magia" com dois grupos: Física (custo em Stamina) e Elemental (custo em Mana).
- Cada magia mostra: nome, ícones dos elementos que a montam, custo, ticks com a DEX atual, alcance/área.
- O bloco na barra de ticks usa a cor do elemento principal.
- Hover em qualquer magia mostra o texto do efeito.

## 7. Fora deste corte

- Combinação livre de elementos.
- Reações mágicas (contrafeitiço, escudo arcano).
- Resistência mágica por WIS (existe no GDD-016, mas sem fórmula).
- Status "Encharcado/Queimando" em feras (BeastAI ignora por enquanto).

## 8. Ordem de implementação sugerida

1. Renomear Stamina → **Stamina** (código, UI, GDDs, tuning).
2. Mover DEX para Corpo na ficha e no `Attr`.
3. Mana: nova fórmula, regen por tick, Concentrar, embotamento.
4. `SpellDef` + catálogo em `ScriptableObject` (as 15 + 4), com montagem (elementos) explícita.
5. Resolução no `RoundManager` (duração, interrupção, área, status novos, tiles de lava/lama, barreira).
6. Menu de bloco com aba Magia e cores por elemento.
7. Simulador: mago INT 8 vs guerreiro STR 8, ajustar números.
8. Testes PlayMode: cada magia uma vez, interrupção, área sem aliado, cura com aliado.

---

## 9. Clareza para o jogador: Defender, Interrupção e Reações **[PROPOSTA]**

Princípio: **o jogador nunca deve ser surpreendido por uma regra**. Tudo que pode interromper, reagir ou defender aparece **antes** (na fila), **durante** (no tick) e **depois** (no log), sempre com a mesma linguagem visual.

### 9.1 Vocabulário visual único

| Conceito | Ícone | Cor | Onde aparece |
|---|---|---|---|
| Ameaça (ataque vindo contra a unidade) | ⚠ | laranja | Bloco da fila no tick do impacto |
| Reação disponível | ↩ | azul | Dentro do bloco ameaçado, com custo em Stamina |
| Defender (Bloquear/Esquivar ativo) | 🛡 | azul | Bloco da fila e sobre a unidade no mundo |
| Conjurando (interrompível) | ✦ com barra | roxo | Bloco da fila com borda tracejada |
| Interrompido | ✦ riscado | vermelho | Bloco da fila + flash sobre a unidade + log |
| Magia Física (não interrompível) | ✦ com borda sólida | laranja | Bloco da fila |

A borda **tracejada = pode ser interrompido**, **sólida = não pode**. Essa regra vale para qualquer bloco, de qualquer unidade.

### 9.2 Antes: na fila (planejamento)

- Ao enfileirar uma magia Elemental, o bloco já nasce com borda tracejada e o texto de hover: *"Interrompida se tomar ≥ 25% do HP (X de dano) antes do tick N. A Mana é gasta mesmo assim."* O **X** é calculado com o HP atual.
- Se há uma ameaça conhecida (⚠) em algum tick **dentro** da duração da conjuração, o bloco mostra um **aviso amarelo**: *"Um ataque pode chegar antes de terminar."* Ameaças só são conhecidas até o tick atual (informação incompleta), então o aviso é parcial e diz isso.
- Ao enfileirar **Defender**, o bloco mostra o valor concreto: *"Bloquear: −N de dano"* ou *"Esquivar: +P% de desvio"*, com N e P calculados pelos atributos e arma.
- Reações disponíveis aparecem **dentro** do bloco ameaçado como botões pequenos (↩ Golpe reativo 2, ↩ Esquiva ágil 2…), já com o custo. Sem Stamina suficiente, aparecem apagadas com o motivo no hover.

### 9.3 Durante: no tick

- Quando um ataque acerta um conjurador no meio da conjuração, o jogo mostra **sobre a unidade** um rótulo curto: *"Interrompido! (12 ≥ 9)"*, com o dano recebido e o limite. O bloco na barra fica riscado em vermelho e os ticks restantes dele são **removidos** da fila (a unidade fica livre e decide no tick seguinte).
- Quando o dano **não** chega ao limite, um rótulo discreto: *"Manteve a concentração (5 < 9)"*. Isso ensina a regra sem precisar de tutorial.
- O prompt de reação (sim/não) mostra **o que vai acontecer nos dois casos**: *"Reagir com Esquiva ágil (−2 Stamina): 65% de desviar. Não reagir: toma 8 de dano."*
- Defender ativo mostra o escudo 🛡 sobre a unidade durante o tick, e ao resolver, o número reduzido aparece ao lado do dano: *"8 → 3"*.

### 9.4 Depois: no log de tick

Cada fileira da barra já tem o texto do que aconteceu (GDD-018). Entradas padronizadas:
- `Orc ataca Ana (8). Ana bloqueia (−5) → 3.`
- `Orc ataca Ana (12). Ana estava conjurando Explosão → interrompida (12 ≥ 9). Mana gasta.`
- `Ana reage: Golpe reativo (−2 Stamina) → 6 de dano no Orc.`
- `Ana avança (Dash), para diante do Orc e o empurra 2 células. Sem ataque de oportunidade.`

### 9.5 Tela de ajuda rápida

Um botão **"?"** na barra de ticks abre um painel de uma página com as três regras, cada uma com o ícone e uma frase:
1. **Defender** reduz dano (Bloquear: defesa fixa = dureza da arma/escudo + VIT × 1; não bloqueia magia; se absorver tudo, o atacante é empurrado forte, 3 células, sem perder a ação nem a fila) ou desvia (Esquivar: % por AGI).
2. **Reações** custam Stamina e respondem a uma ameaça ⚠ no tick em que ela chega.
3. **Interrupção**: conjuração Elemental (borda tracejada) é cancelada se o conjurador tomar ≥ 25% do HP antes de terminar. Magia Física (borda sólida) nunca é interrompida.

O mesmo painel é a base do tutorial (GDD-018 §4).
