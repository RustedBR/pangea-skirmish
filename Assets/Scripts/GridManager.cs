using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Grid isométrico 2D (sprites em z=0, câmera ortográfica 2D).
    /// Conversões grid↔mundo isométricas com elevação por célula. A LÓGICA de
    /// footprint/reachable/overlap é independente do render (coords col,row).
    /// </summary>
    public partial class GridManager : MonoBehaviour
    {
        public int width = 20;
        public int height = 20;
        public float tileSize = 1f;

        [Header("Isometrico")]
        public IsoConfig iso;
        public TileDatabase tileDatabase;

        [Header("Cores do tile (highlight)")]
        public Color highlightColor = new Color(0.35f, 0.85f, 0.45f);
        public Color bonusHighlightColor = new Color(0.90f, 0.75f, 0.30f);

        [Header("Tile Rendering")]
        public bool useAtlasSprites = true; // false = bloco gerado; true = atlas TinyTactics
        // Nome do sprite de grama plana (fallback quando não há terreno definido)
        private const string DEFAULT_TERRAIN = "grass_tile_full";

        [Header("Tile Alignment (debug)")]
        public Vector2 spritePivot = new Vector2(0.5f, 0.75f);  // Pivot do sprite no losango
        public Vector3 positionOffset = Vector3.zero;  // Offset de posição dos tiles
        public float spriteScale = 1f;  // Scale do sprite
        public bool useDebugGridSprite = false;  // Ativar sprite de debug com grid

        [Header("Grid Lines")]
        public bool showGridLines = true;
        public Color gridLineColor = new Color(1f, 1f, 1f, 0.25f);

        private bool _lastDebugState = false;

        // ── ROTAÇÃO DE VISTA (2026-07-20, reescrito) ──
        // A rotação de vista NÃO gira mais nenhum transform físico (nem câmera,
        // nem grid): é uma REINDEXAÇÃO LÓGICA. O losango na tela nunca muda de
        // tamanho/orientação física — Q/E troca qual célula de dados (terreno,
        // altura, unidade) aparece em cada posição física fixa, exatamente como
        // jogos isométricos clássicos (SimCity, tactics RPGs) fazem: a rotação é
        // aplicada nas COORDENADAS antes de projetar, não no mundo 3D.
        // _viewOrientation ∈ {0,90,180,270}. CellToWorld/AnchorToWorldCenter
        // aplicam essa transformação às coordenadas ANTES da fórmula isométrica;
        // WorldToCellBase aplica a transformação INVERSA no resultado. Ver
        // ApplyOrientation. _gridRig continua existindo só como pivot/pai
        // organizacional (rotation sempre identity agora).
        private Transform _gridRig;
        private int _viewOrientation; // 0/90/180/270

        public MapData sourceMap;        // se != null, Build() usa este mapa em vez do platô hardcoded
        private string[,] _terrainNames;  // nome do sprite de terreno por célula (atlas)
        private string[,] _objectNames;    // nome do objeto por célula (1 por célula) ou "" vazio
        private bool[,] _voidCells;      // cells vazias (não renderiza, sem colisão)
        private Transform _tilesRoot;      // raiz dos tiles de terreno
        private Transform _objectsRoot;    // raiz dos objetos overlay

        private SpriteRenderer[,] _tiles;
        private SpriteRenderer[,] _objectSprites;
        private Color[,] _baseColors;
        private int[,] _heights;
        private Sprite _blockSprite;
        private static Sprite _gridLineSprite;

        private float _halfW = 1.0f;   // meia-largura do losango (unidades)
        private float _halfH = 0.5f;   // meia-altura do losango (unidades)

        // Rotação do MAPA: aplicada no _gridRig (eixo Z do mundo), NÃO na câmera.
        // Assim o losango 2:1 não deforma, o plano não sobe e os tiles giram
        // de fato no world space (Caminho 3, 2026-07-14).
        private static GridManager _instance;
        public static GridManager Instance => _instance;
        /// <summary>
        /// Pivot de rotação do mapa (Caminho 3, 2026-07-14). As unidades e labels
        /// devem ser filhos DESTE transform p/ acompanhar a posição do tile ao girar
        /// o grid, mas seus sprites cancelam a rotação do pai (ficam em pé).
        /// </summary>
        public Transform GridRig => _gridRig;
        private float _heightStep = 0.5f;

        // Camada unificada de Colisão & Ocupação (Parte A). Data-only, alimentada aqui.
        private CollisionGrid _collision;
        // Lazy getter (GDD-028): em testes EditMode o AddComponent não roda Awake, então
        // _collision ficava null e os testes de colisão estouravam NRE. Inicializa sob demanda.
        public CollisionGrid Collision
        {
            get
            {
                if (_collision == null)
                {
                    _collision = new CollisionGrid();
                    if (width > 0 && height > 0) _collision.SyncFrom(this);
                }
                return _collision;
            }
        }

        private readonly List<Vector2Int> _highlighted = new List<Vector2Int>();
        private readonly Dictionary<Vector2Int, SpriteRenderer> _highlightBorders = new();

        public float HalfW => _halfW;
        public float HalfH => _halfH;
        public Sprite BlockSprite => _blockSprite;

        private void Awake()
        {
            _instance = this;
            _collision = new CollisionGrid();
            // Cores vindas do GameTuning (o componente é criado em runtime — os defaults
            // dos campos serializados nunca são editados via Inspector).
            var T = Tuning.Get();
            highlightColor = T.reachHighlightColor;
            bonusHighlightColor = T.bonusHighlightColor;
            gridLineColor = T.gridLineColor;

            if (iso == null) iso = ScriptableObject.CreateInstance<IsoConfig>();
            if (tileDatabase == null) tileDatabase = GetComponent<TileDatabase>();
            if (tileDatabase == null) tileDatabase = gameObject.AddComponent<TileDatabase>();

            _halfW = tileSize * iso.TileUnitsW * 0.5f;
            _halfH = tileSize * iso.TileUnitsH * 0.5f;
            _heightStep = iso.heightStep;
            Debug.Log($"[Grid:Awake] tileSize={tileSize} TileUnitsW={iso.TileUnitsW} TileUnitsH={iso.TileUnitsH} -> _halfW={_halfW} _halfH={_halfH} _heightStep={_heightStep} useAtlasSprites={useAtlasSprites} useDebugGridSprite={useDebugGridSprite}");

            // Gerar sprite fallback enquanto TileDatabase está em debug
            BuildBlockSprite();
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        // ---- Grid Lines: contorno losango isométrico ----
        private static Sprite GetGridLineSprite()
        {
            if (_gridLineSprite != null) return _gridLineSprite;

            const int S = 32;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };

            // Transparente por padrão
            for (int i = 0; i < S * S; i++) tex.SetPixel(i % S, i / S, Color.clear);

            Color line = Color.white;

            // Bordas do losango do topo (32x32): (0,24)→(16,32)→(32,24)→(16,16)→(0,24)
            DrawEdge(tex, 0, 24, 16, 32, line);
            DrawEdge(tex, 16, 32, 32, 24, line);
            DrawEdge(tex, 32, 24, 16, 16, line);
            DrawEdge(tex, 16, 16, 0, 24, line);

            tex.Apply();
            _gridLineSprite = Sprite.Create(tex, new Rect(0, 0, S, S),
                new Vector2(0.5f, 0.75f), 16);
            _gridLineSprite.name = "GridLineOverlay";
            return _gridLineSprite;
        }

        private static void DrawEdge(Texture2D tex, int x0, int y0, int x1, int y1, Color c)
        {
            int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            int steps = Mathf.Max(dx, -dy) + 1;
            for (int i = 0; i <= steps; i++)
            {
                if (x0 >= 0 && x0 < tex.width && y0 >= 0 && y0 < tex.height)
                    tex.SetPixel(x0, y0, c);
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        public bool IsVoid(int x, int y)
        {
            if (_voidCells == null) return false;
            if (x < 0 || y < 0 || x >= width || y >= height) return true;
            return _voidCells[x, y];
        }

        public void SetVoid(int x, int y, bool v)
        {
            if (_voidCells == null || x < 0 || y < 0 || x >= width || y >= height) return;
            _voidCells[x, y] = v;
        }

        // ---- Bloco gerado: tile isométrico com topo de grama verde ----
        private void BuildBlockSprite()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < S * S; i++) tex.SetPixel(i % S, i / S, Color.clear);

            Vector2[] top   = { new(0,48), new(32,64), new(64,48), new(32,32) };
            Vector2[] left  = { new(0,48), new(32,32), new(32,16), new(0,32) };
            Vector2[] right = { new(64,48), new(32,32), new(32,16), new(64,32) };

            Color cTop   = new Color(0.30f, 0.62f, 0.22f); // verde grama
            Color cLeft  = new Color(0.42f, 0.28f, 0.14f); // terra média
            Color cRight = new Color(0.28f, 0.17f, 0.08f); // terra escura

            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                if (InConvex(p, top))        tex.SetPixel(x, y, cTop);
                else if (InConvex(p, left))  tex.SetPixel(x, y, cLeft);
                else if (InConvex(p, right)) tex.SetPixel(x, y, cRight);
            }
            tex.Apply();
            _blockSprite = Sprite.Create(tex, new Rect(0, 0, S, S),
                spritePivot, iso.pixelsPerUnit);
        }

        private static bool InConvex(Vector2 p, Vector2[] poly)
        {
            bool pos = false, neg = false;
            for (int i = 0; i < poly.Length; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Length];
                float cross = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
                if (cross > 0.0001f) pos = true;
                else if (cross < -0.0001f) neg = true;
                if (pos && neg) return false;
            }
            return true;
        }

        /// <summary>
        /// Destrói respeitando o modo do editor. Fora do Play mode o Unity recusa
        /// Object.Destroy e loga erro — o que aparecia ao reconstruir o grid a partir
        /// de ferramentas de editor e de testes EditMode.
        /// </summary>
        private static void DestroyGO(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
        }

        /// <summary>
        /// SpriteRenderer do topo do tile (null em célula vazia/void ou fora da
        /// faixa). Exposto para efeitos visuais — ver TileSweep.
        /// </summary>
        public SpriteRenderer TileRendererAt(int x, int y)
        {
            if (_tiles == null) return null;
            if (x < 0 || y < 0 || x >= width || y >= height) return null;
            return _tiles[x, y];
        }

        public int HeightAt(int x, int y)
        {
            if (_heights == null) return 0;
            x = Mathf.Clamp(x, 0, width - 1);
            y = Mathf.Clamp(y, 0, height - 1);
            return _heights[x, y];
        }

        public string GetTerrainName(int x, int y)
        {
            if (_terrainNames == null) return DEFAULT_TERRAIN;
            x = Mathf.Clamp(x, 0, width - 1); y = Mathf.Clamp(y, 0, height - 1);
            var n = _terrainNames[x, y];
            return string.IsNullOrEmpty(n) ? DEFAULT_TERRAIN : n;
        }

        public string GetObjectName(int x, int y)
        {
            if (_objectNames == null) return "";
            x = Mathf.Clamp(x, 0, width - 1); y = Mathf.Clamp(y, 0, height - 1);
            return _objectNames[x, y] ?? "";
        }

        public int GetHeight(int x, int y)
        {
            if (_heights == null) return 0;
            x = Mathf.Clamp(x, 0, width - 1); y = Mathf.Clamp(y, 0, height - 1);
            return _heights[x, y];
        }

        // Edita uma célula em runtime (usado pelo editor de terreno do Sandbox).
        // Terreno (nome) + objeto (nome) são camadas independentes.
        // objectName == "" ou null → remove o objeto da célula.
        public void SetCell(int x, int y, string terrainName, int cellHeight, string objectName, bool isVoid = false)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            int oldHeight = _heights[x, y];

            if (isVoid)
            {
                _voidCells[x, y] = true;
                _terrainNames[x, y] = "";
                _objectNames[x, y] = "";
                DestroyObjectAt(x, y);
                SetHighlightPixel(new Vector2Int(x, y), Color.clear); ApplyHighlights();
                RebuildChunksAround(x, y);
                if (_collision != null) _collision.SetWalkable(x, y, false);
                return;
            }

            _voidCells[x, y] = false;
            _heights[x, y] = cellHeight;
            _terrainNames[x, y] = string.IsNullOrEmpty(terrainName) ? DEFAULT_TERRAIN : terrainName;
            _objectNames[x, y] = objectName ?? "";

            // Parte A: manter a camada de colisão sincronizada
            if (_collision != null)
            {
                bool walkable = (string.IsNullOrEmpty(_objectNames[x, y]) || !IsObjectWall(_objectNames[x, y])) && !IsPropBlocked(x, y);
                _collision.SetWalkable(x, y, walkable);
                _collision.SetZLevel(x, y, cellHeight);
            }

            // Terreno em chunk: refaz o chunk da célula e os vizinhos que dividem face com ela.
            RebuildChunksAround(x, y);

            // (Re)construir objeto overlay
            RefreshObjectAt(x, y);
        }

        // Retorna se o objeto nomeado é parede (bloqueia a célula).
        private bool IsObjectWall(string objectName)
        {
            var def = tileDatabase != null ? tileDatabase.GetDef(objectName) : null;
            return def != null && def.isWall;
        }

        // Cria/atualiza o sprite de objeto acima do terreno (z = HeightAt).
        private void RefreshObjectAt(int x, int y)
        {
            var name = GetObjectName(x, y);
            DestroyObjectAt(x, y);
            if (string.IsNullOrEmpty(name) || tileDatabase == null) return;

            if (_objectsRoot == null)
            {
                _objectsRoot = new GameObject("Objects").transform;
                _objectsRoot.SetParent(_gridRig != null ? _gridRig : transform, false);
            }

            var go = new GameObject($"Obj_{x}_{y}");
            go.transform.SetParent(_objectsRoot, false);
            // CellToWorld já inclui a altura (HeightAt * _heightStep) → está no topo do tile.
            // Não somar _heights de novo (senão a árvore sobe o dobro).
            var top = CellToWorld(new Vector2Int(x, y)) + positionOffset;
            go.transform.position = top;
            go.transform.localScale = new Vector3(spriteScale, spriteScale, 1f);
            go.transform.rotation = World3D.CamRotation; // sprite em pé (billboard fixo)
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = tileDatabase.GetTile(name) ?? _blockSprite;
            sr.sortingOrder = (x + y) * 4 + 2; // acima do terreno
            sr.color = Color.white;
            _objectSprites[x, y] = sr;
        }

        private void DestroyObjectAt(int x, int y)
        {
            var sr = _objectSprites != null ? _objectSprites[x, y] : null;
            if (sr != null) { DestroyGO(sr.gameObject); _objectSprites[x, y] = null; }
        }

        /// <summary>
        /// Atualiza as faces laterais de um tile empilhado.
        /// Usa a "face lateral" recortada do sprite do tile (metade inferior do
        /// losango) empilhada N vezes conforme a altura — efeito de cubo com
        /// textura real, sem buraco entre o chão e o topo.
        /// </summary>
        private void UpdateSideFaces(int x, int y, int height)
        {
            // Mundo 3D: as laterais são a própria malha do bloco.
            RefreshBlock(x, y);
        }

        // ------------------------------------------------------------------ MUNDO 3D

        private static Sprite _tileFillSprite;
        /// <summary>Losango cheio (mesma geometria do contorno da grade) usado como camada de destaque.</summary>
        private static Sprite GetTileFillSprite()
        {
            if (_tileFillSprite != null) return _tileFillSprite;
            const int S = 32;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int py = 0; py < S; py++)
            for (int px = 0; px < S; px++)
            {
                float dx = Mathf.Abs(px + 0.5f - 16f) / 16f;
                float dy = Mathf.Abs(py + 0.5f - 24f) / 8f;
                tex.SetPixel(px, py, dx + dy <= 1f ? Color.white : Color.clear);
            }
            tex.Apply();
            _tileFillSprite = Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.75f), 16);
            _tileFillSprite.name = "TileFill";
            return _tileFillSprite;
        }

        /// <summary>
        /// Converte o "Top" recém-criado em camada de destaque (losango transparente, deitado
        /// e esticado para virar o quadrado do tile) e cria o bloco 3D do terreno.
        /// </summary>
        private void FinishTile3D(GameObject topGo, SpriteRenderer sr, int x, int y)
        {
            topGo.transform.localScale = new Vector3(spriteScale, spriteScale * World3D.GroundStretch, 1f);
            sr.sprite = GetTileFillSprite();
            sr.color = Color.clear;
            sr.enabled = false;   // destaque invisível: 900 sprites a menos por quadro (liga ao destacar)
            _tiles[x, y] = sr;
            _baseColors[x, y] = Color.clear;
            RefreshBlock(x, y);
        }

        /// <summary>Cria/atualiza o bloco 3D da célula: tamanho pela altura, cor pelo terreno.</summary>
        private void RefreshBlock(int x, int y)
        {
            var sr = _tiles != null ? _tiles[x, y] : null;
            if (sr == null || sr.transform.parent == null) return;
            var tileGo = sr.transform.parent;

            var block = tileGo.Find("Block");
            if (block == null)
            {
                var go = World3D.Spawn("TerrainBlock", tileGo);
                if (go == null) return;
                go.name = "Block";
                block = go.transform;
                block.localRotation = Quaternion.Euler(0f, 45f, 0f);
            }
            float side  = _halfW * Mathf.Sqrt(2f);                       // lado do quadrado do tile
            float depth = HeightAt(x, y) * _heightStep + BlockBaseDepth; // o modelo tem 1 de altura
            block.localPosition = new Vector3(0f, -World3D.BlockSink, 0f);
            block.localScale = new Vector3(side, depth, side);
            World3D.Paint(block, World3D.TerrainColors(_terrainNames[x, y]), Color.white);
        }

        /// <summary>Quanto o bloco desce abaixo do nível 0 (base visível nas bordas do mapa).</summary>
        private const float BlockBaseDepth = 1.5f;

        private void BuildSingleTile(int x, int y)
        {
            if (_tilesRoot == null)
            {
                _tilesRoot = new GameObject("Tiles").transform;
                if (_gridRig == null)
            {
                var center = CellToWorld(new Vector2Int(width / 2, height / 2));
                var rigGo = new GameObject("GridRig");
                rigGo.transform.position = center;
                _gridRig = rigGo.transform;
            }
            _tilesRoot.SetParent(_gridRig, false);
            }

            var go = new GameObject($"Tile_{x}_{y}");
            go.transform.SetParent(_tilesRoot, false);
            go.transform.position = CellToWorld(new Vector2Int(x, y)) + positionOffset;

            // Migração XY→XZ (2026-07-20): o sprite do tile é o TOPO do chão, então
            // precisa ficar DEITADO no plano XZ (rotação -90° em X). O `go` vira um
            // container neutro no chão; o SpriteRenderer vive num filho "Top" deitado.
            // As SideFaces (filhas do `go`, em pé no Y) formam as laterais 3D.
            var topGo = new GameObject("Top");
            topGo.transform.SetParent(go.transform, false);
            topGo.transform.localPosition = Vector3.zero;
            topGo.transform.localScale = new Vector3(spriteScale, spriteScale, 1f);
            // Revertido (2026-07-20): billboard (só cancela yaw, mantém pitch zero)
            // deixava o sprite "em pé" tipo parede em vez de deitado no chão —
            // criava efeito de escada cumulativa. Tile de chão continua deitado
            // no XZ; só a malha (halfW=halfH) resolve a distorção ao girar.
            topGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);

            var sr = topGo.AddComponent<SpriteRenderer>();
            Sprite tileSprite = null;
            if (useDebugGridSprite)
                tileSprite = DebugGridSprite.CreateGridDebugSprite();
            else if (useAtlasSprites && tileDatabase != null)
                tileSprite = tileDatabase.GetTile(_terrainNames[x, y]);
            if (tileSprite == null) tileSprite = _blockSprite;

            sr.sprite = tileSprite;
            sr.sortingOrder = (x + y) * 4;
            FinishTile3D(topGo, sr, x, y);

            if (showGridLines)
            {
                // Contorno do losango do topo: vive no topGo (já deitado no XZ).
                var lineGo = new GameObject("GridLine");
                lineGo.transform.SetParent(topGo.transform, false);
                var lineSr = lineGo.AddComponent<SpriteRenderer>();
                lineSr.sprite = GetGridLineSprite();
                lineSr.sortingOrder = sr.sortingOrder + 2;
                lineSr.color = gridLineColor;
            }

            // Adicionar faces laterais se tile já está empilhado
            int h = _heights[x, y];
            if (h > 0)
                UpdateSideFaces(x, y, h);

            // Objeto overlay (se houver)
            RefreshObjectAt(x, y);
        }

        // Copia o terreno atual para um MapData (flatten). units NÃO é tocado aqui.
        public void ExportTerrain(MapData map)
        {
            map.width = width; map.height = height;
            map.terrainNames = new string[width * height];
            map.heights     = new int[width * height];
            map.voidCells   = new bool[width * height];
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                int f = x * height + y;             // MESMA fórmula de MapData.Flat
                map.terrainNames[f] = _terrainNames[x, y];
                map.heights[f]     = _heights[x, y];
                map.voidCells[f]   = _voidCells[x, y];
            }
            map.props = ExportProps();
            ExportRelief(map);
        }

        /// <summary>
        /// Exporta o estado atual do grid para um novo MapData (sem tocar na lista de units).
        /// </summary>
        public MapData ExportToMapData()
        {
            var map = new MapData();
            map.width = width;
            map.height = height;
            ExportTerrain(map);
            return map;
        }

        /// <summary>
        /// Expande o grid numa direção (dirX/dirY = -1, 0 ou 1).
        /// Cria novo MapData maior, copia dados existentes com offset, reconstrói tudo.
        /// Retorna o novo MapData ou null se falhar.
        /// </summary>
        public MapData Expand(int dirX, int dirY)
        {
            int newW = width + (dirX != 0 ? 1 : 0);
            int newH = height + (dirY != 0 ? 1 : 0);

            Debug.Log($"[GridManager] Expand: {width}x{height} → {newW}x{newH} (dir={dirX},{dirY})");

            // Calcular offset: se dirX=-1, dados existentes deslocam +1 no novo array
            int offX = dirX < 0 ? 1 : 0;
            int offY = dirY < 0 ? 1 : 0;

            // Criar novo MapData
            var newMap = new MapData();
            newMap.width = newW;
            newMap.height = newH;
            newMap.terrainNames = new string[newW * newH];
            newMap.heights = new int[newW * newH];
            newMap.voidCells = new bool[newW * newH];

            // Preencher tudo como void
            for (int i = 0; i < newW * newH; i++)
            {
                newMap.voidCells[i] = true;
                newMap.heights[i] = 0;
                newMap.terrainNames[i] = "";
            }

            // Copiar dados existentes com offset
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                int nx = x + offX;
                int ny = y + offY;
                int nf = nx * newH + ny;
                int of = x * height + y;
                newMap.terrainNames[nf] = _terrainNames[x, y];
                newMap.heights[nf] = _heights[x, y];
                newMap.voidCells[nf] = _voidCells[x, y];
            }

            newMap.props = ExportProps(offX, offY);
            Debug.Log($"[GridManager] Expand: dados copiados com offset ({offX},{offY})");

            // Reconstruir grid
            RebuildFromMap(newMap);

            return newMap;
        }

        /// <summary>
        /// Reconstrói o grid a partir de um MapData (destrói sprites antigos, recria arrays).
        /// </summary>
        public void RebuildFromMap(MapData map)
        {
            Debug.Log($"[GridManager] RebuildFromMap: {map.width}x{map.height}");
            // Qualquer animação de expansão em curso fica obsoleta: cancela e limpa o progresso (senão reaplica sobre o mapa novo).
            _expansionRun++;
            _expansionProgress = null;

            // Destruir tiles existentes.
            // Fix (2026-07-30): usava transform.Find("Tiles"), mas o root dos tiles é
            // filho do _gridRig (que fica na raiz do mundo), não deste GameObject —
            // o Find retornava null SEMPRE e o grid antigo vazava, ficando desenhado
            // por baixo do novo a cada expansão de mapa.
            DisposeChunks();
            if (_tilesRoot != null) DestroyGO(_tilesRoot.gameObject);
            _tilesRoot = null;
            if (_objectsRoot != null) DestroyGO(_objectsRoot.gameObject);
            _objectsRoot = null;
            if (_propsRoot != null) DestroyGO(_propsRoot.gameObject);
            _propsRoot = null;
            _highlightBorders.Clear();
            _highlighted.Clear();

            // Atualizar dimensões
            width = map.width;
            height = map.height;
            MapBuildVersion++;

            // Recriar arrays
            _tiles = new SpriteRenderer[width, height];
            _objectSprites = new SpriteRenderer[width, height];
            _baseColors = new Color[width, height];
            _heights = new int[width, height];
            _terrainNames = new string[width, height];
            _objectNames = new string[width, height];
            _voidCells = new bool[width, height];

            // Copiar dados do MapData
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                _heights[x, y] = map.HeightAt(x, y);
                _terrainNames[x, y] = map.TerrainAt(x, y);
                _objectNames[x, y] = map.ObjectAt(x, y);
                // Fix (2026-07-30): lia de `sourceMap` — o CAMPO — em vez do `map`
                // recebido por parâmetro (regressão do commit a1a1633). No Sandbox
                // sourceMap é null, então expandir o grid lançava NullReferenceException
                // AQUI, depois de width/height já terem mudado e os arrays já terem
                // sido realocados: o grid ficava meio-construído (arrays novos vazios,
                // sprites antigos ainda na cena) e o editor de mapas parava de
                // responder. Com um sourceMap de dimensões antigas seria
                // IndexOutOfRange em vez de NRE.
                _voidCells[x, y] = map.IsVoid(x, y);
            }

            LoadRelief(map);
            LoadProps(map);   // antes da colisão: ela lê o bloqueio dos props
            RestoreWalls();   // o mapa novo traz o chão de baixo da Muralha

            // Parte A: sincronizar camada de colisão/ocupação com o terreno
            Collision.SyncFrom(this); // GDD-028: garante a camada de colisão mesmo sem Awake (EditMode)

            // Reconstruir sprites
            _tilesRoot = new GameObject("Tiles").transform;
            if (_gridRig == null)
            {
                var center = CellToWorld(new Vector2Int(width / 2, height / 2));
                var rigGo = new GameObject("GridRig");
                rigGo.transform.position = center;
                _gridRig = rigGo.transform;
            }
            _tilesRoot.SetParent(_gridRig, false);
            var gridLineSprite = showGridLines ? GetGridLineSprite() : null;

            // Terreno em malha por chunk (GridManager.Chunks): sem GameObject por célula.
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                if (_voidCells[x, y]) continue;
                RefreshObjectAt(x, y);   // objetos de célula (árvore, pedra) seguem como sprite próprio
            }
            BuildChunks();
            BuildProps();
        }

        public void Build()
        {
            if (sourceMap != null) { width = sourceMap.width; height = sourceMap.height; }

            _tiles       = new SpriteRenderer[width, height];
            _objectSprites = new SpriteRenderer[width, height];
            _baseColors  = new Color[width, height];
            _heights     = new int[width, height];
            _terrainNames = new string[width, height];
            _objectNames  = new string[width, height];
            _voidCells   = new bool[width, height];

            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                if (sourceMap != null)
                {
                    _heights[x, y]     = sourceMap.HeightAt(x, y);
                    _terrainNames[x, y] = sourceMap.TerrainAt(x, y);
                    _objectNames[x, y]  = sourceMap.ObjectAt(x, y);
                    _voidCells[x, y]   = sourceMap.IsVoid(x, y);
                }
                else
                {
                    _heights[x, y]     = (x >= 7 && x <= 11 && y >= 7 && y <= 11) ? 1 : 0;
                    _terrainNames[x, y] = PickTileVariant(x, y, _heights[x, y]);
                    _voidCells[x, y]   = false;
                }
            }

            _tilesRoot = new GameObject("Tiles").transform;
            if (_gridRig == null)
            {
                var center = CellToWorld(new Vector2Int(width / 2, height / 2));
                var rigGo = new GameObject("GridRig");
                rigGo.transform.position = center;
                _gridRig = rigGo.transform;
            }
            _tilesRoot.SetParent(_gridRig, false);
            var gridLineSprite = showGridLines ? GetGridLineSprite() : null;

            // Terreno em malha por chunk (GridManager.Chunks): sem GameObject por célula.
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                if (_voidCells[x, y]) continue;
                RefreshObjectAt(x, y);   // objetos de célula (árvore, pedra) seguem como sprite próprio
            }
            _hp.Clear();            // vida dos props e blocos: partida nova começa intacta (a expansão e o rebuild mantêm)
            LoadRelief(sourceMap);  // rampas e origem global do gerador (antes da malha: a rampa é inclinada)
            BuildChunks();
            LoadProps(sourceMap);   // props de várias células (a colisão abaixo já lê o bloqueio deles)
            if (sourceMap == null) AddDefaultProps();
            BuildProps();

            // Parte A: sincronizar camada de colisão/ocupação com o terreno recém-construído
            Collision.SyncFrom(this); // GDD-028: garante a camada de colisão mesmo sem Awake (EditMode)

            int raised = 0;
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
                if (_heights[x, y] > 0) raised++;
            Debug.Log($"[Grid:Build] width={width} height={height} célulasComAltura={raised}");
        }

        // ---- Cliff: faces de penhasco nas bordas do platô elevado ----
        private void PlaceCliffFaces(Transform parent)
        {
            return; // Mundo 3D: o desnível é a lateral do próprio bloco.
#pragma warning disable CS0162
            if (tileDatabase == null) return;
            var cliffSW = tileDatabase.GetTile("grass_cliff_SO"); // BL — borda sul
            var cliffSE = tileDatabase.GetTile("grass_cliff_SE"); // BR — borda leste

            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                int h = HeightAt(x, y);
                if (h <= 0) continue;

                // Borda SUL: (x,y) elevado → (x, y+1) plano
                if (y + 1 < height && HeightAt(x, y + 1) < h && cliffSW != null)
                    SpawnCliff(parent, x, y, cliffSW, (x + y + 1) * 4 + 1);

                // Borda LESTE: (x,y) elevado → (x+1, y) plano
                if (x + 1 < width && HeightAt(x + 1, y) < h && cliffSE != null)
                    SpawnCliff(parent, x, y, cliffSE, (x + 1 + y) * 4 + 1);
            }
        }

        private void SpawnCliff(Transform parent, int x, int y, Sprite sprite, int sortOrder)
        {
            var go = new GameObject($"Cliff_{x}_{y}_{sprite.name}");
            go.transform.SetParent(parent, false);
            go.transform.position = CellToWorld(new Vector2Int(x, y)) + positionOffset;
            go.transform.localScale = new Vector3(spriteScale, spriteScale, 1f);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // deita no XZ (revertido)
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = sortOrder;
        }

        // ---- Debug: troca sprites em tempo real sem reconstruir ----
        private void Update()
        {
            if (useDebugGridSprite != _lastDebugState)
            {
                _lastDebugState = useDebugGridSprite;
                ApplyDebugSprites();
            }
        }

        /// <summary>Orientação de vista atual (0/90/180/270).</summary>
        public int ViewOrientation => _viewOrientation;

        /// <summary>
        /// Disparado ao fim de SetViewOrientation, com a nova orientação. Quem
        /// guarda posição de mundo derivada do grid (labels de sequência,
        /// centro de câmera cacheado) deve reassinar aqui e recalcular. Objetos
        /// presos a uma célula já são tratados por GridAnchored.RefreshAll.
        /// </summary>
        public static event Action<int> OnViewOrientationChanged;

        /// <summary>
        /// Vira a VISTA em um passo de 90° (clockwise=true → +90/Leste, false →
        /// -90/Oeste). Reindexação lógica instantânea (ver comentário em
        /// _viewOrientation) — não gira nenhum transform físico.
        /// </summary>
        public void SetGridRotation(bool clockwise)
        {
            int next = _viewOrientation + (clockwise ? 90 : -90);
            SetViewOrientation(next);
        }

        /// <summary>
        /// Define a orientação de vista absoluta (múltiplo de 90) e reconstrói a
        /// posição/sorting de todos os tiles e unidades para refleti-la. Troca
        /// instantânea — o losango na tela não muda de forma/tamanho, só troca
        /// qual célula de dados aparece em cada posição física.
        /// </summary>
        public void SetViewOrientation(int degrees)
        {
            _viewOrientation = ((degrees % 360) + 360) % 360;

            // Terreno em chunk: a malha embute a orientação de vista — refaz tudo (o destaque é lógico, não muda).
            if (_tilesRoot != null) BuildChunks();
            if (_propsRoot != null) BuildProps();
            if (_objectSprites != null)
            {
                for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                {
                    var objSr = _objectSprites[x, y];
                    if (objSr == null) continue;
                    var cell = new Vector2Int(x, y);
                    objSr.transform.position = CellToWorld(cell) + positionOffset;
                    objSr.sortingOrder = SortingFor(cell, 1) + 2;
                }
            }

            // Reposiciona todas as unidades para a nova orientação.
            // Tracked (não AllUnits): inclui as unidades sem id de rede — no
            // Sandbox o Q/E movia os tiles e deixava as unidades para trás.
            foreach (var u in UnitRegistry.Tracked)
                if (u != null && !u.IsDead) u.SnapToAnchor();

            // Ghosts de alcance/waypoint/cursor, marcadores de magia, passo bônus e
            // overlays de efeito de tile: nascem soltos na raiz da cena, então não
            // seguem nada. Cada um guarda sua célula lógica via GridAnchored.
            GridAnchored.RefreshAll();

            // Quem deriva posição de mundo de OUTRA coisa (labels de sequência, que
            // seguem os ghosts; centro de overview cacheado) recalcula aqui.
            OnViewOrientationChanged?.Invoke(_viewOrientation);
        }

        private void ApplyDebugSprites()
        {
            return; // Mundo 3D: o Top é só camada de destaque; não recebe arte do atlas.
#pragma warning disable CS0162
            if (_tiles == null) return;

            Sprite debugSprite = null;
            if (useDebugGridSprite)
                debugSprite = DebugGridSprite.CreateGridDebugSprite();

            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                if (_tiles[x, y] == null) continue;

                Sprite newSprite = useDebugGridSprite ? debugSprite : null;
                if (newSprite == null && useAtlasSprites && tileDatabase != null)
                    newSprite = tileDatabase.GetTile(_terrainNames[x, y]);
                _tiles[x, y].sprite = newSprite != null ? newSprite : _blockSprite;
                _tiles[x, y].color = Color.white;
                _tiles[x, y].enabled = true;
            }
        }

        // Seleciona variante de grama baseado em posição (determinístico, distribuição uniforme).
        // Retorna o NOME do sprite (full=plano, half=empilhado).
        private string PickTileVariant(int x, int y, int tileHeight)
        {
            // Mapa padrão provisório (2026-12-19): clareira da Floresta Primordial — terra no meio, terra com musgo em
            // volta e musgo fora, com a borda ondulada. O gerador com semente (etapa 4 do plano) substitui isto.
            float dx = x - (width - 1) * 0.5f, dy = y - (height - 1) * 0.5f;
            float r = Mathf.Sqrt(dx * dx + dy * dy)
                    + Mathf.Sin(x * 0.37f + y * 0.11f) * 2.2f + Mathf.Cos(y * 0.29f - x * 0.07f) * 2.2f;
            if (tileHeight > 0) return "forest_mossdirt";
            return r < 13f ? "forest_dirt" : r < 19f ? "forest_mossdirt" : "forest_moss";
        }

        // ---- Conversões isométricas ----

        /// <summary>
        /// Rotaciona coordenadas LÓGICAS (x,y) para a posição FÍSICA (onde aparece
        /// na tela) na orientação de vista dada, em passos de 90°.
        ///
        /// Fix (2026-07-29): a versão anterior usava `width - 1` para OS DOIS eixos
        /// e só era correta em grid quadrado. Como GridManager.InsertLine e
        /// GridRemap.InsertLineAndRemap permitem inserir coluna ou linha de forma
        /// independente, mapas com width != height são possíveis — e neles girar
        /// 90°/270° produzia coordenada fora de faixa: o mapa dobrava sobre si
        /// mesmo e o picking passava a errar de forma sistemática.
        ///
        /// Note que uma rotação de 90° leva um grid W×H em um H×W: os limites dos
        /// eixos TROCAM. Por isso a inversa não é "aplicar -graus" com os mesmos
        /// limites — precisa de fórmula própria (ver PhysicalToLogical).
        /// </summary>
        /// <summary>
        /// Expansão do mapa é reindexação, não movimento: o terreno e as unidades não podem mudar de lugar na tela.
        /// Chamar ANTES de RebuildFromMap (os tiles novos já nascem com o offset corrigido). <paramref name="shift"/>
        /// é quanto as células antigas andaram no grid novo (esquerda/baixo); <paramref name="newW"/>/<paramref name="newH"/>
        /// são as dimensões novas. Corrige <see cref="positionOffset"/> para a célula (0,0) antiga ficar no mesmo ponto.
        /// </summary>
        public void CompensateExpansion(Vector2Int shift, int newW, int newH)
        {
            // 2026-12-27: crescer só à direita/cima não desloca as células, mas com a vista girada (90/180/270) a fórmula física
            // depende do tamanho do mapa, e o mundo inteiro pulava. Só não há o que corrigir quando nada muda.
            if (shift == Vector2Int.zero && newW == width && newH == height) return;
            Vector2 oldP = PhysicalOf(0, 0, width, height);
            Vector2 newP = PhysicalOf(shift.x, shift.y, newW, newH);
            Vector2 oldW = new Vector2((oldP.x - oldP.y) * _halfW, -(oldP.x + oldP.y) * _halfH);
            Vector2 newWorld = new Vector2((newP.x - newP.y) * _halfW, -(newP.x + newP.y) * _halfH);
            Vector2 d = oldW - newWorld;   // a altura não muda: a célula (0,0) antiga tem a mesma altura que a nova
            positionOffset += new Vector3(d.x, 0f, d.y);
        }

        /// <summary>Mesma fórmula de LogicalToPhysical, com dimensões explícitas (para calcular antes de mudar width/height).</summary>
        private Vector2 PhysicalOf(float x, float y, int w, int h)
        {
            float nx = w - 1;
            float ny = h - 1;
            switch (((_viewOrientation % 360) + 360) % 360)
            {
                case 90:  return new Vector2(ny - y, x);
                case 180: return new Vector2(nx - x, ny - y);
                case 270: return new Vector2(y, nx - x);
                default:  return new Vector2(x, y);
            }
        }

        private Vector2 LogicalToPhysical(float x, float y, int orientationDeg)
        {
            float nx = width - 1;
            float ny = height - 1;
            switch (((orientationDeg % 360) + 360) % 360)
            {
                case 90:  return new Vector2(ny - y, x);
                case 180: return new Vector2(nx - x, ny - y);
                case 270: return new Vector2(y, nx - x);
                default:  return new Vector2(x, y);
            }
        }

        /// <summary>
        /// Inversa exata de LogicalToPhysical: parte da posição FÍSICA e devolve a
        /// célula LÓGICA. Usada por WorldToCellBase (picking do mouse).
        /// </summary>
        private Vector2 PhysicalToLogical(float px, float py, int orientationDeg)
        {
            float nx = width - 1;
            float ny = height - 1;
            switch (((orientationDeg % 360) + 360) % 360)
            {
                case 90:  return new Vector2(py, ny - px);
                case 180: return new Vector2(nx - px, ny - py);
                case 270: return new Vector2(nx - py, px);
                default:  return new Vector2(px, py);
            }
        }

        public Vector3 CellToWorld(Vector2Int cell)
        {
            // Chão no plano XZ, altura no Y. bx = eixo X (largura do losango),
            // bz = eixo Z (profundidade). A célula é reindexada pela orientação
            // de vista ANTES de aplicar a fórmula isométrica (rotação lógica,
            // não física — ver comentário em _viewOrientation); a ALTURA usa
            // sempre a célula lógica original (é dado do terreno, não da tela).
            Vector2 p = LogicalToPhysical(cell.x, cell.y, _viewOrientation);
            float bx = (p.x - p.y) * _halfW;
            float bz = -(p.x + p.y) * _halfH;
            return new Vector3(bx, HeightAt(cell.x, cell.y) * _heightStep, bz);
        }

        /// <summary>
        /// Centro FÍSICO do tabuleiro na orientação de vista atual (chão, y=0).
        /// Usado como alvo de overview da câmera. Calculado sobre o centro
        /// geométrico real ((n-1)/2), não sobre width/2 truncado — é o ponto fixo
        /// da permutação de ApplyOrientation em grid quadrado.
        /// </summary>
        public Vector3 WorldCenter
        {
            get
            {
                float cx = (width - 1) * 0.5f;
                float cy = (height - 1) * 0.5f;
                Vector2 p = LogicalToPhysical(cx, cy, _viewOrientation);
                return new Vector3((p.x - p.y) * _halfW, 0f, -(p.x + p.y) * _halfH) + positionOffset;
            }
        }

        public Vector3 AnchorToWorldCenter(Vector2Int anchor, int footprint = AttributeStats.DefaultFootprint)
        {
            float cx = anchor.x + (footprint - 1) * 0.5f;
            float cy = anchor.y + (footprint - 1) * 0.5f;
            // Unidade grande (3x3) fica empilhada sobre a altura MÉDIA do footprint (Regra c).
            int h = AvgHeight(anchor, footprint);
            Vector2 p = LogicalToPhysical(cx, cy, _viewOrientation);
            float bx = (p.x - p.y) * _halfW;
            float bz = -(p.x + p.y) * _halfH;
            // Mesmo deslocamento dos tiles (positionOffset): sem ele a unidade ficava para trás quando o mapa expandia.
            return new Vector3(bx, h * _heightStep + BodyLift(anchor, footprint), bz) + positionOffset;   // em cima de um objeto: o topo desenhado dele
        }

        /// <summary>Altura média das células do footprint (usada p/ unidades 3x3 ficarem empilhadas).</summary>
        public int AvgHeight(Vector2Int anchor, int footprint = AttributeStats.DefaultFootprint)
        {
            int sum = 0, n = 0;
            for (int x = 0; x < footprint; x++)
            for (int y = 0; y < footprint; y++)
            {
                int cx = anchor.x + x, cy = anchor.y + y;
                if (cx < 0 || cy < 0 || cx >= width || cy >= height) continue;
                sum += HeightAt(cx, cy);
                n++;
            }
            return n > 0 ? Mathf.RoundToInt((float)sum / n) : 0;
        }

        /// <summary>Ordem de desenho para uma posição de grid (maior = mais à frente).
        /// Usa a posição FÍSICA (pós-orientação de vista) — é ela que reflete
        /// "quem fica na frente de quem" na tela.</summary>
        public int SortingFor(Vector2Int anchor, int footprint = 1)
        {
            float cx = anchor.x + (footprint - 1) * 0.5f;
            float cy = anchor.y + (footprint - 1) * 0.5f;
            Vector2 p = LogicalToPhysical(cx, cy, _viewOrientation);
            return Mathf.RoundToInt((p.x + p.y) * 4f);
        }

        // Converte world -> célula FÍSICA (fórmula isométrica direta, sem
        // rotação de transform nenhuma — o grid não gira mais fisicamente),
        // depois aplica a rotação INVERSA da orientação de vista pra achar a
        // célula LÓGICA correspondente (ver ApplyOrientation/_viewOrientation).
        private Vector2Int WorldToCellBase(Vector3 world, bool clamp)
        {
            Vector3 local = world - positionOffset;

            float ux = local.x;
            float uz = local.z;
            float a = ux / _halfW;          // physX - physY
            float b = -uz / _halfH;         // physX + physY
            float physX = (a + b) * 0.5f;
            float physY = (b - a) * 0.5f;

            Vector2 logical = PhysicalToLogical(physX, physY, _viewOrientation);
            float col = logical.x, row = logical.y;
            if (clamp)
                return new Vector2Int(
                    Mathf.Clamp(Mathf.RoundToInt(col), 0, width - 1),
                    Mathf.Clamp(Mathf.RoundToInt(row), 0, height - 1));
            return new Vector2Int(Mathf.RoundToInt(col), Mathf.RoundToInt(row));
        }

        public Vector2Int WorldToCell(Vector3 world)
        {
            return WorldToCellBase(world, true);
        }

        /// <summary>
        /// Ponto do chão -> coordenada de célula CONTÍNUA (fracionária, sem clamp).
        /// Par de CellContinuousToWorld.
        ///
        /// Existe para a câmera manter o mesmo pedaço do tabuleiro sob a tela ao
        /// girar a vista: arredondar para célula inteira daria um solavanco de até
        /// meia célula a cada Q/E.
        /// </summary>
        public Vector2 WorldToCellContinuous(Vector3 world)
        {
            Vector3 local = world - positionOffset;
            float a = local.x / _halfW;      // physX - physY
            float b = -local.z / _halfH;     // physX + physY
            float physX = (a + b) * 0.5f;
            float physY = (b - a) * 0.5f;
            return PhysicalToLogical(physX, physY, _viewOrientation);
        }

        /// <summary>
        /// Coordenada de célula contínua -> ponto do chão (y = 0), na orientação de
        /// vista atual. Inversa de WorldToCellContinuous.
        /// </summary>
        public Vector3 CellContinuousToWorld(Vector2 cell)
        {
            Vector2 p = LogicalToPhysical(cell.x, cell.y, _viewOrientation);
            return new Vector3((p.x - p.y) * _halfW, 0f, -(p.x + p.y) * _halfH) + positionOffset;
        }

        // Migração XY→XZ (2026-07-20): com a câmera inclinada (iso), ScreenToWorldPoint
        // numa distância fixa NÃO acerta o chão. Fazemos raycast do mouse contra o
        // plano do chão (y = 0 do mundo) e devolvemos o ponto nesse plano. O ponto já
        // vem rotacionado pelo _gridRig (tiles são filhos dele); WorldToCellBase desfaz.
        private static readonly Plane GroundPlane = new Plane(Vector3.up, 0f);
        public bool ScreenToGround(Camera cam, Vector2 screen, out Vector3 worldPoint)
        {
            worldPoint = Vector3.zero;
            if (cam == null) return false;
            if (_dream != null) { var d = _dream; d.Pause(); _dream = null; try { return ScreenToGround(cam, screen, out worldPoint); } finally { _dream = d; d.Resume(); } }   // o clique é no campo de agora

            // Fix (2026-07-31): enquanto o tabuleiro gira visualmente, o que está
            // desenhado não bate com a posição lógica (o rig está rotacionado, mas
            // esta conversão é analítica e já responde pela orientação final). Aceitar
            // picking aqui faria o clique cair numa célula diferente da que está sob o
            // cursor — em MP, um PlaceUnitServerRpc irreversível na célula errada.
            // Ponto único: recusar cobre planejamento, combate, sandbox e placement.
            var cc = CameraController.Instance;
            if (cc != null && cc.IsViewSpinning) return false;

            Ray ray = cam.ScreenPointToRay(screen);

            // Mundo 3D: com a câmera inclinada, um tile elevado cobre na tela os tiles
            // atrás dele. Testa os planos do mais alto para o mais baixo e aceita o
            // primeiro cujo tile realmente está naquela altura.
            if (_heights != null)
            {
                int maxH = 0;
                foreach (int h in _heights) if (h > maxH) maxH = h;
                // Com rampa (topo inclinado, 2026-12-19): anda pelo raio de cima para baixo até encostar no chão desenhado.
                if (_rampCells != null && maxH > 0 && RaycastSurface(ray, maxH, out worldPoint)) return true;
                for (int h = maxH; h >= 1; h--)
                {
                    var plane = new Plane(Vector3.up, new Vector3(0f, h * _heightStep, 0f));
                    if (!plane.Raycast(ray, out float d)) continue;
                    Vector3 p = ray.GetPoint(d);
                    var c = WorldToCellBase(p, false);
                    if (c.x < 0 || c.y < 0 || c.x >= width || c.y >= height) continue;
                    if (HeightAt(c.x, c.y) == h) { worldPoint = p; return true; }
                }
            }

            if (GroundPlane.Raycast(ray, out float dist))
            {
                worldPoint = ray.GetPoint(dist);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Converte mundo para cell SEM clamp — retorna coordenadas negativas ou >= width/height
        /// quando o clique é fora do grid. Usado pelo Sandbox para detectar expansão.
        /// </summary>
        public Vector2Int WorldToCellRaw(Vector3 world)
        {
            return WorldToCellBase(world, false);
        }

        public Vector2Int GridCenterWorld => new Vector2Int(width, height);

        // ---- Footprint / bounds (lógica inalterada) ----
        public bool IsAnchorInBounds(Vector2Int anchor, int size = AttributeStats.DefaultFootprint)
        {
            if (anchor.x < 0 || anchor.y < 0 ||
                anchor.x + size > width || anchor.y + size > height) return false;
            // Verificar se algum cell do footprint é void / não caminhável (colisão real de terreno).
            if (_collision != null) { if (!_collision.IsWalkableArea(anchor, size)) return false; }
            else
                for (int dx = 0; dx < size; dx++)
                    for (int dy = 0; dy < size; dy++)
                        if (IsVoid(anchor.x + dx, anchor.y + dy)) return false;
            return !StraddlesCliff(anchor, size);
        }

        /// <summary>
        /// O corpo ficaria em cima de uma borda de penhasco/parede: duas células vizinhas dele com degrau maior que o de
        /// andar. Rampa (degraus de 1–2) vale. Sem isto o teleporte deixava meio corpo no alto e meio embaixo, e o
        /// modelo (na altura média) afundava no patamar (2026-12-19).
        /// </summary>
        public bool StraddlesCliff(Vector2Int anchor, int size)
        {
            if (_heights == null || size <= 1) return false;
            int max = MaxStepClimb;
            for (int dx = 0; dx < size; dx++)
                for (int dy = 0; dy < size; dy++)
                {
                    int x = anchor.x + dx, y = anchor.y + dy, h = _heights[x, y];
                    if (dx + 1 < size && Mathf.Abs(_heights[x + 1, y] - h) > max) return true;
                    if (dy + 1 < size && Mathf.Abs(_heights[x, y + 1] - h) > max) return true;
                }
            return false;
        }

        // ── Corpo = quadrado N×N de sub-tiles (2026-11-29: o círculo foi testado e voltou ao quadrado) ──

        /// <summary>O sub-tile <paramref name="c"/> pertence ao corpo (âncora, tamanho)?</summary>
        public static bool InFootprint(Vector2Int anchor, int fp, Vector2Int c)
        {
            int dx = c.x - anchor.x, dy = c.y - anchor.y;
            return dx >= 0 && dy >= 0 && dx < fp && dy < fp;
        }

        /// <summary>Sub-tiles do corpo (círculo).</summary>
        public static List<Vector2Int> FootprintCellsOf(Vector2Int anchor, int fp)
        {
            var l = new List<Vector2Int>();
            for (int dx = 0; dx < fp; dx++)
                for (int dy = 0; dy < fp; dy++)
                {
                    var c = new Vector2Int(anchor.x + dx, anchor.y + dy);
                    if (InFootprint(anchor, fp, c)) l.Add(c);
                }
            return l;
        }

        /// <summary>Distância entre centros, em sub-tiles.</summary>
        public static float CenterDistance(Vector2Int a, int sA, Vector2Int b, int sB)
        {
            int dx = (2 * a.x + sA) - (2 * b.x + sB), dy = (2 * a.y + sA) - (2 * b.y + sB);
            return Mathf.Sqrt(dx * dx + dy * dy) * 0.5f;
        }

        /// <summary>Quanto um corpo entra no outro (sub-tiles, eixo de menor penetração); 0 = não se tocam.</summary>
        public static float FootprintPenetration(Vector2Int a, int sA, Vector2Int b, int sB)
        {
            int ox = Mathf.Min(a.x + sA, b.x + sB) - Mathf.Max(a.x, b.x);
            int oy = Mathf.Min(a.y + sA, b.y + sB) - Mathf.Max(a.y, b.y);
            return (ox <= 0 || oy <= 0) ? 0f : Mathf.Min(ox, oy);
        }

        public static bool FootprintsOverlap(Vector2Int a, int sA, Vector2Int b, int sB)
            => a.x < b.x + sB && b.x < a.x + sA && a.y < b.y + sB && b.y < a.y + sA;

        public static bool FootprintsOverlap(Vector2Int a, Vector2Int b, int size = AttributeStats.DefaultFootprint)
            => FootprintsOverlap(a, size, b, size);

        /// <summary>True se QUALQUER unidade (exceto ignore) ocupa o cell de footprint size.</summary>
        public static bool FootprintsOverlapAny(Vector2Int cell, int size, Unit ignore = null)
        {
            foreach (var u in UnityEngine.Object.FindObjectsOfType<Unit>())
            {
                if (u == ignore || u.IsDead) continue;
                if (FootprintsOverlap(cell, size, u.anchor, u.stats.Footprint)) return true;
            }
            return false;
        }

        /// <summary>Distância entre corpos para ALCANCE de ataque/magia/andada: continua em quadrado
        /// (Chebyshev), como sempre. O círculo é só o corpo debaixo da unidade (2026-11-29).</summary>
        public static int FootprintGap(Vector2Int a, int sA, Vector2Int b, int sB)
        {
            int hGap = Mathf.Max(0, Mathf.Max(a.x - (b.x + sB - 1), b.x - (a.x + sA - 1)));
            int vGap = Mathf.Max(0, Mathf.Max(a.y - (b.y + sB - 1), b.y - (a.y + sA - 1)));
            return Mathf.Max(hGap, vGap);
        }

        public static int FootprintGap(Vector2Int a, Vector2Int b, int size = AttributeStats.DefaultFootprint)
            => FootprintGap(a, size, b, size);

        public static bool InAttackRange(Vector2Int attacker, int sA, Vector2Int target, int sB, int range)
            => FootprintGap(attacker, sA, target, sB) <= range;

        public MapData InsertLine(bool column, int index, int copyFrom)
        {
            int newW = column ? width + 1 : width;
            int newH = column ? height : height + 1;
            var data = MapData.CreateEmpty(newW, newH);

            for (int x = 0; x < newW; x++)
            for (int y = 0; y < newH; y++)
            {
                int sx = column && x >= index ? x - 1 : x;
                int sy = !column && y >= index ? y - 1 : y;
                if (sx < 0 || sy < 0 || sx >= width || sy >= height) continue;
                int dx = x, dy = y;

                data.terrainNames[data.Flat(dx, dy)] = _terrainNames[sx, sy];
                data.heights[data.Flat(dx, dy)] = _heights[sx, sy];
                data.voidCells[data.Flat(dx, dy)] = _voidCells[sx, sy];
            }

            if (column)
            {
                int src = Mathf.Clamp(copyFrom, 0, height - 1);
                for (int y = 0; y < newH; y++)
                {
                    data.terrainNames[data.Flat(index, y)] = _terrainNames[Mathf.Clamp(index, 0, width - 1), y >= height ? height - 1 : y];
                    data.heights[data.Flat(index, y)] = _heights[Mathf.Clamp(index, 0, width - 1), y >= height ? height - 1 : y];
                    data.voidCells[data.Flat(index, y)] = _voidCells[Mathf.Clamp(index, 0, width - 1), y >= height ? height - 1 : y];
                }
            }
            else
            {
                for (int x = 0; x < newW; x++)
                {
                    data.terrainNames[data.Flat(x, index)] = _terrainNames[x >= width ? width - 1 : x, Mathf.Clamp(index, 0, height - 1)];
                    data.heights[data.Flat(x, index)] = _heights[x >= width ? width - 1 : x, Mathf.Clamp(index, 0, height - 1)];
                    data.voidCells[data.Flat(x, index)] = _voidCells[x >= width ? width - 1 : x, Mathf.Clamp(index, 0, height - 1)];
                }
            }

            // Props depois da linha inserida andam uma célula (os que a linha corta ficam onde estão).
            foreach (var p in _props)
            {
                bool after = column ? p.x >= index : p.y >= index;
                data.props.Add(after ? p.Shifted(column ? 1 : 0, column ? 0 : 1) : p.Shifted(0, 0));
            }
            return data;
        }

        public List<Vector2Int> GetReachableAnchors(Vector2Int from, int budget, int selfFootprint, List<Unit> blockerUnits)
        {
            // Busca em largura (2026-11-22): uma casa só é alcançável se existir uma sequência de passos
            // legais até ela dentro do orçamento — cada passo (8 vizinhos, custo 1) respeita CanStepBetween
            // (altura máxima por passo, paredes, rampas). Antes o alcance era uma caixa e só o passo
            // ADJACENTE checava altura: dava para subir 2 de altura de uma vez e atravessar paredes.
            // Unidades não bloqueiam a passagem (como antes); só impedem terminar em cima delas.
            budget = Mathf.Max(0, budget);
            int side = budget * 2 + 1;
            var dist = new int[side, side];
            for (int ix = 0; ix < side; ix++)
                for (int iy = 0; iy < side; iy++) dist[ix, iy] = -1;
            dist[budget, budget] = 0;

            var queue = new Queue<Vector2Int>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                int dcur = dist[cur.x - from.x + budget, cur.y - from.y + budget];
                if (dcur >= budget) continue;
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var nxt = new Vector2Int(cur.x + dx, cur.y + dy);
                    int ix = nxt.x - from.x + budget, iy = nxt.y - from.y + budget;
                    if (ix < 0 || iy < 0 || ix >= side || iy >= side) continue;
                    if (dist[ix, iy] >= 0) continue;
                    if (!IsAnchorInBounds(nxt, selfFootprint)) continue;
                    if (!CanStepBetween(cur, nxt) || WallBars(cur, nxt, selfFootprint)) continue;
                    dist[ix, iy] = dcur + 1;
                    queue.Enqueue(nxt);
                }
            }

            // Resultado na mesma ordem de antes (dx externo, dy interno): o desempate da IA não muda.
            var result = new List<Vector2Int>();
            for (int dx = -budget; dx <= budget; dx++)
            for (int dy = -budget; dy <= budget; dy++)
            {
                if (dist[dx + budget, dy + budget] < 0) continue;
                var anchor = new Vector2Int(from.x + dx, from.y + dy);
                if (!IsAnchorInBounds(anchor, selfFootprint)) continue;
                bool blocked = false;
                // GDD-029: com sobreposição na ação, terminar em cima de outra unidade é permitido.
                if (blockerUnits != null && !Tuning.Get().unitsOverlapInAction)
                foreach (var u in blockerUnits)
                {
                    if (u.anchor == from) continue;
                    if (FootprintsOverlap(anchor, selfFootprint, u.anchor, u.stats.Footprint))
                    { blocked = true; break; }
                }
                if (!blocked) result.Add(anchor);
            }
            return result;
        }

        /// <summary>
        /// Planejamento (redesenho 2026-12-13): os mesmos anchors de GetReachableAnchors, com os passos da BFS até
        /// cada um (o "d de R" da prévia de Andar). Método novo ao lado do antigo, que fica intacto (resolução e IA).
        /// Com blockerUnits e unitsOverlapInAction desligado, tira os anchors em cima de outra unidade, como o antigo.
        /// </summary>
        public Dictionary<Vector2Int, int> GetReachableAnchorDistances(Vector2Int from, int budget, int selfFootprint,
                                                                       List<Unit> blockerUnits = null)
        {
            var dist = GetMoveDistances(from, budget, selfFootprint);
            if (blockerUnits == null || Tuning.Get().unitsOverlapInAction) return dist;
            var blocked = new List<Vector2Int>();
            foreach (var anchor in dist.Keys)
                foreach (var u in blockerUnits)
                {
                    if (u.anchor == from) continue;
                    if (FootprintsOverlap(anchor, selfFootprint, u.anchor, u.stats.Footprint)) { blocked.Add(anchor); break; }
                }
            foreach (var a in blocked) dist.Remove(a);
            return dist;
        }

        /// <summary>
        /// Caminho (âncoras: sem a origem, com o destino) de <paramref name="from"/> até <paramref name="to"/>
        /// respeitando corpo, parede, altura e rampas (a mesma BFS da prévia de Andar). null = inalcançável.
        /// </summary>
        public List<Vector2Int> GetRoute(Vector2Int from, Vector2Int to, int selfFootprint, int maxSteps = 0) =>
            ReachSearch.Path(from, to, a => IsAnchorInBounds(a, selfFootprint), (a, b) => CanStepBetween(a, b) && !WallBars(a, b, selfFootprint), maxSteps);

        // Regra (b): pode-se mover de 'from' para 'to' (vizinho adjacente)?
        // Bloqueia se a diferença de altura > maxStepClimb, A MENOS QUE haja
        // rampa direcional ligando os 2 níveis (ponte de altura, Sugestão 2).
        public bool CanStepBetween(Vector2Int from, Vector2Int to)
        {
            // Objeto parede na célula de destino → bloqueia sempre.
            var objTo = GetObjectName(to.x, to.y);
            if (!string.IsNullOrEmpty(objTo) && IsObjectWall(objTo)) return false;
            var objFrom = GetObjectName(from.x, from.y);
            if (!string.IsNullOrEmpty(objFrom) && IsObjectWall(objFrom)) return false;

            // Colisão real: célula de destino precisa ser walkable no CollisionGrid.
            if (_collision != null && !_collision.IsWalkable(to.x, to.y)) return false;
            // z-level jogável (rampa): usa a altura efetiva do CollisionGrid (tile + estruturas).
            int dh = _collision != null
                ? _collision.GetZLevel(to.x, to.y) - _collision.GetZLevel(from.x, from.y)
                : GetHeight(to.x, to.y) - GetHeight(from.x, from.y);
            if (Mathf.Abs(dh) <= MaxStepClimb) return true;

            // Rampa na direção certa faz ponte (ignora limite de step).
            string dir = DirBetween(from, to);
            if (HasRampToward(from, dir) || HasRampToward(to, DirOpposite(dir)))
                return true;

            return false;
        }

        private bool HasRampToward(Vector2Int cell, string dir)
        {
            var t = GetTerrainName(cell.x, cell.y);
            var def = tileDatabase != null ? tileDatabase.GetDef(t) : null;
            return def != null && def.kind == TileKind.Ramp && def.dir == dir;
        }

        private static string DirBetween(Vector2Int from, Vector2Int to)
        {
            int dx = to.x - from.x;
            int dy = to.y - from.y;
            // Iso: adjacency diagonal → 4 direções
            if (dx < 0 && dy < 0) return "NO";
            if (dx > 0 && dy < 0) return "NE";
            if (dx < 0 && dy > 0) return "SO";
            if (dx > 0 && dy > 0) return "SE";
            return "";
        }

        private static string DirOpposite(string dir)
        {
            if (dir == "NO") return "SE";
            if (dir == "NE") return "SO";
            if (dir == "SO") return "NE";
            if (dir == "SE") return "NO";
            return "";
        }

        private int MaxStepClimb => Tuning.Get().maxStepClimb;

        public List<Vector2Int> GetReachableAnchors(Vector2Int from, int budget, IEnumerable<Vector2Int> blockers)
        {
            var result = new List<Vector2Int>();
            for (int dx = -budget; dx <= budget; dx++)
            for (int dy = -budget; dy <= budget; dy++)
            {
                var anchor = new Vector2Int(from.x + dx, from.y + dy);
                if (!IsAnchorInBounds(anchor)) continue;
                bool blocked = false;
                foreach (var b in blockers)
                {
                    if (b == from) continue;
                    if (FootprintsOverlap(anchor, b)) { blocked = true; break; }
                }
                if (!blocked) result.Add(anchor);
            }
            return result;
        }

        // ---- Highlight (tint do tile central do anchor + contorno estilizado) ----
        public void HighlightAnchors(IEnumerable<Vector2Int> anchors, int centerOffset = 1)
            => HighlightAnchors(anchors, highlightColor, true, centerOffset);

        /// <summary>centerOffset = (footprint-1)/2: o tile marcado é o CENTRO do footprint (3x3 → +1, 1x1 → 0).</summary>
        public void HighlightAnchors(IEnumerable<Vector2Int> anchors, Color color, bool clearFirst = true, int centerOffset = 1)
        {
            if (clearFirst) ClearHighlight();
            foreach (var a in anchors)
            {
                var center = new Vector2Int(a.x + centerOffset, a.y + centerOffset);
                if (center.x < 0 || center.y < 0 || center.x >= width || center.y >= height) continue;
                SetTileColor(center, color);
                if (!_highlighted.Contains(center)) _highlighted.Add(center);
            }
            ApplyHighlights();   // contorno do destaque agora é desenhado pelo shader do terreno
        }

        // Overlay de contorno (losango) sobre o tile destacado — mesmo "look" de borda
        // dos botões pg-button (2px, cor da borda tema). Mantém a cor de SEMÂNTICA do
        // tile (verde move / ouro bônus) no tint; o contorno é a borda estilizada.
        private void AddHighlightBorder(Vector2Int cell, Color highlight)
        {
            if (_tiles == null || _tiles[cell.x, cell.y] == null) return;
            if (_highlightBorders.TryGetValue(cell, out var existing)) { existing.color = BorderTint(highlight); return; }

            var lineGo = new GameObject($"HLBorder_{cell.x}_{cell.y}");
            lineGo.transform.SetParent(_tiles[cell.x, cell.y].transform, false);
            var lineSr = lineGo.AddComponent<SpriteRenderer>();
            lineSr.sprite = GetGridLineSprite();
            lineSr.sortingOrder = _tiles[cell.x, cell.y].sortingOrder + 3;
            lineSr.color = BorderTint(highlight);
            _highlightBorders[cell] = lineSr;
        }

        // Cor da borda do contorno: usa a borda tema (rgb 42,58,106) clareada levemente
        // para destacar sobre o tint do tile. Mantém identidade visual dos menus.
        private static Color BorderTint(Color highlight)
        {
            // Borda tema base (PangeaTheme --pg-panel-border / --pg-panel-highlight)
            Color border = new Color(0.42f, 0.58f, 1.0f); // azul claro da borda UI
            // Se o highlight for muito claro, escurece a borda p/ contraste
            float lum = 0.299f * highlight.r + 0.587f * highlight.g + 0.114f * highlight.b;
            if (lum > 0.7f) border = new Color(0.16f, 0.23f, 0.42f);
            return border;
        }

        public void ClearHighlight()
        {
            foreach (var c in _highlighted) SetTileColor(c, Color.clear);
            foreach (var kv in _highlightBorders)
            {
                if (kv.Value != null) DestroyGO(kv.Value.gameObject);
            }
            _highlightBorders.Clear();
            _highlighted.Clear();
            ApplyHighlights();
        }

        // Destaque translúcido na máscara do terreno (1 pixel por célula, lida pelo shader).
        private void SetTileColor(Vector2Int cell, Color c) => SetHighlightPixel(cell, c);
    }
}
