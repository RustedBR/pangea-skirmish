using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish.UI
{
    /// <summary>
    /// "Escolha um herói": aparece ao clicar em Jogar sem nenhum personagem. Mesmo desenho da criação
    /// (identidade | atributos | equipamento), só leitura; confirmar grava nome e herói no perfil.
    /// </summary>
    public class QuickPickScreen : PangeaScreen
    {
        protected override string UxmlResource => "UI/Screens/QuickPick";

        public Action OnPlay, OnProfile, OnBack;

        private int _index;
        private TextField _name;
        private VisualElement _tabs, _preview;
        private CharacterPreview3D _preview3D;

        protected override void Bind()
        {
            // O painel é um palco de 960×720 (CharCreation.uss): encolhe para caber, como na criação.
            Root.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var panel = Root.Q<VisualElement>(className: "cc-panel");
                float w = Root.layout.width, h = Root.layout.height;
                if (panel == null || !(w > 0f) || !(h > 0f)) return;
                float k = Mathf.Min(w * 0.98f / 960f, h * 0.98f / 720f);
                panel.style.flexShrink = 0;
                panel.style.scale = new Scale(new Vector3(k, k, 1f));
            });
            _name = Root.Q<TextField>("qp-name");
            _name.maxLength = PlayerProfile.MaxNameLength;
            _tabs = Root.Q<VisualElement>("qp-tabs");
            _preview = Root.Q<VisualElement>("qp-preview");
            _tabs.Clear();
            for (int i = 0; i < QuickBuilds.All.Length; i++)
            {
                int idx = i;
                var b = new Button(() => Select(idx)) { text = QuickBuilds.All[i].Name };
                b.AddToClassList("qp-tab");
                _tabs.Add(b);
            }
            Root.Q<Button>("qp-prev").clicked += () => Select(_index - 1);
            Root.Q<Button>("qp-next").clicked += () => Select(_index + 1);
            Root.Q<Button>("qp-play").clicked += Confirm;
            Root.Q<Button>("qp-profile").clicked += () => { SaveName(false); OnProfile?.Invoke(); };
            Root.Q<Button>("qp-back").clicked += () => OnBack?.Invoke();
        }

        public void Show()
        {
            SetVisible(true);
            _name.value = PlayerProfile.HasName ? PlayerProfile.Name : "Aventureiro " + UnityEngine.Random.Range(10, 100);
            Select(_index);
        }

        public void Hide() => SetVisible(false);

        public void Select(int index)
        {
            int n = QuickBuilds.All.Length;
            _index = ((index % n) + n) % n;
            var build = QuickBuilds.All[_index];
            var c = build.Create();
            for (int i = 0; i < _tabs.childCount; i++) _tabs[i].EnableInClassList("qp-tab--on", i == _index);
            Root.Q<Label>("qp-hero").text = build.Name;
            Root.Q<Label>("qp-blurb").text = build.Blurb;
            var s = c.stats;
            var values = new[] { s.STR, s.VIT, s.DEX, s.AGI, s.INT, s.WIS };
            for (int i = 0; i < values.Length; i++) Root.Q<Label>("qp-attr-" + i).text = values[i].ToString("0");

            var gear = new[] { c.weaponId, c.offhandId, c.headId, c.torsoId, c.legsId };
            for (int i = 0; i < gear.Length; i++)
            {
                var w = WeaponCatalog.Get(gear[i]);
                var item = ItemCatalog.Get(gear[i]);
                string text = w != null ? w.displayName : item != null ? item.displayName : "—";
                if (i == 1 && Equipment.IsTwoHanded(c.weaponId)) text = "(duas mãos)";
                Root.Q<Label>("qp-eq-" + i).text = text;
            }

            var st = s.ToAttributeStats();
            Equipment.ApplyTo(st, Equipment.Of(c), Tuning.Get());
            Root.Q<Label>("qp-derived").text =
                $"<b>Vida</b> {st.MaxHP}    <b>Stamina</b> {st.MaxStamina}    <b>Mana</b> {st.MaxMana}\n" +
                $"<b>Golpe</b> {st.PhysicalDamage}    <b>Alcance</b> {st.AttackRange}    <b>Andada</b> {st.MoveStep}\n" +
                $"<b>Defesa</b> {st.PhysicalDefense}    <b>Def. mágica</b> {st.MagicDefense}";

            if (_preview3D == null && World3D.Has("Character"))
            {
                _preview3D = CharacterPreview3D.Create(320);
                _preview.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_preview3D.Texture));
            }
            if (_preview3D != null) _preview3D.Show(c.modelId, c.weaponId, Tuning.Get().playerTeamColor, c.offhandId);
        }

        private void SaveName(bool useDefault)
        {
            string name = (_name.value ?? "").Trim();
            if (name.Length > 0) PlayerProfile.SetName(name);
            else if (useDefault) PlayerProfile.SetName("Aventureiro");
        }

        private void Confirm()
        {
            SaveName(true);
            if (PlayerProfile.Put(-1, QuickBuilds.All[_index].Create()) < 0)
            {
                Root.Q<Label>("qp-status").text = "Não deu para salvar este herói. Abra o Perfil.";
                return;
            }
            OnPlay?.Invoke();
        }

        private void OnDestroy()
        {
            if (_preview3D != null) Destroy(_preview3D.gameObject);
        }
    }
}
