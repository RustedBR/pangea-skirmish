using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Física gasta Stamina; Elemental gasta Mana. Nunca os dois (GDD-018).</summary>
    public enum SpellKind { Physical, Elemental }

    /// <summary>
    /// O que a magia faz ao resolver. Cada valor é um "verbo" que o RoundManager implementa;
    /// os números (dano, duração, raio) ficam no SpellDef.
    /// </summary>
    public enum SpellEffect
    {
        // ---- Elemental: dano / cura ----
        Damage,          // dano único no alvo (ou em área)
        Heal,            // cura em aliados na área (único caso em que área toca aliado)
        // ---- Elemental: controle ----
        Push,            // empurra o alvo pushTiles para longe do conjurador/centro
        CancelMove,      // cancela o movimento restante do alvo neste tick
        DrainMana,       // drena Mana do alvo; devolve metade ao conjurador
        Teleport,        // move um aliado (ou a si) para um tile livre visível
        // ---- Elemental: zona (tiles por N ticks) ----
        ZoneLava,        // dano por tick a quem está em cima
        ZoneMud,         // MoveStep = 1 dentro da área
        ZoneSteam,       // −acerto a quem termina o tick dentro; imune a Olho certeiro
        ZoneSandstorm,   // projéteis que cruzam a área erram 50%
        Barrier,         // linha de tiles bloqueando movimento e projéteis, com HP
        // ---- Elemental: percepção ----
        Foresight,       // vê filas inimigas +N ticks e unidades ocultas
        // ---- Física (preparo de 1 tick; o efeito se consome depois) ----
        PrepFury,        // próximo ataque: dano ×2 (não acumula com Golpe poderoso)
        Leap,            // Dash: anda até 1,5 × MoveStep em linha reta, parando antes de obstáculo/unidade; empurra o bloqueador 2 células
        PrepStoneSkin,   // até o fim do próximo ponto de decisão: redução ×3 (teto 90%)
        PrepTrueAim,     // LEGADO: virou reação (ReactionKind.HitAgain, 2026-11-13)
        PrepCurve,       // Curva: o próximo ataque à distância segue o alvo e contorna obstáculos
        PrepMagicShield, // Escudo mágico (Física + Mágico, 2026-11-29): como a Pele de pedra, contra dano mágico
        PrepFlow,        // Fluxo (Física + Água, 2026-11-29): +1 tile no limite de andada e na Esquiva por 1 round
    }

    /// <summary>
    /// Definição de uma magia (GDD-019). A "montagem" (elements) é explícita para que a UI
    /// mostre de que a magia foi feita e para abrir a combinação livre no futuro.
    /// </summary>
    [Serializable]
    public class SpellDef
    {
        public string id;
        public string displayName;
        public SpellKind kind = SpellKind.Elemental;
        [Tooltip("Montagem: 1 elemento (pura) ou 2 (par). Física usa sempre [Physical].")]
        public SpellElement[] elements = Array.Empty<SpellElement>();
        [Tooltip("Física: atributo que escala o efeito (STR/AGI/VIT/DEX). Elemental: sempre INT (POT).")]
        public Attr scalesWith = Attr.INT;
        [Tooltip("Custo total. Elemental: tudo em Mana; Física: metade em Stamina, o resto em Mana.")]
        public int cost = 2;
        [Tooltip("Ações base; a DEX tira 1 ação a cada dexPointsPerTick pontos (mínimo 1).")]
        public int ticksBase = 2;
        [Tooltip("Alcance em tiles a partir do conjurador. 0 = só em si. −1 = sem alvo (ex.: Visão arcana).")]
        public int range = 4;
        [Tooltip("Raio da área em tiles. 0 = tile único. Para Barrier, é o comprimento da linha.")]
        public int area = 0;
        public SpellEffect effect = SpellEffect.Damage;

        [Header("Números do efeito")]
        [Tooltip("Dano/cura = (baseAmount × spellBaseMult + INT × spellPotPerINT × potFactor) × conduíte × spellValueMult. Drenagem = baseAmount + INT × potFactor.")]
        public float baseAmount = 0f;
        public float potFactor = 0f;
        [Tooltip("Ações que a zona/status/buff dura.")]
        /// <summary>Duração em ROUNDS (2026-11-14; antes era em ticks). O efeito dura até o fim do round
        /// em que vence; dano contínuo segue por tick. Em ticks: SpellResolver.DurationTicks.</summary>
        public int durationRounds = 0;
        [Tooltip("Dano por ação da zona ou do status aplicado (Queimando, lava).")]
        public int tickDamage = 0;
        [Tooltip("Tiles empurrados (Push).")]
        public int pushTiles = 0;
        [Tooltip("Status aplicado ao acertar (nome do StatusEffect), vazio = nenhum.")]
        public string appliesStatus = "";
        [Tooltip("Multiplicador do efeito Físico (Fúria ×2, Pele ×3, Salto ×MoveStep).")]
        public float multiplier = 1f;
        [Tooltip("Bônus de crítico (Olho certeiro).")]
        public float critBonus = 0f;
        [Tooltip("Ignora esta fração da armadura (Mágico puro = 0,5).")]
        public float armorPierce = 0f;
        [TextArea(2, 4)] public string description = "";

        public bool IsPhysical => kind == SpellKind.Physical;
        /// <summary>GDD-020 §6: magia Física gasta metade Stamina (arredondada para baixo) e o resto em Mana. Elemental: só Mana.</summary>
        public int StaminaPart => (IsPhysical ? cost / 2 + boostCost : 0);
        public int ManaPart => cost - (IsPhysical ? cost / 2 : 0) + (IsPhysical ? 0 : boostCost);
        /// <summary>Custo dos incrementos escolhidos ao planejar: Stamina nas magias Físicas, Mana nas outras (2026-12-01). Só nas cópias de SpellBoosts.Apply.</summary>
        [NonSerialized] public int boostCost;
        /// <summary>Recurso que paga os incrementos desta magia.</summary>
        public string BoostResource => IsPhysical ? "Stamina" : "Mana";
        /// <summary>Níveis dos incrementos desta cópia (2 bits por SpellBoost).</summary>
        [NonSerialized] public int boosts;
        /// <summary>Células a mais do incremento Alcance: somam direto, sem passar pelo multiplicador (2026-12-26; antes +2 virava +6).</summary>
        [NonSerialized] public int rangeCells;
        public int BoostLevel(SpellBoost b) => SpellBoosts.Level(boosts, b);
        public SpellDef CloneDef() => (SpellDef)MemberwiseClone();
        /// <summary>Custo para a UI: "2 Mana + 1 Stamina" ou "4 Mana".</summary>
        public string CostText => StaminaPart > 0 ? (ManaPart > 0 ? $"{ManaPart} Mana + {StaminaPart} Stamina" : $"{StaminaPart} Stamina") : $"{ManaPart} Mana";
        public bool IsPure => elements != null && elements.Length == 1;
        public bool IsPair => elements != null && elements.Length == 2;
        public SpellElement PrimaryElement => (elements != null && elements.Length > 0) ? elements[0] : SpellElement.None;

        /// <summary>Quantidade principal (dano, cura ou drenagem) para uma potência POT.</summary>
        public int Amount(float pot) => Mathf.RoundToInt(baseAmount + pot * potFactor);

        /// <summary>Texto da montagem para a UI: "Fogo + Ar", "Água", "Físico (STR)".</summary>
        public string MontageText()
        {
            if (IsPhysical) return $"Físico ({scalesWith})";
            if (elements == null || elements.Length == 0) return "—";
            var parts = new List<string>();
            foreach (var e in elements) parts.Add(ElementInfo.Name(e));
            return string.Join(" + ", parts);
        }
    }

    /// <summary>
    /// Catálogo das magias (GDD-019): 4 Físicas (uma por atributo do Corpo) e 15 Elementais
    /// (5 puras + 10 pares), fixas e nomeadas. GameTuning.spells pode sobrescrever.
    /// </summary>
    public static class SpellCatalog
    {
        private static SpellDef E(string id, string name, SpellElement[] el, int cost, int ticks, int range, int area,
                                  SpellEffect fx, float baseAmt = 0, float pot = 0, int dur = 0, int tickDmg = 0,
                                  int push = 0, string status = "", float pierce = 0f, string desc = "") =>
            new SpellDef { id = id, displayName = name, kind = SpellKind.Elemental, elements = el, scalesWith = Attr.INT,
                           cost = cost, ticksBase = ticks, range = range, area = area, effect = fx,
                           baseAmount = baseAmt, potFactor = pot, durationRounds = dur, tickDamage = tickDmg,
                           pushTiles = push, appliesStatus = status, armorPierce = pierce, description = desc };

        private static SpellDef P(string id, string name, Attr attr, int cost, int ticks, SpellEffect fx,
                                  float mult = 1f, float crit = 0f, int range = 0, string desc = "", SpellElement with = SpellElement.None) =>
            new SpellDef { id = id, displayName = name, kind = SpellKind.Physical,
                           elements = with == SpellElement.None ? new[] { SpellElement.Physical } : new[] { SpellElement.Physical, with },
                           scalesWith = attr, cost = cost, ticksBase = ticks, range = range, area = 0, effect = fx,
                           multiplier = mult, critBonus = crit, description = desc };

        private static readonly SpellElement[] Fire = { SpellElement.Fire };
        private static readonly SpellElement[] Water = { SpellElement.Water };
        private static readonly SpellElement[] Earth = { SpellElement.Earth };
        private static readonly SpellElement[] Air = { SpellElement.Air };
        private static readonly SpellElement[] Magic = { SpellElement.Magic };

        private static readonly SpellDef[] _defaults =
        {
            // ---- Física (GDD-019 §2, GDD-020 §6): metade Mana, metade Stamina; 1 tick de preparo ----
            // 2026-11-29: Física vira elemento do radial. Sozinha = Salto; com outro elemento = as técnicas.
            P("Fury",      "Fúria",         Attr.STR, 1, 1, SpellEffect.PrepFury, mult: 1f, with: SpellElement.Fire,
              desc: "O próximo ataque causa +(STR+VIT) × Potência de dano, somado ao golpe. Potência 1 (sem incremento), 2 (incremento 1) ou 3 (incremento 2 ou mais)."),
            P("Leap",      "Dash",          Attr.AGI, 1, 1, SpellEffect.Leap, mult: 1.5f, range: -1,
              desc: "Avança em linha reta até {reach} células. Para antes de obstáculos. Se um inimigo estiver no caminho, para antes dele e o empurra 2 células. Com o incremento Impacto, o inimigo sofre dano no impacto (antes do empurrão). O dash não provoca oportunidade (começar a conjurar no alcance de alguém provoca)."),
            P("StoneSkin", "Pele de pedra", Attr.VIT, 1, 1, SpellEffect.PrepStoneSkin, mult: 1f, with: SpellElement.Earth,
              desc: "Barreira de STR+VIT contra dano físico: absorve antes da vida. Dura 2 rounds ou até quebrar."),
            P("Curve",     "Teleguiado",    Attr.AGI, 1, 1, SpellEffect.PrepCurve, with: SpellElement.Air,
              desc: "Seu próximo ataque à distância (arma ou magia) é teleguiado, mirado numa unidade ou no chão: contorna árvores e rochas no caminho e, se errar, pode refazer o tiro sem custo de Stamina, saindo do ponto do erro com alcance igual a DEX+INT."),

            P("MagicShield", "Escudo mágico", Attr.WIS, 1, 1, SpellEffect.PrepMagicShield, mult: 1f, with: SpellElement.Magic,
              desc: "Barreira de VIT+WIS contra dano mágico: absorve antes da vida. Dura 2 rounds ou até quebrar."),
            P("Flow",      "Esquiva perfeita", Attr.AGI, 1, 1, SpellEffect.PrepFlow, with: SpellElement.Water,
              desc: "Esquiva automática nos próximos 2 ataques de arma ou magias de dano que te acertarem: tira AGI+DEX tiles do golpe (mín. 1; até crítico). Não vale contra Olho certeiro nem Curva, e some o botão Esquivar. Dura 2 rounds. O corpo anda entre as ações."),

            // ---- Elemental puras (GDD-019 §3.1): Mana. 2026-11-29: valor = 1 + INT × 1 (potFactor 1) ----
            E("Ember",      "Brasa",          Fire, 1, 1, 1, 0, SpellEffect.Damage, 1, 1f, dur: 1, tickDmg: 1, status: "Burning",
              desc: "~{amount} de dano de Fogo e Queimando: {tick} de dano por ação por {dur}."),
            E("WaterJet",   "Jato d'água",    Water, 1, 1, 1, 0, SpellEffect.Damage, 1, 1f, dur: 1, status: "Soaked",
              desc: "~{amount} de dano de Água e Encharcado: −1 tile de andada por {dur}. Apaga Queimando."),
            E("StoneShard", "Lasca de pedra", Earth, 1, 1, 1, 0, SpellEffect.CancelMove, 1, 1f,
              desc: "~{amount} de dano de Terra. Se o alvo estiver andando, cancela o passo seguinte."),
            E("Gust",       "Rajada",         Air, 1, 1, 1, 0, SpellEffect.Push, 1, 1f, push: 1,
              desc: "~{amount} de dano de Ar e {gust}. Quem bate em árvore, parede, Muralha ou outro corpo leva 1 de dano por casa que faltava; contra outro inimigo, os dois levam."),
            E("ArcaneSight","Visão arcana",   Magic, 1, 1, -1, 0, SpellEffect.Foresight, dur: 1,
              desc: "Por {dur}, vê a fila inimiga 2 ações além do normal. Na próxima fase de planejamento, vê as feras pensando e os rascunhos dos outros jogadores enquanto montam o plano."),

            // ---- Elemental pares (GDD-019 §3.2): Mana ----
            E("Explosion",  "Explosão",            new[]{ SpellElement.Fire,  SpellElement.Air }, 1, 2, 1, 1, SpellEffect.Damage, 1, 1f, push: 3,
              desc: "Área {area}: ~{amount} de dano de Fogo, proporcional a quanto da área cai no corpo (a área toda dentro de uma unidade grande dá o dano cheio; só a ponta dá menos). Empurra 3 tiles para fora do centro."),
            E("Balm",       "Bálsamo",             new[]{ SpellElement.Water, SpellElement.Earth }, 1, 2, 1, 1, SpellEffect.Heal, 1, 1f,
              desc: "Cura ~{amount} de vida no corpo inteiro do alvo. A área passa 1 casa do corpo dele: aliado encostado, você incluído, é curado pela parte coberta. Tira Queimando e Encharcado."),
            E("Steam",      "Vapor",               new[]{ SpellElement.Fire,  SpellElement.Water }, 1, 2, 1, 1, SpellEffect.ZoneSteam, dur: 1,
              desc: "Área {area} de vapor por {dur}: quem estiver dentro tem −10% de acerto e não pode ser alvo de Olho certeiro."),
            E("Magma",      "Magma",               new[]{ SpellElement.Fire,  SpellElement.Earth }, 1, 2, 1, 1, SpellEffect.ZoneLava, dur: 1, tickDmg: 1,
              desc: "Área {area} de lava por {dur}: {tick} de dano por ação em quem pisar nela. Não fere o conjurador."),
            E("Mud",        "Lama",                new[]{ SpellElement.Water, SpellElement.Air }, 1, 2, 1, 1, SpellEffect.ZoneMud, dur: 1,
              desc: "Área {area} de lama por {dur}: dentro dela a andada cai para 1 tile."),
            E("Sandstorm",  "Tempestade de areia", new[]{ SpellElement.Earth, SpellElement.Air }, 1, 4, 3, 4, SpellEffect.ZoneSandstorm, dur: 1,   // 2026-12-04: área 4, alcance +2
              desc: "Área {area} por {dur}: flecha e magia de alvo único que cruzam a área erram 50% das vezes, dos dois times."),
            E("ArcaneFlame","Chama arcana",        new[]{ SpellElement.Fire,  SpellElement.Magic }, 1, 2, 1, 0, SpellEffect.Damage, 1, 1f, pierce: 0.5f,
              desc: "~{amount} de dano de Fogo que ignora metade da defesa mágica (WIS). Não queima."),
            E("MindTide",   "Maré mental",         new[]{ SpellElement.Water, SpellElement.Magic }, 1, 2, 1, 0, SpellEffect.DrainMana, 1, 1f,
              desc: "Drena até ~{drain} de Mana do alvo e devolve metade a você."),
            // 2026-11-29: a Muralha ergue TERRENO de verdade, permanente: blocos 2×2 planejados (1 a cada 2 INT),
            // altura 2–3 conforme o INT. Altura 3 não se sobe (degrau ≤ 2); 2 ainda dá para subir.
            E("Rampart",    "Muralha",             new[]{ SpellElement.Earth, SpellElement.Magic }, 1, 3, 3, 0, SpellEffect.Barrier, 1, 1f,   // 2026-12-04: alcance +2
              dur: 2, desc: "Ergue até {pieces} blocos 4×4 por {dur}, em linha, anel ou pilares. Ninguém passa e nada atravessa; cada bloco tem {wallhp} HP. Aliado sobe junto; inimigo é empurrado e leva {wallcrush}. Use de novo numa parede sua para empurrar 3 células ou explodir ({wallcrush} em quem está encostado)."),
            E("WindStep",   "Passo do vento",      new[]{ SpellElement.Air,   SpellElement.Magic }, 1, 2, 1, 0, SpellEffect.Teleport,
              desc: "Você some e cai do céu a até {reach} células: no chão, no alto de paredes e Muralhas, ou em cima de pedregulho, toco e outros objetos onde couber inteiro. Corpo pequeno cabe também nas árvores. Não provoca oportunidade ao chegar."),
        };

        public static SpellDef[] All()
        {
            var t = Tuning.Get();
            return (t != null && t.spells != null && t.spells.Length > 0) ? t.spells : _defaults;
        }

        public static SpellDef Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var s in All()) if (s.id == id) return s;
            return null;
        }

        public static IEnumerable<SpellDef> OfKind(SpellKind k)
        {
            foreach (var s in All()) if (s.kind == k) yield return s;
        }

        /// <summary>Mágico puro ignora metade da armadura (GDD-019 §1), além do que a magia já diz.</summary>
        public static float ArmorPierce(SpellDef s)
        {
            if (s == null) return 0f;
            float p = s.armorPierce;
            if (s.IsPure && s.PrimaryElement == SpellElement.Magic) p = Mathf.Max(p, 0.5f);
            p += SpellBoosts.PiercePart * s.BoostLevel(SpellBoost.Pierce);   // incremento Perfurante
            return Mathf.Clamp01(p);
        }
    }

    /// <summary>
    /// Incrementos de magia (GDD-023; níveis e Stamina em 2026-12-01). O valor é o ÍNDICE do incremento:
    /// o nível de cada um ocupa 2 bits em PlannedSpell.Boosts (0 a 3). <see cref="Element"/> é o incremento
    /// próprio da combinação (Lâmina em brasa na Fúria, Espinhos na Pele de pedra…), ver SpellBoosts.ElementOf.
    /// </summary>
    public enum SpellBoost { Power = 0, Effect = 1, Range = 2, Area = 3, Quick = 4, Share = 5, Echo = 6, Impact = 7, Pierce = 8, Element = 9, Pieces = 10, Element2 = 11, Element3 = 12 }

    /// <summary>Incremento próprio de uma combinação (até três por magia, ver SpellBoosts.Own).</summary>
    public class ElementBoost
    {
        public string id, name, desc;
        public int cost, max;
        public SpellElement element;
        /// <summary>Ícone em UI/Icons; nulo = o do elemento.</summary>
        public string icon;
    }

    public static class SpellBoosts
    {
        public static readonly SpellBoost[] All = { SpellBoost.Power, SpellBoost.Effect, SpellBoost.Range, SpellBoost.Area, SpellBoost.Quick,
                                                     SpellBoost.Share, SpellBoost.Echo, SpellBoost.Impact, SpellBoost.Pierce, SpellBoost.Pieces, SpellBoost.Element, SpellBoost.Element2, SpellBoost.Element3 };
        /// <summary>Os lugares dos incrementos próprios, na ordem da lista de cada magia.</summary>
        public static readonly SpellBoost[] Own = { SpellBoost.Element, SpellBoost.Element2, SpellBoost.Element3 };
        /// <summary>Rajada.</summary>
        public const SpellBoost Hurricane = SpellBoost.Element, Pull = SpellBoost.Element2, StrongWind = SpellBoost.Element3;
        /// <summary>Passo do vento.</summary>
        public const SpellBoost Haste = SpellBoost.Element, Wave = SpellBoost.Element2;
        public const SpellBoost SharedSight = SpellBoost.Element, Premonition = SpellBoost.Element2;
        /// <summary>Os gerais (sem o da combinação).</summary>
        public static readonly SpellBoost[] General = { SpellBoost.Power, SpellBoost.Effect, SpellBoost.Range, SpellBoost.Area, SpellBoost.Quick,
                                                         SpellBoost.Share, SpellBoost.Echo, SpellBoost.Impact, SpellBoost.Pierce, SpellBoost.Pieces };

        // ---- empacotamento: 2 bits por incremento ----
        public static int Level(int packed, SpellBoost b) => (packed >> (2 * (int)b)) & 3;
        public static int WithLevel(int packed, SpellBoost b, int lv)
        {
            int sh = 2 * (int)b;
            return (packed & ~(3 << sh)) | (Mathf.Clamp(lv, 0, 3) << sh);
        }

        // ---- números ----
        public const float PowerMult = 1.5f;            // dano/cura: +50% por nível
        public const float PhysicalPowerMult = 1.3f;    // físicas: +30% por nível
        public const int EffectRounds = 1;              // por nível
        public const int RangeCells = 2;                // por nível
        public const float ImpactStrFraction = 0.5f;    // por nível
        public const float PiercePart = 0.25f;          // por nível

        // ---- incrementos da combinação ----
        public static readonly Dictionary<string, ElementBoost[]> ByElement = new Dictionary<string, ElementBoost[]>
        {
            ["Fury"]        = new[] { new ElementBoost { id = "Brasa",     name = "Lâmina em brasa", desc = "cada golpe da Fúria aplica Queimando",     cost = 2, max = 1, element = SpellElement.Fire } },
            ["StoneSkin"]   = new[] { new ElementBoost { id = "Espinhos",  name = "Espinhos",        desc = "quem bate leva 1 de dano por nível",       cost = 2, max = 2, element = SpellElement.Earth } },
            ["Curve"]       = new[] { new ElementBoost { id = "Ricochete", name = "Ricochete",       desc = "metade do golpe pula para outro a 2 células", cost = 2, max = 1, element = SpellElement.Air } },
            ["MagicShield"] = new[] { new ElementBoost { id = "Absorver",  name = "Absorver",        desc = "metade do dano mágico segurado vira Mana", cost = 2, max = 1, element = SpellElement.Magic } },
            ["Flow"]        = new[] { new ElementBoost { id = "Correnteza",name = "Correnteza",      desc = "+1 tile de Esquiva por nível",             cost = 1, max = 2, element = SpellElement.Water } },
            ["Explosion"]   = new[] { new ElementBoost { id = "Rastro",    name = "Rastro de fogo",  desc = "deixa lava no centro por 1 round",         cost = 2, max = 1, element = SpellElement.Fire } },
            ["WaterJet"]    = new[] { new ElementBoost { id = "Onda",      name = "Onda",            desc = "empurra +1 tile por nível",                cost = 1, max = 2, element = SpellElement.Water } },
            ["StoneShard"]  = new[] { new ElementBoost { id = "Estilhacos",name = "Estilhaços",      desc = "as lascas saltam para cada inimigo colado no alvo: metade do dano",   cost = 2, max = 1, element = SpellElement.Earth } },
            ["Rampart"]     = new[] { new ElementBoost { id = "EspinhosParede", name = "Espinhos na parede", desc = "inimigo encostado leva 1 por nível no fim do round", cost = 2, max = 2, element = SpellElement.Earth } },
            ["Gust"]        = new[] {
                new ElementBoost { id = "Furacao",    name = "Furacão",     desc = "segue em linha e leva também quem está atrás",   cost = 2, max = 1, element = SpellElement.Air },
                new ElementBoost { id = "Puxar",      name = "Puxar",       desc = "traz em vez de empurrar, até encostar em você",  cost = 1, max = 1, element = SpellElement.Air, icon = "arrow_l" },
                new ElementBoost { id = "VentoForte", name = "Vento forte", desc = "+2 casas por nível",                             cost = 1, max = 2, element = SpellElement.Air, icon = "move" } },
            ["WindStep"]    = new[] {
                new ElementBoost { id = "Pressa",     name = "Pressa",      desc = "+3 casas de andada por nível até o fim do próximo round", cost = 1, max = 2, element = SpellElement.Air, icon = "boots" },
                new ElementBoost { id = "OndaVento",  name = "Onda",        desc = "a queda empurra 2 casas por nível cada inimigo encostado", cost = 1, max = 2, element = SpellElement.Air } },
            ["ArcaneSight"] = new[] {
                new ElementBoost { id = "VisaoCompartilhada", name = "Visão compartilhada", desc = "aliados a até 6 casas por nível também veem", cost = 1, max = 2, element = SpellElement.Magic, icon = "boost_share" },
                new ElementBoost { id = "Premonicao", name = "Premonição", desc = "+1 reação por round enquanto a visão durar", cost = 1, max = 1, element = SpellElement.Magic, icon = "dodge" } },
        };

        public static ElementBoost ElementOf(SpellDef s, SpellBoost b = SpellBoost.Element)
        {
            int i = System.Array.IndexOf(Own, b);
            return i >= 0 && s != null && s.id != null && ByElement.TryGetValue(s.id, out var l) && i < l.Length ? l[i] : null;
        }

        /// <summary>Custo de UM nível do incremento (Stamina nas Físicas, Mana nas outras).</summary>
        public static int Cost(SpellDef s, SpellBoost b) => b switch
        {
            SpellBoost.Power => 2, SpellBoost.Effect => 1, SpellBoost.Range => 1, SpellBoost.Area => 2, SpellBoost.Quick => 2,
            SpellBoost.Share => 2, SpellBoost.Echo => 2, SpellBoost.Impact => 1, SpellBoost.Pierce => 1, SpellBoost.Pieces => 1,
            SpellBoost.Element or SpellBoost.Element2 or SpellBoost.Element3 => ElementOf(s, b)?.cost ?? 0, _ => 0
        };

        /// <summary>Nível máximo (0 = não vale nesta magia).</summary>
        public static int MaxLevel(SpellDef s, SpellBoost b)
        {
            if (s == null) return 0;
            switch (b)
            {
                case SpellBoost.Power:  return (s.baseAmount > 0f || s.potFactor > 0f || s.tickDamage > 0
                                            || (s.IsPhysical && s.multiplier >= 1f && s.effect != SpellEffect.Leap && s.effect != SpellEffect.PrepCurve && s.effect != SpellEffect.PrepFlow)) ? 2 : 0;
                case SpellBoost.Effect: return (s.durationRounds > 0 || s.effect == SpellEffect.PrepStoneSkin
                                            || s.effect == SpellEffect.PrepMagicShield || s.effect == SpellEffect.PrepFlow) ? 3 : 0;
                case SpellBoost.Range:  return (s.effect == SpellEffect.Leap || (!s.IsPhysical && s.range > 0)) ? 3 : 0;
                case SpellBoost.Area:   return s.area > 0 ? 2 : 0;
                case SpellBoost.Quick:  return s.ticksBase > 1 ? 1 : 0;
                case SpellBoost.Share:  return s.IsPhysical && s.effect != SpellEffect.Leap ? 2 : 0;
                case SpellBoost.Echo:   return s.effect == SpellEffect.PrepFury || s.effect == SpellEffect.PrepCurve ? 2 : 0;
                case SpellBoost.Impact: return s.effect == SpellEffect.Leap ? 2 : 0;   // Dash: dano no impacto contra o bloqueador
                case SpellBoost.Pierce: return !s.IsPhysical && s.effect == SpellEffect.Damage ? 2 : 0;
                case SpellBoost.Pieces: return s.effect == SpellEffect.Barrier ? 2 : 0;
                case SpellBoost.Element: case SpellBoost.Element2: case SpellBoost.Element3: return ElementOf(s, b)?.max ?? 0;
            }
            return 0;
        }

        public static bool Allowed(SpellDef s, SpellBoost b) => MaxLevel(s, b) > 0;

        /// <summary>Stamina total dos níveis escolhidos.</summary>
        public static int TotalCost(SpellDef s, int packed)
        {
            int c = 0;
            foreach (var b in All) c += Cost(s, b) * Mathf.Min(Level(packed, b), MaxLevel(s, b));
            return c;
        }

        /// <summary>Tira níveis que a magia não aceita.</summary>
        public static int Clamp(SpellDef s, int packed)
        {
            int r = 0;
            foreach (var b in All) r = WithLevel(r, b, Mathf.Min(Level(packed, b), MaxLevel(s, b)));
            return r;
        }

        public static string Icon(SpellBoost b) => b switch
        {
            SpellBoost.Power => TextIcons.BoostPower, SpellBoost.Effect => TextIcons.BoostEffect,
            SpellBoost.Range => TextIcons.BoostRange, SpellBoost.Area => TextIcons.BoostArea,
            SpellBoost.Quick => TextIcons.BoostQuick,
            SpellBoost.Share => TextIcons.BoostShare, SpellBoost.Echo => TextIcons.BoostEcho,
            SpellBoost.Impact => TextIcons.BoostImpact, SpellBoost.Pierce => TextIcons.BoostPierce, _ => ""
        };

        /// <summary>Nome do ícone (Resources/UI/Icons) para a UI com sprite.</summary>
        public static string IconName(SpellDef s, SpellBoost b) => b switch
        {
            SpellBoost.Power => "boost_power", SpellBoost.Effect => "boost_effect", SpellBoost.Range => "boost_range",
            SpellBoost.Area => "boost_area", SpellBoost.Quick => "boost_quick", SpellBoost.Share => "boost_share",
            SpellBoost.Echo => "boost_echo", SpellBoost.Impact => "boost_impact", SpellBoost.Pierce => "boost_pierce", SpellBoost.Pieces => "stone",
            SpellBoost.Element or SpellBoost.Element2 or SpellBoost.Element3 => ElementOf(s, b)?.icon ?? ElementOf(s, b)?.element switch
            {
                SpellElement.Fire => "burn", SpellElement.Water => "soaked", SpellElement.Earth => "stone",
                SpellElement.Air => "wind", SpellElement.Magic => "mdef", _ => "star"
            },
            _ => "star"
        };

        public static string Name(SpellDef s, SpellBoost b) => b switch
        {
            SpellBoost.Power => "Potência", SpellBoost.Effect => "Duração", SpellBoost.Range => "Alcance",
            SpellBoost.Area => "Área", SpellBoost.Quick => "Rápida", SpellBoost.Share => "Compartilhar",
            SpellBoost.Echo => "Eco", SpellBoost.Impact => "Impacto", SpellBoost.Pierce => "Perfurante", SpellBoost.Pieces => "Mais blocos",
            SpellBoost.Element or SpellBoost.Element2 or SpellBoost.Element3 => ElementOf(s, b)?.name ?? "", _ => ""
        };

        /// <summary>Descrição curta, por nível (cabe numa linha).</summary>
        public static string Desc(SpellDef s, SpellBoost b) => b switch
        {
            SpellBoost.Power  => s != null && s.effect == SpellEffect.Barrier ? "+50% de vida por nível, +1 ação" : s != null && s.IsPhysical ? "+30% no efeito por nível, +1 ação" : "+50% dano/cura por nível, +1 ação",
            SpellBoost.Effect => "+1 round por nível",
            SpellBoost.Range  => s != null && s.effect == SpellEffect.Leap ? "+1 andada por nível" : $"+{RangeCells} células por nível",
            SpellBoost.Area   => "+1 de raio por nível",
            SpellBoost.Quick  => "−1 ação de conjuração",
            SpellBoost.Share  => "aliados a 1 célula por nível recebem",
            SpellBoost.Echo   => "+1 ataque coberto por nível",
            SpellBoost.Impact => "dano no impacto do Dash (STR+AGI) no inimigo que bloqueia",
            SpellBoost.Pieces => "+2 blocos por nível",
            SpellBoost.Pierce => $"ignora +{Mathf.RoundToInt(PiercePart * 100)}% da defesa por nível",
            SpellBoost.Element or SpellBoost.Element2 or SpellBoost.Element3 => ElementOf(s, b)?.desc ?? "",
            _ => ""
        };

        /// <summary>Texto antigo "Nome: descrição" (notas de plano).</summary>
        public static string Label(SpellDef s, SpellBoost b) => $"{Name(s, b)}: {Desc(s, b)}";

        /// <summary>Cópia da magia com os níveis aplicados (0 = a própria magia do catálogo).</summary>
        public static SpellDef Apply(SpellDef s, int packed)
        {
            if (s == null || packed == 0) return s;
            packed = Clamp(s, packed);
            if (packed == 0) return s;
            var d = s.CloneDef();
            d.boosts = packed;
            d.boostCost = TotalCost(s, packed);
            int pw = Level(packed, SpellBoost.Power);
            if (pw > 0)
            {
                if (s.IsPhysical && s.multiplier >= 1f) d.multiplier = s.multiplier * (1f + (PhysicalPowerMult - 1f) * pw);
                float m = 1f + (PowerMult - 1f) * pw;
                d.baseAmount *= m; d.potFactor *= m;
                d.tickDamage = Mathf.RoundToInt(d.tickDamage * m);
                d.ticksBase += 1;
            }
            d.durationRounds += EffectRounds * Level(packed, SpellBoost.Effect);
            int rg = Level(packed, SpellBoost.Range);
            if (rg > 0)
            {
                if (s.effect == SpellEffect.Leap) d.multiplier += rg;   // Salto: +1 andada por nível
                else d.rangeCells += rg * RangeCells;
            }
            d.area += Level(packed, SpellBoost.Area);
            if (Level(packed, SpellBoost.Quick) > 0) d.ticksBase = Mathf.Max(1, d.ticksBase - 1);
            int el = Level(packed, SpellBoost.Element);
            if (el > 0)
            {
                if (s.id == "WaterJet") d.pushTiles += el;            // Onda
            }
            return d;
        }
    }
}
