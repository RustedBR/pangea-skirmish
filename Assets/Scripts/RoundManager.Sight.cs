using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Leva ao campo o que a Visão arcana mostra (2026-12-27): no planejamento, o rascunho de cada um; no round, a próxima ação de cada um. Só lê o jogo e
    /// só mostra o que a barra de ticks já podia mostrar a este jogador: quem não tem a visão não vê fantasma nenhum.
    /// </summary>
    public partial class RoundManager
    {
        private const float SightEvery = 0.35f;
        private readonly Dictionary<Unit, (int key, float at)> _sightSeen = new Dictionary<Unit, (int, float)>(); private readonly List<Unit> _sightNow = new List<Unit>();

        private void OnEnable() => GridManager.OnViewOrientationChanged += OnSightTurned;
        private void OnSightTurned(int _) => RedrawSight();
        /// <summary>Tudo mudou de lugar na tela (a vista girou, ou chegou o estado do anfitrião): apaga e refaz, um plano por quadro.</summary>
        private void RedrawSight() { _sightSeen.Clear(); if (PlanGhosts.Any) PlanGhosts.I.Wipe(); }

        private void LateUpdate() => UpdateSight();

        private void UpdateSight()
        {
            if (_hud == null || _units == null || _grid == null) return; bool plan = _phase == RoundPhase.Planning, act = _phase == RoundPhase.Resolving || _phase == RoundPhase.ActionMovement || _phase == RoundPhase.ActionAttack; Unit viewer = null;
            if (plan || act) foreach (var u in _units) if (u != null && !u.IsDead && _hud.IsMine(u) && (plan ? u.HasPlanningVision && Tuning.Get().visionShowsPlanning : u.foresightRounds > 0 && Tuning.Get().visionRevealsAllQueues)) { viewer = u; break; }   // as mesmas opções da sala que valem para a barra de ticks
            if (viewer == null) { if (_sightSeen.Count > 0) { _sightSeen.Clear(); if (PlanGhosts.Any) PlanGhosts.I.Clear(); } return; }
            var g = PlanGhosts.I; g.Viewer = viewer; g.Attach(_hud.FieldMarksHost, _cam); _sightNow.Clear();
            foreach (var u in _units) if (u != null && !u.IsDead && !_hud.IsMine(u) && u.Model3D != null && (!plan || _hud.DraftOf(u) != null || GhostSteps.Head(u, out _, out _) != null)) _sightNow.Add(u);
            int max = Mathf.Max(1, Tuning.Get().visionMaxRows); if (_sightNow.Count > max) { _sightNow.Sort((a, b) => Near(viewer, a).CompareTo(Near(viewer, b))); _sightNow.RemoveRange(max, _sightNow.Count - max); }
            foreach (var u in _units) if (u != null && _sightSeen.ContainsKey(u) && !_sightNow.Contains(u)) { _sightSeen.Remove(u); g.Hide(u); }
            foreach (var u in _sightNow)
            {
                var d = plan ? _hud.DraftOf(u) : null; bool first = !_sightSeen.TryGetValue(u, out var seen); int key = !plan ? NextKey(u) : d != null ? unchecked(d.RoundNum * 7919 + d.Rev * 2 + (d.Locked ? 1 : 0)) : GhostSteps.QueueKey(u);
                if (!first && (seen.key == key || (plan && d != null && !d.Locked && Time.unscaledTime - seen.at < SightEvery))) continue; _sightSeen[u] = (key, Time.unscaledTime);
                if (!plan) g.ShowNext(u, _units); else if (d != null) g.Show(u, d, _units); else g.ShowQueue(u, _units); break;   // um plano por quadro: montar as cópias custa
            }
        }
        private static int Near(Unit a, Unit b) => GridManager.FootprintGap(a.anchor, a.stats.Footprint, b.anchor, b.stats.Footprint) * 1000 + (int)(UnitRegistry.GetId(b) % 1000);
        /// <summary>Barato, a cada quadro: muda quando a próxima ação muda, quando alguém para em outro lugar ou quando uma parede sobe ou cai. O PlanGhosts só refaz o desenho se a conta der outra coisa.</summary>
        private int NextKey(Unit u)
        {
            var q = GhostSteps.Head(u, out _, out _); if (q == null) return 1; int h = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(q);
            unchecked { h = h * 31 + SpellResolver.WallBlocks.Count; h = h * 31 + (u.curveReady ? 1 : 0); foreach (var o in _units) if (o != null && !o.IsDead) { var at = GhostSteps.Settled(o); h = h * 31 + at.x; h = h * 31 + at.y; } } return h;
        }
    }
}
