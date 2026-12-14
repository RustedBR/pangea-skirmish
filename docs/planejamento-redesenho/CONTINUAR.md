# Redesenho do planejamento: onde paramos (2026-12-13, etapa 10 feita)

Branch `rusted`. Nada foi commitado. Arquivos desta pasta:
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
- Etapas 11 a 16: não começadas. A próxima é a 11 (ver `mapplan.json`, `plan.stages`).
- Como ver a doca sem Play: UIDocument oculto com PanelSettings apontando para uma RenderTexture, BattleHUD
  adicionado em modo de edição e `RebuildTickRowsNow` por reflexão.

## Decisões da etapa 3
- 2026-12-13: o Marcus gostou do hover e pediu o Dash mais permissivo. Agora ele vai em linha reta em QUALQUER
  ângulo (regra nova: `SpellResolver.DashCell`, usada pelo jogo, pelo simulador da IA e pela prévia). O empurrão
  usa a das 8 direções mais próxima. A área roxa voltou a ser a região inteira. Falta o teste dele.
- A fila guarda o ponto mirado; `PlannedSpell.PlanEnd` guarda onde o Dash para (não vai pela rede).
- Testes PlayMode não foram rodados depois dessa mudança (há um de Dash em `RoundFlowTests`).

## Cuidados
- Não commitar nem fazer push sem perguntar.
- Quem testa no jogo é o Marcus: não entrar em Play nem mexer no mouse/Game view.
- Não tocar em `GridAnchored.cs`, `GridManager.Expansion.cs`, `Battle.unity`, `MainMenu.unity`,
  `PangeaPanelSettings.asset` e `InitTestScene*`: são mudanças de outra conversa.
- `PangeaPanelSettings.asset` foi regravado pelo Unity durante um Play (2 linhas diferem do HEAD:
  `m_TargetTexture` e `m_Scale`). Conferir antes de qualquer commit.
