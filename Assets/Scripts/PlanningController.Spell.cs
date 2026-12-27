// PlanningController — mira das magias (2026-12-26): o mesmo padrão de Andar e Atacar.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PangeaSkirmish
{
    /// <summary>
    /// Magia armada, no padrão das outras ações (pedido do Marcus): área de alcance com contorno na cor do elemento, pegada de cada alvo (cheia no
    /// alcance, tracejada fora), e sob o cursor a linha até o ponto, as células de verdade e a etiqueta com quem ela pega. Âmbar = sai, mas com aviso;
    /// vermelho = não pode. A conta é a mesma dos passos na fila (<see cref="PlanSimulator.SpellAim"/>).
    /// </summary>
    public partial class PlanningController
    {
        /// <summary>Preenchimento e contorno na cor do elemento, claros o bastante para ler no chão escuro.</summary>
        private static void SpellColors(SpellDef s, out Color fill, out Color edge)
        {
            var c = ElementInfo.Color(s != null ? s.PrimaryElement : SpellElement.Magic);
            fill = c; fill.a = 0.16f; edge = Color.Lerp(c, Color.white, 0.45f); edge.a = 1f;
        }

        /// <summary>Células de árvore, rocha e crista que a magia armada alcança.</summary>
        private readonly HashSet<Vector2Int> _spellObjects = new HashSet<Vector2Int>();

        /// <summary>Área de alcance (os pontos que a magia pode mirar, objetos inclusive) e a pegada de cada alvo.</summary>
        private void ShowSpellZone(SpellDef s, Vector2Int from, int fp)
        {
            _grid.ClearHighlight(); SpellColors(s, out var fill, out var edge);
            var cells = new HashSet<Vector2Int>(); var half = s.effect == SpellEffect.Barrier ? new Vector2Int(SpellResolver.WallSize / 2, SpellResolver.WallSize / 2) : new Vector2Int(fp / 2, fp / 2);
            foreach (var a in _attackable) { var c = a + half; if (_grid.IsAnchorInBounds(c, 1)) cells.Add(c); }
            foreach (var o in _spellObjects)   // o objeto e a beirada dele, onde um corpo não cabe: ali a mira vai para ele (SpellObjectAt)
            {
                cells.Add(o); int r = fp / 2;
                for (int dx = -r; dx <= r; dx++) for (int dy = -r; dy <= r; dy++) { var c = o + new Vector2Int(dx, dy); if (_grid.IsAnchorInBounds(c, 1) && !GridManager.FootprintsOverlap(from, fp, c, 1)) cells.Add(c); }
            }
            _overlay.SetRegion(OverlayLayer.Zone, cells, fill, edge);
            _overlay.Clear(OverlayLayer.Targets);
            if (s.effect == SpellEffect.Barrier)
            {   // paredes suas ao alcance: dá para empurrar ou explodir
                var mine = new Color(edge.r, edge.g, edge.b, 0.28f); int reach = SpellResolver.Reach(_controlled, SpellCatalog.Get(s.id)); var done = new HashSet<int>();
                foreach (var b in SpellResolver.WallBlocks) if (b.grid == _grid && SpellResolver.OwnsWall(_controlled, b) && !done.Contains(b.wallId) && GridManager.FootprintGap(from, fp, b.Cell, SpellResolver.WallSize) <= reach)
                { done.Add(b.wallId); _overlay.AddCells(OverlayLayer.Targets, SpellResolver.CellsOfPieces(SpellResolver.CellsAt(SpellResolver.WallsOf(_grid, b.wallId))), mine, Color.white); }
                return;
            }
            var T = Tuning.Get(); bool heals = s.effect == SpellEffect.Heal; var inside = edge; inside.a = 0.40f;
            foreach (var u in _allUnits)
            {
                if (u == null || u.IsDead || u == _controlled || u.IsHostileTo(_controlled) == heals) continue;
                bool ok = SpellGap(from, fp, u) <= SpellReachTo(s, from, fp, u);
                _overlay.AddFootprint(OverlayLayer.Targets, u.anchor, u.stats.Footprint, ok ? inside : T.planTargetOutColor, ok ? Color.white : T.planWarnColor, !ok);
            }
        }

        private static int SpellGap(Vector2Int from, int fp, Unit u) => GridManager.FootprintGap(from, fp, u.anchor, u.stats.Footprint);
        private int SpellReachTo(SpellDef s, Vector2Int from, int fp, Unit u) =>
            SpellResolver.Reach(_controlled, s) + (s.range > 0 ? HighGround.Steps(_grid, from, fp, AttackShape.Center(u.anchor, u.stats.Footprint)) : 0);

        /// <summary>Alvo sob o cursor: qualquer parte do corpo vale. A cura mira o seu time; as outras, o inimigo.</summary>
        private Unit SpellTarget(SpellDef s)
        {
            if (s.effect != SpellEffect.Heal) return AimUnit();
            if (TouchAim || _cam == null || !PointerInput.Available) return null;
            var u = Unit.PickAtWorld(_cam, PointerInput.Position);
            return u != null && !u.IsDead && !u.IsHostileTo(_controlled) ? u : null;
        }

        private void UpdateSpellPreview()
        {
            var s = _pendingSpell; if (s == null) return;
            if (AimOverUI()) { HoverTarget(null); ShowSpellIdle(s); return; }
            var from = _controlled.plannedAnchor; int fp = _controlled.stats.Footprint;
            var over = SpellTarget(s); if (over != null && over.IsDead) over = null;
            HoverTarget(over != null && over != _controlled && over.IsHostileTo(_controlled) ? over : null);
            var spot = over == null ? AimCell() : null;
            var tile = over != null ? over.anchor : AimAnchor();
            if (spot.HasValue && SpellObjectAt(spot.Value, tile, fp) is Vector2Int obj) { AimSpellAtObject(s, obj, from, fp); return; }
            if (!tile.HasValue) { ShowSpellIdle(s); return; }
            if (over == null && !_attackable.Contains(tile.Value))
            {   // fora da área: mesma recusa do golpe
                ShowOutOfSpellReach(tile.Value + new Vector2Int(fp / 2, fp / 2), 1);
                if (AimClicked) _hud.ShowPlanNote($"{s.displayName}: fora do alcance ({SpellResolver.Reach(_controlled, s)} células a partir de onde você vai estar). Esc cancela.");
                return;
            }

            var bodies = PlanPreview.Bodies(_allUnits, _controlled, out int me); int locked = -1;
            if (over == null)   // o chão embaixo de alguém trava nele, como CommitSpellTile
                foreach (var u in _allUnits) if (u != null && !u.IsDead && u != _controlled && GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, tile.Value, fp)) { over = u; break; }
            if (over != null) { int i = 0; foreach (var u in _allUnits) { if (u == null || u.IsDead) continue; if (u == over) { locked = i; break; } i++; } }
            var p = PlanSimulator.SpellAim(s, _controlled, from, tile.Value, locked, bodies, me, CurveFreeAim());
            DrawSpellShape(s, p, from, fp);

            if (!AimClicked) return;
            CommitSpellTile(tile.Value, over);
            var keys = Keyboard.current;
            if (over != null && keys != null && keys.shiftKey.isPressed)   // Shift enche a fila, como em Atacar
                while (_controlled.CanFitSpell(s, out _)) AppendSpell(s, over, tile.Value);
            if (!p.Good) _hud.ShowPlanNote($"Posto na fila, mas atenção: {char.ToLowerInvariant(p.Label[0])}{p.Label.Substring(1)}.");
        }

        /// <summary>
        /// O objeto sob o cursor. As raízes e a copa desenham além das células do tronco: na beirada, onde a magia não teria chão para mirar
        /// (nenhum corpo cabe), vale a célula de objeto mais perto, a até meio corpo. Com chão livre embaixo, o cursor é do chão.
        /// </summary>
        private Vector2Int? SpellObjectAt(Vector2Int spot, Vector2Int? ground, int fp)
        {
            if (_grid.IsCellDrawn(spot) && (_grid.IsBlockedCell(spot) || _grid.WallAt(spot) != null)) return spot;
            if (ground.HasValue && _attackable.Contains(ground.Value)) return null;
            Vector2Int? best = null; int near = int.MaxValue;
            foreach (var o in _spellObjects)
            {
                var d = o - spot; if (Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)) > fp / 2) continue;
                int n = (d.x * d.x + d.y * d.y) * 10000 + o.x * 100 + o.y; if (n < near) { near = n; best = o; }
            }
            return best;
        }

        /// <summary>Cursor num objeto (2026-12-26): a magia bate nele, na face virada para cá. Sem corpo por baixo, não trava em ninguém.</summary>
        private void AimSpellAtObject(SpellDef s, Vector2Int cell, Vector2Int from, int fp)
        {
            string why = !_grid.TryBlockAt(cell, out _) ? "Esse obstáculo não cai" : !SpellResolver.CanAimObject(s) ? $"{s.displayName} não mira objetos" : null;
            if (why != null)
            {
                ClearPreview(); AddPreviewFoot(cell, 1, Tuning.Get().planInvalidColor, 0.5f); Marks?.ShowTag(cell, 1, why, PlanFieldMarks.TagKind.Bad);
                if (AimClicked) _hud.ShowPlanNote($"{why}. Esc cancela.");
                return;
            }
            if (!_spellObjects.Contains(cell))
            {
                ShowOutOfSpellReach(cell, 1);
                if (AimClicked) _hud.ShowPlanNote($"{s.displayName}: fora do alcance ({SpellResolver.Reach(_controlled, s)} células a partir de onde você vai estar). Esc cancela.");
                return;
            }
            var tile = cell - new Vector2Int(fp / 2, fp / 2);   // SpellResolver.AimCenter soma meio corpo
            var p = PlanSimulator.SpellAim(s, _controlled, from, tile, -1, PlanPreview.Bodies(_allUnits, _controlled, out int me), me, false);
            DrawSpellShape(s, p, from, fp);
            if (!AimClicked) return;
            AppendSpell(s, null, tile);
            var keys = Keyboard.current;
            if (keys != null && keys.shiftKey.isPressed) while (_controlled.CanFitSpell(s, out _)) AppendSpell(s, null, tile);
            _pendingSpell = null; SetMode(PlanMode.Idle);
            if (!p.Good) _hud.ShowPlanNote($"Posto na fila, mas atenção: {char.ToLowerInvariant(p.Label[0])}{p.Label.Substring(1)}.");
        }

        /// <summary>As células que a magia pega (cor do elemento; âmbar com aviso), a linha até lá e a etiqueta.</summary>
        private void DrawSpellShape(SpellDef s, SpellPreview p, Vector2Int from, int fp)
        {
            var T = Tuning.Get(); SpellColors(s, out var fill, out var edge); fill.a = 0.50f;
            if (!p.Good) { fill = T.planShapeWarnColor; edge = T.planWarnColor; }
            Vector2Int min = p.Aim, max = p.Aim; var cells = new List<Vector2Int>();
            foreach (var c in p.Cells) { if (!IsAimableCell(c)) continue; cells.Add(c); min = Vector2Int.Min(min, c); max = Vector2Int.Max(max, c); }
            _overlay.Clear(OverlayLayer.Preview); _overlay.AddCells(OverlayLayer.Preview, cells, fill, edge, !p.Good);
            if (Marks == null) return;
            Marks.ShowLine(from, p.Aim - new Vector2Int(fp / 2, fp / 2), fp, edge);
            int size = Mathf.Max(max.x - min.x, max.y - min.y) + 1;
            Marks.ShowTag(new Vector2Int((min.x + max.x + 1 - size) / 2, (min.y + max.y + 1 - size) / 2), size, p.Label, p.Good ? PlanFieldMarks.TagKind.Ok : PlanFieldMarks.TagKind.Warn);
        }

        /// <summary>Ponto fora da área: célula vermelha e o porquê.</summary>
        private void ShowOutOfSpellReach(Vector2Int? cell, int size)
        {
            ClearPreview(); if (!cell.HasValue || !IsAimableCell(cell.Value)) return;
            int fp = _controlled.stats.Footprint, reach = SpellResolver.Reach(_controlled, _pendingSpell);
            AddPreviewFoot(cell.Value, size, Tuning.Get().planInvalidColor, 0.5f);
            Marks?.ShowTag(cell.Value, size, $"Fora do alcance da magia ({GridManager.FootprintGap(_controlled.plannedAnchor, fp, cell.Value, size)} de {reach})", PlanFieldMarks.TagKind.Bad);
        }

        /// <summary>Cursor fora do campo: só a etiqueta de alcance no alvo mais perto.</summary>
        private void ShowSpellIdle(SpellDef s)
        {
            ClearPreview(); var from = _controlled.plannedAnchor; int fp = _controlled.stats.Footprint; Unit near = null; int best = int.MaxValue; bool heals = s.effect == SpellEffect.Heal;
            foreach (var u in _allUnits)
            {
                if (u == null || u.IsDead || u == _controlled || u.IsHostileTo(_controlled) == heals) continue;
                int g = SpellGap(from, fp, u); if (g < best) { best = g; near = u; }
            }
            if (near == null) return; int reach = SpellReachTo(s, from, fp, near);
            Marks?.ShowTag(near.anchor, near.stats.Footprint, PlanPreview.SpellRangeLabel(best, reach), best <= reach ? PlanFieldMarks.TagKind.Ok : PlanFieldMarks.TagKind.Warn);
        }
    }
}
