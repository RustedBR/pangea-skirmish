using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>As plantas de batalha (2026-12-24). O número vai no mapa e na rede: não reordenar.</summary>
    public enum PlanKind { None = 0, Clearing = 1, TwoBanks = 2, Gate = 3, ThreeTrails = 4, Islands = 5, Wheel = 6, Den = 7 }

    /// <summary>
    /// Gerador por planta (2026-12-24, Marcus: "repensar o map generation"). Em vez de sortear parede e objeto em todo lugar, sorteia uma
    /// PLANTA e a veste com a floresta: entradas dos times → clareiras e trilhas → relevo → cenas de cobertura → mata.
    ///
    /// Regras de toda planta: alto no fundo e baixo na frente (a copa não tapa a luta); relevo e cobertura principal espelhados entre os
    /// lados; abrigo a no máximo <see cref="ShelterReach"/> casas de qualquer ponto aberto; penhasco e parede em blocos 3×3 do grid.
    ///
    /// Coordenadas da planta: u = direita e v = frente da TELA, em casas, a partir do centro. Tudo sai de (semente, planta, times): sem
    /// seno/cosseno em tempo de jogo e sem System.Random, para o mapa ser igual em todos os clientes (lockstep).
    /// Fora do mapa inicial, <see cref="FillStrip"/> continua a mesma floresta pela coordenada global.
    /// </summary>
    public static class BattlePlan
    {
        private const int Low = ForestGenerator.LowLevel, Plain = ForestGenerator.PlainLevel, High = ForestGenerator.HighLevel, Mesa = ForestGenerator.MesaLevel;
        private const float R2 = 1.41421356f;
        public const int ShelterReach = 14;
        /// <summary>Lado do retângulo de uma entrada: cabem quatro personagens 4×4.</summary>
        public const int EntrySide = 11;
        /// <summary>Lado dos mapas (2026-12-24, Marcus: "bem grandes, podemos reduzir um pouco"; eram 90 e 108).</summary>
        public const int DefaultSize = 72, BigSize = 90;
        /// <summary>As plantas são escritas para 90 casas; num mapa menor, <see cref="Fit(float,int)"/> tira a faixa entre o miolo e as entradas.</summary>
        private const int DrawnSize = 90, Core = 15;

        /// <summary>Coordenada da planta (90) → do mapa de lado <paramref name="n"/>. O miolo (15 casas) e as medidas de vão, porta e parede não mudam.</summary>
        public static float Fit(float x, int n)
        {
            float cut = Mathf.Max(0, (DrawnSize - n) / 2), a = Mathf.Abs(x);
            return a <= Core ? x : Mathf.Sign(x) * Mathf.Max(Core, a - cut);
        }

        /// <summary>O mesmo para a primeira (<paramref name="start"/>) ou a última casa de um trecho.</summary>
        public static int FitCell(int x, int n, bool start)
        {
            if (x < 0) return -1 - FitCell(-1 - x, n, !start);
            int cut = Mathf.Max(0, (DrawnSize - n) / 2);
            return x < Core ? x : x >= Core + cut ? x - cut : start ? Core : Core - 1;
        }

        public static readonly PlanKind[] TeamPlans = { PlanKind.Clearing, PlanKind.TwoBanks, PlanKind.Gate, PlanKind.ThreeTrails, PlanKind.Islands };
        public static readonly PlanKind[] CoopPlans = { PlanKind.Den, PlanKind.Clearing, PlanKind.Islands, PlanKind.ThreeTrails, PlanKind.TwoBanks, PlanKind.Gate };

        public static string Name(PlanKind k) => k switch
        {
            PlanKind.Clearing => "Clareira do Marco", PlanKind.TwoBanks => "Duas Margens", PlanKind.Gate => "Portão", PlanKind.ThreeTrails => "Três Trilhas",
            PlanKind.Islands => "Ilhas de Cobertura", PlanKind.Wheel => "Roda", PlanKind.Den => "Covil", _ => "Floresta",
        };

        /// <summary>A planta de uma partida: sorteada pela semente entre as que servem ao modo.</summary>
        public static PlanKind Pick(int seed, bool freeForAll, bool coop)
        {
            if (freeForAll) return PlanKind.Wheel;
            var l = coop ? CoopPlans : TeamPlans;
            return l[(int)(ForestGenerator.Hash(seed + 40487, 3, 11) % (uint)l.Length)];
        }

        /// <summary>Semente do mapa de uma camada da descida (a camada 1 é a da sala).</summary>
        public static int LayerSeed(string roomCode, int layer) => ForestGenerator.SeedFor("pangea-mapa:" + roomCode + (layer > 1 ? ":" + layer : ""));

        /// <summary>Planta de cada camada do cooperativo (2026-12-24): sorteada de novo a cada descida, nunca a mesma duas vezes seguidas.</summary>
        public static PlanKind PickLayer(string roomCode, int layer)
        {
            var kind = PlanKind.None;
            for (int l = 1; l <= layer; l++)
            {
                int i = Array.IndexOf(CoopPlans, Pick(LayerSeed(roomCode, l), false, true));
                kind = CoopPlans[i] != kind ? CoopPlans[i] : CoopPlans[(i + 1) % CoopPlans.Length];
            }
            return kind;
        }

        /// <summary>Qualquer das sete plantas (Sandbox, sem time nem modo).</summary>
        public static PlanKind PickAny(int seed) => (PlanKind)(1 + (int)(ForestGenerator.Hash(seed + 40487, 5, 13) % 7u));

        /// <summary>Lado do mapa: a Roda com mais de 4 times precisa de mais espaço.</summary>
        public static int SizeFor(PlanKind k, int teams) => k == PlanKind.Wheel && teams > 4 ? BigSize : DefaultSize;

        /// <summary>Mapa inteiro. <paramref name="teams"/> só vale para a Roda (3 a 8); <paramref name="army"/> = acampamentos largos, para exércitos.</summary>
        public static MapData Generate(PlanKind kind, int seed, int size = 0, int teams = 2, bool army = false)
        {
            teams = Mathf.Clamp(teams, 3, 8);
            if (size <= 0) size = SizeFor(kind, teams);
            var d = new Draft(kind, seed, size);
            switch (kind)
            {
                case PlanKind.TwoBanks: TwoBanks(d); break;
                case PlanKind.Gate: Gate(d); break;
                case PlanKind.ThreeTrails: ThreeTrails(d); break;
                case PlanKind.Islands: Islands(d); break;
                case PlanKind.Wheel: Wheel(d, teams, army); break;
                case PlanKind.Den: Den(d); break;
                default: Clearing(d); break;
            }
            d.Finish();
            return d.Map;
        }

        // ================================================================= as sete plantas

        /// <summary>Luta no meio, árvore oca no fundo. Fundo alto (arco), frente baixa e escondida.</summary>
        private static void Clearing(Draft d)
        {
            d.Disc(0, 4, 20, 17, Plain);
            SideEntries(d);
            d.TrailPair(10, (-44, 2), (-31, 7), (-17, 5));
            d.TrailPair(7, (-42, -2), (-30, -16), (-19, -27), (0, -32));
            d.TrailPair(7, (-42, 6), (-28, 23), (-12, 33), (0, 35));
            d.Block(-45, -45, -13, -13, High); d.Block(18, 18, 44, 44, Low);
            d.Relief();
            d.Landmark(0, -15);
            d.Pair("roots", 8, -14, 0); d.Pair("quarry", 13, -5, 0); d.Pair("fallen", 14, 12, 1); d.Scene("stump", 0, 12, 0);
            d.Pair("rock", 28, 1, 0); d.Pair("roots", 33, -4, 1); d.Scene("log", 0, -28, 0); d.Pair("rock", 12, -31, 0); d.Pair("stump", 4, 35, 0);
        }

        /// <summary>Leito seco no meio: segura o passo, não o tiro. Vau aberto no centro e duas passagens trancadas por tronco.</summary>
        private static void TwoBanks(Draft d)
        {
            d.Trail(15, false, G(-34, -15), G(34, -15)); d.Trail(15, false, G(-34, 15), G(34, 15));
            var c = G(1, 36); d.Camp(c.u, c.v, 10, 10); d.Camp(-c.u, -c.v, 10, 10);
            d.EntriesPair(G(0, 38), G(-22, 38), G(24, 38));
            d.TrailPair(7, G(-22, 38), G(-20, 28)); d.TrailPair(7, G(24, 38), G(22, 27));
            d.TrailPair(10, G(0, 36), G(4, 20), G(0, 0));
            d.TrailPair(7, G(-2, 34), G(-20, 28), G(-29, 14), G(-28, 0), G(-24, -16));
            d.TrailPair(7, G(3, 34), G(22, 27), G(29, 14), G(28, 0), G(24, -16));
            d.Keep(-45, -14, 44, 13);
            d.BedRect(-32, -6, 31, 5);
            d.Relief(low: 0.16f);
            // vau no centro: desce e sobe de um em um
            d.Carve(-7, -9, 6, 8, (x, y) => Mathf.Clamp((Mathf.Max(-y - 1, y) - 1) / 2, 0, 3));
            d.Carve(-32, -7, -25, 6, (x, y) => Plain); d.Carve(24, -7, 31, 6, (x, y) => Plain);
            d.WallRect(-45, -3, -33, 2); d.WallRect(32, -3, 44, 2);
            d.Commit();
            d.Lock(-32, -2, 0); d.Lock(24, -1, 0);
            d.Scene("rock", G(-16, 0), 0); d.Scene("rock", G(16, 0), 1);
            d.Pair("quarry", G(-10, 14), 0); d.Pair("fallen", G(12, 13), 0); d.Pair("rock", G(-20, 12), 1); d.Pair("roots", G(21, 13), 0);
            d.Pair("log", G(-15, 23), 0); d.Pair("stump", G(9, 25), 0); d.Pair("rock", G(18, 22), 0);
            d.Put("HollowTree", -40, -19, 0); d.Put("HollowTree", 35, 14, 2);
        }

        /// <summary>Parede em Z: portão aberto no centro, dois atalhos trancados por tronco e dois vãos de espremer. A parede quebra.</summary>
        private static void Gate(Draft d)
        {
            d.Trail(25, false, G(-15, 8), G(-8, 6)); d.Trail(25, false, G(15, -8), G(8, -6));
            d.Camp(-44, 1, 11, 9); d.Camp(44, -1, 11, 9);
            d.EntriesPair((-55, 1), G(-38, 8), G(-10, 38));
            d.TrailPair(7, G(-38, 8), G(-30, 8)); d.TrailPair(7, G(-10, 38), G(-12, 32));
            d.TrailPair(9, G(-31, 31), G(-14, 12), G(0, 0));
            d.TrailPair(7, G(-31, 29), G(-32, 10), G(-26, -11), G(-22, -22), G(-4, -28));
            d.TrailPair(7, G(-29, 31), G(-12, 32), G(10, 28));
            d.TrailPair(5, G(-14, 6), G(-10, -11), G(-8, -22));
            d.Keep(-45, -18, 7, -1); d.Keep(-8, 0, 44, 17); d.Keep(-6, -12, 5, 11);
            d.Relief(low: 0.20f);
            d.WallRect(-45, -12, -30, -10); d.WallRect(-23, -12, -13, -10); d.WallRect(-9, -12, 2, -10); d.WallRect(0, -9, 2, -5);
            d.WallRect(29, 9, 44, 11); d.WallRect(12, 9, 22, 11); d.WallRect(-3, 9, 8, 11); d.WallRect(-3, 4, -1, 8);
            d.Commit();
            d.Lock(-30, -9, 0); d.Lock(22, 6, 0);
            d.Pair("rock", G(-7, -3), 0); d.Pair("quarry", G(-9, 10), 1); d.Pair("fallen", G(-19, 3), 1); d.Pair("roots", G(-14, 18), 0);
            d.Pair("rock", G(-24, 13), 0); d.Pair("log", G(-20, 23), 0); d.Pair("rock", G(4, 20), 0); d.Pair("stump", G(-3, 29), 0);
            d.Put("HollowTree", -40, -23, 0); d.Put("HollowTree", 35, 18, 2);
        }

        /// <summary>Trilha alta (arcos), do meio (direta, com o marco) e baixa (escondida), ligadas entre si.</summary>
        private static void ThreeTrails(Draft d)
        {
            var a = G(-36, 0); var b = G(36, 0);
            d.Camp(a.u, a.v, 10, 10); d.Camp(b.u, b.v, 10, 10); d.Disc(0, 0, 13, 13, Plain);
            d.EntriesPair(G(-38, 0), G(-38, -22), G(-38, 22));
            d.TrailPair(7, G(-38, -22), G(-34, -22)); d.TrailPair(7, G(-38, 22), G(-34, 20));
            d.Trail(12, true, G(-36, 0), G(36, 0));
            d.TrailPair(10, G(-35, -6), G(-34, -22), G(-24, -28), G(0, -29));
            d.TrailPair(8, G(-35, 6), G(-34, 20), G(-24, 26), G(0, 27));
            d.TrailPair(6, G(-14, -2), G(-14, -26)); d.TrailPair(6, G(-14, 2), G(-14, 25)); d.Trail(6, true, G(0, 3), G(0, 26));
            d.Block(-45, -14, 44, 14, Plain); d.Block(-27, -45, 26, -19, High); d.Block(-27, 18, 26, 35, Low);
            d.Relief();
            d.Put("HollowTree", -3, -5, 0);
            d.Pair("roots", G(7, -5), 0); d.Pair("fallen", G(10, 6), 1); d.Pair("quarry", G(21, -3), 0); d.Pair("rock", G(24, 5), 0);
            d.Lock(-4, 8, 0);
            d.Pair("log", G(7, -24), 0); d.Scene("roots", G(0, -31), 0); d.Pair("rock", G(19, -30), 0); d.Pair("rock", G(5, 27), 0); d.Pair("stump", G(18, 24), 0);
        }

        /// <summary>Campo aberto cheio de abrigos, com um ponto alto de cada lado. Avança quem pula de abrigo em abrigo.</summary>
        private static void Islands(Draft d)
        {
            d.Disc(0, 1, 40, 31, Plain, wobble: 4f);
            SideEntries(d);
            d.Trail(12, false, (-46, 0), (46, 0));
            d.Block(-33, -3, -25, 5, High); d.Block(-3, -33, 5, -25, High);
            d.Relief();
            d.Carve(-33, -3, -25, 5, (x, y) => High); d.Carve(-3, -33, 5, -25, (x, y) => High);
            for (int k = 0; k < 3; k++) { int h = High - 1 - k; d.Carve(-31, 6 + k, -27, 6 + k, (x, y) => h); d.Carve(6 + k, -31, 6 + k, -27, (x, y) => h); }
            d.Commit();
            d.Landmark(0, -15); d.Scene("roots", 0, -8, 1);
            d.Pair("quarry", 13, -21, 0); d.Pair("fallen", 14, -3, 1); d.Pair("quarry", 9, 9, 2); d.Pair("log", 22, 10, 0); d.Pair("rock", 28, -7, 1);
            d.Pair("roots", 17, 22, 0); d.Pair("stump", 33, 3, 0); d.Pair("rock", 31, 16, 0); d.Pair("roots", 5, 24, 1);
        }

        // Direções da Roda ×1000 (tabela, para não depender de seno/cosseno do aparelho): time i e o meio do caminho até o vizinho i+1.
        private static readonly int[][] Spokes =
        {
            new[] { 0, 1000, -866, -500, 866, -500 }, new[] { 0, 1000, -1000, 0, 0, -1000, 1000, 0 },
            new[] { 0, 1000, -951, 309, -588, -809, 588, -809, 951, 309 }, new[] { 0, 1000, -866, 500, -866, -500, 0, -1000, 866, -500, 866, 500 },
            new[] { 0, 1000, -782, 623, -975, -223, -434, -901, 434, -901, 975, -223, 782, 623 },
            new[] { 0, 1000, -707, 707, -1000, 0, -707, -707, 0, -1000, 707, -707, 1000, 0, 707, 707 },
        };
        /// <summary>Ordem em que os times ocupam os raios: com menos jogadores que vagas, eles ficam longe um do outro.</summary>
        private static readonly int[][] Seats =
        {
            new[] { 0, 1, 2 }, new[] { 0, 2, 1, 3 }, new[] { 0, 2, 4, 1, 3 }, new[] { 0, 3, 1, 4, 2, 5 }, new[] { 0, 3, 5, 1, 4, 6, 2 }, new[] { 0, 4, 2, 6, 1, 5, 3, 7 },
        };

        /// <summary>Todos contra todos: cada time entra pela borda, um caminho para o centro e um para cada vizinho.</summary>
        private static void Wheel(Draft d, int n, bool army)
        {
            float half = d.N * 0.5f, core = army ? 18f : n > 4 ? 14f : 12f;
            float cw = army ? 18f : 8f, ch = army ? 13f : 7f, wide = army ? 11f : 8f;
            d.Disc(0, 0, core, core, Plain);
            var dir = Spokes[n - 3]; var seat = Seats[n - 3];
            var pos = new (float u, float v)[n]; var rad = new float[n];
            for (int i = 0; i < n; i++)
            {
                float cu = dir[2 * i] / 1000f, cv = dir[2 * i + 1] / 1000f;
                float edge = half / Mathf.Max(Mathf.Abs(cu + cv), Mathf.Abs(cv - cu)) * R2;   // até a borda do quadrado, nesta direção
                rad[i] = Mathf.Min(half * 1.06f, edge - Mathf.Max(cw, ch) - (army ? 0f : 1f));
                pos[i] = (cu * rad[i], cv * rad[i]);
                d.Camp(pos[i].u, pos[i].v, cw, ch);
            }
            for (int s = 0; s < n; s++) { int i = seat[s]; if (army) d.Army(s, pos[i], cw, ch); else d.Entries(s, pos[i]); }
            var walls = new List<((float u, float v) a, (float u, float v) b)>();
            for (int i = 0; i < n; i++)
            {
                var p = pos[i]; var q = pos[(i + 1) % n];
                float cu = dir[2 * i] / 1000f, cv = dir[2 * i + 1] / 1000f, r = rad[i];
                d.Trail(wide, true, p, (r * 0.6f * (cu - 0.18f * cv), r * 0.6f * (cv + 0.18f * cu)), (core * 0.7f * cu, core * 0.7f * cv));   // raio com uma curva
                float mu = (dir[2 * i] + dir[2 * ((i + 1) % n)]) / 2000f, mv = (dir[2 * i + 1] + dir[2 * ((i + 1) % n) + 1]) / 2000f, ml = Mathf.Sqrt(mu * mu + mv * mv);
                mu /= ml; mv /= ml; float mr = (r + rad[(i + 1) % n]) * 0.5f;
                d.Trail(army ? 9f : 6.5f, true, p, (mr * 0.72f * mu, mr * 0.72f * mv), q);
                walls.Add(((mr * 0.42f * mu, mr * 0.42f * mv), (mr * 0.58f * mu, mr * 0.58f * mv)));
                walls.Add(((mr * 0.86f * mu, mr * 0.86f * mv), (mr * 1.25f * mu, mr * 1.25f * mv)));
            }
            d.Relief(low: 0.24f);
            foreach (var w in walls) d.Ridge(w.a, w.b);
            d.Commit();
            d.Landmark(0, -3);
            string[] ring = { "quarry", "fallen", "rock", "log" }, way = { "rock", "log", "quarry" };
            for (int i = 0; i < n; i++)
            {
                float cu = dir[2 * i] / 1000f, cv = dir[2 * i + 1] / 1000f, r = rad[i], k = core * 0.75f;
                d.Scene(ring[i % 4], k * (0.73f * cu - 0.68f * cv), k * (0.73f * cv + 0.68f * cu), i);
                d.Scene(way[i % 3], r * 0.55f * (cu - 0.3f * cv), r * 0.55f * (cv + 0.3f * cu), i);
                d.Scene("roots", (r - cw) * (cu + 0.16f * cv), (r - cw) * (cv - 0.16f * cu), i + 1);
            }
        }

        /// <summary>Cooperativo: o grupo entra pela frente; três tocas de monstros, a maior no fundo, ao pé da árvore oca.</summary>
        private static void Den(Draft d)
        {
            d.Camp(0, 46, 11, 8); d.Disc(0, -22, 17, 14, Plain); d.Disc(-29, 7, 9, 8, Plain); d.Disc(29, 1, 9, 8, High); d.Disc(-3, 17, 10, 8, Plain);
            d.Entries(0, (0, 53), (-18, 38), (18, 38));
            d.Trail(7, true, (-18, 38), (-9, 32)); d.Trail(7, true, (18, 38), (4, 40));
            d.Trail(9, true, (0, 46), (-9, 32), (-3, 17), (8, 4), (0, -14));
            d.Trail(6.5f, true, (-3, 17), (-18, 10), (-29, 7), (-24, -10), (-12, -20));
            d.Trail(6.5f, true, (6, 6), (18, 4), (29, 1), (24, -13), (12, -21));
            d.Entries(1, (0, -23), (-29, 7), (29, 1));
            d.Relief();
            d.Landmark(0, -36);
            d.Scene("quarry", -12, -17, 0); d.Scene("fallen", 13, -14, 1); d.Scene("log", -10, 19, 1); d.Scene("rock", 5, 21, 0); d.Scene("stump", 7, 34, 0);
            d.Scene("rock", 21, 12, 1); d.Scene("rock", -20, 17, 0);
        }

        /// <summary>Entradas das plantas com um time à esquerda e outro à direita da tela: ponta, fundo e frente.</summary>
        private static void SideEntries(Draft d)
        {
            d.Camp(-44, 2, 11, 9); d.Camp(44, 2, 11, 9);
            d.EntriesPair((-54, 1), (-37, -18), (-37, 19));
            d.TrailPair(7, (-37, -18), (-30, -16)); d.TrailPair(7, (-37, 19), (-28, 23));
        }

        /// <summary>Célula do grid (global) em coordenada de tela.</summary>
        private static (float u, float v) G(float x, float y) => ((x - y) / R2, (x + y) / R2);

        // ================================================================= cenas de objetos (casas a partir do centro da cena)

        private static readonly Dictionary<string, (string id, float x, float y, int rot)[]> Scenes = new Dictionary<string, (string, float, float, int)[]>
        {
            ["fallen"] = new[] { ("FallenLog", 2f, 0f, 0), ("Stump", -6.5f, 0f, 0), ("SmallRock", 4f, -4f, 1), ("Fern", -2.5f, 3f, 0), ("Fern", 7.5f, 2.5f, 1), ("Fern", 0f, -3.5f, 2) },
            ["quarry"] = new[] { ("MossBoulder", -2f, -1f, 0), ("MossRock", 3f, 1.5f, 1), ("SmallRock", -1f, 4f, 2), ("Fern", -5.5f, 1f, 0), ("Fern", 2.5f, -2.5f, 1), ("Fern", 2.5f, 5f, 3) },
            ["rock"] = new[] { ("MossRock", 0f, 0f, 0), ("Fern", 3f, 1f, 0), ("SmallRock", -3.5f, 1f, 1), ("Fern", 0f, -3f, 2) },
            ["log"] = new[] { ("FallenLog", 0f, 0f, 0), ("Fern", -5.5f, 1f, 0), ("Fern", 2f, 3f, 1), ("Fern", 5.5f, -1f, 2) },
            ["roots"] = new[] { ("EdgeRoots", 0f, -1f, 0), ("SmallRock", 2.5f, 2.5f, 0), ("Fern", -2f, 2f, 1), ("Fern", 5f, -1f, 2) },
            ["stump"] = new[] { ("Stump", 0f, 0f, 0), ("Fern", 3.5f, 1f, 0), ("Fern", -1f, 3.5f, 1), ("SmallRock", -3.5f, -1f, 2) },
        };

        // ================================================================= relevo fora da planta (e nas faixas da expansão)

        /// <summary>Espelho da planta: 'lr' troca x por y, 'x' troca x por −x−1, 'rot' é meia volta.</summary>
        private static (int x, int y) Mirror(PlanKind k, int gx, int gy)
        {
            switch (k)
            {
                case PlanKind.TwoBanks: case PlanKind.Gate: return gx < gy || (gx == gy && gx < 0) ? (-gx - 1, -gy - 1) : (gx, gy);
                case PlanKind.ThreeTrails: return gx < 0 ? (-gx - 1, gy) : (gx, gy);
                case PlanKind.Clearing: case PlanKind.Islands: return gx < gy ? (gy, gx) : (gx, gy);
                default: return (gx, gy);
            }
        }

        /// <summary>Patamar da mata em blocos 3×3 do grid (penhasco reto), igual dos dois lados da planta.</summary>
        private static int WildLevel(PlanKind k, int seed, int gx, int gy, float low, float high = 0.70f, float mesa = 0.84f)
        {
            var (mx, my) = Mirror(k, gx, gy);
            int bx = ForestGenerator.FloorDiv(mx, 3) * 3 + 1, by = ForestGenerator.FloorDiv(my, 3) * 3 + 1;
            float n = 0.65f * ForestGenerator.ValueNoise(seed, bx, by, 26) + 0.35f * ForestGenerator.ValueNoise(seed + 977, bx, by, 11);
            return n < low ? Low : n > mesa ? Mesa : n > high ? High : Plain;
        }

        private static string Moss(int seed, int gx, int gy) => ForestGenerator.ValueNoise(seed + 53, gx, gy, 9) > 0.72f ? "forest_mossdirt" : "forest_moss";

        /// <summary>
        /// Faixa nova da expansão, em coordenada global: a mesma mata, sem planta. Nos corredores do gerador antigo o relevo vira rampa, então
        /// sempre há por onde passar.
        /// </summary>
        public static void FillStrip(MapData map, PlanKind kind, int seed, Vector2Int origin, RectInt r)
        {
            int n = map.width * map.height;
            if (map.rampCells == null || map.rampCells.Length != n) map.rampCells = new bool[n];
            if (map.wallCells == null || map.wallCells.Length != n) map.wallCells = new bool[n];
            for (int x = r.xMin; x < r.xMax; x++)
                for (int y = r.yMin; y < r.yMax; y++)
                {
                    int gx = x + origin.x, gy = y + origin.y, f = map.Flat(x, y), h;
                    if (ForestGenerator.InCorridor(gx, gy))
                    {
                        int sum = 0;
                        for (int dx = -4; dx <= 4; dx++) for (int dy = -4; dy <= 4; dy++) sum += WildLevel(kind, seed, gx + dx, gy + dy, 0.24f);
                        h = Mathf.RoundToInt(sum / 81f);
                    }
                    else h = WildLevel(kind, seed, gx, gy, 0.24f);
                    map.heights[f] = h; map.voidCells[f] = false; map.wallCells[f] = false;
                    map.terrainNames[f] = Moss(seed, gx, gy);
                    if (map.objectNames != null) map.objectNames[f] = "";
                }
            ForestGenerator.ComputeRamps(map, r.xMin - 1, r.yMin - 1, r.xMax + 1, r.yMax + 1);
        }

        /// <summary>Mata da faixa nova: só objetos inteiros dentro dela.</summary>
        public static void PlantStrip(MapData map, int seed, Vector2Int origin, RectInt r)
        {
            if (map.props == null) map.props = new List<PropPlacement>();
            var plot = new ForestGenerator.Plot(map, origin, r);
            Woods(plot, null, seed);
            Ferns(plot, null, seed);
        }

        // ================================================================= mata

        /// <summary>Sorteio inteiro e repetível: um por canto da grade global, para a mata não depender da ordem.</summary>
        private struct Dice
        {
            private readonly int _seed, _x, _y; private int _n;
            public Dice(int seed, int x, int y) { _seed = seed; _x = x; _y = y; _n = 0; }
            public int Next(int max) => (int)(ForestGenerator.Hash(_seed + 7919 * ++_n, _x, _y) % (uint)max);
        }

        private const int TreeStep = 7, LitterStep = 9, FernStep = 5;
        private static readonly string[] LowThings = { "Stump", "EdgeRoots", "MossRock", "SmallRock", "FallenLog" };
        private static readonly string[] Litter = { "FallenLog", "MossRock", "MossBoulder", "Stump", "SmallRock", "MossRock" };

        /// <summary>Árvores, raízes, pedras e samambaias no que sobrou. Com <paramref name="d"/>, respeita o que é aberto e não planta árvore que tape a luta.</summary>
        private static void Woods(ForestGenerator.Plot plot, Draft d, int seed)
        {
            var a = plot.GlobalArea; int first = plot.Map.props.Count;
            for (int lx = ForestGenerator.FloorDiv(a.xMin, TreeStep); lx <= ForestGenerator.FloorDiv(a.xMax, TreeStep); lx++)
                for (int ly = ForestGenerator.FloorDiv(a.yMin, TreeStep); ly <= ForestGenerator.FloorDiv(a.yMax, TreeStep); ly++)
                {
                    var dice = new Dice(seed + 4049, lx, ly);
                    if (dice.Next(100) >= (d == null ? 20 : 95)) continue;   // sem planta não há clareira nem trilha: com a mesma conta, a faixa virava mata fechada (2026-12-28)
                    for (int k = 0; k < 10; k++)
                    {
                        int gx = lx * TreeStep + dice.Next(TreeStep), gy = ly * TreeStep + dice.Next(TreeStep), rot = dice.Next(4);
                        if (d != null && d.TouchesOpen(gx - 1, gy - 1, 6, 6)) continue;
                        if (d != null && d.Hides(gx + 2, gy + 2)) { if (k > 3 && plot.TryAt(LowThings[dice.Next(LowThings.Length)], gx, gy, rot)) break; continue; }
                        bool hollow = dice.Next(100) < 9;
                        if (plot.TryAt(hollow ? "HollowTree" : "GiantTree", gx, gy, rot)) break;
                    }
                }
            int trees = plot.Map.props.Count;
            for (int i = first; i < trees; i++)
            {
                var p = plot.Map.props[i];
                if (p.id != "GiantTree" && p.id != "HollowTree") continue;
                int px = p.x + plot.Origin.x, py = p.y + plot.Origin.y; var s = p.Size;
                var dice = new Dice(seed + 6151, px, py);
                if (dice.Next(100) >= 70) continue;
                for (int k = 0; k < 8; k++)
                {
                    int side = dice.Next(4), slide = dice.Next(3) - 1; bool alongX = side < 2;
                    int x = side == 0 ? px + s.x : side == 1 ? px - 7 : px + (s.x - 3) / 2 + slide, y = side == 2 ? py + s.y : side == 3 ? py - 7 : py + (s.y - 3) / 2 + slide;
                    if (d != null && d.TouchesTrail(x, y, alongX ? 7 : 3, alongX ? 3 : 7)) continue;
                    if (plot.TryAt("EdgeRoots", x, y, alongX ? (side == 0 ? 0 : 2) : (side == 2 ? 1 : 3), gap: 0)) break;
                }
            }
            for (int lx = ForestGenerator.FloorDiv(a.xMin, LitterStep); lx <= ForestGenerator.FloorDiv(a.xMax, LitterStep); lx++)
                for (int ly = ForestGenerator.FloorDiv(a.yMin, LitterStep); ly <= ForestGenerator.FloorDiv(a.yMax, LitterStep); ly++)
                {
                    var dice = new Dice(seed + 7321, lx, ly);
                    if (dice.Next(100) >= (d == null ? 25 : 55)) continue;
                    for (int k = 0; k < 6; k++)
                    {
                        int gx = lx * LitterStep + dice.Next(LitterStep), gy = ly * LitterStep + dice.Next(LitterStep), rot = dice.Next(4); string id = Litter[dice.Next(Litter.Length)];
                        if ((d == null || !d.TouchesOpen(gx, gy, 5, 5)) && plot.TryAt(id, gx, gy, rot)) break;
                    }
                }
        }

        private static void Ferns(ForestGenerator.Plot plot, Draft d, int seed)
        {
            var map = plot.Map; int solid = map.props.Count;
            for (int i = 0; i < solid; i++)
            {
                var p = map.props[i]; if (p.id == "Fern") continue;
                int px = p.x + plot.Origin.x, py = p.y + plot.Origin.y; var s = p.Size; var dice = new Dice(seed + 8111, px, py);
                for (int k = 1 + dice.Next(3); k > 0; k--)
                {
                    int side = dice.Next(4), gap = dice.Next(2);
                    int x = side == 0 ? px + s.x + gap : side == 1 ? px - 2 - gap : px + dice.Next(s.x + 1) - 1, y = side == 2 ? py + s.y + gap : side == 3 ? py - 2 - gap : py + dice.Next(s.y + 1) - 1;
                    TryFern(plot, d, x, y, dice.Next(4));
                }
            }
            var a = plot.GlobalArea;
            for (int lx = ForestGenerator.FloorDiv(a.xMin, FernStep); lx <= ForestGenerator.FloorDiv(a.xMax, FernStep); lx++)
                for (int ly = ForestGenerator.FloorDiv(a.yMin, FernStep); ly <= ForestGenerator.FloorDiv(a.yMax, FernStep); ly++)
                {
                    var dice = new Dice(seed + 9203, lx, ly);
                    int gx = lx * FernStep + dice.Next(4), gy = ly * FernStep + dice.Next(4);
                    if (dice.Next(100) < 55 && plot.NearWall(gx - plot.Origin.x, gy - plot.Origin.y, 2, 2)) TryFern(plot, d, gx, gy, dice.Next(4));
                }
        }

        private static void TryFern(ForestGenerator.Plot plot, Draft d, int gx, int gy, int rot)
        {
            if (d != null && d.TouchesTrail(gx, gy, 2, 2)) return;
            plot.TryAt("Fern", gx, gy, rot, gap: 0, ring: 0);
        }

        // ================================================================= rascunho do mapa

        /// <summary>O mapa enquanto a planta é desenhada. Primeiro as máscaras (aberto, trilha), depois as alturas, por fim os objetos.</summary>
        private sealed class Draft
        {
            public readonly PlanKind Kind; public readonly int Seed, N, O; public MapData Map;
            private readonly float[,] _u, _v, _w, _core; private readonly int[,] _lvl, _h;
            private readonly bool[,] _open, _trail, _show, _camp, _wall, _kept, _bed;
            private readonly List<SpawnArea> _spawns = new List<SpawnArea>();
            private ForestGenerator.Plot _plot;
            /// <summary>A planta é desenhada para 90 casas; a Roda já se mede pelo mapa.</summary>
            private readonly bool _fit;
            private (float u, float v) Fit((float u, float v) p)
            {
                if (!_fit) return p;
                float x = BattlePlan.Fit((p.u + p.v) / R2, N), y = BattlePlan.Fit((p.v - p.u) / R2, N);
                return ((x - y) / R2, (x + y) / R2);
            }

            public Draft(PlanKind kind, int seed, int n)
            {
                Kind = kind; Seed = seed; N = n; O = n / 2; _fit = kind != PlanKind.Wheel && n < DrawnSize;
                _u = new float[n, n]; _v = new float[n, n]; _w = new float[n, n]; _core = new float[n, n]; _lvl = new int[n, n]; _h = new int[n, n];
                _open = new bool[n, n]; _trail = new bool[n, n]; _show = new bool[n, n]; _camp = new bool[n, n]; _wall = new bool[n, n]; _kept = new bool[n, n]; _bed = new bool[n, n];
                Each((x, y) =>
                {
                    int gx = x - O, gy = y - O; var m = Mirror(kind, gx, gy);
                    _u[x, y] = (gx - gy) / R2; _v[x, y] = (gx + gy + 1) / R2; _lvl[x, y] = Plain;
                    _w[x, y] = (ForestGenerator.ValueNoise(seed + 31, m.x, m.y, 9) - 0.5f) * 2f;
                });
            }

            private void Each(Action<int, int> f) { for (int x = 0; x < N; x++) for (int y = 0; y < N; y++) f(x, y); }
            private bool In(int x, int y) => x >= 0 && y >= 0 && x < N && y < N;

            // ---------------- máscaras

            public void Disc(float u, float v, float ru, float rv, int level, float wobble = 2f, bool camp = false)
            {
                (u, v) = Fit((u, v)); if (_fit) { ru *= 0.88f; rv *= 0.88f; }
                float m = Mathf.Min(ru, rv);
                Each((x, y) =>
                {
                    float a = (_u[x, y] - u) / ru, b = (_v[x, y] - v) / rv, dist = Mathf.Sqrt(a * a + b * b) * m + _w[x, y] * wobble;
                    if (dist >= m) return;
                    _open[x, y] = _show[x, y] = _kept[x, y] = true; _lvl[x, y] = level; if (camp) _camp[x, y] = true;
                    _core[x, y] = Mathf.Max(_core[x, y], Mathf.Clamp01(1f - dist / m));
                });
            }

            public void Camp(float u, float v, float ru, float rv) => Disc(u, v, ru, rv, Plain, 1f, true);

            public void Trail(float width, bool dirt, params (float u, float v)[] drawn)
            {
              var pts = Array.ConvertAll(drawn, Fit);
              Each((x, y) =>
              {
                float d = float.MaxValue;
                for (int i = 0; i + 1 < pts.Length; i++) d = Mathf.Min(d, SegDist(_u[x, y], _v[x, y], pts[i], pts[i + 1]));
                if (d + _w[x, y] * 0.8f < width * 0.5f) _open[x, y] = true;
                if (dirt && d < 1.1f) _trail[x, y] = true;
              });
            }

            /// <summary>A trilha e o reflexo dela do outro lado da planta.</summary>
            public void TrailPair(float width, params (float u, float v)[] pts) { Trail(width, true, pts); Trail(width, true, Array.ConvertAll(pts, Reflect)); }

            private (float u, float v) Reflect((float u, float v) p) =>
                Kind == PlanKind.ThreeTrails ? (-p.v, -p.u) : Kind == PlanKind.TwoBanks || Kind == PlanKind.Gate ? (-p.u, -p.v) : (-p.u, p.v);

            private static float SegDist(float x, float y, (float u, float v) a, (float u, float v) b)
            {
                float dx = b.u - a.u, dy = b.v - a.v, l = dx * dx + dy * dy, t = l > 0f ? Mathf.Clamp01(((x - a.u) * dx + (y - a.v) * dy) / l) : 0f;
                float ex = x - a.u - t * dx, ey = y - a.v - t * dy; return Mathf.Sqrt(ex * ex + ey * ey);
            }

            /// <summary>Entradas de um time na borda: chão plano, livre, e o retângulo onde se pode nascer.</summary>
            public void Entries(int team, params (float u, float v)[] at)
            {
                foreach (var p in at)
                {
                    Cell(Fit(p), out int cx, out int cy); int half = EntrySide / 2;
                    cx = Mathf.Clamp(cx, half, N - 1 - half); cy = Mathf.Clamp(cy, half, N - 1 - half);
                    AddZone(team, cx - half, cy - half, EntrySide, EntrySide);
                }
            }

            /// <summary>Entradas do time 0 e, do outro lado, o espelho exato delas para o time 1.</summary>
            public void EntriesPair(params (float u, float v)[] at)
            {
                Entries(0, at); int n = _spawns.Count;
                for (int i = 0; i < n; i++)
                {
                    var z = _spawns[i]; int fx = N - z.x - z.w, fy = N - z.y - z.h;
                    if (Kind == PlanKind.ThreeTrails) AddZone(1, fx, z.y, z.w, z.h);
                    else if (Kind == PlanKind.TwoBanks || Kind == PlanKind.Gate) AddZone(1, fx, fy, z.w, z.h);
                    else AddZone(1, z.y, z.x, z.h, z.w);
                }
            }

            /// <summary>Acampamento de um exército: o retângulo inteiro dentro da elipse vira uma entrada só.</summary>
            public void Army(int team, (float u, float v) p, float ru, float rv)
            {
                Cell(p, out int cx, out int cy); int w = Mathf.RoundToInt(Mathf.Max(ru, rv) * 1.5f);
                int x = Mathf.Clamp(cx - w / 2, 1, N - 1 - w), y = Mathf.Clamp(cy - w / 2, 1, N - 1 - w);
                AddZone(team, x, y, w, w);
            }

            private void AddZone(int team, int x0, int y0, int w, int h)
            {
                _spawns.Add(new SpawnArea { team = team, x = x0, y = y0, w = w, h = h });
                for (int x = x0 - 2; x < x0 + w + 2; x++)
                    for (int y = y0 - 2; y < y0 + h + 2; y++)
                        if (In(x, y)) { _open[x, y] = _camp[x, y] = _show[x, y] = true; if (!_kept[x, y]) { _kept[x, y] = true; _lvl[x, y] = Plain; } _core[x, y] = Mathf.Max(_core[x, y], 0.4f); }
            }

            private void Cell((float u, float v) p, out int x, out int y) { x = Mathf.FloorToInt((p.u + p.v) / R2) + O; y = Mathf.FloorToInt((p.v - p.u) / R2) + O; }

            // ---------------- relevo

            /// <summary>Retângulo (global, pontas inclusas) num patamar fixo.</summary>
            public void Block(int x0, int y0, int x1, int y1, int level) => Rect(x0, y0, x1, y1, (x, y) => { if (_camp[x, y]) return; _lvl[x, y] = level; _kept[x, y] = true; });
            /// <summary>Retângulo que o relevo sorteado não toca.</summary>
            public void Keep(int x0, int y0, int x1, int y1) => Rect(x0, y0, x1, y1, (x, y) => _kept[x, y] = true);
            public void WallRect(int x0, int y0, int x1, int y1) => Rect(x0, y0, x1, y1, (x, y) => { _wall[x, y] = true; _open[x, y] = false; });
            public void Carve(int x0, int y0, int x1, int y1, Func<int, int, int> height) => Rect(x0, y0, x1, y1, (x, y) => { _h[x, y] = height(x - O, y - O); _open[x, y] = true; _bed[x, y] = false; });

            /// <summary>Leito seco: baixo e sem árvore.</summary>
            public void BedRect(int x0, int y0, int x1, int y1) => Rect(x0, y0, x1, y1, (x, y) => _bed[x, y] = true);

            private void Rect(int x0, int y0, int x1, int y1, Action<int, int> f)
            {
                if (_fit) { x0 = FitCell(x0, N, true); y0 = FitCell(y0, N, true); x1 = FitCell(x1, N, false); y1 = FitCell(y1, N, false); }
                for (int x = Mathf.Max(0, x0 + O); x <= Mathf.Min(N - 1, x1 + O); x++) for (int y = Mathf.Max(0, y0 + O); y <= Mathf.Min(N - 1, y1 + O); y++) f(x, y);
            }

            /// <summary>Crista entre dois pontos, em blocos 3×3 do grid; nunca sobre trilha, clareira ou entrada.</summary>
            public void Ridge((float u, float v) a, (float u, float v) b)
            {
                var on = new List<Vector2Int>();
                Each((x, y) =>
                {
                    int bx = ForestGenerator.FloorDiv(x - O, 3) * 3 + 1, by = ForestGenerator.FloorDiv(y - O, 3) * 3 + 1;
                    if (SegDist((bx - by) / R2, (bx + by + 1) / R2, a, b) < 1.3f && !_open[x, y]) on.Add(new Vector2Int(x, y));
                });
                foreach (var c in on) _wall[c.x, c.y] = true;
            }

            /// <summary>Alturas: mata em patamares; onde é aberto, a média 9×9 vira rampa de no máximo 1 por casa.</summary>
            public void Relief(float low = 0.30f)
            {
                Each((x, y) => { if (!_kept[x, y]) _lvl[x, y] = WildLevel(Kind, Seed, x - O, y - O, low); });
                Each((x, y) => { if (_bed[x, y]) { _open[x, y] = false; _trail[x, y] = false; } });
                Each((x, y) =>
                {
                    if (!_open[x, y]) { _h[x, y] = _bed[x, y] ? Low : _lvl[x, y]; return; }
                    int sum = 0;
                    for (int dx = -4; dx <= 4; dx++) for (int dy = -4; dy <= 4; dy++) sum += _lvl[Mathf.Clamp(x + dx, 0, N - 1), Mathf.Clamp(y + dy, 0, N - 1)];
                    _h[x, y] = Mathf.RoundToInt(sum / 81f);
                });
                Commit();
            }

            /// <summary>Passa as alturas para o mapa e prepara o plantio. Chamar de novo depois de Carve/WallRect/Ridge (antes de plantar).</summary>
            public void Commit()
            {
                Map = MapData.CreateEmpty(N, N);
                Map.mapName = Name(Kind); Map.generated = true; Map.genSeed = Seed; Map.genPlan = (int)Kind; Map.genOriginX = Map.genOriginY = -O;
                Map.rampCells = new bool[N * N]; Map.wallCells = new bool[N * N]; Map.spawns = _spawns;
                Each((x, y) => { int f = Map.Flat(x, y); Map.wallCells[f] = _wall[x, y]; Map.heights[f] = _wall[x, y] ? Plain + ForestGenerator.WallRise : _h[x, y]; });
                ForestGenerator.RepairReach(Map, 2);
                // O conserto anda de um lado para o outro e pode entortar o espelho: vale o lado de origem, copiado para o outro. O caminho
                // continua existindo, porque todo caminho dobrado no espelho também é caminho.
                Each((x, y) =>
                {
                    var m = Mirror(Kind, x - O, y - O); int f = Map.Flat(x, y), g = Map.Flat(m.x + O, m.y + O);
                    Map.heights[f] = Map.heights[g]; Map.wallCells[f] = Map.wallCells[g];
                });
                ForestGenerator.ComputeRamps(Map, 0, 0, N, N);
                _plot = new ForestGenerator.Plot(Map, new Vector2Int(-O, -O), new RectInt(0, 0, N, N)) { Reserved = _spawns };
            }

            // ---------------- objetos

            public void Put(string id, int gx, int gy, int rot) { Snap(ref gx, ref gy); for (int k = 0; k < 25; k++) if (_plot.TryAt(id, gx + k % 5 - 2, gy + k / 5 - 2, rot)) return; }

            /// <summary>Tronco que tranca um atalho: pode fechar passagem (é para quebrar, queimar ou dar a volta).</summary>
            public void Lock(int gx, int gy, int rot) { Snap(ref gx, ref gy); _plot.TryAt("FallenLog", gx, gy, rot, gap: 0, ring: 0, force: true); }
            private void Snap(ref int gx, ref int gy) { if (_fit) { gx = FitCell(gx, N, true); gy = FitCell(gy, N, true); } }

            /// <summary>A árvore oca, com a abertura virada para o centro.</summary>
            public void Landmark(float u, float v)
            {
                Cell(Fit((u, v)), out int x, out int y); x -= O; y -= O;
                int rot = x < 0 ? (y < 0 ? 0 : 3) : (y < 0 ? 1 : 2);
                for (int r = 0; r <= 4; r++)
                    for (int i = -r; i <= r; i++) for (int j = -r; j <= r; j++)
                        if (Mathf.Max(Mathf.Abs(i), Mathf.Abs(j)) == r && _plot.TryAt("HollowTree", x - 2 + i, y - 2 + j, rot)) return;
            }

            public bool Scene(string name, (float u, float v) p, int r) => Scene(name, p.u, p.v, r);
            public bool Scene(string name, float u, float v, int r) { var p = Fit((u, v)); return SceneAt(name, p.u, p.v, r, false); }
            private bool SceneAt(string name, float u, float v, int r, bool flip)
            {
                bool main = false; float cx = (u + v) / R2, cy = (v - u) / R2; r &= 3;
                var parts = Scenes[name];
                for (int i = 0; i < parts.Length; i++)
                {
                    var (id, a, b, rot) = parts[i]; int q = (rot + r) & 3;
                    for (int k = 0; k < r; k++) { float t = a; a = -b; b = t; }
                    if (flip) { float t = a; a = b; b = t; q = (1 - q) & 3; }
                    var s = new PropPlacement(id, 0, 0, q).Size; bool fern = id == "Fern", done = false;
                    int x = Mathf.RoundToInt(cx + a - s.x * 0.5f), y = Mathf.RoundToInt(cy + b - s.y * 0.5f);
                    for (int m = 0; m <= (fern ? 0 : 3) && !done; m++)
                        for (int dx = -m; dx <= m && !done; dx++) for (int dy = -m; dy <= m && !done; dy++)
                            if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) == m && !InEntry(x + dx, y + dy, s))
                                done = _plot.TryAt(id, x + dx, y + dy, q, gap: i == 0 ? 1 : 0, ring: fern ? 0 : 1);
                    if (i == 0) main = done;
                }
                return main;
            }

            private bool InEntry(int gx, int gy, Vector2Int s)
            {
                foreach (var z in _spawns) if (gx + O < z.x + z.w && z.x < gx + O + s.x && gy + O < z.y + z.h && z.y < gy + O + s.y) return true;
                return false;
            }

            /// <summary>A cena dos dois lados: mesma cobertura para os dois times.</summary>
            public void Pair(string name, (float u, float v) p, int r) => Pair(name, p.u, p.v, r);
            public void Pair(string name, float u, float v, int r) { var p = Fit((u, v)); PairAt(name, p.u, p.v, r); }
            private void PairAt(string name, float u, float v, int r)
            {
                SceneAt(name, u, v, r, false); var m = Reflect((u, v)); bool swap = Kind == PlanKind.Clearing || Kind == PlanKind.Islands;
                SceneAt(name, m.u, m.v, swap ? r : r + 2, swap);
            }

            public bool TouchesOpen(int gx, int gy, int w, int h) => Touches(_open, gx, gy, w, h) || Touches(_bed, gx, gy, w, h);
            public bool TouchesTrail(int gx, int gy, int w, int h) => Touches(_trail, gx, gy, w, h);
            private bool Touches(bool[,] m, int gx, int gy, int w, int h)
            {
                for (int x = gx + O; x < gx + O + w; x++) for (int y = gy + O; y < gy + O + h; y++) if (In(x, y) && m[x, y]) return true;
                return false;
            }

            /// <summary>Uma árvore aqui taparia a luta? A copa cobre de 6 a 16 casas atrás do tronco, 4 para cada lado.</summary>
            public bool Hides(int gx, int gy)
            {
                float u = (gx - gy) / R2, v = (gx + gy) / R2; int seen = 0, all = 0;
                for (int du = -4; du <= 4; du++)
                    for (int dv = 6; dv <= 16; dv++)
                    {
                        Cell((u + du, v - dv), out int x, out int y);
                        if (!In(x, y)) continue;
                        all++; if (_show[x, y] || _trail[x, y]) seen++;
                    }
                return all > 0 && seen * 10 > all;
            }

            // ---------------- fim

            public void Finish()
            {
                Woods(_plot, this, Seed);
                Shelter();   // depois das árvores, que também abrigam
                Ferns(_plot, this, Seed);
                Each((x, y) => Map.terrainNames[Map.Flat(x, y)] = Ground(x, y));
            }

            private string Ground(int x, int y)
            {
                int gx = x - O, gy = y - O;
                if (Map.wallCells[Map.Flat(x, y)]) return "forest_moss";
                if (_bed[x, y]) return ForestGenerator.ValueNoise(Seed + 17, gx, gy, 5) > 0.45f ? "forest_dirt" : "forest_mossdirt";
                if (_trail[x, y] || (_core[x, y] > 0.55f && _w[x, y] < 0.35f)) return "forest_dirt";
                if (!_open[x, y]) return Moss(Seed, gx, gy);
                return _core[x, y] < 0.35f && ForestGenerator.ValueNoise(Seed + 91, gx, gy, 6) > 0.62f ? "forest_moss" : "forest_mossdirt";
            }

            /// <summary>Casas até o objeto alto (ou parede) mais perto, andando em 8 direções.</summary>
            public static int[,] ToCover(MapData map)
            {
                int w = map.width, h = map.height; var d = new int[w, h]; var q = new Queue<Vector2Int>();
                for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) { d[x, y] = -1; if (map.wallCells != null && map.wallCells[map.Flat(x, y)]) { d[x, y] = 0; q.Enqueue(new Vector2Int(x, y)); } }
                foreach (var p in map.props)
                {
                    if (PropCatalog.Get(p.id).block != PropBlock.High) continue;
                    for (int x = p.x; x < p.x + p.Size.x; x++) for (int y = p.y; y < p.y + p.Size.y; y++) if (d[x, y] != 0) { d[x, y] = 0; q.Enqueue(new Vector2Int(x, y)); }
                }
                while (q.Count > 0)
                {
                    var c = q.Dequeue();
                    for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++)
                    {
                        int x = c.x + dx, y = c.y + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h || d[x, y] >= 0) continue;
                        d[x, y] = d[c.x, c.y] + 1; q.Enqueue(new Vector2Int(x, y));
                    }
                }
                return d;
            }

            /// <summary>Ponto aberto longe demais de um abrigo ganha uma rocha (e o outro lado também).</summary>
            private void Shelter()
            {
                for (int k = 0; k < 16; k++)
                {
                    var d = ToCover(Map); int best = ShelterReach - 2; var at = new Vector2Int(-1, -1);
                    Each((x, y) => { if (_open[x, y] && !_tried.Contains(new Vector2Int(x, y)) && !InEntry(x - O - 2, y - O - 2, new Vector2Int(5, 5)) && (d[x, y] > best || d[x, y] < 0)) { best = d[x, y] < 0 ? 999 : d[x, y]; at = new Vector2Int(x, y); } });
                    if (at.x < 0) return;
                    for (int x = at.x - 3; x <= at.x + 3; x++) for (int y = at.y - 3; y <= at.y + 3; y++) _tried.Add(new Vector2Int(x, y));
                    PairAt("rock", _u[at.x, at.y], _v[at.x, at.y], k);
                }
            }
            private readonly HashSet<Vector2Int> _tried = new HashSet<Vector2Int>();
        }

        /// <summary>Casas de cada célula até o abrigo mais perto (teste e ferramentas).</summary>
        public static int[,] ToCover(MapData map) => Draft.ToCover(map);
    }
}
