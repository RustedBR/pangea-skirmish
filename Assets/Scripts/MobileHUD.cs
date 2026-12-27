using PangeaSkirmish.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    /// <summary>
    /// Ajustes de celular (GDD-022), ativos só em navegador de celular (ou com ?mobile=1 na URL,
    /// para testar no desktop): UI maior, aviso para girar o aparelho em retrato, botões de toque
    /// (Voltar = Esc, tela cheia) e qualidade/fps mais leves.
    /// Feito em UI Toolkit, no tema do jogo (2026-11-14; antes era IMGUI, fora da identidade visual).
    /// </summary>
    public class MobileHUD : MonoBehaviour
    {
        /// <summary>True enquanto o dedo está sobre um botão desta HUD ou o aviso de retrato cobre a tela.</summary>
        public static bool PointerOver { get; private set; }
        public static bool Active { get; private set; }

        /// <summary>Resolução de referência da UI no celular: menor = UI (e texto) maior. 960×540: 14px = 2,6% da altura da tela.</summary>
        public static readonly Vector2Int MobileReference = new Vector2Int(960, 540);

        private UIDocument _doc;
        private Button _back, _full;
        private VisualElement _portrait;
        private bool _askedFullscreen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            Active = false; PointerOver = false;
            bool forced = !string.IsNullOrEmpty(Application.absoluteURL) && Application.absoluteURL.Contains("mobile=1");
            // UnityEngine.Device: no aparelho é igual ao Application; no editor responde pelo Device Simulator (2026-11-15).
            bool mobile = UnityEngine.Device.Application.isMobilePlatform;
            if (!mobile && !forced) return;
            Create(applyDeviceSettings: mobile);
        }

        /// <summary>Cria a HUD de toque (também usado pelos testes).</summary>
        public static MobileHUD Create(bool applyDeviceSettings)
        {
            Active = true;
            // Telas já acordadas na cena inicial (Awake roda antes do AfterSceneLoad) ainda não têm "pg-mobile".
            foreach (var scr in FindObjectsByType<PangeaScreen>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (scr.Document != null) PangeaScreen.ApplyPlatformClasses(scr.Document.rootVisualElement);
            var go = new GameObject("MobileHUD");
            DontDestroyOnLoad(go);
            var hud = go.AddComponent<MobileHUD>();
            if (applyDeviceSettings)
            {
                // UI maior: todas as telas usam o mesmo PanelSettings. Só no aparelho (não regrava o asset no editor).
                var ps = Resources.Load<PanelSettings>(PangeaScreen.PanelSettingsResource);
                if (Application.isEditor) KeepEditorSettings(ps);
                if (ps != null) ps.referenceResolution = MobileReference;
                Application.targetFrameRate = 30;
                QualitySettings.SetQualityLevel(0, true);
                // Desempenho (2026-11-15): todos os níveis de qualidade usam o mesmo URP, então o nível 0 quase não
                // aliviava nada. No celular o 3D desenha a 75% da resolução (a UI segue nítida) e sem HDR.
                SetUrp("renderScale", 0.75f);
                SetUrp("supportsHDR", false);
            }
            return hud;
        }

        /// <summary>
        /// No Device Simulator o PanelSettings e a qualidade mudam como no aparelho; no editor essas mudanças
        /// ficariam gravadas no projeto. Guarda os originais e devolve ao sair do Play.
        /// </summary>
        /// <summary>Muda uma propriedade do URP ativo por reflexão (este assembly não referencia o URP).</summary>
        private static void SetUrp(string prop, object value)
        {
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            var pi = rp != null ? rp.GetType().GetProperty(prop) : null;
            if (pi != null && pi.CanWrite) pi.SetValue(rp, value);
        }
        private static object GetUrp(string prop)
        {
            var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            var pi = rp != null ? rp.GetType().GetProperty(prop) : null;
            return pi != null ? pi.GetValue(rp) : null;
        }

        private static void KeepEditorSettings(PanelSettings ps)
        {
            object scale = GetUrp("renderScale"), hdr = GetUrp("supportsHDR");
            var res = ps != null ? ps.referenceResolution : default;
            int quality = QualitySettings.GetQualityLevel();
            int fps = Application.targetFrameRate;
            void Restore()
            {
                Application.quitting -= Restore;
                if (ps != null) ps.referenceResolution = res;
                QualitySettings.SetQualityLevel(quality, true);
                if (scale != null) SetUrp("renderScale", scale);
                if (hdr != null) SetUrp("supportsHDR", hdr);
                Application.targetFrameRate = fps;
            }
            Application.quitting += Restore;
        }

        private void Awake()
        {
            var settings = Resources.Load<PanelSettings>(PangeaScreen.PanelSettingsResource);
            if (settings == null) return;
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = settings;
            _doc.sortingOrder = 4000;                      // acima das telas, abaixo do LOG
            var root = _doc.rootVisualElement;
            if (root == null) return;
            var theme = Resources.Load<StyleSheet>("UI/Theme/PangeaTheme");
            if (theme != null) root.styleSheets.Add(theme);
            root.AddToClassList("pg-theme");
            PangeaScreen.ApplyPlatformClasses(root);
            root.pickingMode = PickingMode.Ignore;
            root.style.position = Position.Absolute;
            root.style.left = 0; root.style.right = 0; root.style.top = 0; root.style.bottom = 0;

            _back = Make("← Voltar", "mobile-back", () => PointerInput.RequestBack());
            // Posições e tamanhos em % da tela (2026-11-14).
            _back.style.left = Length.Percent(1); _back.style.top = Length.Percent(2); _back.style.width = Length.Percent(11);
            _full = Make("Tela cheia", "mobile-full", () => WebBridge.RequestFullscreen());   // "⛶" não existe na fonte do WebGL: botão vazio
            _full.style.left = Length.Percent(12.5f); _full.style.top = Length.Percent(2); _full.style.width = Length.Percent(11);

            _portrait = new VisualElement { name = "mobile-portrait" };
            _portrait.style.position = Position.Absolute;
            _portrait.style.left = 0; _portrait.style.right = 0; _portrait.style.top = 0; _portrait.style.bottom = 0;
            _portrait.style.backgroundColor = new Color(0.071f, 0.051f, 0.035f, 0.97f);
            _portrait.style.alignItems = Align.Center; _portrait.style.justifyContent = Justify.Center;
            var msg = new Label("Gire o celular para jogar\n(modo paisagem)");
            msg.AddToClassList("pg-title"); msg.style.whiteSpace = WhiteSpace.Normal; msg.style.fontSize = 28;
            _portrait.Add(msg);
            root.Add(_portrait);
            Refresh();
        }

        private Button Make(string text, string name, System.Action onClick)
        {
            var b = new Button(onClick) { text = text, name = name };
            b.AddToClassList("pg-button");
            b.style.position = Position.Absolute; b.style.height = Length.Percent(8); b.style.fontSize = 18;
            _doc.rootVisualElement.Add(b);
            return b;
        }

        private static void Show(VisualElement e, bool on) { if (e != null) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        private void Refresh()
        {
            bool portrait = Screen.height > Screen.width;
            Show(_portrait, portrait);
            // Voltar só quando a tela não tem como voltar sozinha (Voltar, Fechar, Cancelar, Desfazer, Sair).
            if (Time.frameCount % 10 == 0 || _screenHasBack == null) _screenHasBack = ScreenHasOwnBack();
            Show(_back, !portrait && _screenHasBack == false);
            Show(_full, !portrait && !WebBridge.IsFullscreen);
            PlaceButtons(BattleHUD.PhoneBattle);

            bool over = portrait;
            var panel = _doc != null && _doc.rootVisualElement != null ? _doc.rootVisualElement.panel : null;
            if (!over && panel != null && PointerInput.Available)
            {
                var p = UIHelper.ScreenToPanel(panel, PointerInput.Position);
                foreach (var b in new[] { _back, _full })
                    if (b != null && b.resolvedStyle.display == DisplayStyle.Flex && b.worldBound.Contains(p)) { over = true; break; }
            }
            PointerOver = over;
        }

        private bool? _buttonsRight;

        /// <summary>No combate o topo esquerdo é do cartão da unidade: Voltar e Tela cheia vão para a direita.</summary>
        private void PlaceButtons(bool right)
        {
            if (_buttonsRight == right || _back == null || _full == null) return;
            _buttonsRight = right;
            _back.style.left = right ? StyleKeyword.Auto : (StyleLength)Length.Percent(1);
            _back.style.right = right ? (StyleLength)Length.Percent(8) : StyleKeyword.Auto;
            _full.style.left = right ? StyleKeyword.Auto : (StyleLength)Length.Percent(12.5f);
            _full.style.right = right ? (StyleLength)Length.Percent(19.5f) : StyleKeyword.Auto;
        }

        private bool? _screenHasBack;
        private static readonly string[] BackWords = { "voltar", "fechar", "cancelar", "desfazer", "sair" };

        /// <summary>Alguma tela visível já tem um botão de voltar/fechar? Aí o Voltar flutuante sobra.</summary>
        private bool ScreenHasOwnBack()
        {
            foreach (var doc in FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                if (doc == _doc || doc.rootVisualElement == null || !doc.isActiveAndEnabled) continue;
                foreach (var b in doc.rootVisualElement.Query<Button>().ToList())
                {
                    if (string.IsNullOrEmpty(b.text) || b.resolvedStyle.display == DisplayStyle.None || b.resolvedStyle.visibility == Visibility.Hidden) continue;
                    var r = b.worldBound;
                    if (float.IsNaN(r.width) || r.width < 2f || r.height < 2f) continue;
                    if (b.name == "btn-undo") continue;   // tira um passo do plano, não fecha nada: com ele contando, não havia como abrir o menu da partida planejando
                    bool shown = true;
                    for (var p = b.parent; p != null; p = p.parent)
                        if (p.resolvedStyle.display == DisplayStyle.None || p.resolvedStyle.opacity < 0.05f) { shown = false; break; }
                    if (!shown) continue;
                    string t = UIHelper.Fold(b.text);
                    foreach (var w in BackWords) if (t.Contains(w)) return true;
                }
            }
            return false;
        }

        private void Update()
        {
            // 1º toque pede tela cheia (o navegador só aceita a partir de um gesto do usuário).
            if (!_askedFullscreen && PointerInput.IsTouch && !WebBridge.IsFullscreen)
            {
                _askedFullscreen = true;
                WebBridge.RequestFullscreen();
            }
            Refresh();
        }

        private void OnDestroy() { Active = false; PointerOver = false; }
    }
}
