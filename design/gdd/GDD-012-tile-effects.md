# GDD-012: Tile Effects

| Field | Value |
|-------|-------|
| **Status** | Implemented |
| **Systems** | TileEffects, GridManager |
| **Priority** | Medium |

## Overview

Tile effects are terrain modifications caused by spells. They persist for multiple rounds, interact with each other (fire + water = extinguish), and affect units that move through or stand on them. The `TileEffectManager` tracks all active effects and handles their lifecycle.

## Core Mechanics

> (2026-12-12) O efeito de terreno Vento foi REMOVIDO: `TileEffectKind` só tem Fire, Water e ManaOrb. As chaves `windTileDurationRounds`, `windPushTiles`, `airProjectilePushTiles` e `wallImpactDamage` não têm mais efeito (as duas últimas ainda existem no asset, sem uso no código). Air agora é Rajada/Explosão/Passo do vento etc., sem tile; empurrões são genéricos (ver GDD de combate/magia).

> (2026-12-12) Hoje **nenhuma magia cria tiles de Fogo, Água ou Orbe de Mana**: `TileEffectManager.Apply` e `InjectMana` não têm chamadas no jogo (`TileEffects.cs`). O manager só roda `EndOfRoundTick` e `OnUnitMoved` sobre um dicionário vazio (`RoundManager.cs:1905, 2303`). Os efeitos de terreno em uso são as zonas (`SpellZone`: Magma/lava, Lama, Vapor, Tempestade de areia, Muralha) e os status Queimando e Encharcado (GDD-019).

### Effect Types

*(2026-12-12: as três linhas abaixo existem no código (`TileEffectKind`), mas nenhuma magia as cria hoje. Duração e dano do Fogo são do asset: `fireTileDurationRounds` = 3, `fireTileDamageFactor` = 1.)*

| Effect | Visual | Behavior | Duration |
|--------|--------|----------|----------|
| Fire | Orange circle overlay | Damages units on tile each round | 3 rounds |
| Water | Blue circle overlay | Changes tile to water terrain | 1 round (no fim do round o terreno anterior volta) *(2026-12-12: era "Until replaced"; `TileEffects.cs:76-77, 212-218`)* |
| ManaOrb | Purple circle overlay | Restores mana to unit that picks it up | Until consumed |

### Effect Lifecycle

```
Apply Effect
├── Check existing effect at cell
│   ├── Fire + Fire → Stack potency, refresh duration
│   ├── Fire + Water → Both extinguish
│   ├── Water + Fire → Both removed (fogo não é criado)
│   └── Other → Replace existing effect
├── Create overlay sprite
└── Register in dictionary

End of Round
├── For each Fire effect:
│   ├── Damage units standing on tile
│   └── Decrement rounds left
├── For each Water effect:
│   └── Decrement rounds left (restore original tile on expiry)
└── Remove expired effects

Unit Movement
├── Check each cell along path:
│   ├── Fire → Take damage (once per move)
│   └── ManaOrb → Restore mana, remove orb
```

### Interaction Rules

| Interaction | Result |
|-------------|--------|
| Fire + Fire | Não soma: duração e dano = máximo (status Queimando: `Mathf.Max` em `burningTicks` e `burningDamage`, `SpellResolver.cs:659`; `AttackResolver.cs:494-495`) *(2026-12-12: `TileEffectManager.Apply` soma `Potency` (`TileEffects.cs:51-56`), mas não tem chamadores externos)* |
| Fire + Water | Both removed |
| Water + Fire | Both removed: a água sai e o fogo não é criado; o terreno continua água, sem restaurar *(2026-12-12: `TileEffects.cs:62-66`)* |
| ManaOrb + Unit (on step) | Mana restored, orb consumed |
| Earth + Stone tile | Elevation +1 (permanent) *(não implementado como tile: hoje a Terra ergue a Muralha, GDD-019)* |

### Visual Rendering

- **Overlays**: Colored circles with configurable alpha
- **Sorting**: `(x + y) × 4 + 3` (above terrain, below units)
- **Alpha**: `tileEffectOverlayAlpha` (default 0.65)
- **Fallback**: Generated circles when sprite sheets unavailable

### Grid Integration

- **Tile change**: Water effect changes the underlying terrain (by name) to `waterTileName` (`TileEffects.cs:84`) *(2026-12-12: era "tile index"; o código trabalha por nome de terreno)*
- **Tile restore**: When water expires, o terreno original é guardado em `PreviousTerrainName` (`TileEffects.cs:78-79`) e restaurado ao expirar (`TileEffects.cs:215-217`)
- **Remap**: When grid expands, all effects are remapped to new coordinates
- **Clear**: All effects removed on battle end

## Dependencies

- `TileEffects.cs` — Effect management
- `GridManager.cs` — Grid queries and modifications
- `GameTuning.cs` — Effect parameters

## Open Questions

- [ ] Should there be poison (damage over time to unit)?
- [ ] Should ice slow units?
- [ ] Should lightning chain between adjacent units?

## Tuning Parameters

| Parameter | Default | Description |
|-----------|---------|-------------|
| fireTileDamageFactor | 1.0 (asset: 1) | Fire damage per tick *(2026-12-12: era 0.4; `GameTuning.cs:643`)* |
| fireTileDurationRounds | 3 | Fire duration |
| waterTileName | "water_full" | Water terrain name *(2026-12-12: substitui `waterTileIndex`; `GameTuning.cs:647`)* |
| earthStoneTileName | "stone_2" | Stone terrain name *(2026-12-12: substitui `earthStoneTileIndex`; `GameTuning.cs:649`)* |
| earthRaiseAmount | 1 | Elevation increase per Earth spell *(2026-12-12: existe em `GameTuning.cs:651`, sem uso no código)* |
| tileEffectOverlayAlpha | 0.65 | Overlay transparency |
