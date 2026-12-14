// BattleHUD — doca única do planejamento (redesenho, etapa 7): slots de ação, linha de status e chips.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using PangeaSkirmish.UI;

namespace PangeaSkirmish
{
    public partial class BattleHUD
    {
        private VisualElement _dockBox, _dockActions;
        private Label _dockStatus;
        private Button _chipSwing, _chipEsc;
        private string _planStatus;
        private bool _planStatusWarn;

        /// <summary>Chip "Golpe ↻" clicado (o mesmo que a tecla R).</summary>
        public Action OnSwingToggle;

        private bool DockPlanning => _dockBox != null && _dockBox.ClassListContains("bh-dock-box--planning");
        private bool NoteActive => !string.IsNullOrEmpty(_planNote) && Time.unscaledTime < _planNoteUntil;

        private void BindDock(VisualElement r)
        {
            _dockBox     = r.Q<VisualElement>("dock-box");
            _actionBar   = r.Q<VisualElement>("dock-slots");
            _stanceRow   = r.Q<VisualElement>("dock-stance");
            _dockActions = r.Q<VisualElement>("dock-actions");
            _dockStatus  = r.Q<Label>("dock-status");
            _chipSwing   = r.Q<Button>("dock-chip-swing");
            _chipEsc     = r.Q<Button>("dock-chip-esc");
            _chipSwing?.RegisterCallback<ClickEvent>(_ => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); OnSwingToggle?.Invoke(); });
            _chipEsc?.RegisterCallback<ClickEvent>(_ => { AudioManager.I?.Play(AudioManager.I.sfxUIClick); PointerInput.RequestBack(); });
            UIHelper.PointerOverHud = IsPointerOverUI;   // a câmera não dá zoom nem pan por cima da HUD
            BindUnitCard(r);
            SetDockPlanning(false);
        }

        private void ReleasePointerOverHud()
        {
            if (UIHelper.PointerOverHud == (Func<bool>)IsPointerOverUI) UIHelper.PointerOverHud = null;
        }

        /// <summary>Com o plano aberto a doca ganha moldura, status, slots e botões; fora dele sobra só a fila.</summary>
        private void SetDockPlanning(bool on)
        {
            if (_dockBox == null) return;
            _dockBox.EnableInClassList("bh-window", on);
            _dockBox.EnableInClassList("bh-dock-box--planning", on);
            _dockBox.pickingMode = on ? PickingMode.Position : PickingMode.Ignore;
            _ticksBar?.EnableInClassList("bh-window", !on);
            if (_dockActions != null) _dockActions.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            RefreshHeader();
            RefreshDockStatus();
        }

        /// <summary>Linha 1 da doca: o que está armado e o que o clique no campo faz.</summary>
        public void SetPlanStatus(string text, bool warn = false)
        {
            _planStatus = text; _planStatusWarn = warn;
            RefreshDockStatus();
        }

        private void RefreshDockStatus()
        {
            if (_dockStatus == null) return;
            bool note = NoteActive;
            _dockStatus.text = (note ? _planNote : _planStatus) ?? "";
            _dockStatus.EnableInClassList("bh-dock-status--warn", note || _planStatusWarn);
        }

        /// <summary>Chips da direita: giro do golpe (só com Atacar armado) e "Esc cancela" (algo armado).</summary>
        public void SetDockChips(bool swing, bool vertical, bool esc)
        {
            if (_chipSwing != null)
            {
                _chipSwing.text = vertical ? "Golpe vertical · girar (R)" : "Golpe horizontal · girar (R)";
                _chipSwing.style.display = swing ? DisplayStyle.Flex : DisplayStyle.None;
            }
            if (_chipEsc != null) _chipEsc.style.display = esc ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // ── ARRASTAR UM PASSO PARA OUTRA POSIÇÃO ──
        /// <summary>Soltou um passo em outra posição da fila (índice de origem, índice de destino).</summary>
        public Action<int, int> OnPlanStepMove;
        private int _dragFrom = -1, _dragTo, _dragPointer;
        private Vector2 _dragStart;
        private bool _dragging;
        private Vector2 _dragGrab;              // onde o bloco foi segurado, a partir do canto dele
        private VisualElement _dragGhost, _dragMark;
        private Action _dragClick;
        private const float DragSlop = 8f;   // px de painel: menos que isso é clique

        private void BeginStepDrag(int index, Vector2 at, int pointerId, Action click)
        {
            if (_ticksBar == null) return;
            if (_dragFrom < 0)
            {   // Os ouvintes ficam na barra: os blocos são refeitos, ela não.
                _ticksBar.UnregisterCallback<PointerMoveEvent>(OnStepDragMove);
                _ticksBar.UnregisterCallback<PointerUpEvent>(OnStepDragUp);
                _ticksBar.UnregisterCallback<PointerCaptureOutEvent>(OnStepDragLost);
                _ticksBar.RegisterCallback<PointerMoveEvent>(OnStepDragMove);
                _ticksBar.RegisterCallback<PointerUpEvent>(OnStepDragUp);
                _ticksBar.RegisterCallback<PointerCaptureOutEvent>(OnStepDragLost);
            }
            _dragFrom = _dragTo = index; _dragStart = at; _dragPointer = pointerId; _dragClick = click; _dragging = false;
            _dragGrab = index >= 0 && index < _seqChips.Count && _seqChips[index] != null
                      ? at - _seqChips[index].worldBound.position : Vector2.zero;
            _ticksBar.CapturePointer(pointerId);
        }

        private void OnStepDragMove(PointerMoveEvent ev)
        {
            if (_dragFrom < 0) return;
            if (!_dragging && Vector2.Distance(ev.position, _dragStart) < DragSlop) return;
            DragTo(ev.position);
        }

        /// <summary>Leva a cópia do bloco até o cursor e marca onde ela vai cair.</summary>
        private void DragTo(Vector2 at)
        {
            if (_dragFrom < 0 || _dragFrom >= _seqChips.Count || _seqChips[_dragFrom] == null) return;
            var source = _seqChips[_dragFrom];
            if (!_dragging)
            {
                if (Vector2.Distance(at, _dragStart) < DragSlop) return;
                _dragging = true;
                CancelPendingTip();
                BuildDragGhost(source);
            }
            var host = _dragGhost.parent;
            var local = host.WorldToLocal(at - _dragGrab);
            _dragGhost.style.left = local.x;
            _dragGhost.style.top = local.y - 8f;   // um pouco acima: parece levantado da fila
            _dragTo = StepIndexAt(at.x);
            for (int i = 0; i < _seqChips.Count; i++)
                if (_seqChips[i] != null) _seqChips[i].style.opacity = i == _dragFrom ? 0.25f : 0.82f;

            var target = _seqChips[_dragTo];
            bool show = _dragTo != _dragFrom && target != null;
            _dragMark.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;
            var box = target.worldBound;
            var edge = host.WorldToLocal(new Vector2(_dragTo > _dragFrom ? box.xMax : box.xMin, box.yMin));
            _dragMark.style.left = edge.x - 3f;
            _dragMark.style.top = edge.y - 6f;
            _dragMark.style.height = box.height + 12f;
        }

        private void BuildDragGhost(VisualElement source)
        {
            var host = Root.Q<VisualElement>("root") ?? Root;
            _dragGhost = new VisualElement { name = "drag-ghost", pickingMode = PickingMode.Ignore };
            _dragGhost.AddToClassList("bh-drag-ghost");
            _dragGhost.style.width = source.layout.width;
            _dragGhost.style.height = source.layout.height;
            UI.HudScale.Shrink(_dragGhost, 0, 0);
            _dragGhost.style.backgroundColor = source.style.backgroundColor;
            if (source.userData is (string icon, string caption))
            {
                if (!string.IsNullOrEmpty(icon)) _dragGhost.Add(IconImage(icon, 28));
                var name = new Label(caption) { pickingMode = PickingMode.Ignore };
                name.AddToClassList("bh-seg-name");
                name.style.color = source.style.backgroundColor.value.grayscale > 0.6f ? new Color(0.102f, 0.071f, 0.047f) : Color.white;
                if (source.Q<Label>(className: "bh-seg-name--blocked") != null) name.AddToClassList("bh-seg-name--blocked");
                _dragGhost.Add(name);
            }
            _dragMark = new VisualElement { name = "drag-mark", pickingMode = PickingMode.Ignore };
            _dragMark.AddToClassList("bh-drag-mark");
            host.Add(_dragMark);
            host.Add(_dragGhost);
        }

        /// <summary>Seis pontinhos no canto: este bloco pode ser arrastado.</summary>
        private static VisualElement DragGrip()
        {
            var grip = new VisualElement { name = "step-grip", pickingMode = PickingMode.Ignore };
            grip.AddToClassList("bh-seg-grip");
            for (int i = 0; i < 6; i++)
            {
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("bh-seg-grip-dot");
                grip.Add(dot);
            }
            return grip;
        }

        /// <summary>Segue o cursor mesmo que o painel não mande o movimento (chamado a cada quadro).</summary>
        private void UpdateStepDrag()
        {
            if (_dragFrom < 0 || Root?.panel == null) return;
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.isPressed) return;   // soltar é do PointerUp
            DragTo(UIHelper.ScreenToPanel(Root.panel, mouse.position.ReadValue()));
        }

        private int StepIndexAt(float x)
        {
            for (int i = 0; i < _seqChips.Count; i++)
                if (_seqChips[i] != null && x < _seqChips[i].worldBound.xMax) return i;
            return _seqChips.Count - 1;
        }

        private void OnStepDragUp(PointerUpEvent ev)
        {
            if (_dragFrom < 0) return;
            int from = _dragFrom, to = _dragTo;
            bool moved = _dragging;
            var click = _dragClick;
            EndStepDrag();
            if (!moved) click?.Invoke();
            else if (to != from && to >= 0) OnPlanStepMove?.Invoke(from, to);
        }

        private void OnStepDragLost(PointerCaptureOutEvent ev) { if (_dragFrom >= 0) EndStepDrag(); }

        private void EndStepDrag()
        {
            _dragFrom = -1; _dragging = false; _dragClick = null;
            _dragGhost?.RemoveFromHierarchy(); _dragMark?.RemoveFromHierarchy();
            _dragGhost = _dragMark = null;
            if (_ticksBar.HasPointerCapture(_dragPointer)) _ticksBar.ReleasePointer(_dragPointer);
            for (int i = 0; i < _seqChips.Count; i++)
            {
                if (_seqChips[i] == null) continue;
                _seqChips[i].style.opacity = i == _selectedSeqIndex ? 1f : 0.82f;
                ApplyLit(_seqChips[i], i == _litStep);
            }
        }

        // ── SLOTS DE AÇÃO ──
        private VisualElement _actionBar, _stanceRow;
        private Label _actionTip;
        private readonly List<(ActionBarItem item, Button btn, Label badge)> _barButtons = new List<(ActionBarItem, Button, Label)>();
        private readonly Dictionary<ActionBarItem, Label> _barGlyphs = new Dictionary<ActionBarItem, Label>();
        private readonly Dictionary<ActionBarItem, (VisualElement el, string name)> _barIcons = new Dictionary<ActionBarItem, (VisualElement, string)>();
        private bool _actionBarWanted;

        public void SetActionBarItems(List<ActionBarItem> items)
        {
            if (Root == null) return;
            if (_actionBar == null) return;
            if (_actionTip == null)
            {
                _actionTip = new Label { name = "action-tip", pickingMode = PickingMode.Ignore };
                _actionTip.AddToClassList("bh-window"); _actionTip.AddToClassList("bh-abar-tip");
                UI.HudScale.Shrink(_actionTip, 0, 100);
                (Root.Q<VisualElement>("root") ?? Root).Add(_actionTip);
                _actionTip.style.display = DisplayStyle.None;
            }
            _actionBar.Clear();
            _stanceRow?.Clear();
            _barButtons.Clear();
            foreach (var it in items)
            {
                if (it == null) continue;   // separadores saíram: a grade já agrupa
                var item = it;
                var btn = new Button { name = "abtn-" + item.Id };
                btn.AddToClassList("bh-abtn");
                if (item.Id == "attack") btn.AddToClassList("bh-abtn--topbadge");   // etiqueta do giro centralizada em cima
                var glyph = new Label(item.Glyph) { pickingMode = PickingMode.Ignore }; glyph.AddToClassList("bh-abtn-glyph");
                var key = new Label(item.Key) { pickingMode = PickingMode.Ignore };     key.AddToClassList("bh-abtn-key");
                var badge = new Label("") { pickingMode = PickingMode.Ignore };         badge.AddToClassList("bh-abtn-badge");
                string iconName = item.IconFn != null ? item.IconFn() : item.Icon;
                if (!string.IsNullOrEmpty(iconName))
                {
                    var ic = new VisualElement { pickingMode = PickingMode.Ignore }; ic.AddToClassList("bh-abtn-icon");
                    var tx = IconTex(iconName); if (tx != null) ic.style.backgroundImage = new StyleBackground(tx);
                    btn.Add(ic); _barIcons[item] = (ic, iconName);
                    glyph.style.display = DisplayStyle.None;
                }
                string shortName = item.Name ?? "";
                int cut = shortName.IndexOf(" ("); if (cut > 0) shortName = shortName.Substring(0, cut);
                if (item.Id == "reaction") shortName = "Reação";
                var cap = new Label(shortName) { pickingMode = PickingMode.Ignore }; cap.AddToClassList("bh-abtn-cap"); UIHelper.FitText(cap);
                btn.Add(glyph); btn.Add(key); btn.Add(badge); btn.Add(cap);
                _barGlyphs[item] = glyph;
                btn.RegisterCallback<ClickEvent>(e =>
                {
                    if (item.Enabled != null && !item.Enabled()) return;
                    AudioManager.I?.Play(AudioManager.I.sfxUIClick);
                    item.OnClick?.Invoke(e.shiftKey || (Keyboard.current != null && Keyboard.current.shiftKey.isPressed));
                    RefreshActionBar();
                    ShowActionTip(item);
                });
                btn.RegisterCallback<PointerEnterEvent>(_ => ShowActionTip(item));
                btn.RegisterCallback<PointerLeaveEvent>(_ => { if (_actionTip != null) _actionTip.style.display = DisplayStyle.None; });
                bool stance = item.Id == "posture" || item.Id == "reaction";
                KeepAspect(btn, stance ? 0.3f : 0.95f);
                if (stance && _stanceRow != null) { btn.AddToClassList("bh-abtn--stance"); _stanceRow.Add(btn); }
                else _actionBar.Add(btn);
                _barButtons.Add((item, btn, badge));
            }
            RefreshActionBar();
        }

        private void ShowActionTip(ActionBarItem item)
        {
            if (_actionTip == null) return;
            string tip = item.Tip != null ? item.Tip() : "";
            _actionTip.text = $"<b>{item.Name}</b>{(string.IsNullOrEmpty(item.Key) ? "" : $"  <color=#5f6072>[{item.Key}]</color>")}\n{tip}";
            _actionTip.style.display = DisplayStyle.Flex;
            PlaceActionTip();
        }

        private static void KeepAspect(VisualElement e, float ratio) => UIHelper.KeepAspect(e, ratio);

        /// <summary>A dica do botão fica logo acima da doca, na altura dos slots.</summary>
        private void PlaceActionTip()
        {
            var parent = _actionTip?.parent;
            if (parent == null || _dockBox == null) return;
            var box = _dockBox.worldBound; var pb = parent.worldBound;
            if (float.IsNaN(box.yMin) || box.height <= 0f) return;
            _actionTip.style.left = Mathf.Max(0f, box.xMin - pb.xMin);
            _actionTip.style.bottom = pb.yMax - box.yMin + 6f;
        }

        /// <summary>Atualiza habilitado / destacado / rótulos (chamar após mudar o plano).</summary>
        public void RefreshActionBar()
        {
            if (_actionBar == null) return;
            _actionBar.style.display = _actionBarWanted && _barButtons.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (!_actionBarWanted && _actionTip != null) _actionTip.style.display = DisplayStyle.None;
            foreach (var (item, btn, badge) in _barButtons)
            {
                bool en = item.Enabled == null || item.Enabled();
                btn.EnableInClassList("bh-abtn--off", !en);
                btn.EnableInClassList("bh-abtn--on", item.Active != null && item.Active());
                badge.text = item.Badge != null ? item.Badge() : "";
                if (item.GlyphFn != null && _barGlyphs.TryGetValue(item, out var gl)) gl.text = item.GlyphFn();
                if (item.IconFn != null && _barIcons.TryGetValue(item, out var bi))
                {
                    string n = item.IconFn();
                    if (n != bi.name) { var tx = IconTex(n); bi.el.style.backgroundImage = tx != null ? new StyleBackground(tx) : new StyleBackground(StyleKeyword.None); _barIcons[item] = (bi.el, n); }
                }
            }
        }
    }
}
