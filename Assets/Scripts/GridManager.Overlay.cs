using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// O que o desenho no chão do planejamento (GroundOverlay) precisa saber do terreno em chunks:
    /// a altura do topo de cada célula e onde caem os cantos dela na vista atual.
    /// </summary>
    public partial class GridManager
    {
        /// <summary>Folga acima do topo lógico da célula (o topo desenhado fica World3D.BlockSink abaixo dele).</summary>
        private const float OverlayLift = 0.005f;

        /// <summary>A faixa nova do mapa está subindo: quem desenha sobre o topo precisa refazer a cada quadro.</summary>
        public bool IsExpansionAnimating => _expansionProgress != null;

        /// <summary>A célula existe no mapa e já aparece (fora da faixa ainda escondida pela expansão).</summary>
        public bool IsCellDrawn(Vector2Int c) =>
            _heights != null && c.x >= 0 && c.y >= 0 && c.x < width && c.y < height && !IsExpansionHidden(c.x, c.y);

        /// <summary>Altura de desenho sobre o topo da célula (já com a subida da expansão).</summary>
        public float CellTopY(Vector2Int c) => TopYOf(c.x, c.y) + World3D.BlockSink + OverlayLift;

        /// <summary>Canto lógico (lx, ly) no mundo, na altura do topo de <paramref name="cell"/>.</summary>
        public Vector3 CellTopCorner(Vector2Int cell, float lx, float ly) => Corner(lx, ly, CellTopY(cell));
    }
}
