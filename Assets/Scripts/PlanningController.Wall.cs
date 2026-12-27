// PlanningController — mira da Muralha (2026-12-26): formatos, e empurrar ou explodir uma parede sua.
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Muralha armada. No chão, R troca o formato: linha (começo e fim), anel (um clique; em cima de um corpo, fecha em volta dele) e pilares (um
    /// clique por bloco). Com o cursor numa parede sua, R troca entre empurrar (clique na parede, depois no lado) e explodir. O bloco que não vai
    /// subir aparece em vermelho com o porquê. As contas são as da regra (<see cref="WallPlan"/> e SpellResolver.Walls).
    /// </summary>
    public partial class PlanningController
    {
        private WallAct _wallForm = WallAct.Line;
        private bool _wallBurst, _overOwnWall;
        private readonly List<Vector2Int> _wallPieces = new List<Vector2Int>();   // linha: o começo; pilares: os já postos
        private int _wallPick;                                                    // parede escolhida para empurrar (falta o lado)

        /// <summary>Há algo montado que um Esc ainda não deve jogar fora?</summary>
        private bool WallPending => _wallPieces.Count > 0 || _wallPick != 0;
        private bool AimingWall => _mode == PlanMode.SpellTilePicking && _pendingSpell != null && _pendingSpell.effect == SpellEffect.Barrier;

        private void ResetWallAim() { _wallPieces.Clear(); _wallPick = 0; _overOwnWall = false; }

        /// <summary>O bloco nasce com o cursor no meio dele.</summary>
        private static Vector2Int WallCorner(Vector2Int cell) => cell - new Vector2Int(SpellResolver.WallSize / 2, SpellResolver.WallSize / 2);

        /// <summary>R, chip da doca ou botão do toque: troca o formato, ou empurrar por explodir quando a mira está numa parede sua.</summary>
        private void NextWallMode()
        {
            if (_wallPick != 0 || _overOwnWall) { _wallBurst = !_wallBurst; _wallPick = 0; }
            else { _wallForm = (WallAct)(((int)_wallForm + 1) % 3); _wallPieces.Clear(); }
            ClearPreview(); RefreshDock();
        }

        /// <summary>Texto do chip: o que está armado e o que R faz.</summary>
        private string WallModeText() => _wallPick != 0 || _overOwnWall
            ? (_wallBurst ? "Parede sua: explodir · trocar (R)" : "Parede sua: empurrar · trocar (R)")
            : $"Muralha em {WallPlan.FormName((int)_wallForm)} · trocar (R)";

        private string WallStatus(int step)
        {
            if (_wallPick != 0) return $"Empurrar a Muralha (passo {step}): clique no lado para onde ela vai.";
            if (_overOwnWall) return _wallBurst ? $"Explodir a Muralha (passo {step}): clique nela." : $"Empurrar a Muralha (passo {step}): clique nela e depois no lado.";
            switch (_wallForm)
            {
                case WallAct.Ring:    return $"Muralha em anel (passo {step}): clique num corpo ou num ponto.";
                case WallAct.Pillars: return TouchAim ? $"Muralha em pilares (passo {step}): um clique por bloco. Terminar fecha a parede." : $"Muralha em pilares (passo {step}): um clique por bloco. Enter ou Esc termina.";
                default:              return _wallPieces.Count > 0 ? $"Muralha em linha (passo {step}): clique onde ela termina. {(TouchAim ? "Terminar" : "Esc")} deixa um bloco só." : $"Muralha em linha (passo {step}): clique onde ela começa.";
            }
        }

        private void UpdateWallAim()
        {
            var s = _pendingSpell; bool was = _overOwnWall;
            if (AimOverUI()) { if (!WallPending) ClearPreview(); return; }
            var cell = AimCell(); var body = _wallForm == WallAct.Ring && _wallPick == 0 ? RingBody(cell) : null; if (body != null && _grid.WallUnder(WallBody(body), body.stats.Footprint) > 0) body = null;   // anel: o corpo sob o cursor vem antes da parede atrás dele
            var own = body == null && _wallPieces.Count == 0 && _wallPick == 0 ? OwnWallAt(cell) : null; _overOwnWall = own != null;
            if (was != _overOwnWall) RefreshDock();
            if (_wallPick != 0) AimWallPush(cell);
            else if (own != null) AimWallReuse(own);
            else if (!cell.HasValue) { if (!WallPending) ClearPreview(); }
            else if (_wallForm == WallAct.Ring) AimWallRing(s, cell.Value, RingBody(cell));
            else AimWallBlocks(s, WallCorner(cell.Value));
        }

        /// <summary>A parede sua sob o cursor. Na beirada, onde nenhum bloco novo caberia, vale a que está a até 2 células.</summary>
        private SpellResolver.WallBlockData OwnWallAt(Vector2Int? cell)
        {
            if (!cell.HasValue) return null; SpellResolver.WallBlockData Mine(SpellResolver.WallBlockData b) => b != null && SpellResolver.OwnsWall(_controlled, b) ? b : null;
            // O clique é na parede que está na tela; a fila pode já ter mudado ela de lugar (ou vai explodi-la: aí AimWallReuse diz que ela já caiu).
            if (_grid.StandingWallAt(cell.Value) is SpellResolver.WallBlockData seen) { var now = SpellResolver.WallsOf(_grid, seen.wallId); return Mine(now.Count > 0 ? now[0] : seen); }
            if (_grid.WallAt(cell.Value) is SpellResolver.WallBlockData hit) return Mine(hit);
            if (!_grid.AnyWall) return null;
            if (_grid.CanRaiseWall(WallCorner(cell.Value))) return null;
            for (int r = 1; r <= 2; r++) for (int dx = -r; dx <= r; dx++) for (int dy = -r; dy <= r; dy++)
                if (_grid.WallAt(cell.Value + new Vector2Int(dx, dy)) is SpellResolver.WallBlockData near && SpellResolver.OwnsWall(_controlled, near)) return near;
            return null;
        }

        // ------------------------------------------------------------------ erguer

        /// <summary>Linha e pilares: os blocos já escolhidos mais o do cursor.</summary>
        private void AimWallBlocks(SpellDef s, Vector2Int corner)
        {
            int max = SpellResolver.WallPieces(_controlled, s); bool line = _wallForm == WallAct.Line, started = _wallPieces.Count > 0;
            List<Vector2Int> want; int drop = line ? -1 : _wallPieces.FindIndex(p => GridManager.FootprintsOverlap(p, SpellResolver.WallSize, corner, SpellResolver.WallSize));
            if (line) want = started ? WallPlan.Line(_wallPieces[0], corner, max) : new List<Vector2Int> { corner };
            else { want = new List<Vector2Int>(_wallPieces); if (drop < 0 && want.Count < max) want.Add(corner); }
            var up = ValidWall(s, want, _wallForm, corner, max);
            bool fits = line ? up.Count > 0 : drop >= 0 || up.Contains(corner);
            string label = drop >= 0 ? "Clique tira este bloco" : null;
            DrawWall(s, want, up, _wallForm, max, label, null);
            if (!AimClicked) return;
            if (!fits)
            {
                _hud.ShowPlanNote(GridManager.FootprintGap(_controlled.plannedAnchor, _controlled.stats.Footprint, corner, SpellResolver.WallSize) > SpellResolver.Reach(_controlled, s)
                    ? $"{s.displayName}: fora do alcance ({SpellResolver.Reach(_controlled, s)} células a partir de onde você vai estar)." : $"{s.displayName}: aqui não há lugar para um bloco 4×4.");
                return;
            }
            if (line && !started) { _wallPieces.Add(corner); CancelPending(); RefreshDock(); return; }
            if (line) { _wallPieces.Clear(); _wallPieces.AddRange(want); FinishWall(); return; }
            if (drop >= 0) _wallPieces.RemoveAt(drop); else _wallPieces.Add(corner);
            CancelPending(); if (_wallPieces.Count >= max) FinishWall(); else RefreshDock();
        }

        /// <summary>Anel: em cima de um corpo ele fecha em volta e segue o corpo até a magia sair; no chão, fica no ponto.</summary>
        private void AimWallRing(SpellDef s, Vector2Int cell, Unit body)
        {
            var center = body != null ? WallPlan.RingCenter(WallBody(body), body.stats.Footprint) : WallCorner(cell);
            int max = SpellResolver.WallPieces(_controlled, s); var want = WallPlan.Ring(center); var up = ValidWall(s, want, WallAct.Ring, center, max);
            string about = body == null ? null : body.stats.Footprint > SpellResolver.WallSize ? (body == _controlled ? "você é grande demais para o anel: sai para o lado" : $"{body.unitName} é grande demais para prender") : body == _controlled ? "fecha em volta de você" : $"fecha em volta de {body.unitName}";
            DrawWall(s, want, up, WallAct.Ring, max, null, about);
            if (!AimClicked) return;
            if (up.Count == 0) { _hud.ShowPlanNote($"{s.displayName}: fora do alcance ou sem lugar para o anel."); return; }
            CommitWall(s, WallAct.Ring, center, null, body);
        }

        /// <summary>Corpo sob o cursor, de qualquer time: o modelo na tela ou, sem ele, o chão embaixo do corpo.</summary>
        private Unit RingBody(Vector2Int? cell)
        {
            var u = TouchAim ? _pendingBody : _cam != null && PointerInput.Available ? Unit.PickAtWorld(_cam, PointerInput.Position) : null; if (u != null && !u.IsDead) return u;
            if (cell.HasValue) foreach (var o in _allUnits) if (o != null && !o.IsDead && GridManager.InFootprint(WallBody(o), o.stats.Footprint, cell.Value)) return o;
            return null;
        }

        /// <summary>× no toque: some a prévia tocada e fica só o que já está escolhido.</summary>
        private void ShowWallInHand()
        {
            ClearPreview(); if (_wallPick != 0) { var at = SpellResolver.CellsAt(SpellResolver.WallsOf(_grid, _wallPick)); SpellColors(_pendingSpell, out var f, out var e); f.a = 0.45f; _overlay.AddCells(OverlayLayer.Preview, SpellResolver.CellsOfPieces(at), f, e); return; }
            int max = SpellResolver.WallPieces(_controlled, _pendingSpell); DrawWall(_pendingSpell, _wallPieces, ValidWall(_pendingSpell, _wallPieces, _wallForm, _wallPieces[0], max), _wallForm, max, null, null);
        }

        private Vector2Int WallBody(Unit u) => u == _controlled ? u.plannedAnchor : u.anchor;

        private List<Vector2Int> ValidWall(SpellDef s, List<Vector2Int> want, WallAct act, Vector2Int target, int max) =>
            WallPlan.Valid(want, (int)act, target, _controlled.plannedAnchor, _controlled.stats.Footprint, SpellResolver.Reach(_controlled, s), max, p => _grid.CanRaiseWall(p));

        /// <summary>Blocos que sobem na cor da Terra, os pulados em vermelho, e a etiqueta com quantos são, a vida e quem está no lugar.</summary>
        private void DrawWall(SpellDef s, List<Vector2Int> want, List<Vector2Int> up, WallAct act, int max, string say, string about)
        {
            var T = Tuning.Get(); SpellColors(s, out var fill, out var edge); fill.a = 0.45f; var bad = want.FindAll(p => !up.Contains(p)); var no = T.planInvalidColor; no.a = 0.35f;
            _overlay.Clear(OverlayLayer.Preview);
            if (bad.Count > 0) _overlay.AddCells(OverlayLayer.Preview, SpellResolver.CellsOfPieces(bad).FindAll(IsAimableCell), no, T.planInvalidColor, true);
            if (up.Count > 0) _overlay.AddCells(OverlayLayer.Preview, SpellResolver.CellsOfPieces(up), fill, edge);
            if (Marks == null || want.Count == 0) return; Marks.HideLine();
            int hp = WallPlan.BlockHp(SpellResolver.WallHp(_controlled, s), (int)act, max); string text = say;
            if (text == null && up.Count == 0) text = "Fora do alcance ou sem lugar para o bloco";
            if (text == null)
            {
                text = act == WallAct.Ring ? $"Anel: {up.Count} blocos de {hp} de vida" : $"{up.Count} de {max} blocos, {hp} de vida cada"; if (about != null) text += " · " + about;
                var out1 = new List<string>(); var on = new List<string>(); var off = new List<string>(); var seats = new List<(Vector2Int a, int fp)>(); var who = new List<Unit>();
                foreach (var u in _allUnits) if (u != null && !u.IsDead && WallPlan.Touches(up, WallBody(u), u.stats.Footprint)) who.Add(u);
                who.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));   // a mesma ordem da regra: o de número menor fica com o lugar
                foreach (var u in who)
                {
                    string name = u == _controlled ? "você" : u.unitName; int n = u.stats.Footprint; if (u.IsHostileTo(_controlled)) { out1.Add(name); continue; }
                    var seat = WallPlan.Seat(WallBody(u), n, up, a => !seats.Exists(q => GridManager.FootprintsOverlap(a, n, q.a, q.fp))); if (seat.HasValue) { seats.Add((seat.Value, n)); on.Add(name); } else off.Add(name);
                }
                if (out1.Count > 0) text += $" · empurra {Names(out1)} (−{SpellResolver.WallCrush(_controlled)})"; if (on.Count > 0) text += $" · em cima: {Names(on)}"; if (off.Count > 0) text += $" · para o lado: {Names(off)}";
                if (bad.Count > 0) text += $" · {bad.Count} sem lugar";
            }
            var at = want[want.Count - 1]; if (act == WallAct.Ring) at = want[0] + new Vector2Int(SpellResolver.WallSize, SpellResolver.WallSize);
            Marks.ShowTag(at, SpellResolver.WallSize, text, up.Count == 0 ? PlanFieldMarks.TagKind.Bad : bad.Count > 0 ? PlanFieldMarks.TagKind.Warn : PlanFieldMarks.TagKind.Ok);
        }

        private static string Names(List<string> l) => l.Count <= 2 ? string.Join(" e ", l) : $"{l[0]}, {l[1]} e mais {l.Count - 2}";

        // ------------------------------------------------------------------ usar de novo

        private PlannedSpell ReusePlan(SpellResolver.WallBlockData own, WallAct act, int dir) =>
            new PlannedSpell { SpellId = _pendingSpell.id, TargetTile = own.Cell, WallAct = (int)act, WallId = own.wallId, WallDir = dir };

        private void AimWallReuse(SpellResolver.WallBlockData own)
        {
            var ps = ReusePlan(own, _wallBurst ? WallAct.Burst : WallAct.Push, 0); var bs = SpellResolver.ReusedWall(_controlled, ps, ps.Def, _grid, out string why, _controlled.plannedAnchor);
            var T = Tuning.Get(); SpellColors(_pendingSpell, out var fill, out var edge); fill.a = 0.45f; _overlay.Clear(OverlayLayer.Preview); Marks?.HideLine();
            if (bs.Count == 0)
            {
                _overlay.AddCells(OverlayLayer.Preview, SpellResolver.CellsOfPieces(SpellResolver.CellsAt(SpellResolver.WallsOf(_grid, own.wallId))), new Color(T.planInvalidColor.r, T.planInvalidColor.g, T.planInvalidColor.b, 0.35f), T.planInvalidColor, true);
                Marks?.ShowTag(own.Cell, SpellResolver.WallSize, Cap(why), PlanFieldMarks.TagKind.Bad); if (AimClicked) _hud.ShowPlanNote($"{Cap(why)}."); return;
            }
            var blocks = SpellResolver.CellsAt(bs);
            if (!_wallBurst)
            {
                _overlay.AddCells(OverlayLayer.Preview, SpellResolver.CellsOfPieces(blocks), fill, edge);
                Marks?.ShowTag(own.Cell, SpellResolver.WallSize, $"Empurrar esta parede ({own.hp} de {own.hpMax} de vida)", PlanFieldMarks.TagKind.Ok);
                if (AimClicked) { _wallPick = own.wallId; CancelPending(); RefreshDock(); } return;
            }
            var hit = SpellResolver.BurstTargets(_controlled, blocks, _allUnits).ConvertAll(u => u.unitName);
            _overlay.AddCells(OverlayLayer.Preview, SpellResolver.WallCells(_controlled, ps).FindAll(IsAimableCell), T.planShapeWarnColor, edge); 
            Marks?.ShowTag(own.Cell, SpellResolver.WallSize, hit.Count > 0 ? $"Explodir: −{SpellResolver.WallCrush(_controlled)} em {Names(hit)}" : "Explodir: ninguém encostado nela", hit.Count > 0 ? PlanFieldMarks.TagKind.Ok : PlanFieldMarks.TagKind.Warn);
            if (AimClicked) CommitWall(ps.Def, WallAct.Burst, own.Cell, null, null, own.wallId);
        }

        /// <summary>Parede já escolhida: o cursor diz o lado (o eixo mais longo a partir do meio dela).</summary>
        private void AimWallPush(Vector2Int? cell)
        {
            var bs = SpellResolver.WallsOf(_grid, _wallPick); if (bs.Count == 0) { _wallPick = 0; ClearPreview(); RefreshDock(); return; }
            if (!cell.HasValue) return;
            var at = SpellResolver.CellsAt(bs); int n2 = at.Count * 2, cx = 0, cy = 0; foreach (var p in at) { cx += p.x * 2 + SpellResolver.WallSize; cy += p.y * 2 + SpellResolver.WallSize; }
            int dx = (cell.Value.x * 2 + 1) * at.Count - cx, dy = (cell.Value.y * 2 + 1) * at.Count - cy, dir = Mathf.Abs(dx) >= Mathf.Abs(dy) ? (dx >= 0 ? 0 : 1) : (dy >= 0 ? 2 : 3);
            var side = WallPlan.Dir(dir); int n = WallPlan.Slide(at, side, (p, q) => _grid.CanShiftWall(p, q, _wallPick)); var final = at.ConvertAll(p => p + side * Mathf.Max(1, n));
            var T = Tuning.Get(); SpellColors(_pendingSpell, out var fill, out var edge); fill.a = 0.45f; bool ok = n > 0; var no = T.planInvalidColor; no.a = 0.35f;
            _overlay.Clear(OverlayLayer.Preview); _overlay.AddCells(OverlayLayer.Preview, SpellResolver.CellsOfPieces(at), Color.clear, edge, true);
            _overlay.AddCells(OverlayLayer.Preview, SpellResolver.CellsOfPieces(final).FindAll(IsAimableCell), ok ? fill : no, ok ? edge : T.planInvalidColor);
            string text = "Algo segura a parede deste lado";
            if (ok)
            {
                text = $"Empurrar {n} célula{(n == 1 ? "" : "s")}"; var on = new List<string>(); var drag = new List<string>();
                foreach (var u in _allUnits)
                {
                    if (u == null || u.IsDead) continue; var a = WallBody(u); int fp = u.stats.Footprint; string name = u == _controlled ? "você" : u.unitName;
                    if (WallPlan.Touches(at, a, fp)) on.Add(name); else if (WallPlan.Touches(final, a, fp)) drag.Add(u.IsHostileTo(_controlled) ? $"{name} (−{SpellResolver.WallCrush(_controlled)})" : name);
                }
                if (on.Count > 0) text += $" · leva {Names(on)}"; if (drag.Count > 0) text += $" · arrasta {Names(drag)}";
            }
            if (Marks != null) { Marks.ShowLine(at[0], at[0] + side * Mathf.Max(1, n), SpellResolver.WallSize, ok ? edge : T.planInvalidColor); Marks.ShowTag(final[0], SpellResolver.WallSize, text, ok ? PlanFieldMarks.TagKind.Ok : PlanFieldMarks.TagKind.Bad); }
            if (!AimClicked) return;
            if (!ok) { _hud.ShowPlanNote($"{text}."); return; }
            CommitWall(SpellCatalog.Get(_pendingSpell.id), WallAct.Push, bs[0].Cell, null, null, _wallPick, dir);
        }

        private static string Cap(string t) => string.IsNullOrEmpty(t) ? "" : char.ToUpperInvariant(t[0]) + t.Substring(1);

        // ------------------------------------------------------------------ pôr na fila

        private void CommitWall(SpellDef s, WallAct act, Vector2Int target, List<Vector2Int> pieces, Unit body = null, int wallId = 0, int dir = 0)
        {
            ClearPreview(); ResetWallAim(); _pendingSpell = null; _hasPending = false;
            if (!_controlled.CanFitSpell(s, out string no)) { _hud.ShowPlanNote($"{s.displayName}: {no}."); SetMode(PlanMode.Idle); return; }
            AppendSpell(s, body, target, pieces, null, (int)act, wallId, dir);   // empurrar e explodir vêm sem incrementos: o preço é sempre o de erguer
            SetMode(PlanMode.Idle);
        }

        private bool _finishingWall;
        /// <summary>Confirmar o round ou desarmar com a parede pela metade: o que já foi posto entra no plano.</summary>
        private void FlushPendingWall() { if (!_finishingWall && _wallPieces.Count > 0 && _pendingSpell != null) FinishWall(); }

        private void FinishWall()
        {
            if (_finishingWall || _pendingSpell == null || _wallPieces.Count == 0) return;
            _finishingWall = true;
            try { var list = new List<Vector2Int>(_wallPieces); CommitWall(_pendingSpell, _wallForm, list[0], list); }
            finally { _finishingWall = false; }
        }
    }
}
