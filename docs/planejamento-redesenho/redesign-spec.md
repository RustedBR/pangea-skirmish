# Redesenho do planejamento — especificação aprovada (2026-12-13)

Fonte: protótipos clicáveis aprovados pelo Marcus (Prototipo.dc.html = PC 1280x720, CelularPrototipo.dc.html = celular 844x390),
em /tmp/claude-1000/s/768012174640/scratchpad/canvas/project/. A lógica JS deles é a referência de comportamento
(funções moveZone, atkZone, region, sepOf, overWho, swingCells, atkPlan, atkLabel, sim, renderVals).

Regras de jogo que NÃO mudam (já estão no código): 4 ticks/ações por round, Shift enche a fila, reações escolhidas na hora
em câmera lenta, intenções de jogada (GDD-016 §4-7) NÃO existem mais. Unidades podem se sobrepor na ação
(GameTuning.unitsOverlapInAction=true) e o OverlapResolver as separa no início do planejamento seguinte.
Ataque aceita mira livre (célula livre ao alcance) e ataque a unidade fora do alcance vira golpe no alcance máximo na
direção dela (AttackResolver.ClampIfOutOfRange). Tamanhos de UI em % da tela, nunca px fixos (px só para borda,
raio, espaçamento pequeno, fonte). Números de regra inteiros.

## 1. Layout PC ("tudo numa janela só")
- Doca única embaixo, centralizada (~83% da largura), moldura panel-clean do handoff PangeaDark.
  - Linha 1: texto de status/dica contextual (ex.: "Andar armado (passo 3): a área azul parte de onde você estará. Clique no chão."),
    avisos temporários em laranja; à direita, chips contextuais: "Golpe horizontal ↻ R" (só com Atacar armado) e "Esc cancela".
  - Linha 2: (a) grade 3x2 de slots de ação: Andar 1, Atacar 2, Magia 3, Concentrar 4, Respirar 5, Poção 6 (ícones de
    Resources/UI/Icons, número da tecla no canto, slot armado com anel dourado); (b) linha do tempo com 4 colunas
    "AÇÃO 1..4": fileira do inimigo (ex.: "Atacante": Atacar / ? / ? / ?) e fileira "Você" com blocos coloridos por tipo
    (ícone + nome; × remove só aquele passo; arrastar reordena; passar o mouse acende o passo no campo; vazio = "livre");
    abaixo, resumo "Fim do plano: Mana a/b · Stamina c/d · N ações livres · Postura X"; (c) coluna direita: Confirmar (Enter)
    botão âmbar grande, Desfazer ⌫ (teal) e Limpar (vermelho).
- Cartão da unidade no canto superior esquerdo: retrato com moldura, nome, barras Vida/Mana/Stamina mostrando o valor de
  FIM DO PLANO ("12 → 8"), botão "Postura: X ▾" abre lista das 7 posturas com efeito (+2 STR, −1 VIT...).
- Placa no topo central: "ROUND n · PLANEJANDO  60 s" (timer fica vermelho nos últimos 10 s). Confirmado: "ROUND n · CONFIRMADO"
  + faixa "Plano confirmado. Aguardando: <nomes>" com botão Desconfirmar.
- Magia: gaveta à direita (moldura column): 6 elementos (até 2) como slots, cartão do feitiço (nome, meta "Física + Fogo · 1 ação · 1 Mana",
  texto), Cancelar (vermelho) / Pôr na fila (âmbar; apagado sem feitiço válido). Feitiços com alvo (ex.: Dash) armam a mira depois.
- Aviso de ameaça acima do inimigo: "Atacante · ataca você na ação 1".

## 2. Visual no campo (prioridade do Marcus: fantasmas, pegadas e textinhos)
Tudo é calculado a partir da posição em que a unidade ESTARÁ no fim da fila planejada (passo N).
- Andar armado: área = união das pegadas (corpo NxN) de todos os anchors válidos com distância de Chebyshev ≤ alcance;
  desenhada como preenchimento azul translúcido por célula + contorno externo claro (sem buracos nas unidades, pois pode sobrepor).
  Dash/feitiço de deslocamento: mesma coisa em roxo com alcance maior.
