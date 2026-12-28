using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    /// <summary>
    /// Baú do grupo aberto no mapa (2026-12-28, Marcus: "a visão de abrir o baú ainda está estranha"): o baú de um lado, a sua mochila do outro. Cada item
    /// é uma linha com ícone, o que ele muda em você e o botão de pegar ou largar ali mesmo. Antes era uma aba do inventário, com o equipado e o voto.
    /// </summary>
    public partial class BattleHUD
    {
        public class ChestRow { public InvItem Item; public string Kind, Details; public InvButton Move; public System.Action Pick; public bool Open; }
        public class ChestView
        {
            public string Sub, BagTitle; public List<ChestRow> Chest = new List<ChestRow>(), Bag = new List<ChestRow>();
            public System.Action Close;
        }

        private Vector2 _chestScroll, _bagScroll;

        public void ShowChest(ChestView v)
        {
            var root = Root?.Q<VisualElement>("root") ?? Root; if (root == null) return;
            if (_invPanel == null) { _invPanel = new VisualElement { name = "inventory" }; _invPanel.AddToClassList("bh-inv"); UI.HudScale.Shrink(_invPanel, 50, 50); root.Add(_invPanel); }
            bool again = _invPanel.ClassListContains("bh-inv--chest") && _invPanel.style.display == DisplayStyle.Flex;
            if (again) { _chestScroll = _invPanel.Q<ScrollView>("chest-list")?.scrollOffset ?? Vector2.zero; _bagScroll = _invPanel.Q<ScrollView>("bag-list")?.scrollOffset ?? Vector2.zero; }
            else _chestScroll = _bagScroll = Vector2.zero;
            _invPanel.Clear(); _invPanel.AddToClassList("bh-inv--side"); _invPanel.AddToClassList("bh-inv--chest");

            var head = Box("bh-inv-head", _invPanel);
            head.Add(L2("Baú do grupo", "bh-inv-title")); head.Add(L2(v.Sub, "bh-inv-muted", true));
            head.Add(InvBtn(new InvButton { Label = "Fechar", Act = v.Close }, "bh-inv-btn--small"));
            var body = Box("bh-inv-body", _invPanel);
            ChestList(body, "chest-list", $"No baú ({v.Chest.Count})", v.Chest, "O baú está vazio.\nO que alguém largar aparece aqui.", _chestScroll);
            ChestList(body, "bag-list", v.BagTitle, v.Bag, "Sua mochila está vazia.", _bagScroll);
            _invPanel.style.display = DisplayStyle.Flex; _invPanel.BringToFront();
        }

        private void ChestList(VisualElement body, string name, string title, List<ChestRow> rows, string empty, Vector2 at)
        {
            var col = Box("bh-inv-col bh-chest-col", body); col.Add(L2(title, "bh-inv-h2"));
            if (rows.Count == 0) { col.Add(L2(empty, "bh-chest-empty")); return; }
            var list = new ScrollView(ScrollViewMode.Vertical) { name = name }; list.AddToClassList("bh-inv-scroll"); col.Add(list);
            foreach (var r in rows)
            {
                var row = Box("bh-chest-row", list); row.style.borderLeftColor = r.Item.RarityColor; row.EnableInClassList("bh-chest-row--open", r.Open);
                var top = Box("bh-chest-top", row); top.Add(IconImage(r.Item.Icon, 30));
                var txt = Box("bh-inv-slottext", top); txt.Add(L2(r.Item.Name, "bh-inv-name"));
                var kind = L2(r.Kind, "bh-chest-kind"); kind.style.color = Color.Lerp(r.Item.RarityColor, Color.white, 0.25f); txt.Add(kind);
                var pick = r.Pick; top.RegisterCallback<ClickEvent>(_ => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); pick?.Invoke(); });
                var go = InvBtn(r.Move, "bh-chest-go"); go.RegisterCallback<ClickEvent>(e => e.StopPropagation()); top.Add(go);
                if (r.Open && !string.IsNullOrEmpty(r.Details)) row.Add(L2(r.Details, "bh-inv-text", true));
            }
            list.schedule.Execute(() => list.scrollOffset = at);
        }
    }
}
