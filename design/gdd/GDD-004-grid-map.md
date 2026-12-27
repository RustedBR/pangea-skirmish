# GDD-004: Grid & Map System

| Field | Value |
|-------|-------|
| **Status** | Implemented |
| **Systems** | GridManager, TileDatabase, TileEffects, MapData, IsoConfig, SandboxController |
| **Priority** | Core |

## Overview

Pangea Skirmish uses an **isometric 2D grid** with per-cell elevation, a footprint-based collision system, and a built-in map editor (Sandbox). The grid supports dynamic expansion automatically (expansão automática no início do planejamento, `MapExpansion.ExpandIfNeeded`, chamada em `RoundManager.cs:243`; nenhuma magia expande o mapa, 2026-12-12).

## Core Mechanics

### Grid Structure

- **Tile shape**: Isometric diamond (64×32 px atlas, 32px blocks)
- **Default size**: 20×20 tiles no editor (`sandboxDefaultMapSize`). A batalha começa em 90×90 (`GameBootstrap.DefaultMapSize`) e expande (ver Expansão). *(2026-12-12)*
- **Coordinate system**: (x, y) where x = column, y = row
- **Origin**: Top-left, y increases downward
- **Elevation**: Per-cell height (0–3 levels), affects rendering and the step limit: `maxStepClimb` = 2; degrau de 3 ou mais é parede (GDD-029 §4). *(2026-12-12)*

### Tile Types (Atlas Palette)

| Index | Name | Height | Notes |
|-------|------|--------|-------|
| 0 | Grama | 0 | Default terrain |
| 4 | Terra | 0 | — |
| 8 | Pedra | 0 | Não é levantada por magia: a Muralha (Terra + Mágico) ergue blocos 4×4 próprios (`SpellResolver.Walls.cs`). *(2026-12-12)* |
| 12 | Areia | 0 | — |
| 16 | Água | 0 | *(não implementado: nenhuma magia cria Água hoje; 2026-12-12)* |
| 20 | Grama escura | 0 | — |
| 24 | Caminho | 0 | — |
| -1 | Apagar | 0 | Void tile (not rendered) |

### Footprint System

- **Footprint**: Size of unit on grid (default 4 = Médio 4×4, `DefaultFootprint`; escala 2 a 7 em `UnitSize.cs`). *(2026-12-12: o texto antigo dizia 3.)*
- **Collision**: Rectangle-based overlap check using Chebyshev distance
- **Gap calculation**: `GridManager.FootprintGap`: distância entre os retângulos dos footprints (maior dos dois eixos). 1 = encostado, 0 = sobreposto. *(2026-12-12: a fórmula antiga com `footprint/2` não existe no código.)*
- **Movement**: Units move tile-by-tile, consuming the andada (`MoveStep` = `moveTilesBase` 12 + AGI, teto `maxTilesPerMove`: 24 no `GameTuning.asset` (linha 201; o padrão do código é 6, `GameTuning.cs:43`)). `MoveBudget` (Footprint + AGI) existe, mas nada o usa. *(2026-12-12)*
- **Footprint rendering**: Colored diamond overlay under units

### Pathfinding & Movement

- **Pathfinding**: busca em largura em `GridManager.GetReachableAnchors`: 8 vizinhos, custo 1 por passo, cada passo validado por `CanStepBetween` (altura, parede, rampa). A busca em si não considera unidades. Terminar em cima de outra unidade só é barrado com `unitsOverlapInAction` desligada (`GridManager.cs:1315`); com o padrão (true, `GameTuning.cs:619`) o pouso sobreposto é permitido. *(2026-12-12: o texto antigo dizia A* com heurística isométrica, mas o código só tem busca em largura; e a frase anterior sobre impedir o pouso contradizia a Sobreposição.)*
- **Movement cost**: *(não implementado: não há custo por tile, por curva nem por altura. Cada passo gasta 1 da andada; 2026-12-12)*
- **MoveBudget**: Derived from `Footprint + AGI`
- **Sobreposição**: na ação, unidades podem se sobrepor (`unitsOverlapInAction` = true); no início do planejamento, pares sobrepostos se afastam (GDD-029 §3). Terreno e muralhas continuam bloqueando. *(2026-12-12: a rolagem de iniciativa por colisão não existe mais.)*

### Elevation

