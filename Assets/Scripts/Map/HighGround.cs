using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Vantagem do terreno alto (2026-12-19, Marcus: "+alcance e +dano"): cada patamar (<see cref="LevelsPerStep"/>
    /// níveis de altura) acima do alvo dá +1 célula de alcance e +1 de dano em golpes e magias à distância.
    /// A altura de quem atira é a do centro do corpo; a do alvo, a da célula mirada (ou do centro do corpo dele).
    /// </summary>
    public static class HighGround
    {
        public const int LevelsPerStep = 3;

        /// <summary>Patamares de vantagem (0 se não está acima).</summary>
        public static int Steps(GridManager grid, Vector2Int fromAnchor, int fromFp, Vector2Int targetCell)
        {
            if (grid == null) return 0;
            var c = AttackShape.Center(fromAnchor, fromFp);
            int dh = grid.GetHeight(c.x, c.y) - grid.GetHeight(targetCell.x, targetCell.y);
            return dh > 0 ? dh / LevelsPerStep : 0;
        }

        public static int Steps(Unit from, Vector2Int targetCell) =>
            from == null ? 0 : Steps(from.Grid, from.anchor, from.stats.Footprint, targetCell);

        public static int Steps(Unit from, Unit target) =>
            target == null ? 0 : Steps(from, AttackShape.Center(target.anchor, target.stats.Footprint));
    }
}
