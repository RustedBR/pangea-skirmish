using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish.UI
{
    /// <summary>
    /// Edição de um personagem salvo (2026-12-01, mockup "Edição de personagem" aprovado no canvas).
    /// Três colunas: retrato + atributos (só os pontos novos do nível), os 5 slots equipados com a
    /// comparação do item escolhido, e a mochila (12) com peso e números derivados.
    /// Trabalha numa cópia; Salvar grava pelo PlayerProfile.Put. Montada em código, tamanhos em %.
    /// </summary>
    public class CharacterEditScreen : MonoBehaviour
    {
        public Action OnClosed;
        /// <summary>Abre o editor completo (nome e aparência) — só até o nível livre.</summary>
        public Action OnFullEditor;

        private int _index;
        private CharacterPreset _source, _edit;
        private float[] _floor;
        private bool _fromBag = true;
        private int _bagSel = -1;
        private ItemSlot _slotSel = ItemSlot.RightHand;
        private string _msg = "";

        private VisualElement _root, _attrList, _slotList, _cmp, _bagGrid, _derived, _weightFill;
        private Label _pointsLbl, _bagCountLbl, _weightLbl, _overLbl, _xpLbl, _notice;
        private VisualElement _xpFill, _preview;
        private Button _saveBtn;
        private CharacterPreview3D _preview3D;

        // Paleta do mockup (mesma da criação).
        private static readonly Color Bg = new Color32(16, 18, 30, 255), Panel = new Color32(28, 31, 51, 255), PanelSel = new Color32(38, 43, 72, 255),
            Line = new Color32(46, 51, 84, 255), Line2 = new Color32(61, 67, 112, 255), Gold = new Color32(242, 181, 68, 255), Text = new Color32(238, 242, 255, 255),
            Muted = new Color32(169, 176, 207, 255), Dim = new Color32(109, 116, 153, 255), Btn = new Color32(42, 47, 77, 255), Good = new Color32(128, 212, 128, 255),
            Bad = new Color32(232, 107, 94, 255), Parch = new Color32(233, 217, 180, 255), Ink = new Color32(59, 42, 20, 255), Brown = new Color32(107, 74, 30, 255),
            InkGood = new Color32(47, 122, 47, 255), InkBad = new Color32(163, 50, 42, 255), Empty = new Color32(20, 22, 42, 255);

        private static readonly (ItemSlot s, string name)[] Slots =
        {
            (ItemSlot.RightHand, "Mão direita"), (ItemSlot.LeftHand, "Mão esquerda"), (ItemSlot.Head, "Cabeça"), (ItemSlot.Torso, "Torso"), (ItemSlot.Legs, "Pernas"),
        };
        private static readonly string[] AttrCodes = { "STR", "VIT", "DEX", "AGI", "INT", "WIS" };

        /// <summary>Abre a edição do personagem <paramref name="index"/> do perfil.</summary>
        public static CharacterEditScreen Open(int index)
        {
            if (index < 0 || index >= PlayerProfile.Count) return null;
            var go = new GameObject("CharacterEditScreen");
            var s = go.AddComponent<CharacterEditScreen>();
            s._index = index;
            s._source = PlayerProfile.Data.characters[index];
            s._edit = PlayerProfile.Clone(s._source);
            if (s._edit.backpack == null) s._edit.backpack = new List<string>();
            var st = s._edit.stats;
            s._floor = new[] { st.STR, st.VIT, st.DEX, st.AGI, st.INT, st.WIS };
            return s;
        }

        private void Start()
        {
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = Resources.Load<PanelSettings>(PangeaScreen.PanelSettingsResource);
            doc.sortingOrder = 1000;
            Build(doc.rootVisualElement);
            if (_edit.backpack.Count > 0) _bagSel = 0; else _fromBag = false;
            Refresh();
            TextIcons.Attach();
        }

        private void OnDestroy()
        {
            if (_preview3D != null) Destroy(_preview3D.gameObject);
        }

        // =========================================================================
        // Montagem
        // =========================================================================
        private static Length Pct(float v) => new Length(v, LengthUnit.Percent);

        private void Build(VisualElement doc)
        {
            _root = new VisualElement();
            _root.style.position = Position.Absolute;
            _root.style.left = 0; _root.style.right = 0; _root.style.top = 0; _root.style.bottom = 0;
            _root.style.backgroundColor = Bg;
            _root.style.paddingLeft = Pct(2.5f); _root.style.paddingRight = Pct(2.5f);
            _root.style.paddingTop = Pct(1.8f); _root.style.paddingBottom = Pct(1.8f);
            doc.Add(_root);

            // topo
            var top = Row(); top.style.justifyContent = Justify.SpaceBetween; top.style.height = Pct(8);
            var titleRow = Row();
            titleRow.Add(Icon("pencil", 32));
            var title = L(_edit.presetName, 30, Gold); title.style.unityFontStyleAndWeight = FontStyle.Bold; title.style.marginLeft = 12;
            titleRow.Add(title);
            top.Add(titleRow);
            var chips = Row();
            var lvChip = Chip(); lvChip.Add(Icon("star", 22)); lvChip.Add(L($"Nível {PlayerProfile.Level(_edit)}", 18, Text));
            var ptChip = Chip(); ptChip.Add(Icon("geq", 22)); _pointsLbl = L("", 18, Text); ptChip.Add(_pointsLbl);
            Border(ptChip, Gold, 2); ptChip.style.backgroundColor = PanelSel; ptChip.style.marginLeft = 10;
            chips.Add(lvChip); chips.Add(ptChip);
            top.Add(chips);
            _root.Add(top);

            var body = Row(); body.style.flexGrow = 1; body.style.alignItems = Align.Stretch; body.style.marginTop = 10;
            _root.Add(body);

            // ── coluna 1: retrato, XP, atributos ──
            var c1 = Col(); c1.style.width = Pct(20); c1.style.marginRight = Pct(1.3f);
            var card = Col(); card.style.backgroundColor = Panel; Border(card, Line, 2); Pad(card, 8);
            _preview = new VisualElement(); _preview.style.height = 150; _preview.style.backgroundColor = (Color)new Color32(11, 13, 22, 255); Border(_preview, Line, 2);
            _preview.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            card.Add(_preview);
            var xpRow = Row(); xpRow.style.justifyContent = Justify.SpaceBetween; xpRow.style.marginTop = 6;
            xpRow.Add(L("Experiência", 11, Muted)); _xpLbl = L("", 11, Muted); xpRow.Add(_xpLbl);
            card.Add(xpRow);
            var xpBar = new VisualElement(); xpBar.style.height = 8; xpBar.style.backgroundColor = (Color)new Color32(11, 13, 22, 255); Border(xpBar, Line, 1);
            _xpFill = new VisualElement(); _xpFill.style.height = Pct(100); _xpFill.style.backgroundColor = Gold; xpBar.Add(_xpFill);
            card.Add(xpBar);
            c1.Add(card);
            _attrList = Col(); _attrList.style.marginTop = 8; c1.Add(_attrList);
            var hint = L("Na edição só entram os pontos novos do nível. Verde = bônus do equipamento.", 11, Dim);
            hint.style.whiteSpace = WhiteSpace.Normal; hint.style.marginTop = 6; c1.Add(hint);
            if (!PlayerProfile.IsLocked(_source))
            {
                var full = SmallButton("Nome e aparência", () => { OnFullEditor?.Invoke(); });
                full.style.marginTop = 8; c1.Add(full);
            }
            body.Add(c1);

            // ── coluna 2: equipado + pergaminho ──
            var c2 = Col(); c2.style.flexGrow = 1; c2.style.flexShrink = 1; c2.style.marginRight = Pct(1.3f);
            c2.Add(H("Equipado"));
            c2.Add(L("Clique num item para ver o efeito que ele dá.", 11, Dim));
            _slotList = Col(); c2.Add(_slotList);
            _cmp = Col(); _cmp.style.flexGrow = 1; _cmp.style.marginTop = 8; _cmp.style.backgroundColor = Parch; Border(_cmp, Brown, 3);
            _cmp.style.paddingLeft = 12; _cmp.style.paddingRight = 12; _cmp.style.paddingTop = 8; _cmp.style.paddingBottom = 8; _cmp.style.overflow = Overflow.Hidden;
            c2.Add(_cmp);
            body.Add(c2);

            // ── coluna 3: mochila, peso, derivados, botões ──
            var c3 = Col(); c3.style.width = Pct(30);
            var bagHead = Row(); bagHead.style.justifyContent = Justify.SpaceBetween;
            bagHead.Add(H("Mochila")); _bagCountLbl = L("", 12, Muted); bagHead.Add(_bagCountLbl);
            c3.Add(bagHead);
            _bagGrid = new VisualElement(); _bagGrid.style.flexDirection = FlexDirection.Row; _bagGrid.style.flexWrap = Wrap.Wrap;
            c3.Add(_bagGrid);
            var wRow = Row(); wRow.style.justifyContent = Justify.SpaceBetween; wRow.style.marginTop = 8;
            wRow.Add(L("Peso no corpo", 12, Muted)); _weightLbl = L("", 12, Text); _weightLbl.style.unityFontStyleAndWeight = FontStyle.Bold; wRow.Add(_weightLbl);
            c3.Add(wRow);
            var wBar = new VisualElement(); wBar.style.height = 8; wBar.style.backgroundColor = (Color)new Color32(11, 13, 22, 255); Border(wBar, Line, 1);
            _weightFill = new VisualElement(); _weightFill.style.height = Pct(100); wBar.Add(_weightFill);
            c3.Add(wBar);
            _overLbl = L("⚠ Acima do limite: a andada cai.", 11, Bad); c3.Add(_overLbl);
            _derived = new VisualElement(); _derived.style.flexDirection = FlexDirection.Row; _derived.style.flexWrap = Wrap.Wrap;
            _derived.style.backgroundColor = Panel; Border(_derived, Line, 2); Pad(_derived, 8); _derived.style.marginTop = 8;
            c3.Add(_derived);
            _notice = L("", 12, Bad); _notice.style.whiteSpace = WhiteSpace.Normal; _notice.style.marginTop = 6; c3.Add(_notice);
            var spacer = new VisualElement(); spacer.style.flexGrow = 1; c3.Add(spacer);
            var btns = Row();
            var back = BigButton("Voltar", false, Close); back.style.flexGrow = 1;
            _saveBtn = BigButton("✔ Salvar", true, Save); _saveBtn.style.flexGrow = 2; _saveBtn.style.marginLeft = 10;
            btns.Add(back); btns.Add(_saveBtn);
            c3.Add(btns);
            body.Add(c3);
        }

        // =========================================================================
        // Estado → tela
        // =========================================================================
        private AttributeStats Stats()
        {
            var st = _edit.stats.ToAttributeStats();
            Equipment.ApplyTo(st, Equipment.Of(_edit), Tuning.Get());
            return st;
        }

        private int FreePoints => PlayerProfile.BudgetFor(_edit) - PlayerProfile.Points(_edit);

        private void Refresh()
        {
            var st = Stats();
            int lv = PlayerProfile.Level(_edit), need = PlayerProfile.XpToNext(lv);
            _xpLbl.text = $"{_edit.xp} / {need}";
            _xpFill.style.width = Pct(Mathf.Clamp01(_edit.xp / (float)Mathf.Max(1, need)) * 100f);
            _pointsLbl.text = $"Pontos novos  <color=#f2b544><b>{FreePoints}</b></color>";
            RefreshAttrs(st);
            RefreshSlots();
            RefreshCompare();
            RefreshBag();
            RefreshDerived(st);
            string why = PlayerProfile.WhyInvalid(_edit);
            if (string.IsNullOrEmpty(why)) why = PlayerProfile.WhyEditBlocked(_source, _edit);
            _notice.text = !string.IsNullOrEmpty(_msg) ? _msg : (string.IsNullOrEmpty(why) ? "" : "Para salvar: " + why + ".");
            _saveBtn.SetEnabled(string.IsNullOrEmpty(why));
            RefreshPreview();
        }

        private void RefreshAttrs(AttributeStats st)
        {
            _attrList.Clear();
            var raw = new[] { _edit.stats.STR, _edit.stats.VIT, _edit.stats.DEX, _edit.stats.AGI, _edit.stats.INT, _edit.stats.WIS };
            var shown = new[] { st.STR, st.VIT, st.DEX, st.AGI, st.INT, st.WIS };
            for (int i = 0; i < 6; i++)
            {
                int idx = i;
                int bonus = Mathf.RoundToInt(shown[i] - raw[i]);
                var row = Row(); row.style.backgroundColor = Panel; Border(row, bonus > 0 ? (Color)new Color32(62, 107, 69, 255) : Line, 2);
                row.style.paddingLeft = 6; row.style.paddingRight = 6; row.style.paddingTop = 2; row.style.paddingBottom = 2; row.style.marginBottom = 4;
                row.Add(Icon(AttrCodes[i].ToLowerInvariant(), 24));
                var code = L(AttrCodes[i], 16, Text); code.style.flexGrow = 1; code.style.marginLeft = 8; row.Add(code);
                if (bonus > 0) row.Add(L("+" + bonus, 11, Good));
                var val = L(Mathf.RoundToInt(shown[i]).ToString(), 19, Gold); val.style.width = 30; val.style.unityTextAlign = TextAnchor.MiddleCenter; row.Add(val);
                float max = idx == 3 ? CharacterConfig.AgiMax : CharacterConfig.AttrMax;
                var minus = IconButton("minus", () => Step(idx, -1)); minus.SetEnabled(raw[i] > _floor[i]); row.Add(minus);
                var plus = IconButton("num_plus", () => Step(idx, +1)); plus.SetEnabled(FreePoints > 0 && raw[i] < max); plus.style.marginLeft = 4; row.Add(plus);
                _attrList.Add(row);
            }
        }

        private void Step(int idx, int d)
        {
            var s = _edit.stats;
            float v = idx switch { 0 => s.STR, 1 => s.VIT, 2 => s.DEX, 3 => s.AGI, 4 => s.INT, _ => s.WIS };
            float max = idx == 3 ? CharacterConfig.AgiMax : CharacterConfig.AttrMax;
            if (d > 0 && (FreePoints <= 0 || v >= max)) return;
            if (d < 0 && v <= _floor[idx]) return;
            v += d;
            switch (idx) { case 0: s.STR = v; break; case 1: s.VIT = v; break; case 2: s.DEX = v; break; case 3: s.AGI = v; break; case 4: s.INT = v; break; default: s.WIS = v; break; }
            _msg = "";
            Click();
            Refresh();
        }

        private void RefreshSlots()
        {
            _slotList.Clear();
            foreach (var (s, name) in Slots)
            {
                var slot = s;
                string id = Loot.Slot(_edit, s);
                bool has = !string.IsNullOrEmpty(id);
                bool sel = !_fromBag && _slotSel == s;
                bool blocked = s == ItemSlot.LeftHand && !has && Equipment.IsTwoHanded(_edit.weaponId);
                var b = new Button(() => { if (has) { _fromBag = false; _slotSel = slot; _msg = ""; Click(); Refresh(); } });
                if (has) b.tooltip = "Clique para ver o que este item faz e trocar o slot selecionado.";
                Strip(b); b.AddToClassList(UIHelper.NoFitClass);
                b.style.flexDirection = FlexDirection.Row; b.style.alignItems = Align.Center;
                b.style.backgroundColor = sel ? PanelSel : Panel; Border(b, sel ? Gold : Line, 2);
                b.style.paddingLeft = 8; b.style.paddingRight = 8; b.style.paddingTop = 4; b.style.paddingBottom = 4; b.style.marginBottom = 5;
                var ic = Icon(has ? IconOf(id) : EmptyIcon(s), 30); ic.style.opacity = has ? 1f : 0.3f; b.Add(ic);
                var sl = L(name.ToUpperInvariant(), 10, Muted); sl.style.width = Pct(22); sl.style.marginLeft = 10; b.Add(sl);
                var txt = Col(); txt.style.flexGrow = 1; txt.style.flexShrink = 1; txt.style.overflow = Overflow.Hidden;
                var nm = L(has ? Loot.NameOf(id) : blocked ? "ocupada pela arma de 2 mãos" : "vazio", 16, has ? RarityColor(id) : Dim);
                nm.style.unityTextAlign = TextAnchor.MiddleLeft; txt.Add(nm);
                var sm = L(has ? Summary(id) : "", 11, Muted); sm.style.unityTextAlign = TextAnchor.MiddleLeft; txt.Add(sm);
                b.Add(txt);
                _slotList.Add(b);
            }
        }

        private void RefreshCompare()
        {
            _cmp.Clear();
            string id = _fromBag ? (_bagSel >= 0 && _bagSel < _edit.backpack.Count ? _edit.backpack[_bagSel] : null) : Loot.Slot(_edit, _slotSel);
            if (string.IsNullOrEmpty(id))
            {
                _cmp.Add(L("Toque num item da mochila ou num slot.", 13, Ink));
                return;
            }
            var head = Row();
            head.Add(Icon(IconOf(id), 24));
            var t = L(Loot.NameOf(id), 17, Ink); t.style.unityFontStyleAndWeight = FontStyle.Bold; t.style.marginLeft = 8; head.Add(t);
            var sub = L($"{Kind(id)} · {Equipment.RarityName((Rarity)Loot.RarityIndex(id))}", 11, Ink); sub.style.marginLeft = 8;
            sub.style.color = Color.Lerp(Equipment.RarityColor((Rarity)Loot.RarityIndex(id)), Ink, 0.45f); head.Add(sub);
            _cmp.Add(head);

            if (Loot.IsPotion(id))
            {
                var e = L(Loot.EffectText(id), 12, Ink); e.style.whiteSpace = WhiteSpace.Normal; e.style.marginTop = 4; _cmp.Add(e);
                return;
            }

            var slot = Loot.TargetSlot(id);
            string cur = _fromBag && slot != null ? Loot.Slot(_edit, slot.Value) : null;
            var grid = new VisualElement(); grid.style.flexDirection = FlexDirection.Row; grid.style.flexWrap = Wrap.Wrap; grid.style.marginTop = 4;
            foreach (var (icon, k, a, b, higherIsBetter) in Lines(cur, id))
            {
                var r = Row(); r.style.width = Pct(50); r.style.paddingRight = 10; r.style.marginBottom = 2;
                r.Add(Icon(icon, 14));
                var kl = L(k, 12, Ink); kl.style.flexGrow = 1; kl.style.marginLeft = 6; r.Add(kl);
                bool cmp = _fromBag && !string.IsNullOrEmpty(cur);
                int dv = higherIsBetter ? b - a : a - b;
                var v = L(cmp ? $"{a} → {b}" : b.ToString(), 12, !cmp || dv == 0 ? Ink : dv > 0 ? InkGood : InkBad);
                v.style.unityFontStyleAndWeight = FontStyle.Bold; r.Add(v);
                grid.Add(r);
            }
            var it = ItemCatalog.Get(id);
            if (it != null && it.attrBonus > 0) grid.Add(Pill($"+{it.attrBonus} {it.attr}", InkGood));
            if (it != null && it.effect != ItemEffect.None) grid.Add(Pill(Equipment.EffectName(it.effect), Ink));
            _cmp.Add(grid);

            string note;
            if (!_fromBag) note = _slotSel == ItemSlot.RightHand ? "Este item está no corpo. Para trocar a arma, escolha outra na mochila." : "Este item está no corpo.";
            else
            {
                var outs = Loot.WouldUnequip(_edit, id);
                note = outs.Count == 0 ? "O slot está vazio." : "Vai para a mochila: " + string.Join(" e ", outs.ConvertAll(Loot.NameOf)) + ".";
            }
            var n = L(note, 11, Brown); n.style.whiteSpace = WhiteSpace.Normal; n.style.marginTop = 4; _cmp.Add(n);
            var spacer = new VisualElement(); spacer.style.flexGrow = 1; _cmp.Add(spacer);

            var row = Row();
            if (_fromBag)
            {
                bool can = Loot.CanEquip(_edit, _bagSel, out string why);
                var eq = ParchButton(string.IsNullOrEmpty(cur) ? "Equipar" : "Trocar", true, () =>
                {
                    if (Loot.Equip(_edit, _bagSel, out string w)) { _fromBag = false; _slotSel = slot.Value; _msg = ""; }
                    else _msg = w;
                    Confirm(); Refresh();
                });
                eq.SetEnabled(can); eq.style.flexGrow = 2; row.Add(eq);
                if (!can) { var wl = L(why, 11, InkBad); wl.style.marginLeft = 8; wl.style.whiteSpace = WhiteSpace.Normal; wl.style.flexShrink = 1; row.Add(wl); }
            }
            else if (_slotSel != ItemSlot.RightHand)
            {
                var st = ParchButton("Guardar na mochila", false, () =>
                {
                    if (Loot.Unequip(_edit, _slotSel, out string w)) { _fromBag = true; _bagSel = _edit.backpack.Count - 1; _msg = ""; }
                    else _msg = w;
                    Confirm(); Refresh();
                });
                st.SetEnabled(_edit.backpack.Count < Unit.BackpackSize); st.style.flexGrow = 1; row.Add(st);
            }
            _cmp.Add(row);
        }

        private IEnumerable<(string icon, string k, int a, int b, bool up)> Lines(string cur, string id)
        {
            var w = Loot.BagWeapon(id);
            if (w != null)
            {
                var cw = WeaponCatalog.Get(cur);
                yield return ("dmg", "Dano por tile", cw?.damage ?? 0, w.damage, true);
                yield return ("range", "Alcance", cw?.range ?? 0, w.range, true);
                yield return ("shield", "Bloqueio", cw?.blockHardness ?? 0, w.blockHardness, true);
                yield return ("warn", "Peso", Equipment.WeaponWeight(cw), Equipment.WeaponWeight(w), false);
                yield break;
            }
            var it = ItemCatalog.Get(id); if (it == null) yield break;
            var ci = ItemCatalog.Get(cur);
            if (it.isShield) yield return ("shield", "Bloquear", ci?.shieldHardness ?? 0, it.shieldHardness, true);
            else
            {
                yield return ("def", "Defesa", ci?.physDef ?? 0, it.physDef, true);
                yield return ("mdef", "Def. mágica", ci?.magDef ?? 0, it.magDef, true);
            }
            yield return ("warn", "Peso", ci != null ? ci.weight : Equipment.WeaponWeight(WeaponCatalog.Get(cur)), it.weight, false);
        }

        private void RefreshBag()
        {
            _bagGrid.Clear();
            _bagCountLbl.text = $"{_edit.backpack.Count} / {Unit.BackpackSize}";
            for (int i = 0; i < Unit.BackpackSize; i++)
            {
                int idx = i;
                bool has = i < _edit.backpack.Count;
                string id = has ? _edit.backpack[i] : null;
                bool sel = _fromBag && _bagSel == i && has;
                var b = new Button(() => { if (has) { _fromBag = true; _bagSel = idx; _msg = ""; Click(); Refresh(); } });
                Strip(b); b.AddToClassList(UIHelper.NoFitClass);
                b.style.width = Pct(23.5f); b.style.height = 62; b.style.marginRight = Pct(1.5f); b.style.marginBottom = 6;
                b.style.alignItems = Align.Center; b.style.justifyContent = Justify.Center;
                b.style.backgroundColor = sel ? PanelSel : has ? Panel : Empty; Border(b, sel ? Gold : Line, 2);
                if (has)
                {
                    b.Add(Icon(IconOf(id), 28));
                    var nm = L(Loot.NameOf(id), 9, Muted); nm.style.overflow = Overflow.Hidden; nm.style.maxWidth = Pct(100); nm.style.unityTextAlign = TextAnchor.MiddleCenter; b.Add(nm);
                    var dot = new VisualElement(); dot.style.position = Position.Absolute; dot.style.top = 3; dot.style.right = 3; dot.style.width = 6; dot.style.height = 6;
                    dot.style.backgroundColor = Equipment.RarityColor((Rarity)Loot.RarityIndex(id)); b.Add(dot);
                }
                _bagGrid.Add(b);
            }
        }

        private void RefreshDerived(AttributeStats st)
        {
            int weight = Equipment.TotalWeight(Equipment.Of(_edit)), limit = Equipment.WeightLimit(st.VIT);
            bool over = st.OverWeight > 0;
            _weightLbl.text = $"{weight} / {limit}";
            _weightLbl.style.color = over ? Bad : Good;
            _weightFill.style.width = Pct(Mathf.Clamp01(weight / (float)Mathf.Max(1, limit)) * 100f);
            _weightFill.style.backgroundColor = over ? Bad : Good;
            _overLbl.style.display = over ? DisplayStyle.Flex : DisplayStyle.None;

            _derived.Clear();
            void D(string icon, string label, string val, Color? c = null)
            {
                var cell = Row(); cell.style.width = Pct(33.3f); cell.style.marginBottom = 6;
                cell.Add(Icon(icon, 20));
                var col = Col(); col.style.marginLeft = 6;
                col.Add(L(label, 10, Muted)); col.Add(L(val, 16, c ?? Text));
                cell.Add(col);
                _derived.Add(cell);
            }
            D("hp", "Vida", st.MaxHP.ToString());
            D("stamina", "Stamina", st.MaxStamina.ToString());
            D("mana", "Mana", st.MaxMana.ToString());
            D("dmg", "Golpe", st.PhysicalDamage.ToString());
            D("range", "Alcance", st.AttackRange.ToString());
            D("move", "Andada", st.MoveStep.ToString(), over ? Bad : (Color?)null);
            D("def", "Defesa", st.PhysicalDefense.ToString());
            D("mdef", "Def. mágica", st.MagicDefense.ToString());
            D("dodge", "Esquiva", $"{st.DodgeChance * 100:0}%");
        }

        private string _lastLook;
        private void RefreshPreview()
        {
            if (_preview == null || !World3D.Has("Character")) return;
            string look = _edit.modelId + "|" + _edit.weaponId + "|" + _edit.offhandId;
            if (look == _lastLook) return;
            _lastLook = look;
            if (_preview3D == null)
            {
                _preview3D = CharacterPreview3D.Create(320);
                _preview.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_preview3D.Texture));
            }
            string body = !string.IsNullOrEmpty(_edit.modelId) ? _edit.modelId : UnitModel3D.CharacterModelFor("", "", WeaponCatalog.Get(_edit.weaponId));
            _preview3D.Show(body, _edit.weaponId, Tuning.Get().playerTeamColor, _edit.offhandId);
        }

        // =========================================================================
        // Ações
        // =========================================================================
        private void Save()
        {
            var w = WeaponCatalog.Get(_edit.weaponId);
            if (w != null) _edit.stats.AttackRange = w.range;
            int at = PlayerProfile.Put(_index, PlayerProfile.Clone(_edit));
            if (at < 0) { _msg = "Não deu para salvar: " + PlayerProfile.WhyInvalid(_edit) + PlayerProfile.WhyEditBlocked(_source, _edit); Refresh(); return; }
            Debug.Log($"[Perfil] personagem editado: {_edit.presetName} (mochila {_edit.backpack.Count}/{Unit.BackpackSize})");
            Confirm();
            Close();
        }

        private void Close()
        {
            OnClosed?.Invoke();
            Destroy(gameObject);
        }

        private static void Click() => AudioManager.I?.Play(AudioManager.I.sfxUIClick);
        private static void Confirm() => AudioManager.I?.Play(AudioManager.I.sfxUIConfirm);

        // =========================================================================
        // Textos e ícones
        // =========================================================================
        private static string IconOf(string id)
        {
            if (Loot.IsPotion(id)) return id.EndsWith("mana") ? "mana" : id.EndsWith("stamina") ? "stamina" : "hp";
            if (Loot.BagWeapon(id) != null) return "dmg";
            var it = ItemCatalog.Get(id);
            return it != null ? it.Icon : "x";
        }

        private static string EmptyIcon(ItemSlot s) => s switch
        {
            ItemSlot.RightHand => "dmg", ItemSlot.LeftHand => "shield", ItemSlot.Head => "helm", ItemSlot.Torso => "chest", _ => "boots",
        };

        private static Color RarityColor(string id) => Color.Lerp(Equipment.RarityColor((Rarity)Loot.RarityIndex(id)), Color.white, 0.35f);

        private static string Kind(string id)
        {
            string k = Loot.KindLabel(id);
            return k.Length > 0 ? char.ToUpperInvariant(k[0]) + k.Substring(1) : k;
        }

        private static string Summary(string id)
        {
            var w = Loot.BagWeapon(id);
            if (w != null) return $"dano {w.damage}/tile · alcance {w.range} · {(Equipment.IsTwoHanded(w) ? "2 mãos" : "1 mão")}";
            var it = ItemCatalog.Get(id);
            return it != null ? it.Summary() : Loot.KindLabel(id);
        }

        // =========================================================================
        // Peças de UI
        // =========================================================================
        private static VisualElement Row() { var e = new VisualElement(); e.style.flexDirection = FlexDirection.Row; e.style.alignItems = Align.Center; return e; }
        private static VisualElement Col() { var e = new VisualElement(); e.style.flexDirection = FlexDirection.Column; return e; }

        // Celular: fontes pequenas ganham +4px, as demais +2px (legibilidade na mão; piso 14px).
        private static int Mob(int size) => !MobileHUD.Active ? size : (size < 14 ? Mathf.Max(14, size + 4) : size + 2);

        private static Label L(string t, int size, Color c)
        {
            var l = new Label(t); l.style.fontSize = Mob(size); l.style.color = c;
            l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
            l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
            l.style.whiteSpace = WhiteSpace.NoWrap; l.style.textOverflow = TextOverflow.Ellipsis;
            return l;
        }

        private static Label H(string t) { var l = L(t, 20, Gold); l.style.unityFontStyleAndWeight = FontStyle.Bold; l.style.marginBottom = 6; return l; }

        private static VisualElement Icon(string name, float size)
        {
            var e = new VisualElement();
            e.style.width = size; e.style.height = size; e.style.flexShrink = 0;
            var tex = Resources.Load<Texture2D>("UI/Icons/" + name);
            if (tex != null) { e.style.backgroundImage = new StyleBackground(tex); e.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain); }
            return e;
        }

        private static VisualElement Chip()
        {
            var c = Row(); c.style.backgroundColor = Panel; Border(c, Line, 2);
            c.style.paddingLeft = 14; c.style.paddingRight = 14; c.style.paddingTop = 6; c.style.paddingBottom = 6;
            return c;
        }

        private static VisualElement Pill(string t, Color c)
        {
            var p = L(t, 12, c); p.style.unityFontStyleAndWeight = FontStyle.Bold; p.style.marginRight = 12; return p;
        }

        private static void Strip(Button b)
        {
            b.style.marginLeft = 0; b.style.marginRight = 0; b.style.marginTop = 0;
            b.style.borderTopLeftRadius = 0; b.style.borderTopRightRadius = 0; b.style.borderBottomLeftRadius = 0; b.style.borderBottomRightRadius = 0;
        }

        private static Button IconButton(string icon, Action onClick)
        {
            var b = new Button(onClick); Strip(b);
            b.style.width = 28; b.style.height = 28; b.style.backgroundColor = Btn; Border(b, Line2, 2);
            b.style.paddingLeft = 0; b.style.paddingRight = 0; b.style.paddingTop = 0; b.style.paddingBottom = 0;
            b.style.alignItems = Align.Center; b.style.justifyContent = Justify.Center;
            b.Add(Icon(icon, 16));
            return b;
        }

        private static Button SmallButton(string t, Action onClick)
        {
            var b = new Button(onClick) { text = t }; Strip(b);
            b.style.height = MobileHUD.Active ? 40 : 34; b.style.fontSize = Mob(14); b.style.backgroundColor = Btn; b.style.color = Text; Border(b, Line2, 2);
            return b;
        }

        private static Button BigButton(string t, bool primary, Action onClick)
        {
            var b = new Button(onClick) { text = t }; Strip(b);
            b.style.height = 50; b.style.fontSize = Mob(primary ? 20 : 18);
            b.style.backgroundColor = primary ? Gold : new Color(0, 0, 0, 0);
            b.style.color = primary ? Bg : Text;
            if (primary) b.style.unityFontStyleAndWeight = FontStyle.Bold;
            Border(b, primary ? (Color)new Color32(255, 210, 122, 255) : Line2, 2);
            return b;
        }

        private static Button ParchButton(string t, bool primary, Action onClick)
        {
            var b = new Button(onClick) { text = t }; Strip(b);
            b.style.height = MobileHUD.Active ? 38 : 30; b.style.fontSize = Mob(15);
            b.style.backgroundColor = primary ? Brown : new Color(0, 0, 0, 0);
            b.style.color = primary ? (Color)new Color32(246, 236, 210, 255) : Ink;
            Border(b, primary ? Ink : Brown, 2);
            return b;
        }

        private static void Pad(VisualElement e, float p) { e.style.paddingLeft = p; e.style.paddingRight = p; e.style.paddingTop = p; e.style.paddingBottom = p; }

        private static void Border(VisualElement e, Color c, float w)
        {
            e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
            e.style.borderLeftWidth = w; e.style.borderRightWidth = w; e.style.borderTopWidth = w; e.style.borderBottomWidth = w;
        }
    }
}
