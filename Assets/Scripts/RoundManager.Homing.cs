using System.Collections;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Teleguiado na tela (2026-12-25, Marcus: "um zoom na flecha que iria errar e voa para o alvo correto"). A flecha sai para o lugar errado
    /// — a árvore no caminho, ou de onde o alvo fugiu —, o tempo desacelera, a câmera cola nela, ela faz a curva e acerta. Só desenho e
    /// tempo: quem decide o golpe continua sendo o AttackResolver. Tiro teleguiado com o caminho livre e o alvo parado sai como um tiro comum.
    /// </summary>
    public partial class RoundManager
    {
        /// <summary>Segundos reais do voo em destaque.</summary>
        private const float HomingSeconds = 1.3f;
        private Transform _homingArrow;

        /// <summary>Este tiro usa o Teleguiado contra uma unidade? (arma à distância, com a carga pronta)</summary>
        private bool IsHoming(Unit u, PlannedAttack atk) =>
            u.curveReady && u.Model3D != null && !CanCounterWith(u) && !ArmyScenario.Running && atk.Mode == AttackMode.Unit && atk.TargetUnit != null && !atk.TargetUnit.IsDead;

        /// <summary>Começa o tiro. Se ele ia errar, a flecha é desenhada fazendo a curva.</summary>
        private void StartHoming(Unit u, PlannedAttack atk, bool incr, Unit target, Vector2Int before)
        {
            _homingArrow = null;
            var (stop, curved) = AttackResolver.ShotStop(u, atk, _units);
            float sc = u.Model3D.ProjectileScale; var up = Vector3.up * 0.5f * sc;
            bool moved = target.anchor != before;
            if ((stop.HasValue && curved) || moved)
            {
                var wrong = (stop.HasValue ? _grid.AnchorToWorldCenter(stop.Value, 1) : _grid.AnchorToWorldCenter(before, target.stats.Footprint)) + up;
                u.Model3D.ShotOverride = (from, seconds) =>
                {
                    var (turn, via) = HomingWay(_grid, from, wrong, target.transform.position + up, stop);
                    _homingArrow = ActionFx.Homing("Arrow", from, turn, via, () => (target != null ? target.transform.position : wrong) + up, seconds, ElementInfo.Color(SpellElement.Air), sc);
                    DashFx.Runner.Escort(_homingArrow, sc, 0.95f);
                };
            }
            BattleLabel.CreateAttack(_cam, u.HeadWorld, u.unitName);
            ActionFx.MarkAttack(_grid, u, atk);
            StartCoroutine(u.PlayAttackAnim(stop.HasValue ? _grid.AnchorToWorldCenter(stop.Value, 1) : AttackAimPos(u, atk), incr));
        }

        /// <summary>Por onde a flecha vira: um pouco antes de bater, e pelo lado do obstáculo em que há menos volta até o alvo.</summary>
        public static (Vector3 turn, Vector3 via) HomingWay(GridManager grid, Vector3 from, Vector3 wrong, Vector3 to, Vector2Int? stop)
        {
            var dir = wrong - from; dir.y = 0f; float far = dir.magnitude; dir = far > 0.01f ? dir / far : Vector3.forward;
            var side = Vector3.Cross(Vector3.up, dir);
            if (!stop.HasValue)
            {
                if (Vector3.Dot(side, to - wrong) < 0f) side = -side;
                return (wrong - dir * Mathf.Min(0.5f, far * 0.4f), (wrong + to) * 0.5f + side * 1.5f);
            }
            var center = wrong + dir * 2f; float half = 2f; var p = grid.PropAt(stop.Value.x, stop.Value.y);
            if (p != null)
            {
                var s = p.Size; var a = grid.AnchorToWorldCenter(new Vector2Int(p.x, p.y), 1); var b = grid.AnchorToWorldCenter(new Vector2Int(p.x + s.x - 1, p.y + s.y - 1), 1);
                center = (a + b) * 0.5f; center.y = wrong.y; half = (b - a).magnitude * 0.5f + 0.7f;
            }
            if (Vector3.Dot(side, wrong - center) < 0f) side = -side;   // o tiro já passava mais por este lado
            return (wrong - dir * Mathf.Min(half + 1f, far * 0.4f), center + side * (half + 1f));
        }

        /// <summary>Espera o impacto; quando a flecha sai, desacelera e a câmera vai com ela.</summary>
        private IEnumerator WatchHoming(Unit u, Unit target, float swingAt, float impactAt)
        {
            float prev = Time.timeScale; bool slow = false;
            while (Time.time - swingAt < impactAt)
            {
                if (!slow && !_together && _homingArrow != null)
                {
                    slow = true;
                    BattleFeedback.Status(u, "Teleguiado!", ElementInfo.Color(SpellElement.Air));
                    ZoomOn(_homingArrow);
                    Time.timeScale = SlowFor(impactAt - (Time.time - swingAt), prev);
                }
                yield return null;
            }
            if (!slow) yield break;
            Time.timeScale = prev;
            _homingArrow = null;
            yield return ActionCam(u, target, true, wait: false);
        }

        /// <summary>Magia teleguiada contornando a cobertura: câmera e câmera lenta com ela até a chegada, quando o dano entra.</summary>
        private IEnumerator WatchHomingSpell(Unit u, Unit target, DashFx.Cast cast = null)
        {
            var spell = ActionFx.CurvingSpell; if (spell == null) yield break;
            BattleFeedback.Status(u, "Teleguiado!", ElementInfo.Color(SpellElement.Air));
            float prev = Time.timeScale, end = Time.time + ActionFx.CurveSpellSeconds;
            if (!_together) { ZoomOn(spell); Time.timeScale = SlowFor(ActionFx.CurveSpellSeconds, prev); }
            while (Time.time < end && (cast == null || !cast.Landed)) yield return null;
            if (_together) yield break;
            Time.timeScale = prev;
            yield return ActionCam(u, target, true, wait: false);
        }

        /// <summary>O segundo tiro do Teleguiado: sai de onde errou, sobe, dá a volta e desce no lugar escolhido. O dano entra na chegada.</summary>
        private IEnumerator FlyBack(Unit u, string model, Vector2Int missed, Vector2Int aim, Color glow)
        {
            float sc = u.Model3D != null ? u.Model3D.ProjectileScale : 1f; var up = Vector3.up * 0.5f * sc; const float seconds = 0.25f;
            Vector3 from = _grid.AnchorToWorldCenter(missed, 1) + up, to = _grid.AnchorToWorldCenter(aim, 1) + up, body = u.transform.position + up;
            var on = from - body; on.y = 0f; on = on.sqrMagnitude > 0.01f ? on.normalized : Vector3.forward;   // ainda segue um pouco para onde ia
            var turn = from + on * 2f + Vector3.up * sc; var via = (turn + to) * 0.5f + Vector3.up * 1.6f * sc;
            BattleFeedback.Status(u, "Teleguiado!", glow);
            var arrow = ActionFx.Homing(model, from, turn, via, () => to, seconds, glow, sc);
            if (arrow == null) yield break;
            float prev = Time.timeScale, end = Time.time + seconds;
            if (!_together) { ZoomOn(arrow); Time.timeScale = SlowFor(seconds, prev); }
            while (Time.time < end) yield return null;
            if (!_together) Time.timeScale = prev;
        }

        private void ZoomOn(Transform arrow)
        {
            var T = Tuning.Get();
            if (_camCtrl == null || !T.actionCamEnabled || _camCtrl.Mode == CameraMode.Manual) return;
            _camActor = null;
            _camCtrl.ActionFollow(arrow, null, T.actionCamSize * 0.75f, true, T.actionCamYaw * _camYawFlip);
        }

        /// <summary>Escala de tempo para <paramref name="left"/> segundos de jogo durarem HomingSeconds na tela.</summary>
        public static float SlowFor(float left, float current) => Mathf.Min(current, Mathf.Clamp(left / HomingSeconds, 0.06f, 1f));
    }
}
