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
            if (_forestAtlas == null) _forestAtlas = Resources.Load<Texture2D>("Terrain/ForestTiles");
            if (_forestAtlas != null) _chunkMaterial.SetTexture("_TileAtlas", _forestAtlas);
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
                // Tile com arte (atlas da floresta): a cor do vértice vira branco e a textura dá a cor.
                int topSlot = TileSlot(_terrainNames[x, y], x, y);
                Color lip = top;   // a "tampa" da lateral segue lisa, na cor do topo
                if (topSlot >= 0) { top = Color.white; side = Color.white; sideDark = new Color(0.82f, 0.82f, 0.82f); }
                // Célula subindo na expansão: surge da cor do fundo conforme sobe (fora da animação, progresso = 1).
                float fade = ExpansionVisibleProgress(x, y);
                if (fade < 1f)
                {
                    lip = Color.Lerp(ExpansionFadeColor, lip, fade);
                    top = Color.Lerp(ExpansionFadeColor, top, fade);
                    side = Color.Lerp(ExpansionFadeColor, side, fade);
                    sideDark = Color.Lerp(ExpansionFadeColor, sideDark, fade);
                }
                float topY = SkinYOf(x, y);
                bool ramp = IsRamp(x, y);
                // Rampa: cada canto do topo na média das células que o dividem (o vizinho rampa usa o mesmo canto: sem degrau).
                float y00 = ramp ? CornerY(x, y, topY) : topY, y10 = ramp ? CornerY(x + 1, y, topY) : topY;
                float y11 = ramp ? CornerY(x + 1, y + 1, topY) : topY, y01 = ramp ? CornerY(x, y + 1, topY) : topY;
                Vector3 c00 = Corner(x, y, y00), c10 = Corner(x + 1, y, y10), c11 = Corner(x + 1, y + 1, y11), c01 = Corner(x, y + 1, y01);
                Vector3 up = ramp ? Vector3.Cross(c01 - c00, c10 - c00).normalized : Vector3.up;
                if (up.y < 0f) up = -up;

                // Topo: cantos lógicos (x,y)…(x+1,y+1) — uv0 = coordenada lógica (grade e destaque no shader).
                AddQuad(verts, norms, cols, uv0, uv1, tris, c00, c10, c11, c01, up, top, true,
                    new Vector2(x, y), new Vector2(x + 1, y), new Vector2(x + 1, y + 1), new Vector2(x, y + 1), topSlot);

                // Laterais nas 4 direções lógicas: desce até o vizinho mais baixo ou até a base na borda/vazio.
                int sideSlot = topSlot >= 0 ? SideSlot : -1;
                for (int k = 0; k < 4; k++)
                {
                    int dx = k == 0 ? 1 : k == 1 ? -1 : 0, dy = k == 2 ? 1 : k == 3 ? -1 : 0;
                    Color body = (k == 0 || k == 3) ? side : sideDark;
                    int nx = x + dx, ny = y + dy;
                    bool nRamp = nx >= 0 && ny >= 0 && nx < width && ny < height && IsRamp(nx, ny);
                    if (ramp || nRamp) AddSlopedSide(verts, norms, cols, uv0, uv1, tris, x, y, dx, dy, ramp, topY, baseY, body, sideSlot);
                    else AddSide(verts, norms, cols, uv0, uv1, tris, x, y, topY, baseY, dx, dy, lip, body, sideSlot);
                }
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

        /// <summary>Altura do chão desenhado: embaixo da Muralha o terreno fica como era, e o bloco tem malha própria (DashFx.Walls).</summary>
        private float SkinYOf(int x, int y) => GroundHeight(x, y) * _heightStep - World3D.BlockSink - ExpansionRiseFrom * (1f - ExpansionVisibleProgress(x, y));

        /// <summary>Altura do topo da célula no mundo, já com a subida da animação de expansão (0 fora dela).</summary>
        private float TopYOf(int x, int y)
        {
            float lift = -ExpansionRiseFrom * (1f - ExpansionVisibleProgress(x, y));
            return _heights[x, y] * _heightStep - World3D.BlockSink + lift;
        }

        private void AddSide(List<Vector3> v, List<Vector3> n, List<Color32> c, List<Vector2> u0, List<Vector2> u1, List<int> t,
                             int x, int y, float topY, float baseY, int dx, int dy, Color top, Color side, int slot = -1)
        {
            int nx = x + dx, ny = y + dy;
            // Parede contra célula da faixa ainda escondida: só aparece quando o vizinho começa a subir.
            if (nx >= 0 && ny >= 0 && nx < width && ny < height && IsExpansionHidden(nx, ny)) return;
            float bottom = (nx < 0 || ny < 0 || nx >= width || ny >= height || _voidCells[nx, ny])
                ? baseY
                : SkinYOf(nx, ny);   // com a subida da animação de expansão, a parede de costura acompanha a faixa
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
            {
                // Faixa de terra em camadas: uv0 = (posição ao longo da borda, profundidade abaixo do topo), em células e mundo.
                float sa = a.x + a.y, sb = b.x + b.y;
                float d0 = topY - band, d1 = topY - bottom;
                AddQuad(v, n, c, u0, u1, t, Corner(a.x, a.y, band), Corner(b.x, b.y, band), Corner(b.x, b.y, bottom), Corner(a.x, a.y, bottom),
                        outward, side, false, new Vector2(sa, d0), new Vector2(sb, d0), new Vector2(sb, d1), new Vector2(sa, d1), slot);
            }
        }

        // ---------------- rampas (topo inclinado; 2026-12-19, gerador da floresta) ----------------

        /// <summary>
        /// Altura de um canto lógico (i,j) na rampa: média dos topos das até 4 células que o dividem, só das que estão
        /// a um degrau subível (≤ 2) de <paramref name="refY"/> — o pé de um penhasco não puxa a rampa para cima.
        /// </summary>
        private float CornerY(int i, int j, float refY)
        {
            float sum = 0f; int n = 0; float lim = 2f * _heightStep + 1e-3f;
            for (int cx = i - 1; cx <= i; cx++)
                for (int cy = j - 1; cy <= j; cy++)
                {
                    if (cx < 0 || cy < 0 || cx >= width || cy >= height || _voidCells[cx, cy]) continue;
                    float ty = SkinYOf(cx, cy);
                    if (Mathf.Abs(ty - refY) > lim) continue;
                    sum += ty; n++;
                }
            return n > 0 ? sum / n : refY;
        }

        /// <summary>Altura do topo de uma célula num canto lógico (rampa: o canto médio; plana: o topo dela).</summary>
        private float TopAtCorner(int cx, int cy, int i, int j, float baseY)
        {
            if (cx < 0 || cy < 0 || cx >= width || cy >= height || _voidCells[cx, cy] || IsExpansionHidden(cx, cy)) return baseY;
            return IsRamp(cx, cy) ? CornerY(i, j, SkinYOf(cx, cy)) : SkinYOf(cx, cy);
        }

        /// <summary>
        /// Lateral entre células onde uma delas é rampa: desce, em cada ponta da aresta, do meu topo até o do vizinho
        /// (pode virar triângulo). Sem a "tampa" lisa das laterais retas.
        /// </summary>
        private void AddSlopedSide(List<Vector3> v, List<Vector3> n, List<Color32> c, List<Vector2> u0, List<Vector2> u1, List<int> t,
                                   int x, int y, int dx, int dy, bool ramp, float topY, float baseY, Color side, int slot)
        {
            int nx = x + dx, ny = y + dy;
            if (nx >= 0 && ny >= 0 && nx < width && ny < height && IsExpansionHidden(nx, ny)) return;
            Vector2Int a, b;
            if (dx == 1)       { a = new Vector2Int(x + 1, y);     b = new Vector2Int(x + 1, y + 1); }
            else if (dx == -1) { a = new Vector2Int(x, y + 1);     b = new Vector2Int(x, y); }
            else if (dy == 1)  { a = new Vector2Int(x + 1, y + 1); b = new Vector2Int(x, y + 1); }
            else               { a = new Vector2Int(x, y);         b = new Vector2Int(x + 1, y); }
            float ya = ramp ? CornerY(a.x, a.y, topY) : topY, yb = ramp ? CornerY(b.x, b.y, topY) : topY;
            float na = TopAtCorner(nx, ny, a.x, a.y, baseY), nb = TopAtCorner(nx, ny, b.x, b.y, baseY);
            if (ya <= na + 1e-4f && yb <= nb + 1e-4f) return;
            float ba = Mathf.Min(ya, na), bb = Mathf.Min(yb, nb);
            Vector3 cellMid = Corner(x + 0.5f, y + 0.5f, topY);
            Vector3 edgeMid = Corner((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f, topY);
            Vector3 outward = edgeMid - cellMid; outward.y = 0f; outward.Normalize();
            float sa = a.x + a.y, sb = b.x + b.y;
            AddQuad(v, n, c, u0, u1, t, Corner(a.x, a.y, ya), Corner(b.x, b.y, yb), Corner(b.x, b.y, bb), Corner(a.x, a.y, ba),
                    outward, side, false, new Vector2(sa, 0f), new Vector2(sb, 0f), new Vector2(sb, yb - bb), new Vector2(sa, ya - ba), slot);
        }

        // ---------------- tiles com arte (atlas 8×4 de 128 px; 2026-12-19, recortado do PDF do Mario) ----------------
        private const int SideSlot = 24;   // linha de baixo do atlas: a faixa de terra em camadas
        private static Texture2D _forestAtlas;

        /// <summary>
        /// Slot do atlas para o topo da célula (−1 = cor lisa, terreno antigo). A variação (8 por tipo) sai de um hash
        /// da célula: só visual, não entra no lockstep.
        /// </summary>
        private static int TileSlot(string terrain, int x, int y)
        {
            if (string.IsNullOrEmpty(terrain) || !terrain.StartsWith("forest_")) return -1;
            int row = terrain == "forest_dirt" ? 0 : terrain == "forest_mossdirt" ? 1 : terrain == "forest_moss" ? 2 : -1;
            if (row < 0) return -1;
            unchecked
            {
                uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                // Giro de 90° e espelho por célula (8 jeitos): os traços do musgo da arte não apontam todos para o mesmo
                // lado (2026-12-19, Marcus: "todas as gramas na mesma direção"). Vai no slot como slot + 32 × orientação.
                int orient = (int)((h >> 3) & 7u);
                return row * 8 + (int)(h & 7u) + 32 * orient;
            }
        }

        /// <summary>Quad com a face voltada para <paramref name="normal"/> (corrige a ordem dos triângulos).</summary>
        private static void AddQuad(List<Vector3> v, List<Vector3> n, List<Color32> c, List<Vector2> u0, List<Vector2> u1, List<int> t,
                                    Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 normal, Color color, bool isTop,
                                    Vector2 q0, Vector2 q1, Vector2 q2, Vector2 q3, int slot = -1)
        {
            int i = v.Count;
            v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
            // Cor por vértice não passa pela conversão gamma→linear que as cores de material recebem.
            Color32 col = QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;
            var flag = new Vector2(isTop ? 1f : 0f, slot);   // uv1.y = slot do atlas (−1 = sem textura)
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
