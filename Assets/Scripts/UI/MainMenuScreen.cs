using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish.UI
{
    /// <summary>
    /// Menu principal (Resources/UI/Screens/MainMenu.uxml). Mostra quem é o jogador (nome e
    /// personagem em uso, do PlayerProfile) e leva a Jogar, Perfil, Opções e Sair. As ações são
    /// injetadas pelo MainMenuManager.
    /// </summary>
    public class MainMenuScreen : PangeaScreen
    {
        protected override string UxmlResource => "UI/Screens/MainMenu";

        /// <summary>
        /// Aviso de uma linha mostrado na próxima vez que o menu abrir (ex.: reconexão falhou e a
        /// partida foi encerrada). Fica consumido depois de aparecer.
        /// </summary>
        public static string PendingNotice;

        public Action OnMultiplayer;
        public Action OnTutorial;
        public Action OnSandbox;
        public Action OnProfile;
        public Action OnOptions;
        public Action OnQuit;

        private Label _name, _char;

        protected override void Bind()
        {
            // Título diminui até caber: em telas mais quadradas (tablet 4:3, janela pequena) ele saía da caixa.
            UIHelper.FitText(Root.Q<Label>("title"), 18f);
            ShowPendingNotice();
            _name = Root.Q<Label>("profile-name");
            _char = Root.Q<Label>("profile-char");

            var mp = Root.Q<Button>("btn-multiplayer");
            if (mp != null) mp.clicked += () => OnMultiplayer?.Invoke();
            var sb = Root.Q<Button>("btn-sandbox");
            if (sb != null) sb.clicked += () => OnSandbox?.Invoke();
            var tut = Root.Q<Button>("btn-tutorial");
            if (tut != null) tut.clicked += () => OnTutorial?.Invoke();
            var pf = Root.Q<Button>("btn-profile");
            if (pf != null) pf.clicked += () => OnProfile?.Invoke();
            var opt = Root.Q<Button>("btn-options");
            if (opt != null) opt.clicked += () => OnOptions?.Invoke();
            // Animações saíram do menu (2026-11-14): ficam só no editor (Pangea Skirmish/Animation/Rig e animações).
            var quit = Root.Q<Button>("btn-quit");
            if (quit != null) quit.clicked += () => OnQuit?.Invoke();
            RefreshProfile();
        }

        /// <summary>Mostra e consome o aviso pendente (ex.: a reconexão falhou e a partida acabou).</summary>
        private void ShowPendingNotice()
        {
            if (string.IsNullOrEmpty(PendingNotice)) return;
            var n = new Label(PendingNotice);
            n.style.fontSize = 13;
            n.style.color = new Color(1f, 0.70f, 0.35f);
            n.style.whiteSpace = WhiteSpace.Normal;
            n.style.marginBottom = 8;
            n.style.unityTextAlign = TextAnchor.MiddleCenter;
            var sub = Root.Q<Label>("subtitle");
            if (sub != null && sub.parent != null) sub.parent.Insert(sub.parent.IndexOf(sub) + 1, n);
            else Root.Add(n);
            PendingNotice = null;
        }

        /// <summary>Atualiza o cartão do jogador a partir do perfil salvo.</summary>
        public void RefreshProfile()
        {
            if (_name == null || _char == null) return;
            _name.text = PlayerProfile.HasName ? PlayerProfile.Name : "Sem nome";
            var c = PlayerProfile.Selected;
            bool ready = PlayerProfile.IsReady;
            _char.text = ready
                ? $"{c.presetName} · {RoomHUD.DescribeCharacter(c).Split('\n')[0]}"
                : PlayerProfile.MissingText + " Abra o Perfil para começar.";
            _char.EnableInClassList("main-menu__profile-char--missing", !ready);
        }
    }
}
