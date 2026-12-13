# GDD-017: Reações inspiradas no Pathfinder 2e

| Campo | Valor |
|-------|-------|
| **Status** | Implementado em parte (2026-11-11) — aguarda partida de teste |
| **Depende de** | GDD-014 (ticks), GDD-016 (Stamina) |
| **Referência** | Archives of Nethys: Shield Block, Reactive Strike, Nimble Dodge, Intercept Attack |

> **[CANON]** = decidido pelo Marcus. **[PROPOSTA]** = sugestão a confirmar.

## 1. Regras gerais **[CANON]**

- Reação paga em **Stamina**, com custo por tipo: Esquiva 2, Bloqueio 1, Contra-ataque 3, Interpor 2, Mirar verdadeiro 1 (`reactCostDodge`, `reactCostBlock`, `reactCostCounter`, `reactCostIntercept`, `reactCostTrueAim`; `Unit.cs:475-487`, `GameTuning.cs:66-69,86`); qualquer outra usa `staminaReaction` = 2. A unidade do jogador **escolhe** no menu de reação (ver abaixo); feras e IA escolhem sozinhas. *(2026-12-12: antes dizia "automática, Stamina (2)".)*
- No PF2e há **uma reação por rodada**; aqui, **uma por round**: `remainingReactions` = 1 (`Unit.cs:417`; reset em `ResetReactionsForRound`, `Unit.cs:540`), gasta em `ConsumeReaction` (`Unit.cs:495-498`), exigida em `CanReact` (`Unit.cs:492`) e renovada a cada round (`RoundManager.cs:247, 1903`). O round dura `ticksPerRound` (4) ticks, e não há limite separado de 4 ticks entre reações. *(2026-12-12: a regra é uma por round, como no código; o GDD-020 diz que o limite de 4 ticks saiu.)*
- A Stamina continua pagando golpe poderoso, mirar, passo rápido e as reações.

## 2. As reações

| Reação | Ideia do PF2e | Gatilho | Efeito |
|---|---|---|---|
| **Bloquear** **[CANON]** | Shield Block: reduz o dano pela **dureza** do escudo | Vai ser atingida por um golpe | Defesa **FIXA**: `VIT × 1 + dureza da arma` (`blockFlatPerVIT` = 1). Não bloqueia magia. Se absorver **TUDO**, o atacante é empurrado **forte** (3 células) para longe e **não** perde a ação nem o resto da fila: a ação em andamento recomeça do zero ou a fila anda 1 tick. *(2026-12-12: era VIT × 0,75; "Desequilibrar" removido)* |
| **Esquiva ágil** **[CANON]** | Nimble Dodge: bônus de defesa contra **um** ataque, declarado antes da rolagem | Vai ser atacada | Esquiva **garantida** (sem rolagem): tira uma fração dos tiles do golpe = AGI × 5% (`dodgeFracPerAGI`), teto 80% (`dodgeFracCap`), mínimo 1 tile. Golpe de 1 tile: a mesma fração vira chance de errar (`AttackResolver.cs:241-254`, usada em `:433`; `SpellResolver.cs:620`; `GameTuning.cs:73-74`). *(Não implementado: +9% de esquiva por ponto de AGI. `dodgeReactionPerAGI` = 0,09 existe no GameTuning marcado como legado e nada o lê: `GameTuning.cs:765-766`.)* |
| **Golpe reativo** **[CANON]** | Reactive Strike | Um inimigo em que você entrou andando sai do seu alcance sem atacar | Golpe de oportunidade (a regra atual) |
| **Interpor** **[CANON]** | Intercept Attack: recebe o dano no lugar de um aliado | Qualquer aliado ao alcance do protetor (**1 andada + VIT**, `GuardPlan`) que vai ser atacado. O alcance e o pedido de Interpor não checam vida nem golpe fatal (`FindInterceptors`/`GuardPlan`, `RoundManager.cs:3418-3430, 3438-3462`). Só a decisão automática das feras olha a vida do protegido (`BeastReactionPolicy.cs:97-104`, `:78`) | O protetor fica **entre** atacante e protegido, encostado no protegido, e leva **todos** os tiles do golpe que pegariam no protegido (o protegido fica com 0 e não defende nem esquiva). Depois do golpe, o protegido recua **3** (forte) e, se o golpe for corpo a corpo, o atacante recua **1** (fraco) para longe do protetor. Custo 2 Stamina, 1 tick. *(2026-12-12)* |
| **Passo reativo** **[CANON]** | Step (sem provocar reação) | Vai ser atacada e há tile livre a até 2 passos que a tira do alcance | Anda até lá e o golpe não a alcança. *(Não implementado: `ReactionKind.Step` existe no enum, `BattleTypes.cs:520`, e `Unit.cs:700` o trata como a animação de esquiva, mas nada produz um `Step` como reação.)* |

