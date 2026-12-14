# Redesenho do planejamento: onde paramos (2026-12-13, etapas 1 a 10 commitadas)

Estado conferido por `git` em 2026-12-13 (não por memória de agente):
- Branch `rusted`, commitada e enviada: `7881ebb` (etapas 1 a 10 + HUD 25% menor) e `7d30205`
  (fantasmas do planejamento sobem com a expansão; `PangeaPanelSettings` sem textura órfã).
- PR aberta: <https://github.com/RustedBR/pangea-skirmish/pull/123> (base `master`), 88 arquivos, +9127/−1440,
  MERGEABLE. A branch está 1 commit atrás do `master` (merge da #121).
- Na árvore suja sobraram só `Assets/Scenes/Battle.unity`, `Assets/Scenes/MainMenu.unity` e
  `InitTestScene9a073bd6-2323-4555-9db5-929726e5a7da.unity` (+`.meta`), este último lixo de teste.
- Unity do projeto: **6000.6.6f1** (`ProjectSettings/ProjectVersion.txt`, commit `c35ab37`).
  `docs/engine-reference/unity/VERSION.md` e o `AGENTS.md` ainda dizem 6000.5.1f1.
- 204 métodos `[Test]` no EditMode (233 casos com os parametrizados). PlayMode (11 arquivos) não roda
  desde antes das etapas 7 a 10.

Arquivos desta pasta:
- `redesign-spec.md`: especificação aprovada pelo Marcus.
- `plan-final.md`: regras, correções e decisões do plano de 16 etapas (os caminhos /tmp citados nele agora estão aqui).
- `mapplan.json`: mapa do código, as 16 etapas (`plan.stages`) e a crítica (`critique`).
- `Prototipo.dc.html` e `CelularPrototipo.dc.html`: protótipos aprovados (o JS é a referência de comportamento).

## Estado
- Etapa 1 (contas puras em `Assets/Scripts/Planning/`, com testes): feita.
- Etapa 2 (área de Andar/Dash desenhada no chão, `GroundOverlay`): feita.
- Etapa 3 (hover novo: pegada, linha tracejada, etiqueta, avisos, separação): feita; 214 testes EditMode passando (depois do Dash em qualquer ângulo também).
  Entrou junto o hover do Dash, Passo do vento e Passo rápido (`PlanFieldMarks`, `PlanPreview.Dash/Teleport`).
  O losango antigo (`_cursorGhost`) saiu. **Falta o Marcus testar no jogo.** Vi em Play só o Andar livre e o Dash
  fora da linha reta; não vi: longe demais, em cima de unidade, empurrão do Dash, Passo do vento, Passo rápido,
  nem o clique que põe na fila.
- Etapa 4 (Atacar armado: faixa vermelha, pegadas dos inimigos, forma real, etiqueta, R gira, clique fora recusa):
  feita, compila, 214 testes EditMode. **Falta o Marcus testar no jogo** (nada visto em Play).
  Saíram o modo `AttackTilePicking`, o anel de alcance antigo e as etiquetas de dano sobre as cabeças na mira.
  Tecla 2 repetida ainda gira o golpe (muda só na etapa 7).
- Etapa 5 (passos da fila no campo): feita, compila, 225 testes EditMode. **Falta o Marcus testar no jogo** (nada
  visto em Play). Novos: `Planning/PlanSimulator.cs`, `Planning/PlanEditor.cs`, `PlanningController.Field.cs`
  (`RedrawPlan`, o único desenho do plano). Saíram os fantasmas antigos, os números flutuantes, o rótulo "fim do
  plano" e o "Andar com a fila cheia cancela tudo" (agora só avisa). Aviso de parar em cima de alguém só vale para
  a ÚLTIMA parada.
- Etapa 6 (nada entra na fila sem ação armada; Enter/Backspace em qualquer modo; Esc só desarma; Mudar destino
  com prévia; Shift+clique enche ataques; chip ↔ bloco): feita, compila, 225 testes EditMode. **Falta o Marcus testar.**
  Não escrevi o `PlanningFieldTests` (PlayMode) do plano. Tecla 2 repetida ainda gira o golpe (etapa 7).
  O aviso do clique fala "barra de baixo"; o texto "doca (1 a 6)" só vale quando a doca nova existir.
- Etapa 7 (doca única com status e chips; slots 1..6 com Poção na 6; Confirmar/Desfazer/Limpar; repetir a
  tecla 2 desarma; câmera ignora rolagem e borda sobre a HUD): feita, compila, 225 testes EditMode; layout medido
  numa janela do editor a 1280x720. **Falta o Marcus testar.** Ficou de fora: arte panel-clean em 9-slice na doca
  (usa a moldura `bh-window`), botão `ui-btn-teal-compact` (o arquivo do handoff é um JPEG sem transparência) e os
  testes PlayMode de doca. A Postura fica na coluna direita, sem tecla, até a etapa 13.
- Ajuste pedido após a etapa 7 (vazio no meio da doca): fila estica na altura da doca, fontes maiores, nome
  dentro do bloco, resumo "Fim do plano" e motivos dos "!" embaixo. O Marcus disse "Ficou melhor".
- Etapa 8 (colunas AÇÃO 1..4, fileiras de até 2 inimigos com "?" (`Planning/EnemyIntel.cs`), "Você", "livre",
  × por passo, arrastar para reordenar, dicas de mouse consertadas via `log-tooltip`): feita, compila, 229 testes
  EditMode; doca renderizada fora do Play. **Falta o Marcus testar** (arrastar e × só dão para ver no jogo).
  `UiLayoutTests` atualizado ("Você", 4 colunas) mas não rodado. `tickBarPlanEnemyRows = 2` no GameTuning.
- Retorno do Marcus na etapa 8: o arrasto não mostrava nada. Agora há cópia do bloco seguindo o mouse, barra
  dourada no destino, origem apagada e pontinhos nos blocos arrastáveis. Falta ele testar.
- Pedidos depois do arrasto (que ele "gostou MUITO"): sem "!" no bloco; ação que não sai fica em negrito e
  itálico (`PlanStep.Blocked`; alvo de unidade fora do alcance agora avisa), os outros avisos só em laranja.
  Motivos, linha do topo e dica do mouse em 19px (escolha dele).
- Ele apontou que não dava para pôr ação atravessando o round: a regra sempre permitiu (basta 1 casa livre), mas
  a etapa 8 tinha tirado as colunas do próximo round. Voltaram (`tickBarNextRoundTicks`), com linha dourada no
  fim do round e aviso no resumo. Decisão dele depois de ver: as casas 5, 6... só aparecem à medida que o plano
  precisar (sem colunas vazias do próximo round).
- Etapa 9 (cartão da unidade, `BattleHUD.UnitCard.cs`): retrato 2D por modelo (sem arte = inicial do nome),
  postura só leitura, Vida/Mana/Stamina "agora → fim do plano" com poções (`Unit.ProjectCard`, só exibição;
  `Loot.PotionGain` é a conta única). A ficha não abre mais sozinha (clicar na unidade ainda abre). Histórico
  desceu e agora depende só do Esc. Feita, compila, 233 EditMode; desenho conferido sem Play. **Falta testar.**
- Etapa 10 (`BattleHUD.RoundPlate.cs`): placa "ROUND n · ESTADO  N s" (vermelho com `timerWarningSeconds` = 10,
  "pausado" quando o relógio para), Sair no canto superior direito, faixa sob a placa com "Faltam confirmar" (tinha
  sumido na etapa 8, junto do cabeçalho) e "Plano confirmado. Aguardando: …" + Desconfirmar. Desconfirmar garante
  3 s no relógio. A placa agora aparece também no celular. Feita, compila, 233 EditMode; desenho conferido sem
  Play. **Falta testar** (a faixa só existe no multiplayer).
- Cenário de teste **Pangea Skirmish > Project > Cenário: Batalha grande** (`Debug/BattleScenario.cs`): todos
  contra todos, você de Arqueiro contra Fera, Guerreiro e Mago, cada um planejado pela busca de IA das feras.
  Feito para testar o planejamento com briga de verdade; **ainda não jogado**.
- 2026-12-13: HUD da batalha 25% menor (`hudScalePercent` = 75 no tuning; `UI/HudScale.cs`,
  `BattleHUD.Scale.cs`). Painel novo da batalha precisa de `UI.HudScale.Shrink`; conta com `layout.width/height`
  precisa multiplicar por `HudScale.Factor`. No celular fica em 100%. **Falta testar em jogo** (dicas, arraste,
  janela de reação, magias, inventário).
- Etapa 11 (`EnemyIntel.AttackTick`, linha `ataca você na ação N` / `alcança você` na placa do inimigo):
  feita, compila, 237 testes EditMode (4 novos em `EnemyIntelTests`); placa renderizada fora do Play nas duas
  frases. O aviso do planejamento (`BuildPlanHints`) deixou de ler os rascunhos e passou a usar o
  `EnemyIntel`, com a **ação do round** (antes somava `_tlTick`, tick global, e não batia com o "AÇÃO n" da
  régua). A placa só mostra durante o planejamento (`PlanningController.ControlledUnit`). **Falta o Marcus
  testar** (o cenário Batalha grande serve; `Fera`/`Atacante` com Visão arcana mostram o número).
- Etapa 12 (2026-12-14, `BattleHUD.SpellDrawer.cs`): a janela radial saiu; gaveta à direita com 6 elementos,
  cartão, incrementos e Cancelar / Pôr na fila. O botão Magia fica aceso com a gaveta ou a mira aberta; armar outra
  ação fecha a gaveta. Saíram `OnSpellPick`, `ShowSpellBoostMenu` e os estilos `.bh-sr-*`; o teste PlayMode virou
  `SpellDrawer_ReachesEverySpell_AndKeepsItsSize`. A prévia do Dash já vinha da etapa 3.
  Retorno do Marcus no mesmo dia: a gaveta estreita empurrava os incrementos para uma rolagem. Agora são duas
  colunas sem rolagem (desenhada fora do Play nas 21 magias em 2560×878 e 1280×720; 237 EditMode passando).
  Também: o cenário Batalha grande passou a publicar o pensamento das IAs (`DraftStream`), que aparece na linha do
  tempo com Visão arcana; e `EnemyIntel.AttackTick` voltou a ler o rascunho quando há Visão (tinha saído na etapa 11).
  **Falta o Marcus testar.** Não feito: áreas de magia na camada `Preview` do `GroundOverlay`.
- Etapa 13 (2026-12-14): o botão "Postura: X ▾" do cartão abre a lista das 7 (`TogglePostureMenu`, nome
  `posture-menu`, fecha com Esc); `PlanningController.SetPosture`. Saíram o botão da doca, `CyclePosture`, o
  Shift para voltar e `dock-stance`. A lição do tutorial aponta para `unit-card-posture`, e o cartão aparece no
  tutorial quando a lição permite postura. 237 EditMode; desenhado fora do Play. **Falta o Marcus testar**
  (inclusive a lição de postura do tutorial). Em 2026-12-14 ele confirmou que a gaveta e a decisão das IAs funcionam.
- Vida no cartão (2026-12-14, escolha do Marcus): planejando, "agora → fim" com o ganho de máximo da postura,
  as poções e o desconto dos golpes/magias inimigos já conhecidos (`EnemyIntel.ExpectedDamage`, estimativa em
  cheio; não conta esquiva, bloqueio, barreira nem você sair do lugar). Mostra "(golpes −N)". 239 EditMode.
- Etapa 14 (2026-12-14): no toque a mira fica presa ao ponto do mapa (`PlanningController.Touch.cs`): tocar cria a
  prévia, "✓ Pôr" ou 2º toque no mesmo ponto põe na fila, "× Cancelar" descarta, "↻" gira (`BattleHUD.TouchBar.cs`).
  `PointerInput.TapThisFrame`; o "✓ Confirmar" flutuante saiu. Arrasto que começa na HUD não move a câmera.
- Etapa 15 (2026-12-14): layout de celular (`BattleHUD.Phone.cs` + bloco `.bh-mobile` no fim do USS):
  [Ações ▴ / × Sair][fila][Desfazer][Confirmar], folha com os 6 slots, ◀ Remover ▶ no bloco, cartão compacto,
  posturas em 2 colunas, dica em pílula sob a placa, Desconfirmar e Voltar/Tela cheia no topo direito.
  Conferido por render fora do Play; NÃO testado em toque (testar no Device Simulator ou `?mobile=1`).
  `TouchInputTests` (PlayMode) ajustado e não rodado. Commitado sem teste em toque, a pedido do Marcus.
- Celular, 1º teste do Marcus (2026-12-14, "HUD bem ruim"): os 1615 erros eram o ponteiro em ±infinito no Device
  Simulator (corrigido no `PointerInput`); a doca foi de ~40% para ~24% da altura (sem régua e sem linha de ameaça no
  planejamento, fileiras dos outros finas); postura sem autofit; aba LOG sobe para a borda esquerda; placa do round
  a 50% (`hudScalePhonePlatePercent`). A retestar.
- Etapa 16: não começada. Sobrou para ela unificar as regras repetidas `.bh-mobile` / `.pg-mobile`.
- Como ver a doca sem Play: UIDocument oculto com PanelSettings apontando para uma RenderTexture, BattleHUD
  adicionado em modo de edição e `RebuildTickRowsNow` por reflexão.

## Pendências abertas (2026-12-13)
1. ~~**Janela de magias torta**~~ — **feito em 2026-12-13.** Pedido literal do Marcus às 00:34 de 14/12 (UTC):
   "A janela de magia nao ficou legal, precisa ser redimensionada". Causa: `OpenSpellMenu` aplicava
   `HudScale.Shrink(pop, 50, 100)` sobre um `.bh-sr` de 92%×76%; a moldura continuava com 2195 px de largura
   de layout para um conteúdo de ~960 px, com a roda presa em 274 px e um vazio grande no meio.
   Correção: o painel saiu da redução geral (é modal), o USS ganhou `max-width: 1020px`, `max-height: 560px`,
   `left/top: 50%` + `translate: -50% -50%` (centraliza sem depender de resolução) e as colunas laterais
   passaram de 27% para 300 px fixos. Renderizado fora do Play em 2560×878, 1280×720 e 844×390 (celular
   mantém 96%×80% embaixo, como antes, via `.bh-mobile .bh-sr`). 233 testes EditMode passando.
   **Fonte interna não foi mexida** (12–13 px, como era): se ele achar pequena, é outro pedido.
   A etapa 12 trocou essa janela pela gaveta; o ajuste não vale mais.
2. **Rodada de teste em jogo** das etapas 3 a 10, do HUD 75% e das fontes novas. Nada disso foi visto em Play.
   O cenário `Pangea Skirmish > Project > Cenário: Batalha grande` existe para isso e nunca foi jogado.
3. **PlayMode nunca rodado** desde a etapa 7. `UiLayoutTests` depende de `#ticks-*`, `spell-menu` e
   `spell-el-*`, que a etapa 12 mexe; `TouchInputTests` depende da semântica que a etapa 14 muda.
4. **Etapas 11 a 16.**
5. **Sujeira**: duas cenas e o `InitTestScene*` na árvore; versão do Unity divergente nos docs.

## Decisões da etapa 3
- 2026-12-13: o Marcus gostou do hover e pediu o Dash mais permissivo. Agora ele vai em linha reta em QUALQUER
  ângulo (regra nova: `SpellResolver.DashCell`, usada pelo jogo, pelo simulador da IA e pela prévia). O empurrão
  usa a das 8 direções mais próxima. A área roxa voltou a ser a região inteira. Falta o teste dele.
- A fila guarda o ponto mirado; `PlannedSpell.PlanEnd` guarda onde o Dash para (não vai pela rede).
- Testes PlayMode não foram rodados depois dessa mudança (há um de Dash em `RoundFlowTests`).

## Cuidados
- Não commitar nem fazer push sem perguntar.
- Quem testa no jogo é o Marcus: não entrar em Play nem mexer no mouse/Game view. Rodar PlayMode é exceção
  e precisa da autorização dele na hora.
- `GridAnchored.cs`, `GridManager.Expansion.cs` e `PangeaPanelSettings.asset` **já estão no commit** (`7d30205`);
  a trava antiga de "não tocar" não vale mais. Restam fora do commit só as duas cenas e o `InitTestScene*`,
  que são lixo de teste e não devem ser commitados.
- `PangeaPanelSettings.asset` foi regravado pelo Unity durante um Play (2 linhas diferem do HEAD:
  `m_TargetTexture` e `m_Scale`); esse estado foi o commitado. Se voltar a diferir, é o Unity reescrevendo.
- A escala da HUD (`hudScalePercent` = 75) encolhe também as fontes: os 19px escolhidos pelo Marcus viram ~14px.
  Se ele reclamar de leitura, a correção é fonte fixa com painel escalado, não aumentar o número do tuning.
