using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Time a que uma unidade pertence.</summary>
    public enum Team { Player, Enemy }

    /// <summary>Fases do round no combate "semi-action".</summary>
    public enum RoundPhase { Initiative, Planning, ActionMovement, ActionAttack, Resolving, GameOver }

    /// <summary>Resultado de uma jogada de ataque.</summary>
    public enum HitResult { Miss, Hit, Critical }

    [Serializable]
    public class StatFormulas
    {
        [Header("HP / Mana")]
        public float hpBase    = 1f;
        public float hpPerVIT  = 1f;
        public float manaBase  = 1f;
        public float manaPerWIS = 1f;

        [Header("Dano")]
        public float weaponBase = 2f;
        public float dmgPerSTR  = 1f;
        public float dmgPerINT  = 1f;
        [Tooltip("Legado (antes do dano por tile). O dano agora é dano por tile × (1 + STR × dmgPctPerAttr, ou DEX × dexDmgPctPerAttr à distância).")]
        public float dmgPerDEXRanged = 1f;
        [Tooltip("GDD-020: cada ponto de STR (corpo a corpo) aumenta o dano por tile nesta fração.")]
        public float dmgPctPerAttr = 1f;
        [Tooltip("GDD-020: DEX (arma de longo alcance) usa esta fração por ponto. Menor que o STR p/ ranged não estourar (balance 2026-11-14).")]
        public float dexDmgPctPerAttr = 1f;   // 2026-11-14: 4% → 2% (DEX à distância desbalanceava); STR segue 6%

        [Header("Iniciativa")]
        public float iniPerAGI = 1f;
        public float iniPerDEX = 1f;

        [Header("Movimento / Ações")]
        public float movePerAGI = 1f;
        public float apPerAGI   = 1f;
        public float bapPerDEX  = 1f;
        public int   bonusMoveBudget = 1;

        [Header("Incremento (ação bônus)")]
        public int incrementAttackDamage = 3;
        public int incrementMoveTiles    = 1;

        [Header("Precisão / Esquiva")]
        public float baseHitChance = 0.70f;
        public float hitPerDEX    = 0.01f;
        public float dodgePerAGI   = 0.01f;
        public float critPerDEX    = 0.01f;
        public float critDamageMul = 1.5f;
        public float damageVariance = 0.15f;

        [Header("Defesa / Mitigação")]
        public int armorBase     = 0;
        [Tooltip("Defesa fixa por ponto de VIT (GDD-020 §7). 0,5 = 1 de defesa a cada 2 de VIT (balanceamento 2026-11-13).")]
        public float armorPerVIT = 1f;
        [Tooltip("Redução PERCENTUAL de dano físico por ponto de VIT, somada à defesa fixa (armorPerVIT). 0 = desligada (valor atual).")]
        public float armorPctPerVIT = 0f;
        public float armorPctMax    = 0.6f;
        public int magicResistBase  = 0;
        public int magicResistPerWIS = 1;

        [Header("Magia")]
        [Tooltip("Legado: regen por round. A Mana agora volta por tick (GameTuning.manaRegenTicks) e Concentrar dá GameTuning.concentrateMana.")]
        public float manaRegenBase = 1f;
        public float manaRegenPerWIS = 1f;
    }

    /// <summary>
    /// Bloco de status inicial de uma entidade — editável no GameTuning.
    /// Atributos em float (balanceamento fino); footprint/alcance em tiles (int).
    /// </summary>
    [Serializable]
    public class UnitStatBlock
    {
        public float STR = 1f, VIT = 1f, DEX = 1f, AGI = 1f, INT = 1f, WIS = 1f;
        public int   Footprint   = AttributeStats.DefaultFootprint;   // GDD-028: unidade padrão 4×4 (escala de 2026-12-05)
        public int   AttackRange = 1;

        public AttributeStats ToAttributeStats() => new AttributeStats
        {
            STR = STR, VIT = VIT, DEX = DEX, AGI = Mathf.Min(AGI, CharacterConfig.AgiMax), INT = INT, WIS = WIS,
            Footprint = Footprint, AttackRange = AttackRange,
        };
    }

    [Serializable]
    public class AttributeStats
    {
        [Header("Atributos primários")]
        public float STR = 1f;
        public float VIT = 1f;
        public float DEX = 1f;
        public float AGI = 1f;
        public float INT = 1f;
        public float WIS = 1f;

        public const int DefaultFootprint = 4;   // 2026-12-05: escala 2,3,4,5,6,7 (Tiny..Gargantuan); jogador = Medium 4×4
        public int Footprint = DefaultFootprint;

        public static StatFormulas Formulas = new StatFormulas();
        private static StatFormulas F => Formulas ?? (Formulas = new StatFormulas());

        public int WeaponDamage = -1;
        // Equipamento (GDD-021): defesa das armaduras e peso acima do limite (preenchidos por Equipment.ApplyTo).
        public int ArmorPhys, ArmorMag, OverWeight;
        public int AttackRange = 1;
        // Curva de dano da arma (2026-12-20): dano = atributo × AttrK + dano da arma + TileBonus × tiles contados.
        // SplitStrike = true é a conta antiga (golpe cheio repartido pelas células da forma): armas sem estes campos,
        // garras de fera e desarmado.
        public bool SplitStrike = true;
        public int  AttrK = 1, TileBonus = 0, TileFloor = 1, TileCap = 0;
        /// <summary>
        /// Alcance só da arma (base + arma), sem o bônus de corpo a corpo e sem o de tamanho: é o alcance do
        /// golpe de oportunidade (Marcus, 2026-12-20). 0 = não preenchido (cai no AttackRange).
        /// </summary>
        public int WeaponReach = 0;
        public bool strScalesDamage = true; // false para armas ranged com range > strDamageMaxRange
        /// <summary>Arma à distância: o dano escala com a DEX (antes não escalava com nada: o Arco Longo batia 1).</summary>
        public bool dexScalesDamage = false;

        /// <summary>HP base + VIT × hpPerVIT × multiplicador de tamanho (maior = mais HP por VIT).</summary>
        public int MaxHP => Mathf.RoundToInt(F.hpBase + VIT * F.hpPerVIT * UnitSize.Of(Footprint).hpPerVit);
        /// <summary>Mana = base 1 + WIS × multiplicador de tamanho (Tiny ×6 → Gargantuan ×0,33).</summary>
        public int MaxMana => Mathf.RoundToInt(F.manaBase + WIS * F.manaPerWIS * UnitSize.Of(Footprint).manaPerInt);
        /// <summary>
        /// GDD-020: dano de CADA tile que o golpe pega no alvo. Dano da arma × (1 + atributo × %):
        /// STR para corpo a corpo, DEX para distância. A porcentagem não favorece armas largas nem estreitas.
        /// </summary>
        public float DamagePerTile
        {
            get
            {
                var c = Curve;
                // Conta nova: dano por célula da forma inteira, no golpe típico (usado em terreno e muralha).
                return c.Split ? c.PerTile(0) : c.Total(c.Count(ShapeTiles)) / Mathf.Max(1, ShapeCells);
            }
        }

        /// <summary>A curva de dano desta unidade, com o atributo de agora (postura e buffs já aplicados).</summary>
        public StrikeCurve Curve
        {
            get
            {
                // GDD-028 (1:1): 1 ponto de atributo = +1 dano, somado ao dano da arma. Sem multiplicadores ocultos.
                float attr = Mathf.Max(0f, strScalesDamage ? STR : dexScalesDamage ? DEX : 0f);
                float baseDmg = WeaponDamage >= 0 ? WeaponDamage : F.weaponBase;
                return new StrikeCurve
                {
                    Split = SplitStrike, ShapeCells = Mathf.Max(1, ShapeCells),
                    Fixed = SplitStrike ? baseDmg + attr : baseDmg + attr * Mathf.Max(0, AttrK),
                    Bonus = TileBonus, Floor = Mathf.Max(1, TileFloor), Cap = TileCap,
                };
            }
        }
        /// <summary>Tiles que contam no dano (piso e teto da arma), depois da conversão por tamanho do alvo.</summary>
        public int CountTiles(int raw) => Curve.Count(raw);
        /// <summary>Dano por tile para <paramref name="counted"/> tiles contados (golpe × este valor = dano).</summary>
        public float PerTileFor(int counted) => Curve.PerTile(counted);

        /// <summary>Copia da arma a curva de dano (usado ao equipar e ao trocar para a 2ª mão).</summary>
        public void LoadStrike(WeaponDef w)
        {
            SplitStrike = w == null || w.splitAcrossShape;
            AttrK = w != null ? w.attrK : 1; TileBonus = w != null ? w.tileBonus : 0;
            TileFloor = w != null ? w.tileFloor : 1; TileCap = w != null ? w.tileCap : 0;
        }
        /// <summary>Tiles que a forma da arma pega num alvo 3×3 quando centralizada nele (clique na unidade).</summary>
        public int ShapeTiles = 1;
        /// <summary>Células da forma da arma (todas, dentro ou fora do alvo). Divide o golpe cheio entre elas.</summary>
        public int ShapeCells = 1;
        /// <summary>Dano de um golpe centralizado num alvo 3×3 (antes de defesa): dano por tile × tiles da forma.</summary>
        public int PhysicalDamage { get { var c = Curve; return c.Split ? Mathf.RoundToInt(DamagePerTile * Mathf.Max(1, ShapeTiles)) : Mathf.RoundToInt(c.Total(c.Count(Mathf.Max(1, ShapeTiles)))); } }

        /// <summary>Peso da arma: o atributo conta × (ticks ÷ 2). Arma de 1 tick bate metade por golpe, a de 3 bate 1,5×.</summary>
        public float WeightFactor => Mathf.Max(1, AttackTicks) / 2f;
        public int MagicDamage => Mathf.RoundToInt(INT * F.dmgPerINT);
        public int Initiative => Mathf.RoundToInt(AGI * F.iniPerAGI + DEX * F.iniPerDEX);
        public int MoveBudget => Footprint + Mathf.RoundToInt(AGI * F.movePerAGI);
        /// <summary>
        /// Tiles que UMA ação de andar cobre (GDD-016 §2): base + AGI, até maxTilesPerMove.
        /// </summary>
        public int MoveStep
        {
            get
            {
                var T = Tuning.Get();
                // Movimento por AGI é o mesmo para todos os tamanhos (decisão do Marcus).
                int tiles = Mathf.RoundToInt(T.moveTilesBase + AGI * T.moveTilesPerAGI);
                tiles = Mathf.Min(tiles, Mathf.Max(1, T.maxTilesPerMove)) - OverWeight;   // peso acima do limite (GDD-021 §4)
                return Mathf.Max(1, tiles);
            }
        }

        /// <summary>
        /// Ticks entre cada ponto de Stamina regenerado. A AGI acima de agiRegenFrom acelera:
        /// a andada já está no teto, então o excedente vira fôlego (GDD-016 §13).
        /// </summary>
        public int StaminaRegenTicks
        {
            get
            {
                var T = Tuning.Get();
                int bonus = Mathf.Max(0, Mathf.FloorToInt(AGI) - T.agiRegenFrom) / Mathf.Max(1, T.agiRegenStep);
                return Mathf.Max(1, T.staminaRegenTicks - bonus);
            }
        }

        /// <summary>Ticks base do ataque, pelo peso da arma equipada (GDD-016 §2.1).</summary>
        public int AttackTicks = 2;

        /// <summary>Stamina máxima: reserva do Corpo (GDD-016 §3). STR, VIT e DEX contam; a AGI acelera a regeneração.</summary>
        public int MaxStamina
        {
            get
            {
                var T = Tuning.Get();
                // Cada ponto de atributo vale 1 na sua própria conta; o tamanho NÃO multiplica a stamina.
                return Mathf.Max(1, Mathf.RoundToInt(T.staminaBase + (STR + VIT + DEX) * T.staminaPerBodyPoint));
            }
        }
        public int ActionPoints => Mathf.Max(Tuning.Get().minActionPoints, Mathf.RoundToInt(AGI * F.apPerAGI));
        public int BonusActionPoints => Mathf.RoundToInt(DEX * F.bapPerDEX);
        public int BonusMoveBudget => Mathf.Max(1, F.bonusMoveBudget);

        /// <summary>
        /// Ticks entre cada ponto de Mana regenerado (GDD-019 §4). A WIS acelera:
        /// a cada wisRegenStep pontos, a Mana volta 1 tick mais cedo.
        /// </summary>
        public int ManaRegenTicks
        {
            get
            {
                var T = Tuning.Get();
                int bonus = Mathf.FloorToInt(WIS) / Mathf.Max(1, T.wisRegenStep);
                return Mathf.Max(1, T.manaRegenTicks - bonus);
            }
        }

        /// <summary>Stamina devolvida no fim de cada round (ticks do round ÷ StaminaRegenTicks).</summary>
        public int StaminaPerRound => Mathf.Max(1, Tuning.Get().ticksPerRound) / Mathf.Max(1, StaminaRegenTicks);
        /// <summary>Mana devolvida no fim de cada round (ticks do round ÷ ManaRegenTicks).</summary>
        public int ManaPerRound => Mathf.Max(1, Tuning.Get().ticksPerRound) / Mathf.Max(1, ManaRegenTicks);

        /// <summary>Mana imediata que a ação Concentrar dá, além da regeneração normal (GDD-019 §4).</summary>
        public int ConcentrateMana => Mathf.Max(0, Tuning.Get().concentrateMana);

        /// <summary>Legado (regen por round). Mantido só para leitura; o jogo usa ManaRegenTicks + ConcentrateMana.</summary>
        public int ManaRegen => Mathf.RoundToInt(F.manaRegenBase + WIS * F.manaRegenPerWIS);

        public float HitChance => Mathf.Clamp01(F.baseHitChance + DEX * F.hitPerDEX);
        /// <summary>Unidades menores esquivam melhor (multiplicador inverso ao tamanho).</summary>
        public float DodgeChance => Mathf.Clamp01(AGI * F.dodgePerAGI * UnitSize.Of(Footprint).dodge - OverWeight * 0.04f);
        public float CritChance => Mathf.Clamp01(DEX * F.critPerDEX);
        public int PhysicalDefense => Mathf.Max(0, F.armorBase + Mathf.RoundToInt(VIT * F.armorPerVIT) + ArmorPhys);   // inteiro, nunca negativo
        /// <summary>Redução percentual do dano físico pela VIT (0..armorPctMax).</summary>
        public float PhysicalReduction => Mathf.Clamp(VIT * F.armorPctPerVIT, 0f, F.armorPctMax);
        public int MagicDefense => Mathf.Max(0, F.magicResistBase + Mathf.RoundToInt(WIS * F.magicResistPerWIS) + ArmorMag);   // inteiro, nunca negativo

        public HitResult RollHit(float attackerHitChance, float targetDodgeChance)
        {
            // Fixed-point: evitar float-ordering divergente em MP
            if (BattleRng.Roll10000() < Mathf.RoundToInt(CritChance * 10000f))
                return HitResult.Critical;
            float effectiveChance = attackerHitChance - targetDodgeChance;
            if (BattleRng.Roll10000() < Mathf.RoundToInt(effectiveChance * 10000f))
                return HitResult.Hit;
            return HitResult.Miss;
        }

        /// <summary>Critico independente de dodge (usado em ataques de tile, que nao rolam esquiva).</summary>
        private bool _rollCritLast;
        public bool RollCritLast => _rollCritLast;
        public bool RollCrit()
        {
            _rollCritLast = BattleRng.Roll10000() < Mathf.RoundToInt(CritChance * 10000f);
            return _rollCritLast;
        }

        /// <summary>
        /// Rola o dano de um golpe destas stats (atacante) contra <paramref name="defender"/>.
        /// A variância é do atacante; armadura % (VIT), defesa flat e defesa mágica são do DEFENSOR.
        /// Antes de 2026-11-11 a redução usava as stats do próprio atacante (VIT alta batia mais
        /// fraco e não protegia). Sem defensor, usa estas stats (compatibilidade de testes antigos).
        /// </summary>
        /// <summary>Dano bruto (variação + redução física), sem tirar a defesa fixa: quem chama subtrai do total.</summary>
        public int RollGross(int baseDamage, AttributeStats defender = null)
        {
            var d = defender ?? this;
            int varInt = Mathf.RoundToInt(baseDamage * F.damageVariance);
            int variance = varInt > 0 ? BattleRng.Next(-varInt, varInt + 1) : 0;
            return Mathf.Max(0, Mathf.RoundToInt((baseDamage + variance) * (1f - d.PhysicalReduction)));
        }

        public int RollDamage(int baseDamage, bool isPhysical, AttributeStats defender = null)
        {
            var d = defender ?? this;
            float halfRange = baseDamage * F.damageVariance;
            int varInt = Mathf.RoundToInt(halfRange);
            // [−varInt, +varInt] determinístico
            int variance = varInt > 0 ? BattleRng.Next(-varInt, varInt + 1) : 0;
            int dmg = baseDamage + variance;
            if (isPhysical) dmg = Mathf.RoundToInt(dmg * (1f - d.PhysicalReduction));
            dmg -= isPhysical ? d.PhysicalDefense : d.MagicDefense;
            return Mathf.Max(Tuning.Get().minDamageFloor, dmg);
        }
    }

    // ------------------------------------------------------------------ ARMAS

    /// <summary>Definição de uma arma (dano base e alcance).</summary>
    [Serializable]
    public class WeaponDef
    {
        public WeaponDef MemberwiseCloneShallow() => (WeaponDef)MemberwiseClone();
        /// <summary>Alcance somado pela raridade (rara +1, épica +2). Não vai para o asset.</summary>
        [System.NonSerialized] public int rarityRange;
        /// <summary>
        /// Alcance do TIPO de arma, sem o bônus de raridade (2026-12-02, feedback #77: "20 de força e uma arma
        /// azul não dá dano"). Corpo a corpo × distância se decide por aqui: o +1 de alcance do machado raro
        /// passava do limite strDamageMaxRange (0) e o dano dele passava a escalar com DEX em vez de STR.
        /// </summary>
        public int KindRange => range - rarityRange;
        /// <summary>Tiles contados no dano (piso e teto da conta nova). Conta antiga: sem mudança.</summary>
        public int CountTiles(int raw)
        {
            if (raw <= 0 || splitAcrossShape) return raw;
            int n = Mathf.Max(raw, Mathf.Max(1, tileFloor));
            return tileCap > 0 ? Mathf.Min(n, Mathf.Max(tileCap, Mathf.Max(1, tileFloor))) : n;
        }
        public string id;          // = prefixo do sprite, ex "Hatchet" → HatchetattackNE_0
        public string displayName; // ex "Machado"
        [Tooltip("GDD-020: dano POR TILE que a forma pega no alvo.")]
        public int    damage = 1;
        public int    range  = 1;  // alcance (tiles)
        [Tooltip("GDD-020: forma do golpe (quais tiles ele pega). Gira na direção do golpe.")]
        public AttackShapeKind shape = AttackShapeKind.Single;
        [Tooltip("Largura da forma (perpendicular ao golpe). Linha/1 tile: 1.")]
        public int shapeWidth = 1;
        [Tooltip("Comprimento da forma (na direção do golpe).")]
        public int shapeLength = 1;
        [Tooltip("Conta antiga: o golpe cheio (dano + atributo) é repartido pelas células da forma. Desligado = conta nova.")]
        public bool splitAcrossShape = true;
        [Tooltip("Conta nova: cada ponto de atributo (STR no corpo a corpo, DEX à distância) soma este tanto de dano.")]
        public int  attrK = 1;
        [Tooltip("Conta nova: dano somado por tile que pega o alvo.")]
        public int  tileBonus = 0;
        [Tooltip("Conta nova: mínimo de tiles contados quando a forma encosta no alvo.")]
        public int  tileFloor = 1;
        [Tooltip("Conta nova: máximo de tiles contados (0 = sem teto).")]
        public int  tileCap = 0;
        [Tooltip("Ações do ataque (2026-11-15): arma de 1 mão = 1, de 2 mãos = 2 (mínimo); Arco Longo 3. A DEX não muda.")]
        public int    attackTicks = 2;
        [Tooltip("Dureza: quanto dano FIXO o Bloquear absorve com esta arma/escudo (PF2e: Shield Block).")]
        public int    blockHardness = 2;

        [Header("Magia (conduíte)")]
        public SpellElement elementAffinity = SpellElement.None;
        [Tooltip("Multiplica o dano/cura das magias de quem empunha (cajados são conduítes melhores).")]
        public float spellPowerMult = 1f;
        [Tooltip("Células somadas ao alcance das magias.")]
        public int spellRangeBonus = 0;

        /// <summary>
        /// Aplica a arma aos stats: dano base, peso em ticks, alcance (base + arma) e qual
        /// atributo escala (STR corpo a corpo, DEX à distância). Fonte única para a batalha
        /// (Unit.EquipWeapon) e para a ficha na criação de personagem. null = desarmado.
        /// </summary>
        public static void ApplyTo(AttributeStats stats, WeaponDef w, GameTuning tuning)
        {
            if (stats == null) return;
            int baseRange = tuning != null ? tuning.baseAttackRange : 1;
            if (w != null)
            {
                stats.WeaponDamage = w.damage;
                stats.ShapeTiles = AttackShape.CenteredTiles(w);
                stats.ShapeCells = AttackShape.CellCount(w);
                stats.LoadStrike(w);
                stats.AttackTicks = Mathf.Max(1, w.attackTicks);
                // Reach por tamanho (PF2e Table 9-1): Large +1, Huge +2, Gargantuan +3, Tiny -1.
                stats.strScalesDamage = w.KindRange <= (tuning != null ? tuning.strDamageMaxRange : 4);
                // 2026-11-30: corpo a corpo ganha alcance extra (o corpo tem poucos sub-tiles; 1–2 era encostar).
                int melee = stats.strScalesDamage && tuning != null ? tuning.meleeReachBonus : 0;
                stats.AttackRange = Mathf.Max(1, baseRange + w.range + melee + UnitSize.Of(stats.Footprint).reach);
                // Corpo a corpo: o golpe de oportunidade alcança o comprimento da FORMA da arma (Marcus, 2026-12-20);
                // à distância nem entra (só corpo a corpo contra-ataca).
                stats.WeaponReach = stats.strScalesDamage ? Mathf.Max(1, w.range + Mathf.Max(1, w.shapeLength))
                                                          : Mathf.Max(1, baseRange + w.range);
                stats.dexScalesDamage = !stats.strScalesDamage;
            }
            else
            {
                stats.WeaponDamage = tuning != null ? tuning.unarmedDamage : 1;
                stats.LoadStrike(null);
                stats.ShapeTiles = 1;
                stats.ShapeCells = 1;
                stats.AttackTicks = tuning != null ? Mathf.Max(1, tuning.ticksUnarmed) : 1;
                stats.AttackRange = Mathf.Max(1, baseRange + (tuning != null ? tuning.unarmedRange + tuning.meleeReachBonus : 0)
                                                  + UnitSize.Of(stats.Footprint).reach);
                stats.WeaponReach = Mathf.Max(1, baseRange + (tuning != null ? tuning.unarmedRange : 0));
                stats.strScalesDamage = true;
                stats.dexScalesDamage = false;
            }
        }
    }

    // ------------------------------------------------------------------ SEQUÊNCIA DE AÇÕES

    /// <summary>
    /// Dano de um golpe físico em função dos tiles que pegam o alvo. Conta nova: Fixed + Bonus × tiles, com os tiles
    /// presos entre Floor e Cap. Conta antiga (Split): Fixed repartido pelas células da forma.
    /// </summary>
    public struct StrikeCurve
    {
        public bool Split;
        public int ShapeCells, Floor, Cap;
        public float Fixed, Bonus;

        public int Count(int raw)
        {
            if (raw <= 0 || Split) return raw;
            int n = Mathf.Max(raw, Floor);
            return Cap > 0 ? Mathf.Min(n, Mathf.Max(Cap, Floor)) : n;
        }
        public float Total(int counted) => counted <= 0 ? 0f : Split ? Fixed / Mathf.Max(1, ShapeCells) * counted : Fixed + Bonus * counted;
        public float PerTile(int counted) => Split ? Fixed / Mathf.Max(1, ShapeCells) : (counted <= 0 ? 0f : (Fixed + Bonus * counted) / counted);
    }

    /// <summary>Novos tipos entram no FIM para manter os inteiros do PlanWire estáveis (Spell=4, Breathe=5).</summary>
    public enum ActionType { Move, Attack, Concentrate, Wait, Spell, Breathe, UseItem }   // UseItem (2026-11-30): poção da mochila

    /// <summary>Magia planejada (GDD-019): id do catálogo + alvo (unidade ou tile; alcance −1 = sem alvo).</summary>
    public struct PlannedSpell
    {
        public string     SpellId;
        public Unit       TargetUnit;
        public Vector2Int TargetTile;
        /// <summary>Incrementos escolhidos ao planejar (flags de SpellBoost, GDD-023).</summary>
        public int        Boosts;
        /// <summary>Muralha: cantos dos blocos 4×4 planejados, em linha ou pilares (null nas outras magias; o anel sai de TargetTile).</summary>
        public List<Vector2Int> Pieces;
        /// <summary>Muralha: o que ela faz (WallAct; 0 = linha) e, ao usar de novo, qual parede e para que lado (WallPlan.Dirs).</summary>
        public int WallAct, WallId, WallDir;
        /// <summary>Planejamento: onde quem conjura para, quando difere de TargetTile (Dash que empurra). Não vai pela rede.</summary>
        public Vector2Int? PlanEnd;
        /// <summary>Planejamento: a parada que o jogador viu ao mirar (null = ainda é o PlanEnd). A fila muda, o PlanEnd acompanha, e o aviso compara com esta. Fica nesta máquina.</summary>
        public Vector2Int? Seen;
        public SpellDef   Def => SpellBoosts.Apply(SpellCatalog.Get(SpellId), Boosts);
        /// <summary>Nome na fila e no histórico: a Muralha diz o formato ou o uso.</summary>
        public string     Name { get { var d = SpellCatalog.Get(SpellId); return d == null ? "Magia" : d.effect != SpellEffect.Barrier ? d.displayName : WallAct == (int)PangeaSkirmish.WallAct.Push ? "Empurrar a Muralha" : WallAct == (int)PangeaSkirmish.WallAct.Burst ? "Explodir a Muralha" : d.displayName + " em " + WallPlan.FormName(WallAct); } }
    }

    /// <summary>
    /// Uma entrada na sequência de ações planejadas de uma unidade.
    /// Index aponta para plannedPath (Move) ou plannedAttacks (Attack).
    /// IsBonus = potencializada com 1 PAB (Golpe Poderoso / Passo Rápido).
    /// BonusStep = destino do passo extra (válido se Type==Move && IsBonus).
    /// </summary>
    public struct ScheduledAction
    {
        public ActionType Type;
        public int        Index;
        public bool       IsBonus;     // potencializada com 1 PAB (Golpe Poderoso/Incremento)
        public bool       IsAimed;     // mirada com 1 PAB (Mirar): +DEX no próximo ataque
        public Vector2Int BonusStep;   // destino do passo extra (Type==Move && IsBonus)
        // Veio do round anterior (2026-11-30): continua editável no planejamento. Se for mantida,
        // segue de onde parou (CarriedElapsed); o que já foi pago (Stamina/Mana) não é cobrado de novo.
        public bool       Carried;
        public int        CarriedElapsed;
        public bool       CarriedPaid;
        public int        CarriedPaidStamina;
        public int        CarriedDuration;   // duração na fila (Esperar não segue a regra: pode ser longo)
        /// <summary>
        /// Espremer (2026-12-20): ticks a mais desta andada por atravessar vãos (1 por vão). DERIVADO do plano e do mapa
        /// (Unit.RefreshSqueeze), nunca enviado pela rede: toda máquina calcula o mesmo valor.
        /// </summary>
        public int        SqueezeExtra;
    }

    /// <summary>
    /// Ação já comprometida na fila de ticks da unidade (GDD-014). Autocontida: guarda
    /// destino/ataque por valor, então sobrevive entre pontos de decisão (carry-over).
    /// </summary>
    [Serializable]
    public class QueuedAction
    {
        public ActionType    Type;
        public Vector2Int    Dest;       // Move
        public PlannedAttack Attack;     // Attack
        public PlannedSpell  Spell;      // Spell
        public string        ItemId;     // UseItem: id da poção (ex.: "pot:heal")
        public bool          IsBonus;
        public bool          IsAimed;
        public int           Duration;   // ticks totais
        public int           Elapsed;    // ticks já decorridos
        public int           DamageTaken; // Spell Elemental: dano recebido durante a conjuração
        public bool          Interrupted; // Spell Elemental: passou do limite (GDD-019 §1)
        public bool          Paid;        // Spell: custo pago no tick em que começou (2026-11-14)
        // Marcas da barra de ticks (2026-11-30)
        public bool          IsReaction;  // espera de 1 tick que a reação pôs na frente da fila
        public bool          IsLost;      // tempo perdido: resto de uma ação interrompida
        public int           LostTicks;   // ticks já feitos que a reação jogou fora (a ação recomeçou do zero)
        public int           PushedAtTick = -1; // tick global em que uma reação empurrou esta ação
        public int Remaining => Mathf.Max(0, Duration - Elapsed);
        /// <summary>Cópia independente (a lista de blocos da Muralha também).</summary>
        public QueuedAction Clone()
        {
            var c = (QueuedAction)MemberwiseClone();
            if (Spell.Pieces != null) c.Spell.Pieces = new List<Vector2Int>(Spell.Pieces);
            return c;
        }
    }

    /// <summary>Duração das ações em ticks (GDD-014 §2). Determinístico (só stats + tuning).</summary>
    public static class TickRules
    {
        public static int BaseTicks(ActionType type, bool isBonus)
        {
            var T = Tuning.Get();
            switch (type)
            {
                case ActionType.Move:        return T.ticksMove;
                case ActionType.Attack:      return T.ticksUnarmed + (isBonus ? T.ticksPowerStrikeExtra : 0);
                case ActionType.Concentrate: return T.ticksConcentrate;
                case ActionType.Breathe:     return T.ticksConcentrate;   // Respirar: espelho do Concentrar
                case ActionType.UseItem:     return 1;                    // beber uma poção: 1 tick
                case ActionType.Spell:       return T.ticksConcentrate; // sem SpellDef: usa Duration(u, type, bonus, spell)
                default:                     return T.ticksWait;
            }
        }

        /// <summary>
        /// Ataque: ticks fixos da arma (1 mão = 1, 2 mãos ≥ 2; a DEX não muda — 2026-11-15). Magias, Concentrar e
        /// Respirar: base − ⌊DEX / dexPointsPerTick⌋, mínimo 1 (degraus legíveis no planejamento).
        /// Andar e Esperar não escalam (o alcance da andada é da AGI). A base do ataque é o
        /// peso da arma da unidade.
        /// </summary>
        public static int Duration(Unit u, ActionType type, bool isBonus) => Duration(u, type, isBonus, null);

        /// <summary>Magias usam spell.ticksBase como base; a DEX encurta magias, Concentrar e Respirar (ataque, andar e esperar não).</summary>
        public static int Duration(Unit u, ActionType type, bool isBonus, SpellDef spell)
        {
            int b = BaseTicks(type, isBonus);
            if (type == ActionType.Spell && spell != null) b = Mathf.Max(1, spell.ticksBase);
            if (u == null) return Mathf.Max(1, b);
            // Ataque (2026-11-15): ticks fixos pela arma; o golpe poderoso soma +1 tick.
            if (type == ActionType.Attack)
                return AttackTicks(WeaponCatalog.Get(u.weaponId), u.stats.AttackTicks) + (isBonus ? Tuning.Get().ticksPowerStrikeExtra : 0);
            if (type == ActionType.Wait || type == ActionType.Move) return Mathf.Max(1, b);
            return DexShortened(b, u.stats.DEX);
        }

        /// <summary>Ticks de um ataque com a arma: 1 mão = 1, 2 mãos = no mínimo 2 (Arco Longo 3). Garras e desarmado usam o valor dado.</summary>
        public static int AttackTicks(WeaponDef w, int fallback)
        {
            if (w == null || w.id == "Claws" || w.id == "ClawsLarge") return Mathf.Max(1, fallback);
            return Equipment.IsTwoHanded(w) ? Mathf.Max(2, w.attackTicks) : 1;
        }

        /// <summary>Magias, Concentrar e Respirar: −1 tick a cada dexPointsPerTick de DEX, mínimo 1.</summary>
        public static int DexShortened(int baseTicks, float dex)
        {
            int step = Mathf.Max(1, Tuning.Get().dexPointsPerTick);
            return Mathf.Max(1, baseTicks - Mathf.FloorToInt(Mathf.Max(0f, dex) / step));
        }

        // ---- Custos em Stamina (GDD-016 §3) ----
        public static int StaminaCost(ScheduledAction a)
        {
            var T = Tuning.Get();
            int c = 0;
            if (a.Type == ActionType.Attack && a.IsBonus) c += T.staminaPowerStrike;
            if (a.Type == ActionType.Attack && a.IsAimed) c += T.staminaAim;
            if (a.Type == ActionType.Move   && a.IsBonus) c += T.staminaQuickStep;
            return a.Carried ? Mathf.Max(0, c - a.CarriedPaidStamina) : c;   // carregada: só o que é novo
        }

        /// <summary>Ticks que a ação ainda ocupa (carregada: desconta o que já andou no round anterior).</summary>
        public static int Duration(Unit u, ScheduledAction a) =>
            Mathf.Max(1, FullDuration(u, a) - (a.Carried ? a.CarriedElapsed : 0));

        public static int FullDuration(Unit u, ScheduledAction a) =>
            a.Carried && (a.Type == ActionType.Wait || a.Type == ActionType.Move) && a.CarriedDuration > 0 ? a.CarriedDuration
          : Duration(u, a.Type, a.IsBonus, a.Type == ActionType.Spell ? SpellOf(u, a) : null)
            + (a.Type == ActionType.Move && !(a.Carried && a.CarriedDuration > 0) && !a.IsBonus ? Mathf.Max(0, a.SqueezeExtra) : 0);

        /// <summary>SpellDef de uma ação Spell do plano (ou null).</summary>
        public static SpellDef SpellOf(Unit u, ScheduledAction a)
        {
            if (u == null || a.Type != ActionType.Spell || a.Index < 0 || a.Index >= u.plannedSpells.Count) return null;
            return u.plannedSpells[a.Index].Def;
        }

        /// <summary>Stamina do plano incluindo magia Física (GDD-019 §2).</summary>
        public static int StaminaCost(Unit u, ScheduledAction a)
        {
            int c = StaminaCost(a);
            var s = SpellOf(u, a);
            if (s != null && !(a.Carried && a.CarriedPaid)) c += s.StaminaPart;
            return c;
        }

        /// <summary>Mana do plano. Elemental: o custo todo; Física: o resto da metade (GDD-020 §6).</summary>
        public static int ManaCost(Unit u, ScheduledAction a)
        {
            var s = SpellOf(u, a);
            return s != null && !(a.Carried && a.CarriedPaid) ? s.ManaPart : 0;
        }
    }

    // ------------------------------------------------------------------ ATAQUE

    public enum AttackMode { Auto, Unit, Tile }

    /// <summary>Reações do rework de Ações Bônus. Disparadas por trigger na fase de ação.</summary>
    public enum ReactionKind { None, CounterAttack, Dodge, Block, Step, Intercept, HitAgain }   // HitAgain = antigo Olho certeiro + mira livre (2026-11-29)   // novos no fim (PlanWire usa int)

    /// <summary>Ataque planejado pelo jogador (ou IA) com alvo específico ou posição.</summary>
    public struct PlannedAttack
    {
        public AttackMode    Mode;
        public Unit          TargetUnit; // Mode == Unit
        /// <summary>Mode == Tile (mira livre, GDD-020 §3): a CÉLULA mirada (não um anchor 3×3).</summary>
        public Vector2Int    TargetTile;
        /// <summary>2026-11-30: golpe girado 90° (vertical ↔ horizontal), escolhido com R no planejamento.</summary>
        public bool          Vertical;
        /// <summary>Só em runtime (2026-12-05): ataque a unidade fora do alcance virou golpe livre no alcance máximo; sem bônus de mira livre.</summary>
        public bool          Clamped;
    }

    /// <summary>Posturas (GDD-020 §8.1). Valores fixos: vão no PlanWire como int.</summary>
    public enum Posture { Neutral, Aggressive, Defensive, Agile, Focused, Concentrated, Serene }

    public static class PostureRules
    {
        public static readonly Posture[] All =
            { Posture.Neutral, Posture.Aggressive, Posture.Defensive, Posture.Agile, Posture.Focused, Posture.Concentrated, Posture.Serene };

        /// <summary>Atributo que a postura aumenta e o que ela diminui ("" = nenhum).</summary>
        public static (string up, string down) Attrs(Posture p)
        {
            switch (p)
            {
                case Posture.Aggressive:   return ("STR", "VIT");
                case Posture.Defensive:    return ("VIT", "AGI");
                case Posture.Agile:        return ("AGI", "STR");
                case Posture.Focused:      return ("DEX", "AGI");
                case Posture.Concentrated: return ("INT", "VIT");
                case Posture.Serene:       return ("WIS", "STR");
                default:                   return ("", "");
            }
        }

        public static string Name(Posture p)
        {
            switch (p)
            {
                case Posture.Aggressive:   return "Agressiva";
                case Posture.Defensive:    return "Defensiva";
                case Posture.Agile:        return "Ágil";
                case Posture.Focused:      return "Focada";
                case Posture.Concentrated: return "Concentrada";
                case Posture.Serene:       return "Serena";
                default:                   return "Neutra";
            }
        }

        public static string Glyph(Posture p)
        {
            switch (p)
            {
                case Posture.Aggressive:   return "▲";
                case Posture.Defensive:    return "■";
                case Posture.Agile:        return "»";
                case Posture.Focused:      return "◎";
                case Posture.Concentrated: return "✶";
                case Posture.Serene:       return "≈";
                default:                   return "○";
            }
        }

        /// <summary>Texto do efeito com os números do tuning ("+2 STR, −1 VIT").</summary>
        public static string Effect(Posture p)
        {
            var (up, down) = Attrs(p);
            if (up == "") return "sem bônus";
            var T = Tuning.Get();
            return $"+{T.postureBonus} {up}, −{T.posturePenalty} {down}";
        }

        /// <summary>Soma (sign=+1) ou remove (sign=−1) o efeito da postura nos atributos.</summary>
        public static void Apply(AttributeStats s, Posture p, int sign)
        {
            var (up, down) = Attrs(p);
            if (up == "") return;
            var T = Tuning.Get();
            Add(s, up, sign * T.postureBonus);
            Add(s, down, -sign * T.posturePenalty);
        }

        private static void Add(AttributeStats s, string attr, float v)
        {
            switch (attr)
            {
                case "STR": s.STR += v; break;
                case "VIT": s.VIT += v; break;
                case "DEX": s.DEX += v; break;
                case "AGI": s.AGI += v; break;
                case "INT": s.INT += v; break;
                case "WIS": s.WIS += v; break;
            }
        }
    }

    /// <summary>Formas de golpe (GDD-020 §1).</summary>
    public enum AttackShapeKind { Single, Line, Arc, Square, Semicircle, Diamond, Cross }   // novos no fim: o asset guarda o número

    /// <summary>
    /// Geometria das formas de ataque. A forma é posta sobre a célula mirada e gira na direção
    /// do golpe (do centro de quem ataca para a mira, em 8 direções). Determinístico: só inteiros.
    /// </summary>
    public static class AttackShape
    {
        /// <summary>Direção do golpe em 8 direções (diagonal quando os dois eixos são parecidos).</summary>
        public static Vector2Int Direction(Vector2Int fromCell, Vector2Int toCell)
        {
            int dx = toCell.x - fromCell.x, dy = toCell.y - fromCell.y;
            if (dx == 0 && dy == 0) return Vector2Int.up;
            int ax = System.Math.Abs(dx), ay = System.Math.Abs(dy);
            // diagonal se o eixo menor tiver pelo menos metade do maior
            int sx = System.Math.Sign(dx), sy = System.Math.Sign(dy);
            if (ax * 2 < ay) sx = 0;
            else if (ay * 2 < ax) sy = 0;
            return new Vector2Int(sx, sy);
        }

        /// <summary>Células que a forma pega, mirada em <paramref name="aim"/>, golpe vindo de <paramref name="fromCell"/>.</summary>
        public static List<Vector2Int> Cells(WeaponDef w, Vector2Int fromCell, Vector2Int aim, bool vertical = false)
        {
            var kind = w != null ? w.shape : AttackShapeKind.Single;
            int width = w != null ? Mathf.Max(1, w.shapeWidth) : 1;
            int length = w != null ? Mathf.Max(1, w.shapeLength) : 1;
            var d = Direction(fromCell, aim);
            var p = new Vector2Int(-d.y, d.x);                   // perpendicular
            // Golpe girado (2026-11-30): a forma vira 90° — o corte de lado vira de cima a baixo e vice-versa.
            if (vertical && kind != AttackShapeKind.Single) { var tmp = d; d = p; p = new Vector2Int(-tmp.x, -tmp.y); }
            var cells = new List<Vector2Int>();
            switch (kind)
            {
                case AttackShapeKind.Single:
                    cells.Add(aim);
                    break;
                case AttackShapeKind.Line:
                    // centrada na mira ao longo do golpe: linha 3 = atrás, mira, à frente
                    for (int i = 0; i < length; i++) cells.Add(aim + d * (i - (length - 1) / 2));
                    break;
                case AttackShapeKind.Arc:
                    // fileiras perpendiculares ao golpe; a primeira na mira, as outras para trás (lado de quem ataca)
                    for (int row = 0; row < length; row++)
                        for (int k = 0; k < width; k++)
                            cells.Add(aim - d * row + p * (k - (width - 1) / 2));
                    break;
                case AttackShapeKind.Square:
                    for (int x = 0; x < width; x++)
                        for (int y = 0; y < length; y++)
                            cells.Add(aim + new Vector2Int(x - (width - 1) / 2, y - (length - 1) / 2));
                    break;
                case AttackShapeKind.Semicircle:
                {
                    // Varredura (2026-11-29): fileiras ao longo do golpe, centradas na mira; a mais perto de quem
                    // ataca tem a largura cheia e as seguintes estreitam como um meio círculo (9×5 = 39 tiles).
                    int half = (width - 1) / 2, r2 = half * half + 4;
                    for (int row = 0; row < length; row++)
                    {
                        int span = 0;
                        while (span + 1 <= half && (span + 1) * (span + 1) + row * row <= r2) span++;
                        for (int k = -span; k <= span; k++)
                            cells.Add(aim + d * (row - (length - 1) / 2) + p * k);
                    }
                    break;
                }
                case AttackShapeKind.Diamond:
                {
                    // Losango centrado na mira, raio (largura − 1) / 2: 7 → 25 tiles. Não gira com o golpe.
                    int r = (width - 1) / 2;
                    for (int x = -r; x <= r; x++)
                        for (int y = -r; y <= r; y++)
                            if (Mathf.Abs(x) + Mathf.Abs(y) <= r) cells.Add(aim + new Vector2Int(x, y));
                    break;
                }
                case AttackShapeKind.Cross:
                {
                    // Cruz centrada na mira, braços de (largura − 1) / 2: 3 → 5 tiles.
                    int r = (width - 1) / 2;
                    cells.Add(aim);
                    for (int i = 1; i <= r; i++)
                    {
                        cells.Add(aim + new Vector2Int(i, 0)); cells.Add(aim + new Vector2Int(-i, 0));
                        cells.Add(aim + new Vector2Int(0, i)); cells.Add(aim + new Vector2Int(0, -i));
                    }
                    break;
                }
            }
            // Diagonal (2026-11-29): somar d e p inteiros deixa um xadrez com buracos. Arco e semicírculo
            // são redesenhados: cada célula ao redor vira coordenada local girada 45° e entra se cair na forma.
            if (d.x != 0 && d.y != 0 && (kind == AttackShapeKind.Arc || kind == AttackShapeKind.Semicircle))
            {
                var local = new HashSet<Vector2Int>();   // (lado, frente) da forma desenhada reta (golpe para cima)
                foreach (var c in Cells(w, aim + new Vector2Int(0, -20), aim)) local.Add(c - aim);
                cells.Clear();
                int R = width + length;
                const float inv = 0.70710678f;
                for (int ox = -R; ox <= R; ox++)
                    for (int oy = -R; oy <= R; oy++)
                    {
                        float along = (ox * d.x + oy * d.y) * inv;
                        float side  = (ox * p.x + oy * p.y) * inv;
                        // golpe reto para cima: frente = +y, perpendicular p=(-1,0) → lado = −x
                        var lc = new Vector2Int(-Mathf.RoundToInt(side), Mathf.RoundToInt(along));
                        if (local.Contains(lc)) cells.Add(aim + new Vector2Int(ox, oy));
                    }
            }
            // sem repetidas (diagonais podem coincidir)
            var unique = new List<Vector2Int>();
            foreach (var c in cells) if (!unique.Contains(c)) unique.Add(c);
            return unique;
        }

        /// <summary>Tiles de um footprint dentro das células.</summary>
        public static int TilesOn(List<Vector2Int> cells, Vector2Int anchor, int fp)
        {
            int n = 0;
            foreach (var c in cells)
                if (GridManager.InFootprint(anchor, fp, c)) n++;   // corpo em círculo (2026-11-29)
            return n;
        }

        /// <summary>Tiles que a forma pega num alvo do tamanho padrão (4×4) quando centralizada nele (golpe vindo de baixo).</summary>
        public static int CenteredTiles(WeaponDef w)
        {
            int fp = AttributeStats.DefaultFootprint;
            var anchor = new Vector2Int(10, 10);
            var center = anchor + new Vector2Int(fp / 2, fp / 2);
            return Mathf.Max(1, TilesOn(Cells(w, center + new Vector2Int(0, -2 * fp), center), anchor, fp));
        }

        /// <summary>Quantas células a forma tem ao todo (golpe vindo de baixo).</summary>
        public static int CellCount(WeaponDef w) =>
            Mathf.Max(1, Cells(w, new Vector2Int(0, -20), Vector2Int.zero).Count);

        /// <summary>Centro (célula) de um footprint.</summary>
        public static Vector2Int Center(Vector2Int anchor, int fp) => anchor + new Vector2Int(fp / 2, fp / 2);

        /// <summary>Texto curto da forma para a UI ("arco 3×1", "linha 3", "1 tile").</summary>
        public static string Describe(WeaponDef w)
        {
            if (w == null) return "1 tile";
            switch (w.shape)
            {
                case AttackShapeKind.Line:   return $"linha {Mathf.Max(1, w.shapeLength)}";
                case AttackShapeKind.Arc:    return w.shapeLength > 1 ? $"varredura {w.shapeWidth}×{w.shapeLength}" : $"arco {w.shapeWidth}×1";
                case AttackShapeKind.Square: return $"quadrado {w.shapeWidth}×{w.shapeLength}";
                case AttackShapeKind.Semicircle: return $"semicírculo {w.shapeWidth}×{w.shapeLength}";
                case AttackShapeKind.Diamond: return $"losango {w.shapeWidth}";
                case AttackShapeKind.Cross:  return $"cruz {w.shapeWidth}";
                default:                     return "1 tile";
            }
        }
    }
}