### Escolha da defesa **[PROPOSTA]**
A unidade escolhe sozinha: **Passo reativo** se a AGI for pelo menos 4 acima da VIT e houver tile; senão **Esquiva** se AGI ≥ VIT; senão **Bloquear**.

*(2026-12-12, não implementado para o jogador: a unidade do jogador escolhe no menu de reação, com 8 s (`reactionChoiceTime`); sem escolha no prazo, não reage (`RoundManager.cs:3141`). Só as feras e a IA escolhem sozinhas, por `AutoPickReaction` → `BeastReactionPolicy.Pick` (`RoundManager.cs:3478`): com `aiTier ≤ 0` vale `Legacy` (AGI ≥ VIT esquiva, senão bloqueia; `BeastReactionPolicy.cs:106-107`); com `aiTier > 0` vale `PickPure` (`BeastReactionPolicy.cs:68`). `RoundManager.PickDefense` (`:2695`) não tem chamadores.)*

## 3. Dureza por arma **[CANON + PROPOSTA]**
Cada arma tem uma **dureza** (campo `blockHardness`), somada ao Bloquear: espadas 3, machados e cajados 2, varinha 1, arcos 0. **[PROPOSTA]** os valores. No PF2e o escudo também sofre dano; aqui a arma não se desgasta.

## 4. Balanceamento (`scripts/balance_sim.py`)
Bloqueio fixo faz quem bloqueia (VIT > AGI) dominar e o Ágil perder. Para compensar, a ideia era a esquiva de reação subir de 3% para **9%** por ponto de AGI. *(2026-12-12: esse +9% não está no código; a esquiva é AGI × 5% dos tiles, ver a linha da Esquiva ágil. Os percentuais de vitória que constavam aqui (Bruto 50%, Tanque 52%, Ágil 49%, Equilibrado 55%, Ágil AGI 12 37%) vinham de `scripts/balance_sim.py`, que hoje não roda; não verificado, sem reprodução.)* Vale reavaliar o Ágil jogando.

**Requisito (2026-12-12):** toda simulação de IA usada para balancear combate deve simular **Bloquear** e **Interpor**, além de Esquivar e Contra-atacar. `scripts/balance_sim.py` cumpre em dano (roda de novo em 2026-12-13), mas não aplica o empurrão nem o avanço de fila do Bloquear que absorve tudo, e não é referência de regra (ver GDD-005). O simulador do jogo (`Assets/Scripts/AI/Sim/`) simula Bloquear e Interpor quando acontecem no combate (Bloquear: `SimExecutor.cs:447, 469-472`; Interpor: `SimExecutor.cs:830-835`, `FindInterceptor` em `:912`). A IA de planejamento (2026-12-13) **posiciona** a fera para Interpor: `CandidateGen.GuardPrior` dá prioridade à célula de guarda (encostada na aliada frágil ferida e mais perto do inimigo) para Bruto ou Escaramuçador com mais da metade do HP. A reação em si continua sendo decidida quando o golpe chega (`SimReactions.Pick`), pela mesma regra do jogo (`BeastReactionPolicy.PickPure`). Teste: `AiSearchTests.Guard_BruteInFront_MovesToCellBetweenHurtSupportAndEnemy`.

## 5. Ainda não feito
- **Interpor**: para a unidade do jogador há pedido de escolha (`AskReaction` com a opção `Intercept`, `RoundManager.cs:2531-2543`) e ela espera a resposta; só feras e IA disparam sem escolha. **Passo reativo** não existe como reação (ver a tabela). *(2026-12-12: antes dizia que os dois disparavam sozinhos.)*
- Ideias do PF2e que ficaram de fora: **Erguer escudo** como ação, **penalidade de múltiplos ataques**, **Auxiliar** (Aid) e o desgaste do escudo.
- A reformulação dos **golpe poderoso / mirar / passo rápido** (os outros usos da Stamina) não foi feita: pela sua escolha, a Stamina continua como está.