- Prévia ao passar o mouse (PC) / ao tocar (celular): pegada do corpo na célula (branca = válida, vermelha = inválida,
  âmbar = em cima de outra unidade), linha tracejada desde a posição atual, etiqueta curta no chão:
  "Andar: 5 de 8 células" / "Longe demais (11 de 8)" / "Você já está aqui" /
  "Em cima do Atacante: no próximo planejamento vocês se afastam (você anda 2)" + pegada tracejada âmbar mostrando onde
  a unidade vai parar depois da separação (mesma conta do OverlapResolver.Separate).
  Andar além do alcance continua bloqueado; em cima de unidade é permitido com aviso.
- Atacar armado: faixa vermelha do alcance da arma em volta do corpo (células ao alcance fora do próprio corpo) com contorno;
  pegada do inimigo: sólida se ao alcance, tracejada âmbar se fora ("Fora do alcance: o golpe sai no máximo...").
  Ao mirar (hover/toque) mostra a FORMA REAL do golpe (AttackShape.Cells com a arma, a partir do centro do corpo, R gira
  horizontal/vertical), vermelha se pega inimigo e nenhum aliado, âmbar caso contrário, com etiqueta:
  "Pega o Atacante: 4 tiles do golpe nele" / "Golpe no vazio: não pega ninguém" / "Só pega o Protegido, seu aliado (2 tiles)" /
  "Pega o Atacante (4) e o Protegido, seu aliado (6)" / "Fora do alcance: o golpe sai no máximo e não pega ninguém".
  Clique no inimigo = ataque à unidade; clique numa célula da faixa = mira livre; fora da faixa = recusa com aviso
  "Fora do alcance da arma". Pôr na fila golpe que não pega ninguém é permitido, com aviso.
- Passos já na fila: pegadas de movimento (tracejadas nas intermediárias, sólida na final), caminho tracejado com setas,
  silhueta-fantasma na posição final, forma do golpe no chão (vermelha; âmbar tracejada se não pega inimigo ou pega aliado),
  NÚMERO DO PASSO como chip redondo no chão (cor por tipo; âmbar se tem aviso). Passar o mouse no chip ou no bloco acende os dois.
  Passos com aviso ficam âmbar com "!" no bloco e tooltip com o motivo.
- SAEM: o rótulo flutuante "fim do plano · Mana · Stamina" e os textos pequenos/numeração flutuante em cima dos fantasmas;
  o losango de alcance solto.

## 3. Celular (paisagem)
- Mesma lógica, sem hover: tocar no chão/inimigo cria uma PRÉVIA pendente (não entra na fila). Uma barra fixa acima da barra
  de baixo mostra [↻ Golpe horizontal/vertical (só ataque)] [✓ Pôr] [× Cancelar] (botões ≥ 44 px de altura, nunca sobre o campo).
  Tocar em outro lugar muda a prévia. Etiqueta da prévia fica no chão, abaixo da dica do topo.
- Barra de baixo: [Ações ▴ / × Sair] [4 blocos da fila: tocar seleciona → popup ◀ Remover ▶] [⌫] [Confirmar].
- "Ações ▴" abre folha com os 6 slots (ícone + nome). Cartão compacto da unidade no topo esquerdo (tocar abre posturas em
  grade de 2 colunas). Magia na lateral direita. Dica/estado numa pílula sob a placa do round. Desconfirmar no topo direito.

## 4. Arte (handoff PangeaDark em Assets/Resources/UI/PangeaDark)
panel-clean (doca, cartão), ui-row-frame (linhas/chips), plate (placa do round), botão âmbar (Confirmar/Pôr), teal (Desfazer,
Girar, secundários), vermelho (Limpar/Cancelar), ui-btn-teal-compact (slots de ação/elementos), column (gaveta de magia),
ui-frame-portrait (retrato). Fontes Cinzel/EB Garamond já no projeto.
