using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Props de várias células (2026-12-19, Floresta Primordial): árvore gigante, rocha, raízes… Cada prop ocupa um
    /// retângulo de células a partir da âncora (como o corpo das unidades) e bloqueia conforme o PropCatalog:
    /// Alto e Baixo barram a passagem (a camada de colisão lê <see cref="IsPropBlocked"/>), só o Alto segura o tiro
    /// (<see cref="BlocksShot"/>). Os dados vêm do MapData.props e voltam nele no ExportTerrain.
    /// </summary>
    public partial class GridManager
    {
        private readonly List<PropPlacement> _props = new List<PropPlacement>();
        private int[,] _propAt;                 // índice em _props por célula (−1 = livre)
        private Transform _propsRoot;
        private static readonly Dictionary<string, Bounds> _propModelBounds = new Dictionary<string, Bounds>();

        public IReadOnlyList<PropPlacement> Props => _props;

        // ---------------- relevo gerado (ForestGenerator): rampas e origem global ----------------
        private bool[,] _rampCells;
        /// <summary>Mapa saiu do gerador: a expansão pede a faixa nova a ele (pela semente e pela coordenada global).</summary>
        public bool Generated { get; private set; }
        public int GenSeed { get; private set; }
        /// <summary>Planta de batalha do mapa (0 = floresta antiga) e as entradas dos times, em coordenada local do mapa inicial.</summary>
        public int GenPlan { get; private set; }
        public IReadOnlyList<SpawnArea> Spawns { get; private set; } = System.Array.Empty<SpawnArea>();
        /// <summary>Coordenada global da célula (0,0) (muda quando o mapa cresce para a esquerda/baixo).</summary>
        public Vector2Int GenOrigin { get; private set; }

        /// <summary>Âncora livre mais perto (em anéis) onde o corpo fp×fp cabe; a própria se já couber.</summary>
        public Vector2Int NearestFreeAnchor(Vector2Int anchor, int fp, bool notOnRidge = false, System.Func<Vector2Int, bool> free = null)
        {
            if (IsAnchorInBounds(anchor, fp)) return anchor;
            int maxR = Mathf.Max(width, height); Vector2Int? tight = null;   // com filtro: o primeiro lugar que cabe, se nenhum por perto estiver vazio
            for (int r = 1; r < maxR; r++)
            {
                if (tight.HasValue && r > fp + 8) return tight.Value;
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                        var a = new Vector2Int(anchor.x + dx, anchor.y + dy);
                        if (IsAnchorInBounds(a, fp) && !WallBars(anchor, a, fp) && !(notOnRidge && OnRidge(a, fp))) { if (free == null || free(a)) return a; tight = tight ?? a; }
                    }
            }
            return tight ?? anchor;
        }

        public bool IsRamp(int x, int y) =>
            _rampCells != null && x >= 0 && y >= 0 && x < _rampCells.GetLength(0) && y < _rampCells.GetLength(1) && _rampCells[x, y];

        private void LoadRelief(MapData map)
        {
            _rampCells = new bool[Mathf.Max(1, width), Mathf.Max(1, height)];
            _ridgeCells = new bool[Mathf.Max(1, width), Mathf.Max(1, height)];
            if (map != null && map.wallCells != null && map.wallCells.Length == map.width * map.height)
                for (int x = 0; x < width && x < map.width; x++)
                    for (int y = 0; y < height && y < map.height; y++)
                        _ridgeCells[x, y] = map.wallCells[map.Flat(x, y)];
            Generated = map != null && map.generated;
            GenSeed = map != null ? map.genSeed : 0;
            GenPlan = map != null ? map.genPlan : 0;
            Spawns = map != null && map.spawns != null ? map.spawns.ToArray() : System.Array.Empty<SpawnArea>();
            GenOrigin = map != null ? new Vector2Int(map.genOriginX, map.genOriginY) : Vector2Int.zero;
            if (map == null || map.rampCells == null) return;
            for (int x = 0; x < width && x < map.width; x++)
                for (int y = 0; y < height && y < map.height; y++)
                    _rampCells[x, y] = map.IsRamp(x, y);
        }

        private void ExportRelief(MapData map)
        {
            map.generated = Generated; map.genSeed = GenSeed; map.genPlan = GenPlan; map.spawns = new List<SpawnArea>(Spawns); map.genOriginX = GenOrigin.x; map.genOriginY = GenOrigin.y;
            map.rampCells = new bool[width * height];
            map.wallCells = new bool[width * height];
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                {
                    map.rampCells[x * height + y] = IsRamp(x, y);
                    map.wallCells[x * height + y] = IsRidgeCell(x, y);
                }
        }

        /// <summary>Copia os props do mapa (só os que o catálogo conhece) e refaz o índice por célula.</summary>
        private void LoadProps(MapData map)
        {
            _props.Clear();
            if (map != null && map.props != null)
                foreach (var p in map.props)
                    if (p != null && PropCatalog.Get(p.id) != null && !IsDestroyed(BlockKind.Prop, p.x, p.y)) _props.Add(new PropPlacement(p.id, p.x, p.y, p.rot));   // morto não volta (expansão, rebuild)
            IndexProps();
        }

        private void IndexProps()
        {
            _propAt = new int[Mathf.Max(1, width), Mathf.Max(1, height)];
            for (int x = 0; x < _propAt.GetLength(0); x++)
                for (int y = 0; y < _propAt.GetLength(1); y++) _propAt[x, y] = -1;
            for (int i = 0; i < _props.Count; i++)
            {
                var p = _props[i]; var s = p.Size;
                for (int dx = 0; dx < s.x; dx++)
                    for (int dy = 0; dy < s.y; dy++)
                    {
                        int cx = p.x + dx, cy = p.y + dy;
                        if (cx < 0 || cy < 0 || cx >= width || cy >= height) continue;
                        if (_propAt[cx, cy] < 0) _propAt[cx, cy] = i;
                    }
            }
        }

        /// <summary>Prop que cobre a célula, ou null.</summary>
        public PropPlacement PropAt(int x, int y)
        {
            if (_propAt == null || x < 0 || y < 0 || x >= _propAt.GetLength(0) || y >= _propAt.GetLength(1)) return null;
            int i = _propAt[x, y];
            return i >= 0 && i < _props.Count ? _props[i] : null;
        }

        /// <summary>O que o prop da célula bloqueia (Nenhum se não há prop).</summary>
        public PropBlock PropBlockAt(int x, int y)
        {
            var p = PropAt(x, y);
            var d = p != null ? PropCatalog.Get(p.id) : null;
            return d != null ? d.block : PropBlock.None;
        }

        /// <summary>Prop na célula barra a passagem (Alto ou Baixo)?</summary>
        public bool IsPropBlocked(int x, int y) => PropBlockAt(x, y) != PropBlock.None;

        /// <summary>O que dá para examinar na célula: um objeto do mapa ou o nome de objeto dos mapas feitos à mão. null = nada.</summary>
        public string ObjectIdAt(int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return null;
            var p = PropAt(x, y); if (p != null) return p.id;
            string n = GetObjectName(x, y); return string.IsNullOrEmpty(n) ? null : n;
        }

        /// <summary>Prop Alto na célula: segura o tiro inteiro.</summary>
        public bool BlocksShot(Vector2Int cell) => PropBlockAt(cell.x, cell.y) == PropBlock.High;

        /// <summary>
        /// Põe um prop no mapa se o retângulo cabe, não é vazio e não pisa em outro prop. Atualiza colisão e visual.
        /// </summary>
        public bool AddProp(PropPlacement p)
        {
            if (p == null || PropCatalog.Get(p.id) == null) return false;
            var s = p.Size;
            for (int dx = 0; dx < s.x; dx++)
                for (int dy = 0; dy < s.y; dy++)
                {
                    int cx = p.x + dx, cy = p.y + dy;
                    if (cx < 0 || cy < 0 || cx >= width || cy >= height || IsVoid(cx, cy) || PropAt(cx, cy) != null) return false;
                }
            _props.Add(new PropPlacement(p.id, p.x, p.y, p.rot));
            IndexProps();
            if (_collision != null)
                for (int dx = 0; dx < s.x; dx++)
                    for (int dy = 0; dy < s.y; dy++)
                        if (IsPropBlocked(p.x + dx, p.y + dy)) _collision.SetWalkable(p.x + dx, p.y + dy, false);
            if (_propsRoot != null) SpawnPropVisual(_props[_props.Count - 1]);
            TerrainVersion++;
            return true;
        }

        /// <summary>
        /// Mapa padrão provisório (até o gerador com semente, etapa 4 do plano): anel de árvores gigantes em volta da
        /// clareira de <see cref="PickTileVariant"/>, determinístico (igual em todos os clientes).
        /// </summary>
        private void AddDefaultProps()
        {
            var d = PropCatalog.Get("GiantTree");
            if (d == null) return;
            float cx = (width - 1) * 0.5f, cy = (height - 1) * 0.5f;
            float radius = Mathf.Min(26f, Mathf.Min(width, height) * 0.5f - d.sizeX - 2f);
            if (radius < 8f) return;
            for (int k = 0; k < 8; k++)
            {
                float ang = (k * 45f + (k % 2 == 0 ? 12f : -9f)) * Mathf.Deg2Rad;
                float r = radius - (k % 3) * 1.5f;
                int ax = Mathf.RoundToInt(cx + Mathf.Cos(ang) * r - (d.sizeX - 1) * 0.5f);
                int ay = Mathf.RoundToInt(cy + Mathf.Sin(ang) * r - (d.sizeY - 1) * 0.5f);
                AddProp(new PropPlacement("GiantTree", ax, ay, k & 3));
            }
        }

        /// <summary>Tira todos os props (Sandbox/testes). Colisão volta a seguir só o terreno.</summary>
        public void ClearProps()
        {
            _props.Clear();
            IndexProps();
            if (_collision != null) _collision.SyncFrom(this);
            BuildProps();
        }

        /// <summary>Cópia dos props para o MapData (com um deslocamento, para expansão e inserção de linha).</summary>
        public List<PropPlacement> ExportProps(int dx = 0, int dy = 0)
        {
            var l = new List<PropPlacement>(_props.Count);
            foreach (var p in _props) l.Add(p.Shifted(dx, dy));
            return l;
        }

        /// <summary>Os objetos de pé em coordenada global, para o estado do anfitrião (StateSnapshot.props).</summary>
        public void ExportPropState(List<string> ids, List<int> data)
        {
            foreach (var p in _props)
            {
                int k = ids.IndexOf(p.id); if (k < 0) { k = ids.Count; ids.Add(p.id); }
                data.Add(k); data.Add(p.x + GenOrigin.x); data.Add(p.y + GenOrigin.y); data.Add(p.rot);
            }
        }

        /// <summary>Deixa os objetos iguais aos do anfitrião. Devolve quantos saíram ou entraram.</summary>
        public int AlignProps(List<string> ids, List<int> data)
        {
            if (ids == null || data == null) return 0;
            var host = new Dictionary<(string, int, int, int), PropPlacement>();
            for (int i = 0; i + 3 < data.Count; i += 4)
            {
                var p = new PropPlacement(ids[data[i]], data[i + 1] - GenOrigin.x, data[i + 2] - GenOrigin.y, data[i + 3]);
                host[(p.id, p.x, p.y, p.rot)] = p;
            }
            int n = 0;
            foreach (var mine in new List<PropPlacement>(_props))
                if (!host.Remove((mine.id, mine.x, mine.y, mine.rot))) { RemoveProp(mine); n++; }
            foreach (var p in host.Values) if (AddProp(p)) n++;
            if (n > 0) TerrainVersion++;
            return n;
        }

        /// <summary>Recria os modelos de todos os props (build, rebuild, rotação de vista).</summary>
        private void BuildProps()
        {
            if (_propsRoot != null) DestroyGO(_propsRoot.gameObject);
            _propsRoot = null;
            _propVisuals.Clear();
            if (_props.Count == 0 || !Application.isPlaying && _gridRig == null) return;
            _propsRoot = new GameObject("Props").transform;
            _propsRoot.SetParent(_gridRig != null ? _gridRig : transform, false);
            foreach (var p in _props) SpawnPropVisual(p);
        }

        private void SpawnPropVisual(PropPlacement p)
        {
            var d = PropCatalog.Get(p.id);
            if (d == null || _propsRoot == null) return;
            var go = World3D.Spawn(d.model, _propsRoot);
            if (go == null) return;
            _propVisuals[p] = go;
            go.name = $"Prop_{p.id}_{p.x}_{p.y}";
            var s = p.Size;

            // Tamanho: o lado maior do footprint (célula = quadrado de lado halfW·√2) vezes o "fill" do catálogo.
            var b = ModelBounds(d.model, go);
            float side = _halfW * Mathf.Sqrt(2f);
            float footprint = Mathf.Max(s.x, s.y) * side;
            float modelW = Mathf.Max(0.01f, Mathf.Max(b.size.x, b.size.z));
            float k = footprint * d.fill / modelW;

            // Centro do retângulo, com a altura média das células cobertas.
            float lx = p.x + (s.x - 1) * 0.5f, ly = p.y + (s.y - 1) * 0.5f;
            Vector2 ph = LogicalToPhysical(lx, ly, _viewOrientation);
            int sum = 0, n = 0;
            for (int dx = 0; dx < s.x; dx++)
                for (int dy = 0; dy < s.y; dy++)
                {
                    int cx = p.x + dx, cy = p.y + dy;
                    if (cx < 0 || cy < 0 || cx >= width || cy >= height) continue;
                    sum += _heights[cx, cy]; n++;
                }
            float groundY = (n > 0 ? Mathf.Round((float)sum / n) : 0f) * _heightStep - World3D.BlockSink;
            var center = new Vector3((ph.x - ph.y) * _halfW, groundY, -(ph.x + ph.y) * _halfH) + positionOffset;

            go.transform.localScale = Vector3.one * k;
            go.transform.rotation = Quaternion.Euler(0f, 45f + p.rot * 90f + _viewOrientation, 0f);
            // Pé no chão: o ponto mais baixo do modelo encosta no topo das células e afunda o "sink" do catálogo.
            go.transform.position = center - Vector3.up * ((b.min.y + b.size.y * d.sink) * k);
            if (BurnRoundsLeft(PropBlockId(p)) > 0) PropFire.Set(go, true);
        }

        /// <summary>Caixa do modelo em escala 1, giro 0 (medida uma vez por modelo).</summary>
        private static Bounds ModelBounds(string model, GameObject instance)
        {
            if (_propModelBounds.TryGetValue(model, out var cached)) return cached;
            var t = instance.transform;
            Vector3 pos = t.position; Quaternion rot = t.rotation; Vector3 sc = t.localScale;
            t.SetPositionAndRotation(Vector3.zero, Quaternion.identity); t.localScale = Vector3.one;
            var rs = instance.GetComponentsInChildren<Renderer>();
            var b = rs.Length > 0 ? rs[0].bounds : new Bounds(Vector3.zero, Vector3.one);
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            t.SetPositionAndRotation(pos, rot); t.localScale = sc;
            _propModelBounds[model] = b;
            return b;
        }
    }
}
