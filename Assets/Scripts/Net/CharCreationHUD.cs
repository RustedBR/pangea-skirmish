// Net/CharCreationHUD.cs
// Editor de personagem do perfil do jogador (UI Toolkit, Resources/UI/Screens/CharCreation.uxml).
// Aberto pela tela de Perfil para criar um personagem novo ou editar um salvo. Não fala com a
// rede: devolve o resultado por OnConfirmed e quem chamou grava no PlayerProfile. O orçamento
// de pontos é fixo (PlayerProfile.AttributeBudget), igual em toda sala.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using PangeaSkirmish.UI;

namespace PangeaSkirmish
{
    public class CharCreationHUD : PangeaScreen
    {
        protected override string UxmlResource => "UI/Screens/CharCreation";

        // ---- Estado em edição -----------------------------------------------
        private CharacterPreset _editing;
        private CharacterPreset _editSource;   // preset original ao editar (p/ preservar campos travados)
        private int _budget;

        /// <summary>Confirmou: recebe uma cópia do personagem pronto (orçamento exato).</summary>
        public Action<CharacterPreset> OnConfirmed { get; set; }
        /// <summary>Voltou sem salvar.</summary>
        public Action OnCancelled { get; set; }
        /// <summary>Personagem em edição (leitura, para testes).</summary>
        public CharacterPreset Editing => _editing;

        // ---- UI references -------------------------------------------------
        private Label _budgetLbl;
        private TextField _nameInput;
        private Label _spriteLbl;
        private VisualElement _spritePreview;
        private CharacterPreview3D _preview3D;
        private Label _weaponInfoLbl, _derivedLbl, _infoLbl;
        private string _infoDefault = "Passe o mouse sobre um atributo, a arma ou a aparência para ver o que faz.";
        private int _lookIdx;
        private Label _weaponLbl;
        private Label[] _attrValueLbls;
        private Button _confirmBtn;
        private Label _statusLbl;

        // ---- Índices de navegação -------------------------------------------
        private int _spriteIdx;
        private int _weaponIdx;
        private int _sizeIdx = 2;   // Medium por padrão

        /// <summary>Jogadores podem escolher de Tiny até Large (GDD-028).</summary>
        private static readonly int[] SizeFootprints = { 2, 3, 4, 5 };   // Tiny..Large (UnitSize, escala de 2026-12-05)
        private static readonly string[] SizeNames = { "Tiny (2×2)", "Small (3×3)", "Medium (4×4)", "Large (5×5)" };
        private Label _sizeLbl;

        private static readonly string[] AttrNames = { "STR", "VIT", "DEX", "AGI", "INT", "WIS" };

        // =========================================================================
        // Bind — liga os elementos nomeados do UXML à lógica
        // =========================================================================
        protected override void Bind()
        {
            _budget = PlayerProfile.AttributeBudget;

            // Personagem novo: pontos repartidos por igual, já válido; o jogador redistribui.
            float each = Mathf.Clamp(Mathf.Floor(_budget / 6f), CharacterConfig.AttrMin, CharacterConfig.AttrMax);
            _editing = new CharacterPreset
            {
                presetName = PlayerProfile.NextCharacterName(),
                spritePath = CharacterSpriteCatalog.Default,
                weaponId   = "Hatchet",
                headId = "LeatherHelm", torsoId = "LeatherVest", legsId = "LeatherBoots", offhandId = "Hatchet",
                stats      = new UnitStatBlock
                {
                    // 15 pontos (GDD-024): 2 em cada e o resto em STR, VIT e AGI.
                    STR = each + (_budget - each * 6 > 0 ? 1 : 0), VIT = each + (_budget - each * 6 > 1 ? 1 : 0),
                    DEX = each, AGI = each + (_budget - each * 6 > 2 ? 1 : 0), INT = each, WIS = each,
                    Footprint = AttributeStats.DefaultFootprint,   // Medium 4×4: jogador escolhe de Tiny a Large no picker
                    // AttackRange vem da arma (não 0 — senão a unidade nasce sem alcance)
                    AttackRange = WeaponCatalog.Get("Hatchet")?.range ?? 1
                }
            };

            var r = Root;

            _budgetLbl  = r.Q<Label>("budget-label");
            _nameInput  = r.Q<TextField>("name-input");
            _spriteLbl  = r.Q<Label>("sprite-label");
            _spritePreview = r.Q<VisualElement>("sprite-preview");
            _weaponInfoLbl = r.Q<Label>("weapon-info");
            _derivedLbl    = r.Q<Label>("derived-label");
            _infoLbl       = r.Q<Label>("info-label");
            if (_infoLbl != null) { _infoLbl.enableRichText = true; _pinned = () => AttrHelp(0); }
            // Prévia 3D: o corpo que entra na batalha, com a arma na mão (antes: sprite 2D sem arma).
            if (_spritePreview != null && World3D.Has("Character"))
            {
                _preview3D = CharacterPreview3D.Create(320);
                _spritePreview.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_preview3D.Texture));
            }
            _weaponLbl  = r.Q<Label>("weapon-label");
            _sizeLbl    = r.Q<Label>("size-label");
            _statusLbl  = r.Q<Label>("status-label");
            _confirmBtn = r.Q<Button>("confirm-btn");

