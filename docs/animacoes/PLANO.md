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
| `dash` (feito em 2026-12-25) | passo relâmpago próprio | 0,2 s de preparo + 0,14 a 0,55 s de voo | Afunda, dispara com o ombro à frente, freia em guarda; `tackle` = trombada de ombro no contato | Agacha, salta esticado e bate com o ombro |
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

## 9. Dash: o padrão para as magias (2026-12-25)

O Marcus aprovou o dash e pediu esta qualidade em todas as magias. O que ele tem:

- **Três tempos no corpo:** preparo no lugar, pose forte segurada no auge, volta à guarda. Um gesto só, adaptado ao que está em cada mão, nos cinco corpos e no urso.
- **Efeitos juntos** (`DashFx.cs`): vultos do corpo (`PangeaAfterimage.shader`), linhas de vento, poeira na saída e na freada, risco no chão e estrela na pancada. Na batalha dos exércitos ficam só a poeira e as linhas da pancada.
- **Peso:** a câmera abre um pouco no arranque (`CameraController.Kick`), treme no contato e o jogo quase para por 0,07 s. Som no arranque e na pancada.
- **Marcos do clipe, iguais em todos:** dispara em 0,20 s, voo segurado de 0,34 a 0,44 s, pé no chão em 0,48 s (`UnitModel3D.DashLaunch`, `DashFlyFrom`, `DashFlyTo`, `DashBrake`).

## 10. Magias físicas (2026-12-26, piloto aprovado)

Primeiro elemento na qualidade do dash. Quatro gestos, sete posturas, cinco corpos e o urso; o desenho percebe sozinho quando o bônus entra, é usado, quebra ou acaba (`UnitModel3D.Prep.cs`), e nada disso é lido pela regra.

| Magia | Gesto (clipe) | Acontece em | À espera | No uso |
|---|---|---|---|---|
| Fúria | encolhe e estoura (`fury_`) | 0,27 s; a arma escurece em 0,58 s | arma negra com raios pequenos | estrela e raios no ponto do golpe |
| Pele de pedra | bate a arma no escudo, na palma, no chão ou no peito (`stone_`) | 0,26 s | aço leve no corpo, forte na arma | acende e solta faíscas; ao quebrar, lascas |
| Escudo mágico | o mesmo gesto (`stone_`) | 0,26 s | igual, em índigo | igual |
| Esquiva perfeita | desliza de lado a lado (`flow_`) | 0,12 s | onda baixa no chão | a onda se levanta e empurra o corpo |
| Teleguiado | sopra ao longo da flecha ou da arma (`aim_`) | 0,30 s | fitas de vento fracas | o vento voa com a flecha ou a magia |

- **Efeitos:** `DashFx.Spells.cs`, na mesma malha do dash. **Metal:** parâmetros `_Metal*` do `PangeaTextured.shader`.
- **Ritmo:** a batalha espera até 0,66 s (`UnitModel3D.PrepBeat`) e a ação seguinte cobre o resto do gesto. Na batalha dos exércitos não espera nem desenha raios, fitas e vultos.
- **Clipes:** `<Corpo>_Fisico.fbx`, feitos em `animar.py` (`furia`, `couraca`, `onda`, `sopro` e os prefixos de cada arma); acertos por corpo em `ajustes_fisico.json`.
- **Teleguiado em magias:** magia à distância mirada numa unidade contorna a cobertura, como a flecha (`SpellResolver.Homes`).

## 11. Música da batalha em camadas (2026-12-26)

Uma música só, em três arquivos do mesmo tamanho que tocam juntos e nunca param (`camada_fundo`, `camada_sopros`, `camada_percussao`, em `Resources/Audio/Local`, fora do git). Cada momento da batalha muda só os volumes (`BattleMusicMix`, ajustes em `BattleMusicProfile`). Golpes não têm música. As camadas saem de `Tools/make_battle_layers.py`.

## 12. Sons das ações (2026-12-26)

