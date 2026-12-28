using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Magia na exploração (2026-12-28, Marcus: "devem ser lançadas do mesmo jeito do modo de combate"): a mesma gaveta de elementos e incrementos, a
    /// mesma área de alcance, a mesma prévia e as mesmas recusas do planejamento. A diferença é só o fim: a magia não entra num plano de round, vai
    /// para a fila da exploração (RoundManager.Explore).
    /// </summary>
    public partial class PlanningController
    {
        private System.Action<PlannedSpell> _exploreCast;
        private System.Func<SpellDef, string> _exploreRefuse;
        private Vector2Int _exploreFrom; private int _exploreFrame = -1;

        /// <summary>Uma magia da exploração está com a mira armada.</summary>
        public bool ExploreAiming => _exploreCast != null && _mode == PlanMode.SpellTilePicking && _pendingSpell != null;
        /// <summary>Gaveta aberta ou mira armada.</summary>
        public bool ExploreCasting => _exploreCast != null && (ExploreAiming || _hud.SpellDrawerOpen);
        /// <summary>O clique deste quadro foi da mira: não pode virar uma andada.</summary>
        public bool ExploreTookClick => ExploreAiming || _exploreFrame == Time.frameCount;
        public string ExploreSpellName => _pendingSpell?.displayName;

        /// <summary>Botão Magia da barra da exploração: abre ou fecha a gaveta. <paramref name="refuse"/> diz por que uma magia não vale ali (null = vale).</summary>
        public void ToggleExploreSpell(Unit u, System.Action<PlannedSpell> cast, System.Func<SpellDef, string> refuse)
        {
            bool drawer = _hud.SpellDrawerOpen; EndExploreSpell();   // com a mira armada, desarma e reabre a gaveta, como no combate
            if (drawer) return;
            _controlled = u; _exploreCast = cast; _exploreRefuse = refuse;
            ExploreFrom();
            _hud.OnSpellCast = ExplorePick;
            _hud.OpenSpellsFor(u);
        }

        public void EndExploreSpell()
        {
            if (_exploreCast == null) return;
            _pendingSpell = null; SetMode(PlanMode.Idle); _hud.CloseSpellDrawer(); _hud.SetTouchBar(null, false);
            _exploreCast = null; ArmedForTouch = false; ClearOverlay();
        }

        /// <summary>As contas da gaveta e da mira partem de onde o corpo está agora, com a Mana e a Stamina de agora.</summary>
        private void ExploreFrom()
        {
            _controlled.ResetPlan(); _controlled.remainingAP = Tuning.Get().maxQueueTicks;
            _controlled.plannedAnchor = _exploreFrom = _controlled.anchor;
        }

        private void ExplorePick(string spellId, int flags)
        {
            var s = SpellCatalog.Get(spellId); if (s == null || _controlled == null || _exploreCast == null) return;
            s = SpellBoosts.Apply(s, flags);
            string why = _exploreRefuse?.Invoke(s);
            if (why != null || !_controlled.CanFitSpell(s, out why)) { _hud.ShowPlanNote($"{s.displayName}: {why}"); _exploreCast = null; return; }
            if (!PlacementSync.ExploreSpellAimed(s)) { AppendSpell(s, null, _controlled.anchor); return; }
            _pendingSpell = s; EnterSpellTilePicking(s);
        }

        /// <summary>A mira do planejamento escolheu o alvo: em vez de entrar no plano, a magia sai para a fila da exploração.</summary>
        private void ExploreCommit(PlannedSpell ps)
        {
            var cast = _exploreCast; _exploreCast = null; _exploreFrame = Time.frameCount;
            _controlled.remainingAP = 0;   // Shift enche a fila do round; aqui é uma por vez
            _hud.SetTouchBar(null, false); ArmedForTouch = false;
            cast?.Invoke(ps);
        }

        private void ExploreAimStep()
        {
            ArmedForTouch = true;
            if (_controlled == null || _controlled.IsDead) { EndExploreSpell(); return; }
            if (!PointerInput.Available || SandboxLauncher.MenuOpen) return;
            if (PointerInput.BackThisFrame || PointerInput.RightClickThisFrame && !PointerOverUI()) { BackHandledFrame = _exploreFrame = Time.frameCount; EndExploreSpell(); return; }
            if (_controlled.anchor != _exploreFrom) { ExploreFrom(); RefreshSpellZone(); }   // dá para mirar andando: a área acompanha
            UpdateTouchAim();
            if (MovesCaster(_pendingSpell)) UpdateMoveSpellPreview(); else UpdateSpellPreview();
            _placeRequested = false;
        }
    }
}
