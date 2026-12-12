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
        private static readonly Color Bg = new Color32(11, 9, 6, 255), Panel = new Color32(24, 17, 11, 255), PanelSel = new Color32(58, 44, 22, 255),
            Line = new Color32(92, 74, 44, 255), Line2 = new Color32(138, 112, 66, 255), Gold = new Color32(240, 217, 168, 255), Text = new Color32(246, 231, 194, 255),
            Muted = new Color32(185, 169, 138, 255), Dim = new Color32(150, 136, 110, 255), Btn = new Color32(30, 22, 13, 255), Good = new Color32(128, 212, 128, 255),
            Bad = new Color32(232, 107, 94, 255), Hair = new Color32(201, 164, 92, 80), Caps = new Color32(201, 164, 92, 255), Parch = new Color32(24, 17, 11, 255), Ink = new Color32(246, 231, 194, 255), Brown = new Color32(138, 112, 66, 255),
            InkGood = new Color32(128, 212, 128, 255), InkBad = new Color32(232, 107, 94, 255), Empty = new Color32(16, 12, 8, 255);

        private static readonly (ItemSlot s, string name)[] Slots =
        {
            (ItemSlot.RightHand, "Mão direita"), (ItemSlot.LeftHand, "Mão esquerda"), (ItemSlot.Head, "Cabeça"), (ItemSlot.Torso, "Torso"), (ItemSlot.Legs, "Pernas"),
        };
        private static readonly string[] AttrNames = { "Força", "Vitalidade", "Destreza", "Agilidade", "Inteligência", "Sabedoria" };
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
            // mesmo palco 960×720 das outras telas (Theme/PangeaKit.uss), como no print check-atributo-editor
            _root = new VisualElement();
            _root.style.position = Position.Absolute;
            _root.style.left = 0; _root.style.right = 0; _root.style.top = 0; _root.style.bottom = 0;
            foreach (var sheet in new[] { "UI/Theme/PangeaTheme", "UI/Theme/PangeaKit" })
            {
                var uss = Resources.Load<StyleSheet>(sheet);
                if (uss != null) _root.styleSheets.Add(uss);
            }
            _root.AddToClassList("pg-theme"); _root.AddToClassList("kit-root");
            PangeaScreen.ApplyPlatformClasses(_root);
            doc.Add(_root);
            var panel = Cls(new VisualElement(), "kit-panel"); _root.Add(panel);

            // cabeçalho
            var header = Cls(new VisualElement(), "kit-header");
            var back = Cls(new Button(Close) { text = "‹\nVOLTAR" }, "kit-back");
            var diamond = Cls(new VisualElement { pickingMode = PickingMode.Ignore }, "kit-diamond"); back.Add(diamond);
            header.Add(back);
            header.Add(Cls(new Label("EDITAR PERSONAGEM"), "kit-title"));
            var side = new VisualElement(); side.style.width = 74; header.Add(side);
            panel.Add(header);
            var rule = Cls(new VisualElement(), "kit-rule"); rule.Add(Cls(new VisualElement(), "kit-rule-gem")); panel.Add(rule);
            var body = Cls(new VisualElement(), "kit-body"); panel.Add(body);

            // ── esquerda: placa, prévia, XP, números ──
            var left = Col(); left.style.width = 270; left.style.flexShrink = 0; left.style.marginRight = 18;
            var plate = Cls(new VisualElement(), "kit-plate");
            var nm = L(_edit.presetName, 17, Text); nm.style.unityFontStyleAndWeight = FontStyle.Bold; nm.style.maxWidth = 200;
            plate.Add(L($"NÍVEL {PlayerProfile.Level(_edit)}", 10, Caps)); plate.Add(nm);
            left.Add(plate);
            _preview = new VisualElement(); _preview.style.flexGrow = 1; _preview.style.minHeight = 120; _preview.style.marginTop = 4;
            _preview.style.backgroundColor = Empty; Border(_preview, Hair, 1);
            _preview.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain);
            left.Add(_preview);
            var xpRow = Row(); xpRow.style.justifyContent = Justify.SpaceBetween; xpRow.style.marginTop = 4;
            xpRow.Add(L("Experiência", 11, Muted)); _xpLbl = L("", 11, Muted); xpRow.Add(_xpLbl);
            left.Add(xpRow);
            var xpBar = new VisualElement(); xpBar.style.height = 3; xpBar.style.backgroundColor = Empty; xpBar.style.marginBottom = 6;
            _xpFill = new VisualElement(); _xpFill.style.height = 3; _xpFill.style.backgroundColor = Gold; xpBar.Add(_xpFill);
            left.Add(xpBar);
            _derived = Wrapping(); left.Add(_derived);
            if (!PlayerProfile.IsLocked(_source))
            {
                var full = SmallButton("NOME E APARÊNCIA", () => { OnFullEditor?.Invoke(); });
                full.style.marginBottom = 0; left.Add(full);
            }
            body.Add(left);

            // ── direita: atributos, equipamento e mochila, item, botões ──
            var right = Col(); right.style.flexGrow = 1; right.style.flexShrink = 1; right.style.minWidth = 0;
            var attrHead = Row(); attrHead.style.justifyContent = Justify.SpaceBetween; attrHead.style.marginBottom = 4;
            attrHead.Add(H("ATRIBUTOS"));
            var chip = Row(); Border(chip, Hair, 1); chip.style.backgroundColor = Empty; chip.style.paddingLeft = 8; chip.style.paddingRight = 8;
            _pointsLbl = L("", 11, Text); chip.Add(_pointsLbl); attrHead.Add(chip);
            right.Add(attrHead);
            _attrList = Wrapping(); right.Add(_attrList);

            var gear = Row(); gear.style.alignItems = Align.FlexStart; gear.style.marginTop = 4;
            var eq = Col(); eq.style.flexGrow = 1; eq.style.flexShrink = 1; eq.style.minWidth = 0; eq.style.marginRight = 10;
            eq.Add(H("EQUIPADO"));
            _slotList = Col(); eq.Add(_slotList);
            gear.Add(eq);
            var bag = Col(); bag.style.width = 212; bag.style.flexShrink = 0;
            var bagHead = Row(); bagHead.style.justifyContent = Justify.SpaceBetween;
            bagHead.Add(H("MOCHILA")); _bagCountLbl = L("", 11, Muted); bagHead.Add(_bagCountLbl);
            bag.Add(bagHead);
            _bagGrid = Wrapping(); bag.Add(_bagGrid);
            var wRow = Row(); wRow.style.justifyContent = Justify.SpaceBetween; wRow.style.marginTop = 4;
            wRow.Add(L("Peso no corpo", 11, Muted)); _weightLbl = L("", 11, Text); _weightLbl.style.unityFontStyleAndWeight = FontStyle.Bold; wRow.Add(_weightLbl);
            bag.Add(wRow);
            var wBar = new VisualElement(); wBar.style.height = 3; wBar.style.backgroundColor = Empty;
            _weightFill = new VisualElement(); _weightFill.style.height = 3; wBar.Add(_weightFill);
            bag.Add(wBar);
            _overLbl = L("Acima do limite: a andada cai.", 11, Bad); bag.Add(_overLbl);
            gear.Add(bag);
            right.Add(gear);

            _cmp = Col(); _cmp.style.flexGrow = 1; _cmp.style.flexShrink = 1; _cmp.style.minHeight = 0; _cmp.style.marginTop = 6;
            _cmp.style.backgroundColor = Parch; Border(_cmp, Hair, 1);
            _cmp.style.paddingLeft = 10; _cmp.style.paddingRight = 10; _cmp.style.paddingTop = 6; _cmp.style.paddingBottom = 6; _cmp.style.overflow = Overflow.Hidden;
            right.Add(_cmp);
            _notice = L("", 11, Bad); _notice.style.whiteSpace = WhiteSpace.Normal; right.Add(_notice);
            _saveBtn = Cls(new Button(Save) { text = "SALVAR ALTERAÇÕES" }, "kit-btn"); _saveBtn.style.marginTop = 4;
            var cancel = Cls(new Button(Close) { text = "CANCELAR" }, "kit-btn"); cancel.AddToClassList("kit-btn--danger");
            cancel.style.height = 36; cancel.style.marginTop = 4;
            right.Add(_saveBtn); right.Add(cancel);
            body.Add(right);
            PangeaKit.Fit(_root);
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
            _pointsLbl.text = $"PONTOS LIVRES  <b>{FreePoints}</b>";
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
            foreach (int i in new[] { 0, 2, 4, 1, 3, 5 })
            {
                int idx = i;
                int bonus = Mathf.RoundToInt(shown[i] - raw[i]);
                var row = Row(); row.style.width = Pct(32.5f); row.style.height = 44; row.style.backgroundColor = Panel;
                Border(row, bonus > 0 ? (Color)new Color32(62, 107, 69, 255) : Hair, 1);
                row.style.paddingLeft = 8; row.style.paddingRight = 4; row.style.marginBottom = 4;
                var code = Col(); code.style.flexGrow = 1; code.style.flexShrink = 1; code.style.minWidth = 0;
                var cn = L(AttrCodes[i], 13, Text); cn.style.unityFontStyleAndWeight = FontStyle.Bold; code.Add(cn);
                code.Add(L(bonus > 0 ? "+" + bonus + " item" : AttrNames[i], 9, bonus > 0 ? Good : Muted));
                row.Add(code);
                var val = L(Mathf.RoundToInt(shown[i]).ToString(), 17, Text); val.style.width = 26; val.style.unityTextAlign = TextAnchor.MiddleCenter;
                float max = idx == 3 ? CharacterConfig.AgiMax : CharacterConfig.AttrMax;
                var minus = IconButton("−", () => Step(idx, -1)); minus.SetEnabled(raw[i] > _floor[i]); row.Add(minus); row.Add(val);
                var plus = IconButton("+", () => Step(idx, +1)); plus.SetEnabled(FreePoints > 0 && raw[i] < max); row.Add(plus);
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
                b.style.height = MobileHUD.Active ? 38 : 33; b.style.marginBottom = 2; b.style.paddingLeft = 10; b.style.paddingRight = 8;
                b.style.backgroundColor = Color.clear; Border(b, Color.clear, 0);
                RowArt(b, sel);
                var ic = Icon(has ? IconOf(id) : EmptyIcon(s), 18); ic.style.opacity = has ? 1f : 0.3f; b.Add(ic);
                var nm = L(has ? Loot.NameOf(id) : blocked ? "arma de 2 mãos" : "vazio", 12, has ? RarityColor(id) : Dim);
                nm.style.flexGrow = 1; nm.style.flexShrink = 1; nm.style.marginLeft = 8; nm.style.unityTextAlign = TextAnchor.MiddleLeft; b.Add(nm);
                b.Add(L(name.ToUpperInvariant(), 9, Muted));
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
                b.style.width = 50; b.style.height = 46; b.style.marginRight = 3; b.style.marginBottom = 3;
                b.style.alignItems = Align.Center; b.style.justifyContent = Justify.Center;
                b.style.backgroundColor = sel ? PanelSel : has ? Panel : Empty; Border(b, sel ? Gold : Hair, 1);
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
                var cell = Col(); cell.style.width = Pct(32.5f); cell.style.marginBottom = 4; cell.style.backgroundColor = Parch; Border(cell, Hair, 1);
                cell.style.paddingLeft = 6; cell.style.paddingTop = 1; cell.style.paddingBottom = 1;
                cell.Add(L(label.ToUpperInvariant(), 9, Muted));
                var v = L(val, 14, c ?? Text); v.style.unityFontStyleAndWeight = FontStyle.Bold; cell.Add(v);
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

        private static Label H(string t) { var l = L(t, 11, Caps); l.style.unityFontStyleAndWeight = FontStyle.Bold; l.style.letterSpacing = 3; l.style.marginBottom = 4; return l; }

        private static T Cls<T>(T e, string cls) where T : VisualElement { e.AddToClassList(cls); return e; }

        private static VisualElement Wrapping()
        {
            var e = new VisualElement(); e.style.flexDirection = FlexDirection.Row; e.style.flexWrap = Wrap.Wrap;
            e.style.justifyContent = Justify.SpaceBetween; e.style.flexShrink = 0; return e;
        }

        private static void RowArt(VisualElement e, bool selected)
        {
            var tex = Resources.Load<Texture2D>("UI/PangeaDark/Frames/ui-row-frame");
            if (tex == null) return;
            e.style.backgroundImage = new StyleBackground(tex);
            e.style.unitySliceLeft = 60; e.style.unitySliceRight = 60; e.style.unitySliceTop = 60; e.style.unitySliceBottom = 60;
            e.style.unitySliceScale = 0.14f;
            if (selected) e.style.unityBackgroundImageTintColor = (Color)new Color32(255, 196, 90, 255);
        }

        private static VisualElement Icon(string name, float size)
        {
            var e = new VisualElement();
            e.style.width = size; e.style.height = size; e.style.flexShrink = 0;
            var tex = Resources.Load<Texture2D>("UI/Icons/" + name);
            if (tex != null) { e.style.backgroundImage = new StyleBackground(tex); e.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Contain); }
            return e;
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

        private static Button IconButton(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text }; Strip(b);
            b.style.width = 26; b.style.height = 26; b.style.marginBottom = 0; b.style.backgroundColor = Btn; b.style.color = Text; Border(b, Line2, 1);
            b.style.paddingLeft = 0; b.style.paddingRight = 0; b.style.paddingTop = 0; b.style.paddingBottom = 0;
            b.style.fontSize = 16; b.style.unityTextAlign = TextAnchor.MiddleCenter;
            return b;
        }

        private static Button SmallButton(string t, Action onClick)
        {
            var b = new Button(onClick) { text = t }; Strip(b);
            b.style.height = MobileHUD.Active ? 40 : 34; b.style.fontSize = Mob(14); b.style.backgroundColor = Btn; b.style.color = Text; Border(b, Line2, 2);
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
