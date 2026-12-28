using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Papel da fera híbrida (2026-12-06). Int fixo: vai no CharacterPreset.aiRole e Unit.aiRole.</summary>
    public enum BeastRole { None = 0, Brute = 1, Caster = 2, Support = 3, Skirmisher = 4 }

    /// <summary>
    /// Intenção de reação da fera (2026-12-06), escolhida pela busca e enviada no UnitPlanWire.reactionMode.
    /// BeastReactionPolicy lê (determinístico em toda máquina). Default = regra antiga (AutoPickReaction).
    /// </summary>
    public enum BeastReactionMode { Default = 0, ProtectCast = 1, Aggressive = 2, Defensive = 3 }

    /// <summary>
    /// IA das feras do Coop (GDD-015 §4): simples, previsível e DETERMINÍSTICA.
    ///
    /// Não trafega plano pela rede: cada máquina chama Plan() no mesmo ponto da simulação,
    /// com o mesmo estado, e obtém a mesma jogada. Por isso só usa dados da batalha
    /// (âncoras, stats, ids) e nenhum tempo real, input ou UnityEngine.Random.
    ///
    /// Regra base: avançar até o inimigo mais próximo; atacar quando estiver no alcance.
    /// 2026-12-06: feras com aiTier &gt; 0 recebem o plano calculado no host (IA nova, IsSmartPlanned);
    /// Plan() continua para o tutorial (aiTier 0), o fallback sem plano do host e jogadores que caíram.
    /// </summary>
    public static class BeastAI
    {
        /// <summary>Dono fictício das unidades controladas pela IA (nenhum cliente real usa este id).</summary>
        public const ulong OwnerId = ulong.MaxValue;
        /// <summary>Time das feras no Coop (os jogadores são o time 0).</summary>
        public const int TeamId = 1;

        public static bool Controls(Unit u) => u != null && u.ownerId == OwnerId;

        /// <summary>
        /// Predicado ÚNICO (2026-12-06) da IA esperta: fera da IA, com tier &gt; 0, viva e com espaço no round. Ocupada com o que veio do round anterior também planeja: o plano
        /// novo entra depois da fila, como o de um jogador (2026-12-27, Marcus: ela ficava parada o resto do round).
        /// Usado no host (AppendBeastPlans) e em toda máquina (marcar hostPlanned, pular BeastAI.Plan no ActionRoutine).
        /// Determinístico: só estado replicado.
        /// </summary>
        public static bool IsSmartPlanned(Unit u) =>
            Controls(u) && u.aiTier > 0 && !u.IsDead && (!u.IsBusy || u.carriedTicks > 0) && u.CanPlanThisRound;

        /// <summary>
        /// Preenche o plano de uma fera livre: Investir contra o hostil mais próximo, com fila
        /// curta (1 andada + 1 ataque) para reagir ao jogador a cada ponto de decisão.
        /// Usa o mesmo montador de intenções do jogador (IntentBuilder).
        /// </summary>
        public static void Plan(Unit self, List<Unit> units, GridManager grid, bool preview = false)
        {
            if (self == null || self.IsDead || grid == null) return;
            if (ArmyScenario.Running) { SoldierAI.Plan(self, units, grid, self.remainingAP); return; }
            var target = NearestHostile(self, units, self.anchor);
            if (target == null) { self.ResetPlan(); return; } // sem alvo: fila vira "Esperar"
            // O mais perto está no alto e a arma não o pega (2026-12-27): vai no mais perto que dá para alcançar. Só se não houver outro bate no que o sustenta.
            if (SoldierAI.Above(self, self.anchor, target, grid)) target = NearestHostile(self, units.FindAll(u => u != null && !u.IsDead && !SoldierAI.Above(self, self.anchor, u, grid)), self.anchor) ?? target;
            // 2026-11-29: o round é planejado inteiro de uma vez, então 1 andada por round deixava a fera
            // parada. Agora ela persegue com todas as andadas que cabem até o alcance e enche o resto de golpes
            // (o golpe planejado fora do alcance espera o alvo entrar, até o fim do round).
            // 2026-11-29: magias físicas (Pele de pedra/Escudo mágico pelo dano do round anterior, Salto/Fluxo
            // para fechar distância, Fúria antes do golpe). O dano registrado zera a cada plano.
            bool hitPhys = self.physDamageTaken > 0, hitMag = self.magicDamageTaken > 0;
            // Previsão (Visão arcana, só na máquina de quem a tem) NÃO consome o dano registrado: antes zerava
            // aqui e o plano real daquela máquina saía diferente das outras (DESYNC, playtest 2026-12-01).
            if (!preview) { self.physDamageTaken = 0; self.magicDamageTaken = 0; }
            IntentBuilder.BeastCharge(self, target, units, grid, hitPhys, hitMag);
        }

        private static int Gap(Vector2Int from, int fp, Unit target) =>
            GridManager.FootprintGap(from, fp, target.anchor, target.stats.Footprint);

        /// <summary>Hostil vivo mais próximo; empate pelo menor id de unidade.</summary>
        private static Unit NearestHostile(Unit self, List<Unit> units, Vector2Int from)
        {
            Unit best = null;
            int bestGap = int.MaxValue;
            uint bestId = uint.MaxValue;
            foreach (var u in units)
            {
                if (u == self || u.IsDead || !u.IsHostileTo(self)) continue;
                int g = Gap(from, self.stats.Footprint, u);
                uint id = UnitRegistry.GetId(u);
                if (g < bestGap || (g == bestGap && id < bestId)) { best = u; bestGap = g; bestId = id; }
            }
            return best;
        }

        // ------------------------------------------------------- TAMANHOS (teste 2026-11-13)
        // Pequena 1x1 (fraca, stats de hoje), Media 2x2 (~2x HP/dano), Grande 4x4 (~4x + alcance 2).
        // Rapidez (DEX/AGI) e IGUAL entre tamanhos: fera grande e forte, nao rapida.

        public enum BeastSize { Small, Medium, Large }

        /// <summary>Tamanho da fera n. <paramref name="index"/> na camada <paramref name="layer"/>:
        /// alterna com a camada (cada camada comeca num tamanho diferente, garantindo mistura).</summary>
        public static BeastSize SizeFor(int index, int layer) => (BeastSize)((index + layer) % 3);

        public static int FootprintOf(BeastSize s) => s == BeastSize.Small ? 3 : s == BeastSize.Medium ? 4 : 5;   // 2026-11-29: alinhado à tabela de tamanhos

        // ------------------------------------------------------- FERAS HÍBRIDAS (2026-12-06)
        // Toda fera do Coop é híbrida: atributos físicos E mentais (INT/WIS/Mana) e um grimório por papel e camada.
        // Tudo inteiro e determinístico: o preset vai no JSON (lockstep e reconexão), sem RNG.

        /// <summary>Atributos na ordem fixa dos vetores abaixo.</summary>
        private const int STR = 0, VIT = 1, DEX = 2, AGI = 3, INT = 4, WIS = 5;

        /// <summary>Divisão do orçamento por papel, em milésimos (soma 1000), ordem STR VIT DEX AGI INT WIS.
        /// Mentais servem para Mana/Cura/escudo, não para forçar dano mágico (decisão 2026-12-06).</summary>
        private static readonly int[][] RolePermille =
        {
            new[] { 167, 167, 167, 167, 166, 166 },   // None (não usado)
            new[] { 240, 260, 100, 140, 120, 140 },   // Bruto
            new[] { 100, 200, 120, 120, 220, 240 },   // Conjurador (INT um pouco menor que o design: menos dano INT)
            new[] {  80, 220, 100, 120, 200, 280 },   // Suporte
            new[] { 160, 160, 180, 240, 120, 140 },   // Escaramuçador
        };

        /// <summary>De quem a fera tira pontos para subir WIS até o piso de Mana (menos importantes primeiro).</summary>
        private static readonly int[][] RoleDonors =
        {
            new[] { DEX, AGI, STR },
            new[] { DEX, AGI, INT },   // Bruto
            new[] { STR, DEX, AGI },   // Conjurador
            new[] { STR, DEX, AGI },   // Suporte
            new[] { INT, VIT, STR },   // Escaramuçador
        };

        /// <summary>Desempate do resto (maior resto): atributos mais importantes do papel primeiro.</summary>
        private static readonly int[][] RolePriority =
        {
            new[] { STR, VIT, DEX, AGI, INT, WIS },
            new[] { VIT, STR, AGI, WIS, INT, DEX },   // Bruto
            new[] { WIS, INT, VIT, DEX, AGI, STR },   // Conjurador
            new[] { WIS, VIT, INT, AGI, DEX, STR },   // Suporte
            new[] { AGI, DEX, STR, VIT, WIS, INT },   // Escaramuçador
        };

        /// <summary>Grimório por papel e camada (índice 0 = camada 1 ... 3 = camada 4). Camada 5+ = catálogo inteiro.
        /// Pesos da decisão 2026-12-06: muitas físicas e preparos com incremento Compartilhar (Pele de pedra, Escudo
        /// mágico, Fúria, Esquiva perfeita), Bálsamo, e magias que ignoram defesa (Brasa/queimadura, Magma, Chama
        /// arcana, Maré mental); poucas magias de dano puro por INT. Todo papel tem física E elemental desde a camada 1.</summary>
        private static readonly string[][][] RoleGrimoire =
        {
            new[] { new string[0], new string[0], new string[0], new string[0] },   // None
            new[] {   // Bruto
                new[] { "StoneSkin", "Fury", "Leap", "MagicShield" },   // 2026-12-06: Bruto só físicas na camada 1
                new[] { "Magma", "Flow" },
                new[] { "Balm", "Curve" },
                new[] { "ArcaneFlame", "StoneShard" },
            },
            new[] {   // Conjurador
                new[] { "Ember", "ArcaneFlame", "MagicShield", "Curve" },
                new[] { "Magma", "MindTide" },
                new[] { "Explosion", "ArcaneSight", "Steam", "StoneSkin" },
                new[] { "WindStep", "Sandstorm", "Mud", "Gust" },
            },
            new[] {   // Suporte (sempre com Bálsamo: todo time de 3+ feras tem cura)
                new[] { "Balm", "StoneSkin", "MagicShield", "Ember" },
                new[] { "Flow", "MindTide" },
                new[] { "ArcaneSight", "Mud", "Magma" },
                new[] { "WindStep", "Rampart", "Steam" },
            },
            new[] {   // Escaramuçador
                new[] { "Flow", "Leap", "Fury", "Curve" },   // 2026-12-06: Escaramuçador só físicas na camada 1
                new[] { "StoneSkin", "WindStep" },
                new[] { "MagicShield", "ArcaneFlame" },
                new[] { "Gust", "Magma", "Balm" },
            },
        };

        /// <summary>Catálogo inteiro (camada 5+), em ordem fixa (não depende do asset de tuning).</summary>
        private static readonly string[] AllSpellIds =
        {
            "Fury", "Leap", "StoneSkin", "Curve", "MagicShield", "Flow",
            "Ember", "WaterJet", "StoneShard", "Gust", "ArcaneSight",
            "Explosion", "Balm", "Steam", "Magma", "Mud", "Sandstorm", "ArcaneFlame", "MindTide", "Rampart", "WindStep",
        };

        /// <summary>Camada a partir da qual a fera conhece o catálogo inteiro.</summary>
        public const int FullGrimoireLayer = 5;

        /// <summary>
        /// Papel da fera n. <paramref name="index"/>: 0 Bruto (linha de frente), 1 Conjurador, 2 Suporte, depois o ciclo
        /// Escaramuçador, Conjurador, Bruto, Suporte. Garante frente sempre e cura quando há 3+ feras.
        /// <paramref name="count"/>/<paramref name="layer"/> ficam na assinatura para ajustes futuros (hoje não mudam nada).
        /// </summary>
        public static BeastRole RoleFor(int index, int count, int layer)
        {
            if (index <= 0) return BeastRole.Brute;
            if (index == 1) return BeastRole.Caster;
            if (index == 2) return BeastRole.Support;
            switch ((index - 3) % 4)
            {
                case 0: return BeastRole.Skirmisher;
                case 1: return BeastRole.Caster;
                case 2: return BeastRole.Brute;
                default: return BeastRole.Support;
            }
        }

        /// <summary>Grimório de um papel na camada: união das tabelas até min(camada, 4); camada 5+ = catálogo inteiro.</summary>
        public static List<string> GrimoireFor(BeastRole role, int layer)
        {
            var list = new List<string>();
            if (layer >= FullGrimoireLayer)
            {
                list.AddRange(AllSpellIds);
                return list;
            }
            int r = Mathf.Clamp((int)role, 0, RoleGrimoire.Length - 1);
            int upTo = Mathf.Clamp(layer, 1, 4);
            for (int l = 0; l < upTo; l++)
                foreach (var id in RoleGrimoire[r][l])
                    if (!list.Contains(id)) list.Add(id);
            return list;
        }

        /// <summary>Mana máxima mínima de uma fera na camada (piso; a fera sobe WIS para chegar nele).</summary>
        public static int ManaFloorFor(int layer)
        {
            var T = Tuning.Get();
            int floor = T != null ? T.beastManaFloor : 6, per = T != null ? T.beastManaFloorPerLayer : 2;
            return floor + per * Mathf.Max(0, layer - 1);
        }

        /// <summary>Pontos de atributo da fera na camada (inteiro). Mínimo 8 = soma dos mínimos (1 por atributo, 2 em INT/WIS).</summary>
        public static int PointsFor(int layer, int attributeBudget)
        {
            var T = Tuning.Get();
            float frac = T != null ? T.beastBudgetFrac : 0.4f;
            float pts = Mathf.Max(6f, attributeBudget * (frac + 0.10f * (layer - 1)));
            return Mathf.Max(MinSum, Mathf.RoundToInt(pts));
        }

        private const int MinSum = 8;
        private static int MinOf(int attr) => attr == INT || attr == WIS ? 2 : 1;

        private static string RoleName(BeastRole r) =>
            r == BeastRole.Brute ? "Bruta" : r == BeastRole.Caster ? "Conjuradora" :
            r == BeastRole.Support ? "Suporte" : r == BeastRole.Skirmisher ? "Escaramuçadora" : "";

        private static string SizeWord(int fp) => fp <= 3 ? "Pequena" : fp == 4 ? "Média" : "Grande";

        /// <summary>Ficha de uma fera híbrida para a camada/grupo dados (GDD-015 §3.3 + tamanhos + papéis 2026-12-06).</summary>
        /// <param name="count">Total de feras da camada (para o papel; 0 = desconhecido).</param>
        public static CharacterPreset BuildPreset(int index, int layer, int attributeBudget,
                                                  BeastSize? size = null, int footprintOverride = 0, int count = 0, BeastRole role = BeastRole.None)
        {
            var sz = size ?? BeastSize.Medium;
            int fp = footprintOverride > 0 ? footprintOverride : FootprintOf(sz);
            var T = Tuning.Get();
            if (role == BeastRole.None) role = RoleFor(index, count, layer);
            int r = (int)role;
            int pts = PointsFor(layer, attributeBudget);
            int[] a = SplitPoints(pts, RolePermille[r], RolePriority[r]);

            // Mínimos: 1 por atributo, 2 em INT/WIS. Quem paga é o atributo com mais folga (desempate: menos importante).
            for (int k = 0; k < 6; k++)
                while (a[k] < MinOf(k))
                {
                    int d = MostSlack(a, RolePriority[r], null);
                    if (d < 0) break;
                    a[d]--; a[k]++;
                }

            // Tetos do editor (attributeMax/agiMax). O que sobra vai para quem ainda cabe, na ordem do papel.
            int attrMax = T != null ? T.attributeMax : 20;
            int agiMax = Mathf.Min(attrMax, T != null ? T.agiMax : 20);
            int over = 0;
            for (int k = 0; k < 6; k++)
            {
                int cap = k == AGI ? agiMax : attrMax;
                if (a[k] > cap) { over += a[k] - cap; a[k] = cap; }
            }
            foreach (int k in RolePriority[r])
            {
                int cap = k == AGI ? agiMax : attrMax;
                int add = Mathf.Min(over, cap - a[k]);
                if (add > 0) { a[k] += add; over -= add; }
            }

            // Fera Grande (1 Mana por WIS) ganha WIS extra por cima do orçamento.
            if (fp >= 5) a[WIS] = Mathf.Min(attrMax, a[WIS] + (T != null ? T.beastExtraWisLarge : 2));

            // Piso de Mana: sobe WIS tirando dos atributos menos importantes do papel, até 30% dos pontos.
            int target = ManaFloorFor(layer);
            int allowance = pts * 300 / 1000;
            while (MaxManaOf(a[WIS], fp) < target && allowance > 0 && a[WIS] < attrMax)
            {
                int d = MostSlack(a, RolePriority[r], RoleDonors[r]);
                if (d < 0) d = MostSlack(a, RolePriority[r], null);
                if (d < 0) break;
                a[d]--; a[WIS]++; allowance--;
            }
            // Ainda curta (orçamento pequeno com tudo no mínimo): até beastExtraWisLarge de WIS por cima do orçamento.
            // A Grande (1 Mana por WIS) pode seguir abaixo do piso nas camadas fundas: melhor esforço, sem WIS sem fim
            // (WIS também é defesa mágica).
            int topUp = T != null ? T.beastExtraWisLarge : 2;
            while (MaxManaOf(a[WIS], fp) < target && topUp > 0 && a[WIS] < attrMax) { a[WIS]++; topUp--; }

            // Multiplicador de FORÇA por tamanho (tuning beastSizeMul; padrão 1/1/1 = sem efeito).
            var m3 = T != null ? T.beastSizeMul : Vector3.one;
            float mul = sz == BeastSize.Small ? m3.x : sz == BeastSize.Medium ? m3.y : m3.z;
            if (!Mathf.Approximately(mul, 1f))
            {
                a[STR] = Mathf.Clamp(Mathf.RoundToInt(a[STR] * mul), 1, attrMax);
                a[VIT] = Mathf.Clamp(Mathf.RoundToInt(a[VIT] * mul), 1, attrMax);
            }

            return new CharacterPreset
            {
                presetName = $"Fera {RoleName(role)} {SizeWord(fp)} {index + 1}",
                spritePath = "",
                weaponId = sz == BeastSize.Large ? "ClawsLarge" : "Claws",   // garras de verdade (WeaponCatalog.BeastClaws); sem arma de conjuração
                stats = new UnitStatBlock
                {
                    STR = a[STR], VIT = a[VIT], DEX = a[DEX], AGI = a[AGI], INT = a[INT], WIS = a[WIS],
                    Footprint = fp, AttackRange = 1,   // alcance real vem da garra + reach do tamanho (WeaponDef.ApplyTo)
                },
                grimoire = GrimoireFor(role, layer),
                aiTier = Mathf.Clamp(layer, 1, 5),
                aiRole = r,
            };
        }

        /// <summary>Camada da descida em que um herói pronto aparece como inimigo (roll: sorteio do host, 0..coopRivalOneIn-1).</summary>
        public static bool RivalAppears(int layer, int roll)
        {
            var T = Tuning.Get();
            return T.coopRivalOneIn > 0 && layer >= T.coopRivalFromLayer && roll == 0;
        }

        /// <summary>
        /// Herói pronto (QuickBuilds) como inimigo da descida: mesmo equipamento e aparência do herói, com os pontos
        /// de uma fera da camada divididos na proporção dele. Joga com a IA das feras.
        /// </summary>
        public static CharacterPreset BuildRivalPreset(QuickBuilds.Build build, int layer, int attributeBudget)
        {
            var c = build.Create();
            var role = build.INT >= 5 ? BeastRole.Caster
                     : build.INT >= 3 && build.WIS >= 4 ? BeastRole.Support
                     : build.VIT >= 4 ? BeastRole.Brute : BeastRole.Skirmisher;
            var own = new[] { build.STR, build.VIT, build.DEX, build.AGI, build.INT, build.WIS };
            int total = 0; foreach (int v in own) total += v;
            int pts = Mathf.Max(6, PointsFor(layer, attributeBudget));
            var a = new int[6];
            for (int k = 0; k < 6; k++) a[k] = Mathf.Clamp(Mathf.RoundToInt(own[k] * pts / (float)total), 1, Tuning.Get().attributeMax);
            c.stats.STR = a[0]; c.stats.VIT = a[1]; c.stats.DEX = a[2]; c.stats.AGI = a[3]; c.stats.INT = a[4]; c.stats.WIS = a[5];
            c.presetName = "Rival " + build.Name;
            c.grimoire = GrimoireFor(role, layer);
            c.aiTier = Mathf.Clamp(layer, 1, 5);
            c.aiRole = (int)role;
            return c;
        }

        /// <summary>Maior resto: base = pts·‰/1000 e as unidades que faltam vão para os maiores restos
        /// (desempate pela prioridade do papel). A soma dá exatamente <paramref name="pts"/>.</summary>
        private static int[] SplitPoints(int pts, int[] permille, int[] priority)
        {
            var a = new int[6];
            var rem = new int[6];
            int sum = 0;
            for (int k = 0; k < 6; k++)
            {
                a[k] = pts * permille[k] / 1000;
                rem[k] = pts * permille[k] % 1000;
                sum += a[k];
            }
            int left = pts - sum;
            var used = new bool[6];
            while (left > 0)
            {
                int best = -1;
                foreach (int k in priority)
                    if (!used[k] && (best < 0 || rem[k] > rem[best])) best = k;
                if (best < 0) { for (int k = 0; k < 6; k++) used[k] = false; continue; }
                used[best] = true; a[best]++; left--;
            }
            return a;
        }

        /// <summary>Atributo com mais folga acima do mínimo (entre <paramref name="among"/>, ou todos se nulo; nunca WIS).
        /// Empate: o MENOS importante do papel. −1 se ninguém tem folga.</summary>
        private static int MostSlack(int[] a, int[] priority, int[] among)
        {
            int best = -1, bestSlack = 0;
            for (int i = priority.Length - 1; i >= 0; i--)
            {
                int k = priority[i];
                if (k == WIS) continue;
                if (among != null && System.Array.IndexOf(among, k) < 0) continue;
                int slack = a[k] - MinOf(k);
                if (slack > bestSlack) { best = k; bestSlack = slack; }
            }
            return best;
        }

        private static int MaxManaOf(int wis, int fp) => new AttributeStats { WIS = wis, Footprint = fp }.MaxMana;
    }
}
