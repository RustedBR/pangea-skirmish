using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Terreno em malha por chunk (2026-11-29, doc "Renderização de sub-tiles").
    /// Antes: cada sub-tile tinha container + sprite de destaque + sprite de grade + bloco 3D com
    /// MaterialPropertyBlock próprio (99×90 = ~53 mil GameObjects, ~27 mil renderers, nada agrupava).
    /// Agora: uma malha por bloco de ChunkSize×ChunkSize células, cor por vértice, só faces visíveis;
    /// grade e destaques desenhados pelo shader Pangea/TerrainChunk a partir da coordenada lógica.
    /// Geometria igual à do bloco antigo: topo 0,03 abaixo do CellToWorld (World3D.BlockSink),
    /// faixa com a cor do topo e corpo com a cor de lado até −BlockBaseDepth nas bordas.
    /// </summary>
    public partial class GridManager
    {
        public const int ChunkSize = 18;
        private const float TopBandDepth = 0.18f;   // a "tampa" com cor do topo, como no bloco antigo

        private MeshFilter[,] _chunkFilters;
        private Material _chunkMaterial;
        private Texture2D _highlightTex;
        private Color32[] _highlightPixels;
        private bool _highlightDirty;

        private int ChunksX => (width + ChunkSize - 1) / ChunkSize;
        private int ChunksY => (height + ChunkSize - 1) / ChunkSize;

        /// <summary>Recria todas as malhas de terreno (build, rebuild do mapa, rotação de vista).</summary>
        private void BuildChunks()
        {
            EnsureChunkMaterial();
            if (_tilesRoot == null) return;
            DisposeChunks();
            _chunkFilters = new MeshFilter[ChunksX, ChunksY];
            for (int cx = 0; cx < ChunksX; cx++)
                for (int cy = 0; cy < ChunksY; cy++)
                    RebuildChunk(cx, cy);
        }

        /// <summary>Célula mudou (altura, terreno, vazio): refaz o chunk dela e os vizinhos que dividem face.</summary>
        private void RebuildChunksAround(int x, int y)
        {
            if (_chunkFilters == null || _chunkFilters.GetLength(0) != ChunksX || _chunkFilters.GetLength(1) != ChunksY)
            { BuildChunks(); return; }
            var done = new HashSet<Vector2Int>();
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                    var c = new Vector2Int(nx / ChunkSize, ny / ChunkSize);
                    if (done.Add(c)) RebuildChunk(c.x, c.y);
                }
        }

        private void EnsureChunkMaterial()
        {
            if (_chunkMaterial == null)
            {
                var shader = Resources.Load<Shader>("Shaders/PangeaTerrainChunk");
                if (shader == null) shader = Shader.Find("Pangea/TerrainChunk");
                _chunkMaterial = new Material(shader) { name = "TerrainChunk" };
            }
            if (_highlightTex == null || _highlightTex.width != width || _highlightTex.height != height)
            {
                if (_highlightTex != null) DestroyAsset(_highlightTex);
                _highlightTex = new Texture2D(Mathf.Max(1, width), Mathf.Max(1, height), TextureFormat.RGBA32, false, true)
                { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "TerrainHighlights" };
                _highlightPixels = new Color32[_highlightTex.width * _highlightTex.height];
                _highlightTex.SetPixels32(_highlightPixels);
                _highlightTex.Apply(false);
            }
            _chunkMaterial.SetTexture("_HighlightTex", _highlightTex);
            _chunkMaterial.SetVector("_GridSize", new Vector4(width, height, 0, 0));
            _chunkMaterial.SetColor("_LineColor", showGridLines ? gridLineColor : Color.clear);
        }

        private void RebuildChunk(int cx, int cy)
        {
            var filter = _chunkFilters[cx, cy];
            if (filter == null)
            {
                var go = new GameObject($"Chunk_{cx}_{cy}");
                go.transform.SetParent(_tilesRoot, false);
                go.transform.position = Vector3.zero;
                go.transform.rotation = Quaternion.identity;
                filter = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _chunkMaterial;
                mr.sortingOrder = World3D.MeshSortingOrder;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                filter.sharedMesh = new Mesh { name = $"TerrainChunk_{cx}_{cy}" };
                _chunkFilters[cx, cy] = filter;
            }
            var mesh = filter.sharedMesh;
            mesh.Clear();

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color32>();
            var uv0 = new List<Vector2>();
            var uv1 = new List<Vector2>();
            var tris = new List<int>();

            int x0 = cx * ChunkSize, y0 = cy * ChunkSize;
            int x1 = Mathf.Min(width, x0 + ChunkSize), y1 = Mathf.Min(height, y0 + ChunkSize);
            float baseY = -BlockBaseDepth - World3D.BlockSink;

            for (int x = x0; x < x1; x++)
            for (int y = y0; y < y1; y++)
            {
                if (_voidCells[x, y]) continue;
                // Faixa nova da expansão ainda escondida: não tem topo nem parede (aparece quando o anel dela começa).
                if (IsExpansionHidden(x, y)) continue;
                var c = World3D.TerrainColors(_terrainNames[x, y]);
                Color top = c.TryGetValue("top", out var t) ? t : Color.green;
                Color side = c.TryGetValue("side", out var s) ? s : Color.gray;
                Color sideDark = c.TryGetValue("side_dark", out var sd) ? sd : side * 0.8f;
                // Célula subindo na expansão: surge da cor do fundo conforme sobe (fora da animação, progresso = 1).
                float fade = ExpansionVisibleProgress(x, y);
                if (fade < 1f)
                {
                    top = Color.Lerp(ExpansionFadeColor, top, fade);
                    side = Color.Lerp(ExpansionFadeColor, side, fade);
                    sideDark = Color.Lerp(ExpansionFadeColor, sideDark, fade);
                }
                float topY = TopYOf(x, y);

                // Topo: cantos lógicos (x,y)…(x+1,y+1) — uv0 = coordenada lógica (grade e destaque no shader).
                AddQuad(verts, norms, cols, uv0, uv1, tris,
                    Corner(x, y, topY), Corner(x + 1, y, topY), Corner(x + 1, y + 1, topY), Corner(x, y + 1, topY),
                    Vector3.up, top, true,
                    new Vector2(x, y), new Vector2(x + 1, y), new Vector2(x + 1, y + 1), new Vector2(x, y + 1));

                // Laterais nas 4 direções lógicas: desce até o vizinho mais baixo ou até a base na borda/vazio.
                AddSide(verts, norms, cols, uv0, uv1, tris, x, y, topY, baseY, 1, 0, top, side);
                AddSide(verts, norms, cols, uv0, uv1, tris, x, y, topY, baseY, -1, 0, top, sideDark);
                AddSide(verts, norms, cols, uv0, uv1, tris, x, y, topY, baseY, 0, 1, top, sideDark);
                AddSide(verts, norms, cols, uv0, uv1, tris, x, y, topY, baseY, 0, -1, top, side);
            }

            mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetColors(cols);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        /// <summary>Altura do topo da célula no mundo, já com a subida da animação de expansão (0 fora dela).</summary>
        private float TopYOf(int x, int y)
        {
            float lift = -ExpansionRiseFrom * (1f - ExpansionVisibleProgress(x, y));
            return _heights[x, y] * _heightStep - World3D.BlockSink + lift;
        }

        private void AddSide(List<Vector3> v, List<Vector3> n, List<Color32> c, List<Vector2> u0, List<Vector2> u1, List<int> t,
                             int x, int y, float topY, float baseY, int dx, int dy, Color top, Color side)
        {
            int nx = x + dx, ny = y + dy;
            // Parede contra célula da faixa ainda escondida: só aparece quando o vizinho começa a subir.
            if (nx >= 0 && ny >= 0 && nx < width && ny < height && IsExpansionHidden(nx, ny)) return;
            float bottom = (nx < 0 || ny < 0 || nx >= width || ny >= height || _voidCells[nx, ny])
                ? baseY
                : TopYOf(nx, ny);   // com a subida da animação de expansão, a parede de costura acompanha a faixa
            if (bottom >= topY - 1e-4f) return;

            // Aresta compartilhada com o vizinho, em coordenada lógica de canto.
            Vector2 a, b;
            if (dx == 1)       { a = new Vector2(x + 1, y);     b = new Vector2(x + 1, y + 1); }
            else if (dx == -1) { a = new Vector2(x, y + 1);     b = new Vector2(x, y); }
            else if (dy == 1)  { a = new Vector2(x + 1, y + 1); b = new Vector2(x, y + 1); }
            else               { a = new Vector2(x, y);         b = new Vector2(x + 1, y); }

            Vector3 cellMid = Corner(x + 0.5f, y + 0.5f, topY);
            Vector3 edgeMid = Corner((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f, topY);
            Vector3 outward = edgeMid - cellMid; outward.y = 0f; outward.Normalize();

            float band = Mathf.Max(bottom, topY - TopBandDepth);
            AddQuad(v, n, c, u0, u1, t, Corner(a.x, a.y, topY), Corner(b.x, b.y, topY), Corner(b.x, b.y, band), Corner(a.x, a.y, band),
                    outward, top, false, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            if (band > bottom + 1e-4f)
                AddQuad(v, n, c, u0, u1, t, Corner(a.x, a.y, band), Corner(b.x, b.y, band), Corner(b.x, b.y, bottom), Corner(a.x, a.y, bottom),
                        outward, side, false, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
        }

        /// <summary>Quad com a face voltada para <paramref name="normal"/> (corrige a ordem dos triângulos).</summary>
        private static void AddQuad(List<Vector3> v, List<Vector3> n, List<Color32> c, List<Vector2> u0, List<Vector2> u1, List<int> t,
                                    Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 normal, Color color, bool isTop,
                                    Vector2 q0, Vector2 q1, Vector2 q2, Vector2 q3)
        {
            int i = v.Count;
            v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
            // Cor por vértice não passa pela conversão gamma→linear que as cores de material recebem.
            Color32 col = QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;
            var flag = new Vector2(isTop ? 1f : 0f, 0f);
            for (int k = 0; k < 4; k++) { n.Add(normal); c.Add(col); u1.Add(flag); }
            u0.Add(q0); u0.Add(q1); u0.Add(q2); u0.Add(q3);
            // Unity: frente = horário visto de fora, normal = cross(b - a, c - a).
            bool keep = Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), normal) > 0f;
            if (keep) { t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3); }
            else      { t.Add(i); t.Add(i + 2); t.Add(i + 1); t.Add(i); t.Add(i + 3); t.Add(i + 2); }
        }

        /// <summary>Canto lógico contínuo (lx, ly) → mundo, pela mesma fórmula de CellToWorld.
        /// O centro da célula (x, y) é o canto (x + 0,5, y + 0,5).</summary>
        private Vector3 Corner(float lx, float ly, float worldY)
        {
            Vector2 p = LogicalToPhysical(lx - 0.5f, ly - 0.5f, _viewOrientation);
            return new Vector3((p.x - p.y) * _halfW, worldY, -(p.x + p.y) * _halfH) + positionOffset;
        }

        /// <summary>Destrói os GameObjects e as malhas dos chunks (as malhas não somem com o GameObject).</summary>
        private void DisposeChunks()
        {
            if (_chunkFilters == null) return;
            foreach (var f in _chunkFilters)
            {
                if (f == null) continue;
                if (f.sharedMesh != null) DestroyAsset(f.sharedMesh);
                DestroyGO(f.gameObject);
            }
            _chunkFilters = null;
        }

        private static void DestroyAsset(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        // ---- Destaques (máscara 1 px por célula) ----

        private void SetHighlightPixel(Vector2Int cell, Color c)
        {
            if (_highlightPixels == null || cell.x < 0 || cell.y < 0 || cell.x >= width || cell.y >= height) return;
            if (c.a > 0.01f) c.a = Mathf.Min(c.a, 0.34f);   // mesmo limite do destaque translúcido antigo
            if (QualitySettings.activeColorSpace == ColorSpace.Linear) { float a = c.a; c = c.linear; c.a = a; }   // textura criada como linear
            _highlightPixels[cell.y * _highlightTex.width + cell.x] = c.a > 0.01f ? (Color32)c : default;
            _highlightDirty = true;
        }

        private void ApplyHighlights()
        {
            if (!_highlightDirty || _highlightTex == null) return;
            _highlightTex.SetPixels32(_highlightPixels);
            _highlightTex.Apply(false);
            _highlightDirty = false;
        }
    }
}
