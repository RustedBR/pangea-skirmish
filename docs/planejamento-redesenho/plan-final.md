# Plano final de implementação (redesenho do planejamento) — branch `rusted`

Base: /tmp/claude-1000/s/768012174640/scratchpad/mapplan.json (campos `maps`, `plan.stages`, `critique`).
Especificação: /tmp/claude-1000/s/768012174640/scratchpad/redesign-spec.md. Protótipos (lógica JS de referência):
/tmp/claude-1000/s/768012174640/scratchpad/canvas/project/Prototipo.dc.html e CelularPrototipo.dc.html.

## Regras gerais (valem para TODAS as etapas)
- Repo: /home/rusted/Git/pangea-skirmish, branch `rusted`. NÃO fazer git commit/push/stash/checkout/reset. NÃO tocar em
  Assets/Scripts/GridAnchored.cs, Assets/Scripts/GridManager.Expansion.cs, Assets/Scenes/*.unity,
  Assets/Resources/UI/PangeaPanelSettings.asset, nem nos arquivos InitTestScene* (mudanças não commitadas de outra conversa).
- Convenções: namespace PangeaSkirmish, classes/métodos PascalCase, campos privados _camelCase, arquivo = nome da classe.
- UI em % da tela (px só para borda/raio/fonte/espaçamento pequeno). Números de regra inteiros.
- Unity 6000.5 está além do treino: confira APIs com unity_reflect/unity_docs (ferramentas do MCP unityMCP, carregue com ToolSearch).
- Compilar: unityMCP refresh_unity e depois read_console (erros). Testes: unityMCP run_tests (EditMode) e get_test_job.
  Se o MCP não responder pela ferramenta, chamar por HTTP JSON-RPC em 127.0.0.1:8081/mcp (ver memória unity-mcp-http-direto).
- Nada do planejamento pode mudar a resolução/lockstep: NÃO refatorar GridManager.GetReachableAnchors nem as sobrecargas
  existentes de AttackResolver.ClampAim; criar métodos NOVOS ao lado, presos por testes de igualdade.
- Não remover nada que ainda tenha chamador na etapa (ver `critique.wrongClaims` e `critique.orderingRisks`).
- DraftStream.NotifyLocalPlanChanged continua sendo chamado a cada mudança de plano.
- Prévias usam o `anchor` atual das outras unidades, nunca o `plannedAnchor` da IA.

## Correções do crítico incorporadas (resumo)
1. Etapa 1: GetReachableAnchorDistances é método NOVO (cópia da BFS) + teste de igualdade de conjunto; ClampAim puro novo + teste de igualdade; existentes intactos.
2. Etapa 2: só sai o overlay de Idle e o ramo withMove; SetBaseRange/Restore/Clear/ShowSelfAttackRange(withMove:false) ficam até a etapa 4.
   GroundOverlay: idempotente (Setup roda 2x), MeshRenderer.sortingOrder ~4100-4400, cor convertida para linear como em AddQuad dos chunks,
   refaz enquanto a expansão do mapa anima (expor IsExpansionAnimating numa partial NOVA GridManager.Overlay.cs).
   Atualizar textos do tutorial "área verde" → "área azul" (TutorialScenario.cs:139, 243, 249, 271).
3. Etapa 3: pegada centrada no cursor pela coordenada contínua (WorldToCellContinuous; anchor = RoundToInt(c − (fp−1)/2f)).
   Manter _cursorGhost/cursorGhostColor/PlaceGhost (Salto/Passo do vento usam até a etapa 12). PlanFieldMarks: pickingMode Ignore em TODOS os filhos.
4. Etapa 4: tirar BindAttackTile(OnAttackTileClick) de Begin e os casos AttackTilePicking na mesma etapa; CommitAttackUnit usa target.anchor.
5. Etapa 5: manter GhostSprite enquanto PickDot/CreateCellGhost usarem; HighlightStep não chama RedrawPlan.
6. Etapa 6: criar o fluxo "Mudar destino" (código 13) como MovePicking de retarget antes de apagar FreeClick; Shift+clique enche ataques;
   trava TutorialHud.BlockPlanInput no Enter/Backspace; propriedade ConsumesBack para o SandboxController; desarmar com 2 repetido só junto com o chip do giro (etapa 7).

## Decisões padrão (tomadas, o Marcus pode mudar)
- Esc com nada armado só desarma/fecha; Backspace desfaz o último passo.
- Hover num inimigo sem nada armado continua mostrando o alcance dele.
- Custos seguem o jogo (o "2 de Stamina" do protótipo era ilustração).
- Golpe poderoso / Mirar / Mudar destino continuam no clique do bloco.
- Ações de 2+ ticks ocupam várias colunas da linha do tempo; o chip mostra o número do passo.
- Reordenar que deixa andada longe demais: marca "!" e deixa.
- Celular: 2º toque no mesmo ponto também põe (além do ✓ Pôr).
- Cartão: retrato 2D do handoff; poção na Vida só como exibição (não muda ProjectPlan/regra).

## PEDIDO DO MARCUS (2026-12-13 19:19) — antecipar na ETAPA 3
O hover do mouse ainda é o antigo (print: losango laranja da mira do Dash, cor elemPhysicalColor). Na etapa 3, além do Andar,
trocar também o hover do Dash/Salto/Passo do vento pelo novo (pegada com contorno, linha tracejada, etiqueta, avisos),
antes previsto só para a etapa 12. O Dash precisa de PlanPreview.Dash simulando o laço do Leap (SpellResolver.cs ~374-411):
linha reta, para antes de unidade e empurra; não reaproveitar PlanPreview.Move.
