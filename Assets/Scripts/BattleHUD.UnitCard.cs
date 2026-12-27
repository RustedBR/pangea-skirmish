// BattleHUD — cartão da unidade: retrato, postura e Vida/Mana/Stamina (redesenho, etapas 9 e 13).
using System;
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
            public VisualElement Line, Arrow; public Label Text, After;   // "Mana 6" [seta] "2 / 11"
        }

        private VisualElement _unitCard, _cardFace;
        private Label _cardInitial, _cardName;
        private Button _cardPosture; private Label _cardPostureText; private VisualElement _cardPostureMore;
        /// <summary>Jogador escolheu uma postura na lista do cartão.</summary>
        public Action<Posture> OnPostureSet;
        private CardBar _cardHp, _cardMana, _cardStamina;
        private Unit _cardPortraitOf;
        private VisualElement _cardBuffs;
        private readonly System.Collections.Generic.List<UnitBuff> _cardBuffList = new System.Collections.Generic.List<UnitBuff>();
        private string _cardBuffKey;
        private float _cardNextRefresh;
        private const float CardRefreshSeconds = 0.15f;

        private void BindUnitCard(VisualElement r)
        {
            _unitCard = r.Q<VisualElement>("unit-card");
            if (_unitCard == null) return;
            _cardFace    = _unitCard.Q<VisualElement>("uc-face");
            _cardInitial = _unitCard.Q<Label>("uc-initial");
            _cardName    = _unitCard.Q<Label>("uc-name");
            _cardPosture = _unitCard.Q<Button>("unit-card-posture");
            _cardPosture.clicked += TogglePostureMenu;
// Texto e ícone como peças: um botão com algo dentro não mede mais o texto dele.
            _cardPosture.text = ""; _cardPosture.style.flexDirection = FlexDirection.Row; _cardPosture.style.alignItems = Align.Center; _cardPostureText = CardPiece(); _cardPostureMore = CardIcon("chev_down"); _cardPostureMore.style.marginRight = 0; _cardPosture.Add(_cardPostureText); _cardPosture.Add(_cardPostureMore);
            var bars = _unitCard.Q<VisualElement>("uc-bars");
            bars.Clear();
            _cardHp      = AddCardBar(bars, "uc-hp", new Color(0.24f, 0.56f, 0.29f));
            _cardMana    = AddCardBar(bars, "uc-mana", new Color(0.24f, 0.40f, 0.74f));
            _cardStamina = AddCardBar(bars, "uc-stamina", new Color(0.66f, 0.47f, 0.12f));
            _cardBuffs = _unitCard.Q<VisualElement>("uc-buffs"); _cardBuffKey = null;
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
            var bar = new CardBar { Now = Fill(0.40f), End = Fill(1f), Line = new VisualElement { pickingMode = PickingMode.Ignore }, Text = CardPiece(), Arrow = CardIcon("arrow_r"), After = CardPiece() };
            bar.Line.AddToClassList("bh-uc-text"); bar.Line.style.flexDirection = FlexDirection.Row; bar.Line.style.alignItems = Align.Center;
            bar.Line.Add(bar.Text); bar.Line.Add(bar.Arrow); bar.Line.Add(bar.After); bg.Add(bar.Line);
            parent.Add(bg);
            return bar;
        }

        private static void SetCardBar(CardBar bar, string label, int now, int end, int max, string extra = "")
        {
            float Pct(int v) => max > 0 ? Mathf.Clamp01(v / (float)max) * 100f : 0f;
            // A fatia que o plano ainda não gastou (ou já vai ganhar) aparece clara atrás da cheia.
            bar.Now.style.width = Length.Percent(Pct(Mathf.Max(now, end)));
            bar.End.style.width = Length.Percent(Pct(Mathf.Min(now, end)));
            bool moves = now != end; SetCardText(bar.Text, moves ? $"{label}  {now}" : $"{label}  {now} / {max}{extra}"); SetCardText(bar.After, moves ? $"{end} / {max}{extra}" : "");
            bar.Arrow.style.display = moves ? DisplayStyle.Flex : DisplayStyle.None; if (moves) FitCardIcon(bar.Arrow, bar.Line);
        }

        // O cartão se refaz a cada 0,15 s. Com o símbolo escrito no texto, a seta comum aparecia até o TextIcons trocá-la pelo desenho, e as duas ficavam piscando
        // (vídeo do Marcus, 2026-12-27). Aqui o desenho é um ícone à parte, na altura da letra, e o texto só muda quando o número muda.
        private static void SetCardText(TextElement t, string s) { if (t.text != s) t.text = s; }
        private static Label CardPiece() { var l = new Label { pickingMode = PickingMode.Ignore }; l.style.marginLeft = l.style.marginRight = l.style.marginTop = l.style.marginBottom = 0; l.style.paddingLeft = l.style.paddingRight = l.style.paddingTop = l.style.paddingBottom = 0; return l; }
        private static VisualElement CardIcon(string name) { var im = IconImage(name, 16f); im.style.marginLeft = im.style.marginRight = 5f; return im; }
        /// <summary>Ícone do tamanho da letra de quem o carrega (muda com a tela e com o tamanho da HUD).</summary>
        private static void FitCardIcon(VisualElement icon, VisualElement text) { float f = text.resolvedStyle.fontSize; if (f > 1f && Mathf.Abs(icon.resolvedStyle.width - f) > 0.5f) icon.style.width = icon.style.height = f; }

        private void TogglePostureMenu()
        {
            if (_incPopup != null && _incPopup.name == "posture-menu") { CloseIncrementPopup(); return; }
            var u = _lastUnit;
            if (u == null || u.IsDead || !DockPlanning) return;
            CloseIncrementPopup();
            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
            var host = Root.Q<VisualElement>("root") ?? Root;
            var pop = new VisualElement { name = "posture-menu" };
            pop.AddToClassList("bh-window"); pop.AddToClassList("bh-posture-menu");
            foreach (var p in PostureRules.All)
            {
                var chosen = p;
                var b = new Button(() =>
                {
                    AudioManager.I?.Play(AudioManager.I.sfxUIClick);
                    CloseIncrementPopup();
                    OnPostureSet?.Invoke(chosen);
                    RefreshUnitCard();
                }) { name = "posture-" + p };
                b.AddToClassList("bh-posture-opt"); b.AddToClassList(UIHelper.NoFitClass);
                b.EnableInClassList("bh-posture-opt--on", p == u.plannedPosture);
                var icon = new VisualElement { pickingMode = PickingMode.Ignore }; icon.AddToClassList("bh-posture-icon");
                var tex = IconTex("p_" + p.ToString().ToLowerInvariant()); if (tex != null) icon.style.backgroundImage = new StyleBackground(tex);
                var name = new Label(PostureRules.Name(p)) { pickingMode = PickingMode.Ignore }; name.AddToClassList("bh-posture-name");
                var effect = new Label(PostureRules.Effect(p)) { pickingMode = PickingMode.Ignore }; effect.AddToClassList("bh-posture-effect");
                b.Add(icon); b.Add(name); b.Add(effect);
                pop.Add(b);
            }
            // Encostada no cartão: acima dele quando ele está embaixo (PC), abaixo quando está no alto (celular).
            var card = host.WorldToLocal(_unitCard.worldBound);
            float height = host.layout.height;
            pop.style.left = card.xMin;
            if (card.center.y > height * 0.5f) pop.style.bottom = height - card.yMin + 6f;
            else pop.style.top = card.yMax + 6f;
            host.Add(pop);
            _incPopup = pop;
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
            // No tutorial o cartão só aparece quando a lição deixa trocar a postura (o botão dela mora aqui).
            bool tutorial = TutorialHud.Active && (TutorialHud.Actions == null || !TutorialHud.Actions.Contains("posture"));
            bool show = u != null && u.stats != null && !tutorial && _escLevel < 2 && !ended && !covered;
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
            SetCardText(_cardPostureText, $"Postura: {PostureRules.Name(posture)}"); _cardPostureMore.style.display = planning ? DisplayStyle.Flex : DisplayStyle.None; if (planning) FitCardIcon(_cardPostureMore, _cardPosture);
            _cardPosture.SetEnabled(planning);
            var end = planning ? u.ProjectCard() : (hp: u.currentHP, mana: u.currentMana, stamina: u.currentStamina);
            // Planejando, a Vida também desconta os golpes inimigos que você já conhece (estimativa).
            int threat = planning ? EnemyIntel.ExpectedDamage(u, _tlUnits, u.HasPlanningVision && Tuning.Get().visionShowsPlanning) : 0;
            SetCardBar(_cardHp, "Vida", u.currentHP, Mathf.Max(0, end.hp - threat), planning ? u.PlanMaxHP : u.stats.MaxHP, threat > 0 ? $"  (golpes -{threat})" : "");
            SetCardBar(_cardMana, "Mana", u.currentMana, end.mana, planning ? u.PlanMaxMana : u.stats.MaxMana);
            SetCardBar(_cardStamina, "Stamina", u.currentStamina, end.stamina, planning ? u.PlanMaxStamina : u.stats.MaxStamina);
            RefreshCardBuffs(u);
        }

        /// <summary>Efeitos ativos embaixo das barras, com o que resta: "Fúria ×3", "Escudo físico 2 rounds" (UnitBuffs, a mesma lista da placa).</summary>
        private void RefreshCardBuffs(Unit u)
        {
            if (_cardBuffs == null) return;
            UnitBuffs.Collect(u, _cardBuffList);
            string key = ""; foreach (var b in _cardBuffList) key += b.Name + b.Full + "|";
            if (key == _cardBuffKey) return;
            _cardBuffKey = key;
            _cardBuffs.Clear();
            _cardBuffs.style.display = _cardBuffList.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            foreach (var b in _cardBuffList)
            {
                var chip = new VisualElement { pickingMode = PickingMode.Ignore }; chip.AddToClassList("bh-uc-buff");
                chip.style.borderTopColor = chip.style.borderBottomColor = chip.style.borderLeftColor = chip.style.borderRightColor = b.Col;
                chip.style.backgroundColor = Color.Lerp(new Color(0.110f, 0.078f, 0.047f), b.Col, 0.2f);
                var icon = new VisualElement { pickingMode = PickingMode.Ignore }; icon.AddToClassList("bh-uc-bufficon");
                var tex = IconTex(b.Icon); if (tex != null) icon.style.backgroundImage = new StyleBackground(tex);
                var text = new Label(string.IsNullOrEmpty(b.Full) ? b.Name : $"{b.Name} · {b.Full}") { pickingMode = PickingMode.Ignore }; text.AddToClassList("bh-uc-bufftext");
                chip.Add(icon); chip.Add(text); _cardBuffs.Add(chip);
            }
        }
    }
}
