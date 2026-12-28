using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using PangeaSkirmish.UI;

namespace PangeaSkirmish
{
    /// <summary>
    /// Gaveta de magia (redesenho do planejamento, etapa 12): painel à direita com os 6 elementos (até 2),
    /// o cartão do feitiço, os incrementos e Cancelar / Pôr na fila. O campo continua visível ao lado.
    /// Feitiços com alvo armam a mira depois (PlanningController).
    /// </summary>
    public partial class BattleHUD
    {
        private static readonly SpellElement[] ElementOrder =
            { SpellElement.Fire, SpellElement.Water, SpellElement.Earth, SpellElement.Air, SpellElement.Magic, SpellElement.Physical };

        private Action _spellDrawerRefresh;

        public bool SpellDrawerOpen => _incPopup != null && _incPopup.name == "spell-menu";

        /// <summary>Janela aberta sobre o campo (gaveta de magia, incrementos, ficha); null se nenhuma.
        /// O cartão do tutorial usa para não ficar por cima dela (2026-12-24).</summary>
        public VisualElement OpenPopup => _incPopup != null && _incPopup.panel != null ? _incPopup : null;

        public void ToggleSpellMenu()
        {
            if (SpellDrawerOpen) CloseIncrementPopup(); else OpenSpellDrawer();
            RefreshActionBar();   // o botão Magia fica aceso enquanto a gaveta está aberta
        }

        /// <summary>Exploração: abre a gaveta para esta unidade, fora do planejamento.</summary>
        public void OpenSpellsFor(Unit u) { _spellMenuUnit = u; OpenSpellDrawer(); }

        public void CloseSpellDrawer()
        {
            if (!SpellDrawerOpen) return;
            CloseIncrementPopup();
            RefreshActionBar();
        }

        private static string ElementLabel(SpellElement e) => e == SpellElement.Physical ? "Física" : ElementInfo.Name(e);

        /// <summary>A magia da montagem escolhida (1 ou 2 elementos, em qualquer ordem); null se não houver.</summary>
        private static SpellDef SpellFor(List<SpellElement> sel)
        {
            if (sel.Count == 0) return null;
            foreach (var sp in SpellCatalog.All())
            {
                if (sp.elements == null || sp.elements.Length != sel.Count) continue;
                bool all = true;
                foreach (var e in sel) if (Array.IndexOf(sp.elements, e) < 0) { all = false; break; }
                if (all) return sp;
            }
            return null;
        }

