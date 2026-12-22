# Animações do zero — plano

Decisão do Marcus (2026-12-21): o urso com animações humanas ficou ruim. As animações do jogo e do urso serão refeitas do zero.

- **Marcus** cria as animações no Tripo (Agentic Canvas / Studio).
- **Claude** só guia, com pesquisa e prints do Marcus. Não gera nada no Tripo sem pedido novo.
- **Opus** fez este plano. **Haiku** implementa, uma animação por vez, na ordem da seção 5.

## 1. Modelos

Cópias para subir no Tripo: `~/Downloads/pangea-modelos-tripo/`

| Grupo | Modelos |
|---|---|
| Personagens (rig humanoide) | AventureiroFbx, GuerreiroFbx, TanqueFbx, ArqueiraFbx, MagoFbx |
| Corpo a corpo | Hatchet, IronAxe, WoodenSword, IronSword |
| À distância | ShortBow, LongBow, WoodenStaff, ArcaneStaff, Scepter, ApprenticeWand |
| Mão esquerda | Shield |
| Monstros | UrsoFbx (rig humanoide, 63 MB); Monster, MonsterAlpha e MonsterStalker (.obj antigos, sem esqueleto) |

## 2. Regras para toda animação

- **Um gesto por clipe**, com 1 a 3 s. O jogo estica ou encurta para caber no tempo da ação.
- **Preparo, impacto, volta.** Anotar em que segundo está o impacto: o jogo alinha esse instante com o dano.
- **Começa e termina na pose de parado** (menos morte e loops).
- **Sem sair do lugar.** Quem anda é a unidade; o jogo prende o quadril em X/Z.
- **Loops** (parado, andar, correr, conjurar): o último quadro igual ao primeiro.
- **Leitura de longe:** a câmera olha de cima (30°). Gestos grandes, silhueta aberta, nada só com os dedos.
- **Nome do clipe:** `humano_<acao>` ou `urso_<acao>`, iguais aos da seção 3.

## 3. Ações

"Hoje" = o que o jogo toca agora. "Tempo" = duração na tela. Prompts em inglês, prontos para colar.

### 3.1 Movimento

| Ação | Hoje | Tempo | Humano | Fera (urso) |
|---|---|---|---|---|
| `idle` | clipe | loop | Respira em guarda, peso trocando de pé | Respira pesado, cabeça baixa balançando, fareja |
| `walk` (até 5 casas) | clipe | 0,2 s por casa | Passo firme, atento | Bamboleio pesado, ombros rolando |
| `run` (6+ casas) | clipe | 0,12 s por casa | Corrida inclinada para a frente | Galope ou investida curvada |
| `squeeze` (vão estreito) | de lado, por código | 1 tick ou mais | De lado, costas na parede, passo arrastado | Encolhe os ombros e se arrasta empurrando |
| `dash` | clipe de pulo | 0,45 s | Arranque baixo, ombro à frente | Bote com as duas patas |
| `windstep` (teleporte) | nada próprio | curto | Gira e some, reaparece agachado | Vira um vulto, reaparece rosnando |

### 3.2 Ataque (1,3 s; impacto aos 0,6 s)

| Ação | Armas | Humano | Fera (urso) |
|---|---|---|---|
| `slash` | espadas | Corte horizontal largo, com o tronco | Patada horizontal com garra |
| `chop` | machados | De cima para baixo, com o peso do corpo | Ergue as duas patas e esmaga |
| `thrust` | cajados, cetro, varinha | Aponta a arma e dispara | não usa |
| `shoot` | arcos | Puxa até o queixo e solta | não usa |
| `bite` | — | não usa | Avança a cabeça e morde, sacudindo |
| `unarmed` | sem arma | Soco direto | não usa |
| `power` (golpe poderoso) | todas | Preparo maior, impacto com passo | Fica alto, ruge e bate |

### 3.3 Reações

| Ação | Hoje | Tempo | Humano | Fera (urso) |
|---|---|---|---|---|
| `hit` | clipe | 0,28 s | Tronco recua, cabeça vira | Encolhe e rosna |
| `block` | por código | 0,7 s | Escudo ou arma atravessada, joelhos dobrados | Cruza as patas na frente da cara |
| `dodge` | clipe de pulo | 0,38 s | Passo lateral rápido, corpo baixo | Salto curto para o lado |
| `counter` | usa o ataque | 1,3 s | Desvia e devolve num gesto só | Agarra e dá patada curta |
| `intercept` (Interpor) | usa o bloqueio | 0,7 s | Entra na frente, braços abertos | Entra de peito e ruge |
| `pushed` | nada próprio | curto | Desequilibra, braços girando | Derrapa com as garras no chão |
| `death` | clipe | cerca de 2,2 s | Joelhos cedem, cai de lado | Cambaleia e tomba de lado |

### 3.4 Magia e apoio

| Ação | Hoje | Tempo | Humano | Fera (urso) |
|---|---|---|---|---|
| `cast_loop` (preparo) | clipe | loop | Mãos juntando energia no peito | Curvado, patas no chão, corpo tremendo |
| `cast_release` (projétil: Brasa, Jato, Lasca, Rajada) | clipe | 0,40 s | Empurra a palma à frente | Rugido à frente |
| `cast_ground` (área e Muralha) | igual ao projétil | 0,40 s | Bate a mão no chão | Bate as duas patas no chão |
| `cast_buff` (Fúria, Pele de pedra, escudos) | clipe de vitória | 0,55 s | Punhos fechados, corpo contrai e abre | Ergue-se e bate no peito |
| `concentrate` (Mana) | sem gesto próprio confirmado | ação | Olhos fechados, mãos abertas | Senta e respira fundo |
| `breathe` (Stamina) | sem gesto próprio confirmado | ação | Mãos nos joelhos, ofega | Ofega, língua de fora |
| `potion` | sem gesto próprio confirmado | ação | Bebe do frasco | não usa |
| `victory` | clipe | 3 s | Ergue a arma | Ruge para o céu |