`Tools/make_action_sfx.py` monta os sons com gravações livres da Kenney (CC0: Impact Sounds e RPG Audio) e com vento, água, fogo e graves sintetizados. Cada som tem de 1 a 5 tomadas (`sfx_slash`, `sfx_slash_2`...), sorteadas por `AudioManager.PlayNamed` com o tom levemente diferente.

- **No instante certo:** o som da arma começa antes, para o ponto forte dele cair no acerto (`Unit.AttackSoundAt`); o arco toca quando a corda solta. Golpe poderoso toca no acerto, não na preparação.
- **Muita gente junta:** o mesmo som toca no máximo 3 vezes em 0,05 s; passos só com até 16 unidades.

## 13. Magias de fogo (2026-12-26, piloto aprovado)

Segundo elemento na qualidade do dash. Cinco gestos, sete posturas, cinco corpos e o urso. O gesto usa o que está na mão; a magia e o clipe têm os mesmos marcos em todas as armas (`DashFx.FireLaunch`, `DashFx.FireContact`).

| Magia | Mistura | O que acontece | Sai em | Acerta em | Clipe |
|---|---|---|---|---|---|
| Brasa | Fogo | estalo de dedos (ou risca a arma): a faísca corre num risco e o alvo explode em chamas | 0,24 s | 0,45 s | `snap_` |
| Explosão | Fogo + Ar | a esfera chega, puxa o ar, um instante quieto, cúpula de fogo e onda de choque | 0,20 s | 0,64 s | `burst_` |
| Vapor | Fogo + Água | a gota vai ao alto, um fio de fogo a esquenta, ela vira fumaça que desce e fica na área enquanto a zona durar | 0,18 s | 0,78 s | `boil_` |
| Magma | Fogo + Terra | o braço vira lava e solta um punho em arco, que espirra e se espalha | 0,36 s | 0,66 s | `magma_` |
| Chama arcana | Fogo + Magia | círculo mágico, o fogo violeta estica numa lança e atravessa o alvo | 0,38 s | 0,47 s | `lance_` |

- **O dano cai quando o fogo chega:** a batalha espera `DashFx.Cast.Landed` (`RoundManager.WaitFire`). Enquanto alguém escolhe se esquiva, a magia espera um passo antes (`Hold`).
- **Tamanho:** tudo cresce com o raio da área e a Potência (`DashFx.FireGrow`, `BlastRadius`); magia maior tem gesto um pouco mais lento e câmera mais forte. As misturas são maiores que as células da regra, menos a poça e a nuvem, que cobrem exatamente as células (`FireZone`).
- **Queimando:** borda do corpo em brasa, chaminhas, fumacinha e faíscas; acende quando o fogo tira vida. **Lâmina em brasa** (Fúria): arma incandescente, chamas e arco de fogo no golpe. `UnitModel3D.Fire.cs`.
- **Efeitos:** `DashFx.Fire.cs` (peças) e `DashFx.FireSpells.cs` (as magias), numa segunda malha com o sombreador `PangeaFire`; o punho usa `PangeaMagma`. `PangeaNoise.hlsl` tem o ruído e a luz do fogo que pinta o chão e os corpos (`_PangeaFirePos`).
- **Clipes:** `<Corpo>_Fogo.fbx`, feitos em `MagoBlender/scripts/fogo.py` (`estalo`, `implosao`, `fervura`, `punho`, `lanca` e os prefixos de cada arma). Urso em `clips.py`.
- **Formato compacto:** os 35 gestos de cada corpo não entram no jogo como clipes da Unity (somavam 27 MB e a versão web passava de 100 MB). `PoseBank` guarda as poses em `<Corpo>_Fogo.asset` (uns 0,45 MB por corpo). Mudou o FBX: menu Pangea/Animações/Empacotar as magias de fogo; `FireAnimTests.PackedPoses_MatchTheOriginalClips` falha se o arquivo ficar velho. Os próximos elementos devem usar o mesmo formato.
- **Batalha dos exércitos:** sem gesto, sem espera e com poucas peças (`DashFx.Light`).

## 14. Mira das magias (2026-12-26)

