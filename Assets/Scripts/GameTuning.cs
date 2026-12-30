using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Fonte única de tuning do jogo — TODOS os valores ajustáveis por design vivem aqui,
    /// organizados por sistema. Cada campo tem tooltip explicando o efeito prático de
    /// aumentar/diminuir. Editar o asset Assets/Resources/GameTuning.asset no Inspector.
    /// Acesso no código: Tuning.Get() (nunca retorna null).
    /// </summary>
    [CreateAssetMenu(fileName = "GameTuning", menuName = "Pangea/Game Tuning", order = 0)]
    public class GameTuning : ScriptableObject
    {
        // ═════════════════════════ COMBATE & REGRAS ═════════════════════════

        [Header("═══ COMBATE & REGRAS ═══")]
        [Tooltip("Segundos da fase de Planejamento por round. Menor = jogo mais frenético; maior = mais tempo para pensar.")]
        public float planningTime = 60f;

        [Header("═══ SEMI-TURNO POR TICKS (GDD-014) ═══")]
        [Tooltip("Segundos para decidir num ponto de decisão (SP). Em MP vale o planningTime da sala.")]
        public float decisionTime = 60f;
        [Tooltip("O relógio de decisão PARA enquanto há intenção armada ou prévia na tela, por no máximo este tempo total por ponto de decisão. Em rede, o host espera esse teto a mais.")]
        public float planningPauseBudget = 12f;
        [Tooltip("Janela entre ações (segundos) para incrementar a próxima ação (golpe poderoso, mirar).")]
        public float incrementWindowSeconds = 5f;   // 1,8 s não dava tempo de incrementar (2026-11-13)
        [Tooltip("Zoom mínimo (tamanho ortográfico) ao enquadrar o grupo durante as ações. Maior = mais longe.")]
        public float tickFrameMinSize = 14f;   // 2026-12-04 (feedback #81): 8 dava um zoom apertado que escondia o resto do grupo
        [Tooltip("Quantas ações à frente a fila de uma unidade pode ir.")]
        public int maxQueueTicks = 4;
        [Tooltip("Contra-atacar só com arma de alcance até este valor (corpo a corpo).")]
        public int counterMaxRange = 4;
        [Tooltip("GDD-021: arma de uma mão dá esta fração do dano por tile (as de duas mãos ficam com 100%).")]
        public float oneHandDamageMult = 1f;
        [Tooltip("GDD-021: golpe extra da segunda arma (mão esquerda), fração do dano.")]
        public float offhandDamageMult = 1f;
        [Tooltip("Esquivar anda 1 + AGI / este valor tiles.")]
        public float dodgeAgiPerMoveTile = 5f;   // round = 4 ticks, planejado por inteiro (2026-11-13)
        [Tooltip("Tiles por andada = moveTilesBase + AGI × moveTilesPerAGI, até maxTilesPerMove.")]
        public float moveTilesBase = 12f;
        public float moveTilesPerAGI = 1f;
        [Tooltip("Teto de tiles que uma ação de andar cobre.")]
        public int maxTilesPerMove = 6;

        [Header("═══ ESTÂMINA (GDD-016) ═══")]
        [Tooltip("Stamina máxima = staminaBase + (STR + VIT + DEX) × staminaPerBodyPoint.")]
        public float staminaBase = 1f;
        public float staminaPerBodyPoint = 1f;
        [Tooltip("Recupera 1 de Stamina a cada N ações.")]
        public int staminaRegenTicks = 3;
        [Tooltip("2026-11-30: Mana e Stamina voltam sozinhas no fim do round? Desligado: só Concentrar/Respirar.")]
        public bool passiveRegen = false;
        [Tooltip("AGI acima deste valor acelera a regeneração de Stamina (o excedente que a andada já não aproveita).")]
        public int agiRegenFrom = 6;
        [Tooltip("A cada N pontos de AGI acima de agiRegenFrom, a Stamina volta 1 ação mais cedo.")]
        public int agiRegenStep = 3;
        [Tooltip("Golpe poderoso multiplica o dano base por este valor (e custa +1 ação e Stamina).")]
        public float powerStrikeMult = 1f;
        public int staminaPowerStrike = 2;
        public int staminaAim = 1;
        public int staminaQuickStep = 1;
        public int staminaReaction = 2;

        [Header("Reações e posturas (GDD-020 §8)")]
        [Tooltip("Stamina de cada reação. Sem limite de frequência: a Stamina é o limite.")]
        public int reactCostDodge = 2;          // rebalance 2026-11-14: esquivar forte demais (era 1)
        public int reactCostBlock = 1;
        public int reactCostCounter = 3;
        public int reactCostIntercept = 2;
        [Tooltip("Legado: tiles por AGI. A esquiva agora tira uma FRAÇÃO dos tiles (dodgeFracPerAGI).")]
        public int dodgeAgiPerTile = 3;
        [Tooltip("Esquiva natural (contra arma) e Esquivar contra magia de alvo único tiram AGI × isto dos tiles do golpe, até dodgeFracCap. Contra golpe de 1 tile vira chance de errar. Contra forma/área, o Esquivar só anda (dodgeAgiPerMoveTile).")]
        public float dodgeFracPerAGI = 0.05f;   // era 0.06
        public float dodgeFracCap = 0.8f;        // 2026-12-06: teto 80% (era 0.5; antes 0.6)
        [Tooltip("Garras das feras: dano por tile, ações, forma arco 3×1.")]
        public int beastClawDamage = 4;   // 2026-11-29: garra = arma como outra qualquer (dano 4, igual às armas)
        public int beastClawTicks = 2;
        [Tooltip("Descida: a partir desta camada, um herói pronto pode vir no lugar de uma fera.")]
        public int coopRivalFromLayer = 2;
        [Tooltip("Descida: 1 chance em N de vir um herói pronto como inimigo (0 = nunca).")]
        public int coopRivalOneIn = 2;
        [Tooltip("Feras: fração do orçamento dos jogadores na camada 1 e multiplicador de força por tamanho (pequena, média, grande).")]
        public float beastBudgetFrac = 0.4f;
        public Vector3 beastSizeMul = new Vector3(1f, 1f, 1f);   // 2026-11-29: sem multiplicador oculto; o tamanho age pela UnitSize
        [Tooltip("Reação Olho certeiro (ataque à distância que ia errar): custo e bônus de crítico.")]
        public int reactCostTrueAim = 1;         // rebalance 2026-11-14: quase não valia (era 2)
        public float trueAimCritBonus = 0.60f;   // era 0.30
        [Tooltip("Mira livre (tile a tile): multiplicador de dano e bônus de acerto.")]
        public float freeAimDamageMult = 1f;
        public float freeAimHitBonus = 0.15f;
        [Tooltip("Projeção do turno: preenchimento da área de uma andada.")]
        public Color moveFillColor = new Color(0.32f, 0.58f, 1f, 0.20f);
        [Tooltip("Opacidade da silhueta 3D na parada final do plano.")]
        public float ghostAlphaFinal = 0.5f;
        [Tooltip("Quanto tempo a marca no chão de um golpe e de uma magia fica na tela (s).")]
        public float attackMarkSeconds = 1.9f;
        public float spellMarkSeconds = 2.4f;
        [Tooltip("Respirar: Stamina imediata (espelho do Concentrar).")]
        public int breatheStamina = 3;
        [Tooltip("Postura: pontos somados no atributo principal e tirados do secundário.")]
        public int postureBonus = 2;
        public int posturePenalty = 1;

        [Header("═══ MANA (GDD-019 §4) ═══")]
        [Tooltip("Recupera 1 de Mana a cada N ações.")]
        public int manaRegenTicks = 2;
        [Tooltip("A cada N pontos de WIS, a Mana volta 1 ação mais cedo.")]
        public int wisRegenStep = 4;
        [Tooltip("Mana imediata que Concentrar dá (além da regeneração normal).")]
        public int concentrateMana = 3;
        [Tooltip("Embotamento dos sentidos: abaixo desta fração da Mana máxima, a unidade perde alcance e acerto.")]
        [Range(0f, 1f)] public float dullManaFraction = 0.25f;
        [Tooltip("Células de alcance perdidas no embotamento (todos os ataques e magias; o alcance nunca cai abaixo de 1).")]
        public int dullRangePenalty = 1;
        [Tooltip("Acerto perdido no embotamento (0.10 = −10%).")]
        [Range(0f, 1f)] public float dullHitPenalty = 0.10f;

        [Header("═══ MAGIAS (GDD-019) ═══")]
        [Tooltip("Catálogo de magias. Vazio = usa SpellCatalog (4 Físicas + 15 Elementais) do código.")]
        public SpellDef[] spells = System.Array.Empty<SpellDef>();
        [Tooltip("Conjuração Elemental é interrompida se o conjurador tomar ≥ esta fração do HP máximo durante a duração.")]
        [Range(0f, 1f)] public float spellInterruptHpFraction = 0.25f;
        [Tooltip("Conduíte: desconto de Mana nas magias que usam o elemento do conduíte.")]
        public int conduitManaDiscount = 1;
        [Tooltip("Conduíte: bônus de potência (fração de POT) nas magias do elemento do conduíte.")]
        public float conduitPotBonus = 1f;
        [Tooltip("Potência mágica por ponto de INT. Dano/cura = (base × spellBaseMult + INT × spellPotPerINT × fator da magia) × conduíte da arma × spellValueMult.")]
        public float spellPotPerINT = 1f;
        [Tooltip("Multiplicador do valor base das magias (dano, cura, HP da Muralha).")]
        public float spellBaseMult = 1f;
        [Tooltip("Multiplicador geral do valor das magias (dano, cura, muralha, dano por ação). Rebalance 2026-11-14: 0,75.")]
        public float spellValueMult = 1f;
        [Tooltip("Multiplicador do dano por ação (Queimando, Magma).")]
        public float spellTickDamageMult = 1f;
        [Tooltip("Batida de quem é empurrado e para contra algo (árvore, rocha, parede, Muralha, borda do mapa ou outro corpo): dano por casa que faltava andar. Vale para o Dash, o Bloquear, o Interpor, a Explosão, a Onda do Passo do vento e a Muralha arrastada. A Rajada já tinha a própria batida (1 por casa). 0 = sem batida.")]
        public int pushCrashDamagePerCell = 1;   // 2026-12-30 (Marcus: "qualquer coisa que empurra deveria dar dano se bater num objeto")
        [Tooltip("Alcance em células = alcance da magia × este valor + INT × spellRangePerINT. Uma unidade ocupa 3 células: sem isto o alcance 3 do Magma era corpo a corpo.")]
        public float spellRangeMult = 6f;   // 2026-11-29: alcance = 6 + INT × 1
        [Tooltip("Células de alcance ganhas por ponto de INT.")]
        public float spellRangePerINT = 1f;
        [Tooltip("Raio da área em células = área da magia × este valor. 2 = uma Explosão pega o alvo e quem está colado nele.")]
        public float spellAreaMult = 1f;
        [Tooltip("Pausa (s) depois que as magias de uma ação resolvem, para o projétil e o impacto serem vistos.")]
        public float spellFxPause = 0.28f;
        [Tooltip("Ações base: andar (1 waypoint).")]
        public int ticksMove = 1;
        [Tooltip("Ações do ataque desarmado. Armas: 1 mão = 1, 2 mãos = 2 (Arco Longo 3); feras usam beastClawTicks.")]
        public int ticksUnarmed = 2;
        [Tooltip("Ações somadas à base da arma num golpe poderoso.")]
        public int ticksPowerStrikeExtra = 1;
        [Tooltip("Ações base: Concentrar e Respirar (a DEX tira 1 a cada dexPointsPerTick pontos, mínimo 1).")]
        public int ticksConcentrate = 2;
        [Tooltip("Ações de Esperar (timeout sem ação). Não escala com AGI.")]
        public int ticksWait = 1;
        [Tooltip("DEX encurta magias, Concentrar e Respirar em degraus: −1 ação a cada N pontos (mínimo 1 ação). Ataques NÃO: 1 mão = 1 ação, 2 mãos = 2 (Arco Longo 3).")]
        public int dexPointsPerTick = 10;
        [Tooltip("A cada N ações globais: status, efeitos de tile e reações renovam (equivale ao antigo round).")]
        public int ticksPerRound = 4;
        [Tooltip("Ações adicionadas à fila de quem reage.")]
        public int reactionTickCost = 1;
        [Tooltip("Segundos de resolução visual por ação (orçamento de animação).")]
        public float tickResolveTime = 0.4f;
        [Tooltip("Segundos extras de tolerância quando o tempo acaba com PA sobrando. 0 = corte seco no fim do timer.")]
        public float planningGraceSeconds = 2f;
        [Tooltip("Segundos do prompt de confirmação de ação bônus. Menor = decisão mais apressada.")]
        public float bonusConfirmSeconds = 3f;
        [Tooltip("Segundos para escolher o destino do passo rápido (ação bônus). Menor = escolha mais apressada.")]
        public float bonusStepSeconds = 5f;
        [Tooltip("Piso de Pontos de Ação por round — toda unidade age pelo menos isso, mesmo com stats baixos.")]
        public int minActionPoints = 1;
        [Tooltip("Dano mínimo após mitigação por defesa. 1 = todo golpe acertado tira pelo menos 1 de HP.")]
        public int minDamageFloor = 1;
        [Tooltip("Reações v2: escala de tempo (câmera lenta) enquanto alguém escolhe a reação.")]
        public float reactionSlowMo = 0.15f;
        public float dodgeSlowMo = 0.4f;   // câmera lenta enquanto o corpo esquiva
        [Tooltip("Fluxo contínuo: duração fixa de uma ação (s). Animações mais longas seguem tocando na ação seguinte.")]
        public float tickDuration = 0.5f;
        [Tooltip("Reações v2: segundos (tempo real) de câmera lenta antes da reação da IA, para ser vista.")]
        public float reactionAiBeat = 1.5f;
        [Tooltip("Dano de ataque sem arma equipada.")]
        public int unarmedDamage = 1;
        [Tooltip("Alcance (tiles) do ataque sem arma equipada. 0 = só alcança com a base.")]
        public int unarmedRange = 0;
        [Tooltip("Alcance natural da unidade além do footprint, em tiles (gap). Efetivo = base + arma.")]
        public int baseAttackRange = 1;
        [Tooltip("Armas com range (da arma, sem o base) ACIMA disso escalam o dano com DEX (dexDmgPctPerAttr) em vez de STR.")]
        public int strDamageMaxRange = 0;
        [Tooltip("Mirar: dano extra no próximo ataque = DEX * este fator.")]
        public float aimDexMultiplier = 1f;

        [Header("── Fórmulas de stats ──")]
        [Tooltip("Fórmulas derivadas (HP, mana, dano, movimento...) a partir dos atributos. Editar com cuidado — afeta todo o balanceamento.")]
        public StatFormulas statFormulas = new StatFormulas();

        // ═════════════════════════ PERSONAGENS PADRÃO & ARMAS ═════════════════════════


        [Tooltip("Catálogo de armas: dano e alcance de cada uma. Adicionar aqui novas armas (o id precisa bater com o spritesheet).")]
        // Tabela de armas (rebalanceada em 2026-11-12). Princípio: o atributo conta × (ticks ÷ 2),
        // então todas ficam perto do mesmo dano por tick e o que muda é o estilo: rápida e curta
        // (Machado), alcance (Espada de Ferro), golpe pesado (Machado de Ferro), à distância por
        // DEX (arcos), conduítes que reforçam magia (cajados). Antes o Machado batia 10 em 1 tick.
        public WeaponDef[] weapons = {
            new WeaponDef{ id="Hatchet", displayName="Machado", damage=4, range=0, attackTicks=1, shape=AttackShapeKind.Arc, shapeWidth=7, shapeLength=3, blockHardness=2, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="IronAxe", displayName="Machado de Ferro", damage=4, range=0, attackTicks=2, shape=AttackShapeKind.Semicircle, shapeWidth=9, shapeLength=5, blockHardness=2, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="WoodenSword", displayName="Espada de Madeira", damage=4, range=0, attackTicks=1, shape=AttackShapeKind.Line, shapeWidth=1, shapeLength=9, blockHardness=3, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="IronSword", displayName="Espada de Ferro", damage=4, range=0, attackTicks=1, shape=AttackShapeKind.Arc, shapeWidth=9, shapeLength=2, blockHardness=3, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="WoodenStaff", displayName="Cajado", damage=4, range=20, attackTicks=2, shape=AttackShapeKind.Diamond, shapeWidth=7, shapeLength=7, blockHardness=2, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="Scepter", displayName="Cetro", damage=4, range=20, attackTicks=1, shape=AttackShapeKind.Square, shapeWidth=3, shapeLength=3, blockHardness=2, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="ShortBow", displayName="Arco Curto", damage=4, range=21, attackTicks=2, shape=AttackShapeKind.Square, shapeWidth=3, shapeLength=3, blockHardness=0, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="LongBow", displayName="Arco Longo", damage=4, range=25, attackTicks=3, shape=AttackShapeKind.Square, shapeWidth=3, shapeLength=3, blockHardness=0, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="ApprenticeWand", displayName="Varinha", damage=4, range=19, attackTicks=1, shape=AttackShapeKind.Square, shapeWidth=3, shapeLength=3, blockHardness=1, spellPowerMult=1f, spellRangeBonus=0 },
            new WeaponDef{ id="ArcaneStaff", displayName="Cajado Arcano", damage=4, range=21, attackTicks=2, shape=AttackShapeKind.Diamond, shapeWidth=7, shapeLength=7, blockHardness=2, spellPowerMult=1f, spellRangeBonus=0 },
        };

        [Tooltip("Valor mínimo por atributo no editor de personagem do menu.")]
        public int attributeMin = 1;
        [Tooltip("Valor máximo por atributo no editor de personagem do menu.")]
        public int attributeMax = 20;
        [Tooltip("Teto da AGI na criação. A andada tem teto próprio (maxTilesPerMove); acima dele a AGI vira esquiva e fôlego.")]
        public int agiMax = 20;


        // ═════════════════════════ UNIDADES ═════════════════════════

        [Header("═══ UNIDADES: VISUAL ═══")]
        [Tooltip("2026-12-05: multiplicador visual das unidades (escala nova de corpos 2..7). 1.2 = +20%.")]
        public float unitVisualScale = 1.2f;
        [Tooltip("Escala do sprite relativa ao footprint. Maior = personagens maiores sobre os mesmos tiles.")]
        public float spriteScalePerFootprint = 1.12f;
        [Tooltip("Escala do losango de footprint relativa ao footprint no grid. 1 = cobre a célula exata.")]
        public float footprintScalePerFootprint = 0.95f;
        [Tooltip("Offset vertical do sprite (fração da escala) para assentar os pés no tile. Mais negativo = personagem desce.")]
        public float spriteFootOffsetRatio = -0.2017f;
        [Tooltip("Fração da altura do sprite onde nascem labels de dano (posição da 'cabeça'). Maior = labels mais altos.")]
        public float headHeightRatio = 0.9f;
        [Range(0f, 1f)] public float footprintAlpha = 0.50f;
        [Tooltip("Cor do footprint das unidades do jogador.")]
        public Color playerFootprintColor = new Color(0.30f, 0.60f, 1.00f, 0.80f);
        [Tooltip("Cor do footprint das unidades inimigas (jogadores adversários no MP e inimigos no SP).")]
        public Color enemyFootprintColor = new Color(1.00f, 0.38f, 0.20f, 0.80f);
        [Tooltip("Tint escurecido dos sprites inimigos (diferencia do jogador quando a classe é a mesma). Mais escuro = inimigos mais sombrios.")]
        public Color enemyTint = new Color(0.55f, 0.55f, 0.65f);
        [Tooltip("Cor do highlight de mira/hover sobre o alvo de ataque.")]
        public Color targetHoverColor = new Color(1f, 0.92f, 0.25f, 0.95f);
        [Tooltip("Cor persistente marcando 'esta unidade será atacada'.")]
        public Color attackMarkColor = new Color(0.20f, 0.03f, 0.03f, 0.95f);
        [Tooltip("Cor misturada ao selecionar uma unidade.")]
        public Color selectedTintColor = new Color(1f, 1f, 0.6f);
        [Range(0f, 1f)] public float selectedTintStrength = 0.5f;
        [Tooltip("Cor do flash no sprite ao tomar dano.")]
        public Color hitFlashColor = new Color(1f, 0.35f, 0.35f);
        [Tooltip("Área clicável do corpo (largura x altura, em unidades locais do sprite). Maior = mais fácil de clicar.")]
        public Vector2 bodyColliderSize = new Vector2(0.8f, 0.9f);
        [Tooltip("Deslocamento da área clicável do corpo (ajuste para o torso).")]
        public Vector2 bodyColliderOffset = new Vector2(0f, 0.2f);
        [Tooltip("Área clicável achatada na base (losango do footprint).")]
        public Vector2 footprintColliderSize = new Vector2(1.2f, 0.6f);
        [Tooltip("Deslocamento vertical da área clicável da base.")]
        public Vector2 footprintColliderOffset = new Vector2(0f, -0.1f);

        [Header("═══ UNIDADES: ANIMAÇÃO & MOVIMENTO ═══")]
        [Tooltip("Duração do golpe (charging → attack x4 → release), em segundos. Menor = ataque mais seco; maior = mais legível.")]
        public float attackAnimDuration = 0.30f;
        [Tooltip("2026-11-29: fração da animação de ataque em que o golpe acerta (o dano sai aqui).")]
        public float attackImpactAt = 0.5f;
        [Tooltip("2026-11-29: câmera lenta no impacto do golpe (segundos reais).")]
        public float attackImpactSlowMo = 0.1f;
        [Tooltip("2026-11-29: pausa curta de leitura depois do golpe (segundos reais).")]
        public float attackImpactPause = 0.1f;
        [Range(0.5f, 1f), Tooltip("2026-12-25: fração do golpe em que quem golpeou já pode começar a ação seguinte. Depois do impacto; menor = emenda mais cedo.")]
        public float attackRecoverAt = 0.75f;
        [Tooltip("Frames por segundo da caminhada durante o movimento. Maior = pernas mais rápidas (não muda a velocidade real).")]
        public float walkAnimFps = 8f;
        [Tooltip("Segundos entre os frames do balanço parado (alterna 2 poses eretas). Maior = idle mais calmo.")]
        public float idleFrameInterval = 0.55f;
        [Tooltip("Base da fórmula de velocidade: duração por tile = max(mín, base / AGI). Maior = todo mundo anda mais devagar.")]
        public float moveDurationBase = 0.9f;
        [Tooltip("Duração mínima por tile (s) — trava de velocidade para AGI altíssima.")]
        public float moveDurationMin = 0.18f;
        [Tooltip("Andada da fase de ação, só visual: segundos por casa percorrida (o tick espera o corpo chegar). 0 = andada no tempo de um tick.")]
        public float walkSecondsPerTile = 0.2f;
        [Tooltip("Andadas com mais casas que isto viram corrida (animação de correr e o tempo de runSecondsPerTile).")]
        public int runFromTiles = 5;
        [Tooltip("Corrida, só visual: segundos por casa. Nunca leva menos que a caminhada mais longa (runFromTiles casas).")]
        public float runSecondsPerTile = 0.12f;
        [Tooltip("Teto (s) da andada/corrida visual da fase de ação, para as mais longas.")]
        public float walkMaxSeconds = 3f;
        [Tooltip("Duração (s) do deslocamento do passo rápido (ação bônus).")]
        public float bonusMoveDuration = 0.3f;
        [Tooltip("Duração (s) do flash vermelho ao tomar dano.")]
        public float hitFlashDuration = 0.16f;
        [Tooltip("Duração (s) do fade-out ao morrer. Maior = morte mais dramática.")]
        public float deathFadeDuration = 0.6f;

        // ═════════════════════════ ARMAS (OVERLAY) ═════════════════════════

        [Header("═══ ARMAS (OVERLAY) ═══")]
        [Tooltip("Liga/desliga o WeaponOverlay (arma desenhada por cima do personagem). Os sprites TinyTactics NAO trazem a arma na mao (maos vazias), entao o overlay E a forma de mostrar a arma. Deixe LIGADO (true). O overlay nasce com a arma desalinhada (offset padrao) — alinhe na janela Pangea → Weapon Anim Editor (frame a frame) para cada arma/classe/direcao. Desligar (false) deixa o personagem DESARMADO (sem arma nenhuma).")]
        public bool weaponOverlayEnabled = true;
        [Tooltip("Offset base da arma na pose de ataque. (0, 0.25) = alinhamento puro de canvas 32x48 sobre 32x32 — o arco do golpe já é arte. Ajustes por frame: janela Pangea → Weapon Anim Editor.")]
        public Vector2 weaponAttackOffset = new Vector2(0f, 0.25f);
        [Tooltip("Offset base da arma na pose de descanso (idle/andar), quando visível.")]
        public Vector2 weaponCarryOffset = new Vector2(0f, 0.25f);
        [Tooltip("Ligado = arma visível parada em idle/andar; desligado = arma só aparece durante o golpe (padrão do kit).")]
        public bool weaponShowWhileIdle = false;

        // ═════════════════════════ CÂMERA ═════════════════════════

        [Header("═══ CÂMERA ═══")]
        [Tooltip("Velocidade com que a câmera persegue o alvo. Maior = câmera mais 'dura'; menor = mais flutuante.")]
        public float followSpeed = 9f;
        [Tooltip("Zoom (ortho) inicial ao começar a batalha. Maior = vê mais mapa.")]
        public float camInitialSize = 12f;
        [Tooltip("Zoom (ortho) usado na fase de Planejamento. Menor = mais perto da ação.")]
        public float zoomSize = 5f;
        [Tooltip("Velocidade do zoom por scroll.")]
        public float zoomSpeed = 2f;
        [Tooltip("Fator do scroll no zoom (multiplica zoomSpeed). Maior = cada 'dente' do scroll muda mais.")]
        public float zoomScrollFactor = 0.1f;
        [Tooltip("Duração do efeito de giro de vista (Q/E), em segundos. Objetos esparsos deslizam em arco por esse tempo. 0 = sem efeito (troca seca).")]
        public float viewRotateFxDuration = 0.32f;
        [Tooltip("Tempo mínimo entre dois giros de vista, em segundos. Impede encavalar giros (o que embaralhava as posições do efeito). Convém ser >= duração + stagger.")]
        public float viewRotateCooldown = 0.45f;
        [Tooltip("Quantos graus a câmera 'balança' ao girar a vista. Dá o tranco físico do giro. 0 = desliga.")]
        public float viewRotateRollDegrees = 5f;
        [Tooltip("Giro VISUAL do tabuleiro na transição, em graus. 90 = o mapa percorre a volta inteira até a posição nova (ilusão de rotação real). 0 = desliga. Só afeta a aparência: a posição lógica já é a final desde o primeiro frame.")]
        public float viewRotateWorldSpin = 90f;
        [Tooltip("Quanto a câmera afasta no tranco do giro, como fração do zoom (0.08 = 8% mais longe no pico).")]
        public float viewRotateZoomPunch = 0.08f;
        [Tooltip("Quanto a tela escurece no auge do giro. 0 = desliga o escurecimento.")]
        public float viewRotateSweepBrightness = 0.35f;
        [Tooltip("Que fração do escurecimento é UNIFORME na tela (atinge o centro, onde o jogador olha) em vez de concentrada nas bordas. 0 = só vinheta (quase invisível), 1 = escurece tudo por igual.")]
        [Range(0f, 1f)]
        public float viewRotateDarkenUniform = 0.55f;
        [Tooltip("Quanto os tiles incham na passagem da onda (0.06 = 6%). Só para CIMA: encolher abriria fresta entre os losangos.")]
        public float viewRotateSweepScale = 0.06f;
        [Tooltip("Atraso máximo entre o primeiro e o último objeto na onda de giro, em segundos. 0 = todos se movem juntos.")]
        public float viewRotateStagger = 0.14f;
        [Tooltip("Zoom mínimo (mais perto) permitido ao jogador.")]
        public float zoomMin = 3f;
        [Tooltip("Zoom máximo (mais longe) permitido ao jogador.")]
        public float zoomMax = 20f;
        [Tooltip("Pixels da borda da tela que ativam o edge-pan. Maior = pan dispara mais longe da borda.")]
        public float edgeMargin = 18f;
        [Tooltip("Velocidade do pan pela borda da tela.")]
        public float edgePanSpeed = 12f;
        [Tooltip("Zoom de referência para normalizar o edge-pan (na prática: em zooms menores o pan fica proporcionalmente mais lento).")]
        public float edgePanReferenceZoom = 13f;
        [Tooltip("Velocidade do arrasto com botão direito.")]
        public float dragSpeed = 1f;
        [Tooltip("Segundos que o modo Manual dura após o jogador arrastar/zoom, antes de voltar ao Auto.")]
        public float camManualTimeout = 2f;
        [Tooltip("Distância mínima ao destino para considerar a câmera 'assentada'. Maior = corta transições mais cedo.")]
        public float camSettleThreshold = 0.05f;
        [Tooltip("Timeout (s) esperando a câmera assentar antes de prosseguir a ação mesmo assim.")]
        public float camSettleTimeout = 1.2f;
        [Header("Câmera de ação (2026-12-19)")]
        [Tooltip("Liga a câmera que segue quem age: espera enquadrar, close no golpe, leve giro e mundo lento enquanto ela anda.")]
        public bool actionCamEnabled = true;
        [Tooltip("Suavidade (s) do movimento da câmera de ação: maior = mais lenta e macia (aceleração e freio).")]
        public float actionCamSmoothTime = 0.35f;
        [Tooltip("Suavidade (s) enquanto a câmera segue o corpo que anda: menor = mais colada na unidade (2026-12-20).")]
        public float actionCamFollowSmoothTime = 0.12f;
        [Tooltip("Velocidade do mundo enquanto a câmera de ação anda (1 = normal).")]
        public float actionCamSlowMo = 0.35f;
        [Tooltip("Giro leve (graus) da câmera de ação, para o lado de quem age.")]
        public float actionCamYaw = 6f;
        [Tooltip("Zoom (tamanho ortográfico) da câmera de ação em quem age sozinho.")]
        public float actionCamSize = 9f;
        [Tooltip("Close no golpe/magia com alvo: fração do enquadramento (menor = mais perto).")]
        public float actionCamCloseFactor = 0.8f;
        [Tooltip("Espera máxima (s, tempo real) pela câmera chegar antes da ação seguir.")]
        public float actionCamMaxWait = 1.5f;
        [Tooltip("Liga o pequeno zoom e giro no personagem do jogador antes de começar o planejamento (2026-12-20).")]
        public bool planningCamEnabled = true;
        [Tooltip("Giro leve (graus) da câmera ao entrar no planejamento; alterna de lado a cada round.")]
        public float planningCamYaw = 6f;
        [Tooltip("Espera mínima (s) pela câmera no foco automático de ações.")]
        public float camSettleMinDuration = 0.2f;
        [Tooltip("Margem extra (s) de espera após a câmera assentar no foco automático.")]
        public float camSettleExtra = 0.6f;
        [Tooltip("Margem extra (s) ao focar a área de um ataque.")]
        public float attackFocusSettleExtra = 0.4f;
        [Tooltip("Folga (unidades) ao enquadrar várias posições no zoom automático. Maior = enquadramento mais aberto.")]
        public float autoFramePadding = 1.5f;
        [Tooltip("Zoom mínimo do enquadramento automático (não aproxima mais que isso).")]
        public float autoFrameZoomMin = 3f;
        [Tooltip("Zoom máximo do enquadramento automático (não afasta mais que isso).")]
        public float autoFrameZoomMax = 20f;
        [Tooltip("Raio mínimo (unidades) do enquadramento da disputa de iniciativa.")]
        public float initiativeContestMinRadius = 3f;
        [Tooltip("Folga somada ao raio da disputa de iniciativa para definir o zoom.")]
        public float initiativeContestZoomPadding = 3.5f;

        // ═════════════════════════ RITMO DO ROUND ═════════════════════════

        [Header("═══ RITMO DO ROUND ═══")]
        [Tooltip("Duração (s) do movimento da câmera entre focos de ação.")]
        public float camMoveDuration = 0.30f;
        [Tooltip("Pausa (s) antes de cada ação executar. Maior = ritmo mais teatral.")]
        public float preActionPause = 0.35f;
        [Tooltip("Pausa (s) depois de cada ação. Maior = mais tempo para ler o resultado.")]
        public float postActionPause = 0.30f;
        [Tooltip("Segundos segurando a exibição da iniciativa no início da fase de ação.")]
        public float initiativeHold = 1.1f;
        [Tooltip("Pausa (s) entre slots de ação consecutivos.")]
        public float slotPause = 0.18f;
        [Tooltip("Pausa (s) após o banner 'Round N' antes do planejamento abrir.")]
        public float roundBannerHold = 0.22f;
        [Tooltip("Pausa (s) entre o fim da fase de ação e o próximo round.")]
        public float roundEndPause = 0.30f;
        [Tooltip("Pausa extra (s) após recolher as tags de iniciativa.")]
        public float initiativeCollapseExtraPause = 0.2f;
        [Tooltip("Pausa (s) entre o label de ataque aparecer e a câmera/animação seguirem.")]
        public float attackLabelLeadPause = 0.15f;
        [Tooltip("Duração (s) da transição de câmera atacante → alvo durante o golpe.")]
        public float attackAreaFocusDuration = 0.3f;

        // ═════════════════════════ EFEITOS: SHAKE & FLASH ═════════════════════════

        [Header("═══ EFEITOS: SHAKE & FLASH ═══")]
        [Tooltip("Duração (s) do tremor de tela em acerto CRÍTICO.")]
        public float shakeDurationCrit = 0.25f;
        [Tooltip("Amplitude do tremor em crítico. Maior = impacto mais violento.")]
        public float shakeMagnitudeCrit = 0.2f;
        [Tooltip("Duração (s) do tremor em acerto normal.")]
        public float shakeDurationNormal = 0.15f;
        [Tooltip("Amplitude do tremor em acerto normal.")]
        public float shakeMagnitudeNormal = 0.1f;
        [Tooltip("Duração default do tremor quando o chamador não especifica.")]
        public float shakeDurationDefault = 0.2f;
        [Tooltip("Amplitude default do tremor quando o chamador não especifica.")]
        public float shakeMagnitudeDefault = 0.15f;
        [Tooltip("Duração (s) do flash de tela em crítico.")]
        public float flashDurationCrit = 0.25f;
        [Tooltip("Opacidade máxima do flash de crítico. Maior = clarão mais forte.")]
        public float flashIntensityCrit = 0.3f;
        [Tooltip("Duração (s) do flash vermelho quando o JOGADOR toma dano crítico.")]
        public float flashDurationRed = 0.2f;
        [Tooltip("Opacidade máxima do flash vermelho.")]
        public float flashIntensityRed = 0.35f;
        [Tooltip("Cor do flash vermelho de dano.")]
        public Color flashRedColor = new Color(1f, 0.1f, 0.05f);
        [Tooltip("Duração (s) do flash branco genérico.")]
        public float flashDurationWhite = 0.15f;
        [Tooltip("Opacidade máxima do flash branco.")]
        public float flashIntensityWhite = 0.5f;
        [Range(0f, 1f)] public float flashHoldRatio = 0.5f;

        // ═════════════════════════ EFEITOS: LABELS ═════════════════════════

        [Header("═══ LABELS: COMPORTAMENTO ═══")]
        [Tooltip("Segundos que o label de anúncio de ataque fica visível.")]
        public float attackLabelDuration = 0.8f;
        [Tooltip("Duração (s) da subida do número de dano.")]
        public float damageRiseDuration = 0.35f;
        [Tooltip("Duração (s) da subida do dano crítico.")]
        public float critRiseDuration = 0.5f;
        [Tooltip("Duração (s) da subida do MISS.")]
        public float missRiseDuration = 0.3f;
        [Tooltip("Espaço vertical entre labels de dano empilhados no mesmo lugar.")]
        public float battleLabelStackSpacing = 0.9f;
        [Tooltip("Raio (unidades) para considerar labels 'no mesmo lugar' e empilhar.")]
        public float battleLabelStackRadius = 2.0f;

        [Header("═══ LABELS: ESTILO ═══")]
        [Tooltip("Largura reservada por caractere no fundo do label. Maior = fundo mais largo por letra.")]
        public float battleLabelCharWidth = 0.45f;
        [Tooltip("Padding horizontal do fundo do label.")]
        public float battleLabelBgPadding = 0.80f;
        [Tooltip("Altura do fundo do label.")]
        public float battleLabelBgHeight = 1.40f;
        [Tooltip("Tamanho da fonte dos labels (nitidez; combine com characterSize).")]
        public int battleLabelFontSize = 100;
        [Tooltip("Tamanho físico do texto no mundo. Maior = letras maiores na tela.")]
        public float battleLabelCharacterSize = 0.06f;
        [Tooltip("Altura extra do label acima da cabeça da unidade.")]
        public float battleLabelHeightOffset = 0.3f;
        [Tooltip("Máximo de caracteres do nome no label de ataque antes de truncar.")]
        public int attackLabelMaxNameChars = 12;
        [Tooltip("Cor do texto do anúncio de ataque.")]
        public Color attackLabelTextColor = new Color(1f, 0.75f, 0.25f);
        [Range(0f, 1f)] public float attackLabelFadeRatio = 0.5f;
        [Tooltip("Escala do label de dano crítico relativa ao normal. Maior = crítico mais gritante.")]
        public float critLabelScale = 1.35f;
        [Tooltip("Cor do número de dano crítico.")]
        public Color critLabelTextColor = new Color(1f, 0.9f, 0.2f);
        [Tooltip("Cor do número de dano normal.")]
        public Color damageLabelTextColor = new Color(1f, 0.28f, 0.28f);
        [Tooltip("Altura extra do label MISS acima da unidade.")]
        public float missLabelHeightOffset = 0.4f;
        [Tooltip("Cor do texto MISS.")]
        public Color missLabelTextColor = new Color(0.6f, 0.6f, 0.6f);
        [Tooltip("Escala dos rótulos numerados de sequência relativa ao label padrão.")]
        public float seqLabelScale = 0.70f;
        [Tooltip("Tamanho da fonte do label de rolagem de iniciativa.")]
        public int floatingLabelFontSize = 80;
        [Tooltip("Tamanho físico do texto da rolagem de iniciativa no mundo.")]
        public float floatingLabelCharacterSize = 0.06f;

        // ═════════════════════════ PLANEJAMENTO: CORES & GHOSTS ═════════════════════════

        [Header("═══ PLANEJAMENTO: CORES & GHOSTS ═══")]
        [Tooltip("Cor/alpha do ghost marcando tile de ataque confirmado.")]
        public Color tileTargetGhostColor = new Color(0.35f, 0.85f, 0.95f, 0.45f);
        [Tooltip("Cor/alpha do losango do cursor de passo rápido.")]
        public Color stepGhostColor = new Color(1f, 0.90f, 0.35f, 0.55f);
        [Tooltip("Escala do ghost do passo rápido relativa ao footprint.")]
        public float stepGhostScale = 0.95f;
        [Tooltip("Contorno externo da área de Andar (o preenchimento é moveFillColor).")]
        public Color planMoveEdgeColor = new Color(0.812f, 0.878f, 1f, 0.95f);
        [Tooltip("Preenchimento da área de Dash, Salto e Passo do vento.")]
        public Color planDashFillColor = new Color(0.541f, 0.388f, 0.788f, 0.40f);
        [Tooltip("Contorno externo da área de Dash, Salto e Passo do vento.")]
        public Color planDashEdgeColor = new Color(0.878f, 0.816f, 1f, 0.95f);
        [Tooltip("Largura do contorno no chão, em fração da célula.")]
        public float planOverlayEdgeWidth = 0.08f;
        [Tooltip("Período do contorno tracejado no chão, em células.")]
        public float planDashPeriod = 0.5f;
        [Tooltip("Obstáculos (árvore, rocha, crista, objeto-parede) com o contorno tracejado no mapa todo, o tempo todo (2026-12-24). Desligado: só perto da área da ação armada.")]
        public bool showObstaclesAlways = true;
        [Tooltip("Prévia sob o cursor: pegada válida.")]
        public Color planPreviewOkColor = new Color(0.890f, 0.929f, 1f, 1f);
        [Tooltip("Prévia sob o cursor: não pode ir ali.")]
        public Color planInvalidColor = new Color(1f, 0.416f, 0.314f, 1f);
        [Tooltip("Espremer (2026-12-20): corpo N×N passa por vão de N−1 (4×4 vira 3×3), +1 tick por vão. Igual em todos os clientes.")]
        public bool squeezeEnabled = true;
        [Tooltip("Espremer, só desenho: quantas vezes mais devagar o corpo anda em cada célula do vão (era 8; issue #126 achou lento demais).")]
        public float squeezeWalkSlow = 2f;
        [Tooltip("Trecho espremido no planejamento: contorno tracejado e nota de tick.")]
        public Color planSqueezeColor = new Color(0.62f, 0.78f, 1f, 1f);
        [Tooltip("Prévia sob o cursor: pode, mas com aviso (em cima de alguém, Dash curto).")]
        public Color planWarnColor = new Color(1f, 0.824f, 0.478f, 1f);
        [Tooltip("Preenchimento da pegada de prévia (o contorno é a cor cheia).")]
        public float planPreviewFillAlpha = 0.33f;
        [Tooltip("Faixa de Atacar armado: preenchimento e contorno.")]
        public Color planAttackFillColor = new Color(1f, 0.416f, 0.314f, 0.20f);
        public Color planAttackEdgeColor = new Color(1f, 0.69f, 0.627f, 1f);
        [Tooltip("Forma do golpe sob o cursor: pega só inimigo / não pega inimigo ou pega aliado.")]
        public Color planShapeGoodColor = new Color(1f, 0.353f, 0.235f, 0.55f);
        public Color planShapeWarnColor = new Color(1f, 0.745f, 0.353f, 0.40f);
        [Tooltip("Pegada do inimigo com Atacar armado: ao alcance / fora (o contorno de fora é o âmbar, tracejado).")]
        public Color planTargetInColor = new Color(1f, 0.353f, 0.235f, 0.45f);
        public Color planTargetOutColor = new Color(0.47f, 0.47f, 0.47f, 0.25f);
        [Tooltip("Chips dos passos na fila: Respirar, Poção, passo com aviso e a altura em % da tela.")]
        public Color planChipBreatheColor = new Color(0.69f, 0.541f, 0.173f);
        public Color planChipPotionColor = new Color(0.31f, 0.604f, 0.361f);
        public Color planChipWarnColor = new Color(0.69f, 0.478f, 0.188f);
        public float planChipSizePct = 3f;

        // ═════════════════════════ DIA E NOITE (2026-12-27) ═════════════════════════

        [Header("═══ DIA E NOITE (exploração) ═══")]
        [Tooltip("Minutos reais para um dia inteiro de jogo passar na exploração. 24 = uma hora de jogo por minuto real. Na batalha o relógio fica parado.")]
        public float dayRealMinutes = 24f;
        [Tooltip("Hora em que toda partida começa (10 = 10h). Com as 8 h do descanso (ExploreRules.RestHours): 10h → 18h (entardecer) → 2h (noite) → 10h, como os três passos antigos.")]
        public float startHour = 10f;
        [Tooltip("Segundos que o relógio leva correndo na tela até a hora nova depois de um descanso.")]
        public float restFastForwardSeconds = 3f;
        [Tooltip("De quantos em quantos segundos o host manda a hora para os outros na exploração.")]
        public float clockSyncSeconds = 5f;
        [Tooltip("Raio da luz em volta de cada jogador à noite, em casas.")]
        public float torchRadiusTiles = 4.5f;
        [Tooltip("Força da luz dos jogadores na noite fechada (0 = sem luz, 1 = cor cheia da tocha).")]
        [Range(0f, 1f)] public float torchStrength = 0.85f;
        [Tooltip("Cor da luz em volta dos jogadores à noite.")]
        public Color torchColor = new Color(1.0f, 0.80f, 0.55f);

        // ═════════════════════════ GRID & CENÁRIO ═════════════════════════

        [Header("═══ GRID & CENÁRIO ═══")]
        [Tooltip("Cor dos tiles alcançáveis no movimento (verde).")]
        public Color reachHighlightColor = new Color(0.35f, 0.85f, 0.45f);
        [Tooltip("Cor dos tiles alcançáveis pela ação bônus (dourado).")]
        public Color bonusHighlightColor = new Color(0.90f, 0.75f, 0.30f);
        [Tooltip("Cor/alpha das linhas de contorno do grid sobre os tiles. Alpha 0 = sem linhas. Azul claro combina com a borda dos menus (pg-panel-border).")]
        public Color gridLineColor = new Color(0.40f, 0.66f, 1.0f, 0.25f);
        [Tooltip("Cor da face lateral ESQUERDA dos tiles elevados (terra escura, lado na sombra).")]
        public Color sideFaceLeftColor = new Color(0.38f, 0.25f, 0.12f);
        [Tooltip("Cor da face lateral DIREITA dos tiles elevados (terra média, lado na luz).")]
        public Color sideFaceRightColor = new Color(0.50f, 0.34f, 0.20f);
        [Tooltip("Cor de time aplicada às unidades do JOGADOR vindas de mapas customizados.")]
        public Color playerTeamColor = new Color(0.30f, 0.50f, 0.92f);
        [Tooltip("Cor de time aplicada às unidades INIMIGAS vindas de mapas customizados.")]
        public Color enemyTeamColor = new Color(0.80f, 0.30f, 0.25f);
        [Tooltip("Cor de fundo da câmera na batalha (o 'vazio' fora do mapa).")]
        public Color battleBackgroundColor = new Color(0.08f, 0.09f, 0.11f);

        // ═════════════════════════ TAG DE INICIATIVA ═════════════════════════

        [Header("═══ TAG DE INICIATIVA ═══")]
        [Tooltip("Altura da tag acima da cabeça da unidade.")]
        public float initiativeTagHeightOffset = 0.5f;
        [Tooltip("Escala (largura x altura) do fundo da tag.")]
        public Vector2 initiativeTagBgScale = new Vector2(2.4f, 0.8f);
        [Tooltip("Tamanho da fonte da tag na fase de rolagem.")]
        public int initiativeTagFontSize = 80;
        [Tooltip("Tamanho da fonte na fase 2 (resultado final, maior).")]
        public int initiativePhase2FontSize = 130;
        [Tooltip("Cor/alpha do fundo da tag.")]
        public Color initiativeTagBgColor = new Color(0.08f, 0.09f, 0.14f, 0.88f);
        [Tooltip("Cor da borda da tag.")]
        public Color initiativeTagBorderColor = new Color(0.50f, 0.65f, 0.92f);
        [Tooltip("Cor do componente d20 na rolagem.")]
        public Color initiativeD20Color = new Color(1f, 0.867f, 0.2f);
        [Tooltip("Cor do componente AGI na rolagem.")]
        public Color initiativeAgiColor = new Color(0.4f, 1f, 0.4f);
        [Tooltip("Cor do componente DEX na rolagem.")]
        public Color initiativeDexColor = new Color(0.4f, 0.667f, 1f);
        [Tooltip("Cor do vencedor da disputa de iniciativa.")]
        public Color initiativeWinnerColor = new Color(0.4f, 1f, 0.439f);
        [Tooltip("Cor dos perdedores da disputa.")]
        public Color initiativeLoserColor = new Color(0.533f, 0.533f, 0.533f);

        // ═════════════════════════ HUD: TEMA ═════════════════════════

        [Header("═══ HUD: TEMA ═══")]
        [Tooltip("Cor dos botões de comando em estado normal.")]
        public Color hudButtonNormalColor = new Color(0.16f, 0.26f, 0.48f);
        [Tooltip("Cor do botão ativo (escolhendo alvo/destino).")]
        public Color hudButtonActiveColor = new Color(0.30f, 0.50f, 0.85f);
        [Tooltip("Cor do botão com ação já confirmada.")]
        public Color hudButtonConfirmedColor = new Color(0.18f, 0.45f, 0.28f);
        [Tooltip("Cor do botão desabilitado.")]
        public Color hudButtonDisabledColor = new Color(0.18f, 0.20f, 0.26f);
        [Tooltip("Cor do texto de log das ações do JOGADOR.")]
        public Color logPlayerColor = new Color(0.14f, 0.34f, 0.66f);
        [Tooltip("Cor do texto de log das ações INIMIGAS.")]
        public Color logEnemyColor = new Color(0.66f, 0.17f, 0.17f);
        [Tooltip("Cor do texto de log de mensagens de sistema.")]
        public Color logSystemColor = new Color(0.14f, 0.16f, 0.27f);
        [Tooltip("Cor/alpha do highlight ao passar o mouse nas linhas do log.")]
        public Color logHoverColor = new Color(0.25f, 0.38f, 0.65f, 0.35f);
        [Tooltip("Cor do chip 'Mover' na fila de ações.")]
        public Color seqChipMoveColor = new Color(0.18f, 0.36f, 0.66f);
        [Tooltip("Cor do chip 'Atacar' na fila de ações.")]
        public Color seqChipAttackColor = new Color(0.66f, 0.32f, 0.12f);
        [Tooltip("Cor do chip 'Mover' bônus (BAP).")]
        public Color seqChipMoveBonusColor = new Color(0.60f, 0.20f, 0.92f);
        [Tooltip("Cor do chip 'Atacar' bônus (BAP).")]
        public Color seqChipAttackBonusColor = new Color(0.95f, 0.50f, 0.08f);
        [Range(0f, 1f)] public float seqChipSelectedLighten = 0.4f;
        [Tooltip("Tamanho da HUD da batalha em % (100 = o desenho original). Não vale no celular.")]
        public int hudScalePercent = 75;
        [Tooltip("Tamanho da placa do round em %.")]
        public int hudScalePlatePercent = 53;
        /// <summary>Placa do round no celular, em % (pedido do Marcus, 2026-12-14).</summary>
        public int hudScalePhonePlatePercent = 50;
        [Tooltip("Tamanho da bússola e da ficha de inspeção em %.")]
        public int hudScaleCornerPercent = 94;
        [Tooltip("Cor normal do timer de fase.")]
        public Color timerNormalColor = new Color(1f, 0.9f, 0.55f);
        [Tooltip("A partir de quantos segundos restantes o timer da placa fica vermelho.")]
        public int timerWarningSeconds = 10;
        [Tooltip("Cor do timer quando o tempo está acabando.")]
        public Color timerWarningColor = new Color(1f, 0.35f, 0.35f);
        [Tooltip("Cor do indicador de câmera em modo Auto.")]
        public Color cameraAutoColor = new Color(0.55f, 0.95f, 0.55f);
        [Tooltip("Cor do indicador de câmera em modo Manual.")]
        public Color cameraManualColor = new Color(1f, 0.75f, 0.35f);
        [Range(0f, 1f)] public float cameraIndicatorBgAlpha = 0.85f;
        [Range(0f, 1f)] public float hpBarYellowThreshold = 0.50f;
        [Range(0f, 1f)] public float hpBarRedThreshold = 0.25f;        [Tooltip("Cor da barra de HP cheia.")]
        public Color hpBarHighColor = new Color(0.20f, 0.78f, 0.28f);
        [Tooltip("Cor da barra de HP média.")]
        public Color hpBarMidColor = new Color(0.85f, 0.72f, 0.10f);
        [Tooltip("Cor da barra de HP crítica.")]
        public Color hpBarLowColor = new Color(0.82f, 0.20f, 0.20f);
        [Range(0f, 1f)] public float endScreenDimAlpha = 0.78f;

        // ═════════════════════════ MENU & SANDBOX ═════════════════════════

        [Header("═══ MENU & SANDBOX ═══")]
        [Tooltip("Cor de fundo do menu principal.")]
        public Color menuBackgroundColor = new Color(0.06f, 0.07f, 0.09f);
        [Tooltip("Cor de botão de lista em estado normal (menu e sandbox).")]
        public Color uiButtonNormalColor = new Color(0.25f, 0.25f, 0.30f);
        [Tooltip("Cor do item selecionado nas listas (presets, pincéis, mapas).")]
        public Color uiButtonActiveColor = new Color(0.28f, 0.50f, 0.82f);
        [Tooltip("Cor dourada dos títulos e labels de destaque.")]
        public Color uiTitleColor = new Color(0.92f, 0.80f, 0.35f);
        [Tooltip("Zoom (ortho) inicial da câmera no Sandbox.")]
        public float sandboxCameraSize = 12f;
        [Tooltip("Cor de fundo da câmera no Sandbox.")]
        public Color sandboxBackgroundColor = new Color(0.08f, 0.09f, 0.11f);
        [Tooltip("Lado (tiles) do mapa novo criado no Sandbox.")]
        public int sandboxDefaultMapSize = 20;
        [Tooltip("Cor/alpha do preview verde da pintura de tiles.")]
        public Color paintPreviewColor = new Color(0.3f, 1f, 0.3f, 0.5f);
        [Tooltip("Cor/alpha do losango de hover no grid do Sandbox.")]
        public Color hoverCursorColor = new Color(1f, 0.95f, 0.4f, 0.40f);
        [Tooltip("Altura máxima ao empilhar tiles no Sandbox (empilhar 4 full tiles = 8 de altura).")]
        public int maxTileHeight = 8;
        [Tooltip("Diferença máxima de altura que uma unidade pode subir/descer por passo; acima disso é parede (GDD-029: Δ≤2).")]
        public int maxStepClimb = 2;
        [Tooltip("2026-11-30: sub-tiles somados ao alcance de armas corpo a corpo e desarmado.")]
        public int meleeReachBonus = 3;
        [Tooltip("GDD-029: unidades podem se sobrepor na fase de ação e se empurram para fora ao entrar no planejamento.")]
        public bool unitsOverlapInAction = true;
        [Tooltip("Unidade grande que anda empurra uma pequena parada no meio da ação. Desligado (2026-12-04): o empurrão mudava a " +
                 "célula de quem já tinha plano feito e causava desconexão do planejado. A grande agora para no contato.")]
        public bool pushStandingInAction = false;
        [Tooltip("GDD-029: limite de passadas do empurrão que separa unidades sobrepostas.")]
        public int overlapPushMaxPasses = 32;
        [Tooltip("GDD-029: distância (tiles) da borda que dispara a expansão do mapa.")]
        public int mapExpandTrigger = 9;
        [Tooltip("GDD-029: largura (tiles) da faixa nova criada na expansão do mapa. Arredondada para cima em chunks inteiros (18) desde o mapa contínuo (2026-12-27).")]
        public int mapExpandWidth = 18;
        [Tooltip("Mapa contínuo (2026-12-27): um chunk de borda some quando nada do jogo (unidade, muralha, zona) está a menos disto dele. 0 = nunca corta.")]
        public int mapTrimDistance = 54;
        [Tooltip("Mapa contínuo: o corte nunca deixa um lado do mapa menor que isto.")]
        public int mapMinSide = 72;
        [Tooltip("Cooperativo (2026-12-27): a descida segue no MESMO mapa contínuo (as feras da camada nova aparecem adiante) em vez de trocar o mapa.")]
        public bool coopContinuousMap = true;
        [Tooltip("Cooperativo contínuo: distância (casas) do centro do grupo até o centro do encontro da camada nova.")]
        public int coopEncounterDistance = 40;
        [Tooltip("Tamanho máximo do mapa (lado maior) permitido no Sandbox.")]
        public int maxMapSize = 50;

        // ═════════════════════════ ÁUDIO ═════════════════════════

        [Header("═══ ÁUDIO ═══")]
        [Range(0f, 1f)] public float sfxVolume = 1f;
        [Range(0f, 1f)] public float musicVolume = 1f;

        // ═════════════════════════ ELEMENTOS & TILES ═════════════════════════
        // Sistema de conjuração removido (refazer a partir do GDD-013). Mantidos: efeitos de tile e cores.

        [Header("═══ EFEITOS DE TILE ═══")]
        [Tooltip("Fator de dano de fogo em tile: potência do fogo × fator = dano por tique. 1.0 = dano igual à magia direta (Decisão Marcus 2026-07-11, após potência base pela metade).")]
        public float fireTileDamageFactor = 1.0f;
        [Tooltip("Duração (rounds) do fogo em tile antes de apagar.")]
        public int fireTileDurationRounds = 3;
        [Tooltip("Nome do sprite de Água no atlas (TilePalette).")]
        public string waterTileName = "water_full";
        [Tooltip("Nome do sprite de Pedra no atlas (elevável por Terra).")]
        public string earthStoneTileName = "stone_2";
        [Tooltip("Quantidade de altura adicionada ao tile de Pedra por Terra-Tile.")]
        public int earthRaiseAmount = 1;

        [Range(0f, 1f)] public float tileEffectOverlayAlpha = 0.65f;

        [Header("═══ CORES (ELEMENTOS & GRID) ═══")]
        [Tooltip("Cor do elemento Físico.")]
        public Color elemPhysicalColor = new Color(0.80f, 0.60f, 0.30f);
        [Tooltip("Cor do elemento Mágico.")]
        public Color elemMagicColor = new Color(0.50f, 0.20f, 1.00f);
        [Tooltip("Cor do elemento Fogo.")]
        public Color elemFireColor = new Color(1.00f, 0.30f, 0.00f);
        [Tooltip("Cor do elemento Água.")]
        public Color elemWaterColor = new Color(0.10f, 0.40f, 1.00f);
        [Tooltip("Cor do elemento Ar.")]
        public Color elemAirColor = new Color(0.70f, 0.90f, 1.00f);
        [Tooltip("Cor do elemento Terra.")]
        public Color elemEarthColor = new Color(0.50f, 0.35f, 0.15f);
        [Tooltip("Cor do range de ataque destacado ao selecionar a unidade e ao mirar unidade.")]
        public Color attackRangeColor = new Color(1.00f, 0.82f, 0.30f, 0.35f);
        [Tooltip("Cor do range do inimigo ao passar o mouse sobre ele.")]
        public Color enemyRangeColor = new Color(1.00f, 0.28f, 0.22f, 0.45f);
        [Tooltip("Cor do chip de Concentração na barra de sequência de ações.")]
        public Color seqChipConcentrateColor = new Color(0.15f, 0.55f, 0.55f);
        [Tooltip("Cor do texto de mana na HUD.")]
        public Color manaTextColor = new Color(0.40f, 0.60f, 1.00f);

        [Header("═══ BARRAS NO MUNDO (HP/MP) ═══")]
        [Tooltip("Mostrar barras de HP/MP flutuando sobre as unidades no campo.")]
        public bool worldBarsEnabled = true;
        [Tooltip("Largura e altura (unidades de mundo) das barras sobre as unidades.")]
        public Vector2 worldBarSize = new Vector2(1.4f, 0.14f);
        [Tooltip("Espaço vertical entre a barra de HP e a de MP.")]
        public float worldBarGap = 0.05f;
        [Tooltip("Deslocamento vertical das barras acima da cabeça da unidade.")]
        public float worldBarYOffset = 0.25f;
        [Tooltip("Cor de fundo das barras (atrás do preenchimento).")]
        public Color worldBarBgColor = new Color(0.05f, 0.05f, 0.07f, 0.85f);
        [Tooltip("Cor da barra de HP cheia.")]
        public Color worldHpHighColor = new Color(0.30f, 0.85f, 0.30f);
        [Tooltip("Cor da barra de HP quase vazia (interpola com a cheia pelo %HP).")]
        public Color worldHpLowColor = new Color(0.90f, 0.25f, 0.20f);
        [Tooltip("Cor da barra de MP.")]
        public Color worldMpColor = new Color(0.30f, 0.55f, 1.00f);
        [Tooltip("Sorting order base das barras (acima do sprite da unidade).")]
        public int worldBarSortingBase = 15000;

        [Header("═══ SKIN DE UI (BDragon1727) ═══")]
        [Tooltip("Liga a skin de UI com sprites do kit BDragon1727 (fatiados em runtime). Desligado = fallback gerado.")]
        public bool uiSkinEnabled = true;
        [Tooltip("Mostrar indicadores no mundo (marcador de unidade ativa e de alvo de ataque).")]
        public bool worldIndicatorsEnabled = true;
        [Tooltip("Path (Resources) do sheet de UI do kit (montagem single-sprite fatiada em runtime).")]
        public string uiSheetPath = "Sprites/BDragon1727/UI/00";
        [Tooltip("Rect (x,y,w,h em coords TOP-LEFT) da seta usada como marcador no mundo.")]
        public Vector4 markerArrowRect = new Vector4(241, 50, 14, 12);
        [Tooltip("Cor do marcador da unidade ativa/selecionada.")]
        public Color activeMarkerColor = new Color(0.40f, 1.00f, 0.50f);
        [Tooltip("Cor do marcador de unidade alvo de ataque.")]
        public Color targetMarkerColor = new Color(1.00f, 0.30f, 0.25f);
        [Tooltip("Deslocamento vertical do marcador acima da cabeça da unidade.")]
        public float markerYOffset = 0.55f;
        [Tooltip("Amplitude do bob (sobe/desce) do marcador.")]
        public float markerBobAmplitude = 0.12f;
        [Tooltip("Velocidade do bob do marcador.")]
        public float markerBobSpeed = 3f;
        [Tooltip("Escala do marcador no mundo.")]
        public float markerScale = 1.3f;
        [Tooltip("Sorting order do marcador (acima das barras).")]
        public int markerSortingOrder = 15100;

        [Tooltip("Aplica a moldura do BDragon1727 nos botões e chips da UI (9-slice). Desligado = retângulo de cor sólida (visual antigo).")]
        public bool uiButtonSkinEnabled = true;
        [Tooltip("Rect (TOP-LEFT) da moldura cápsula cinza usada como fundo dos botões de menu.")]
        public Vector4 uiButtonFrameRect = new Vector4(64, 85, 48, 22);
        [Tooltip("Borda 9-slice da moldura de botão (left,bottom,right,top em px).")]
        public Vector4 uiButtonFrameBorder = new Vector4(14, 4, 14, 4);
        [Range(0f, 1f)]
        [Tooltip("Quanto clarear (lerp p/ branco) a cor do botão antes de multiplicar pelo sprite sombreado. 0 = cor original (fica escuro demais); 1 = branco puro.")]
        public float uiButtonFrameTintLerp = 0.55f;
        [Tooltip("Inverte a direção do sombreado do sprite de botão (espelha verticalmente). Desligue uiButtonSkinEnabled p/ remover o sombreado por completo (volta ao retângulo de cor sólida).")]
        public bool uiButtonFrameFlipShading = false;
        [Tooltip("Rect (TOP-LEFT) da pílula cinza usada nas barras de HP/MP no mundo.")]
        public Vector4 worldBarPillRect = new Vector4(68, 68, 38, 8);
        [Tooltip("Borda 9-slice da pílula da barra (left,bottom,right,top em px).")]
        public Vector4 worldBarPillBorder = new Vector4(8, 3, 8, 3);


        // ═════════════════════════ BARRA DE TICKS & VISIBILIDADE (2026-11-15) ═════════════════════════
        [Header("═══ BARRA DE TICKS & VISIBILIDADE ═══")]
        [Tooltip("Durante a ação, todos veem a ação ATUAL de cada inimigo (o resto da fila fica como '?'). Desligado: inimigos só aparecem com Visão arcana.")]
        public bool tickBarEnemyCurrentAction = true;
        [Tooltip("Mostra a fila inteira dos aliados (outras unidades do seu lado) na barra de ações.")]
        public bool tickBarShowAllies = true;
        [Tooltip("Visão arcana revela a fila inteira de TODAS as unidades durante a ação.")]
        public bool visionRevealsAllQueues = true;
        [Tooltip("Visão arcana no planejamento mostra o que as unidades estão preparando; as feras mostram o plano previsto pela própria IA.")]
        public bool visionShowsPlanning = true;
        [Tooltip("Quantas ações do PRÓXIMO round aparecem depois da linha do round (0 = só o round atual).")]
        /// <summary>Fileiras de inimigos (os mais próximos) na linha do tempo ao planejar; o resto vira "+N".</summary>
        public int tickBarPlanEnemyRows = 2;
        public int tickBarNextRoundTicks = 2;
        [Tooltip("Marca com ↷ as ações que passam da linha do round, que vieram do round anterior ou que uma reação atrasou.")]
        public bool tickBarFlagRoundCrossing = true;
        [Tooltip("Segundos da animação do bloco entrando na barra e empurrando os outros (0 = sem animação).")]
        public float tickBarPushAnimSeconds = 0.3f;
        [Tooltip("Reação na barra de ações: quanto tempo o bloco da reação fica por cima da fileira antes de descer (0 = sem animação).")]
        public float tickBarReactHoverSeconds = 0.72f;
        [Tooltip("Reação na barra de ações: segundos do bloco descendo e empurrando o resto da fila.")]
        public float tickBarReactSlideSeconds = 1.5f;
        [Tooltip("Reação na barra de ações: segundos do contorno de onde as ações estavam até sumir.")]
        public float tickBarReactGhostSeconds = 2.7f;

        // ═════════════════════════ REAÇÕES (Ações Bônus rework) ═════════════════════════
        [Header("═══ REAÇÕES (Ações Bônus) ═══")]
        [Tooltip("Tempo (s) que o jogador tem para escolher a reação. Expira → não reage. Válido em SP e MP. Marcus 2026-07-10: 10x (50s) — era 5s e 'piscava'.")]
        public float reactionChoiceTime   = 8f;
        [Tooltip("Legado (não usado): a chance de esquiva é StatFormulas.dodgePerAGI e a fração de tiles é dodgeFracPerAGI.")]
        public float dodgeReactionPerAGI  = 0.09f;
        [Tooltip("Legado (não usado): o Bloquear agora é fixo, ver blockFlatPerVIT.")]
        public float blockReductionPerVIT = 0.04f;   // legado (percentual): o Bloquear agora é FIXO
        [Tooltip("Bloquear: redução fixa = VIT × este valor + dureza da arma e do escudo (GDD-017).")]
        public float blockFlatPerVIT = 1f;
        [Tooltip("Legado (não usado): o Bloquear fixo não tem teto percentual.")]
        public float maxBlockReduction    = 0.60f;
        [Tooltip("Multiplicador de dano do Contra-ataque (AoO). 1 = dano normal; 0.5 = metade.")]
        public float aooDamageMult        = 1f;   // rebalance 2026-11-14: contra-ataque forte demais (era 1.0)

        // ═════════════════════════ IA DAS FERAS: BUSCA (2026-12-06) ═════════════════════════
        // Índice dos arrays "ByTier" = tier − 1 (tier = clamp(camada, 1, 5)). Pesos internos da IA em centi-pontos inteiros.
        [Header("═══ IA DAS FERAS: BUSCA ═══")]
        [Tooltip("Milissegundos de busca por quadro no host (PC). Maior = IA pensa mais rápido, mas o quadro do host pode engasgar.")]
        public int aiSliceMs = 4;
        [Tooltip("Milissegundos de busca por quadro no host em WebGL/celular (sem threads). Maior = mais rápido, mais engasgo.")]
        public int aiSliceMsWeb = 2;
        [Tooltip("Mínimo de segundos que a linha 'pensando' da Visão arcana leva para travar (só a reprodução visual; a busca roda a toda).")]
        public float aiMinThinkSeconds = 3f;
        [Tooltip("Depois que todos confirmam, segundos de folga para a IA terminar antes de usar o melhor achado.")]
        public float aiGraceAfterCloseSeconds = 1.5f;
        [Tooltip("Teto DURO: depois que todos confirmam, a IA tem no máximo estes segundos (aviso 'Inimigos pensando…'); depois usa o melhor achado.")]
        public float aiMaxExtraSeconds = 4f;
        [Tooltip("Intervalo mínimo (ms) entre fotos do pensamento da IA enviadas para quem tem Visão arcana.")]
        public int aiSnapshotIntervalMs = 300;
        [Tooltip("Passo (ms) da reprodução das revisões guardadas do pensamento (mostra a IA 'tentando' alternativas).")]
        public int aiPlaybackStepMs = 350;
        [Tooltip("Mínimo de revisões mostradas por fera antes de travar (se a busca achou tantas).")]
        public int aiMinPlaybackRevisions = 3;
        [Tooltip("Envelope do round (gzip) acima destes bytes vai em pedaços (margem do MTU do Relay).")]
        public int aiEnvelopeChunkBytes = 3000;
        [Tooltip("Orçamento de simulações de folha por fera, por tier (1..5). Maior = IA mais esperta e mais lenta. WebGL usa a fração aiWebBudgetPct.")]
        public int[] aiNodeBudgetByTier = { 800, 2500, 6000, 15000, 40000 };
        [Tooltip("WebGL/celular: % do orçamento de simulações (aiNodeBudgetByTier) usado. 100 = igual ao PC.")]
        public int aiWebBudgetPct = 40;
        [Tooltip("Largura do feixe da busca por tier. Maior = considera mais alternativas por passo.")]
        public int[] aiBeamByTier = { 3, 5, 8, 12, 16 };
        [Tooltip("Quantos destinos de andada a busca mantém por passo, por tier (poda).")]
        public int[] aiMovePruneByTier = { 4, 6, 8, 10, 12 };
        [Tooltip("Passadas de coordenação do time (melhor resposta) por tier. Maior = feras mais coordenadas.")]
        public int[] aiTeamPassesByTier = { 1, 1, 2, 3, 4 };
        [Tooltip("Rounds olhados à frente por tier (1 = só este round; 2 = estima o próximo).")]
        public int[] aiLookaheadRoundsByTier = { 1, 1, 1, 2, 2 };
        [Tooltip("Nível máximo de incremento por magia que a IA usa, por tier (até 3; a IA também combina dois incrementos na mesma magia, ex.: Salto com Alcance 3 + Impacto).")]
        public int[] aiMaxBoostLevelByTier = { 1, 2, 2, 3, 3 };   // 2026-12-06 (Marcus): feras pensam nos incrementos desde a camada 1
        [Tooltip("Erros de propósito por mil decisões, por tier (250 = 25%). Camada 1 erra mais.")]
        public int[] aiMistakePermilleByTier = { 250, 120, 60, 20, 0 };
        [Tooltip("Aversão a risco (%) por tier: quanto o pior caso pesa na chance de morrer. Maior = mais cautelosa.")]
        public int[] aiRiskAversionPctByTier = { 20, 35, 50, 60, 70 };
        [Tooltip("Arquétipos de jogador considerados na previsão por tier (Agressor, Conjurador, Defensor, Parado).")]
        public int[] aiOpponentArchetypesByTier = { 1, 2, 3, 4, 4 };
        [Tooltip("Erro de propósito só escolhe a 2ª/3ª opção se a nota dela estiver a até este % da melhor.")]
        public int aiMistakeScoreGapPct = 20;
        [Tooltip("Erro de propósito nunca escolhe plano com chance de morrer (%) acima disto.")]
        public int aiMistakeMaxDeathPct = 30;

        // ═════════════════════════ IA DAS FERAS: PESOS (centi-pontos inteiros) ═════════════════════════
        [Header("═══ IA DAS FERAS: PESOS ═══")]
        [Tooltip("Custo de uma morte (própria ou de aliada) × chance. Maior = protege mais a vida do grupo.")]
        public int aiWDeath = 5000;
        [Tooltip("Custo por ponto de vida perdido (escala com a vida que já falta).")]
        public int aiWHpPerPt = 100;
        [Tooltip("Multiplicador (%) dos termos de sobrevivência do GRUPO sobre o ataque. 150 = sobreviver pesa 1,5× atacar.")]
        public int aiSurvivalMulPct = 150;
        [Tooltip("Valor por ponto de dano causado.")]
        public int aiWDmgPerPt = 70;
        [Tooltip("Valor de derrubar um inimigo × chance.")]
        public int aiWKill = 3000;
        [Tooltip("Bônus por ponto de dano no alvo de foco do grupo (até o necessário para derrubar).")]
        public int aiWFocus = 400;
        [Tooltip("Pressão/ritmo: valor por ponto de diferença de vida (%) entre os times. Evita a IA só se esconder.")]
        public int aiWTempo = 40;
        [Tooltip("Valor por ponto de Mana guardado até a meta do papel.")]
        public int aiWManaPt = 25;
        [Tooltip("Valor por ponto de Stamina guardado até a meta do papel.")]
        public int aiWStaPt = 15;
        [Tooltip("Custo de terminar Embotada (pouca Mana).")]
        public int aiWDull = 200;
        [Tooltip("Desempate de formação (linha de frente na frente dos conjuradores).")]
        public int aiWFormation = 40;
        [Tooltip("Valor por célula de ROTA que a fera avança rumo ao inimigo mais próximo quando ele está a mais de uma andada do alcance de bater (para no alcance). Sem isso o descanso (+vida) e o medo de apanhar valem mais que andar, e as feras ficam paradas na zona de nascimento (logs de 2026-12-20). Medido: andar 12 células custa ~570 em vida/tempo; 100 por célula vence isso.")]
        public int aiWApproach = 100;
        [Tooltip("Desempate de flanco (feras dos dois lados do alvo).")]
        public int aiWFlank = 30;
        [Tooltip("Valor por efeito de controle (Queimando, Encharcado, Cancelar andada, Empurrar, Lama, Vapor…).")]
        public int aiWControl = 40;
        [Tooltip("Bônus por aliada coberta por um buff COMPARTILHADO (incremento Compartilhar em Pele de pedra, Escudo mágico, Fúria, Esquiva perfeita).")]
        public int aiWSharedBuff = 150;
        [Tooltip("Bônus por ponto de dano que IGNORA defesa (Queimando, lava, Chama arcana, Maré mental, incremento Perfurar).")]
        public int aiWIgnoreDefense = 80;
        [Tooltip("Bônus por magia FÍSICA escolhida (a IA prefere físicas a magias que escalam com INT).")]
        public int aiWPhysicalSpell = 120;
        [Tooltip("Valor por ponto de vida curado (Bálsamo) até a vida que falta.")]
        public int aiWHealPt = 120;
        [Tooltip("Penalidade por magia de dano que escala com INT (a IA evita quando há alternativa).")]
        public int aiPenaltyIntScaling = 300;   // 2026-12-06: feras preferiam INT; agora só quando realmente compensa
        [Tooltip("Penalidade por ficar em postura Neutra (a IA sempre escolhe uma postura, salvo se nenhuma ajudar).")]
        public int aiPenaltyNeutralPosture = 80;
        [Tooltip("Penalidade por trocar de postura de novo (evita ficar alternando a cada round).")]
        public int aiWPostureSwap = 10;
        [Tooltip("Abaixo desta vida (%) a fera tende a recuar/curar, se houver como.")]
        public int aiRetreatHpPct = 35;
        [Tooltip("Stamina que a fera guarda para reagir (não reage se ficar abaixo, com vida acima de 60%).")]
        public int aiReactionStaminaReserve = 2;

        // ═════════════════════════ FERAS HÍBRIDAS (2026-12-06) ═════════════════════════
        [Header("═══ FERAS HÍBRIDAS ═══")]
        [Tooltip("Mana máxima mínima de uma fera na camada 1 (sobe WIS para alcançar).")]
        public int beastManaFloor = 6;
        [Tooltip("Mana mínima extra por camada acima da 1.")]
        public int beastManaFloorPerLayer = 2;
        [Tooltip("WIS extra da fera Grande (Mana por WIS menor), além do orçamento.")]
        public int beastExtraWisLarge = 2;

        // ═════════════════════════ VISÃO ARCANA AO VIVO (2026-12-06) ═════════════════════════
        [Header("═══ VISÃO ARCANA: RASCUNHOS ═══")]
        [Tooltip("Intervalo mínimo (ms) entre envios do rascunho do jogador enquanto monta o plano.")]
        public int draftSendIntervalMs = 250;
        [Tooltip("Segundos da troca de bloco no rascunho (bloco antigo some, novo entra).")]
        public float visionDraftSwapSeconds = 0.2f;
        [Tooltip("Aliados sem Visão arcana também veem os rascunhos uns dos outros.")]
        public bool visionDraftsToAllies = false;
        [Tooltip("Máximo de linhas de Visão (feras/jogadores) na barra; o resto vira '+N'.")]
        public int visionMaxRows = 6;
    }

    /// <summary>
    /// Guarda a instância de GameTuning ativa entre cenas (ex: ajustes feitos no menu
    /// principal chegam à cena de batalha). Como é static, sobrevive ao LoadScene e mantém
    /// a referência viva. O menu trabalha sobre uma CÓPIA do asset (Instantiate) para não
    /// modificar o asset original no disco.
    /// </summary>
    public static class RuntimeTuning
    {
        public static GameTuning Active;
    }

    /// <summary>
    /// Acesso central ao tuning: cópia de runtime → asset em Resources → instância default
    /// em memória (nunca retorna null; a instância default usa os valores dos inicializadores
    /// de campo, então o jogo degrada graciosamente se o asset sumir).
    /// </summary>
    public static class Tuning
    {
        private static GameTuning _fallback;

        public static GameTuning Get()
        {
            var t = RuntimeTuning.Active;
            if (t != null) return t;
            t = Resources.Load<GameTuning>("GameTuning");
            if (t != null) return t;
            if (_fallback == null) _fallback = ScriptableObject.CreateInstance<GameTuning>();
            return _fallback;
        }
    }
}
