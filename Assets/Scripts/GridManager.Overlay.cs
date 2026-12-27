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

        /// <summary>Sobe a cada RebuildFromMap (camada nova, expansão): o desenho dos obstáculos refaz a varredura (2026-12-24).</summary>
        public int MapBuildVersion { get; private set; }

        /// <summary>A faixa nova do mapa está subindo: quem desenha sobre o topo precisa refazer a cada quadro.</summary>
        public bool IsExpansionAnimating => _expansionProgress != null;

        /// <summary>A célula existe no mapa e já aparece (fora da faixa ainda escondida pela expansão).</summary>
        public bool IsCellDrawn(Vector2Int c) =>
            _heights != null && c.x >= 0 && c.y >= 0 && c.x < width && c.y < height && !IsExpansionHidden(c.x, c.y);

        /// <summary>
        /// Célula que barra o corpo por si só, para o desenho de "aqui não dá" (2026-12-20): prop vivo, objeto-parede ou crista de pé.
        /// Não inclui vazio (não há chão a pintar), unidades nem Muralha.
        /// </summary>
        public bool IsBlockedCell(Vector2Int c)
        {
            if (!IsCellDrawn(c) || IsVoid(c.x, c.y)) return false;
            if (IsPropBlocked(c.x, c.y)) return true;
            if (IsRidgeCell(c.x, c.y) && GetHeight(c.x, c.y) >= ForestGenerator.WallRise && WallAt(c) == null) return true;
            string o = GetObjectName(c.x, c.y);
            return !string.IsNullOrEmpty(o) && IsObjectWall(o);
        }

        /// <summary>Altura de desenho sobre o topo da célula (já com a subida da expansão).</summary>
        public float CellTopY(Vector2Int c) => TopYOf(c.x, c.y) + World3D.BlockSink + OverlayLift;

        /// <summary>Folga extra sobre a rampa: o desenho no meio da célula não acompanha a malha por inteiro.</summary>
        private const float RampOverlayLift = 0.03f;

        /// <summary>Canto lógico (lx, ly) no mundo, na altura do topo de <paramref name="cell"/> (na rampa, sobre a inclinação).</summary>
        public Vector3 CellTopCorner(Vector2Int cell, float lx, float ly)
        {
            if (!IsRamp(cell.x, cell.y)) return Corner(lx, ly, CellTopY(cell));
            return Corner(lx, ly, SurfaceY(cell, lx, ly) + World3D.BlockSink + OverlayLift + RampOverlayLift);
        }

        /// <summary>
        /// Altura desenhada do topo da célula no ponto lógico (lx, ly). Plana: o topo. Rampa: os mesmos dois triângulos
        /// da malha do chunk (diagonal do canto (x,y) ao (x+1,y+1)), para o desenho por cima não afundar (2026-12-19).
        /// </summary>
        public float SurfaceY(Vector2Int c, float lx, float ly)
        {
            float top = TopYOf(c.x, c.y);
            if (!IsRamp(c.x, c.y)) return top;
            float fx = Mathf.Clamp01(lx - c.x), fy = Mathf.Clamp01(ly - c.y);
            float y00 = CornerY(c.x, c.y, top), y10 = CornerY(c.x + 1, c.y, top);
            float y11 = CornerY(c.x + 1, c.y + 1, top), y01 = CornerY(c.x, c.y + 1, top);
            return fx >= fy ? y00 + fx * (y10 - y00) + fy * (y11 - y10)
                            : y00 + fy * (y01 - y00) + fx * (y11 - y01);
        }

        /// <summary>Normal média do topo da célula (para deitar marcas no chão inclinado).</summary>
        public Vector3 CellSurfaceNormal(Vector2Int c)
        {
            if (!IsRamp(c.x, c.y)) return Vector3.up;
            float top = TopYOf(c.x, c.y);
            Vector3 p00 = Corner(c.x, c.y, CornerY(c.x, c.y, top)), p10 = Corner(c.x + 1, c.y, CornerY(c.x + 1, c.y, top));
            Vector3 p01 = Corner(c.x, c.y + 1, CornerY(c.x, c.y + 1, top)), p11 = Corner(c.x + 1, c.y + 1, CornerY(c.x + 1, c.y + 1, top));
            Vector3 n = Vector3.Cross(p01 - p10, p11 - p00);
            if (n.y < 0f) n = -n;
            return n.sqrMagnitude > 1e-8f ? n.normalized : Vector3.up;
        }

        /// <summary>
        /// Raio da câmera contra o chão desenhado (patamares e rampas): desce do plano mais alto em passos curtos e
        /// devolve o primeiro ponto que fica no topo ou abaixo do topo da célula sob ele.
        /// </summary>
        private bool RaycastSurface(Ray ray, int maxH, out Vector3 point)
        {
            point = Vector3.zero;
            float yTop = maxH * _heightStep + 0.2f, yBottom = -0.2f;
            if (Mathf.Abs(ray.direction.y) < 1e-4f) return false;
            float d0 = (yTop - ray.origin.y) / ray.direction.y, d1 = (yBottom - ray.origin.y) / ray.direction.y;
            if (d1 < d0) { float t = d0; d0 = d1; d1 = t; }
            d0 = Mathf.Max(0f, d0);
            const float step = 0.05f;
            for (float d = d0; d <= d1; d += step)
            {
                Vector3 p = ray.GetPoint(d);
                Vector2 l = WorldToCellContinuous(p);
                var c = new Vector2Int(Mathf.RoundToInt(l.x), Mathf.RoundToInt(l.y));
                if (c.x < 0 || c.y < 0 || c.x >= width || c.y >= height || _voidCells[c.x, c.y]) continue;
                float surf = SurfaceY(c, l.x + 0.5f, l.y + 0.5f) + World3D.BlockSink;
                if (p.y <= surf) { point = p; return true; }
            }
            return false;
        }

        /// <summary>Ponto do meio da célula sobre o chão desenhado (rampa incluída), com a folga dos desenhos.</summary>
        public Vector3 CellSurfaceCenter(Vector2Int c) => CellTopCorner(c, c.x + 0.5f, c.y + 0.5f);
    }
}