Pedido do Marcus: "o planejamento das magias também tem que seguir o padrão da ação de ataque e movimento". `PlanningController.Spell.cs` desenha a área de alcance com contorno na cor do elemento, a pegada de cada alvo, a linha até o ponto, as células de verdade e a etiqueta com quem ela pega. Âmbar tracejado = sai, mas com aviso (fora do alcance, no vazio, parede no caminho, lava que pega alguém do time). A conta é `PlanSimulator.SpellAim`, a mesma dos passos na fila, que agora também avisam. Shift enche a fila, como em Atacar. A Muralha usa o mesmo desenho.

## 15. Magias em objetos (2026-12-26)

Pedido do Marcus: "deveria ser possível tentar quebrar objetos com magias". Antes a mira só aceitava lugar onde um corpo cabe, e a magia de alvo único saía "sem alvo".

- **Quais ferem:** as de dano, empurrão e corte de passo (Brasa, Jato d'água, Lasca de pedra, Rajada, Explosão, Chama arcana) e o Magma, uma vez, ao cair. Vapor, Lama e Tempestade de areia podem cobrir um objeto, sem ferir. Bálsamo e Maré mental não miram objetos.
- **Dano:** o de sempre, 1 + INT por objeto, uma vez por magia. O elemento fraco triplica, o resistente cura, e fogo em madeira deixa em chamas (`BlockElements`).
- **Onde bate:** na face do objeto virada para quem conjura (`ShotLine.BlockedToObject`). Árvore, parede ou outra crista no caminho segura a magia e apanha no lugar. Prévia, regra e desenho usam a mesma conta (`SpellResolver.ObjectAim`).
- **Mira:** o objeto inteiro vale se a face está ao alcance, e a beirada dele também (raízes e copa passam do tronco). A etiqueta diz a vida e quanto tira: "Queima a árvore (30/30): tira 18 e deixa em chamas".
- **Rede:** a regra mudou, então `NetProtocol.Version` foi para 9.
- **IA:** ainda não mira objetos de propósito.

## 16. Magias de água (2026-12-26, piloto aprovado)

Terceiro elemento na qualidade do dash. Quatro gestos, sete posturas, cinco corpos (28 por corpo) e o urso, no mesmo sistema das magias de fogo.

| Magia | Mistura | O que acontece | Sai em | Acerta em | Clipe |
|---|---|---|---|---|---|
| Jato d'água | Água | a água gira na mão ou na arma, aperta e sai num jato fino que estoura no alvo | 0,32 s | 0,42 s | `jet_` |
| Jato com Onda | incremento | a água se junta no peito do alvo e estoura, jogando ele para trás | 0,32 s | 0,66 s | `jet_` |
| Bálsamo | Água + Terra | fitas de água clara envolvem cada aliado que a regra cura e somem no corpo; cruzes e gotas de luz sobem | 0,34 s | 0,92 s | `cure_` |
| Lama | Água + Ar | batida no chão, a umidade corre até a área e o chão amolece; fica no campo e sobe pelas pernas | 0,34 s | 0,64 s | `mire_` |
| Maré mental | Água + Magia | onda na cor de Mana e chicotes que agarram; a Mana volta para quem conjurou | 0,36 s | 0,62 s | `tide_` |

- **Estilo:** água desenhada, em faixas de azul com espuma branca. A Maré mental usa a cor de Mana do Escudo mágico, a pedido do Marcus.
- **Tamanho:** cresce com Área, Potência e, desde agora, Alcance (`DashFx.FireGrow`, também no fogo). Alvo longe: o voo leva até o dobro do tempo (`Farness`), para a magia ser vista atravessando o campo; até 2,4 corpos de distância nada muda.
- **Bálsamo por sub-tiles** (2026-12-26, pedido do Marcus): a área sai do corpo mirado, não do centro dele, e cada um é curado pela parte das casas cobertas, como no dano (`SpellResolver.HealArea` e `HealShare`). O alvo recebe a cura inteira; um aliado encostado de lado, 4 de 16 casas; cada nível de Área cobre mais uma fileira. A etiqueta da mira diz a parte: "Cura Ana e Beto (4 de 16)".
- **Lama no campo:** `FireZone` desenha lava, fumaça e lama pelo tempo exato da zona.
- **Encharcado:** pele molhada (`_WetBody`), pingos, pocinha nos pés, respingo no passo e fitas de água nas pernas. Água ou Bálsamo em quem está queimando soltam vapor.
- **Arquivos:** `DashFx.WaterSpells.cs`, `UnitModel3D.Water.cs`, `PangeaWater.hlsl` (dentro do `PangeaFire.shader`); gestos em `MagoBlender/scripts/agua.py` e `UrsoBlender/scripts/clips.py`; poses em `<Corpo>_Agua.asset` (`WeaponClips.Water`), pelo menu Pangea/Animações/Empacotar as magias.

## 17. Magias de terra (2026-12-26, piloto aprovado)

Quarto elemento na qualidade do dash. Três gestos, sete posturas, cinco corpos (21 por corpo) e o urso, no mesmo sistema das outras.

| Magia | Mistura | O que acontece | Sai em | Acerta em | Clipe |
|---|---|---|---|---|---|
| Lasca de pedra | Terra | lascas se arrancam do chão, giram na mão e saem em três rajadas; depois fincam em volta dos pés (passo cortado) | 0,34 s | 0,70 s | `shard_` |
| Lasca com Estilhaços | incremento | as lascas batem no alvo e saltam para cada inimigo colado nele | 0,34 s | 0,70 s | `shard_` |
| Tempestade de areia | Terra + Ar | areia gira sobre a mão, é jogada em arco e abre uma roda alta e densa que fica no campo | 0,42 s | 0,80 s | `sand_` |
| Muralha | Terra + Mágico | círculos de Mana no chão, blocos sobem um a um e pedras de Mana se encaixam nas frestas | 0,40 s | 0,52 s | `wall_` |
| Espinhos (Pele de pedra) | incremento | pontas de metal nos ombros e braços; saltam uma vez na direção de quem bateu | no golpe | no golpe | `block` |

**Regras decididas pelo Marcus:** Estilhaços ferem metade do dano (arredondado para cima) em quem está encostado, e só o alvo perde o passo. Espinhos valem em todo golpe corpo a corpo que acerta, mesmo se a barreira segurar tudo. A Tempestade faz errar 50% de tudo que é tiro ou magia de alvo único. Alcance dá +2 células por nível, como o texto.

**Parede do mapa e Muralha têm a mesma fraqueza:** Ar tira o triplo, Terra conserta, e Fogo seguido de Água (ou o contrário) no mesmo round racha a pedra: o segundo tira o triplo (`BlockElements.Stone`).

### A Muralha

- **Erguer** (1 de Mana, 3 ações): em linha (dois cliques), em anel (um clique; num corpo, fecha em volta e segue ele até a magia sair) ou em pilares (um clique por bloco). R troca o formato. Blocos de 4×4: três quartos de 3 + INT, de 3 a 15; +2 por nível de **Mais blocos**. Vida `20 + 4 × INT`, +50% por nível de Potência. O anel sempre fecha: com menos de 8 blocos, a vida total é dividida. Dura 2 rounds, +1 por nível de Duração. Altura de 8 a 10 níveis, a de um corpo em pé.
- **Quem está no lugar:** aliado sobe junto, encaixado num bloco; inimigo sai para o lado e leva `2 + INT`. Sem lugar para o inimigo, o bloco não sobe. Objeto, vazio ou outra parede: o bloco é pulado.
- **Em cima:** anda de bloco em bloco e desce para qualquer lado sem dano. Ninguém sobe andando nem por Dash; o Passo do vento cai em cima (seção 18). Ela não serve de escada para o alto das paredes do mapa.
- **Usar de novo numa parede sua** (mesmo custo): **empurrar** (3 células para o lado escolhido; leva quem está em cima, arrasta e fere quem está na frente; para inteira antes do que não sai do lugar) ou **explodir** (`2 + INT` em cada inimigo encostado).
- **Espinhos na parede:** inimigo encostado no fim do round, ou jogado contra ela, leva 1 por nível.
- **IA:** a fera presa num anel bate no bloco mais fraco, ou sai com o Passo do vento se souber. Magia de área e cura também param na parede no simulador, como no jogo.
- **Planejamento:** com uma Muralha na fila, as miras leem o campo como ele vai estar (`GridManager.WallDream`, `PlanSimulator.Ahead`): dá para explodir a parede e andar pelo buraco no mesmo round.
- **Rede:** `NetProtocol.Version` 10. A parede entra no plano, no hash e no snapshot; quem reconecta depois de o mapa crescer refaz as mesmas faixas (`MapExpansion.Replay`).
- **Desenho:** o terreno embaixo não muda na tela. Cada bloco é uma malha própria (`DashFx.Walls.cs`, `PangeaWall.shader`): racha com o dano, desliza, afunda no fim do tempo ou estoura. A regra muda na hora e avisa o desenho por `WallFx`; nada volta de lá.
- **Arquivos:** contas em `WallPlan.cs`; regra em `SpellResolver.Walls.cs`; terreno em `GridManager.Walls.cs`; mira em `PlanningController.Wall.cs`; simulador em `SimExecutor.Walls.cs`; testes em `WallTests.cs`.

- **Estilo:** pedra facetada (`DashFx.Rocks.cs`, `PangeaRock.shader`) e areia em faixas (`PangeaEarth.hlsl`); gestos em `MagoBlender/scripts/terra.py` e `UrsoBlender/scripts/clips.py`; poses em `<Corpo>_Terra.asset`; sons em `Tools/make_action_sfx.py`.

## 18. Magias de ar (2026-12-27)

Quinto elemento na qualidade do dash. Três gestos, sete posturas, cinco corpos (21 por corpo) e o urso.

| Magia | Mistura | O que acontece | Sai em | Acerta em | Clipe |
|---|---|---|---|---|---|
| Rajada | Ar | o vento entra em espiral na palma (ou na ponta da arma), tudo para um instante, estoura num anel e sai como broca, que agarra o alvo e o leva girando | 0,42 s | 0,56 s | `gust_` |
| Rajada com Furacão | incremento | a broca atravessa o alvo e segue em linha | 0,42 s | 0,56 s | `gust_` |
| Rajada com Puxar | incremento | o mesmo golpe, e a mão volta fechada arrastando o vento e o alvo | 0,42 s | 0,56 s | `pull_` |
| Passo do vento | Ar + Mágico | agacha com o vento girando nos pés, dispara para o céu esticado como um risco, some, um risco cruza o céu e ele cai com uma onda de vento | 0,30 s | some em 0,44 s, pousa em 0,70 s | `step_` |
| Pressa | incremento | laços de vento nos pés e caracóis atrás enquanto anda | ao cair | dura rounds | |

**Escolhas do Marcus:** Rajada = palma de ar + furacão deitado. Passo do vento = Tactical Retreat (Divinity) + salto do céu. Vento = fitas brancas desenhadas com ponta em caracol, folhas e pétalas, penas de luz e o ar que treme, tudo junto. Regras no GDD-019 e no GDD-004 (terreno alto).

- **O relógio do salto:** a regra muda o corpo de lugar quando ele some (`DashFx.SkyGone`); a batalha espera `SkyDown` para o tremor e para a Onda empurrar. A viagem no alto demora mais quando o destino é longe. `UnitModel3D.SkyPose` só mexe no modelo, nunca na posição da unidade.
- **Batida:** `DashFx.Slam` no contato: estrela, poeira, folhas que caem da árvore.
- **Arquivos do desenho:** `DashFx.AirSpells.cs`, `UnitModel3D.Air.cs`, `PangeaAir.hlsl` (fita, folha, pena e ar que treme, na mesma malha do `Pangea/Fire`); gestos em `MagoBlender/scripts/ar.py` e `UrsoBlender/scripts/clips.py`; poses em `<Corpo>_Ar.asset`; sons `sfx_wind_*` em `Tools/make_action_sfx.py`.
- **Arquivos da regra:** `PushRule.cs` (empurrão com batida), `WindRule.cs` (pouso, Pressa e Onda), `GridManager.Tops.cs` (em cima das coisas), `Map/HighGround.cs` (patamares). Jogo, simulador da IA e prévia chamam as mesmas contas.
- **Rede:** `NetProtocol.Version` 11.
- **Velocidade do jogo:** `SlowMotion.cs` é a única porta para `Time.timeScale` na batalha. Pausa do golpe, câmera lenta da Explosão, da trombada, da reação e da esquiva pedem uma velocidade e depois a soltam; vale a mais lenta, e sem nenhuma é 1. Antes, duas delas juntas podiam prender o jogo a 25%.
- **IA:** fera sem como alcançar quem está no alto bate no que o sustenta (Muralha, parede do mapa ou objeto), por `GridManager.BreakAim`.

## 19. Visão arcana (2026-12-27)

A última magia do elemento Mágico, na qualidade do dash. Um gesto, sete posturas, cinco corpos (7 por corpo) e o urso.

| Momento | O que acontece | Quando | Clipe |
|---|---|---|---|
| Preparo | a cabeça baixa e a luz corre para a testa | 0,14 s | `sight_` |
| Terceiro olho | os braços se abrem, o corpo flutua sobre uma roda de runas, o olho se abre na testa e o olho gigante de runas se abre atrás | 0,34 s | |
| Pulso | um anel de luz varre o chão; a pupila gigante percorre o campo e pisca | 0,62 s | |
| Volta | o corpo pousa; fica um olho pequeno sobre a cabeça, que olha para quem está apontado ou agindo | 1,20 s | |

**Escolhas do Marcus:** terceiro olho + grande olho arcano. Fantasma que encena, um em cada parada, rastro de vultos e destaque ao apontar, tudo junto. Violeta com a borda na cor do time. No round, um fantasma um passo à frente. Todos veem o olho sobre a cabeça, inclusive o das feras.

- **Leitura do plano:** `Planning/GhostSteps.cs` lê o rascunho (`PlanDraft`) no planejamento e a fila de verdade no round, com as contas da prévia do próprio jogador (`PlanSimulator.Single`): Pressa, Teleguiado, empurrões e Muralha do próprio plano contam para o que vem depois. No round, os corpos entram onde vão estar quando a andada deste tick acabar. Golpe ou magia que a regra não deixaria sair (alvo longe, parede no caminho) não pinta casas. Não guarda nem muda nada.
- **Desenho no campo:** `PlanGhosts.cs`. O fantasma que encena é uma cópia do corpo com as armas (`UnitModel3D.MakeGhost`), que toca os mesmos clipes; os parados e os vultos são malhas prontas, sem esqueleto. Quem age sem sair do lugar não ganha fantasma parado: o corpo de verdade já está lá.
- **Dúvida da fera:** enquanto o rascunho não está travado, o fantasma treme em fatias, mais quanto menor a confiança. Rascunho com as mesmas ações não refaz o desenho.
- **Quem vê:** `RoundManager.Sight.cs`. Só aparece para quem tem a visão, com as mesmas opções da sala que já valiam para a barra de ticks, e até `visionMaxRows` planos (os mais perto). No round vale também a opção `visionRevealsAllQueues`. No celular e na batalha dos exércitos não há vultos e só o apontado encena.
- **Sombreadores:** `Pangea/PlanGhost` (corpo + contorno por casca) e `PangeaArcane.hlsl` (olho, runas e fio, na malha do `Pangea/Fire`).
- **Regra:** `SightRule.cs` (Visão compartilhada e Premonição), igual no jogo e no simulador.
- **Arquivos do gesto:** `MagoBlender/scripts/magico.py`, `UrsoBlender/scripts/clips.py`; poses em `<Corpo>_Magico.asset`; sons `sfx_sight_*` em `Tools/make_action_sfx.py`.
