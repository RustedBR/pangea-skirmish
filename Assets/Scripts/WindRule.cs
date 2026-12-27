using System;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Contas do Passo do vento (2026-12-27): quanto valem Pressa e Onda e onde o corpo cai. Regra, simulador, prévia e desenho perguntam aqui.</summary>
    public static class WindRule
    {
        public const int HasteCells = 3, WaveCells = 2, SearchCells = 24;
        public static int HasteOf(SpellDef s) => s != null && s.effect == SpellEffect.Teleport ? HasteCells * s.BoostLevel(SpellBoosts.Haste) : 0;
        public static int WaveOf(SpellDef s) => s != null && s.effect == SpellEffect.Teleport ? WaveCells * s.BoostLevel(SpellBoosts.Wave) : 0;

        /// <summary>A mira que vale: além do alcance (a fila mudou, ou empurraram quem salta), o ponto do alcance mais perto dela, na reta.</summary>
        public static Vector2Int Aim(Vector2Int from, Vector2Int aim, int reach) => ReachSearch.Chebyshev(from, aim) > reach ? SpellResolver.DashCell(from, aim, reach) : aim;

        /// <summary>Onde o corpo cai, a partir da mira que vale (<see cref="Aim"/>). Ocupado: o livre mais perto da mira. Mirou no chão, procura chão; só vai para um topo se não houver outro. null = sem lugar.</summary>
        public static Vector2Int? Landing(Vector2Int from, Vector2Int aim, int reach, Func<Vector2Int, bool> free, Func<Vector2Int, bool> top)
        {
            aim = Aim(from, aim, reach); if (free(aim)) return aim;
            for (int pass = top(aim) ? 1 : 0; pass < 2; pass++)
                for (int r = 1; r <= SearchCells; r++) for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue; var c = aim + new Vector2Int(dx, dy);
                    if (ReachSearch.Chebyshev(from, c) <= reach && free(c) && (pass == 1 || !top(c))) return c;
                }
            return null;
        }

        /// <summary>Para longe de quem caiu, de centro a centro (dobrado: só inteiros), numa das 8 direções.</summary>
        public static Vector2Int Away(Vector2Int at, int fp, Vector2Int foe, int foeFp) =>
            SpellResolver.DashPushDir(at * 2 + new Vector2Int(fp, fp), foe * 2 + new Vector2Int(foeFp, foeFp));
    }
}
