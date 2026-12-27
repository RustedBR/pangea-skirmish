using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    /// <summary>
    /// Barra do pós-batalha em tempo real (2026-12-27): mostra a fila de duas ações do jogador, o atalho do inventário e a
    /// votação de descer/descansar/recuar, sem cobrir o mapa (o grupo anda enquanto decide).
    /// </summary>
    public partial class BattleHUD
    {
        public class ExploreView
        {
            /// <summary>Linha de cima: camada vencida.</summary>
            public string Title;
            /// <summary>Relógio do dia ("☀ 14:05 Dia"); o texto anda sozinho por <see cref="SetExploreClock"/>.</summary>
            public string Clock;
            /// <summary>A fila: "1. Andar ▶ · 2. Abrir o baú".</summary>
            public string Queue;
            /// <summary>Como jogar (curto).</summary>
            public string Hint;
            /// <summary>Votação do grupo (quem escolheu o quê, quem falta).</summary>
            public string Status;
            public List<InvButton> Buttons = new List<InvButton>();
            public List<InvButton> Descent = new List<InvButton>();
        }

        private VisualElement _explorePanel;
        private Label _exploreClock;

        public void ShowExplore(ExploreView v)
        {
            if (Root == null) return;
            if (_explorePanel == null)
            {
                _explorePanel = new VisualElement { name = "explore-bar" };
                _explorePanel.AddToClassList("bh-explore");
                UI.HudScale.Shrink(_explorePanel, 50, 100);
                (Root.Q<VisualElement>("root") ?? Root).Add(_explorePanel);
            }
            _explorePanel.Clear();

            var top = new VisualElement(); top.AddToClassList("bh-explore-row");
            _exploreClock = null;
            if (!string.IsNullOrEmpty(v.Clock)) { _exploreClock = L2(v.Clock, "bh-explore-clock", true); top.Add(_exploreClock); }
            top.Add(L2(v.Title, "bh-explore-title", true));
            var btns = new VisualElement(); btns.AddToClassList("bh-explore-btns");
            foreach (var b in v.Buttons) btns.Add(InvBtn(b, "bh-inv-btn--small"));
            top.Add(btns);
            _explorePanel.Add(top);

            if (!string.IsNullOrEmpty(v.Queue)) _explorePanel.Add(L2(v.Queue, "bh-explore-queue", true));
            if (!string.IsNullOrEmpty(v.Hint)) _explorePanel.Add(L2(v.Hint, "bh-inv-muted", true));

            var foot = new VisualElement(); foot.AddToClassList("bh-explore-row");
            foot.Add(L2(v.Status, "bh-inv-status", true));
            var fb = new VisualElement(); fb.AddToClassList("bh-inv-footbtns");
            foreach (var d in v.Descent) fb.Add(InvBtn(d, "bh-inv-btn--descent"));
            foot.Add(fb);
            _explorePanel.Add(foot);

            _explorePanel.style.display = DisplayStyle.Flex;
            // O inventário e a votação do baú abrem por cima da barra.
            if (_invPanel != null && _invPanel.style.display == DisplayStyle.Flex) _invPanel.BringToFront();
            else if (_lootPanel != null && _lootPanel.style.display == DisplayStyle.Flex) _lootPanel.BringToFront();
            else _explorePanel.BringToFront();
            // A ficha DESCANSO (janela de escolha) também fica por cima.
            if (_reactionMenu != null && _reactionMenu.style.display == DisplayStyle.Flex) _reactionMenu.BringToFront();
        }

        /// <summary>Só troca o texto do relógio (todo minuto de jogo), sem redesenhar a barra.</summary>
        public void SetExploreClock(string text) { if (_exploreClock != null) _exploreClock.text = text; }

        public void HideExplore() { if (_explorePanel != null) _explorePanel.style.display = DisplayStyle.None; }

        /// <summary>O inventário está aberto? (a tecla I alterna)</summary>
        public bool InventoryOpen => _invPanel != null && _invPanel.style.display == DisplayStyle.Flex;
    }
}