            if (_nameInput != null)
            {
                _nameInput.value = _editing.presetName;
                // Não deixa um evento de valor vazio (foco/blur do TextField) zerar o nome —
                // era o que fazia o OnConfirm auto-nomear "Personagem N+1" ao editar (bug do save).
                _nameInput.RegisterValueChangedCallback(evt =>
                {
                    if (!string.IsNullOrEmpty(evt.newValue)) _editing.presetName = evt.newValue;
                });
            }

            // Sprite picker
            r.Q<Button>("sprite-prev")?.RegisterCallback<ClickEvent>(_ =>
            {
                _lookIdx = (_lookIdx - 1 + CharacterLookCatalog.All.Length) % CharacterLookCatalog.All.Length;
                SyncSprite();
            });
            r.Q<Button>("sprite-next")?.RegisterCallback<ClickEvent>(_ =>
            {
                _lookIdx = (_lookIdx + 1) % CharacterLookCatalog.All.Length;
                SyncSprite();
            });

            // Tamanho (GDD-028): Tiny → Small → Medium → Large
            r.Q<Button>("size-prev")?.RegisterCallback<ClickEvent>(_ => StepSize(-1));
            r.Q<Button>("size-next")?.RegisterCallback<ClickEvent>(_ => StepSize(+1));

            // Arma picker
            r.Q<Button>("weapon-prev")?.RegisterCallback<ClickEvent>(_ =>
            {
                var ws = WeaponCatalog.All();
                _weaponIdx = (_weaponIdx - 1 + ws.Length) % ws.Length;
                SyncWeapon();
            });
            r.Q<Button>("weapon-next")?.RegisterCallback<ClickEvent>(_ =>
            {
                var ws = WeaponCatalog.All();
                _weaponIdx = (_weaponIdx + 1) % ws.Length;
                SyncWeapon();
            });

            // Equipamento (GDD-021): mão esquerda, cabeça, torso, pernas — só itens comuns na criação.
            foreach (var key in new[] { "left", "head", "torso", "legs" })
            {
                string k = key;
                r.Q<Button>($"eq-prev-{k}")?.RegisterCallback<ClickEvent>(_ => StepEquip(k, -1));
                r.Q<Button>($"eq-next-{k}")?.RegisterCallback<ClickEvent>(_ => StepEquip(k, +1));
                _eqLbls[k] = r.Q<Label>($"eq-label-{k}");
                Hover(r.Q<VisualElement>($"eq-row-{k}"), () => EquipHelp(k));
            }
            _eqWeightLbl = r.Q<Label>("eq-weight");

            // Atributos (6 steppers)
            _attrValueLbls = new Label[6];
            for (int i = 0; i < 6; i++)
            {
                int idx = i;
                r.Q<Button>($"attr-minus-{i}")?.RegisterCallback<ClickEvent>(_ => StepAttr(idx, -1));
                r.Q<Button>($"attr-plus-{i}")?.RegisterCallback<ClickEvent>(_ => StepAttr(idx, +1));
                _attrValueLbls[i] = r.Q<Label>($"attr-val-{i}");
                Hover(r.Q<VisualElement>($"attr-row-{i}"), () => AttrHelp(idx));
            }
            Hover(r.Q<Button>("sprite-prev")?.parent, () => $"<b>Aparência — {CharacterLookCatalog.All[_lookIdx].displayName}</b>\n{CharacterLookCatalog.All[_lookIdx].blurb}\nÉ só visual: não muda nenhum número.");
            Hover(r.Q<Button>("weapon-prev")?.parent, WeaponHelp);
            Hover(r.Q<Button>("size-prev")?.parent, SizeHelp);

            // Confirmar / voltar
            _confirmBtn?.RegisterCallback<ClickEvent>(_ => OnConfirm());
            r.Q<Button>("back-btn")?.RegisterCallback<ClickEvent>(_ => OnCancelled?.Invoke());
            r.Q<Button>("btn-back-top")?.RegisterCallback<ClickEvent>(_ => OnCancelled?.Invoke());

            // Abas (handoff D4): atributos e equipamento no mesmo lugar.
            r.Q<Button>("tab-char-btn")?.RegisterCallback<ClickEvent>(_ => ShowTab(false));
            r.Q<Button>("tab-equip-btn")?.RegisterCallback<ClickEvent>(_ => ShowTab(true));

            for (int i = 0; i < Archetypes.Length; i++)
            {
                int idx = i;
                r.Q<Button>($"arch-{i}")?.RegisterCallback<ClickEvent>(_ => PickArchetype(idx));
            }
            r.Q<Button>("arch-ok")?.RegisterCallback<ClickEvent>(_ => { CloseArchModal(); ApplyArchetype(_pendingArch); });
            r.Q<Button>("arch-cancel")?.RegisterCallback<ClickEvent>(_ => CloseArchModal());
            r.Q<Button>("size-auto")?.RegisterCallback<ClickEvent>(_ =>
            {
                if (PlayerProfile.IsLocked(_editSource)) return;
                _sizeIdx = 2;   // padrão de todos os arquétipos: Medium
                SyncSize();
            });
            _nameInput?.RegisterValueChangedCallback(_ => RefreshPlate());
            _cleanState = StateKey();

