using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish.UI
{
    /// <summary>
    /// Tamanho da HUD da batalha (Tuning.hudScalePercent). Cada painel encolhe inteiro, preso ao canto em que
    /// mora: assim as medidas em % do USS continuam valendo e o campo aparece mais. No celular fica em 100%,
    /// porque os botões precisam caber no dedo.
    /// </summary>
    public static class HudScale
    {
        public static float Factor => Of(Tuning.Get().hudScalePercent);

        /// <summary>Fator de um painel com tamanho próprio (placa, bússola, ficha).</summary>
        public static float Of(int percent) => MobileHUD.Active || PangeaScreen.ForceMobileClass ? 1f : Mathf.Clamp(percent, 40, 125) / 100f;

        /// <summary>Encolhe o painel em volta da âncora (% dele: 0,0 = canto de cima à esquerda).</summary>
        public static void Shrink(VisualElement el, int originX, int originY) =>
            Shrink(el, originX, originY, Tuning.Get().hudScalePercent);

        public static void Shrink(VisualElement el, int originX, int originY, int percent)
        {
            if (el == null) return;
            float k = Of(percent);
            el.style.transformOrigin = new TransformOrigin(Length.Percent(originX), Length.Percent(originY));
            el.style.scale = new Scale(new Vector3(k, k, 1f));
        }
    }
}
