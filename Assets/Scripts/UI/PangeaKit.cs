using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish.UI
{
    /// <summary>Parte em código do kit de telas (Theme/PangeaKit.uss): escala o palco 960x720 e atualiza o selo de rede.</summary>
    public static class PangeaKit
    {
        /// <summary>Liga a arte das janelas por cima do jogo (Theme/PangeaPopup.uss) numa raiz.</summary>
        public static void Popup(VisualElement root)
        {
            var uss = Resources.Load<StyleSheet>("UI/Theme/PangeaPopup");
            if (uss != null) root.styleSheets.Add(uss);
            root.AddToClassList("kit-popup");
        }

        public static void Fit(VisualElement root)
        {
            if (root == null) return;
            root.RegisterCallback<GeometryChangedEvent>(_ => Apply(root));
            var badge = root.Q<Label>("net-badge");
            if (badge != null) badge.text = Application.internetReachability == NetworkReachability.NotReachable ? "● OFFLINE" : "● ONLINE";
        }

        private static void Apply(VisualElement root)
        {
            float w = root.layout.width, h = root.layout.height;
            if (!(w > 0f) || !(h > 0f)) return;
            float s = Mathf.Min(w * 0.98f / 960f, h * 0.98f / 720f);
            root.Query<VisualElement>(className: "kit-panel").ForEach(p => p.style.scale = new Scale(new Vector3(s, s, 1f)));
        }
    }
}
