# GDD-029: Sub-tiles, sobreposição com empurrão, degrau Δ≤2 e expansão do mapa

Doc de design (com renders e diagramas): https://claude.ai/artifact/NLBsrJkY3HtqnipsvfUiG1
Decidido com o Marcus em 2026-11-28. Constrói sobre o GDD-028 e substitui três pontos dele.

## 1. O que já vinha do GDD-028 (mantido)

- Unidade normal = footprint 9×9; mapa inicial 90×90.
- Armas com dano 1; magias 1:1; multiplicadores de status/equipamento/dano = 1.
- `CollisionGrid` com terreno, muralhas e ocupação de unidades.

## 2. O que muda

| Ponto | GDD-028 | GDD-029 |
| --- | --- | --- |
| Mapa | 90×90 fixo | 90×90 + expansão nas bordas |
| Colisão de unidades | bloqueia movimento | sobrepõe na ação, empurra no planejamento |
| Degrau | Δ≤1 | Δ≤2 (`maxStepClimb = 2`) |
| Duração de magia | Visão arcana durava 2 rounds | todas duram 1 round |

## 3. Sobreposição e empurrão (`OverlapResolver`)

- Com `unitsOverlapInAction` ligado, `ResolveMovementSlot` não bloqueia nem rola iniciativa por colisão,
  e o alcance do planejamento (`GetReachableAnchors`) aceita terminar em cima de outra unidade.
- Na entrada do planejamento (`RoundManager.StartRound`), cada par sobreposto se afasta no eixo de menor
  penetração. A parte de cada um é proporcional ao tamanho do outro: a maior anda menos.
- Destino inválido (borda, parede, chão não andável) → a outra anda a sobreposição inteira.
- Amontoados de 3+ que oscilam: quem continuar sobreposto vai para o anchor livre mais próximo.
- Determinístico (ordem da lista, sem RNG). Empurrão não causa dano.
- Terreno e muralhas continuam bloqueando de verdade.

## 4. Degrau

- `maxStepClimb = 2`: atravessa diferença de até 2; 3 ou mais é parede.
- Tutorial (lições `cliff`/`climb`) lê o valor do tuning: mirante = `maxStepClimb + 1`, degrau = 1.

## 5. Expansão do mapa (`MapExpansion`)

- Na entrada do planejamento, se o footprint de alguma unidade viva está a menos de `mapExpandTrigger`
  (9) tiles de uma borda, aquele lado ganha uma faixa de `mapExpandWidth` (9) tiles.
- A faixa repete terreno e altura da borda vizinha (sem parede artificial) e não tem objetos.
- Ao crescer para a esquerda/baixo, anchors, caminhos planejados, zonas de magia e efeitos de tile são deslocados.

## 6. Em aberto

- Magia de terra que muda o nível dos sub-tiles de forma permanente (decidido no design, ainda não implementado).
- Faixa procedural com variação de terreno/altura (hoje é cópia da borda).
- Visual do empurrão é um snap; animar o deslize.
- Ações em fila atravessando rounds guardam alvos além do `plannedPath`; conferir após expansão para a esquerda/baixo.
- Traits de arma/magia estilo PF2e só depois dos testes de combate.