- **Height levels**: 0–3 per cell
- **Visual**: Side faces rendered with darker colors for depth
- **Altura**: `CanStepBetween` bloqueia degrau acima de `maxStepClimb` (2). O Dash no planejamento bloqueia subida acima de `maxStepClimb × 2` (`PlanningController.cs:1426`). *(heightCostMultiplier não existe no código; 2026-12-12.)*
- **Terreno alto** (Marcus, 2026-12-27; `Map/HighGround.cs`): cada 3 níveis de diferença é 1 patamar, medido pelos pés dos dois corpos (`GridManager.FeetLevel`). Tiro e magia: +1 casa de alcance por patamar para quem está em cima, −1 para quem está embaixo. Corpo a corpo: −2 casas por patamar nos dois sentidos, mínimo 1. Dano de golpe, tiro e magia: +1 por patamar em cima, −1 embaixo, mínimo 1. Muralha e crista contam do pé ao topo para quem mira nelas.
- **Em cima das coisas** (`GridManager.Tops.cs`): o Passo do vento põe um corpo no alto de Muralha, de parede do mapa ou de objeto de topo firme. Dali ele anda no mesmo topo e desce para qualquer lado sem dano; ninguém sobe andando. Pedregulho, árvore, rocha e tronco valem 2 patamares; toco, pedra e raízes, 1. Se o objeto quebra, quem está em cima desce sem dano.
- **Cliff faces**: Auto-generated cliff sprites at plateau edges

### Tile Effects

| Effect | Behavior | Duration |
|--------|----------|----------|
| Fire | Damages units on tile each round | 3 rounds |
| Water | Changes tile to water terrain | Until replaced *(existe em `TileEffectKind`, mas nenhuma magia o cria hoje; 2026-12-12)* |
| ManaOrb | Restores mana to unit that picks it up | Until consumed |

(2026-12-12) The Wind tile effect was removed: `TileEffectKind` only has Fire, Water and ManaOrb. Air magic (Rajada, Explosão, etc.) no longer creates tiles.

### Map Data Structure

```csharp
MapData {
    string mapName;
    int width, height;
    int[] tileIndices;    // idx = x * height + y
    int[] heights;        // idx = x * height + y
    bool[] voidCells;     // idx = x * height + y
    List<UnitPlacement> units;
}
```

### Dynamic Grid Expansion

- **InsertLine**: `GridManager.InsertLine` existe, mas nenhuma magia o chama. *(não implementado como magia Física; 2026-12-12)*
- **Expansão automática** (`MapExpansion.ExpandIfNeeded`): na entrada do planejamento, se o footprint de uma unidade viva está a menos de 9 tiles (`mapExpandTrigger`) de uma borda, esse lado ganha uma faixa de 9 tiles; só uma unidade expande por round (GDD-029 §5). *(2026-12-12; o texto antigo falava em magia Física e Terra.)*
- **Remap**: All units and tile effects are remapped to new coordinates after expansion

### Tile Database

- **Atlas**: TinyTactics tileset (512×416, 64×64 composite tiles)
- **Block extraction**: 32×32 individual blocks from composite quadrants
- **PPU**: 16 (32px → 2 world units)
- **Pivot**: (0.5, 0.75) — center of top diamond face

## Dependencies

- `GridManager.cs` — Grid logic, pathfinding, rendering
- `TileDatabase.cs` — Atlas sprite loading
- `TileEffects.cs` — Tile effect management
- `MapData.cs` — Map serialization
- `IsoConfig.cs` — Isometric configuration
- `SandboxController.cs` — Map editor

## Open Questions

- [ ] Should there be fog of war?
- [ ] How large can maps get? (`maxMapSize` = 50 no asset para o editor; a batalha começa em 90×90 e expande, GDD-029)
- [ ] Should elevation affect line of sight?

## Tuning Parameters

| Parameter | Default | Description |
|-----------|---------|-------------|
| moveCostPerTile | 1.0 | *(não implementado, 2026-12-12)* Movement cost per tile |
| turnCost | 0.5 | *(não implementado, 2026-12-12)* Cost for direction change |
| heightCostMultiplier | 1.5 | *(não implementado, 2026-12-12)* Elevation movement cost multiplier |
| sandboxDefaultMapSize | 20 | Default new map size |
| maxMapSize | 50 | Maximum map dimension |
| maxTileHeight | 3 | Maximum elevation level |
