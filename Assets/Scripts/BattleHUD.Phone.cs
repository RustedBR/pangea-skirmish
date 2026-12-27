// BattleHUD — layout de celular em paisagem (redesenho do planejamento, etapa 15).
using PangeaSkirmish.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    public partial class BattleHUD
    {
        /// <summary>Layout de toque ligado: no aparelho (ou ?mobile=1) e com a classe de celular forçada no editor.</summary>
        public static bool Phone => MobileHUD.Active || PangeaScreen.ForceMobileClass;

        /// <summary>Há uma HUD de combate em layout de celular (o MobileHUD leva os botões dele para o topo direito).</summary>
        public static bool PhoneBattle { get; private set; }

        private Button _phoneActions;
        private VisualElement _phoneStatusRow;
        private bool _phoneApplied, _sheetOpen, _dockArmed;

        /// <summary>"× Sair" com uma ação armada: desarma.</summary>
        public System.Action OnPhoneDisarm;
        private bool _dockEnds;   // Muralha com blocos na mão: o botão termina a parede em vez de sair

        private void UpdatePhoneLayout()
        {
            if (Root == null || _dockBox == null) return;
            if (Phone != _phoneApplied) ApplyPhoneLayout(Phone);
            if (!_phoneApplied) return;

            bool planning = DockPlanning;
            if (_sheetOpen && (!planning || _dockArmed || PointerInput.TapThisFrame && !IsPointerOverUI())) SetSheet(false);
            Show(_phoneActions, planning && TutorialHud.ActionBar);
            string text = _dockArmed && _dockEnds ? "✓ Terminar" : _dockArmed ? "× Sair" : _sheetOpen ? "Ações ▾" : "Ações ▴";
            if (_phoneActions.text != text) _phoneActions.text = text;
            _phoneActions.EnableInClassList("bh-phone-actions--armed", _dockArmed);
            // A ficha da unidade controlada some: o cartão compacto já mostra o que importa.
            if (planning && _inspectPanel != null && _inspectedUnit != null && _inspectedUnit == _lastUnit)
                _inspectPanel.style.display = DisplayStyle.None;
            PlacePhoneHint(planning);
        }

        private void ApplyPhoneLayout(bool on)
        {
            _phoneApplied = PhoneBattle = on;
            Root.EnableInClassList("bh-mobile", on);
            if (on) Root.RemoveFromClassList("bh-pc"); else Root.AddToClassList("bh-pc");
            var screen = Root.Q<VisualElement>("root") ?? Root;
            var plate = Root.Q<VisualElement>("topbar");
            if (plate != null)
            {   // HudScale não encolhe no celular (botões de dedo); a placa não é botão e encolhe.
                float k = Mathf.Clamp(on ? Tuning.Get().hudScalePhonePlatePercent : 100, 25, 125) / 100f;
                if (on)
                {
                    plate.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(0));
                    plate.style.scale = new Scale(new Vector3(k, k, 1f));
                }
                else HudScale.Shrink(plate, 50, 0, Tuning.Get().hudScalePlatePercent);
            }
            if (_phoneActions == null)
            {
                _phoneActions = new Button(OnPhoneActions) { name = "dock-phone-actions", focusable = false };
                _phoneActions.AddToClassList("bh-actbtn");
                _phoneActions.AddToClassList("bh-phone-actions");
                _phoneStatusRow = Root.Q<VisualElement>("dock-status-row");
            }
            if (on)
            {
                Root.Q<VisualElement>("dock-main")?.Insert(0, _phoneActions);
                if (_phoneStatusRow != null) { screen.Add(_phoneStatusRow); _phoneStatusRow.AddToClassList("bh-phone-hint"); }
                // Desconfirmar sai da faixa e vai para o topo direito.
                if (_undoConfirmButton != null)
                {
                    bool shown = _undoConfirmButton.style.display == DisplayStyle.Flex;
                    screen.Add(_undoConfirmButton);
                    _undoConfirmButton.AddToClassList("bh-phone-unconfirm");
                    SetUndoConfirmVisible(shown);
                }
            }
            else
            {
                SetSheet(false);
                _phoneActions.RemoveFromHierarchy();
                if (_phoneStatusRow != null)
                {
                    _phoneStatusRow.RemoveFromClassList("bh-phone-hint");
                    _phoneStatusRow.style.top = StyleKeyword.Null; _phoneStatusRow.style.display = StyleKeyword.Null;
                    _dockBox.Insert(0, _phoneStatusRow);
                }
                if (_undoConfirmButton != null)
                {
                    _undoConfirmButton.RemoveFromClassList("bh-phone-unconfirm");
                    _mpWaitingOverlay?.Add(_undoConfirmButton);
                }
            }
            if (_confirmButton != null) _confirmButton.text = on ? "Confirmar" : "Confirmar\n<size=11>Enter</size>";
        }

        /// <summary>A linha de status vira uma pílula logo abaixo da placa do round (e da faixa, se houver).</summary>
        private void PlacePhoneHint(bool planning)
        {
            if (_phoneStatusRow == null || _phoneStatusRow.parent == null) return;
            Show(_phoneStatusRow, planning);
            if (!planning) return;
            float y = 0f;
            var plate = Root.Q<VisualElement>("topbar");
            if (plate != null && plate.resolvedStyle.display == DisplayStyle.Flex) y = plate.worldBound.yMax;
            if (_mpWaitingOverlay != null && _mpWaitingOverlay.resolvedStyle.display == DisplayStyle.Flex)
                y = Mathf.Max(y, _mpWaitingOverlay.worldBound.yMax);
            float top = y - _phoneStatusRow.parent.worldBound.yMin + 4f;
            if (!float.IsNaN(top) && Mathf.Abs(_phoneStatusRow.resolvedStyle.top - top) > 0.5f) _phoneStatusRow.style.top = top;
        }

        private void OnPhoneActions()
        {
            AudioManager.I?.Play(AudioManager.I.sfxUIClick);
            if (_dockArmed) { OnPhoneDisarm?.Invoke(); return; }
            CloseIncrementPopup();
            SetSheet(!_sheetOpen);
        }

        private void SetSheet(bool open)
        {
            _sheetOpen = open;
            _dockBox?.EnableInClassList("bh-dock-box--sheet", open);
        }
    }
}
