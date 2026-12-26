using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    // Uma unidade posicionada no editor (sprite direto + time + posição + stats).
    [Serializable]
    public class UnitPlacement
    {
        public string spritePath = "";       // resourcePath do sprite (self-contained; fallback = CharacterSpriteCatalog.Default)
        public int    team    = 0;           // 0 = Player, 1 = Enemy
        public int    x       = 0;           // anchor.x
        public int    y       = 0;           // anchor.y
        public string displayName = "Unidade";
        public UnitStatBlock stats = new UnitStatBlock();
        public string weaponId = "";       // id no WeaponCatalog; vazio = sem arma
    }

    // Cenário completo: terreno (flatten) + unidades.
    [Serializable]
    public class MapData
    {
        public string mapName = "Novo Mapa";
        public int width  = 20;
        public int height = 20;
        public string[] terrainNames; // idx = x * height + y → nome do sprite de terreno (atlas)
        public int[] heights;      // idx = x * height + y → elevação do terreno
        public bool[] voidCells;   // idx = x * height + y → cell vazia (não renderiza)
        public string[] objectNames; // idx = x * height + y → nome do objeto (1 por célula) ou "" se vazio
        public List<UnitPlacement> units = new List<UnitPlacement>();
        /// <summary>Props de várias células (árvore gigante, rocha…), com bloqueio próprio (PropCatalog, 2026-12-19).</summary>
        public List<PropPlacement> props = new List<PropPlacement>();
        /// <summary>Célula de rampa (topo inclinado no visual; a regra de andar segue as alturas inteiras).</summary>
        public bool[] rampCells;
        /// <summary>Célula de parede de terreno do gerador (crista alta e intransponível). Só o gerador usa.</summary>
        public bool[] wallCells;
        /// <summary>Mapa do gerador (ForestGenerator): semente e coordenada global da célula (0,0), para a expansão continuar.</summary>
        public bool generated;
        public int genSeed, genOriginX, genOriginY;
        /// <summary>Planta de batalha (BattlePlan) que desenhou o mapa; 0 = floresta antiga, sem planta.</summary>
        public int genPlan;
        /// <summary>Por onde cada time entra (coordenada local). Vazio = metade ou quadrante do mapa (SpawnZone).</summary>
        public List<SpawnArea> spawns = new List<SpawnArea>();

        public int Flat(int x, int y) => x * height + y;
        public bool IsRamp(int x, int y) => rampCells != null && Flat(x, y) < rampCells.Length && rampCells[Flat(x, y)];
        public string TileAt(int x, int y)  => terrainNames[Flat(x, y)] ?? "";
        public string TerrainAt(int x, int y) => terrainNames[Flat(x, y)] ?? "";
        public int HeightAt(int x, int y) => heights[Flat(x, y)];
        public bool IsVoid(int x, int y)  => voidCells != null && voidCells[Flat(x, y)];
        public string ObjectAt(int x, int y) => (objectNames != null && Flat(x, y) < objectNames.Length) ? objectNames[Flat(x, y)] : "";
        public void SetObject(int x, int y, string name)
        {
            if (objectNames == null) objectNames = new string[width * height];
            objectNames[Flat(x, y)] = name ?? "";
        }

        // Mapa novo e vazio: tudo grama plana (tile 0, altura 0, sem objetos).
        public static MapData CreateEmpty(int w, int h)
        {
            var m = new MapData { width = w, height = h,
                terrainNames = new string[w * h],
                heights = new int[w * h],
                voidCells = new bool[w * h], objectNames = new string[w * h] };
            for (int i = 0; i < w * h; i++) { m.terrainNames[i] = "grass_tile_full"; m.heights[i] = 0; m.voidCells[i] = false; m.objectNames[i] = ""; }
            return m;
        }

        public void SetVoid(int x, int y, bool v)
        {
            if (voidCells == null) voidCells = new bool[width * height];
            voidCells[Flat(x, y)] = v;
        }
    }

    /// <summary>Uma entrada de um time no mapa: retângulo de células onde o corpo inteiro pode nascer.</summary>
    [Serializable]
    public class SpawnArea
    {
        public int team, x, y, w, h;
        public RectInt Rect => new RectInt(x, y, w, h);
    }

    // Sobrevive ao LoadScene (igual RuntimeTuning). null = batalha padrão.
    public static class RuntimeMap { public static MapData Selected; }

    // Personagem salvo pelo jogador — reutilizável entre mapas.
    [Serializable]
    public class CharacterPreset
    {
        public string presetName = "Personagem";
        public string spritePath = "";       // resourcePath do sprite escolhido (novo modelo)
        public string classId    = "";       // LEGADO — usado apenas para migração no load; não usar em código novo
        public string weaponId   = "Hatchet";      // mão direita
        // Equipamento (GDD-021). Vazio = nada no slot. Presets antigos ganham o kit da arma ao carregar.
        public string offhandId  = "";             // mão esquerda: arma de 1 mão ou escudo
        public string headId     = "";
        public string torsoId    = "";
        public string legsId     = "";
        /// <summary>Corpo 3D (CharacterLookCatalog). Vazio = automático pela arma. Presets antigos não têm e caem no automático.</summary>
        public string modelId    = "";
        public UnitStatBlock stats = new UnitStatBlock();
        // Progressão (GDD-024). 0 = sem nível gravado (preset antigo): o perfil migra ao carregar.
        public int level = 0;
        public int xp = 0;
        /// <summary>Mochila do personagem salvo (2026-12-01): ids de itens, armas e poções. Volta da descida e
        /// troca com o equipamento na tela de edição. Até Unit.BackpackSize.</summary>
        public List<string> backpack = new List<string>();
        // IA nova das feras (2026-12-06): replicado no JSON do preset (lockstep e reconexão). Jogadores: vazio/0.
        /// <summary>Magias que a IA conhece (vazio = todas). Copiado para Unit.grimoire no spawn.</summary>
        public List<string> grimoire = new List<string>();
        /// <summary>Dificuldade da IA: 0 = legado (tutorial); 1..5 = clamp(camada,1,5).</summary>
        public int aiTier = 0;
        /// <summary>Papel (BeastRole como int): 0 nenhum, 1 Bruto, 2 Conjurador, 3 Suporte, 4 Escaramuçador.</summary>
        public int aiRole = 0;
    }

    // Personagem selecionado no menu principal para usar na batalha default.
    public static class RuntimeSelectedCharacter
    {
        public static CharacterPreset Active;
    }

    // Catálogo de sprites disponíveis para personagens (substitui o conceito de "classe").
    [Serializable]
    public class CharacterSpriteDef
    {
        public string displayName;
        public string resourcePath;
    }

    /// <summary>Aparência 3D do personagem na criação: qual corpo (modelo de Resources/Models/Base) ele usa.</summary>
    public class CharacterLookDef { public string displayName; public string modelId; public string spritePath; public string blurb; }

    public static class CharacterLookCatalog
    {
        private const string Fighter = "Sprites/TinyTactics/Characters/fighter";
        private const string MageSprite = "Sprites/TinyTactics/Characters/mage";
        public static readonly CharacterLookDef[] All =
        {
            new CharacterLookDef { displayName = "Automático",  modelId = "",               spritePath = Fighter,    blurb = "O corpo acompanha a arma: cajado vira Mago, arco vira Arqueira, lâmina vira Guerreiro." },
            new CharacterLookDef { displayName = "Guerreiro",   modelId = "GuerreiroFbx",   spritePath = Fighter,    blurb = "Armadura de placas e capa." },
            new CharacterLookDef { displayName = "Tanque",      modelId = "TanqueFbx",      spritePath = Fighter,    blurb = "Armadura pesada, feito para segurar a frente." },
            new CharacterLookDef { displayName = "Arqueira",    modelId = "ArqueiraFbx",    spritePath = Fighter,    blurb = "Colete acolchoado, capuz e aljava nas costas." },
            new CharacterLookDef { displayName = "Mago",        modelId = "MagoFbx",        spritePath = MageSprite, blurb = "Manto longo e capuz." },
            new CharacterLookDef { displayName = "Aventureiro", modelId = "AventureiroFbx", spritePath = Fighter,    blurb = "Roupa de viagem, sem armadura." },
        };

        public static int IndexOf(string modelId)
        {
            string id = UnitModel3D.FbxBody(modelId ?? "");   // perfis antigos guardam "Warrior", "Mage"...
            for (int i = 0; i < All.Length; i++) if (All[i].modelId == id) return i;
            return 0;
        }
    }

    public static class CharacterSpriteCatalog
    {
        public static readonly CharacterSpriteDef[] All =
        {
            new CharacterSpriteDef { displayName="Guerreiro", resourcePath="Sprites/TinyTactics/Characters/fighter"  },
            new CharacterSpriteDef { displayName="Mago",      resourcePath="Sprites/TinyTactics/Characters/mage"     },
            new CharacterSpriteDef { displayName="Clérigo",   resourcePath="Sprites/TinyTactics/Characters/cleric"   },
        };

        public static string Default => All[0].resourcePath;

        public static CharacterSpriteDef GetByPath(string path)
        {
            foreach (var s in All) if (s.resourcePath == path) return s;
            return All[0];
        }

        /// <summary>Converte classId legado (fighter/mage/cleric) para resourcePath.</summary>
        public static string LegacySprite(string classId)
        {
            if (classId == "mage")   return "Sprites/TinyTactics/Characters/mage";
            if (classId == "cleric") return "Sprites/TinyTactics/Characters/cleric";
            return "Sprites/TinyTactics/Characters/fighter"; // fighter ou qualquer valor desconhecido
        }
    }


    // Catálogo de armas.
    public static class WeaponCatalog
    {
        // Fallback hardcoded das 6 armas, caso GameTuning não carregue.
        private static readonly WeaponDef[] _fallback = {
            new WeaponDef{ id="Hatchet",     displayName="Machado",        damage=5, range=3, attackTicks=1, shape=AttackShapeKind.Arc, shapeWidth=9, shapeLength=3, blockHardness=2 },
            new WeaponDef{ id="IronAxe",     displayName="Machado de Ferro",damage=4, range=6, attackTicks=2, shape=AttackShapeKind.Arc, shapeWidth=9, shapeLength=6, blockHardness=2 },
            new WeaponDef{ id="WoodenSword", displayName="Espada de Madeira",damage=7, range=9, attackTicks=1, shape=AttackShapeKind.Line, shapeWidth=3, shapeLength=6, blockHardness=3 },
            new WeaponDef{ id="IronSword",   displayName="Espada de Ferro", damage=4, range=12, attackTicks=1, shape=AttackShapeKind.Arc, shapeWidth=9, shapeLength=3, blockHardness=3 },
            new WeaponDef{ id="WoodenStaff", displayName="Cajado",          damage=8, range=21, attackTicks=2, shape=AttackShapeKind.Line, shapeWidth=3, shapeLength=9, blockHardness=2 },
            new WeaponDef{ id="Scepter",     displayName="Cetro",           damage=3, range=18, attackTicks=1, shape=AttackShapeKind.Square, shapeWidth=6, shapeLength=6, blockHardness=2 },
        };

        public static WeaponDef[] All()
        {
            var t = RuntimeTuning.Active ?? Resources.Load<GameTuning>("GameTuning");
            return (t != null && t.weapons != null && t.weapons.Length > 0) ? t.weapons : _fallback;
        }

        // Armas com raridade (2026-11-30, Marcus): "IronSword@1" = Rara (+1 alcance, +2 dano), "@2" = Épica (+2, +4).
        private static readonly Dictionary<string, WeaponDef> _rare = new Dictionary<string, WeaponDef>();
        public static string BaseId(string id) { if (id == null) return null; int at = id.IndexOf('@'); return at < 0 ? id : id.Substring(0, at); }
        public static int RarityOf(string id) { if (id == null) return 0; int at = id.IndexOf('@'); return at < 0 ? 0 : (int.TryParse(id.Substring(at + 1), out int r) ? Mathf.Clamp(r, 0, 2) : 0); }

        public static WeaponDef Get(string id) // null se id vazio/"none"; senão acha por id (fallback null)
        {
            if (string.IsNullOrEmpty(id) || id == "none") return null;
            int rar = RarityOf(id);
            if (rar > 0)
            {
                if (_rare.TryGetValue(id, out var cached)) return cached;
                var b = Get(BaseId(id));
                if (b == null) return null;
                var w = (WeaponDef)b.MemberwiseCloneShallow();
                w.range = b.range + rar; w.rarityRange = b.rarityRange + rar; w.damage = b.damage + 2 * rar;
                w.displayName = b.displayName + (rar == 2 ? " Épica" : " Rara");
                _rare[id] = w;
                return w;
            }
            var weapons = All();
            foreach (var w in weapons) if (w.id == id) return w;
            if (id == "Claws" || id == "ClawsLarge") return BeastClaws(id == "ClawsLarge");
            return null; // id não encontrado
        }

        /// <summary>
        /// Garras das feras (balanceamento 2026-11-13): arma de verdade, fora do catálogo de
        /// criação. Antes as feras batiam com o dano de desarmado (~1,5) e não tiravam vida.
        /// 2026-11-29: dano 1 e sem alcance extra — o tamanho da fera já dá o reach (UnitSize).
        /// </summary>
        public static WeaponDef BeastClaws(bool large)
        {
            var t = Tuning.Get();
            return new WeaponDef
            {
                id = large ? "ClawsLarge" : "Claws", displayName = "Garras",
                damage = t != null ? t.beastClawDamage : 7, attackTicks = t != null ? t.beastClawTicks : 2,
                range = 0, shape = AttackShapeKind.Cross, shapeWidth = 3, shapeLength = 3, blockHardness = 1,   // cruz pequena (5 tiles)
            };
        }
    }

    // "Pincéis" do editor de terreno: cada um aplica (tileIndex, height) a uma célula.
    // "Pincéis" do editor de terreno — referenciados pelo NOME do sprite no atlas.
    [Serializable]
    public class TileBrush
    {
        public string name;        // rótulo na UI
        public string spriteName;  // nome exato do sprite no .meta (ex.: "grass_tile_full")
        public TileKind kind;      // Terrain / Ramp / Object
        public int height;         // full=+2, half=+1, água=-2/-1; objeto=0
        public bool isWall;        // objeto sólido bloqueia a célula
        public string dir;         // direção da rampa (NO/NE/SO/SE)
    }
    public static class TilePalette
    {
        // Paleta curada — 22 sprites nomeados no atlas (Mareus revisou no Sprite Editor).
        // Ignora tileset_8 / tileset_20 (não revisados).
        public static readonly TileBrush[] Brushes =
        {
            // ── Terreno ──
            new TileBrush{ name="Grama full",  spriteName="grass_tile_full",  kind=TileKind.Terrain, height=2,  isWall=false },
            new TileBrush{ name="Grama half",  spriteName="grass_tile_half",  kind=TileKind.Terrain, height=1,  isWall=false },
            new TileBrush{ name="Água full",   spriteName="water_full",       kind=TileKind.Terrain, height=-2, isWall=false },
            new TileBrush{ name="Água half",   spriteName="water_half",       kind=TileKind.Terrain, height=-1, isWall=false },
            // Rampas direcionais (ponte de altura)
            new TileBrush{ name="Rampa NO",    spriteName="grass_tile_ramp_NO", kind=TileKind.Ramp, height=0, isWall=false, dir="NO" },
            new TileBrush{ name="Rampa NE",    spriteName="grass_tile_ramp_NE", kind=TileKind.Ramp, height=0, isWall=false, dir="NE" },
            new TileBrush{ name="Rampa SO",    spriteName="grass_tile_ramp_SO", kind=TileKind.Ramp, height=0, isWall=false, dir="SO" },
            new TileBrush{ name="Rampa SE",    spriteName="grass_tile_ramp_SE", kind=TileKind.Ramp, height=0, isWall=false, dir="SE" },
            // Penhascos / taludes (terreno decorativo de borda)
            new TileBrush{ name="Penhasco SO", spriteName="grass_cliff_SO",   kind=TileKind.Terrain, height=0, isWall=false },
            new TileBrush{ name="Penhasco SE", spriteName="grass_cliff_SE",   kind=TileKind.Terrain, height=0, isWall=false },
            new TileBrush{ name="Talude NO",   spriteName="grass_slide_NO",   kind=TileKind.Terrain, height=0, isWall=false },
            new TileBrush{ name="Talude NE",   spriteName="grass_slide_NE",   kind=TileKind.Terrain, height=0, isWall=false },
            new TileBrush{ name="Talude SO",   spriteName="grass_slide_SO",   kind=TileKind.Terrain, height=0, isWall=false },
            new TileBrush{ name="Talude SE",   spriteName="grass_slide_SE",   kind=TileKind.Terrain, height=0, isWall=false },
            new TileBrush{ name="Escada NE",   spriteName="stairs_NE",        kind=TileKind.Ramp, height=0, isWall=false, dir="NE" },
            new TileBrush{ name="Escada NO",   spriteName="stairs_NO",        kind=TileKind.Ramp, height=0, isWall=false, dir="NO" },
            // ── Objetos (1 por célula) ──
            new TileBrush{ name="Árvore",      spriteName="tree",    kind=TileKind.Object, height=0, isWall=true  },
            new TileBrush{ name="Pedra 1",     spriteName="stone_1", kind=TileKind.Object, height=0, isWall=true  },
            new TileBrush{ name="Pedra 2",     spriteName="stone_2", kind=TileKind.Object, height=0, isWall=true  },
            new TileBrush{ name="Arbusto",     spriteName="bush",    kind=TileKind.Object, height=0, isWall=false },
            // Utilitário
            new TileBrush{ name="Apagar (void)", spriteName="",      kind=TileKind.Terrain, height=0, isWall=false },
        };
    }
}
