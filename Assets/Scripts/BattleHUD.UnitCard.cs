// BattleHUD — cartão da unidade no canto superior esquerdo (redesenho, etapa 9).
using UnityEngine;
using UnityEngine.UIElements;
using PangeaSkirmish.UI;

namespace PangeaSkirmish
{
    public partial class BattleHUD
    {
        private sealed class CardBar
        {
            public VisualElement Now, End;   // fatia clara = agora; cheia = fim do plano
            public Label Text;
        }

        private VisualElement _unitCard, _cardFace;
        private Label _cardInitial, _cardName, _cardPosture;
        private CardBar _cardHp, _cardMana, _cardStamina;
        private Unit _cardPortraitOf;
        private float _cardNextRefresh;
        private const float CardRefreshSeconds = 0.15f;

        private void BindUnitCard(VisualElement r)
        {
            _unitCard = r.Q<VisualElement>("unit-card");
            if (_unitCard == null) return;
            _cardFace    = _unitCard.Q<VisualElement>("uc-face");
            _cardInitial = _unitCard.Q<Label>("uc-initial");
            _cardName    = _unitCard.Q<Label>("uc-name");
            _cardPosture = _unitCard.Q<Label>("uc-posture");
            var bars = _unitCard.Q<VisualElement>("uc-bars");
            bars.Clear();
            _cardHp      = AddCardBar(bars, "uc-hp", new Color(0.24f, 0.56f, 0.29f));
            _cardMana    = AddCardBar(bars, "uc-mana", new Color(0.24f, 0.40f, 0.74f));
            _cardStamina = AddCardBar(bars, "uc-stamina", new Color(0.66f, 0.47f, 0.12f));
            _cardPortraitOf = null;
            _unitCard.style.display = DisplayStyle.None;
        }

        private static CardBar AddCardBar(VisualElement parent, string name, Color color)
        {
            var bg = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            bg.AddToClassList("bh-uc-bar");
            VisualElement Fill(float alpha)
            {
                var f = new VisualElement { pickingMode = PickingMode.Ignore };
                f.AddToClassList("bh-uc-fill");
                f.style.backgroundColor = new Color(color.r, color.g, color.b, alpha);
                bg.Add(f);
                return f;
            }
            var bar = new CardBar { Now = Fill(0.40f), End = Fill(1f), Text = new Label { pickingMode = PickingMode.Ignore } };
            bar.Text.AddToClassList("bh-uc-text");
            bg.Add(bar.Text);
            parent.Add(bg);
            return bar;
        }

        private static void SetCardBar(CardBar bar, string label, int now, int end, int max)
        {
            float Pct(int v) => max > 0 ? Mathf.Clamp01(v / (float)max) * 100f : 0f;
            // A fatia que o plano ainda não gastou (ou já vai ganhar) aparece clara atrás da cheia.
            bar.Now.style.width = Length.Percent(Pct(Mathf.Max(now, end)));
            bar.End.style.width = Length.Percent(Pct(Mathf.Min(now, end)));
            bar.Text.text = now == end ? $"{label}  {now} / {max}" : $"{label}  {now} → {end} / {max}";
        }

        /// <summary>Planejando mostra "agora → fim do plano"; resolvendo, só o valor de agora.</summary>
        private void RefreshUnitCard()
        {
            if (_unitCard == null) return;
            _cardNextRefresh = Time.unscaledTime + CardRefreshSeconds;
            var u = _lastUnit;
            bool ended = _endPanel != null && _endPanel.style.display == DisplayStyle.Flex;
            // No celular a ficha de outra unidade é fixada neste mesmo canto.
            bool covered = MobileHUD.Active && _inspectedUnit != null && _inspectedUnit != u;
            bool show = u != null && u.stats != null && !TutorialHud.Active && _escLevel < 2 && !ended && !covered;
            _unitCard.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;

            if (_cardPortraitOf != u)
            {
                _cardPortraitOf = u;
                var tex = ProfileScreen.PortraitFor(u.modelId);
                _cardFace.style.backgroundImage = tex != null ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
                _cardInitial.text = tex != null || string.IsNullOrEmpty(u.unitName) ? "" : u.unitName.Substring(0, 1).ToUpperInvariant();
            }
            _cardName.text = u.unitName;

            bool planning = DockPlanning && !u.IsDead;
            var posture = planning ? u.plannedPosture : u.posture;
            _cardPosture.text = $"Postura: {PostureRules.Name(posture)}";
            var end = planning ? u.ProjectCard() : (hp: u.currentHP, mana: u.currentMana, stamina: u.currentStamina);
            SetCardBar(_cardHp, "Vida", u.currentHP, end.hp, planning ? u.PlanMaxHP : u.stats.MaxHP);
            SetCardBar(_cardMana, "Mana", u.currentMana, end.mana, planning ? u.PlanMaxMana : u.stats.MaxMana);
            SetCardBar(_cardStamina, "Stamina", u.currentStamina, end.stamina, planning ? u.PlanMaxStamina : u.stats.MaxStamina);
        }
    }
}
