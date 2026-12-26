using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Ponto único das regras do mundo 3D (modelos low-poly + sprites).
    ///
    /// O tabuleiro continua no plano XZ com a mesma malha em losango, mas agora o
    /// losango é um grid QUADRADO de verdade girado 45° (halfW == halfH) e a câmera
    /// ortográfica é inclinada de fato. Com pitch de 30° a projeção na tela é a mesma
    /// 2:1 de antes, só que a altura (Y) e os modelos 3D aparecem de lado.
    ///
    /// Regras para sprites:
    ///  - decalques de chão (grade, destaque, ghosts): deitados (GroundRotation) e com
    ///    o Y local esticado por GroundStretch, porque a arte deles é um losango 2:1;
    ///  - sprites em pé (rótulos, barras, marcadores): billboard com a rotação da câmera.
    /// </summary>
    public static class World3D
    {
        /// <summary>Inclinação da câmera em relação ao horizonte (30° = isométrico 2:1).</summary>
        public const float CamPitch = 30f;
        /// <summary>Losango 2:1 deitado no chão precisa do dobro de profundidade (1 / sin 30°).</summary>
        public const float GroundStretch = 2f;
        /// <summary>O topo dos blocos fica um fio abaixo dos decalques para não brigar no Z.</summary>
        public const float BlockSink = 0.03f;
        /// <summary>Malhas desenham antes de todos os sprites (escrevem profundidade).</summary>
        public const int MeshSortingOrder = -30000;

        public static readonly Quaternion CamRotation    = Quaternion.Euler(CamPitch, 0f, 0f);
        public static readonly Quaternion GroundRotation = Quaternion.Euler(90f, 0f, 0f);

        private static Shader _shader;
        private static readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>();
        private static readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>();
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int TintId      = Shader.PropertyToID("_Tint");
        private static MaterialPropertyBlock _mpb;

        /// <summary>Cores por nome de material — espelho de COLORS em scripts/gen_models.py.</summary>
        private static readonly Dictionary<string, Color> Palette = new Dictionary<string, Color>
        {
            { "skin", new Color(0.80f, 0.58f, 0.42f) }, { "hair", new Color(0.20f, 0.13f, 0.09f) },
            { "team", new Color(0.75f, 0.22f, 0.18f) }, { "pants", new Color(0.36f, 0.27f, 0.18f) },
            { "leather", new Color(0.42f, 0.26f, 0.13f) }, { "eye", new Color(0.06f, 0.05f, 0.05f) },
            { "top", new Color(0.42f, 0.62f, 0.26f) }, { "side", new Color(0.52f, 0.38f, 0.24f) },
            { "side_dark", new Color(0.38f, 0.28f, 0.19f) },
            { "stone", new Color(0.62f, 0.63f, 0.66f) }, { "wood", new Color(0.48f, 0.33f, 0.18f) },
            { "bone", new Color(0.90f, 0.86f, 0.74f) }, { "string", new Color(0.85f, 0.80f, 0.65f) },
            { "conduit", new Color(0.35f, 0.85f, 0.95f) },
            { "fur", new Color(0.50f, 0.36f, 0.24f) }, { "fur_dark", new Color(0.30f, 0.21f, 0.15f) },
            { "belly", new Color(0.72f, 0.60f, 0.44f) }, { "eye_glow", new Color(0.95f, 0.75f, 0.15f) },
            // classes
            { "hood", new Color(0.27f, 0.35f, 0.22f) }, { "trim", new Color(0.88f, 0.74f, 0.34f) },
            { "hide", new Color(0.28f, 0.27f, 0.30f) },
            // armas de ferro
            { "iron", new Color(0.70f, 0.73f, 0.78f) }, { "iron_dark", new Color(0.40f, 0.42f, 0.47f) },
            // feras: alfa e espreitador
            { "hide_dark", new Color(0.16f, 0.15f, 0.18f) }, { "hide_belly", new Color(0.42f, 0.38f, 0.40f) },
            { "eye_red", new Color(0.98f, 0.22f, 0.14f) },
            { "scale", new Color(0.30f, 0.48f, 0.30f) }, { "scale_dark", new Color(0.17f, 0.30f, 0.20f) },
            { "scale_belly", new Color(0.74f, 0.76f, 0.48f) },
            // magias ("element" é pintado em runtime com a cor do elemento)
            { "element", new Color(0.85f, 0.85f, 0.90f) }, { "element_core", new Color(1f, 1f, 1f) },
            { "fire", new Color(0.98f, 0.45f, 0.10f) }, { "fire_core", new Color(1f, 0.88f, 0.35f) },
            { "water", new Color(0.25f, 0.58f, 0.95f) }, { "water_light", new Color(0.75f, 0.90f, 1f) },
            { "air", new Color(0.86f, 0.95f, 0.98f) },
            { "rock", new Color(0.50f, 0.44f, 0.38f) }, { "rock_dark", new Color(0.33f, 0.29f, 0.26f) },
            { "magic", new Color(0.72f, 0.48f, 1f) },
            { "soul", new Color(0.80f, 0.95f, 1f) }, { "soul_dark", new Color(0.20f, 0.35f, 0.50f) },
            { "leaf", new Color(0.36f, 0.72f, 0.30f) }, { "leaf_dark", new Color(0.22f, 0.46f, 0.20f) },
        };

        private static Sprite _cellDiamond;
        /// <summary>
        /// Losango de UMA célula da grade (64×32 px a 32 ppu = 2×1 unidades). Deitado com
        /// GroundRotation e escala (1, GroundStretch, 1), cobre exatamente o topo de um tile —
        /// a mesma geometria do footprint das unidades. Marcas de chão devem usar este sprite:
        /// um quadrado não acompanha a grade, que é em losangos.
        /// </summary>
        public static Sprite CellDiamondSprite()
        {
            if (_cellDiamond != null) return _cellDiamond;
            const int W = 64, H = 32;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float d = Mathf.Abs(x + 0.5f - 32) / 32f + Mathf.Abs(y + 0.5f - 16) / 16f;
                tex.SetPixel(x, y, d <= 0.94f ? Color.white : Color.clear);     // 0.94: fresta fina entre células
            }
            tex.Apply();
            _cellDiamond = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 32);
            _cellDiamond.name = "CellDiamond";
            return _cellDiamond;
        }

        /// <summary>O modelo existe em Resources/Models/Base? (sem logar erro, para escolher com reserva)</summary>
        public static bool Has(string modelName)
        {
            if (string.IsNullOrEmpty(modelName)) return false;
            if (!_prefabs.TryGetValue(modelName, out var prefab) || prefab == null)
            {
                prefab = Resources.Load<GameObject>("Models/Base/" + modelName);
                _prefabs[modelName] = prefab;
            }
            return prefab != null;
        }

        private static Shader LowPolyShader
        {
            get
            {
                if (_shader == null) _shader = Resources.Load<Shader>("Shaders/PangeaLowPoly");
                if (_shader == null) _shader = Shader.Find("Pangea/LowPoly");
                return _shader;
            }
        }

        private static Shader _ghostShader;
        private static readonly Dictionary<string, Material> _ghostMats = new Dictionary<string, Material>();

        /// <summary>
        /// Fantasma translúcido de um modelo (projeção do turno, GDD-020 §5): mesmo corpo, shader
        /// Pangea/LowPolyGhost, cores da paleta e "team" com a cor do time. Null se faltar o modelo.
        /// </summary>
        public static GameObject SpawnGhost(string modelName, Transform parent, Color teamColor, float alpha)
        {
            var go = Spawn(modelName, parent);
            if (go == null) return null;
            if (_ghostShader == null) _ghostShader = Resources.Load<Shader>("Shaders/PangeaLowPolyGhost");
            if (_ghostShader == null) _ghostShader = Shader.Find("Pangea/LowPolyGhost");
            if (_ghostShader == null) return go;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
            {
                var src = r.sharedMaterials;
                var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    string key = src[i] != null ? src[i].name : "default";
                    Color c = key == "team" ? teamColor
                            : (src[i] != null && src[i].HasProperty(BaseColorId) ? src[i].GetColor(BaseColorId) : Color.white);
                    string mk = $"{ColorUtility.ToHtmlStringRGB(c)}_{Mathf.RoundToInt(alpha * 100)}";
                    if (!_ghostMats.TryGetValue(mk, out var m) || m == null)
                    {
                        m = new Material(_ghostShader) { name = "ghost_" + mk };
                        m.SetColor(BaseColorId, c);
                        m.SetFloat("_Alpha", alpha);
                        _ghostMats[mk] = m;
                    }
                    dst[i] = m;
                }
                r.sharedMaterials = dst;
                r.SetPropertyBlock(null);
                r.sortingOrder = MeshSortingOrder + 10;
            }
            // Corpo com esqueleto (FBX do Tripo): fantasma com a textura dele, de pé como na batalha.
            foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var src = r.sharedMaterials;
                var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    var tex = src[i] != null ? src[i].mainTexture : null;
                    string mk = $"tex_{(tex != null ? tex.name : "")}_{Mathf.RoundToInt(alpha * 100)}";
                    if (!_ghostMats.TryGetValue(mk, out var m) || m == null)
                    {
                        m = new Material(_ghostShader) { name = "ghost_" + mk };
                        if (tex != null) m.mainTexture = tex;
                        m.SetColor(BaseColorId, Color.white);
                        m.SetFloat("_Alpha", alpha);
                        _ghostMats[mk] = m;
                    }
                    dst[i] = m;
                }
                r.sharedMaterials = dst;
                r.sortingOrder = MeshSortingOrder + 10;
            }
            var anim = go.GetComponentInChildren<Animator>();
            if (anim != null && anim.avatar != null && anim.avatar.isHuman)
            {
                UnitModel3D.StandUpright(anim, go.transform);
                float sole = UnitModel3D.SoleHeight(go.transform);   // pé no chão, como a unidade (antes do idle)
                if (ClipAnimator.Available) ClipAnimator.Pose(anim, "idle", 0f);   // postura da batalha
                anim.enabled = false;
                go.transform.localPosition -= Vector3.up * sole;
            }
            // Fera com clipes próprios (urso): parada como na batalha.
            var beast = go.GetComponentInChildren<MonsterClips>();
            if (beast != null) { var idle = beast.Get("idle"); if (idle != null) idle.SampleAnimation(beast.gameObject, 0f); }
            return go;
        }

        /// <summary>Material low-poly compartilhado para uma cor nomeada (ex.: "team", "top").</summary>
        private static Material MaterialFor(Material imported)
        {
            string key = imported != null ? imported.name : "default";
            if (_materials.TryGetValue(key, out var m) && m != null) return m;

            // A paleta é a fonte de verdade: o importador de OBJ da Unity altera o Kd
            // (conversão de espaço de cor), então a cor importada só serve de reserva.
            Color c = Color.white;
            if (!Palette.TryGetValue(key, out c))
            {
                c = Color.white;
                if (imported != null)
                {
                    if (imported.HasProperty(BaseColorId)) c = imported.GetColor(BaseColorId);
                    else if (imported.HasProperty("_Color")) c = imported.color;
                }
            }
            m = new Material(LowPolyShader) { name = key, enableInstancing = true };
            m.SetColor(BaseColorId, c);
            m.SetColor(TintId, Color.white);
            _materials[key] = m;
            return m;
        }

        /// <summary>
        /// Instancia um modelo de Resources/Models/Base como filho de <paramref name="parent"/>,
        /// trocando os materiais importados pelo shader low-poly. Null se o modelo não existir.
        /// </summary>
        public static GameObject Spawn(string modelName, Transform parent)
        {
            if (!_prefabs.TryGetValue(modelName, out var prefab) || prefab == null)
            {
                prefab = Resources.Load<GameObject>("Models/Base/" + modelName);
                _prefabs[modelName] = prefab;
            }
            if (prefab == null || LowPolyShader == null)
            {
                Debug.LogError($"[World3D] modelo '{modelName}' ou shader low-poly não encontrado em Resources.");
                return null;
            }

            var go = Object.Instantiate(prefab, parent, false);
            go.name = modelName;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
            {
                var src = r.sharedMaterials;
                var dst = new Material[src.Length];
                for (int i = 0; i < src.Length; i++) // Material com textura (personagens do Tripo) fica como está; os OBJ só têm cor.
                    dst[i] = src[i] != null && src[i].mainTexture != null ? src[i] : MaterialFor(src[i]);
                r.sharedMaterials = dst;
                r.sortingOrder = MeshSortingOrder;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            // Modelo com esqueleto (FBX do Tripo, 2026-12-05): mantém o material texturizado, só ajusta a ordem de desenho.
            foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                r.sortingOrder = MeshSortingOrder;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.updateWhenOffscreen = true;
            }
            return go;
        }

        /// <summary>Filho direto pelo nome, ou descendente (o OBJ importa cada "o Nome" como filho).</summary>
        public static Transform FindPart(Transform root, string partName)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == partName) return t;
            return null;
        }

        /// <summary>
        /// Pinta os sub-materiais cujo nome está em <paramref name="colors"/>; os demais só
        /// recebem o tint. Usa MaterialPropertyBlock (não cria material por instância).
        /// </summary>
        public static void Paint(Transform root, Dictionary<string, Color> colors, Color tint)
        {
            if (root == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null) continue;
                    Color baseCol = mats[i].GetColor(BaseColorId);
                    if (colors != null && colors.TryGetValue(mats[i].name, out var c)) baseCol = c;
                    r.GetPropertyBlock(_mpb, i);
                    _mpb.SetColor(BaseColorId, baseCol);
                    _mpb.SetColor(TintId, tint);
                    r.SetPropertyBlock(_mpb, i);
                }
            }
        }

        // ------------------------------------------------------------------ terreno

        private static readonly Dictionary<string, Dictionary<string, Color>> _terrainCache =
            new Dictionary<string, Dictionary<string, Color>>();

        /// <summary>Cores do bloco (top / side / side_dark) a partir do nome do terreno do atlas.</summary>
        public static Dictionary<string, Color> TerrainColors(string terrainName)
        {
            string n = (terrainName ?? "").ToLowerInvariant();
            if (_terrainCache.TryGetValue(n, out var cached)) return cached;

            Color top  = new Color(0.42f, 0.62f, 0.26f);   // grama
            Color side = new Color(0.52f, 0.38f, 0.24f);   // terra
            // Floresta Primordial (paleta do PDF do Mario: musgo #6E8A3A, terra #8C6A3A): o topo e a lateral vêm do atlas
            // (GridManager.TileSlot); esta cor fica na "tampa" da lateral e em quem não tem a textura.
            if (n.StartsWith("forest_"))
            {
                side = new Color(0.45f, 0.31f, 0.19f);
                top = n == "forest_dirt" ? new Color(0.55f, 0.42f, 0.23f)
                    : n == "forest_mossdirt" ? new Color(0.49f, 0.50f, 0.24f)
                    : new Color(0.43f, 0.54f, 0.23f);
            }
            else if (n.Contains("water") || n.Contains("agua"))      { top = new Color(0.22f, 0.50f, 0.85f); side = new Color(0.16f, 0.34f, 0.60f); }
            else if (n.Contains("lava") || n.Contains("fire"))  { top = new Color(0.95f, 0.42f, 0.10f); side = new Color(0.35f, 0.16f, 0.12f); }
            else if (n.Contains("snow") || n.Contains("ice"))   { top = new Color(0.90f, 0.94f, 0.97f); side = new Color(0.60f, 0.68f, 0.76f); }
            else if (n.Contains("sand") || n.Contains("desert")){ top = new Color(0.86f, 0.76f, 0.50f); side = new Color(0.68f, 0.56f, 0.36f); }
            else if (n.Contains("stone") || n.Contains("rock") || n.Contains("brick") || n.Contains("wall"))
                                                                { top = new Color(0.58f, 0.59f, 0.62f); side = new Color(0.42f, 0.43f, 0.46f); }
            else if (n.Contains("dirt") || n.Contains("mud") || n.Contains("path") || n.Contains("road"))
                                                                { top = new Color(0.56f, 0.42f, 0.27f); }
            else if (n.Contains("wood") || n.Contains("plank")) { top = new Color(0.62f, 0.45f, 0.26f); side = new Color(0.44f, 0.31f, 0.18f); }

            var d = new Dictionary<string, Color>
            {
                { "top", top }, { "side", side }, { "side_dark", side * 0.74f },
            };
            _terrainCache[n] = d;
            return d;
        }
    }
}
