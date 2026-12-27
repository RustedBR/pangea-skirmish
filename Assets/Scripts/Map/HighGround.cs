using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Terreno alto (2026-12-27, Marcus): cada patamar (<see cref="LevelsPerStep"/> níveis) de diferença muda alcance e dano. Tiro e magia: +1 casa por
    /// patamar em cima, −1 embaixo. Corpo a corpo: −2 casas por patamar nos dois sentidos, mínimo 1. Dano de tudo: +1 em cima, −1 embaixo, mínimo 1.
    /// A altura é a dos pés (<see cref="GridManager.FeetLevel"/>): quem está em cima de Muralha, crista ou pedregulho conta o topo.
    /// </summary>
    public static class HighGround
    {
        public const int LevelsPerStep = 3, MeleeLoss = 2;
        /// <summary>Folga das buscas em volta: Muralha (10) sobre mesa (9) contra o chão (0) = 6 patamares.</summary>
        public const int MaxSteps = 7;

        /// <summary>Patamares com sinal: + acima do alvo, − abaixo. A divisão inteira corta para o zero, então ida e volta dão o mesmo número.</summary>
        public static int Levels(int from, int to) => (from - to) / LevelsPerStep;

        /// <summary>Até uma célula: os pés de quem age (o alto da Muralha, da crista ou do objeto em que está) e o chão dela.</summary>
        public static int Levels(GridManager grid, Vector2Int fromAnchor, int fromFp, Vector2Int targetCell) =>
            grid == null ? 0 : Levels(grid.FeetLevel(fromAnchor, fromFp), grid.GetHeight(targetCell.x, targetCell.y));
        /// <summary>De corpo a corpo: os pés dos dois.</summary>
        public static int Levels(GridManager grid, Vector2Int fromAnchor, int fromFp, Vector2Int toAnchor, int toFp) =>
            grid == null ? 0 : Levels(grid.FeetLevel(fromAnchor, fromFp), grid.FeetLevel(toAnchor, toFp));
        public static int Levels(Unit from, Vector2Int cell) => from == null ? 0 : Levels(from.Grid, from.anchor, from.stats.Footprint, cell);
        public static int Levels(Unit from, Unit target) => from == null || target == null ? 0 : Levels(from.Grid, from.anchor, from.stats.Footprint, target.anchor, target.stats.Footprint);


        /// <summary>Mira numa CÉLULA: Muralha, crista e objeto ocupam do chão ao topo, então vale o nível delas mais perto de quem bate (do pé e do alto dela, 0).</summary>
        public static int AimLevels(GridManager grid, Vector2Int fromAnchor, int fromFp, Vector2Int cell)
        {
            if (grid == null) return 0; int own = grid.FeetLevel(fromAnchor, fromFp);
            return Levels(own, Mathf.Clamp(own, grid.BlockFoot(cell.x, cell.y), grid.BlockTop(cell.x, cell.y)));
        }

        /// <summary>Até quem está em pé no alto desta célula (chão, Muralha, crista ou objeto).</summary>
        public static int TopLevels(GridManager grid, Vector2Int fromAnchor, int fromFp, Vector2Int cell) =>
            grid == null ? 0 : Levels(grid.FeetLevel(fromAnchor, fromFp), grid.BlockTop(cell.x, cell.y));

        /// <summary>Tiro e magia: +1 por patamar acima, −1 abaixo. Corpo a corpo: −2 por patamar, nos dois sentidos.</summary>
        public static int RangeShift(bool ranged, int steps) => ranged ? steps : -MeleeLoss * Mathf.Abs(steps);
        public static int Range(int reach, bool ranged, int steps) => steps == 0 ? reach : Mathf.Max(1, reach + RangeShift(ranged, steps));

        public static int DamageShift(int steps) => steps;
        /// <summary>Dano com a altura, ANTES de variação, crítico e defesa. De baixo, nunca leva um golpe que feria a menos de 1.</summary>
        public static int Damage(int raw, int steps) => steps >= 0 ? raw + DamageShift(steps) : Mathf.Max(Mathf.Min(raw, 1), raw + DamageShift(steps));

        /// <summary>A forma pega este corpo? A altura só tira: quem perde alcance para ele não o pega pela beirada da lâmina.</summary>
        public static bool Catches(int reach, bool ranged, int steps, int gap) => RangeShift(ranged, steps) >= 0 || gap <= Range(reach, ranged, steps);

        /// <summary>Este passo sai do alcance de um golpe de oportunidade? Quem se aproxima nunca provoca, mesmo mudando de patamar.</summary>
        public static bool Leaves(int gapHere, int reachHere, int gapNext, int reachNext) => gapHere <= reachHere && gapNext > reachNext && gapNext >= gapHere;

        /// <summary>
        /// O ponto mais perto de <paramref name="center"/> que o alcance deixa; cada célula é medida com o alto DELA, onde o golpe que não alcançou alguém cai.
        /// O alto nunca está mais perto que o nível de <see cref="AimLevels"/>: o ponto cortado passa sempre pela conferência da mira em célula.
        /// </summary>
        public static Vector2Int ClampAim(GridManager grid, Vector2Int from, int fp, int reach, bool ranged, Vector2Int center)
        {
            bool Ok(Vector2Int q) => GridManager.FootprintGap(from, fp, q, 1) <= Range(reach, ranged, TopLevels(grid, from, fp, q));
            if (Ok(center)) return center;
            var cc = AttackShape.Center(from, fp); var d = center - cc; int n = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            for (int i = n; i >= 0; i--) { var q = new Vector2Int(cc.x + d.x * i / n, cc.y + d.y * i / n); if (Ok(q)) return q; }
            return cc;
        }

        /// <summary>" · 2 patamares abaixo: −2 de dano, −4 de alcance" (vazio no mesmo patamar).</summary>
        public static string Note(bool ranged, int steps, bool damage = true)
        {
            if (steps == 0) return ""; int n = Mathf.Abs(steps); string S(int v) => v > 0 ? $"+{v}" : $"−{-v}";
            return $" · {n} {(n == 1 ? "patamar" : "patamares")} {(steps > 0 ? "acima" : "abaixo")}: {(damage ? $"{S(steps)} de dano, " : "")}{S(RangeShift(ranged, steps))} de alcance";
        }
    }
}
