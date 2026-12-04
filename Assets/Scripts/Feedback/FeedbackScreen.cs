using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    /// <summary>
    /// Tela "Como foi a batalha?" (2026-12-01, mockup aprovado no canvas de design).
    /// Quatro notas de 1 a 5, comentário livre e duas caixas (build e GameLog) — envia pelo FeedbackReporter.
    /// Montada em código, tamanhos em % da tela.
    /// </summary>
    public class FeedbackScreen : MonoBehaviour
    {
        private static FeedbackScreen _open;

        private readonly FeedbackReporter.Ratings _ratings = new FeedbackReporter.Ratings { difficulty = 3, elemental = 3, physical = 3, fun = 3 };
        private string _result;
        private System.Func<string> _liveResult;
        private TextField _comment;
        private Toggle _withBuild, _withLog;
        private Label _status;
        private Button _send;

        /// <summary>Abre a tela (uma por vez). <paramref name="result"/>: texto do fim de partida.</summary>
        public static void Open(string result, System.Action onClosed = null)
            => Open(result, onClosed, null);

        /// <summary>
        /// Abre a tela (uma por vez). <paramref name="liveResult"/>, quando dado, é lido de novo no
        /// envio: no coop a partida continua enquanto o formulário está aberto, então o texto do
        /// momento em que a tela abriu pode já estar velho (issues #86-#88).
        /// </summary>
        public static void Open(string result, System.Action onClosed, System.Func<string> liveResult)
        {
            if (_open != null) return;
            var go = new GameObject("FeedbackScreen");
            _open = go.AddComponent<FeedbackScreen>();
            _open._result = result;
            _open._liveResult = liveResult;
            _open._onClosed = onClosed;
        }

        /// <summary>Chamado quando a tela fecha (enviou ou não) — ex.: sair da partida depois do feedback.</summary>
        private System.Action _onClosed;

        private void Start()
        {
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = Resources.Load<PanelSettings>(UI.PangeaScreen.PanelSettingsResource);
            doc.sortingOrder = 500;
            Build(doc.rootVisualElement);
            TextIcons.Attach();
        }

        private void OnDestroy()
        {
            if (_open == this) _open = null;
            var cb = _onClosed; _onClosed = null;
            if (cb != null && gameObject.scene.isLoaded) cb();   // cena descarregando: quem fechou foi a troca de cena
        }

        private static readonly Color Bg = new Color32(16, 18, 30, 235), Panel = new Color32(28, 31, 51, 255),
                                      Line = new Color32(61, 67, 112, 255), Gold = new Color32(242, 181, 68, 255),
                                      Text = new Color32(238, 242, 255, 255), Muted = new Color32(169, 176, 207, 255),
                                      Btn = new Color32(42, 47, 77, 255);

        private static Length Pct(float v) => new Length(v, LengthUnit.Percent);

        private void Build(VisualElement root)
        {
            var shade = new VisualElement();
            shade.style.position = Position.Absolute;
            shade.style.left = 0; shade.style.right = 0; shade.style.top = 0; shade.style.bottom = 0;
            shade.style.backgroundColor = Bg;
            shade.style.alignItems = Align.Center; shade.style.justifyContent = Justify.Center;
            root.Add(shade);

            var box = new VisualElement();
            box.style.width = Pct(68); box.style.maxHeight = Pct(92);
            box.style.backgroundColor = Panel;
            Border(box, Line, 3);
            box.style.paddingLeft = Pct(2.5f); box.style.paddingRight = Pct(2.5f);
            box.style.paddingTop = Pct(2f); box.style.paddingBottom = Pct(2f);
            shade.Add(box);

            var title = L("✎ Como foi a batalha?", 30, Gold); title.style.unityFontStyleAndWeight = FontStyle.Bold;
            box.Add(title);
            var sub = L("Suas notas e o registro da partida vão direto para o desenvolvimento. Não precisa de conta.", 14, Muted);
            sub.style.marginBottom = 12; sub.style.whiteSpace = WhiteSpace.Normal;
            box.Add(sub);

            box.Add(RateRow("⚠ Dificuldade", "fácil", "difícil", () => _ratings.difficulty, v => _ratings.difficulty = v));
            box.Add(RateRow("✦ Magias elementais", "fracas", "fortes", () => _ratings.elemental, v => _ratings.elemental = v));
            box.Add(RateRow("⚡ Magias físicas", "fracas", "fortes", () => _ratings.physical, v => _ratings.physical = v));
            box.Add(RateRow("★ Diversão", "chato", "ótimo", () => _ratings.fun, v => _ratings.fun = v));

            var cl = L("O QUE ACHOU FORTE OU FRACO DEMAIS?", 12, Muted); cl.style.marginTop = 10;
            box.Add(cl);
            _comment = new TextField { multiline = true, maxLength = 4000 };
            _comment.style.height = 90; _comment.style.whiteSpace = WhiteSpace.Normal;
            box.Add(_comment);

            _withBuild = new Toggle("Build do personagem (atributos, equipamento)") { value = true };
            _withLog = new Toggle("Registro completo da batalha (GameLog)") { value = true };
            foreach (var t in new[] { _withBuild, _withLog }) { t.style.color = Text; t.style.marginTop = 6; box.Add(t); }

            _status = L("", 13, Muted); _status.style.marginTop = 8; _status.style.whiteSpace = WhiteSpace.Normal;
            box.Add(_status);

            var row = new VisualElement(); row.style.flexDirection = FlexDirection.Row; row.style.justifyContent = Justify.FlexEnd;
            row.style.marginTop = 10;
            var skip = Button("Fechar", false, () => Destroy(gameObject));
            skip.style.width = Pct(22);
            _send = Button("✓ Enviar feedback", true, OnSend);
            _send.style.width = Pct(32); _send.style.marginLeft = 10;
            row.Add(skip); row.Add(_send);
            box.Add(row);
        }

        private VisualElement RateRow(string label, string lo, string hi, System.Func<int> get, System.Action<int> set)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row; row.style.alignItems = Align.Center; row.style.marginTop = 6;
            var name = L(label, 18, Text); name.style.width = Pct(30); row.Add(name);
            var l = L(lo, 12, Muted); l.style.width = Pct(10); l.style.unityTextAlign = TextAnchor.MiddleRight; l.style.marginRight = 8; row.Add(l);
            var btns = new Button[5];
            for (int i = 0; i < 5; i++)
            {
                int n = i + 1;
                var b = new Button { text = n.ToString() };
                b.style.width = Pct(7); b.style.height = 40; b.style.fontSize = 18;
                b.clicked += () => { set(n); Paint(btns, get()); AudioManager.I?.Play(AudioManager.I.sfxUIConfirm); };
                btns[i] = b; row.Add(b);
            }
            Paint(btns, get());
            var h = L(hi, 12, Muted); h.style.marginLeft = 8; row.Add(h);
            return row;
        }

        private static void Paint(Button[] btns, int sel)
        {
            for (int i = 0; i < btns.Length; i++)
            {
                bool on = i + 1 == sel;
                btns[i].style.backgroundColor = on ? Gold : Btn;
                btns[i].style.color = on ? (Color)new Color32(16, 18, 30, 255) : Text;
                Border(btns[i], Line, 2);
            }
        }

        private void OnSend()
        {
            _send.SetEnabled(false);
            _status.text = "Enviando…";
            var p = FeedbackReporter.Build(_ratings, _comment.value, LiveResult(), _withBuild.value, _withLog.value);
            StartCoroutine(FeedbackReporter.Send(p, (ok, msg) =>
            {
                _status.text = msg;
                _status.style.color = ok ? (Color)new Color32(120, 210, 140, 255) : Gold;
                if (ok) Invoke(nameof(Close), 1.6f); else _send.SetEnabled(true);
            }));
        }

        private void Close() => Destroy(gameObject);

        /// <summary>Texto do resultado no momento do envio (o coop segue rodando atrás do formulário).</summary>
        private string LiveResult()
        {
            if (_liveResult != null)
            {
                try { var s = _liveResult(); if (!string.IsNullOrEmpty(s)) return s; }
                catch (System.Exception e) { Debug.LogWarning($"[Feedback] resultado ao vivo falhou: {e.Message}"); }
            }
            return _result;
        }

        private static Label L(string t, int size, Color c)
        {
            // 2026-12-04: símbolos viram <sprite> AQUI, antes do primeiro render. O TextIcons só
            // varre a cada 3 quadros e o TMP cuspia "No suitable font asset found" ao abrir (#86-#88).
            var l = new Label(TextIcons.Apply(t)) { enableRichText = true };
            l.style.fontSize = size; l.style.color = c; return l;
        }

        private static Button Button(string t, bool primary, System.Action onClick)
        {
            var b = new Button(onClick) { text = TextIcons.Apply(t), enableRichText = true };
            b.style.height = 48; b.style.fontSize = primary ? 20 : 18;
            b.style.backgroundColor = primary ? Gold : new Color(0, 0, 0, 0);
            b.style.color = primary ? (Color)new Color32(16, 18, 30, 255) : Text;
            Border(b, primary ? (Color)new Color32(255, 210, 122, 255) : Line, 2);
            return b;
        }

        private static void Border(VisualElement e, Color c, float w)
        {
            e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
            e.style.borderLeftWidth = w; e.style.borderRightWidth = w; e.style.borderTopWidth = w; e.style.borderBottomWidth = w;
        }
    }
}
