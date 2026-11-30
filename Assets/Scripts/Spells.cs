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
        Leap,            // move até leapMult × MoveStep em linha reta, ignorando obstáculos e ameaças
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
        [Tooltip("Ticks base; a DEX tira 1 tick a cada dexPointsPerTick pontos (mínimo 1).")]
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
        [Tooltip("Ticks que a zona/status/buff dura.")]
        /// <summary>Duração em ROUNDS (2026-11-14; antes era em ticks). O efeito dura até o fim do round
        /// em que vence; dano contínuo segue por tick. Em ticks: SpellResolver.DurationTicks.</summary>
        public int durationRounds = 0;
        [Tooltip("Dano por tick da zona ou do status aplicado (Queimando, lava).")]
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
        public int StaminaPart => IsPhysical ? cost / 2 : 0;
        public int ManaPart => cost - StaminaPart + boostMana;
        /// <summary>Mana extra dos incrementos escolhidos ao planejar (GDD-023). Só nas cópias de SpellBoosts.Apply.</summary>
        [NonSerialized] public int boostMana;
        /// <summary>Incrementos aplicados nesta cópia (flags de SpellBoost).</summary>
        [NonSerialized] public int boosts;
        public SpellDef CloneDef() => (SpellDef)MemberwiseClone();
        /// <summary>Custo para a UI: "2 Mana + 1 Stamina" ou "4 Mana".</summary>
        public string CostText => StaminaPart > 0 ? $"{ManaPart} Mana + {StaminaPart} Stamina" : $"{ManaPart} Mana";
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
              desc: "O próximo ataque causa +STR de dano (soma ao golpe, depois da forma). Potência: ×1,3."),
            P("Leap",      "Salto",         Attr.AGI, 1, 1, SpellEffect.Leap, mult: 1f, range: -1,
              desc: "Salta até {reach} células por cima de obstáculos e ameaças. O salto não provoca oportunidade (começar a conjurar no alcance de alguém provoca)."),
            P("StoneSkin", "Pele de pedra", Attr.VIT, 1, 1, SpellEffect.PrepStoneSkin, mult: 1f, with: SpellElement.Earth,
              desc: "Por 1 round, +VIT de defesa contra dano físico (soma à defesa fixa e ao Bloquear)."),
            P("Curve",     "Curva",         Attr.AGI, 1, 1, SpellEffect.PrepCurve, with: SpellElement.Air,
              desc: "O seu próximo ataque à distância (arma ou magia, inclusive de área) faz curva: segue o alvo se ele se mover ou esquivar, e contorna Muralha, Tempestade de areia e quem estiver no caminho."),

            P("MagicShield", "Escudo mágico", Attr.WIS, 1, 1, SpellEffect.PrepMagicShield, mult: 1f, with: SpellElement.Magic,
              desc: "Por 1 round, +WIS de defesa contra dano mágico. É a Pele de pedra das magias."),
            P("Flow",      "Fluxo",         Attr.AGI, 1, 1, SpellEffect.PrepFlow, with: SpellElement.Water,
              desc: "Por 1 round, +1 tile no limite de andada e +1 tile na Esquiva. Não muda a AGI."),

            // ---- Elemental puras (GDD-019 §3.1): Mana. 2026-11-29: valor = 1 + INT × 1 (potFactor 1) ----
            E("Ember",      "Brasa",          Fire, 1, 1, 1, 0, SpellEffect.Damage, 1, 1f, dur: 1, tickDmg: 1, status: "Burning",
              desc: "~{amount} de dano de Fogo e Queimando: {tick} de dano por tick por {dur}."),
            E("WaterJet",   "Jato d'água",    Water, 1, 1, 1, 0, SpellEffect.Damage, 1, 1f, dur: 1, status: "Soaked",
              desc: "~{amount} de dano de Água e Encharcado: −1 tile de andada por {dur}. Apaga Queimando."),
            E("StoneShard", "Lasca de pedra", Earth, 1, 1, 1, 0, SpellEffect.CancelMove, 1, 1f,
              desc: "~{amount} de dano de Terra. Se o alvo estiver andando, cancela o passo seguinte."),
            E("Gust",       "Rajada",         Air, 1, 1, 1, 0, SpellEffect.Push, 1, 1f, push: 1,
              desc: "~{amount} de dano de Ar e empurra {push} tile para longe (+1 com INT 8 ou mais)."),
            E("ArcaneSight","Visão arcana",   Magic, 1, 1, -1, 0, SpellEffect.Foresight, dur: 1,
              desc: "Por {dur}, vê a fila inimiga 2 ticks além do normal."),

            // ---- Elemental pares (GDD-019 §3.2): Mana ----
            E("Explosion",  "Explosão",            new[]{ SpellElement.Fire,  SpellElement.Air }, 1, 1, 1, 1, SpellEffect.Damage, 1, 1f, push: 1,
              desc: "Área {area}: ~{amount} de dano de Fogo em quem estiver inteiro dentro (menos em quem só a ponta pegar). Empurra {push} tile para fora do centro."),
            E("Balm",       "Bálsamo",             new[]{ SpellElement.Water, SpellElement.Earth }, 1, 1, 1, 1, SpellEffect.Heal, 1, 1f,
              desc: "Área {area}: cura ~{amount} de vida dos aliados e tira Queimando e Encharcado. É a única área que toca aliados."),
            E("Steam",      "Vapor",               new[]{ SpellElement.Fire,  SpellElement.Water }, 1, 1, 1, 1, SpellEffect.ZoneSteam, dur: 1,
              desc: "Área {area} de vapor por {dur}: quem estiver dentro tem −10% de acerto e não pode ser alvo de Olho certeiro."),
            E("Magma",      "Magma",               new[]{ SpellElement.Fire,  SpellElement.Earth }, 1, 1, 1, 1, SpellEffect.ZoneLava, dur: 1, tickDmg: 1,
              desc: "Área {area} de lava por {dur}: {tick} de dano por tick em quem pisar nela. Não fere o conjurador."),
            E("Mud",        "Lama",                new[]{ SpellElement.Water, SpellElement.Air }, 1, 1, 1, 1, SpellEffect.ZoneMud, dur: 1,
              desc: "Área {area} de lama por {dur}: dentro dela a andada cai para 1 tile."),
            E("Sandstorm",  "Tempestade de areia", new[]{ SpellElement.Earth, SpellElement.Air }, 1, 1, 1, 2, SpellEffect.ZoneSandstorm, dur: 1,
              desc: "Área {area} por {dur}: ataques à distância que cruzam a área erram 10% das vezes."),
            E("ArcaneFlame","Chama arcana",        new[]{ SpellElement.Fire,  SpellElement.Magic }, 1, 1, 1, 0, SpellEffect.Damage, 1, 1f, pierce: 0.5f,
              desc: "~{amount} de dano de Fogo que ignora metade da defesa mágica (WIS). Não queima."),
            E("MindTide",   "Maré mental",         new[]{ SpellElement.Water, SpellElement.Magic }, 1, 1, 1, 0, SpellEffect.DrainMana, 1, 1f,
              desc: "Drena até ~{drain} de Mana do alvo e devolve metade a você."),
            // 2026-11-29: a Muralha ergue TERRENO de verdade, permanente: blocos 2×2 planejados (1 a cada 2 INT),
            // altura 2–3 conforme o INT. Altura 3 não se sobe (degrau ≤ 2); 2 ainda dá para subir.
            E("Rampart",    "Muralha",             new[]{ SpellElement.Earth, SpellElement.Magic }, 1, 1, 1, 0, SpellEffect.Barrier, 1, 1f,
              desc: "Ergue {pieces} bloco(s) 2×2 de Terra com altura {wallh}, que ficam no mapa. Altura 3 bloqueia passagem (o degrau máximo é 2)."),
            E("WindStep",   "Passo do vento",      new[]{ SpellElement.Air,   SpellElement.Magic }, 1, 1, 1, 0, SpellEffect.Teleport,
              desc: "Teleporta você para um tile livre a até {reach} células. Não provoca oportunidade ao chegar."),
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
            if (s.IsPure && s.PrimaryElement == SpellElement.Magic) return Mathf.Max(s.armorPierce, 0.5f);
            return s.armorPierce;
        }
    }

    /// <summary>Incrementos de magia escolhidos ao planejar (GDD-023). Flags somáveis; pagos em Mana.</summary>
    [Flags]
    public enum SpellBoost { None = 0, Power = 1, Effect = 2, Range = 4, Area = 8, Quick = 16 }

    public static class SpellBoosts
    {
        public static readonly SpellBoost[] All = { SpellBoost.Power, SpellBoost.Effect, SpellBoost.Range, SpellBoost.Area, SpellBoost.Quick };

        /// <summary>Mana de cada incremento.</summary>
        public static int Cost(SpellBoost b) => b switch
        {
            SpellBoost.Power => 2, SpellBoost.Effect => 1, SpellBoost.Range => 1, SpellBoost.Area => 2, SpellBoost.Quick => 2, _ => 0
        };

        public static int TotalCost(int flags)
        {
            int c = 0;
            foreach (var b in All) if ((flags & (int)b) != 0) c += Cost(b);
            return c;
        }

        public const float PowerMult = 1.5f;
        /// <summary>Potência nas físicas: multiplicador da Fúria/Pele de pedra ×1,3.</summary>
        public const float PhysicalPowerMult = 1.3f;
        /// <summary>Incremento Efeito: rounds a mais de duração.</summary>
        public const int EffectRounds = 1;
        /// <summary>Células a mais de alcance de conjuração.</summary>
        public const int RangeCells = 2;

        /// <summary>O incremento faz sentido nesta magia?</summary>
        public static bool Allowed(SpellDef s, SpellBoost b)
        {
            if (s == null) return false;
            switch (b)
            {
                // Físicas (2026-11-14): Potência sobe o multiplicador (Fúria, Pele de pedra), Alcance o Salto,
                // Efeito a duração da Pele de pedra.
                case SpellBoost.Power:  return s.baseAmount > 0f || s.potFactor > 0f || s.tickDamage > 0
                                            || (s.IsPhysical && s.multiplier >= 1f && s.effect != SpellEffect.Leap);
                case SpellBoost.Effect: return s.durationRounds > 0 || s.effect == SpellEffect.PrepStoneSkin
                                            || s.effect == SpellEffect.PrepMagicShield || s.effect == SpellEffect.PrepFlow;
                case SpellBoost.Range:  return (s.range > 0 && s.effect != SpellEffect.Leap) || s.effect == SpellEffect.Leap;
                case SpellBoost.Area:   return s.area > 0;
                case SpellBoost.Quick:  return s.ticksBase > 1;
            }
            return false;
        }

        /// <summary>Ícone do incremento (sprite de texto, 2026-11-15).</summary>
        public static string Icon(SpellBoost b) => b switch
        {
            SpellBoost.Power => TextIcons.BoostPower, SpellBoost.Effect => TextIcons.BoostEffect,
            SpellBoost.Range => TextIcons.BoostRange, SpellBoost.Area => TextIcons.BoostArea,
            SpellBoost.Quick => TextIcons.BoostQuick, _ => ""
        };

        public static string Label(SpellBoost b) => b switch
        {
            SpellBoost.Power  => $"Potência: dano/cura ×{PowerMult:0.#}, físicas ×{PhysicalPowerMult:0.#} (+1 tick)",
            SpellBoost.Effect => $"Efeito: +{EffectRounds} round de duração",
            SpellBoost.Range  => $"Alcance: +{RangeCells} células (Salto: +1 andada)",
            SpellBoost.Area   => "Área: +1 de raio",
            SpellBoost.Quick  => "Rápida: −1 tick de conjuração",
            _ => ""
        };

        /// <summary>Cópia da magia com os incrementos aplicados (flags 0 = a própria magia do catálogo).</summary>
        public static SpellDef Apply(SpellDef s, int flags)
        {
            if (s == null || flags == 0) return s;
            var d = s.CloneDef();
            d.boosts = flags;
            foreach (var b in All)
            {
                if ((flags & (int)b) == 0 || !Allowed(s, b)) continue;
                d.boostMana += Cost(b);
                switch (b)
                {
                    case SpellBoost.Power:
                        if (s.IsPhysical && s.multiplier >= 1f) d.multiplier = s.multiplier * PhysicalPowerMult;
                        d.baseAmount *= PowerMult; d.potFactor *= PowerMult;
                        d.tickDamage = Mathf.RoundToInt(d.tickDamage * PowerMult);
                        d.ticksBase += 1;
                        break;
                    case SpellBoost.Effect: d.durationRounds += EffectRounds; break;
                    case SpellBoost.Range when s.effect == SpellEffect.Leap:
                        d.multiplier += 1f;   // Salto: +1 andada de alcance
                        break;
                    case SpellBoost.Range:
                        // Reach = range × spellRangeMult + ...: soma em unidades de range.
                        d.range += Mathf.Max(1, Mathf.RoundToInt(RangeCells / Mathf.Max(0.01f, Tuning.Get().spellRangeMult)));
                        break;
                    case SpellBoost.Area:   d.area += 1; break;
                    case SpellBoost.Quick:  d.ticksBase = Mathf.Max(1, d.ticksBase - 1); break;
                }
            }
            return d;
        }
    }
}
