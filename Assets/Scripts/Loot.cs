using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Loot do Coop (GDD-024 etapa B): drops das feras, baú no fim da camada e o baú do grupo,
    /// onde cada um pega (troca com o que tinha), vende ou deixa itens. Itens valem durante a
    /// descida, como as cartas (GDD-021 §7). Regras puras e determinísticas; a rede fica no PlacementSync.
    /// </summary>
    /// <summary>Voto no baú do grupo. Valores fixos: vão pela rede como int.</summary>
    public enum LootVote { None, Need, Greed, Pass }

    public static class Loot
    {
        public const float BeastDropChance = 0.08f;

        public static int SellPrice(Rarity r) => r == Rarity.Epic ? 25 : r == Rarity.Rare ? 12 : 5;
        public static int SellPrice(ItemDef it) => it == null ? 0 : SellPrice(it.rarity);

        /// <summary>Raridade pela profundidade (mesma curva das cartas).</summary>
        public static Rarity RollRarity(System.Random rng, int layer)
        {
            float rareP = layer <= 2 ? 0.30f : layer <= 4 ? 0.55f : 0.60f;
            float epicP = layer <= 2 ? 0f : layer <= 4 ? 0.10f : 0.30f;
            double roll = rng.NextDouble();
            return roll < epicP ? Rarity.Epic : roll < epicP + rareP ? Rarity.Rare : Rarity.Common;
        }

        public static ItemDef RollItem(System.Random rng, int layer)
        {
            var rar = RollRarity(rng, layer);
            var pool = new List<ItemDef>();
            foreach (var it in ItemCatalog.All) if (it.rarity == rar) pool.Add(it);
            if (pool.Count == 0) foreach (var it in ItemCatalog.All) pool.Add(it);
            return pool[rng.Next(pool.Count)];
        }

        // ── Recompensas do baú além de equipamento (2026-11-30, Marcus) ──
        // "attr:STR:1" pontos de atributo (aplicados ao ganhar, valem na descida);
        // "now:heal|mana|stamina" consumível imediato (efeito ao ganhar); "pot:heal|mana|stamina" poção guardada na mochila.
        public static bool IsAttr(string id) => id != null && id.StartsWith("attr:");
        public static bool IsInstant(string id) => id != null && id.StartsWith("now:");
        public static bool IsPotion(string id) => id != null && id.StartsWith("pot:");
        /// <summary>Pode votar Preciso? Equipamento que cabe, ou qualquer atributo/consumível.</summary>
        public static bool CanNeed(Unit u, string id) => AppliesOnWin(id) || IsPotion(id) || CanEquipId(u, id, out _);

        /// <summary>Ganhou e já aplica (não vai para a mochila).</summary>
        public static bool AppliesOnWin(string id) => IsAttr(id) || IsInstant(id);

        private static string Kind(string id) { int c = id.IndexOf(':'); return c < 0 ? "" : id.Substring(c + 1); }
        private static string ResName(string k) => k == "mana" ? "Mana" : k == "stamina" ? "Stamina" : "Vida";

        public static string NameOf(string id)
        {
            var it = ItemCatalog.Get(id); if (it != null) return it.displayName;
            var w = BagWeapon(id); if (w != null) return w.displayName;
            if (IsAttr(id)) { var p = id.Split(':'); return $"+{p[2]} {p[1]}"; }
            if (IsInstant(id)) return $"Elixir de {ResName(Kind(id))}";
            if (IsPotion(id)) return $"Poção de {ResName(Kind(id))}";
            return id;
        }

        /// <summary>0 comum, 1 raro, 2 épico.</summary>
        public static int RarityIndex(string id)
        {
            var it = ItemCatalog.Get(id); if (it != null) return (int)it.rarity;
            if (BagWeapon(id) != null) return WeaponCatalog.RarityOf(id);
            if (IsAttr(id)) { var p = id.Split(':'); return int.TryParse(p[2], out int n) ? Mathf.Clamp(n - 1, 0, 2) : 0; }
            return 0;
        }

        public static string KindLabel(string id) =>
            ItemCatalog.Get(id) != null ? Equipment.SlotName(ItemCatalog.Get(id).slot, ItemCatalog.Get(id).isShield)
            : BagWeapon(id) != null ? (Equipment.IsTwoHanded(id) ? "arma · 2 mãos" : "arma · 1 mão")
            : IsAttr(id) ? "atributo" : IsInstant(id) ? "efeito imediato" : IsPotion(id) ? "poção" : "";

        public static string EffectText(string id)
        {
            if (IsAttr(id)) { var p = id.Split(':'); return $"Soma +{p[2]} em {p[1]} ao ganhar. Vale até o fim da expedição."; }
            if (IsInstant(id)) return $"Ao ganhar, recupera {(Kind(id) == "stamina" ? "toda a" : "metade da")} {ResName(Kind(id))} na hora.";
            if (IsPotion(id)) return $"Guardada na mochila. Usar recupera {(Kind(id) == "stamina" ? "toda a" : "metade da")} {ResName(Kind(id))}.";
            return "";
        }

        /// <summary>O que um consumível devolve (poção ou elixir). Conta pura: o jogo e o "fim do plano" usam a mesma.</summary>
        public static void PotionGain(string id, int maxHp, int maxMana, int maxStamina, ref int hp, ref int mana, ref int stamina)
        {
            if (!IsInstant(id) && !IsPotion(id)) return;
            switch (Kind(id))
            {
                case "mana":    mana = Mathf.Min(maxMana, mana + Mathf.CeilToInt(maxMana * 0.5f)); break;
                case "stamina": stamina = maxStamina; break;
                default:        hp = Mathf.Min(maxHp, hp + Mathf.CeilToInt(maxHp * 0.5f)); break;
            }
        }

        /// <summary>Atributo ou consumível: aplica na unidade. true = teve efeito.</summary>
        public static bool ApplyEffect(Unit u, string id)
        {
            if (u == null || u.IsDead) return false;
            if (IsAttr(id))
            {
                var p = id.Split(':');
                if (!System.Enum.TryParse(p[1], out Attr a) || !int.TryParse(p[2], out int n)) return false;
                Equipment.AddAttr(u.stats, a, n);
                u.ReapplyEquipment();
                return true;
            }
            if (!IsInstant(id) && !IsPotion(id)) return false;
            PotionGain(id, u.stats.MaxHP, u.stats.MaxMana, u.stats.MaxStamina, ref u.currentHP, ref u.currentMana, ref u.currentStamina);
            return true;
        }

        /// <summary>Um prêmio do baú: equipamento (armadura/escudo 45%, arma 20%), atributo 15%, elixir 10%, poção 10%.</summary>
        public static string RollReward(System.Random rng, int layer)
        {
            double k = rng.NextDouble();
            if (k < 0.45) return RollItem(rng, layer).id;
            if (k < 0.65)
            {
                var all = WeaponCatalog.All();
                var w = all[rng.Next(all.Length)];
                int r = (int)RollRarity(rng, layer);
                return r == 0 ? w.id : $"{w.id}@{r}";
            }
            string[] res = { "heal", "mana", "stamina" };
            if (k < 0.80)
            {
                int pts = layer <= 2 ? 1 : layer <= 4 ? 2 : 3;
                return $"attr:{(Attr)rng.Next(6)}:{pts}";
            }
            if (k < 0.90) return "now:" + res[rng.Next(3)];
            return "pot:" + res[rng.Next(3)];
        }

        /// <summary>Itens da camada vencida: cada fera abatida tem BeastDropChance de deixar um item;
        /// o baú traz 1 por personagem + 1. Mesma semente → mesmos itens.</summary>
        public static List<string> Generate(int layer, int beastsKilled, int players, int seed)
        {
            var rng = new System.Random(unchecked(seed * 31 + layer * 7919 + 101));
            var items = new List<string>();
            for (int i = 0; i < beastsKilled; i++)
                if (rng.NextDouble() < BeastDropChance) items.Add(RollItem(rng, layer).id);
            int chest = Mathf.Max(1, players) + 1;
            for (int i = 0; i < chest; i++) items.Add(RollReward(rng, layer));
            return items;
        }

        // ── Baú do grupo por votação (2026-11-30, Marcus): Preciso > Quero; empate sorteado; ninguém → moedas ──
        public const float RollSeconds = 24f;

        /// <summary>
        /// Quem leva o item. Preciso ganha de Quero; empate na mesma prioridade sorteia com a semente da
        /// camada e o índice do item (todas as máquinas chegam no mesmo). 0 = ninguém quis.
        /// </summary>
        public static uint ResolveRoll(IReadOnlyDictionary<uint, LootVote> votes, int seed, int rollIndex)
        {
            if (votes == null) return 0;
            var best = new List<uint>();
            foreach (var want in new[] { LootVote.Need, LootVote.Greed })
            {
                foreach (var kv in votes) if (kv.Value == want) best.Add(kv.Key);
                if (best.Count > 0) break;
            }
            if (best.Count == 0) return 0;
            best.Sort();
            var rng = new System.Random(unchecked(seed * 131 + rollIndex * 7 + 17));
            return best[rng.Next(best.Count)];
        }

        // ── Mochila (2026-11-30): ganhos vão para ela; equipar troca com o que está no corpo ──
        public static bool BagHasRoom(Unit u) => u != null && u.backpack.Count < Unit.BackpackSize;

        // Armas também cabem na mochila (2026-11-30): id do WeaponCatalog, sempre na mão direita.
        public static WeaponDef BagWeapon(string id)
        {
            if (string.IsNullOrEmpty(id) || id == "Claws" || id == "ClawsLarge") return null;
            return ItemCatalog.Get(id) == null ? WeaponCatalog.Get(id) : null;
        }
        public static bool IsBagItem(string id) => ItemCatalog.Get(id) != null || BagWeapon(id) != null || IsPotion(id);
        public static ItemSlot SlotOf(string id) { var it = ItemCatalog.Get(id); return it != null ? it.slot : ItemSlot.RightHand; }
        public static int SellPrice(string id) { var it = ItemCatalog.Get(id); return it != null ? SellPrice(it) : IsBagItem(id) ? SellPrice((Rarity)RarityIndex(id)) : 0; }

        /// <summary>Dá para equipar este id da mochila? Arma de 2 mãos com algo na esquerda precisa de 1 espaço livre para guardá-lo.</summary>
        public static bool CanEquipId(Unit u, string id, out string why)
        {
            if (IsPotion(id) || AppliesOnWin(id)) { why = "não é equipamento"; return false; }
            var w = BagWeapon(id);
            if (w == null) return CanEquip(u, ItemCatalog.Get(id), out why);
            why = "";
            if (u == null) { why = "item sumiu"; return false; }
            if (Equipment.IsTwoHanded(w) && !string.IsNullOrEmpty(u.offhandId) && !string.IsNullOrEmpty(u.weaponId) && u.backpack.Count >= Unit.BackpackSize)
            { why = "mochila cheia para guardar a mão esquerda"; return false; }
            return true;
        }

        /// <summary>Guarda na mochila; cheia (ou sem dono), vai para o baú do grupo. true = foi para a mochila.</summary>
        public static bool BagAdd(Unit u, string itemId, List<string> stash)
        {
            if (!IsBagItem(itemId)) return false;
            if (BagHasRoom(u)) { u.backpack.Add(itemId); return true; }
            stash?.Add(itemId);
            return false;
        }

        /// <summary>Equipa o item da mochila; o que estava no corpo volta para o mesmo lugar da mochila.</summary>
        public static bool BagEquip(Unit u, int index)
        {
            if (u == null || index < 0 || index >= u.backpack.Count) return false;
            string id = u.backpack[index];
            if (!CanEquipId(u, id, out _)) return false;
            var w = BagWeapon(id);
            if (w != null)
            {
                string oldW = u.weaponId;
                u.weaponId = id;   // com a raridade ("IronSword@1")
                if (BagWeapon(oldW) != null) u.backpack[index] = oldW; else u.backpack.RemoveAt(index);
                // 2 mãos: o que estava na esquerda (escudo ou 2ª arma) vai para a mochila.
                if (Equipment.IsTwoHanded(w) && !string.IsNullOrEmpty(u.offhandId))
                {
                    if (IsBagItem(u.offhandId)) u.backpack.Add(u.offhandId);
                    u.offhandId = "";
                }
                u.ReapplyEquipment();
                return true;
            }
            var it = ItemCatalog.Get(id);
            string old = Current(u, it.slot);
            Set(u, it.slot, it.id);
            if (ItemCatalog.Get(old) != null) u.backpack[index] = old; else u.backpack.RemoveAt(index);
            u.ReapplyEquipment();
            return true;
        }

        // ── Mochila do personagem salvo (2026-12-01): as mesmas regras, fora da batalha (tela de edição) ──
        public static string Slot(CharacterPreset p, ItemSlot s) => (s switch
        {
            ItemSlot.Head => p.headId, ItemSlot.Torso => p.torsoId, ItemSlot.Legs => p.legsId,
            ItemSlot.RightHand => p.weaponId, _ => p.offhandId,
        }) ?? "";

        private static void SetSlot(CharacterPreset p, ItemSlot s, string id)
        {
            switch (s)
            {
                case ItemSlot.Head: p.headId = id; break;
                case ItemSlot.Torso: p.torsoId = id; break;
                case ItemSlot.Legs: p.legsId = id; break;
                case ItemSlot.RightHand: p.weaponId = id; break;
                default: p.offhandId = id; break;
            }
        }

        /// <summary>Slot que o item da mochila ocupa (armas sempre na mão direita). Null = não é equipamento.</summary>
        public static ItemSlot? TargetSlot(string id)
        {
            if (BagWeapon(id) != null) return ItemSlot.RightHand;
            var it = ItemCatalog.Get(id);
            return it != null ? it.slot : (ItemSlot?)null;
        }

        /// <summary>O que sai do corpo se equipar este item: o do slot e, por causa das 2 mãos, o da outra mão.</summary>
        public static List<string> WouldUnequip(CharacterPreset p, string id)
        {
            var l = new List<string>();
            var slot = TargetSlot(id);
            if (p == null || slot == null) return l;
            string cur = Slot(p, slot.Value);
            if (!string.IsNullOrEmpty(cur)) l.Add(cur);
            if (slot == ItemSlot.RightHand && Equipment.IsTwoHanded(id) && !string.IsNullOrEmpty(p.offhandId)) l.Add(p.offhandId);
            if (slot == ItemSlot.LeftHand && Equipment.IsTwoHanded(p.weaponId)) l.Add(p.weaponId);
            return l;
        }

        public static bool CanEquip(CharacterPreset p, int index, out string why)
        {
            why = "";
            if (p?.backpack == null || index < 0 || index >= p.backpack.Count) { why = "item sumiu"; return false; }
            string id = p.backpack[index];
            if (TargetSlot(id) == null) { why = IsPotion(id) ? "poção: só se usa em batalha" : "não é equipamento"; return false; }
            // A mão direita nunca fica vazia: arma de 2 mãos trocada por escudo precisa de outra arma.
            if (TargetSlot(id) == ItemSlot.LeftHand && Equipment.IsTwoHanded(p.weaponId)) { why = "a arma atual usa as 2 mãos: equipe antes uma arma de 1 mão"; return false; }
            int after = p.backpack.Count - 1 + WouldUnequip(p, id).Count;
            if (after > Unit.BackpackSize) { why = "mochila cheia"; return false; }
            return true;
        }

        /// <summary>Equipa o item da mochila; o que sai do corpo volta para a mochila (no mesmo lugar, se der).</summary>
        public static bool Equip(CharacterPreset p, int index, out string why)
        {
            if (!CanEquip(p, index, out why)) return false;
            string id = p.backpack[index];
            var slot = TargetSlot(id).Value;
            var outIds = WouldUnequip(p, id);
            p.backpack.RemoveAt(index);
            SetSlot(p, slot, id);
            if (slot == ItemSlot.RightHand && Equipment.IsTwoHanded(id)) p.offhandId = "";
            for (int i = 0; i < outIds.Count; i++)
            {
                if (i == 0) p.backpack.Insert(Mathf.Min(index, p.backpack.Count), outIds[i]); else p.backpack.Add(outIds[i]);
            }
            return true;
        }

        /// <summary>Guarda o item do slot na mochila. A mão direita não esvazia (a batalha daria um Machado no lugar).</summary>
        public static bool Unequip(CharacterPreset p, ItemSlot s, out string why)
        {
            why = "";
            string cur = Slot(p, s);
            if (string.IsNullOrEmpty(cur)) { why = "slot vazio"; return false; }
            if (s == ItemSlot.RightHand) { why = "a mão direita precisa de uma arma: troque por outra da mochila"; return false; }
            if (p.backpack == null) p.backpack = new List<string>();
            if (p.backpack.Count >= Unit.BackpackSize) { why = "mochila cheia"; return false; }
            SetSlot(p, s, "");
            p.backpack.Add(cur);
            return true;
        }

        /// <summary>Tira do corpo para a mochila (precisa de espaço).</summary>
        public static bool Unequip(Unit u, ItemSlot s)
        {
            if (!BagHasRoom(u)) return false;
            string cur = Current(u, s);
            if (!IsBagItem(cur)) return false;
            if (s == ItemSlot.RightHand) u.weaponId = ""; else Set(u, s, "");
            u.backpack.Add(cur);
            u.ReapplyEquipment();
            return true;
        }

        /// <summary>Entrega o item ganho: equipa se couber (o antigo vai para o baú do grupo); senão vai para o baú.</summary>
        public static void Give(Unit u, string itemId, List<string> stash)
        {
            var it = ItemCatalog.Get(itemId);
            if (it == null || stash == null) return;
            if (u == null || !CanEquip(u, it, out _)) { stash.Add(itemId); return; }
            string old = Current(u, it.slot);
            Set(u, it.slot, it.id);
            if (ItemCatalog.Get(old) != null) stash.Add(old);
            u.ReapplyEquipment();
        }

        /// <summary>O item cabe nesta unidade? (escudo não cabe com arma de 2 mãos)</summary>
        public static bool CanEquip(Unit u, ItemDef it, out string why)
        {
            why = "";
            if (u == null || it == null) { why = "item sumiu"; return false; }
            if (it.isShield && Equipment.IsTwoHanded(u.weaponId)) { why = "arma de 2 mãos não deixa usar escudo"; return false; }
            return true;
        }

        private static string Get(Unit u, ItemSlot s) => s switch
        {
            ItemSlot.Head => u.headId, ItemSlot.Torso => u.torsoId, ItemSlot.Legs => u.legsId,
            ItemSlot.LeftHand => u.offhandId, _ => u.weaponId
        };

        private static void Set(Unit u, ItemSlot s, string id)
        {
            switch (s)
            {
                case ItemSlot.Head: u.headId = id; break;
                case ItemSlot.Torso: u.torsoId = id; break;
                case ItemSlot.Legs: u.legsId = id; break;
                case ItemSlot.LeftHand: u.offhandId = id; break;
            }
        }

        /// <summary>O que a unidade usa no slot do item (id vazio = nada).</summary>
        public static string Current(Unit u, ItemSlot s) => u == null ? "" : Get(u, s) ?? "";

        /// <summary>Equipa o item do baú; o que a unidade usava no slot volta para o baú (a troca do grupo).</summary>
        public static bool Take(Unit u, List<string> stash, int index)
        {
            if (stash == null || index < 0 || index >= stash.Count) return false;
            var it = ItemCatalog.Get(stash[index]);
            if (!CanEquip(u, it, out _)) return false;
            string old = Current(u, it.slot);
            stash.RemoveAt(index);
            Set(u, it.slot, it.id);
            // Só volta para o baú o que é item do catálogo (uma arma de 1 mão na mão esquerda some, como nas cartas).
            if (ItemCatalog.Get(old) != null) stash.Add(old);
            u.ReapplyEquipment();
            return true;
        }

        /// <summary>Tira o item da unidade e deixa no baú para outro pegar.</summary>
        public static bool Leave(Unit u, ItemSlot s, List<string> stash)
        {
            if (u == null || stash == null || s == ItemSlot.RightHand) return false;
            string cur = Current(u, s);
            if (ItemCatalog.Get(cur) == null) return false;
            Set(u, s, "");
            stash.Add(cur);
            u.ReapplyEquipment();
            return true;
        }

        /// <summary>Vende o item do baú: sai do baú e devolve o preço.</summary>
        public static int Sell(List<string> stash, int index)
        {
            if (stash == null || index < 0 || index >= stash.Count) return 0;
            int price = SellPrice(ItemCatalog.Get(stash[index]));
            stash.RemoveAt(index);
            return price;
        }

        /// <summary>
        /// O que o item faz e o que muda em relação ao que a unidade usa no mesmo slot (2026-11-14).
        /// Linhas de diferença: "+2 defesa", "−1 peso"; verde = melhor, vermelho = pior.
        /// </summary>
        public static string Details(ItemDef it, ItemDef current)
        {
            if (it == null) return "";
            var sb = new System.Text.StringBuilder(it.Summary());
            if (current == null) { sb.Append("\n<size=12>Você não usa nada neste slot.</size>"); return sb.ToString(); }
            if (current.id == it.id) { sb.Append("\n<size=12>Igual ao que você já usa.</size>"); return sb.ToString(); }
            var diff = new List<string>();
            void D(string name, int now, int was, bool lowerIsBetter = false)
            {
                int d = now - was;
                if (d == 0) return;
                bool good = lowerIsBetter ? d < 0 : d > 0;
                diff.Add($"<color=#{(good ? "227446" : "a82c2c")}>{(d > 0 ? "+" : "−")}{Mathf.Abs(d)} {name}</color>");
            }
            D("defesa", it.physDef, current.physDef);
            D("defesa mágica", it.magDef, current.magDef);
            D("bloqueio", it.shieldHardness, current.shieldHardness);
            D("peso", it.weight, current.weight, lowerIsBetter: true);
            if (it.attrBonus != current.attrBonus || it.attr != current.attr)
            {
                if (current.attrBonus > 0) diff.Add($"<color=#a82c2c>perde +{current.attrBonus} {current.attr}</color>");
                if (it.attrBonus > 0) diff.Add($"<color=#227446>ganha +{it.attrBonus} {it.attr}</color>");
            }
            if (it.effect != current.effect)
            {
                if (current.effect != ItemEffect.None) diff.Add($"<color=#a82c2c>perde {Equipment.EffectName(current.effect)}</color>");
                if (it.effect != ItemEffect.None) diff.Add($"<color=#227446>ganha {Equipment.EffectName(it.effect)}</color>");
            }
            sb.Append($"\n<size=12>No lugar de {current.displayName} ({current.Summary()}):</size>\n");
            sb.Append(diff.Count > 0 ? string.Join(" · ", diff) : "sem diferença nos números");
            return sb.ToString();
        }

        public static string Describe(ItemDef it) =>
            it == null ? "—" : $"{it.displayName} <size=12><color=#{ColorUtility.ToHtmlStringRGB(Equipment.RarityColor(it.rarity))}>{Equipment.RarityName(it.rarity)} · {Equipment.SlotName(it.slot, it.isShield)}</color></size>";
    }
}
