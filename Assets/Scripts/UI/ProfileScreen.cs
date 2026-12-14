using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish.UI
{
    /// <summary>
    /// Perfil do jogador (Resources/UI/Screens/Profile.uxml): o nome e a lista de personagens
    /// salvos, com o que está em uso. É a "identidade" definida antes de entrar em Coop ou PvP.
    /// Criar e editar abrem o CharCreationHUD por cima; tudo grava no PlayerProfile.
    /// </summary>
    public class ProfileScreen : PangeaScreen
    {
        protected override string UxmlResource => "UI/Screens/Profile";

        /// <summary>Voltar ao menu.</summary>
        public Action OnBack;
        /// <summary>Seguir para o multiplayer (só chamado com o perfil pronto).</summary>
        public Action OnContinue;

        private TextField _nameInput;
        private ScrollView _list;
        private Label _notice, _selName, _selInfo;
        private Button _editBtn, _deleteBtn, _continueBtn, _newBtn;
        private VisualElement _preview;
        private CharacterPreview3D _preview3D;
        private CharCreationHUD _editor;

        protected override void Bind()
        {
            var r = Root;
            PangeaKit.Fit(r);
            _nameInput   = r.Q<TextField>("name-input");
            _list        = r.Q<ScrollView>("char-list");
            _notice      = r.Q<Label>("notice");
            _selName     = r.Q<Label>("sel-name");
            _selInfo     = r.Q<Label>("sel-info");
            _preview     = r.Q<VisualElement>("preview");
            _newBtn      = r.Q<Button>("btn-new");
            _editBtn     = r.Q<Button>("btn-edit");
            _deleteBtn   = r.Q<Button>("btn-delete");
            _continueBtn = r.Q<Button>("btn-continue");
            _progress    = r.Q<Label>("sel-progress");
            _trainBtn    = r.Q<Button>("btn-train");
            if (_trainBtn != null) _trainBtn.clicked += Train;

            if (_nameInput != null)
            {
                _nameInput.SetValueWithoutNotify(PlayerProfile.Name);
                _nameInput.RegisterValueChangedCallback(e => { PlayerProfile.SetName(e.newValue); RefreshState(); });
            }
            if (_newBtn != null) _newBtn.clicked += () => OpenEditor(-1);
            if (_editBtn != null) _editBtn.clicked += () => OpenEdit(PlayerProfile.Data.selected);
            if (_deleteBtn != null) _deleteBtn.clicked += () => { PlayerProfile.Remove(PlayerProfile.Data.selected); Rebuild(); };
            r.Q<Button>("btn-back").clicked += () => OnBack?.Invoke();
            if (_continueBtn != null) _continueBtn.clicked += () => { if (PlayerProfile.IsReady) OnContinue?.Invoke(); };
            Rebuild();
        }

        private void OnDestroy()
        {
            if (_preview3D != null) Destroy(_preview3D.gameObject);
            if (_editor != null) Destroy(_editor.gameObject);
            if (_edit != null) Destroy(_edit.gameObject);
        }

        /// <summary>Mostra a tela; <paramref name="notice"/> explica por que ela abriu (ex.: falta personagem).</summary>
        public void Show(string notice = "")
        {
            SetVisible(true);
            if (_notice != null) _notice.text = notice ?? "";
            if (_nameInput != null) _nameInput.SetValueWithoutNotify(PlayerProfile.Name);
            Rebuild();
        }

        public void Hide()
        {
            SetVisible(false);
            if (_preview3D != null) { Destroy(_preview3D.gameObject); _preview3D = null; }
        }

        private void Rebuild()
        {
            if (_list == null) return;
            _list.Clear();
            var chars = PlayerProfile.Data.characters;
            if (chars.Count == 0)
            {
                var empty = new Label("Nenhum personagem ainda. Clique em \"+ Novo\" para criar o primeiro.");
                empty.AddToClassList("pf-empty");
                _list.Add(empty);
            }
            for (int i = 0; i < chars.Count; i++)
            {
                int idx = i;
                var c = chars[i];
                bool sel = idx == PlayerProfile.Data.selected;
                var row = new VisualElement { name = "char-row-" + idx };
                row.AddToClassList("kit-row");
                row.AddToClassList("pf-row");
                if (sel) row.AddToClassList("pf-row--selected");
                var dot = new VisualElement(); dot.AddToClassList("pf-dot"); row.Add(dot);
                var text = new VisualElement(); text.AddToClassList("pf-row-text");
                var name = new Label(c.presetName); name.AddToClassList("pf-row-name");
                var sub = new Label(Short(c)); sub.AddToClassList("pf-row-sub");
                text.Add(name); text.Add(sub); row.Add(text);
                var side = new VisualElement(); side.AddToClassList("pf-row-side");
                var lvl = new Label("Nv " + PlayerProfile.Level(c)); lvl.AddToClassList("pf-row-level"); side.Add(lvl);
                if (sel) { var tag = new Label("EM USO"); tag.AddToClassList("pf-row-tag"); side.Add(tag); }
                row.Add(side);
                row.RegisterCallback<ClickEvent>(_ => { PlayerProfile.Select(idx); Rebuild(); });
                _list.Add(row);
            }
            RefreshState();
        }

        // ── Progressão e loja (GDD-024) ──
        private Label _progress;
        private Button _trainBtn;
        /// <summary>XP comprado por clique na loja.</summary>
        public const int TrainXp = 5;

        private void Train()
        {
            var c = PlayerProfile.Selected;
            int ups = PlayerProfile.BuyXp(c, TrainXp);
            if (ups < 0) return;
            PlayerProfile.Save();
            if (_notice != null && ups > 0) _notice.text = $"{c.presetName} subiu para o nível {c.level}! Edite para distribuir +{ups * PlayerProfile.PointsPerLevel} pontos.";
            Rebuild();
        }

        public static string ProgressText(CharacterPreset c)
        {
            if (c == null) return "";
            int free = PlayerProfile.BudgetFor(c) - PlayerProfile.Points(c);
            return $"NÍVEL {PlayerProfile.Level(c)} · XP {c.xp}/{PlayerProfile.XpToNext(PlayerProfile.Level(c))}" +
                   (free > 0 ? $"\n<color=#ffd682>{free} pontos para distribuir (Editar)</color>" : "");
        }

        /// <summary>Arma e aparência, a primeira linha do resumo.</summary>
        public static string Short(CharacterPreset c) => c == null ? "" : RoomHUD.DescribeCharacter(c).Split('\n')[0];

        /// <summary>Retrato 2D do corpo escolhido (null = não há arte para ele).</summary>
        public static Texture2D PortraitFor(string modelId)
        {
            string file = modelId switch
            {
                "Warrior" => "portrait-marquinho", "GuerreiroFbx" => "portrait-marquinho", "Archer" => "portrait-archer_ok",
                "Character" => "portrait-aventureiro", "AventureiroFbx" => "portrait-aventureiro", "MagoFbx" => "portrait-mago_ok",
                "TanqueFbx" => "portrait-tank_ok", "ArqueiraFbx" => "portrait-archer_ok", "Mage" => "portrait-mago_ok", "Tank" => "portrait-tank_ok", _ => null,
            };
            return file != null ? Resources.Load<Texture2D>("UI/PangeaDark/Portraits/" + file) : null;
        }

        /// <summary>Retrato por arquétipo (handoff D8); sem arquétipo, a inicial do nome.</summary>
        public static void SetPortrait(Label el, CharacterPreset c)
        {
            if (el == null) return;
            var tex = PortraitFor(c?.modelId);
            el.style.backgroundImage = tex != null ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
            el.text = tex != null || string.IsNullOrEmpty(c?.presetName) ? "" : c.presetName.Substring(0, 1).ToUpperInvariant();
        }

        private void RefreshState()
        {
            var c = PlayerProfile.Selected;
            SetPortrait(Root?.Q<Label>("sel-portrait"), c);
            var count = Root?.Q<Label>("char-count");
            if (count != null) count.text = $"PERSONAGENS   {PlayerProfile.Count}/{PlayerProfile.MaxCharacters}";
            _editBtn?.SetEnabled(c != null);
            _deleteBtn?.SetEnabled(c != null);
            _newBtn?.SetEnabled(PlayerProfile.Count < PlayerProfile.MaxCharacters);
            _continueBtn?.SetEnabled(PlayerProfile.IsReady);
            if (_notice != null && PlayerProfile.IsReady) _notice.text = "";
            else if (_notice != null && string.IsNullOrEmpty(_notice.text)) _notice.text = PlayerProfile.MissingText;

            if (_selName != null) _selName.text = c != null ? c.presetName : "—";
            if (_selInfo != null) _selInfo.text = c != null ? Short(c) : "Sem personagem em uso.";
            SetPortrait(Root?.Q<Label>("me-face"), c);
            var me = Root?.Q<Label>("me-info"); if (me != null) me.text = Short(c);
            var lv = Root?.Q<Label>("me-level"); if (lv != null) lv.text = c != null ? "NÍVEL " + PlayerProfile.Level(c) : "";
            var coins = Root?.Q<Label>("coins"); if (coins != null) coins.text = PlayerProfile.Gold.ToString();
            var xp = Root?.Q<VisualElement>("xp-fill");
            if (xp != null) xp.style.width = Length.Percent(c != null ? 100f * c.xp / Mathf.Max(1, PlayerProfile.XpToNext(PlayerProfile.Level(c))) : 0f);
            RebuildStats(c);
            if (_progress != null) _progress.text = ProgressText(c);
            if (_trainBtn != null)
            {
                int cost = TrainXp * PlayerProfile.GoldPerXp;
                _trainBtn.text = $"TREINAR · {cost} = +{TrainXp} XP";
                _trainBtn.SetEnabled(c != null && PlayerProfile.Gold >= cost);
            }

            if (_preview == null) return;
            var face = Root.Q<Label>("sel-portrait");
            bool drawn = face != null && face.style.backgroundImage.value.texture != null;
            if (c == null || drawn || !World3D.Has("Character") || !IsVisible)
            {
                _preview.style.backgroundImage = StyleKeyword.None;
                return;
            }
            if (_preview3D == null)
            {
                _preview3D = CharacterPreview3D.Create(320);
                _preview.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_preview3D.Texture));
            }
            string body = !string.IsNullOrEmpty(c.modelId) ? c.modelId : UnitModel3D.CharacterModelFor("", "", WeaponCatalog.Get(c.weaponId));
            _preview3D.Show(body, c.weaponId, Tuning.Get().playerTeamColor);
        }

        private void RebuildStats(CharacterPreset c)
        {
            var grid = Root?.Q<VisualElement>("stats");
            if (grid == null) return;
            grid.Clear();
            AttributeStats st = null;
            if (c != null) { st = c.stats.ToAttributeStats(); Equipment.ApplyTo(st, Equipment.Of(c), Tuning.Get()); }
            void Card(string name, object value)
            {
                var card = new VisualElement(); card.AddToClassList("pf-stat");
                var n = new Label(name); n.AddToClassList("pf-stat-name"); card.Add(n);
                var v = new Label(st != null ? value.ToString() : "—"); v.AddToClassList("pf-stat-value"); card.Add(v);
                grid.Add(card);
            }
            Card("VIDA", st?.MaxHP); Card("STAMINA", st?.MaxStamina); Card("MANA", st?.MaxMana);
            Card("GOLPE", st?.PhysicalDamage); Card("ALCANCE", st?.AttackRange); Card("MOVIMENTO", st?.MoveStep);
        }

        private bool IsVisible => Root != null && Root.style.display != DisplayStyle.None;

        /// <summary>Ficha resumida do personagem em uso, com a arma aplicada como na batalha.</summary>
        public static string Sheet(CharacterPreset c)
        {
            var st = c.stats.ToAttributeStats();
            Equipment.ApplyTo(st, Equipment.Of(c), Tuning.Get());
            return RoomHUD.DescribeCharacter(c) + "\n" +
                   $"Vida {st.MaxHP} · Stamina {st.MaxStamina} · Mana {st.MaxMana}\n" +
                   $"Golpe {st.PhysicalDamage} · Alcance {st.AttackRange} · Andada {st.MoveStep}";
        }

        // ------------------------------------------------------------ editor de personagem

        /// <summary>Abre o editor: index &lt; 0 cria um personagem novo; senão edita o salvo.</summary>
        public CharCreationHUD OpenEditor(int index)
        {
            if (_editor != null) return _editor;
            var existing = index >= 0 && index < PlayerProfile.Count ? PlayerProfile.Data.characters[index] : null;
            Hide();
            _editor = Spawn<CharCreationHUD>("CharCreationHUD");
            _editor.Document.sortingOrder = 1000;
            if (existing != null) _editor.Edit(existing);
            _editor.OnConfirmed = preset =>
            {
                int at = PlayerProfile.Put(existing != null ? index : -1, preset);
                Debug.Log($"[Perfil] personagem salvo no índice {at}: {preset.presetName}");
                CloseEditor();
            };
            _editor.OnCancelled = CloseEditor;
            return _editor;
        }

        private CharacterEditScreen _edit;

        /// <summary>Edição de um personagem salvo (2026-12-01): pontos novos, equipamento e mochila.</summary>
        public CharacterEditScreen OpenEdit(int index)
        {
            if (_edit != null || index < 0 || index >= PlayerProfile.Count) return _edit;
            Hide();
            _edit = CharacterEditScreen.Open(index);
            _edit.OnClosed = () => { _edit = null; Show(""); };
            _edit.OnFullEditor = () =>
            {
                var e = _edit; _edit = null;
                if (e != null) { e.OnClosed = null; Destroy(e.gameObject); }
                OpenEditor(index);
            };
            return _edit;
        }

        private void CloseEditor()
        {
            if (_editor != null) { Destroy(_editor.gameObject); _editor = null; }
            Show("");
        }
    }
}