Total: 27 clipes humanos e 24 de urso. Armas da mesma família dividem o clipe.

## 4. Prompts do piloto

- `humano_slash` (2 s): *A person stands in a combat stance, winds up to the right, then swings a one-handed sword in one wide powerful horizontal slash, and returns to the combat stance. Feet stay in place.*
- `urso_slash` (2 s): *A person with a heavy hunched beast posture, arms hanging low, raises the right arm high and rakes it across in one wide heavy claw swipe, then drops back to the hunched posture. Feet stay in place.*
- `urso_idle` (4 s): *A person with a heavy hunched beast posture, arms hanging low, breathes slowly and deeply, shoulders rising, head swaying low from side to side.*

O texto-para-movimento parece ser feito para gente, então o pedido do urso descreve uma **pessoa com postura de fera**.

## 5. Ordem de trabalho

1. **Piloto (3 clipes):** os da seção 4. Se o urso ainda parecer uma pessoa fantasiada, parar e decidir a seção 6.
2. **Básico humano:** idle, walk, run, slash, chop, hit, death.
3. **Básico do urso:** idle, walk, run, slash, bite, hit, death.
4. **Combate:** thrust, shoot, block, dodge, power, counter, intercept.
5. **Magia:** cast_loop, cast_release, cast_ground, cast_buff.
6. **Resto:** squeeze, dash, windstep, pushed, concentrate, breathe, potion, unarmed, victory.

## 6. Se o piloto do urso falhar

- **A. Urso de quatro patas:** gerar um modelo já de quatro e usar rig de quadrúpede. Na nossa conta só existe o preset de andar, e o único movimento por texto que tentamos nesse rig falhou. O resto seria animado à mão no Blender.
- **B. Animar o urso atual no Blender,** com o rig que ele já tem.

## 7. Para o Haiku: implementação de cada clipe

Antes: `isPlaying` tem que ser falso (conferir sozinho, primeiro) e `git status` conferido. Commit só com o OK do Marcus.

**Preparação, uma vez:**
1. `ClipAnimator` hoje tem uma biblioteca só, comum a todos os corpos (`LibraryPaths`, `Clip(name)`). Permitir prefixo por corpo: procurar `urso_slash`, depois `humano_slash`, depois o clipe antigo. O jogo nunca pode ficar sem animação.
2. Tabela de tempos por clipe (início, impacto, fim) no lugar dos números fixos de `UnitModel3D.ClipForAttack`.
3. O urso entra como ator em `AnimationStage.Actors`, para o Marcus ver no visualizador de animações.
4. Reduzir a malha do urso: o FBX tem 63 MB, contra cerca de 1 MB dos personagens.

**Por clipe:**
1. FBX em `Assets/Resources/Animations/`, Rig Humanoid, clipe com o nome da seção 3, Loop Time só nos loops.
2. Preencher a linha na tabela de tempos com o impacto que o Marcus anotou.
3. Ligar no gesto em `UnitModel3D.AnimateClips`. Remover o ajuste por código que o clipe substitui (por exemplo `DrawBow` e a pose do bloqueio).
4. Compilar, rodar os testes EditMode e gerar um render com a câmera do jogo.
5. Marcus aprova no jogo; só então passar ao próximo clipe.

**Parar e perguntar** se o clipe exigir mudar regra de combate, tempo de tick ou rede.

## 8. Humanoides por arma (plano de 2026-12-22, ainda não começado)

O urso já está na Unity com 17 ações, animado no Blender por script. O Marcus quer as mesmas ações nos humanoides, **diferentes para a arma em cada mão**. Aguarda o ok dele para começar.

**Conta: cerca de 122 animações**

| Grupo | Conta | Total |
|---|---|---|
| Ações sem ataque, por postura | 13 × 7 posturas | 91 |
| Ataques, por tipo de arma | 4 × 7 tipos | 28 |
| Golpe da mão esquerda (duas armas) | espada, machado, varinha/cetro | 3 |

- **13 ações sem ataque:** parado, andar, correr, dano, defesa, Interpor, esquiva, Dash, empurrado, espremer, preparo de magia, comemoração/magia física, morte.
- **4 ataques:** golpe 1, golpe 2, poderoso, contra-ataque (1,3 s; o impacto acompanha `attackImpactAt`).
- **7 posturas:** desarmado, uma arma, arma e escudo, duas armas, machado de 2 mãos, cajado, arco.
- **7 tipos de arma:** desarmado, espada, machado de 1 mão, varinha/cetro, machado de 2 mãos, cajado, arco.
- **Como:** Blender por script (sem créditos do Tripo); pernas reaproveitadas entre posturas; clipes Humanoid servem aos 5 personagens.
- **Piloto sugerido (a confirmar):** Aventureiro com espada e escudo: parado, andar, ataque, defesa, Interpor. Aprovado o estilo, o resto em lotes por postura.
