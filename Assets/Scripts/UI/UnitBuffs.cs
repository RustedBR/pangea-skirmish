using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Efeito ativo numa unidade, para os cartões (2026-12-25, Marcus: "Teleguiado e Fúria que duram mais de um turno deveriam aparecer nos
    /// cartões"). Vale por <see cref="Count"/> usos (ataques, tiros, esquivas), por <see cref="Rounds"/> rounds ou <see cref="Ticks"/> ações.
    /// </summary>
    public struct UnitBuff
    {
        public string Icon, Name, Use, Extra;
        public int Count, Rounds, Ticks;
        public Color Col;

        /// <summary>O que resta, curto: "×3", "2r" (rounds), "4a" (ações) ou "×2 · 2r".</summary>
        public string Short
        {
            get { string t = Rounds > 0 ? Rounds + "r" : Ticks > 0 ? Ticks + "a" : ""; return Count <= 0 ? t : t == "" ? $"×{Count}" : $"×{Count} · {t}"; }
        }

        /// <summary>O que resta, por extenso: "3 golpes · +9", "2 rounds".</summary>
        public string Full
        {
            get
            {
                var p = new List<string>();
                if (Count > 0) p.Add(Count == 1 ? $"1 {Use}" : $"{Count} {Use}s");
                if (Rounds > 0) p.Add(Rounds == 1 ? "1 round" : $"{Rounds} rounds");
                if (Ticks > 0) p.Add(Ticks == 1 ? "1 ação" : $"{Ticks} ações");
                if (!string.IsNullOrEmpty(Extra)) p.Add(Extra);
                return string.Join(" · ", p);
            }
        }
    }

    /// <summary>A lista de efeitos de uma unidade: a mesma na placa em cima dela e na ficha do canto.</summary>
    public static class UnitBuffs
    {
        private static readonly Color Phys = new Color32(0xC9, 0xA6, 0x6B, 0xFF), Mag = new Color32(0xA5, 0x8B, 0xFF, 0xFF), Other = new Color32(0x8C, 0x85, 0x74, 0xFF);

        public static void Collect(Unit u, List<UnitBuff> into)
        {
            into.Clear();
            if (u == null || u.stats == null || u.IsDead) return;
            Color fire = ElementInfo.Color(SpellElement.Fire), water = ElementInfo.Color(SpellElement.Water), air = ElementInfo.Color(SpellElement.Air), magic = ElementInfo.Color(SpellElement.Magic);
            void Add(string icon, string name, Color col, int count = 0, string use = null, int rounds = 0, int ticks = 0, string extra = null) =>
                into.Add(new UnitBuff { Icon = icon, Name = name, Col = col, Count = count, Use = use, Rounds = rounds, Ticks = ticks, Extra = extra });

            // Preparos guardados primeiro: são os que mudam a próxima jogada. O Eco cobre ataques além do primeiro.
            if (u.furyReady > 0f) Add("fury", "Fúria", fire, u.furyCharges + 1, "golpe", extra: $"+{Mathf.RoundToInt((u.stats.STR + u.stats.VIT) * u.furyReady)}");
            if (u.curveReady) Add("range", "Teleguiado", air, u.curveCharges + 1, "tiro");
            if (u.trueAimCrit > 0f) Add("eye", "Olho certeiro", air, 1, "golpe");
            if (u.perfectDodges > 0) Add("dodge", "Esquiva perfeita", water, u.perfectDodges, "esquiva", u.perfectRounds);
            if (u.stoneSkinRounds > 0) Add("shield", "Escudo físico", Phys, rounds: u.stoneSkinRounds);
            if (u.magicShieldRounds > 0) Add("mdef", "Escudo mágico", Mag, rounds: u.magicShieldRounds);
            if (u.flowRounds > 0) Add("wind", "Fluxo", water, rounds: u.flowRounds);
            if (u.hasteRounds > 0) Add("boots", "Pressa", air, rounds: u.hasteRounds, extra: $"+{u.hasteStep} casas");
            if (u.foresightRounds > 0) Add("cast", "Visão arcana", magic, rounds: u.foresightRounds, extra: u.foresightReactions > 0 ? $"+{u.foresightReactions} reação" : null);
            else if (u.foresightPlans > 0) Add("eye", "Visão arcana", magic, extra: "vê o planejamento");   // 2026-12-06
            if (u.burningTicks > 0) Add("burn", "Queimando", fire, ticks: u.burningTicks, extra: $"−{u.burningDamage} por ação");
            if (u.soakedRounds > 0) Add("soaked", "Encharcado", water, rounds: u.soakedRounds);
            if (u.blockFlat > 0) Add("def", "Bloqueando", Phys, extra: u.blockFlat.ToString());
            if (u.dodgeReactTiles > 0) Add("dodge", "Esquivando", water);
            if (u.IsDulled) Add("dulled", "Embotado", Other);
        }

        /// <summary>Pulso de quando o número muda: cresce e volta em 0,6 s. <paramref name="since"/> = segundos desde a mudança.</summary>
        public static float Pulse(float since) => since >= 0f && since < 0.6f ? 1f + 0.45f * Mathf.Sin(Mathf.PI * since / 0.6f) : 1f;
    }
}
