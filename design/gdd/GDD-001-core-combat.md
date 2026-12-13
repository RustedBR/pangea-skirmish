# GDD-001: Core Combat System

| Field | Value |
|-------|-------|
| **Status** | Implemented |
| **Systems** | RoundManager, PlanningController, AttackResolver, SpellResolver, CharacterConfig |
| **Priority** | Core |

## Overview

Pangea Skirmish uses a **semi-action turn-based combat** system inspired by Final Fantasy Tactics and Into the Breach. Each round has structured phases: Initiative → Planning (timed, 60s + 2s grace) → Action (Move → Attack → Spell → Resolving → GameOver). Units act simultaneously during the action phase, resolving in initiative order.

## Core Mechanics

### Round Structure

```
Round N
├── Initiative Phase: Roll 1d20 + AGI + DEX for each unit
├── Planning Phase: 60s timer (+ 2s grace) — player assigns actions to units
│   ├── Pick actions per unit: Move, Attack, Spell, Bonus Actions
│   └── Confirm all plans
├── Action Phase: Actions execute in initiative order
│   ├── Slot 1 (Move): All planned moves resolve simultaneously
│   ├── Slot 2 (Attack): Attacks resolve in initiative order
│   ├── Slot 3 (Spell): Spells resolve in initiative order
│   └── Resolving: Tile effects tick, status effects tick
└── GameOver check: If one team is wiped, battle ends
```

### Initiative

- Roll: `1d20 + AGI + DEX`
- Determines action order within each slot
- Tie-breaker: menor `unitId` (2026-12-12: sem nova rolagem, `RoundManager.cs:1775-1778`)
- Camera focuses on initiative contest at round start

### Planning Phase

- **Duration**: 60 seconds + 2 seconds grace period (2026-12-12: era 15s; `planningTime = 60` em GameTuning)
- **Timer**: Visual countdown on HUD, warning color at <5s
- **Actions per unit**: Each unit gets a sequence of actions:
  - **Move**: Pick destination tile (a andada cobre `MoveStep` tiles = 12 + AGI, teto 24; custa ticks, não AP) (2026-12-12)
  - **Attack**: Pick target unit or tile (custa ticks da arma, não AP) (2026-12-12)
  - **Spell**: Pick spell + target (custa ticks da magia e Mana/Stamina, não AP) (2026-12-12)
  - **Bonus Actions** (custam Stamina, não BAP) (2026-12-12):
    - **Power Strike** (Golpe poderoso): −2 Stamina, +1 tick; dano × `powerStrikeMult` (1 no asset, ou seja, sem bônus de dano hoje)
    - **Quick Step** (Passo rápido, +1 tile de andada): −1 Stamina
    - **Concentrate** (Concentrar, +3 Mana): custa ticks (`ticksConcentrate`), sem Stamina nem BAP
- **Undo/Clear**: Player can undo individual actions or clear all plans

### Action Resolution

Actions execute sequentially per slot:
1. **Move slot**: All moves resolve simultaneously (sobreposição é permitida na ação e separada no início do planejamento, ver GDD-029 §3; não há rolagem de iniciativa por colisão)
2. **Attack slot**: Attacks resolve in initiative order
3. **Spell slot**: Spells resolve in initiative order
4. **Bonus actions** custam Stamina e executam depois da ação principal (2026-12-12: BAP não é lido por nada, `BattleTypes.cs:191-192`; a Stamina é paga em `BattleTypes.cs:473-481`)

### Action Points

- **AP (Action Points)**: `max(minActionPoints, AGI)` (`ActionPoints`). *(2026-12-12: não é lido por nada no jogo; as ações gastam ticks.)*
- **BAP (Bonus Action Points)**: `DEX` (`BonusActionPoints`). *(2026-12-12: não é usado; o GDD-016 tirou os BAP e a Stamina paga as ações bônus.)*
- **Min AP floor**: Always at least 1 AP per round

### Attack Resolution

Three attack modes:
1. **Auto (AI)**: AI picks target automatically
2. **Unit**: Direct target selection — deals damage based on weapon + STR modifier
3. **Tile**: Positional attack — o golpe cheio é arma + STR, repartido pelas células da forma; cada unidade pega os tiles que cair dentro (2026-12-12; `tileAttackStrMultiplier` não existe mais no código)

Damage formula:
```
baseDamage = weapon.damage + STR
gross = baseDamage ± 15% (`damageVariance`, `RollGross`), × `critDamageMul` se crítico
mitigation = armadura (`PhysicalDefense`: 1 por VIT (`armorPerVIT`) + armadura equipada) + Bloquear (VIT × `blockFlatPerVIT` + dureza da arma + dureza do escudo)
finalDamage = max(minDamageFloor, gross - mitigation); 0 se armadura + Bloquear seguram tudo
vida perdida = finalDamage menos o que a barreira física absorve
```
*(2026-12-12: variância em `BattleTypes.cs:256-262`; Bloquear em `RoundManager.cs:3404-3411` (soma a dureza do escudo também); zero no bloqueio total em `AttackResolver.cs:471-476`; barreira em `AttackResolver.cs:478-483`; defesa fixa `PhysicalDefense` = armorBase + VIT × `armorPerVIT` + `ArmorPhys` em `BattleTypes.cs:224`. O Bloquear só entra no golpe de arma: `SpellResolver` não lê `blockFlat`.)*
*(2026-12-12, `AttackResolver.Strike`: a defesa fixa sai uma vez no total de tiles da unidade; o acerto usa `EffectiveHitChance` (90% + 1% por DEX); a esquiva tira tiles (GDD-020 §4) e não anula o golpe. Magia usa `MagicDefense` (WIS), não VIT.)*

Critical hits: chance = DEX × 2% (`CritChance`). Crítico tem dano ×1,5 (`critDamageMul`, `AttackResolver.cs:456`). Tela treme e pisca. (2026-12-12: crítico só barra a esquiva natural por AGI, `AttackResolver.cs:434`; a esquiva por reação (`:433`) e a Esquiva perfeita (`:425`) valem mesmo em crítico.)

### Win/Lose Conditions

- **Win**: All enemy units are defeated
- **Lose**: All player units are defeated
- **Draw**: (Not implemented yet)

## Dependencies

- `RoundManager.cs` — Round state machine
- `PlanningController.cs` — Player planning input
- `AttackResolver.cs` — Attack resolution
- `SpellResolver.cs` — Spell resolution
- `GameTuning.cs` — All tuning parameters

## Open Questions

- [ ] Should there be a "retreat" option?
- [ ] How does friendly fire work?
- [ ] Should initiative ties be broken by luck (1d20 re-roll) or by stat?

## Tuning Parameters

| Parameter | Default | Description |
|-----------|---------|-------------|
| planningTime | 60s | Planning phase duration |
| planningGraceSeconds | 2s | Extra time after timer expires |
| minActionPoints | 1 | Floor for AP per round |
| minDamageFloor | 1 | Minimum damage after mitigation |
| tileAttackStrMultiplier | 1.0 | (sem uso no código, 2026-12-12) |
| unarmedDamage | 1 | Damage without weapon |
| unarmedRange | 0 | Range without weapon (2026-12-12: era 1) |
