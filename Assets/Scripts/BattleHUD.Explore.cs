using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    /// <summary>
    /// Barra do pós-batalha em tempo real, com a cara da doca da batalha (2026-12-28, desenho aprovado pelo Marcus): seis ações, a fila "agora" e
    /// "depois", o voto do grupo e Avançar / Acampar / Recuar. Usa as classes da doca (bh-dock-*): se ela mudar, esta muda junto.
    /// </summary>
    public partial class BattleHUD
    {
        public class ExploreView
        {
            /// <summary>Relógio do dia ("☀ 14:05 Dia"); o texto anda sozinho por <see cref="SetExploreClock"/>.</summary>
            public string Clock;
            /// <summary>Linha de cima: como jogar, a mira armada ou um aviso (<see cref="Warn"/>).</summary>
            public string Hint; public bool Warn;
            /// <summary>Com uma mira armada: o que o "Esc cancela" faz.</summary>
            public System.Action Cancel;
            /// <summary>Etiquetas: pontos por somar e feras mais fortes à noite. Vazio esconde.</summary>
            public string Points, Danger;
            /// <summary>A fila de duas ações. Now/Next nulo = livre; NowLeft é a contagem, que muda sem refazer a barra.</summary>
            public string Now, NowIcon, NowLeft, Next, NextIcon, NextNote; public System.Action ClearNext;
            /// <summary>Os outros do grupo e o que votaram (null = ainda não).</summary>
            public List<(string name, string choice)> Votes = new List<(string, string)>();
            /// <summary>Quem falta votar, com você.</summary>
            public List<string> Missing = new List<string>();
            public List<InvButton> Buttons = new List<InvButton>();
            public List<InvButton> Descent = new List<InvButton>();
        }

        private VisualElement _explorePanel, _exploreBox, _exploreWait;
        private Label _exploreClock, _exploreLeft, _exploreWaitText;
        private string _exploreShape;      // o que está desenhado, sem a contagem e o relógio
        private ExploreView _exploreView;  // os botões chamam as ações da vista mais nova
        private bool _exploreSheet;        // celular: a folha de ações está aberta

        public bool ExploreVisible => _explorePanel != null && _explorePanel.style.display == DisplayStyle.Flex;
        /// <summary>Aviso da mira (fora de alcance, sem Mana) para a linha de cima da barra.</summary>
        public System.Action<string> OnExploreNote;

        private static string ExploreShape(ExploreView v)
        {
            var s = new StringBuilder(Phone ? "c" : "p");
            void Add(object o) => s.Append('|').Append(o);
            Add(v.Hint); Add(v.Warn); Add(v.Cancel != null); Add(v.Points); Add(v.Danger); Add(v.Now); Add(v.NowIcon); Add(v.NowLeft != null); Add(v.Next); Add(v.NextIcon); Add(v.NextNote); Add(v.ClearNext != null);
            foreach (var (n, c) in v.Votes) { Add(n); Add(c); }
            foreach (var n in v.Missing) Add(n);
            foreach (var b in v.Buttons) { Add(b.Label); Add(b.Badge); Add(b.On); Add(b.Enabled); }
            foreach (var b in v.Descent) { Add(b.Label); Add(b.Small); Add(b.On); }
            return s.ToString();
        }

        public void ShowExplore(ExploreView v)
        {
            if (Root == null) return;
            var screen = Root.Q<VisualElement>("root") ?? Root;
            if (_explorePanel == null)
            {
                _explorePanel = new VisualElement { name = "explore-bar", pickingMode = PickingMode.Ignore };
                _explorePanel.AddToClassList("bh-dock"); _explorePanel.AddToClassList("bh-ex");
                UI.HudScale.Shrink(_explorePanel, 50, 100);
                screen.Add(_explorePanel);
                _exploreWait = new VisualElement { name = "explore-wait", pickingMode = PickingMode.Ignore };
                _exploreWait.AddToClassList("bh-mp-waiting");
                _exploreWaitText = L2("", "bh-mp-waiting-text", true); _exploreWait.Add(_exploreWaitText);
                UI.HudScale.Shrink(_exploreWait, 50, 0);
                screen.Add(_exploreWait);
            }
            _exploreView = v;
            // Refazer a barra no meio de um clique perdia o clique (a contagem de "agora" chama isto várias vezes por segundo): só quando algo mudou.
            string shape = ExploreShape(v);
            if (shape != _exploreShape || _exploreBox == null) { _exploreShape = shape; BuildExplore(v); }
            if (_exploreLeft != null) _exploreLeft.text = v.NowLeft ?? "";
            if (_exploreClock != null) _exploreClock.text = v.Clock ?? "";

            _exploreWaitText.text = v.Missing.Count == 0 ? "" : (v.Missing.Count == 1 ? "Falta votar: " : "Faltam votar: ") + string.Join(", ", v.Missing);
            _exploreWait.style.display = v.Missing.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            SetBattleDock(false);
            _explorePanel.style.display = DisplayStyle.Flex;
            // O inventário abre por cima da barra.
            if (_invPanel != null && _invPanel.style.display == DisplayStyle.Flex) _invPanel.BringToFront();
            else _explorePanel.BringToFront();
            // A ficha DESCANSO (janela de escolha) também fica por cima.
            if (_reactionMenu != null && _reactionMenu.style.display == DisplayStyle.Flex) _reactionMenu.BringToFront();
        }

        private static VisualElement Box(string cls, VisualElement parent)
        {
            var e = new VisualElement(); foreach (var c in cls.Split(' ')) e.AddToClassList(c);
            parent?.Add(e); return e;
        }

        private static Label ExChip(string text, VisualElement row, string cls = null)
        {
            var l = L2(text, "bh-dock-chip", true); l.AddToClassList("bh-ex-chip"); if (cls != null) l.AddToClassList(cls);
            row.Add(l); return l;
        }

        private void BuildExplore(ExploreView v)
        {
            _explorePanel.Clear(); _exploreLeft = null;
            _exploreBox = Box("bh-window bh-dock-box bh-dock-box--planning", _explorePanel);
            bool phone = Phone;
            _exploreBox.EnableInClassList("bh-dock-box--sheet", phone && _exploreSheet);

            var top = Box("bh-dock-status-row", _exploreBox);
            var hint = L2(v.Hint, "bh-dock-status", true); if (v.Warn) hint.AddToClassList("bh-dock-status--warn"); top.Add(hint);
            if (v.Cancel != null) ExChip(phone ? "Cancelar" : "Esc cancela", top, "bh-ex-cancel").RegisterCallback<ClickEvent>(_ => _exploreView.Cancel?.Invoke());
            if (!string.IsNullOrEmpty(v.Danger)) ExChip(v.Danger, top, "bh-ex-danger");
            if (!string.IsNullOrEmpty(v.Points)) ExChip(v.Points, top);
            _exploreClock = ExChip(v.Clock ?? "", top);

            var main = Box("bh-dock-main", _exploreBox);
            if (phone)
            {
                var open = new Button(() => { _exploreSheet = !_exploreSheet; BuildExplore(_exploreView); }) { text = _exploreSheet ? "Ações ▾" : "Ações ▴", focusable = false };
                open.AddToClassList("bh-actbtn"); open.AddToClassList("bh-phone-actions"); main.Add(open);
            }
            var slots = Box("bh-dock-slots", main); slots.style.display = DisplayStyle.Flex;
            for (int i = 0; i < v.Buttons.Count; i++) slots.Add(ExSlot(v.Buttons[i], i, phone));

            var mid = Box("bh-ex-mid", main);
            if (v.Votes.Count > 0)
            {
                var row = Box("bh-ex-row bh-ex-votes", mid);
                row.Add(L2("Voto do grupo", "bh-ex-name")); row[0].AddToClassList("bh-ex-name--group");
                foreach (var (name, choice) in v.Votes)
                {
                    var cell = Box("bh-ex-cell bh-ex-cell--group", row);
                    if (choice != null) cell.Add(IconImage("check", 18));
                    cell.Add(L2(choice != null ? $"{name}: {choice}" : $"{name}: <color=#8c9ecc>pensando</color>", "bh-ex-vote", true));
                }
            }
            var head = Box("bh-ex-row bh-ex-head", mid);
            head.Add(L2("", "bh-ex-name")); head.Add(L2("AGORA", "bh-ex-th")); head.Add(L2("DEPOIS", "bh-ex-th"));
            var mine = Box("bh-ex-row bh-ex-mine", mid);
            mine.Add(L2("Você", "bh-ex-name"));
            _exploreLeft = ExStep(mine, v.Now, v.NowIcon, "livre", null);
            ExStep(mine, v.Next, v.NextIcon, v.NextNote ?? "livre", v.ClearNext != null ? () => _exploreView.ClearNext?.Invoke() : (System.Action)null);

            var acts = Box("bh-dock-actions bh-ex-acts", main); acts.style.display = DisplayStyle.Flex;
            InvButton go = null; var rest = new List<int>();
            for (int i = 0; i < v.Descent.Count; i++) if (v.Descent[i].Cls == "bh-inv-btn--go") go = v.Descent[i]; else rest.Add(i);
            if (go != null) acts.Add(ExVote(v.Descent.IndexOf(go), "bh-act-confirm"));
            var line = Box("bh-dock-actions-row", acts);
            rest.Reverse();   // Acampar à esquerda, Recuar à direita, como Desfazer e Limpar
            foreach (int i in rest) line.Add(ExVote(i, v.Descent[i].Cls == "bh-inv-btn--back" ? "bh-ex-back" : "bh-act-undo"));
        }

        private Button ExSlot(InvButton b, int index, bool phone)
        {
            var btn = new Button { name = "explore-" + (index + 1), focusable = false }; btn.AddToClassList("bh-abtn");
            var ic = Box("bh-abtn-icon", btn); ic.pickingMode = PickingMode.Ignore;
            var tx = IconTex(b.Icon); if (tx != null) ic.style.backgroundImage = new StyleBackground(tx);
            if (!phone) btn.Add(L2(b.Key, "bh-abtn-key"));
            btn.Add(L2(b.Badge ?? "", "bh-abtn-badge"));
            var cap = L2(b.Label, "bh-abtn-cap"); UI.UIHelper.FitText(cap); btn.Add(cap);
            foreach (var c in btn.Children()) c.pickingMode = PickingMode.Ignore;
            btn.EnableInClassList("bh-abtn--off", !b.Enabled); btn.EnableInClassList("bh-abtn--on", b.On);
            btn.clicked += () => PressExplore(index);
            KeepAspect(btn, 0.95f);
            return btn;
        }

        /// <summary>Aciona a ação n da barra (clique ou teclas 1 a 6). Com uma janela de escolha aberta, os números são dela.</summary>
        public void PressExplore(int index)
        {
            if (_exploreView == null || _explorePanel == null || _explorePanel.style.display != DisplayStyle.Flex || index >= _exploreView.Buttons.Count) return;
            if (_reactionMenu != null && _reactionMenu.style.display == DisplayStyle.Flex) return;
            var b = _exploreView.Buttons[index]; if (!b.Enabled) return;
            if (_exploreSheet) { _exploreSheet = false; _exploreShape = null; _exploreBox.RemoveFromClassList("bh-dock-box--sheet"); }
            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
            b.Act?.Invoke();
        }

        /// <summary>Um passo da fila: bloco azul com ícone e nome, ou o texto de vazio. Devolve a linha da contagem.</summary>
        private static Label ExStep(VisualElement row, string name, string icon, string empty, System.Action clear)
        {
            var cell = Box("bh-ex-cell", row);
            if (name == null) { cell.Add(L2(empty, "bh-seg-free")); return null; }
            var seg = Box("bh-ex-seg", cell);
            seg.Add(IconImage(icon, 26)); seg.Add(L2(name, "bh-seg-name"));
            var left = L2("", "bh-ex-left"); seg.Add(left);
            if (clear != null)
            {
                var x = L2("×", "bh-seg-x"); x.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); AudioManager.I?.Play(AudioManager.I.sfxUIClick); clear(); });
                seg.Add(x);
            }
            return left;
        }

        private Button ExVote(int index, string cls)
        {
            var b = _exploreView.Descent[index];
            var btn = new Button(() =>
            {
                if (_exploreView == null || index >= _exploreView.Descent.Count) return;
                AudioManager.I?.Play(AudioManager.I.sfxUIClick); _exploreView.Descent[index].Act?.Invoke();
            }) { text = string.IsNullOrEmpty(b.Small) ? b.Label : $"{b.Label}\n<size={(Phone ? 12 : cls == "bh-act-confirm" ? 14 : 12)}>{b.Small}</size>", focusable = false };
            btn.AddToClassList("bh-actbtn"); btn.AddToClassList(cls); if (cls == "bh-ex-back") btn.AddToClassList("bh-act-clear");
            btn.EnableInClassList("bh-ex-chosen", b.On);
            btn.SetEnabled(b.Enabled);
            return btn;
        }

        /// <summary>A doca da batalha some na exploração: a fila de ticks aparecia por trás desta barra.</summary>
        private void SetBattleDock(bool on)
        {
            var dock = Root?.Q<VisualElement>("plan-dock");
            if (dock != null) dock.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Só troca o texto do relógio (todo minuto de jogo), sem redesenhar a barra.</summary>
        public void SetExploreClock(string text) { if (_exploreClock != null) _exploreClock.text = text; }

        public void HideExplore()
        {
            if (_explorePanel != null) _explorePanel.style.display = DisplayStyle.None;
            if (_exploreWait != null) _exploreWait.style.display = DisplayStyle.None;
            _exploreSheet = false; _exploreShape = null;
            SetBattleDock(true);
        }

        /// <summary>O inventário está aberto? (a tecla I alterna)</summary>
        public bool InventoryOpen => _invPanel != null && _invPanel.style.display == DisplayStyle.Flex;
    }
}
