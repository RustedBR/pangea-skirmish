using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    /// <summary>
    /// Marcas do planejamento que ficam por cima do campo (redesenho 2026-12-13, spec §2): a linha tracejada
    /// da posição atual até a prévia, a etiqueta curta na frente da pegada, o caminho com setas dos passos já
    /// na fila e o chip numerado de cada um. Camada UI Toolkit que não recebe
    /// ponteiro; reprojeta a cada quadro, então acompanha câmera, zoom e giro da vista.
    /// </summary>
    public class PlanFieldMarks : MonoBehaviour
    {
        public enum TagKind { Ok, Bad, Warn }

        private const float DashPx = 9f, GapPx = 7f, LinePx = 3f, TagGapPx = 6f;

        /// <summary>Chip de um passo: na frente da pegada Size×Size que está em Anchor (Size 1 = uma célula).</summary>
        public struct Chip
        {
            public Vector2Int Anchor;
            public int Size;
            public string Text;
            public Color Color;
        }

        private const float ArrowPx = 11f, ArrowAt = 0.55f;

        private VisualElement _layer, _lines, _chipBox;
        private readonly List<Vector2Int> _path = new List<Vector2Int>();
        private int _pathFp = 1;
        private Color _pathColor;
        private readonly List<Chip> _chips = new List<Chip>();
        private readonly List<Label> _chipLabels = new List<Label>();
        private readonly List<Vector2> _chipSpots = new List<Vector2>();
        private float _chipPct = 3f, _chipSide;
        private readonly List<Vector2> _chipCenters = new List<Vector2>();
        private int _lit = -1;
        private Label _tag;
        private Camera _cam;
        private GridManager _grid;

        private bool _hasLine;
        private readonly List<Vector2Int> _route = new List<Vector2Int>(); private readonly HashSet<int> _stops = new HashSet<int>();
        private Vector2Int _lineFrom, _lineTo, _tagAnchor;
        private bool _hasTag;
        private int _fp = 1, _tagFp = 1;   // a linha mede o corpo de quem age; a etiqueta, a forma que ela descreve (na magia são diferentes)
        private Color _lineColor;

        /// <summary>Texto da etiqueta na tela agora (null sem etiqueta) — verificação.</summary>
        public string TagText => _hasTag ? _tag.text : null;

        /// <summary>Quantos chips de passo estão na tela — verificação.</summary>
        public int ChipCount => _chips.Count;

        public static PlanFieldMarks Create(GameObject owner, VisualElement hudRoot, Camera cam, GridManager grid)
        {
            var m = owner.GetComponent<PlanFieldMarks>();
            if (m == null) m = owner.AddComponent<PlanFieldMarks>();
            m.Init(hudRoot, cam, grid);
            return m;
        }

        private void Init(VisualElement hudRoot, Camera cam, GridManager grid)
        {
            _cam = cam;
            _grid = grid;
            if (_layer != null && _layer.parent == hudRoot) return;
            _layer?.RemoveFromHierarchy();

            _layer = new VisualElement { name = "plan-field-marks", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("pf-layer");
            _lines = new VisualElement { pickingMode = PickingMode.Ignore };
            _lines.AddToClassList("pf-layer");
            _lines.generateVisualContent += DrawLine;
            _tag = new Label { pickingMode = PickingMode.Ignore };
            _tag.AddToClassList("pf-tag");
            _chipBox = new VisualElement { pickingMode = PickingMode.Ignore };
            _chipBox.AddToClassList("pf-layer");
            _chipLabels.Clear();
            _layer.Add(_lines);
            _layer.Add(_chipBox);
            _layer.Add(_tag);

            hudRoot.Add(_layer);
            // Embaixo dos painéis da HUD, mas por cima das placas das unidades: a etiqueta tem de ser lida.
            var plates = hudRoot.Q("unit-plates");
            if (plates != null) _layer.PlaceInFront(plates); else _layer.SendToBack();
            Hide();
        }

        /// <summary>Linha tracejada de um corpo <paramref name="fp"/> em <paramref name="from"/> até <paramref name="to"/>, pela <paramref name="route"/> se houver.</summary>
        public void ShowLine(Vector2Int from, Vector2Int to, int fp, Color color, IReadOnlyList<Vector2Int> route = null)
        {
            _route.Clear(); if (route != null && route.Count > 1) { _route.Add(from); _route.AddRange(route); }
            _hasLine = true; _lineFrom = from; _lineTo = to; _fp = fp; _lineColor = color;
        }

        public void HideLine() => _hasLine = false;

        /// <summary>Etiqueta na frente da pegada N×N que está em <paramref name="anchor"/>.</summary>
        public void ShowTag(Vector2Int anchor, int fp, string text, TagKind kind)
        {
            _hasTag = true; _tagAnchor = anchor; _tagFp = fp;
            _tag.text = text;
            _tag.EnableInClassList("pf-tag--ok", kind == TagKind.Ok);
            _tag.EnableInClassList("pf-tag--bad", kind == TagKind.Bad);
            _tag.EnableInClassList("pf-tag--warn", kind == TagKind.Warn);
        }

        /// <summary>Caminho tracejado com setas pelas paradas (anchors de um corpo <paramref name="fp"/>).</summary>
        /// <summary>Acende o chip <paramref name="index"/> (−1 = nenhum).</summary>
        public void SetHighlight(int index) => _lit = index;

        /// <summary>Chip sob o ponto da tela (coordenadas do ponteiro); −1 = nenhum. O chip não recebe ponteiro.</summary>
        public int ChipAt(Vector2 screen)
        {
            if (_chips.Count == 0 || _layer == null || _layer.panel == null) return -1;
            var at = _layer.WorldToLocal(PangeaSkirmish.UI.UIHelper.ScreenToPanel(_layer.panel, screen));
            for (int i = 0; i < _chips.Count && i < _chipCenters.Count; i++)
                if (Vector2.Distance(at, _chipCenters[i]) <= _chipSide * 0.6f) return i;
            return -1;
        }

        public void SetPath(IReadOnlyList<Vector2Int> anchors, int fp, Color color, ICollection<int> stops = null)
        {
            _path.Clear(); _stops.Clear(); if (stops != null) _stops.UnionWith(stops);
            if (anchors != null) _path.AddRange(anchors);
            _pathFp = fp;
            _pathColor = color;
        }

        /// <summary>Um chip por passo da fila; <paramref name="heightPct"/> = altura em % da tela.</summary>
        public void SetChips(IReadOnlyList<Chip> chips, float heightPct)
        {
            _chips.Clear();
            _chipCenters.Clear();
            if (chips != null) _chips.AddRange(chips);
            _chipPct = heightPct;
            while (_chipLabels.Count < _chips.Count)
            {
                var l = new Label { pickingMode = PickingMode.Ignore };
                l.AddToClassList("pf-chip");
                _chipBox.Add(l);
                _chipLabels.Add(l);
            }
            for (int i = 0; i < _chipLabels.Count; i++)
            {
                bool on = i < _chips.Count;
                _chipLabels[i].style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                if (!on) continue;
                _chipLabels[i].text = _chips[i].Text;
                _chipLabels[i].style.backgroundColor = _chips[i].Color;
            }
        }

        /// <summary>Tira o desenho da fila (caminho e chips); a prévia sob o cursor fica.</summary>
        public void ClearPlan()
        {
            SetPath(null, 1, Color.clear);
            SetChips(null, _chipPct);
            _lines?.MarkDirtyRepaint();
        }

        /// <summary>Esconde a prévia sob o cursor (linha e etiqueta).</summary>
        public void Hide()
        {
            _hasLine = _hasTag = false;
            if (_tag != null) _tag.style.display = DisplayStyle.None;
            _lines?.MarkDirtyRepaint();
        }

        private void LateUpdate()
        {
            if (_layer == null || _layer.panel == null || _cam == null || _grid == null) return;
            _lines.MarkDirtyRepaint();
            PlaceChips();

            if (!_hasTag) { _tag.style.display = DisplayStyle.None; return; }

            var at = FrontPoint(_tagAnchor, _tagFp);
            _tag.style.display = DisplayStyle.Flex;
            UI.HudScale.Shrink(_tag, 50, 0);   // cresce para baixo a partir do centro: a conta abaixo continua valendo
            float w = _tag.resolvedStyle.width, h = _tag.resolvedStyle.height;
            float maxX = _layer.resolvedStyle.width, maxY = _layer.resolvedStyle.height;
            if (float.IsNaN(w) || float.IsNaN(maxX)) return;
            _tag.style.left = Mathf.Clamp(at.x - w * 0.5f, 4f, Mathf.Max(4f, maxX - w - 4f));
            _tag.style.top = Mathf.Clamp(at.y + TagGapPx, 4f, Mathf.Max(4f, maxY - h - 4f));
        }

        /// <summary>Ponto da pegada mais baixo na tela (o canto da frente), com o centro dela na horizontal.</summary>
        private Vector2 FrontPoint(Vector2Int anchor, int size)
        {
            float bottom = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                var cell = new Vector2Int(anchor.x + (i == 1 || i == 2 ? size - 1 : 0), anchor.y + (i >= 2 ? size - 1 : 0));
                if (!_grid.IsCellDrawn(cell)) continue;
                var corner = _grid.CellTopCorner(cell, cell.x + (i == 1 || i == 2 ? 1 : 0), cell.y + (i >= 2 ? 1 : 0));
                bottom = Mathf.Max(bottom, ToPanel(corner).y);
            }
            var mid = ToPanel(_grid.AnchorToWorldCenter(anchor, size));
            return new Vector2(mid.x, bottom == float.MinValue ? mid.y : bottom);
        }

        // Chips no mesmo ponto (Concentrar onde a andada parou) se enfileiram para o lado.
        private void PlaceChips()
        {
            if (_chips.Count == 0) return;
            float side = _layer.resolvedStyle.height * _chipPct / 100f * UI.HudScale.Factor;
            if (float.IsNaN(side) || side <= 0f) return;
            _chipSpots.Clear();
            _chipCenters.Clear();
            _chipSide = side;
            for (int i = 0; i < _chips.Count; i++)
            {
                var p = FrontPoint(_chips[i].Anchor, _chips[i].Size);
                int same = 0;
                foreach (var q in _chipSpots) if (Vector2.Distance(p, q) < side * 0.5f) same++;
                _chipSpots.Add(p);
                var l = _chipLabels[i];
                l.style.width = l.style.height = side;
                l.style.borderTopLeftRadius = l.style.borderTopRightRadius =
                    l.style.borderBottomLeftRadius = l.style.borderBottomRightRadius = side * 0.5f;
                l.style.fontSize = side * 0.55f;
                l.style.left = p.x - side * 0.5f + same * side * 1.08f;
                l.style.top = p.y - side * 0.5f;
                _chipCenters.Add(new Vector2(p.x + same * side * 1.08f, p.y));
                float s = i == _lit ? 1.35f : 1f;
                l.style.scale = new Scale(new Vector3(s, s, 1f));
            }
        }

        private Vector2 ToPanel(Vector3 world) =>
            _layer.WorldToLocal(RuntimePanelUtils.CameraTransformWorldToPanel(_layer.panel, world, _cam));

        private void DrawLine(MeshGenerationContext ctx)
        {
            if (_layer.panel == null || _cam == null || _grid == null) return;
            for (int i = 1, a = 0; i < _path.Count; i++)
            {   // casas seguidas na mesma direção viram um traço só; seta só onde o corpo para
                bool stop = _stops.Count == 0 || _stops.Contains(i);
                if (!stop && Goes(_path, i)) continue;
                Segment(ctx.painter2D, _path[a], _path[i], _pathFp, _pathColor, stop); a = i;
            }
            if (_hasLine && _route.Count > 1)
                for (int i = 1, a = 0; i < _route.Count; i++) { if (Goes(_route, i)) continue; Segment(ctx.painter2D, _route[a], _route[i], _fp, _lineColor, false); a = i; }
            else if (_hasLine) Segment(ctx.painter2D, _lineFrom, _lineTo, _fp, _lineColor, false);
        }

        /// <summary>O passo seguinte segue na mesma direção?</summary>
        private static bool Goes(List<Vector2Int> p, int i) => i + 1 < p.Count && p[i + 1] - p[i] == p[i] - p[i - 1];

        private void Segment(Painter2D painter, Vector2Int from, Vector2Int to, int fp, Color color, bool arrow)
        {
            var a = ToPanel(_grid.AnchorToWorldCenter(from, fp));
            var b = ToPanel(_grid.AnchorToWorldCenter(to, fp));
            float len = Vector2.Distance(a, b);
            if (len < 1f) return;
            var dir = (b - a) / len;

            painter.strokeColor = color;
            painter.lineWidth = LinePx;
            painter.lineCap = LineCap.Round;
            painter.BeginPath();
            for (float d = 0f; d < len; d += DashPx + GapPx)
            {
                painter.MoveTo(a + dir * d);
                painter.LineTo(a + dir * Mathf.Min(d + DashPx, len));
            }
            painter.Stroke();
            if (!arrow || len < ArrowPx * 2f) return;

            // Seta passando do meio: o destino fica livre para a pegada e o chip.
            var tip = a + dir * (len * ArrowAt + ArrowPx * 0.5f);
            var back = tip - dir * ArrowPx;
            var side = new Vector2(-dir.y, dir.x) * (ArrowPx * 0.6f);
            painter.fillColor = color;
            painter.BeginPath();
            painter.MoveTo(tip);
            painter.LineTo(back + side);
            painter.LineTo(back - side);
            painter.ClosePath();
            painter.Fill();
        }
    }
}
