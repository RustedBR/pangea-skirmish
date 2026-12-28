// PlanningController — toque: prévia pendente (redesenho do planejamento, etapa 14).
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// No toque, tocar no chão ou num inimigo com uma ação armada cria uma prévia que não expira e não entra na
    /// fila: ela fica presa ao ponto do mapa (a câmera pode andar) até ✓ Pôr, um 2º toque no mesmo ponto ou ×.
    /// Tocar em outro lugar muda a prévia. No mouse nada muda: as miras leem o ponteiro.
    /// </summary>
    public partial class PlanningController
    {
        private bool _hasPending, _placeRequested;
        private Vector3 _pendingWorld;   // ponto do chão tocado
        private Unit _pendingUnit;       // inimigo tocado (o corpo dele, não o chão atrás)
        private Unit _pendingBody;       // qualquer corpo tocado (o anel da Muralha fecha em aliado também)

        public bool HasPendingPreview => _hasPending;

        private static bool TouchAim => PointerInput.IsTouch;

        /// <summary>✓ Pôr: põe a prévia na fila, com as mesmas recusas do clique do mouse.</summary>
        public void Place() { if (_hasPending) _placeRequested = true; }

        /// <summary>× Cancelar: some a prévia; a ação continua armada.</summary>
        public void CancelPending()
        {
            _hasPending = false; _placeRequested = false; _pendingUnit = null; _pendingBody = null;
            if (!WallPending) ClearPreview();
        }

        private void UpdateTouchAim()
        {
            if (!TouchAim || _mode == PlanMode.Idle || !PointerInput.TapThisFrame || PointerOverUI()) return;
            var tap = PointerInput.Position;
            if (_hasPending && _cam != null &&
                Vector2.Distance(tap, _cam.WorldToScreenPoint(_pendingWorld)) <= PointerInput.ConfirmRadius)
            {
                _placeRequested = true;   // 2º toque no mesmo ponto
                return;
            }
            if (_cam == null || !_grid.ScreenToGround(_cam, tap, out var world)) return;
            _pendingWorld = world;
            _pendingUnit = HitUnitWithCollider(); _pendingBody = Unit.PickAtWorld(_cam, tap);
            _hasPending = true;
            _placeRequested = false;
        }

        // O que as miras leem: o ponteiro (mouse) ou a prévia pendente (toque).
        private bool AimOverUI() => !TouchAim && PointerOverUI();
        private bool AimClicked => TouchAim ? _placeRequested : PointerInput.ClickThisFrame && !PointerOverUI();
        private Unit AimUnit() => !TouchAim ? HitUnitWithCollider()
                                  : _hasPending && _pendingUnit != null && !_pendingUnit.IsDead ? _pendingUnit : null;
        private Vector2Int? AimCell() => !TouchAim ? HitCell() : _hasPending ? _grid.WorldToCell(_pendingWorld) : (Vector2Int?)null;
        private Vector2Int? AimAnchor() => !TouchAim ? HitAnchor() : _hasPending ? AnchorAt(_pendingWorld) : (Vector2Int?)null;

        private void RefreshTouchBar()
        {
            bool armed = (_active || ExploreAiming) && _mode != PlanMode.Idle;
            string turn = armed && TouchAim ? TurnText() : null; if (turn != null) turn = "↻ " + turn.Replace(" · girar (R)", "").Replace(" · trocar (R)", "");
            _hud?.SetTouchBar(turn, armed && TouchAim && _hasPending);
        }
    }
}
