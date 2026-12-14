// BattleHUD — tamanho geral da interface (2026-12-13: "muita coisa tampando a tela do jogo").
using PangeaSkirmish.UI;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    public partial class BattleHUD
    {
        // Posições do PC: classe "bh-pc" no fim do BattleHUD.uss (o layout que o Marcus montou na tela dele).
        private void ApplyHudScale(VisualElement r)
        {
            if (!MobileHUD.Active) r.AddToClassList("bh-pc");
            var T = Tuning.Get();
            HudScale.Shrink(r.Q<VisualElement>("topbar"), 50, 0, T.hudScalePlatePercent);
            HudScale.Shrink(r.Q<VisualElement>("compass"), 100, 0, T.hudScaleCornerPercent);
            HudScale.Shrink(r.Q<VisualElement>("inspect-panel"), 100, 0, T.hudScaleCornerPercent);
            HudScale.Shrink(r.Q<VisualElement>("unit-card"), 0, 100);
            HudScale.Shrink(r.Q<VisualElement>("mini-log"), 0, 0);
            HudScale.Shrink(r.Q<VisualElement>("plan-dock"), 50, 100);
            HudScale.Shrink(r.Q<VisualElement>("log-tooltip"), 0, 0);
            HudScale.Shrink(r.Q<VisualElement>("reaction-menu"), 50, 100);
            HudScale.Shrink(r.Q<VisualElement>("prompt-panel"), 100, 100);
            HudScale.Shrink(r.Q<VisualElement>("end-win"), 50, 50);
            HudScale.Shrink(r.Q<VisualElement>("mp-waiting"), 50, 0);
        }
    }
}
