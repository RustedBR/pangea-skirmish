// BattleHUD — placa do round no topo central e faixa de "plano confirmado" (redesenho, etapa 10).
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    public partial class BattleHUD
    {
        private float _plateSeconds;
        private bool _plateWarn, _platePaused;
        private bool _waitingShown;   // confirmado (ou esperando o posicionamento): a faixa mostra o texto de espera
        private string _planProgress;

        public void SetPhase(string s)
        {
            if (_phaseText != null) _phaseText.text = s;
            // A placa só aparece quando a partida escreve a fase (antes mostrava "Phase/Timer" de exemplo).
            var top = Root?.Q<VisualElement>("topbar");
            if (top != null) top.style.display = string.IsNullOrEmpty(s) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        public void SetTimer(float sec)         { _plateSeconds = sec; RefreshTimer(); }
        /// <summary>Força o vermelho (tempo extra); nos últimos segundos ele liga sozinho.</summary>
        public void SetTimerWarning(bool warn)  { _plateWarn = warn; RefreshTimer(); }
        /// <summary>O relógio está parado enquanto o jogador monta a jogada.</summary>
        public void SetTimerPaused(bool paused) { _platePaused = paused; RefreshTimer(); }
        public void HideTimer()                 { if (_timerText != null) _timerText.text = ""; }
        public void SetTimerVisible(bool v)     { if (_timerText != null) _timerText.style.display = v ? DisplayStyle.Flex : DisplayStyle.None; }

        private void RefreshTimer()
        {
            if (_timerText == null) return;
            var T = Tuning.Get();
            int left = Mathf.CeilToInt(Mathf.Max(0f, _plateSeconds));
            _timerText.text = _platePaused ? $"{left} s · pausado" : $"{left} s";
            _timerText.style.color = _plateWarn || left <= T.timerWarningSeconds ? T.timerWarningColor : T.timerNormalColor;
        }

        // ── FAIXA SOB A PLACA ──
        public void ShowWaitingForPlacement()
        {
            _waitingShown = true;
            RefreshStrip();
        }

        public void SetWaitingText(string s) { if (_mpWaitingText != null) _mpWaitingText.text = s; }

        /// <summary>Botão de desfazer a confirmação dentro da faixa (só entre rounds, em MP).</summary>
        public void SetUndoConfirmVisible(bool v) { if (_undoConfirmButton != null) _undoConfirmButton.style.display = v ? DisplayStyle.Flex : DisplayStyle.None; }

        public void HideWaitingForPlacement()
        {
            _waitingShown = false;
            SetUndoConfirmVisible(false);
            RefreshStrip();
        }

        /// <summary>Planejando em MP: quem ainda não confirmou.</summary>
        public void SetPlanProgress(string text)
        {
            if (_planProgress == text) return;
            _planProgress = text;
            RefreshStrip();
        }

        private void RefreshStrip()
        {
            if (_mpWaitingOverlay == null) return;
            bool progress = !_waitingShown && !string.IsNullOrEmpty(_planProgress);
            if (progress) SetWaitingText(_planProgress);
            _mpWaitingOverlay.style.display = _waitingShown || progress ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
