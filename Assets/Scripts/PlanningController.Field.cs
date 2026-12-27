using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// A fila planejada desenhada no campo (redesenho 2026-12-13, etapa 5): pegadas das paradas (tracejadas no
    /// meio, sólida no fim), caminho com setas, formas dos golpes, chip numerado de cada passo e a silhueta só na
    /// parada final. Tudo sai do PlanSimulator, então qualquer mudança no plano chama RedrawPlan.
    /// </summary>
    public partial class PlanningController
    {
        private GameObject _finalGhost;
        private List<PlanStep> _planSteps = new List<PlanStep>();
        private int _barHover = -1;     // bloco da barra sob o ponteiro
        private int _highlight = -1;    // passo aceso (bloco e chip)

        /// <summary>Os passos como estão desenhados agora (verificação e barra).</summary>
        public IReadOnlyList<PlanStep> PlanSteps => _planSteps;

        /// <summary>Redesenha o plano e sincroniza o que depende dele (marcas de alvo, orçamento, barra, rascunho).</summary>
        private void RedrawPlan()
        {
            if (_controlled == null) return;
            ClearPlanDrawing();
            PlanSimulator.Settle(_controlled, _allUnits);   // onde o Dash e o Passo do vento param com a fila de agora: o resto do plano parte dali
            _controlled.RefreshSqueeze();   // o custo dos vãos precisa estar em dia antes de PlanSimulator ler
            _planSteps = PlanSimulator.Run(_controlled, _allUnits, CanWalk);

            foreach (var u in _allUnits) if (u != null) u.SetAttackMarked(false);
            foreach (var a in _controlled.actionSequence)
            {
                if (a.Type != ActionType.Attack || a.Index >= _controlled.plannedAttacks.Count) continue;
                var target = _controlled.plannedAttacks[a.Index].TargetUnit;
                if (target != null) target.SetAttackMarked(true);
            }

            int lastMove = -1;
            foreach (var s in _planSteps) if (s.Moves || s.Pos != s.At) lastMove = s.Index;   // a própria Muralha também leva você
            DrawPlanGround(lastMove);
            DrawPlanMarks();
            DrawFinalGhost(lastMove);

            _controlled.RecomputeTickBudget();
            SyncButtonStates();
            if (_hud != null)
            {
                _hud.UpdateAPDisplay(_controlled);
                var seq = _controlled.actionSequence;
                if (seq.Count == 0) _hud.HideActionSequence();
                else _hud.SetActionSequence(seq.ConvertAll(a => a.Type), seq, _planSteps.ConvertAll(s => s.Warning),
                                             _planSteps.ConvertAll(s => s.Blocked));
            }
            // 2026-12-06: rascunho do plano para quem tem Visão arcana (só MP; hash + limite no DraftStream).
            if (_active) DraftStream.NotifyLocalPlanChanged(_controlled);
        }

        private bool CanWalk(Vector2Int from, Vector2Int to, int step) =>
            _grid.GetReachableAnchorDistances(from, step, _controlled.stats.Footprint,
                                              BlockerUnits(_controlled)).ContainsKey(to);

        private void DrawPlanGround(int lastMove)
        {
            if (_overlay == null) return;
            var T = Tuning.Get();
            int fp = _controlled.stats.Footprint;
            var hits = new HashSet<Vector2Int>();
            var doubts = new HashSet<Vector2Int>();
            foreach (var s in _planSteps)
            {
                if (s.Moves)
                {
                    bool final = s.Index == lastMove;
                    var fill = T.moveFillColor;
                    if (!final) fill.a *= 0.5f;
                    _overlay.AddFootprint(OverlayLayer.Plan, s.Pos, fp, fill, s.Warn ? T.planWarnColor : T.planMoveEdgeColor, !final);
                    if (s.Pushes != null) { var air = ElementInfo.Color(s.Spell.PrimaryElement); air.a = 0.9f; foreach (var m in s.Pushes) DrawPush(OverlayLayer.Plan, m, air); }   // Onda do Passo do vento, como a Rajada
                    if (s.Gaps > 0 && fp >= 2)
                    {   // trecho espremido da andada, tracejado
                        var route = s.Route ?? WalkRoute.Preview(_controlled, s.At, s.Pos, _allUnits, _grid, _controlled.PlannedMoveStep(s.Index, s.At));
                        var sq = T.planSqueezeColor; var sqFill = sq; sqFill.a = 0.16f; var tight = _grid.SqueezedOn(s.At, fp);
                        if (route != null)
                            foreach (var c in route) if (tight(c) && _grid.SqueezedBody(c, fp, out var sb)) _overlay.AddFootprint(OverlayLayer.Plan, sb, fp - 1, sqFill, sq, true);
                    }
                }
                else if (s.Cells == null) continue;
                else if (s.Type == ActionType.Attack)
                {
                    foreach (var c in s.Cells)
                        if (IsAimableCell(c)) (s.Warn ? doubts : hits).Add(c);
                }
                else if (s.Spell != null)
                {   // magia de alvo ou área: as células que a resolução vai usar, na cor do elemento
                    var fill = ElementInfo.Color(s.Spell.PrimaryElement);
                    var edge = fill;
                    fill.a = 0.35f; edge.a = 0.9f;
                    if (s.Warn) { fill = T.planShapeWarnColor; fill.a *= 0.75f; edge = T.planWarnColor; }   // âmbar tracejado, como o golpe com aviso
                    _overlay.AddCells(OverlayLayer.Plan, s.Cells.FindAll(c => IsAimableCell(c)), fill, edge, s.Warn);
                    if (s.Pushes != null) foreach (var m in s.Pushes) DrawPush(OverlayLayer.Plan, m, edge);
                }
            }

            var good = T.planShapeGoodColor; good.a *= 0.6f;
            var warn = T.planShapeWarnColor; warn.a *= 0.75f;
            if (hits.Count > 0) _overlay.AddCells(OverlayLayer.Plan, hits, good, T.planAttackEdgeColor);
            if (doubts.Count > 0) _overlay.AddCells(OverlayLayer.Plan, doubts, warn, T.planWarnColor, true);
        }

        private void DrawPlanMarks()
        {
            var marks = Marks;
            if (marks == null) return;
            var T = Tuning.Get();
            int fp = _controlled.stats.Footprint;
            var path = new List<Vector2Int> { _controlled.PlanStartAnchor };
            var chips = new List<PlanFieldMarks.Chip>(); var stops = new HashSet<int>();
            foreach (var s in _planSteps)
            {
                if (s.Moves)
                {   // o caminho que o corpo vai fazer, com seta só nas paradas (2026-12-25)
                    var way = s.Type == ActionType.Move ? s.Route ?? WalkRoute.Preview(_controlled, s.At, s.Pos, _allUnits, _grid, _controlled.PlannedMoveStep(s.Index, s.At)) : null;
                    if (way != null) for (int i = 0; i < way.Count - 1; i++) path.Add(way[i]);
                    path.Add(s.Pos); stops.Add(path.Count - 1);
                }
                else if (s.Pos != s.At) { path.Add(s.Pos); stops.Add(path.Count - 1); }   // levado pela própria Muralha
                chips.Add(new PlanFieldMarks.Chip
                {
                    Anchor = s.HasAim ? s.Aim : s.Pos,
                    Size = s.HasAim ? 1 : fp,
                    Text = (s.Index + 1).ToString() + (s.Gaps > 0 ? "+" + s.Gaps : ""),
                    Color = s.Warn ? T.planChipWarnColor : ChipColor(s)
                });
            }
            marks.SetPath(path, fp, T.planMoveEdgeColor, stops);
            marks.SetChips(chips, T.planChipSizePct);
        }

        private static Color ChipColor(PlanStep s)
        {
            var T = Tuning.Get();
            switch (s.Type)
            {
                case ActionType.Move:        return T.seqChipMoveColor;
                case ActionType.Attack:      return T.seqChipAttackColor;
                case ActionType.Concentrate: return T.seqChipConcentrateColor;
                case ActionType.Breathe:     return T.planChipBreatheColor;
                case ActionType.UseItem:     return T.planChipPotionColor;
                case ActionType.Spell:       return s.Spell != null ? Color.Lerp(ElementInfo.Color(s.Spell.PrimaryElement), Color.black, 0.3f) : T.seqChipMoveColor;
                default:                     return new Color(0.42f, 0.40f, 0.36f);   // Esperar
            }
        }

        /// <summary>Silhueta 3D só na parada final, virada para o que o plano faz por último.</summary>
        private void DrawFinalGhost(int lastMove)
        {
            if (lastMove < 0 || _controlled.Model3D == null || _grid == null) return;
            var T = Tuning.Get();
            int fp = _controlled.stats.Footprint;
            var move = _planSteps[lastMove];
            var pos = _grid.AnchorToWorldCenter(move.Pos, fp);
            var dir = pos - _grid.AnchorToWorldCenter(move.At, fp);
            for (int i = lastMove + 1; i < _planSteps.Count; i++)
                if (_planSteps[i].HasAim) dir = _grid.AnchorToWorldCenter(_planSteps[i].Aim, 1) - pos;
            dir.y = 0f;
            float yaw = dir.sqrMagnitude > 1e-4f ? Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg : 135f;

            _finalGhost = new GameObject("ModelGhost");
            var root = _finalGhost.transform;
            root.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            root.localScale = Vector3.one * _controlled.Model3D.ModelScale;
            World3D.SpawnGhost(_controlled.Model3D.ModelName, root, T.playerTeamColor, T.ghostAlphaFinal);
        }

        /// <summary>Ponteiro num bloco da barra ou num chip do campo: acende os dois e o desenho do passo.</summary>
        private void UpdateStepHover()
        {
            // A fileira é refeita com frequência e o PointerLeave se perde: fora da HUD não há bloco sob o ponteiro.
            if (!PointerOverUI()) _barHover = -1;
            int step = _barHover;
            if (step < 0 && _marks != null && !PointerOverUI()) step = _marks.ChipAt(PointerInput.Position);
            if (step != _highlight) HighlightStep(step);
        }

        /// <summary>Acende o passo <paramref name="i"/> (−1 = nenhum) sem redesenhar o plano.</summary>
        public void HighlightStep(int i)
        {
            _highlight = i >= 0 && i < _planSteps.Count ? i : -1;
            if (_marks != null) _marks.SetHighlight(_highlight);
            if (_hud != null) _hud.HighlightPlanStep(_highlight);
            if (_overlay == null) return;
            _overlay.Clear(OverlayLayer.Highlight);
            if (_highlight < 0) return;
            var s = _planSteps[_highlight];
            var fill = new Color(1f, 1f, 1f, 0.28f);
            if (s.Cells != null) _overlay.AddCells(OverlayLayer.Highlight, s.Cells.FindAll(c => IsAimableCell(c)), fill, Color.white);
            else _overlay.AddFootprint(OverlayLayer.Highlight, s.Pos, _controlled.stats.Footprint, fill, Color.white);
        }

        private void ClearPlanDrawing()
        {
            _barHover = -1;
            HighlightStep(-1);
            if (_finalGhost != null) Destroy(_finalGhost);
            _finalGhost = null;
            _planSteps.Clear();
            if (_overlay != null) _overlay.Clear(OverlayLayer.Plan);
            if (_marks != null) _marks.ClearPlan();
        }

        /// <summary>Fim do planejamento: some tudo o que é do plano e da mira.</summary>
        private void ClearProjection()
        {
            ClearPlanDrawing();
            ClearPreview();
        }
    }
}
