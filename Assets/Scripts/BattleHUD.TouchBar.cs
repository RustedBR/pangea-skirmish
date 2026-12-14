// BattleHUD — barra da prévia pendente no toque (redesenho do planejamento, etapa 14).
using System;
using PangeaSkirmish.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    public partial class BattleHUD
    {
        private VisualElement _touchBar;
        private Button _touchSwing, _touchPlace, _touchCancel;

        private static void Show(VisualElement e, bool on) { e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        /// <summary>✓ Pôr e × Cancelar da prévia pendente.</summary>
        public Action OnTouchPlace, OnTouchCancel;

        /// <summary>
        /// Mostra [↻ Golpe] [✓ Pôr] [× Cancelar] logo acima da doca. O ↻ só com Atacar armado; ✓ e × só com
        /// prévia na tela. Chamado todo frame do planejamento, por isso só escreve quando muda.
        /// </summary>
        public void SetTouchBar(bool swing, bool vertical, bool pending)
        {
            bool visible = swing || pending;
            if (_touchBar == null)
            {
                if (!visible || Root == null) return;
                BuildTouchBar();
            }
            Show(_touchBar, visible);
            if (!visible) return;
            string text = vertical ? "↻ Golpe vertical" : "↻ Golpe horizontal";
            if (_touchSwing.text != text) _touchSwing.text = text;
            Show(_touchSwing, swing);
            Show(_touchPlace, pending);
            Show(_touchCancel, pending);
            // A doca muda de altura: a barra se apoia sempre no topo dela.
            if (_dockBox != null && _dockBox.worldBound.height > 1f && _touchBar.parent != null)
            {
                float bottom = _touchBar.parent.worldBound.yMax - _dockBox.worldBound.yMin + _touchBar.parent.worldBound.height * 0.01f;
                if (Mathf.Abs(_touchBar.resolvedStyle.bottom - bottom) > 0.5f) _touchBar.style.bottom = bottom;
            }
        }

        private void BuildTouchBar()
        {
            _touchBar = new VisualElement { name = "touch-bar", pickingMode = PickingMode.Ignore };
            _touchBar.AddToClassList("bh-touchbar");
            _touchSwing  = TouchButton("touch-swing", "↻ Golpe", "bh-touch-swing", () => OnSwingToggle?.Invoke());
            _touchPlace  = TouchButton("touch-place", "✓ Pôr", "bh-touch-place", () => OnTouchPlace?.Invoke());
            _touchCancel = TouchButton("touch-cancel", "× Cancelar", "bh-touch-cancel", () => OnTouchCancel?.Invoke());
            (Root.Q<VisualElement>("root") ?? Root).Add(_touchBar);
        }

        private Button TouchButton(string name, string text, string css, Action onClick)
        {
            var b = new Button(() => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); onClick(); })
                { text = text, name = name, focusable = false };
            b.AddToClassList("bh-touch-btn");
            b.AddToClassList(css);
            _touchBar.Add(b);
            return b;
        }
    }
}
