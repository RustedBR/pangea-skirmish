using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    /// <summary>
    /// Placas de vida desenhadas pela interface, presas acima de cada unidade (2026-11-13).
    /// Redesenho de 2026-12-05 (aprovado pelo Marcus no canvas): um container com ponta para a unidade, em
    /// dois estados. Compacto: nome, ação do tick em ícone ("1/2"), vida com as barreiras dos escudos
    /// (bege = físico, lilás = mágico), linha fina de Stamina e status só com ícone e ticks.
    /// Com o mouse por cima (ou selecionada): borda dourada e abre o nome da ação, os números de vida
    /// e barreiras, Mana e Stamina com números e o nome de cada status. Ao mirar um golpe num inimigo,
    /// a parte da barra que o golpe tira pisca (barreira física primeiro).
    /// </summary>
    public class UnitPlates : MonoBehaviour
    {
        private class Chip { public VisualElement root, icon; public Label name, val; }

        private class Plate
        {
            public VisualElement root, hpFill, hpTrail, phys, mag, prev, hpText, physIcon, magIcon,
                mpRow, mpFill, stRow, stFill, status, posture, act, actFill, actIcon, ini, iniIcon;
            public Label name, hp, physVal, magVal, mp, st, actText, iniText, threat;
            public readonly List<Chip> chips = new List<Chip>();
            public float trail = -1f, hold, act01;
            public bool open;
        }

        private struct StatusInfo
        {
            public string Icon, Name, Val; public Color Col;
            public StatusInfo(string icon, string name, string val, Color col) { Icon = icon; Name = name; Val = val; Col = col; }
        }

        private static readonly Color Gold = new Color32(0xF2, 0xB5, 0x44, 0xFF);
        private static readonly Color EnemyName = new Color32(0xFF, 0x73, 0x6B, 0xFF);
        private static readonly Color PhysCol = new Color32(0xC9, 0xA6, 0x6B, 0xFF);
        private static readonly Color MagCol = new Color32(0xA5, 0x8B, 0xFF, 0xFF);
        private static readonly Color MoveCol = new Color32(0x4A, 0x8F, 0xE3, 0xFF);
        private static readonly Color AttackCol = new Color32(0xE3, 0x57, 0x4A, 0xFF);
        private static readonly Color OtherCol = new Color32(0x8C, 0x85, 0x74, 0xFF);

        private VisualElement _layer;
        private readonly Dictionary<Unit, Plate> _plates = new Dictionary<Unit, Plate>();
        private static readonly Dictionary<string, Texture2D> _tex = new Dictionary<string, Texture2D>();
        private readonly List<StatusInfo> _status = new List<StatusInfo>();

        /// <summary>Quantas placas estão visíveis agora (testes).</summary>
        public int VisibleCount { get; private set; }
        public static UnitPlates Instance { get; private set; }

        public void Init(VisualElement hudRoot)
        {
            Instance = this;
            _layer = new VisualElement { name = "unit-plates", pickingMode = PickingMode.Ignore };
            _layer.AddToClassList("up-layer");
            hudRoot.Add(_layer);
            _layer.SendToBack();                 // embaixo de todos os painéis da HUD
            Unit.ScreenPlatesActive = true;
        }

        private void OnDestroy()
        {
            if (Instance == this) { Instance = null; Unit.ScreenPlatesActive = false; }
        }

        private static Texture2D Icon(string n)
        {
            if (string.IsNullOrEmpty(n)) return null;
            if (_tex.TryGetValue(n, out var t) && t != null) return t;
            t = Resources.Load<Texture2D>("UI/Icons/" + n);
            if (t != null) t.filterMode = FilterMode.Point;
            _tex[n] = t;
            return t;
        }

        private static VisualElement El(string cls, VisualElement parent)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            foreach (var c in cls.Split(' ')) e.AddToClassList(c);
            parent?.Add(e);
            return e;
        }

        private static Label Lbl(string cls, VisualElement parent)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            foreach (var c in cls.Split(' ')) l.AddToClassList(c);
            parent?.Add(l);
            return l;
        }

        private static void SetIcon(VisualElement e, string n) => e.style.backgroundImage = new StyleBackground(Icon(n));

        private Plate Build(Unit u)
        {
            var p = new Plate();
            p.root = El("up-plate", _layer);
            El("up-tip", p.root);
            var head = El("up-head", p.root);
            p.posture = El("up-icon", head);
            p.name = Lbl("up-name", head);
            p.name.style.color = u.armyColor ?? (u.team == Team.Player ? Gold : EnemyName);
            p.act = El("up-act", head);
            p.actFill = El("up-actfill", p.act);
            p.actIcon = El("up-icon up-icon--small", p.act);
            p.actText = Lbl("up-acttext", p.act);
            p.ini = El("up-act up-ini", head);   // iniciativa do round: ícone de AGI + número
            p.iniIcon = El("up-icon up-icon--small", p.ini); SetIcon(p.iniIcon, "agi");
            p.iniText = Lbl("up-acttext", p.ini);

            var hpBg = El("up-hpbg", p.root);
            p.hpTrail = El("up-hptrail", hpBg);
            p.hpFill = El("up-hpfill", hpBg);
            p.phys = El("up-seg", hpBg); p.phys.style.backgroundColor = PhysCol;
            p.mag = El("up-seg", hpBg); p.mag.style.backgroundColor = MagCol;
            p.prev = El("up-prev", hpBg);
            p.hpText = El("up-hptext", hpBg);
            p.hp = Lbl("up-hpnum", p.hpText);
            p.physIcon = El("up-icon up-icon--small up-hpicon", p.hpText); SetIcon(p.physIcon, "shield");
            p.physVal = Lbl("up-hpnum up-hpnum--phys", p.hpText);
            p.magIcon = El("up-icon up-icon--small up-hpicon", p.hpText); SetIcon(p.magIcon, "mdef");
            p.magVal = Lbl("up-hpnum up-hpnum--mag", p.hpText);

            p.mpRow = El("up-row", p.root);
            Lbl("up-rowname", p.mpRow).text = "MANA";
            var mpBg = El("up-barbg", p.mpRow); p.mpFill = El("up-mpfill", mpBg);
            p.mp = Lbl("up-small", p.mpRow);
            p.stRow = El("up-row", p.root);
            var stName = Lbl("up-rowname", p.stRow); stName.text = "STAMINA"; stName.style.color = Gold;
            var stBg = El("up-barbg", p.stRow); p.stFill = El("up-stfill", stBg);
            p.st = Lbl("up-small", p.stRow);

            p.status = El("up-status", p.root);
            // Etapa 11: a ameaça que este inimigo representa para você, presa na placa dele.
            p.threat = Lbl("up-threat", p.root);
            return p;
        }

        private void LateUpdate()
        {
            var cam = Camera.main;
            if (_layer == null || cam == null || _layer.panel == null) return;
            float scale = GameSettings.PlateScale;
            var seen = new HashSet<Unit>();
            int visible = 0;
            float blink = 0.55f + 0.45f * Mathf.Sin(Time.time * 9f);
            var hovered = Unit.HoveredUnit;
            var aiming = PlanningController.AimingAttacker;
            var me = PlanningController.ControlledUnit;   // quem é "você" no aviso de ameaça (etapa 11)

            foreach (var u in UnitRegistry.Tracked)
            {
                if (u == null || u.stats == null) continue;
                seen.Add(u);
                // Unidade escondida (ex.: aliado de treino fora da lição): sem placa.
                if (!u.gameObject.activeInHierarchy)
                {
                    if (_plates.TryGetValue(u, out var hiddenPlate)) hiddenPlate.root.style.display = DisplayStyle.None;
                    continue;
                }
                if (!_plates.TryGetValue(u, out var p)) { p = Build(u); _plates[u] = p; }
                if (u.IsDead) { p.root.style.display = DisplayStyle.None; continue; }

                Vector3 w = u.HeadWorld + Vector3.up * 0.15f;
                Vector3 vp = cam.WorldToViewportPoint(w);
                if (vp.z < 0f || vp.x < -0.1f || vp.x > 1.1f || vp.y < -0.1f || vp.y > 1.1f) { p.root.style.display = DisplayStyle.None; continue; }
                Vector2 pos = RuntimePanelUtils.CameraTransformWorldToPanel(_layer.panel, w, cam);
                p.root.style.display = DisplayStyle.Flex;
                p.root.style.left = pos.x; p.root.style.top = pos.y - 8f * scale;   // espaço para a ponta
                float shown = scale * UI.HudScale.Factor;
                p.root.style.scale = new Scale(new Vector3(shown, shown, 1f));
                visible++;

                // aberta com o mouse por cima ou selecionada
                bool open = hovered == u || u.IsSelectedNow;
                if (open != p.open)
                {
                    p.open = open;
                    p.root.EnableInClassList("up-plate--open", open);
                    if (open) p.root.BringToFront();   // a aberta fica por cima das vizinhas
                }

                // nome e postura
                // 2026-12-06: 👁 no nome de quem tem Visão arcana no planejamento (fera ou jogador): sinal de justiça.
                // Compara com o texto já convertido (TextIcons troca o símbolo por sprite) para não reescrever todo quadro.
                string nm = u.HasPlanningVision ? TextIcons.Apply("👁 " + u.unitName) : u.unitName;
                if (p.name.text != nm) { if (u.HasPlanningVision) p.name.enableRichText = true; p.name.text = nm; }
                string pi = PostureIcon(u.posture);
                p.posture.style.display = pi != null ? DisplayStyle.Flex : DisplayStyle.None;
                if (pi != null) SetIcon(p.posture, pi);

                UpdateAction(u, p);
                UpdateInitiative(u, p);
                UpdateHp(u, p, blink, aiming != null && hovered == u && aiming != u && aiming.team != u.team ? aiming : null);

                // Mana: aberta, ou sozinha piscando quando acaba. Stamina: sempre (fina no compacto).
                bool manaLow = u.stats.MaxMana > 0 && u.currentMana <= Mathf.CeilToInt(u.stats.MaxMana * 0.25f);
                bool stLow = u.currentStamina <= 1;
                p.mpRow.style.display = open || manaLow ? DisplayStyle.Flex : DisplayStyle.None;
                p.mpRow.style.opacity = manaLow && !open ? blink : 1f;
                p.stRow.style.opacity = stLow && !open ? blink : 1f;
                p.mpFill.style.width = new Length(u.stats.MaxMana > 0 ? 100f * u.currentMana / u.stats.MaxMana : 0f, LengthUnit.Percent);
                p.stFill.style.width = new Length(u.stats.MaxStamina > 0 ? 100f * u.currentStamina / u.stats.MaxStamina : 0f, LengthUnit.Percent);
                string mt = $"{u.currentMana}/{u.stats.MaxMana}", stt = $"{u.currentStamina}/{u.stats.MaxStamina}";
                if (p.mp.text != mt) p.mp.text = mt;
                if (p.st.text != stt) p.st.text = stt;

                UpdateStatus(u, p);
                UpdateThreat(u, p, me);
            }

            // unidades que saíram de cena
            var gone = new List<Unit>();
            foreach (var kv in _plates) if (!seen.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var u in gone) { _plates[u].root.RemoveFromHierarchy(); _plates.Remove(u); }
            VisibleCount = visible;
        }

        /// <summary>Número da iniciativa do round ao lado do nome; o 1º brilha, quem espera a vez fica apagado.</summary>
        private static void UpdateInitiative(Unit u, Plate p)
        {
            bool has = u.initiativeRoll >= 0;
            p.ini.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (!has) return;
            string txt = u.initiativeRevealed ? $"{u.initiativeRank + 1}º · {u.initiativeRoll}" : UnityEngine.Random.Range(1, 31).ToString();   // girando até a revelação (só visual)   // posição na ordem + rolagem
            if (p.iniText.text != txt) p.iniText.text = txt;
            var col = u.initiativeRank == 0 ? Gold : OtherCol;
            p.ini.style.borderTopColor = p.ini.style.borderBottomColor = p.ini.style.borderLeftColor = p.ini.style.borderRightColor = col;
            p.ini.style.backgroundColor = new Color(0.110f, 0.078f, 0.047f, 0.9f);
            p.ini.style.opacity = u.initiativeWaiting && u.initiativeRevealed ? 0.65f : 1f;
            // Pulso na revelação: o número cresce e volta ao normal em ~0,9 s.
            float k = u.initiativeRevealed ? (Time.time - u.initiativeRevealTime) / 0.9f : 1f;
            float sc = k >= 0f && k < 1f ? 1f + 0.9f * Mathf.Sin(Mathf.PI * k) : 1f;
            p.ini.style.transformOrigin = new TransformOrigin(Length.Percent(0), Length.Percent(50));
            p.ini.style.scale = new Scale(new Vector2(sc, sc));
        }

        /// <summary>Selo da ação do tick: ícone e "1/2" no compacto; nome da ação e "tick 1/2" aberta. A faixa enche até a ação sair.</summary>
        private static void UpdateAction(Unit u, Plate p)
        {
            bool has = u.queue.Count > 0;
            p.act.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (!has) { p.act01 = 0f; return; }
            var a = u.queue[0];
            string icon, name; Color col;
            if (a.IsReaction) { icon = "dodge"; name = "Reação"; col = new Color32(0x2E, 0x7D, 0x73, 0xFF); }
            else if (a.IsLost) { icon = "act_wait"; name = "Tempo perdido"; col = OtherCol; }
            else switch (a.Type)
            {
                case ActionType.Move:        icon = "act_move"; name = "Andar"; col = MoveCol; break;
                case ActionType.Attack:      icon = "act_attack"; name = a.IsBonus ? "Golpear" : "Atacar"; col = AttackCol; break;
                case ActionType.Spell:
                    var d = a.Spell.Def;
                    icon = "act_spell"; name = d != null ? d.displayName : "Magia";
                    col = d != null ? ElementInfo.Color(d.PrimaryElement) : MagCol; break;
                case ActionType.Concentrate: icon = "act_concentrate"; name = "Concentrar"; col = MagCol; break;
                case ActionType.Breathe:     icon = "act_breathe"; name = "Respirar"; col = Gold; break;
                case ActionType.UseItem:     icon = "chest"; name = "Poção"; col = OtherCol; break;
                default:                     icon = "act_wait"; name = "Esperar"; col = OtherCol; break;
            }
            int n = Mathf.Max(1, a.Duration), k = Mathf.Clamp(a.Elapsed + 1, 1, n);
            string txt = p.open ? $"{name} · ação {k}/{n}" : $"{k}/{n}";
            if (p.actText.text != txt) p.actText.text = txt;
            SetIcon(p.actIcon, icon);
            p.act.style.borderTopColor = p.act.style.borderBottomColor = p.act.style.borderLeftColor = p.act.style.borderRightColor = col;
            p.act.style.backgroundColor = Color.Lerp(new Color(0.110f, 0.078f, 0.047f), col, 0.22f);
            p.actFill.style.backgroundColor = new Color(col.r, col.g, col.b, 0.55f);
            // anda até o fim do tick atual (k/n) sem pular: no tempo da tela, não muda a regra
            float target = (float)k / n;
            p.act01 = target < p.act01 - 0.01f ? 0f : Mathf.MoveTowards(p.act01, target, Time.deltaTime * 1.5f);
            p.actFill.style.width = new Length(p.act01 * 100f, LengthUnit.Percent);
        }

        /// <summary>Vida, barreiras (bege físico, lilás mágico), rastro do dano e a prévia do golpe mirado.</summary>
        private static void UpdateHp(Unit u, Plate p, float blink, Unit aimer)
        {
            var T = Tuning.Get();
            int max = Mathf.Max(1, u.stats.MaxHP), hp = Mathf.Max(0, u.currentHP);
            int phys = Mathf.Max(0, u.physBarrier), mag = Mathf.Max(0, u.magicBarrier);
            float total = Mathf.Max(max, hp + phys + mag);
            float Pct(float v) => 100f * v / total;

            // rastro: segura um instante e desce até a vida nova
            if (p.trail < 0f || hp >= p.trail) { p.trail = hp; p.hold = 0f; }
            else { if (p.hold <= 0f) p.hold = 0.35f; p.hold -= Time.deltaTime; if (p.hold <= 0f) p.trail = Mathf.MoveTowards(p.trail, hp, Time.deltaTime * max * 0.9f); }

            float ratio = (float)hp / max;
            p.hpFill.style.width = new Length(Pct(hp), LengthUnit.Percent);
            p.hpTrail.style.width = new Length(Pct(p.trail), LengthUnit.Percent);
            Color hc = ratio > T.hpBarYellowThreshold ? (Color)new Color32(0x5A, 0xD1, 0x8A, 0xFF)
                     : ratio > T.hpBarRedThreshold ? Gold : (Color)new Color32(0xFF, 0x5A, 0x5A, 0xFF);
            if (ratio <= T.hpBarRedThreshold) hc = Color.Lerp(hc, Color.white, 0.4f * (1f - blink));
            p.hpFill.style.backgroundColor = hc;
            p.phys.style.display = phys > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            p.phys.style.left = new Length(Pct(hp), LengthUnit.Percent);
            p.phys.style.width = new Length(Pct(phys), LengthUnit.Percent);
            p.mag.style.display = mag > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            p.mag.style.left = new Length(Pct(hp + phys), LengthUnit.Percent);
            p.mag.style.width = new Length(Pct(mag), LengthUnit.Percent);

            // prévia: golpe físico gasta a barreira bege antes da vida
            if (aimer != null)
            {
                int dmg = Mathf.Max(0, AttackResolver.PowerDamage(aimer, false, 0));
                int fromPhys = Mathf.Min(dmg, phys), toHp = Mathf.Min(hp, dmg - fromPhys);
                p.prev.style.display = toHp + fromPhys > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                p.prev.style.left = new Length(Pct(hp - toHp), LengthUnit.Percent);
                p.prev.style.width = new Length(Pct(toHp + fromPhys), LengthUnit.Percent);
                p.prev.style.opacity = 0.45f + 0.5f * (0.5f + 0.5f * Mathf.Sin(Time.time * 9f));
            }
            else p.prev.style.display = DisplayStyle.None;

            string ht = $"{hp}/{max}";
            if (p.hp.text != ht) p.hp.text = ht;
            p.physIcon.style.display = p.physVal.style.display = phys > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            p.magIcon.style.display = p.magVal.style.display = mag > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            p.physVal.text = phys.ToString(); p.magVal.text = mag.ToString();
        }

        /// <summary>Status em chips da cor do elemento: ícone e ticks no compacto; nome e duração aberta.</summary>
        private void UpdateStatus(Unit u, Plate p)
        {
            _status.Clear();
            Color fire = ElementInfo.Color(SpellElement.Fire), water = ElementInfo.Color(SpellElement.Water),
                  air = ElementInfo.Color(SpellElement.Air), magic = ElementInfo.Color(SpellElement.Magic);
            if (u.burningTicks > 0) _status.Add(new StatusInfo("burn", "Queimando", $"{u.burningTicks}t", fire));
            if (u.soakedTicks > 0) _status.Add(new StatusInfo("soaked", "Encharcado", $"{u.soakedTicks}t", water));
            if (u.stoneSkinTicks > 0) _status.Add(new StatusInfo("shield", "Escudo físico", $"{u.stoneSkinTicks}t", PhysCol));
            if (u.magicShieldTicks > 0) _status.Add(new StatusInfo("mdef", "Escudo mágico", $"{u.magicShieldTicks}t", MagCol));
            if (u.perfectDodges > 0) _status.Add(new StatusInfo("dodge", "Esquiva perfeita", $"×{u.perfectDodges} · {u.perfectTicks}t", water));
            if (u.flowTicks > 0) _status.Add(new StatusInfo("wind", "Fluxo", $"{u.flowTicks}t", water));
            if (u.furyReady > 0f) _status.Add(new StatusInfo("fury", "Fúria", "próx. golpe", fire));
            if (u.curveReady) _status.Add(new StatusInfo("eye", "Teleguiado", "próx. tiro", air));
            if (u.trueAimCrit > 0f) _status.Add(new StatusInfo("eye", "Olho certeiro", "próx. golpe", air));
            if (u.foresightTicks > 0) _status.Add(new StatusInfo("cast", "Visão arcana", $"{u.foresightTicks}t", magic));
            else if (u.foresightPlans > 0) _status.Add(new StatusInfo("eye", "Visão arcana", "vê o planejamento", magic));   // 2026-12-06
            if (u.blockFlat > 0) _status.Add(new StatusInfo("def", "Bloqueando", $"{u.blockFlat}", PhysCol));
            if (u.dodgeReactTiles > 0) _status.Add(new StatusInfo("dodge", "Esquivando", "", water));
            if (u.IsDulled) _status.Add(new StatusInfo("dulled", "Embotado", "", OtherCol));

            p.status.style.display = _status.Count > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            while (p.chips.Count < _status.Count)
            {
                var c = new Chip { root = El("up-chip", p.status) };
                c.icon = El("up-icon up-icon--small", c.root);
                c.name = Lbl("up-chipname", c.root);
                c.val = Lbl("up-chipval", c.root);
                p.chips.Add(c);
            }
            for (int i = 0; i < p.chips.Count; i++)
            {
                var c = p.chips[i];
                bool on = i < _status.Count;
                c.root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                if (!on) continue;
                var s = _status[i];
                SetIcon(c.icon, s.Icon);
                if (c.name.text != s.Name) c.name.text = s.Name;
                // compacto: só os ticks que faltam ("×2 · 8t" → "8"; "próx. tiro" some)
                string last = s.Val.Contains(" ") ? s.Val.Substring(s.Val.LastIndexOf(' ') + 1) : s.Val;
                string v = p.open ? s.Val : last.Length > 1 && last.EndsWith("t") && char.IsDigit(last[0]) ? last.TrimEnd('t') : "";
                if (c.val.text != v) c.val.text = v;
                c.val.style.display = string.IsNullOrEmpty(v) ? DisplayStyle.None : DisplayStyle.Flex;
                c.root.style.borderTopColor = c.root.style.borderBottomColor = c.root.style.borderLeftColor = c.root.style.borderRightColor = s.Col;
                c.root.style.backgroundColor = Color.Lerp(new Color(0.110f, 0.078f, 0.047f), s.Col, 0.2f);
                c.val.style.color = Color.Lerp(s.Col, Color.white, 0.55f);
            }
        }

        // Etapa 11 (2026-12-13): o que este inimigo ameaça VOCÊ — o aviso que o redesenho pede preso na placa.
        // Só no planejamento (quem comanda é PlanningController.ControlledUnit) e só para hostis.
        // Conhecido: "ataca você na ação N" (a ação em curso dele, ou qualquer uma com Visão arcana).
        // Sem informação: só "alcança você", pela mesma conta de alcance do aviso do planejamento.
        private static readonly Color ThreatDanger = new Color32(0xFF, 0x6B, 0x63, 0xFF);
        private static readonly Color ThreatNear = new Color32(0xC9, 0xA6, 0x6B, 0xFF);

        private static void UpdateThreat(Unit u, Plate p, Unit me)
        {
            if (p.threat == null) return;
            if (me == null || me.IsDead || u == me || !u.IsHostileTo(me))
            { p.threat.style.display = DisplayStyle.None; return; }

            bool seeAll = me.HasPlanningVision && Tuning.Get().visionShowsPlanning;
            int tick = EnemyIntel.AttackTick(u, me, seeAll);
            string txt = null;
            Color col = ThreatDanger;
            if (tick > 0) txt = $"ataca você na ação {tick}";
            else if (me.stats != null && u.stats != null
                     && GridManager.FootprintGap(me.anchor, me.stats.Footprint, u.anchor, u.stats.Footprint) <= u.EffectiveAttackRange)
            { txt = "alcança você"; col = ThreatNear; }

            if (txt == null) { p.threat.style.display = DisplayStyle.None; return; }
            if (p.threat.text != txt) p.threat.text = txt;
            p.threat.style.color = col;
            p.threat.style.display = DisplayStyle.Flex;
        }

        private static string PostureIcon(Posture p)
        {
            switch (p)
            {
                case Posture.Aggressive:   return "p_aggressive";
                case Posture.Defensive:    return "p_defensive";
                case Posture.Agile:        return "p_agile";
                case Posture.Focused:      return "p_focused";
                case Posture.Concentrated: return "p_concentrated";
                case Posture.Serene:       return "p_serene";
                default:                   return null;
            }
        }
    }
}
