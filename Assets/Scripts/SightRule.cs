using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Contas dos incrementos da Visão arcana (2026-12-27). Regra e simulador perguntam aqui.</summary>
    public static class SightRule
    {
        /// <summary>Casas em volta de quem conjura, por nível da Visão compartilhada.</summary>
        public const int ShareCells = 6;
        /// <summary>Até quantas casas de vão um aliado também passa a ver. 0 = só quem conjurou.</summary>
        public static int ShareOf(SpellDef s) => s != null && s.effect == SpellEffect.Foresight ? ShareCells * s.BoostLevel(SpellBoosts.SharedSight) : 0;
        /// <summary>Reações a mais por round, enquanto a visão durar (Premonição).</summary>
        public static int ReactionsOf(SpellDef s) => s != null && s.effect == SpellEffect.Foresight ? s.BoostLevel(SpellBoosts.Premonition) : 0;
        public static bool Reaches(Vector2Int from, int fp, Vector2Int ally, int allyFp, int cells) => cells > 0 && GridManager.FootprintGap(from, fp, ally, allyFp) <= cells;
        /// <summary>Quantas reações o corpo ganha agora: a visão que já estava ativa não soma outra vez.</summary>
        public static int Gain(int had, int now) => Mathf.Max(0, now - had);
    }
}
