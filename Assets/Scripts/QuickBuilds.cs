namespace PangeaSkirmish
{
    /// <summary>
    /// Heróis prontos (2026-12-06): quem não quer montar um personagem escolhe um destes e joga.
    /// Nível 1, 15 pontos, só itens comuns e sem passar do peso. Ao usar, vira um personagem do perfil.
    /// </summary>
    public static class QuickBuilds
    {
        public class Build
        {
            public string Name, Blurb, Model, Weapon, Offhand, Head, Torso, Legs;
            public int STR, VIT, DEX, AGI, INT, WIS;

            /// <summary>Um preset novo (cópia própria: pode ser salvo e editado).</summary>
            public CharacterPreset Create() => new CharacterPreset
            {
                presetName = Name, modelId = Model, spritePath = CharacterLookCatalog.All[CharacterLookCatalog.IndexOf(Model)].spritePath,
                weaponId = Weapon, offhandId = Offhand, headId = Head, torsoId = Torso, legsId = Legs, level = 1,
                stats = new UnitStatBlock { STR = STR, VIT = VIT, DEX = DEX, AGI = AGI, INT = INT, WIS = WIS },
            };
        }

        private static Build B(string name, string blurb, string model, int str, int vit, int dex, int agi, int intel, int wis,
                               string weapon, string offhand, string head, string torso, string legs) =>
            new Build { Name = name, Blurb = blurb, Model = model, STR = str, VIT = vit, DEX = dex, AGI = agi, INT = intel, WIS = wis,
                        Weapon = weapon, Offhand = offhand, Head = head, Torso = torso, Legs = legs };

        public static readonly Build[] All =
        {
            B("Guerreiro",  "Linha de frente equilibrada: bate bem e aguenta.", "GuerreiroFbx",   5,4,2,2,1,1, "IronSword",   "Buckler",      "",            "LeatherVest", "LeatherBoots"),
            B("Guardião",   "Aguenta o golpe e segura a frente com o escudo.",  "TanqueFbx",      3,6,2,2,1,1, "Hatchet",     "WoodenShield", "LeatherHelm", "LeatherVest", "Sandals"),
            B("Bárbaro",    "Golpe pesado de duas mãos.",                       "GuerreiroFbx",   6,4,2,1,1,1, "IronAxe",     "",             "LeatherHelm", "LeatherVest", ""),
            B("Duelista",   "Duas armas, móvel e com mana para magias.",        "AventureiroFbx", 3,2,3,3,1,3, "Hatchet",     "Hatchet",      "ClothHood",   "LeatherVest", "Sandals"),
            B("Arqueiro",   "Ataca de longe com precisão.",                     "ArqueiraFbx",    1,2,6,4,1,1, "ShortBow",    "",             "ClothHood",   "LeatherVest", ""),
            B("Mago",       "Magias fortes, corpo frágil.",                     "MagoFbx",      1,2,2,2,5,3, "WoodenStaff", "",             "ClothHood",   "Tunic",       "Sandals"),
            B("Curandeiro", "Cura e dá suporte ao grupo.",                      "MagoFbx",      1,3,2,2,3,4, "Scepter",     "Buckler",      "",            "Tunic",       ""),
            B("Espadachim arcano", "Lâmina na mão e mana para se fortalecer.",  "AventureiroFbx", 4,3,2,2,1,3, "WoodenSword", "",             "",            "LeatherVest", "LeatherBoots"),
        };
    }
}
