using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Camadas do desenho no chão, de baixo para cima.</summary>
    public enum OverlayLayer { Zone, Blocked, Targets, Vision, Plan, Preview, Highlight }

    /// <summary>
    /// Desenho no chão do planejamento (redesenho 2026-12-13): uma malha por camada, com um quad por célula no
    /// topo dela e um quad fino por aresta do contorno externo (PlanGeometry.OuterEdges). Filho do grid; refaz
    /// quando a vista gira e enquanto a expansão do mapa anima.
    /// </summary>
    public class GroundOverlay : MonoBehaviour
    {
        // Acima dos decalques antigos (4000), abaixo dos fantasmas de waypoint (5000) e das unidades (10000+).
        private const int BaseSortingOrder = 4100;
        private const int SortingStep = 100;

        private struct Shape
        {
            public List<Vector2Int> Cells;
            public Color Fill, Edge;
            public bool Dashed;
            public float Lift;   // altura acima do chão (em cima de objeto)
        }

        private class Layer
        {
            public readonly List<Shape> Shapes = new List<Shape>();
            public Mesh Mesh;
            public MeshRenderer Renderer;
        }

        private GridManager _grid;
        private Material _material;
        private Layer[] _layers;
        private bool _wasAnimating;
        private (int map, int terrain, int w, int h) _blockedSig = (-1, -1, -1, -1);

        private readonly List<Vector3> _verts = new List<Vector3>();
        private readonly List<Color32> _colors = new List<Color32>();
        private readonly List<Vector2> _uv0 = new List<Vector2>();
        private readonly List<Vector2> _uv1 = new List<Vector2>();
        private readonly List<int> _tris = new List<int>();

        /// <summary>O overlay do grid, criado uma vez (o Setup do planejamento roda de novo no MP).</summary>
        public static GroundOverlay For(GridManager grid)
        {
            var existing = grid.GetComponentInChildren<GroundOverlay>(true);
            if (existing != null) return existing;
            var go = new GameObject("GroundOverlay");
            go.transform.SetParent(grid.transform, false);
            var overlay = go.AddComponent<GroundOverlay>();
            overlay.Build(grid);
            return overlay;
        }

        private void Build(GridManager grid)
        {
            _grid = grid;
            GridManager.OnTerrainChanged -= HandleTerrainChanged; GridManager.OnTerrainChanged += HandleTerrainChanged;   // sem duplicar (OnEnable também assina)
            // As malhas são em coordenadas de mundo, como as dos chunks.
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var shader = Resources.Load<Shader>("Shaders/PangeaGroundOverlay");
            if (shader == null) shader = Shader.Find("Pangea/GroundOverlay");
            _material = new Material(shader) { name = "GroundOverlay" };
            _material.SetFloat("_DashPeriod", Tuning.Get().planDashPeriod);

            var names = System.Enum.GetNames(typeof(OverlayLayer));
            _layers = new Layer[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                var go = new GameObject("Overlay_" + names[i]);
                go.transform.SetParent(transform, false);
                var layer = new Layer { Mesh = new Mesh { name = "Overlay_" + names[i] } };
                layer.Mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                go.AddComponent<MeshFilter>().sharedMesh = layer.Mesh;
                layer.Renderer = go.AddComponent<MeshRenderer>();
                layer.Renderer.sharedMaterial = _material;
                layer.Renderer.sortingOrder = BaseSortingOrder + i * SortingStep;
                layer.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                layer.Renderer.receiveShadows = false;
                _layers[i] = layer;
            }
        }

        private void OnEnable()  { GridManager.OnViewOrientationChanged += OnViewOrientationChanged; GridManager.OnTerrainChanged += HandleTerrainChanged; }
        private void OnDisable() { GridManager.OnViewOrientationChanged -= OnViewOrientationChanged; GridManager.OnTerrainChanged -= HandleTerrainChanged; }
        private void HandleTerrainChanged(GridManager g) { if (g == _grid) RefreshBlocked(); }
        private void OnViewOrientationChanged(int _) => Rebuild();

        private void OnDestroy()
        {
            GridManager.OnTerrainChanged -= HandleTerrainChanged;
            if (_layers != null)
                foreach (var l in _layers) DestroyAsset(l.Mesh);
            DestroyAsset(_material);
        }

        private static void DestroyAsset(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        /// <summary>
        /// Recompilar com o jogo em Play zera os campos que não são serializados (_layers, _material, _grid) e deixa os filhos órfãos.
        /// Refaz a partir do GridManager pai; sem isso o LateUpdate estourava a cada quadro (959 mil NullReferenceException no
        /// Editor.log de 2026-12-20) e o desenho do chão sumia até sair do Play.
        /// </summary>
        private bool EnsureBuilt()
        {
            if (_layers != null) return true;
            var grid = GetComponentInParent<GridManager>();
            if (grid == null) return false;
            for (int i = transform.childCount - 1; i >= 0; i--) DestroyAsset(transform.GetChild(i).gameObject);
            Build(grid);
            return _layers != null;
        }

        private void LateUpdate()
        {
            if (!EnsureBuilt()) return;
            // Durante o giro da vista o chão ainda está no arco: o desenho volta quando ele assenta.
            var cam = CameraController.Instance;
            bool visible = cam == null || !cam.IsViewSpinning;
            foreach (var l in _layers) l.Renderer.enabled = visible;

            // A faixa nova sobe a cada quadro; o último refazer pega a altura final.
            bool animating = _grid != null && _grid.IsExpansionAnimating;
            if (animating || _wasAnimating) Rebuild();
            // Obstáculos no mapa todo: refaz quando o mapa muda (camada nova, expansão terminou, bloco caiu).
            if (_grid != null && Tuning.Get().showObstaclesAlways)
            {
                var sig = (_grid.MapBuildVersion, _grid.TerrainVersion, _grid.width, _grid.height);
                if (!animating && (sig != _blockedSig || _wasAnimating)) RefreshBlocked();
            }
            _wasAnimating = animating;
        }

        // ------------------------------------------------------------------ API

        /// <summary>Troca o conteúdo da camada por uma região (preenchimento + contorno externo).</summary>
        public void SetRegion(OverlayLayer layer, IEnumerable<Vector2Int> cells, Color fill, Color edge, bool dashed = false)
        {
            if (!EnsureBuilt()) return;
            _layers[(int)layer].Shapes.Clear();
            AddCells(layer, cells, fill, edge, dashed);
            if (layer == OverlayLayer.Zone) RefreshBlocked();
        }

        // ------------------------------------------------------------------ células bloqueadas (2026-12-20)

        /// <summary>Quão longe da zona (em células, Chebyshev) o bloqueio é pintado: o jogador vê o que o barra, sem pintar o mapa todo.</summary>
        private const int BlockedReach = 2;
        private static readonly Color BlockedFill = new Color(0.55f, 0.18f, 0.14f, 0.38f);
        private static readonly Color BlockedEdge = new Color(0.85f, 0.35f, 0.25f, 0.9f);
        /// <summary>Preenchimento dos obstáculos sem ação armada (mapa todo): mais leve, o tracejado é o que avisa.</summary>
        private static readonly Color BlockedFillIdle = new Color(0.55f, 0.18f, 0.14f, 0.18f);

        /// <summary>
        /// Pinta, ao redor da zona mostrada, as células que barram o corpo: prop vivo, parede de objeto, crista de pé.
        /// Disjunta da zona (célula da zona nunca é bloqueada para o corpo). Corpo de unidade e Muralha ficam de fora (mudam por tick).
        /// </summary>
        private void RefreshBlocked()
        {
            if (_layers == null || _grid == null) return;
            var zone = new HashSet<Vector2Int>();
            foreach (var s in _layers[(int)OverlayLayer.Zone].Shapes) foreach (var c in s.Cells) zone.Add(c);
            var blocked = new List<Vector2Int>();
            bool always = Tuning.Get().showObstaclesAlways;
            _blockedSig = (_grid.MapBuildVersion, _grid.TerrainVersion, _grid.width, _grid.height);
            if (always)
            {   // 2026-12-24 (Marcus): o tracejado só aparecia com uma ação armada; agora fica no mapa todo.
                for (int x = 0; x < _grid.width; x++)
                    for (int y = 0; y < _grid.height; y++)
                    {
                        var c = new Vector2Int(x, y);
                        if (!zone.Contains(c) && _grid.IsBlockedCell(c)) blocked.Add(c);
                    }
            }
            else if (zone.Count > 0)
            {
                var seen = new HashSet<Vector2Int>();
                foreach (var z in zone)
                    for (int dx = -BlockedReach; dx <= BlockedReach; dx++)
                        for (int dy = -BlockedReach; dy <= BlockedReach; dy++)
                        {
                            var c = new Vector2Int(z.x + dx, z.y + dy);
                            if (zone.Contains(c) || !seen.Add(c)) continue;
                            if (_grid.IsBlockedCell(c)) blocked.Add(c);
                        }
                blocked.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
            }
            var l = _layers[(int)OverlayLayer.Blocked];
            l.Shapes.Clear();
            if (blocked.Count == 0) { l.Mesh.Clear(); return; }
            l.Shapes.Add(new Shape { Cells = blocked, Fill = zone.Count > 0 ? BlockedFill : BlockedFillIdle, Edge = BlockedEdge, Dashed = true });
            RebuildLayer(l);
        }

        /// <summary>Acrescenta à camada a pegada de um corpo N×N; em cima de um objeto, na altura do topo dele.</summary>
        public void AddFootprint(OverlayLayer layer, Vector2Int anchor, int fp, Color fill, Color edge, bool dashed = false)
            => AddCells(layer, GridManager.FootprintCellsOf(anchor, fp), fill, edge, dashed, _grid != null ? _grid.BodyLift(anchor, fp) : 0f);

        /// <summary>Acrescenta à camada um conjunto de células com o próprio contorno (alpha 0 = sem contorno). <paramref name="lift"/>: altura acima do chão, em mundo.</summary>
        public void AddCells(OverlayLayer layer, IEnumerable<Vector2Int> cells, Color fill, Color edge, bool dashed = false, float lift = 0f)
        {
            if (!EnsureBuilt()) return;
            var l = _layers[(int)layer];
            l.Shapes.Add(new Shape { Cells = new List<Vector2Int>(cells), Fill = fill, Edge = edge, Dashed = dashed, Lift = lift });
            RebuildLayer(l);
        }

        public void Clear(OverlayLayer layer)
        {
            if (!EnsureBuilt()) return;
            var l = _layers[(int)layer];
            if (l.Shapes.Count == 0) return;
            l.Shapes.Clear();
            l.Mesh.Clear();
            if (layer == OverlayLayer.Zone) RefreshBlocked();
        }

        public void ClearAll()
        {
            if (!EnsureBuilt()) return;
            for (int i = 0; i < _layers.Length; i++)
                if ((OverlayLayer)i != OverlayLayer.Blocked && (OverlayLayer)i != OverlayLayer.Vision) Clear((OverlayLayer)i);   // obstáculos: o Clear(Zone) já os refaz; a visão é do PlanGhosts, que a limpa
            RefreshBlocked();
        }

        /// <summary>Células guardadas na camada (depuração e verificação).</summary>
        public int CellCount(OverlayLayer layer)
        {
            int n = 0;
            if (!EnsureBuilt()) return 0;
            foreach (var s in _layers[(int)layer].Shapes) n += s.Cells.Count;
            return n;
        }

        /// <summary>Refaz as malhas (vista girada, altura do chão mudando).</summary>
        public void Rebuild()
        {
            if (!EnsureBuilt()) return;
            foreach (var l in _layers)
                if (l.Shapes.Count > 0) RebuildLayer(l);
        }

        // ------------------------------------------------------------------ MALHA

        private void RebuildLayer(Layer layer)
        {
            _verts.Clear(); _colors.Clear(); _uv0.Clear(); _uv1.Clear(); _tris.Clear();
            float w = Tuning.Get().planOverlayEdgeWidth;
            var noDash = Vector2.zero;

            foreach (var s in layer.Shapes)
            {
                Color32 fill = ToVertex(s.Fill), edge = ToVertex(s.Edge); _lift = Vector3.up * s.Lift;
                foreach (var c in s.Cells)
                {
                    if (!_grid.IsCellDrawn(c)) continue;
                    AddQuad(c, new Vector2(c.x, c.y), new Vector2(c.x + 1, c.y),
                            new Vector2(c.x + 1, c.y + 1), new Vector2(c.x, c.y + 1), fill, noDash, true);
                }

                if (s.Edge.a <= 0f) continue;
                var flag = new Vector2(s.Dashed ? 1f : 0f, 0f);
                foreach (var e in PlanGeometry.OuterEdges(s.Cells))
                {
                    var c = e.Cell;
                    if (!_grid.IsCellDrawn(c)) continue;
                    // Faixa por dentro da célula, encostada na aresta (não passa do degrau).
                    float x0 = c.x, x1 = c.x + 1, y0 = c.y, y1 = c.y + 1;
                    if (e.Side.x > 0) x0 = x1 - w;
                    else if (e.Side.x < 0) x1 = x0 + w;
                    else if (e.Side.y > 0) y0 = y1 - w;
                    else y1 = y0 + w;
                    AddQuad(c, new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1),
                            edge, flag, e.Side.x == 0);
                }
            }

            var mesh = layer.Mesh;
            mesh.Clear();
            mesh.SetVertices(_verts);
            mesh.SetColors(_colors);
            mesh.SetUVs(0, _uv0);
            mesh.SetUVs(1, _uv1);
            mesh.SetTriangles(_tris, 0);
            mesh.RecalculateBounds();
        }

        // Cor por vértice não passa pela conversão gamma→linear (mesmo cuidado dos chunks).
        private static Color32 ToVertex(Color c)
        {
            if (QualitySettings.activeColorSpace != ColorSpace.Linear) return c;
            Color lin = c.linear; lin.a = c.a;
            return lin;
        }

        /// <summary>Quad com cantos lógicos, na altura do topo da célula. <paramref name="alongX"/>: o tracejado corre em x.</summary>
        private void AddQuad(Vector2Int cell, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color, Vector2 flag, bool alongX)
        {
            int i = _verts.Count;
            AddVertex(cell, a, color, flag, alongX);
            AddVertex(cell, b, color, flag, alongX);
            AddVertex(cell, c, color, flag, alongX);
            AddVertex(cell, d, color, flag, alongX);
            _tris.Add(i); _tris.Add(i + 1); _tris.Add(i + 2);
            _tris.Add(i); _tris.Add(i + 2); _tris.Add(i + 3);
        }

        private Vector3 _lift;   // da forma que está sendo refeita
        private void AddVertex(Vector2Int cell, Vector2 logical, Color32 color, Vector2 flag, bool alongX)
        {
            _verts.Add(_grid.CellTopCorner(cell, logical.x, logical.y) + _lift);
            _colors.Add(color);
            _uv0.Add(new Vector2(alongX ? logical.x : logical.y, 0f));
            _uv1.Add(flag);
        }
    }
}