        private void OpenSpellDrawer()
        {
            if (_actionTip != null) _actionTip.style.display = DisplayStyle.None;
            CloseIncrementPopup();
            var u = _spellMenuUnit;
            if (_ticksBar == null || u == null) return;

            var pop = new VisualElement { name = "spell-menu" };
            pop.AddToClassList("bh-window"); pop.AddToClassList("bh-sd");
            HudLayout.Register(pop, "battle.spells.drawer");

            var sel = new List<SpellElement>();
            int flags = 0;

            // Duas colunas, sem rolagem: à esquerda a magia, à direita os incrementos e os botões.
            var left = new VisualElement(); left.AddToClassList("bh-sd-left"); pop.Add(left);
            var right = new VisualElement(); right.AddToClassList("bh-sd-right"); pop.Add(right);
            var head = new Label("MAGIA"); head.AddToClassList("bh-sd-head"); left.Add(head);

            var grid = new VisualElement(); grid.AddToClassList("bh-sd-grid"); left.Add(grid);
            var elBtns = new Dictionary<SpellElement, Button>();
            foreach (var el in ElementOrder)
            {
                var btn = new Button { name = "spell-el-" + el };
                btn.AddToClassList("bh-sd-el"); btn.AddToClassList(UIHelper.NoFitClass);
                var col = ElementInfo.Color(el);
                btn.style.borderTopColor = btn.style.borderBottomColor = btn.style.borderLeftColor = btn.style.borderRightColor = col;
                var ic = new VisualElement { pickingMode = PickingMode.Ignore }; ic.AddToClassList("bh-sd-el-icon");
                var tx = IconTex(SpellIcon(el)); if (tx != null) ic.style.backgroundImage = new StyleBackground(tx);
                var nm = new Label(ElementLabel(el)) { pickingMode = PickingMode.Ignore }; nm.AddToClassList("bh-sd-el-name");
                btn.Add(ic); btn.Add(nm);
                grid.Add(btn); elBtns[el] = btn;
            }

            var title = new Label(); title.AddToClassList("bh-sd-title"); left.Add(title);
            var meta = new Label(); meta.AddToClassList("bh-sd-meta"); left.Add(meta);
            var facts = new Label { enableRichText = true }; facts.AddToClassList("bh-sd-facts"); left.Add(facts);
            var eff = new Label { enableRichText = true }; eff.AddToClassList("bh-sd-text"); left.Add(eff);
            var boostHead = new Label("INCREMENTOS"); boostHead.AddToClassList("bh-sd-head"); right.Add(boostHead);
            var boostNone = new Label(); boostNone.AddToClassList("bh-sd-none"); right.Add(boostNone);
            var boostList = new VisualElement(); boostList.AddToClassList("bh-sd-boosts"); right.Add(boostList);
            var boostRows = new List<(SpellBoost b, VisualElement row, VisualElement pips, Label cost, Button minus, Button plus)>();
            SpellDef rowsFor = null;

            var hint = new Label { enableRichText = true }; hint.AddToClassList("bh-sd-hint"); right.Add(hint);
            var res = new Label { pickingMode = PickingMode.Ignore, enableRichText = true }; res.AddToClassList("bh-sd-res"); right.Add(res);
            var actions = new VisualElement(); actions.AddToClassList("bh-sd-actions"); right.Add(actions);
            var cancel = new Button(CloseSpellDrawer) { text = "Cancelar" };
            cancel.AddToClassList("bh-act-clear"); cancel.AddToClassList("bh-sd-act");
            var cast = new Button { text = "Pôr na fila", name = "spell-cast" };
            cast.AddToClassList("bh-sd-act"); cast.AddToClassList("bh-sd-cast");
            actions.Add(cancel); actions.Add(cast);

            void Refresh()
            {
                var baseDef = SpellFor(sel);
                foreach (var kv in elBtns)
                {
                    bool on = sel.Contains(kv.Key);
                    kv.Value.EnableInClassList("bh-sd-el--on", on);
                    kv.Value.style.backgroundColor = on ? (StyleColor)Color.Lerp(ElementInfo.Color(kv.Key), Color.black, 0.35f) : new StyleColor(StyleKeyword.Null);
                }
                flags = baseDef == null ? 0 : SpellBoosts.Clamp(baseDef, flags);
                var cur = baseDef != null ? SpellBoosts.Apply(baseDef, flags) : null;

                title.text = baseDef != null ? baseDef.displayName : (sel.Count > 0 ? "Combinação sem magia" : "Escolha os elementos");
                title.style.color = sel.Count > 0 && baseDef != null
                    ? Color.Lerp(ElementInfo.Color(sel[0]), Color.white, 0.25f) : new Color(0.6f, 0.58f, 0.52f);

                bool ok = false; string why = null;
                var shown = cur != null ? DisplayStyle.Flex : DisplayStyle.None;
                meta.style.display = shown; facts.style.display = shown;
                if (cur != null)
                {
                    ok = u.CanFitSpell(cur, out why);
                    int ticks = TickRules.Duration(u, ActionType.Spell, false, cur);
                    var names = new List<string>();
                    foreach (var e in cur.elements) names.Add(ElementLabel(e));
                    meta.text = $"{string.Join(" + ", names)} · {ticks} {(ticks == 1 ? "ação" : "ações")} · {cur.CostText}";
                    string reach = cur.range > 0 ? $"{SpellResolver.Reach(u, cur)} células" + (cur.area > 0 ? $" (área {cur.area})" : "")
                                 : cur.range == 0 ? "em si" : "especial";
                    facts.text = $"Dano: <b>{SpellDamageText(u, cur)}</b>   Alcance: <b>{reach}</b>\n" +
                                 $"Duração: <b>{SpellDurationText(cur)}</b>   Interrompe: <b>{(cur.IsPhysical ? "não" : $"{SpellResolver.InterruptThreshold(u)}+ de dano")}</b>";
                    eff.text = TagEffect(SpellResolver.Describe(u, cur));
                    foreach (var bo in SpellBoosts.All)   // incrementos escolhidos, em amarelo
                    {
                        int lvE = SpellBoosts.Level(flags, bo);
                        if (lvE > 0) eff.text += $"\n<color=#f2c94c>{SpellBoosts.Name(baseDef, bo)}{(SpellBoosts.MaxLevel(baseDef, bo) > 1 ? $" {lvE}" : "")}: {SpellBoosts.Desc(baseDef, bo)}</color>";
                    }
                }
                else eff.text = "Um ou dois elementos. O terceiro troca o segundo.";

                hint.text = cur == null || ok ? "" : $"<color=#e0766b>Não cabe: {why}.</color>";
                hint.style.display = hint.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                cast.SetEnabled(cur != null && ok);

                if (rowsFor != baseDef) { rowsFor = baseDef; BuildBoostRows(baseDef); }
                boostNone.text = baseDef == null ? "Escolha uma magia para ver os incrementos." : "Esta magia não tem incrementos.";
                boostNone.style.display = boostRows.Count > 0 ? DisplayStyle.None : DisplayStyle.Flex;
                foreach (var (bo, row, pips, costL, minus, plus) in boostRows)
                {
                    int lv = SpellBoosts.Level(flags, bo), max = SpellBoosts.MaxLevel(baseDef, bo);
                    row.EnableInClassList("bh-sd-boost--on", lv > 0);
                    for (int i = 0; i < pips.childCount; i++) pips[i].EnableInClassList("bh-sd-pip--on", i < lv);
                    costL.text = $"{SpellBoosts.Cost(baseDef, bo)} {(baseDef.IsPhysical ? "St" : "Mn")}/nv";
                    minus.SetEnabled(lv > 0);
                    plus.SetEnabled(lv < max && u.CanFitSpell(SpellBoosts.Apply(baseDef, SpellBoosts.WithLevel(flags, bo, lv + 1)), out _));
                }
                res.text = TextIcons.Apply($"Livre: <color=#6fb6ff>✦ {u.AvailableMana} Mana</color>   <color=#e8c25a>❂ {u.remainingBAP} Stamina</color>");
            }

            void BuildBoostRows(SpellDef def)
            {
                boostList.Clear(); boostRows.Clear();
                if (def == null) return;
                foreach (var bo in SpellBoosts.All)
                {
                    int max = SpellBoosts.MaxLevel(def, bo);
                    if (max <= 0) continue;
                    var cap = bo;
                    var row = new VisualElement(); row.AddToClassList("bh-sd-boost");
                    var ic = new VisualElement { pickingMode = PickingMode.Ignore }; ic.AddToClassList("bh-sd-boost-icon");
                    var tex = IconTex(SpellBoosts.IconName(def, bo)); if (tex != null) ic.style.backgroundImage = new StyleBackground(tex);
                    var txt = new VisualElement(); txt.AddToClassList("bh-sd-boost-txt");
                    var nameL = new Label(SpellBoosts.Name(def, bo)); nameL.AddToClassList("bh-sd-boost-name");
                    if (SpellBoosts.ElementOf(def, bo) is ElementBoost own) nameL.style.color = Color.Lerp(ElementInfo.Color(own.element), Color.white, 0.3f);
                    var descL = new Label(SpellBoosts.Desc(def, bo)); descL.AddToClassList("bh-sd-boost-desc");
                    txt.Add(nameL); txt.Add(descL);
                    var pips = new VisualElement { pickingMode = PickingMode.Ignore }; pips.AddToClassList("bh-sd-pips");
                    for (int i = 0; i < max; i++) { var p = new VisualElement(); p.AddToClassList("bh-sd-pip"); pips.Add(p); }
                    var costL = new Label(); costL.AddToClassList("bh-sd-boost-cost");
                    var minus = new Button { text = "−" }; minus.AddToClassList("bh-sd-lv"); minus.AddToClassList(UIHelper.NoFitClass);
                    var plus = new Button { text = "+" }; plus.AddToClassList("bh-sd-lv"); plus.AddToClassList(UIHelper.NoFitClass);
                    minus.clicked += () => { flags = SpellBoosts.WithLevel(flags, cap, SpellBoosts.Level(flags, cap) - 1); AudioManager.I?.Play(AudioManager.I.sfxUIClick); Refresh(); };
                    plus.clicked += () =>
                    {
                        var bd = SpellFor(sel); if (bd == null) return;
                        int lv = SpellBoosts.Level(flags, cap);
                        if (lv >= SpellBoosts.MaxLevel(bd, cap)) return;
                        int next = SpellBoosts.WithLevel(flags, cap, lv + 1);
                        if (!u.CanFitSpell(SpellBoosts.Apply(bd, next), out string why2)) { ShowPlanNote($"{SpellBoosts.Name(bd, cap)}: {why2}"); return; }
                        flags = next; AudioManager.I?.Play(AudioManager.I.sfxUIClick); Refresh();
                    };
                    row.Add(ic); row.Add(txt); row.Add(pips); row.Add(costL); row.Add(minus); row.Add(plus);
                    boostList.Add(row);
                    boostRows.Add((bo, row, pips, costL, minus, plus));
                }
            }

            foreach (var kv in elBtns)
            {
                var el = kv.Key;
                kv.Value.clicked += () =>
                {
                    AudioManager.I?.Play(AudioManager.I.sfxUIClick);
                    if (sel.Contains(el)) sel.Remove(el);
                    else if (sel.Count < 2) sel.Add(el);
                    else sel[1] = el;
                    Refresh();
                };
            }

            cast.clicked += () =>
            {
                var bd = SpellFor(sel); if (bd == null) return;
                int f = flags;
                AudioManager.I?.PlayNamed("sfx_spell_pick", AudioManager.I.sfxUIClick);
                CloseSpellDrawer();
                OnSpellCast?.Invoke(bd.id, f);
            };

            Refresh();   // abre sem nenhum elemento marcado
            (Root.Q<VisualElement>("root") ?? Root).Add(pop);
            _incPopup = pop;
            _spellDrawerRefresh = Refresh;
        }
    }
}