            // Palco de 960×720 escalado para caber na tela (tamanhos proporcionais, não px fixos).
            r.RegisterCallback<GeometryChangedEvent>(_ => FitStage());

            // Inicializar UI
            SyncSprite();
            SyncWeapon();
            RefreshBudgetDisplay();
            RefreshAttrDisplay();
        }

        private void FitStage()
        {
            var panel = Root?.Q<VisualElement>("panel");
            float w = Root?.layout.width ?? 0f, h = Root?.layout.height ?? 0f;
            if (panel == null || !(w > 0f) || !(h > 0f)) return;
            float s = Mathf.Min(w * 0.98f / 960f, h * 0.98f / 720f);
            panel.style.scale = new Scale(new Vector3(s, s, 1f));
        }

        private void ShowTab(bool equip)
        {
            var r = Root;
            r.Q<VisualElement>("tab-char").style.display = equip ? DisplayStyle.None : DisplayStyle.Flex;
            r.Q<VisualElement>("tab-equip").style.display = equip ? DisplayStyle.Flex : DisplayStyle.None;
            r.Q<Button>("tab-char-btn").EnableInClassList("cc-tab--on", !equip);
            r.Q<Button>("tab-equip-btn").EnableInClassList("cc-tab--on", equip);
        }

        // ---- Arquétipos (handoff D5): atalho para um herói pronto; a função é só texto -----
        private static readonly (string label, string build, string role)[] Archetypes =
        {
            ("Guerreiro", "Guerreiro", "Dano"), ("Arqueiro", "Arqueiro", "Dano"), ("Ladino", "Duelista", "Dano"),
            ("Mago", "Mago", "Controle"), ("Tanque", "Guardião", "Tanque"),
        };
        private int _pendingArch;
        private string _cleanState;

        private static QuickBuilds.Build BuildOf(int arch) => Array.Find(QuickBuilds.All, b => b.Name == Archetypes[arch].build);
        private int CurrentArchetype()
        {
            for (int i = 0; i < Archetypes.Length; i++) if (BuildOf(i).Model == _editing.modelId) return i;
            return -1;
        }

        /// <summary>O que um arquétipo sobrescreve: se mudou desde o padrão, a troca pede confirmação.</summary>
        private string StateKey() => string.Join("|", string.Join(",", GetAttrArray()), _editing.weaponId, _editing.offhandId,
            _editing.headId, _editing.torsoId, _editing.legsId);

        private void PickArchetype(int idx)
        {
            if (PlayerProfile.IsLocked(_editSource)) return;
            if (_editSource == null && StateKey() == _cleanState) { ApplyArchetype(idx); return; }
            _pendingArch = idx;
            var text = Root.Q<Label>("arch-modal-text");
            if (text != null) text.text = $"Trocar para {Archetypes[idx].label}?\nAtributos e equipamento voltam ao padrão do arquétipo. O nome fica.";
            Root.Q<VisualElement>("arch-modal").style.display = DisplayStyle.Flex;
        }

        private void CloseArchModal() => Root.Q<VisualElement>("arch-modal").style.display = DisplayStyle.None;

        private void ApplyArchetype(int idx)
        {
            var b = BuildOf(idx);
            var s = _editing.stats;
            s.STR = b.STR; s.VIT = b.VIT; s.DEX = b.DEX; s.AGI = b.AGI; s.INT = b.INT; s.WIS = b.WIS;
            _editing.offhandId = b.Offhand; _editing.headId = b.Head; _editing.torsoId = b.Torso; _editing.legsId = b.Legs;
            _lookIdx = CharacterLookCatalog.IndexOf(b.Model);
            var ws = WeaponCatalog.All();
            for (int k = 0; k < ws.Length; k++) if (ws[k].id == b.Weapon) { _weaponIdx = k; break; }
            SyncSprite();
            SyncWeapon();
            RefreshBudgetDisplay();
            RefreshAttrDisplay();
            _cleanState = StateKey();
        }

        private void RefreshPlate()
        {
            if (_editing == null || Root == null) return;
            int arch = CurrentArchetype();
            for (int i = 0; i < Archetypes.Length; i++) Root.Q<Button>($"arch-{i}")?.EnableInClassList("cc-arch--on", i == arch);
            var plate = Root.Q<Label>("plate-label");
            if (plate == null) return;
            string who = arch >= 0 ? $"{Archetypes[arch].label} · {Archetypes[arch].role}" : "Sem arquétipo";
            plate.text = $"{_editing.presetName}\n<size=12><color=#b9a98a>{who} · Nível {PlayerProfile.Level(_editing)}</color></size>";
        }

        private void OnDestroy()
        {
            if (_preview3D != null) Destroy(_preview3D.gameObject);
        }

        // =========================================================================
        // Lógica de atributos
        // =========================================================================
        /// <summary>Personagem travado (nível &gt; 2): o mínimo de cada atributo é o que já tinha. Null = livre.</summary>
        private float[] _floor;

        private void StepAttr(int idx, float delta)
        {
            float[] vals = GetAttrArray();
            float min = _floor != null ? Mathf.Max(CharacterConfig.AttrMin, _floor[idx]) : CharacterConfig.AttrMin;
            float max = CharacterConfig.AttrMax;

            float newVal = Mathf.Clamp(vals[idx] + delta, min, max);
            float sumOthers = 0;
            for (int i = 0; i < 6; i++) if (i != idx) sumOthers += vals[i];

            // Não ultrapassar budget
            if (sumOthers + newVal > _budget) return;

            SetAttr(idx, newVal);
            RefreshBudgetDisplay();
            RefreshAttrDisplay();
        }

        private float[] GetAttrArray()
        {
            var s = _editing.stats;
            return new[] { s.STR, s.VIT, s.DEX, s.AGI, s.INT, s.WIS };
        }

        private void SetAttr(int idx, float val)
        {
            var s = _editing.stats;
            switch (idx)
            {
                case 0: s.STR = val; break;
                case 1: s.VIT = val; break;
                case 2: s.DEX = val; break;
                case 3: s.AGI = val; break;
                case 4: s.INT = val; break;
                case 5: s.WIS = val; break;
            }
        }

        private int SumAttrs()
        {
            var s = _editing.stats;
            return (int)(s.STR + s.VIT + s.DEX + s.AGI + s.INT + s.WIS);
        }

        private void RefreshBudgetDisplay()
        {
            int used = SumAttrs();
            // Exige gastar TODOS os pontos (design de "distribuir o budget")
            bool ok = used == _budget;
            if (_budgetLbl != null)
            {
                // 2026-12-01 (mockup): "Pontos livres N" no chip do topo; dourado faltando, verde quando fecha.
                int free = _budget - used;
                _budgetLbl.text = free >= 0 ? $"Pontos livres <b><color=#{(ok ? "80d480" : "f2b544")}>{free}</color></b>"
                                            : $"Pontos <b><color=#e86b5e>{-free} acima</color></b>";
            }
            if (_confirmBtn != null) _confirmBtn.SetEnabled(ok);
        }

        private void RefreshAttrDisplay()
        {
            RefreshWeight();
            var vals = GetAttrArray();
            for (int i = 0; i < 6; i++)
                if (_attrValueLbls[i] != null) _attrValueLbls[i].text = ((int)vals[i]).ToString();
            RefreshDerived();
        }

        /// <summary>Aparência = corpo 3D (CharacterLookCatalog). O spritePath segue existindo para a lógica antiga.</summary>
        private void SyncSprite()
        {
            var all = CharacterLookCatalog.All;
            if (_lookIdx < 0 || _lookIdx >= all.Length) _lookIdx = 0;
            _editing.modelId = all[_lookIdx].modelId;
            _editing.spritePath = all[_lookIdx].spritePath;
            if (_spriteLbl != null) _spriteLbl.text = all[_lookIdx].displayName;
            RefreshPreview();
            RefreshPlate();
        }

        /// <summary>Corpo que a batalha vai usar para a escolha atual (aparência, ou a arma no modo automático).</summary>
        public string PreviewBodyModel()
        {
            if (!string.IsNullOrEmpty(_editing.modelId)) return _editing.modelId;
            return UnitModel3D.CharacterModelFor("", "", WeaponCatalog.Get(_editing.weaponId));
        }

        private void RefreshPreview()
        {
            if (_preview3D != null)
                _preview3D.Show(PreviewBodyModel(), _editing.weaponId, Tuning.Get().playerTeamColor, _editing.offhandId);
            RefreshDerived();
        }

        // =========================================================================
        // Ficha e explicações (hover)
        // =========================================================================
        private void Hover(VisualElement el, Func<string> text)
        {
            if (el == null || _infoLbl == null) return;
            el.RegisterCallback<PointerEnterEvent>(_ => { _hoverText = text; _infoLbl.text = text(); });
            // Toque/clique fixa a explicação no pergaminho (no celular não há hover); sair do mouse volta para ela.
            el.RegisterCallback<PointerDownEvent>(_ => { _pinned = text; _hoverText = text; _infoLbl.text = text(); }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerLeaveEvent>(_ => { _hoverText = _pinned; _infoLbl.text = _pinned != null ? _pinned() : _infoDefault; });
        }

        /// <summary>Explicação da linha sob o mouse; recalculada quando a escolha muda (◀ ▶).</summary>
        private Func<string> _hoverText;
        /// <summary>Explicação fixada por toque (começa no STR, como no mockup).</summary>
        private Func<string> _pinned;
        private void RefreshHoverInfo()
        {
            var f = _hoverText ?? _pinned;
            if (f != null && _infoLbl != null) _infoLbl.text = f();
        }

        /// <summary>Stats completos da escolha atual, com a arma aplicada pela mesma regra da batalha.</summary>
        public AttributeStats CurrentStats()
        {
            var st = _editing.stats.ToAttributeStats();
            Equipment.ApplyTo(st, Equipment.Of(_editing), Tuning.Get());
            return st;
        }

        /// <summary>Texto do que um atributo faz, com os números do tuning em vigor e o efeito do próximo ponto.</summary>
        public string AttrHelp(int idx)
        {
            var T = Tuning.Get(); var F = AttributeStats.Formulas ?? T.statFormulas;
            var st = CurrentStats();
            switch (idx)
            {
                case 0: return $"<b>STR — Força</b>\nDano por tile das armas corpo a corpo: +{F.dmgPerSTR:0.#} por ponto, somado ao dano da arma.\nStamina máxima: +{T.staminaPerBodyPoint:0.##} por ponto.\nA <b>Fúria</b> multiplica o dano por tile da arma; a STR não aumenta o multiplicador.";
                case 1: return $"<b>VIT — Vitalidade</b>\nVida: +{F.hpPerVIT:0.#} por ponto.\nDefesa: +1 a cada {1f / Mathf.Max(0.01f, F.armorPerVIT):0.#} pontos, descontada uma vez por golpe.\nBloquear: +{T.blockFlatPerVIT:0.##} por ponto (+ dureza da arma/escudo). Stamina máxima: +{T.staminaPerBodyPoint:0.##} por ponto.\nPeso sem penalidade: 2 + VIT/2.";
                case 2: return $"<b>DEX — Destreza</b>\nMagias, Concentrar e Respirar mais rápidos: −1 ação a cada {T.dexPointsPerTick} pontos (o ataque não muda: 1 mão = 1 ação, 2 mãos = 2, Arco Longo 3).\nAcerto +{F.hitPerDEX * 100:0.#}% e crítico +{F.critPerDEX * 100:0.#}% por ponto.\nDano por tile das armas à distância (arcos, cajados): +{F.dmgPerDEXRanged:0.#} por ponto, somado ao dano da arma.\nMirar: +{T.aimDexMultiplier:0.#} de dano por ponto. Iniciativa: +{F.iniPerDEX:0.#} por ponto.\nStamina máxima: +{T.staminaPerBodyPoint:0.##} por ponto.";
                case 3: return $"<b>AGI — Agilidade</b>\nTiles por andada (até {T.maxTilesPerMove}).\nEsquiva contra arma +{F.dodgePerAGI * 100:0.#}% por ponto; ela tira {T.dodgeFracPerAGI * 100:0}% dos tiles do golpe por ponto (até {T.dodgeFracCap * 100:0}%; golpe de 1 tile: chance de errar).\nEsquivar (reação) anda 1 + 1 tile a cada {T.dodgeAgiPerMoveTile:0} pontos para fora do golpe.\nCom mais AGI que todo inimigo que ataca ou conjura no mesma ação, sua andada sai antes.\nAcima de {T.agiRegenFrom}, a Stamina volta 1 ação mais cedo a cada {T.agiRegenStep} pontos.";
                case 4: return $"<b>INT — Inteligência</b>\nDano/cura das magias Elementais: +{T.spellPotPerINT * T.spellValueMult:0.##} por ponto × fator da magia (Brasa ×1) × conduíte da arma.\nAlcance das magias Elementais: +{T.spellRangePerINT:0.#} célula por ponto.";
                default: return $"<b>WIS — Sabedoria</b>\nMana máxima: +{F.manaPerWIS:0.#} por ponto.\nMana volta 1 a cada {T.manaRegenTicks} ações; −1 ação a cada {T.wisRegenStep} pontos (mínimo 1 ação).\nDefesa contra magia: −{F.magicResistPerWIS} de dano mágico por ponto.";
            }
        }

        /// <summary>O que a arma escolhida faz: estilo, dano com os atributos atuais, cadência, alcance, bloqueio e magia.</summary>
        public string WeaponHelp()
        {
            var w = WeaponCatalog.Get(_editing.weaponId);
            if (w == null) return "Desarmado.";
            var T = Tuning.Get(); var F = AttributeStats.Formulas ?? T.statFormulas;
            var st = CurrentStats();
            string style;
            switch (UnitModel3D.StyleFor(w.id))
            {
                case UnitModel3D.AttackStyle.Chop:   style = "machado: golpe de cima para baixo"; break;
                case UnitModel3D.AttackStyle.Shoot:  style = "arco: dispara flechas à distância"; break;
                case UnitModel3D.AttackStyle.Thrust: style = "cajado: estocada e conduíte de magia"; break;
                default:                             style = "lâmina: corte cruzado"; break;
            }
            string scale = st.dexScalesDamage ? $"+ DEX {st.DEX:0.#}" : $"+ STR {st.STR:0.#}";
            int ticks = TickRules.AttackTicks(w, st.AttackTicks);
            string magic = (w.spellPowerMult != 1f || w.spellRangeBonus != 0)
                ? $"\nConduíte: magias ×{w.spellPowerMult:0.##}" + (w.spellRangeBonus != 0 ? $", +{w.spellRangeBonus} de alcance" : "") + "."
                : "";
            return $"<b>{w.displayName}</b> — {style}\n" +
                   $"Forma: <b>{AttackShape.Describe(w)}</b> — pega {st.ShapeTiles} tiles de um alvo quando centralizada nele\n" +
                   (st.SplitStrike
                       ? $"Golpe cheio: {st.WeaponDamage} da arma {scale} = <b>{st.PhysicalDamage}</b>, repartido pelos {st.ShapeCells} tiles da forma (cada unidade tocada recebe a sua parte)\n"
                       : $"Golpe: {(st.dexScalesDamage ? "DEX" : "STR")} ×{st.AttrK} + {st.TileBonus} por tile (conta de {st.TileFloor} a {(st.TileCap > 0 ? st.TileCap.ToString() : "∞")} tiles) = <b>{st.PhysicalDamage}</b> num alvo inteiro\n") +
                   $"Cadência: {ticks} {(ticks == 1 ? "ação" : "ações")} ({(Equipment.IsTwoHanded(w) ? "duas mãos" : "uma mão")}) → {st.PhysicalDamage / (float)ticks:0.#} de dano por ação\n" +
                   $"Alcance: {st.AttackRange} célula{(st.AttackRange == 1 ? "" : "s")} (uma unidade normal ocupa {AttributeStats.DefaultFootprint}×{AttributeStats.DefaultFootprint}).  Bloqueio: +{w.blockHardness}.{magic}";
        }

        private void RefreshDerived()
        {
            var w = WeaponCatalog.Get(_editing.weaponId);
            var T = Tuning.Get();
            var st = CurrentStats();
            if (_weaponInfoLbl != null && w != null)
            {
                int tk = TickRules.AttackTicks(w, st.AttackTicks);
                _weaponInfoLbl.text = $"{AttackShape.Describe(w)} · {(st.SplitStrike ? $"{st.DamagePerTile:0.#} por tile" : $"{st.AttrK}×atributo +{st.TileBonus}/tile")} ({st.PhysicalDamage} centralizado) a cada {tk} {(tk == 1 ? "ação" : "ações")} · alcance {st.AttackRange} · {(st.dexScalesDamage ? "DEX" : "STR")}" +
                                      (w.spellPowerMult != 1f ? $" · magia ×{w.spellPowerMult:0.##}" : "");
            }
            if (_derivedLbl == null) return;
            int emberDmg = Mathf.RoundToInt((4f * T.spellBaseMult + st.INT * T.spellPotPerINT) * (w != null ? w.spellPowerMult : 1f) * T.spellValueMult);
            int emberReach = Mathf.RoundToInt(4f * T.spellRangeMult + st.INT * T.spellRangePerINT) + (w != null ? w.spellRangeBonus : 0);
            _derivedLbl.text =
                $"<b>Vida</b> {st.MaxHP}  ·  <b>Stamina</b> {st.MaxStamina}  ·  <b>Mana</b> {st.MaxMana}\n" +
                $"<b>Golpe</b> {st.PhysicalDamage}  ·  <b>Alcance</b> {st.AttackRange}  ·  <b>Andada</b> {st.MoveStep}\n" +
                $"<b>Acerto</b> {st.HitChance * 100:0}%  ·  <b>Crítico</b> {st.CritChance * 100:0}%  ·  <b>Esquiva</b> {st.DodgeChance * 100:0}%\n" +
                $"<b>Defesa</b> {st.PhysicalDefense}  ·  <b>Def. mágica</b> {st.MagicDefense}\n" +
                $"<b>Brasa</b> ~{emberDmg} de dano, alcance {emberReach}";
            RefreshHoverInfo();
        }

        // =========================================================================
        // Editar um personagem salvo
        // =========================================================================
        /// <summary>Carrega um personagem do perfil para edição (chamar logo após o Spawn).</summary>
        public void Edit(CharacterPreset p)
        {
            if (p == null || p.stats == null) return;
            _editSource = p;
            ApplyPreset(p);
            var title = Root?.Q<Label>("cc-title");
            if (title != null) title.text = "EDITAR PERSONAGEM";
            if (_confirmBtn != null) _confirmBtn.text = "SALVAR";
            if (PlayerProfile.IsLocked(p))
            {
                // Acima do nível 2 (2026-11-14): só somar pontos; o resto fica travado.
                _floor = GetAttrArray();
                if (title != null) title.text = $"{p.presetName} — nível {PlayerProfile.Level(p)}: só adicionar pontos";
                title?.AddToClassList("cc-title--long");
                var r = Root;
                foreach (var n in new[] { "sprite-prev", "sprite-next", "weapon-prev", "weapon-next",
                                          "eq-prev-left", "eq-next-left", "eq-prev-head", "eq-next-head",
                                          "eq-prev-torso", "eq-next-torso", "eq-prev-legs", "eq-next-legs" })
                    r?.Q<Button>(n)?.SetEnabled(false);
                Root?.Q<Button>("size-prev")?.SetEnabled(false);
                Root?.Q<Button>("size-next")?.SetEnabled(false);
                r?.Q<Button>("size-auto")?.SetEnabled(false);
                for (int i = 0; i < Archetypes.Length; i++) r?.Q<Button>($"arch-{i}")?.SetEnabled(false);
                _nameInput?.SetEnabled(false);
            }
        }

        /// <summary>Deep-copy de um preset para o estado em edição, atualizando a UI.</summary>
        private void ApplyPreset(CharacterPreset p)
        {
            _editing = new CharacterPreset
            {
                presetName = p.presetName,
                spritePath = p.spritePath,
                weaponId   = p.weaponId,
                offhandId  = p.offhandId ?? "", headId = p.headId ?? "", torsoId = p.torsoId ?? "", legsId = p.legsId ?? "",
                modelId    = p.modelId ?? "",
                level      = PlayerProfile.Level(p), xp = p.xp,
                backpack   = p.backpack != null ? new System.Collections.Generic.List<string>(p.backpack) : new System.Collections.Generic.List<string>(),
                stats      = new UnitStatBlock
                {
                    STR = p.stats.STR, VIT = p.stats.VIT,
                    DEX = p.stats.DEX, AGI = p.stats.AGI,
                    INT = p.stats.INT, WIS = p.stats.WIS,
                    Footprint = p.stats.Footprint,
                    AttackRange = p.stats.AttackRange
                }
            };

            // Sincronizar índices de navegação (sprite/weapon) com o preset carregado
            _lookIdx = CharacterLookCatalog.IndexOf(_editing.modelId);
            var ws = WeaponCatalog.All();
            _weaponIdx = 0;
            for (int k = 0; k < ws.Length; k++) if (ws[k].id == _editing.weaponId) { _weaponIdx = k; break; }

            _sizeIdx = 2;
            for (int k = 0; k < SizeFootprints.Length; k++)
                if (SizeFootprints[k] == _editing.stats.Footprint) { _sizeIdx = k; break; }
            SyncSize();

            _budget = PlayerProfile.BudgetFor(_editing);   // GDD-024: o nível dá mais pontos
            if (_nameInput != null) _nameInput.SetValueWithoutNotify(_editing.presetName);
            SyncSprite();
            SyncWeapon();
            RefreshBudgetDisplay();
            RefreshAttrDisplay();
            RefreshPlate();
        }

        private readonly System.Collections.Generic.Dictionary<string, Label> _eqLbls = new System.Collections.Generic.Dictionary<string, Label>();
        private Label _eqWeightLbl;

        /// <summary>Opções de um slot na criação: nada + itens comuns (mão esquerda: escudos e armas de 1 mão).</summary>
        private System.Collections.Generic.List<string> EquipOptions(string key)
        {
            var l = new System.Collections.Generic.List<string> { "" };
            if (key == "left")
            {
                if (Equipment.IsTwoHanded(_editing.weaponId)) return l;
                foreach (var it in ItemCatalog.ForSlot(ItemSlot.LeftHand, Rarity.Common)) l.Add(it.id);
                foreach (var w in WeaponCatalog.All()) if (!Equipment.IsTwoHanded(w)) l.Add(w.id);
                return l;
            }
            var slot = key == "head" ? ItemSlot.Head : key == "torso" ? ItemSlot.Torso : ItemSlot.Legs;
            foreach (var it in ItemCatalog.ForSlot(slot, Rarity.Common)) l.Add(it.id);
            return l;
        }

        private string GetEquip(string key) => key == "left" ? _editing.offhandId : key == "head" ? _editing.headId : key == "torso" ? _editing.torsoId : _editing.legsId;
        private void SetEquip(string key, string id)
        {
            if (key == "left") _editing.offhandId = id; else if (key == "head") _editing.headId = id;
            else if (key == "torso") _editing.torsoId = id; else _editing.legsId = id;
        }

        private void StepEquip(string key, int dir)
        {
            var opts = EquipOptions(key);
            int i = opts.IndexOf(GetEquip(key) ?? "");
            SetEquip(key, opts[((i < 0 ? 0 : i) + dir + opts.Count) % opts.Count]);
            SyncEquip();
        }

        private static string ItemName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "—";
            var it = ItemCatalog.Get(id); if (it != null) return it.displayName;
            var w = WeaponCatalog.Get(id); return w != null ? w.displayName : id;
        }

        private string EquipHelp(string key)
        {
            string id = GetEquip(key);
            if (key == "left" && Equipment.IsTwoHanded(_editing.weaponId)) return "<b>Mão esquerda</b>\nA arma da mão direita é de duas mãos: a esquerda fica livre.";
            var it = ItemCatalog.Get(id);
            if (it != null) return $"<b>{it.displayName}</b>\n{it.Summary()}";
            var w = WeaponCatalog.Get(id);
            if (w != null) return $"<b>{w.displayName}</b> na mão esquerda\nGolpe extra junto com o ataque: {Tuning.Get().offhandDamageMult * 100:0}% do dano, na forma dela ({AttackShape.Describe(w)}).";
            return "Nada neste slot. Os itens melhores vêm nas expedições do Coop.";
        }

        /// <summary>Atualiza os rótulos dos slots e o peso. Arma de duas mãos limpa a esquerda.</summary>
        private void SyncEquip()
        {
            if (Equipment.IsTwoHanded(_editing.weaponId)) _editing.offhandId = "";
            foreach (var kv in _eqLbls)
                if (kv.Value != null)
                    kv.Value.text = kv.Key == "left" && Equipment.IsTwoHanded(_editing.weaponId) ? "— (duas mãos)" : ItemName(GetEquip(kv.Key));
            RefreshWeight();
            RefreshPreview();
        }

        private void RefreshWeight()
        {
            if (_eqWeightLbl != null)
            {
                var st = CurrentStats();
                int wt = Equipment.TotalWeight(Equipment.Of(_editing)), lim = Equipment.WeightLimit(st.VIT);
                _eqWeightLbl.text = wt > lim
                    ? $"Peso {wt} / {lim} — <color=#e86b5e>{wt - lim} acima: −{wt - lim} na andada e no Esquivar, −{(wt - lim) * 4}% de esquiva</color>"
                    : $"Peso {wt} / {lim}";
            }
        }

        private void StepSize(int dir)
        {
            if (PlayerProfile.IsLocked(_editSource)) return;
            _sizeIdx = (_sizeIdx + dir + SizeFootprints.Length) % SizeFootprints.Length;
            SyncSize();
        }

        private void SyncSize()
        {
            if (_sizeIdx < 0 || _sizeIdx >= SizeFootprints.Length) _sizeIdx = 2;
            if (_editing != null && _editing.stats != null) _editing.stats.Footprint = SizeFootprints[_sizeIdx];
            if (_sizeLbl != null) _sizeLbl.text = SizeNames[_sizeIdx];
            RefreshDerived();
            RefreshHoverInfo();
        }

        private string SizeHelp()
        {
            var sz = UnitSize.Of(SizeFootprints[_sizeIdx]);
            return $"<b>Tamanho — {sz.category}</b>\nOcupa {SizeFootprints[_sizeIdx]}×{SizeFootprints[_sizeIdx]} células.\n" +
                   $"Vida: ×{sz.hpPerVit:0.#} de HP por VIT.\nAlcance de ataque: {sz.reach:+0;-0;0} tiles.\n" +
                   $"Esquiva: ×{sz.dodge:0.##}.\nJogadores podem escolher de Tiny a Large.";
        }

        private void SyncWeapon()
        {
            var ws = WeaponCatalog.All();
            if (_weaponIdx < 0 || _weaponIdx >= ws.Length) _weaponIdx = 0;
            var w = ws[_weaponIdx];
            _editing.weaponId = w.id;
            // AttackRange da unidade = range da arma (senão nasce sem alcance de ataque)
            _editing.stats.AttackRange = w.range;
            if (_weaponLbl != null) _weaponLbl.text = w.displayName + (Equipment.IsTwoHanded(w) ? " (2 mãos)" : "");
            SyncEquip();
        }

        // =========================================================================
        // Confirmar
        // =========================================================================
        private void OnConfirm()
        {
            if (SumAttrs() != _budget) return;
            // Personagem travado (nível > 2): só os pontos mudam. Preserva nome/arma/equipamento/
            // aparência/nível/xp do original — senão o WhyEditBlocked recusa o save (bug: o nome
            // esvaziava no editor e virava auto-nome, criando um personagem novo em vez de atualizar).
            if (_editSource != null && PlayerProfile.IsLocked(_editSource))
            {
                _editing.presetName = _editSource.presetName;
                _editing.weaponId   = _editSource.weaponId;
                _editing.offhandId  = _editSource.offhandId ?? "";
                _editing.headId     = _editSource.headId ?? "";
                _editing.torsoId    = _editSource.torsoId ?? "";
                _editing.legsId     = _editSource.legsId ?? "";
                _editing.modelId    = _editSource.modelId ?? "";
                _editing.spritePath = _editSource.spritePath;
                _editing.level      = _editSource.level;
                _editing.xp         = _editSource.xp;
            }
            _editing.presetName = (_editing.presetName ?? "").Trim();
            if (_editing.presetName.Length == 0)
                _editing.presetName = _editSource != null ? _editSource.presetName : PlayerProfile.NextCharacterName();
            if (_editing.presetName.Length > PlayerProfile.MaxNameLength)
                _editing.presetName = _editing.presetName.Substring(0, PlayerProfile.MaxNameLength);

            // Garante que o AttackRange reflete a arma escolhida no envio
            var w = WeaponCatalog.Get(_editing.weaponId);
            if (w != null) _editing.stats.AttackRange = w.range;

            Debug.Log($"[Perfil] Personagem confirmado: {_editing.presetName} pts={SumAttrs()}/{_budget} arma={_editing.weaponId} aparência='{_editing.modelId}'");
            OnConfirmed?.Invoke(PlayerProfile.Clone(_editing));
        }

    }
}
