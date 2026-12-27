// BattleHUD.Drafts.cs
// Linhas de Visão arcana ao vivo na barra de ticks (2026-12-06): feras pensando e rascunhos de outros jogadores.
// Só exibição: um PlanDraft nunca é aplicado a uma Unit. Regras (DECISIONS/críticas do design):
// - o conjunto de fileiras é fixo no começo do planejamento (placeholders), a SUA fileira fica embaixo;
// - fileiras de visão compactas, com limite (visionMaxRows) e resumo "+N";
// - blocos com chave estável (draft:{uid}:{id}); troca = fantasma + bloco novo (crossfade na mesma coluna);
//   espaçador compensatório mantém a soma dos flex-grow igual a cols durante a animação;
// - fantasmas, entradas e pulso são DADOS (recriados a cada montagem), o pulso é uma classe USS;
// - blocos tocáveis mostram o detalhe no tooltip da HUD (hover no PC, toque no celular) e nunca abrem o menu do plano.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace PangeaSkirmish
{
    public partial class BattleHUD
    {
        // ── Estado (tudo dado: a barra pode ser refeita a qualquer momento) ──
        private readonly Dictionary<uint, PlanDraft> _drafts = new Dictionary<uint, PlanDraft>();
        private readonly HashSet<uint> _draftRowSet = new HashSet<uint>();      // fileiras fixas deste planejamento
        private bool _draftRowSetValid;
        private readonly HashSet<uint> _draftHidden = new HashSet<uint>();      // passaram do limite (vão no "+N")
        private int _draftLatestRound = int.MinValue;
        private struct DraftGhost
        {
            public int col, ticks; public Color color; public string icon; public float t0;
            public bool swapped;   // troca no lugar (bloco novo do mesmo tamanho): não precisa de espaçador
            public int afterId;    // 1º bloco mantido depois dele (o espaçador entra antes dele); −1 = cauda
        }
        private readonly Dictionary<uint, List<DraftGhost>> _draftGhosts = new Dictionary<uint, List<DraftGhost>>();
        private readonly Dictionary<string, float> _draftFadeIn = new Dictionary<string, float>();   // troca no lugar: entra por opacidade
        private readonly Dictionary<uint, float> _draftLockedAt = new Dictionary<uint, float>();     // brilho de 300 ms ao travar
        private readonly Dictionary<uint, List<Action>> _draftSteps = new Dictionary<uint, List<Action>>();
        private readonly Dictionary<uint, float> _draftRowAt = new Dictionary<uint, float>();
        private readonly HashSet<uint> _draftRowPending = new HashSet<uint>();
        private IVisualElementScheduledItem _draftTipHide;
        private bool _aiThinking;

        private const float DraftRowMinInterval = 0.15f;   // no máximo uma montagem por fileira a cada 150 ms
        private const float DraftFlashSeconds = 0.3f;
        private const float DraftPulsePeriod = 0.6f;
        public const string AiThinkingText = "Inimigos pensando…";
        private static Color DraftPurple => new Color(0.60f, 0.52f, 1f);
        private static Color DraftTeal => new Color(0.37f, 0.78f, 0.69f);
        private static Color DraftRed => new Color(1f, 0.45f, 0.42f);

        // ───────────────────────────────────────────── API pública

        /// <summary>Mostra/atualiza o rascunho de uma unidade (ignora Rev ≤ atual e não-travado depois de travado).</summary>
        public void SetDraftPlan(Unit u, PlanDraft d)
        {
            if (d == null) return;
            uint id = d.UnitId != 0 ? d.UnitId : UnitRegistry.GetId(u);
            if (id == 0) return;
            if (u == null) u = UnitRegistry.Get(id);
            if (_drafts.TryGetValue(id, out var old) && old != null)
            {
                if (d.RoundNum < old.RoundNum) return;
                if (d.RoundNum == old.RoundNum)
                {
                    if (d.Rev <= old.Rev) return;
                    if (old.Locked && !d.Locked && old.Source == DraftSource.AiThinking) return;   // IA travada não destrava
                }
                else old = null;   // rodada nova: nada para animar contra
            }
            d = d.Clone();
            d.UnitId = id;
            bool noIds = false;
            for (int i = 0; i < d.Blocks.Count; i++) if (d.Blocks[i].Id == 0) { noIds = true; break; }
            if (noIds) d.AssignIds();
            if (d.RoundNum > _draftLatestRound) _draftLatestRound = d.RoundNum;
            if (old != null) DiffDraft(id, old, d);
            if (d.Locked && (old == null || !old.Locked)) _draftLockedAt[id] = Time.unscaledTime;
            // 2026-12-06: chegou a foto travada da IA — fera que ficou sem rascunho travado (fora do resultado: legado)
            // deixa de mostrar "pensando…" para sempre.
            bool relock = d.Locked && d.Source == DraftSource.AiThinking && d.RoundNum > _draftAiLockedRound;
            if (relock) _draftAiLockedRound = d.RoundNum;
            bool newRow = !_draftRowSet.Contains(id);
            _drafts[id] = d;
            _draftRowSet.Add(id);
            if (relock && _ticksBar != null && _ticksBar.panel != null)
            {
                // A foto travada chega fera a fera na mesma chamada: confere as que ficaram de fora um instante depois.
                _ticksBar.schedule.Execute(() =>
                {
                    if (!TimelinePlanning || _tlUnits == null) return;
                    var others = new List<uint>();
                    foreach (var rid in _draftRowSet)
                    {
                        if (!_rowEls.ContainsKey(rid)) continue;
                        var ru = UnitRegistry.Get(rid);
                        if (ru == null || !IsAiUnit(ru)) continue;
                        if (_drafts.TryGetValue(rid, out var rd) && rd != null && rd.Locked) continue;
                        others.Add(rid);
                    }
                    foreach (var rid in others) RequestDraftRow(rid);
                }).StartingIn(50);
            }
            if (!TimelinePlanning || _tlUnits == null || _ticksBar == null) return;
            if (_rowCtx != null && u != null && !ShowDraft(u, _rowCtx)) return;   // sem visão: guarda, não desenha
            if (_draftHidden.Contains(id)) return;                                 // está no "+N"
            if (newRow || !_rowEls.ContainsKey(id)) { RebuildTickRows(); return; } // conjunto de fileiras mudou
            RequestDraftRow(id);
        }

        /// <summary>
        /// Apaga todas as linhas de rascunho (início do planejamento / execução do round). Quem chama no começo do
        /// planejamento deve, depois, reenviar o que o DraftStream já tem da rodada nova (rascunho que chegou cedo).
        /// </summary>
        public void ClearDraftPlans()
        {
            _drafts.Clear();
            _draftLatestRound = int.MinValue;
            _draftRowSet.Clear();
            _draftRowSetValid = false;
            _draftHidden.Clear();
            _draftGhosts.Clear();
            _draftFadeIn.Clear();
            _draftLockedAt.Clear();
            _draftRowPending.Clear();
            _draftAiLockedRound = int.MinValue;
            HideDraftTip();
            if (_tlUnits != null && _ticksBar != null) RebuildTickRows();
        }

        /// <summary>Aviso "Inimigos pensando…" (via RefreshWaitingNames com a flag _aiThinking; não ShowPlanNote).</summary>
        public void SetAiThinking(bool on)
        {
            if (_aiThinking == on) return;
            _aiThinking = on;
            // RoundManager.RefreshWaitingNames lê AiThinking/AppendAiThinking e redesenha o texto de espera.
            var rm = UnityEngine.Object.FindFirstObjectByType<RoundManager>();
            if (rm != null) rm.RefreshWaitingNames();
        }

        /// <summary>A IA do host ainda está pensando depois do fechamento (para o texto de espera).</summary>
        public bool AiThinking => _aiThinking;

        /// <summary>Acrescenta "Inimigos pensando…" ao texto (de espera ou de progresso) quando a IA está pensando.</summary>
        public string AppendAiThinking(string text)
        {
            if (!_aiThinking) return text ?? "";
            return string.IsNullOrEmpty(text) ? AiThinkingText : text + "\n" + AiThinkingText;
        }

        // ───────────────────────────────────────────── fileiras

        /// <summary>Predicado ÚNICO da fileira de rascunho (independe de inimigo/aliado). Esc nunca mostra rascunhos.</summary>
        private bool ShowDraft(Unit u, RowCtx c)
        {
            if (c == null || !c.planPhase || ShowsOthers || u == null || u.IsDead || IsMineRow(u) || u == c.planUnit) return false;
            if (!(c.visionPlan || (c.TB.visionDraftsToAllies && IsAllyRow(u, c)))) return false;
            uint id = UnitRegistry.GetId(u);
            return id != 0 && (_drafts.ContainsKey(id) || _draftRowSet.Contains(id));
        }

        private static bool IsAiUnit(Unit u) => BeastAI.Controls(u) || BattleScenario.IsBot(u);

        /// <summary>Quem pode ganhar rascunho neste planejamento: feras espertas e outros jogadores que planejam.</summary>
        private static bool DraftEligible(Unit u)
        {
            if (u == null || u.IsDead) return false;
            if (BattleScenario.IsBot(u)) return !u.IsBusy && u.CanPlanThisRound;
            if (BeastAI.Controls(u)) return BeastAI.IsSmartPlanned(u);
            // 2026-12-06: dono que caiu (na lista de quedas e fora dos slots) nunca manda rascunho — sem placeholder eterno
            return RuntimeMultiplayerSession.IsMultiplayer && !u.IsBusy && u.CanPlanThisRound && OwnerPresent(u.ownerId);
        }

        /// <summary>O dono ainda está na sala (não caiu / não foi trocado pela IA)? Na dúvida, true.</summary>
        private static bool OwnerPresent(ulong ownerId)
        {
            var rm = RoomManager.Instance;
            if (rm == null) return true;
            var sync = LockstepBattleSync.Instance;
            if (sync != null && sync.IsServer && sync.IsAiOwner(ownerId)) return false;
            try
            {
                foreach (var sl in rm.Slots) if (sl.ClientId == ownerId) return true;
                foreach (var d in rm.Dropped) if (d.OldClientId == ownerId) return false;
            }
            catch (Exception) { /* listas de rede ainda não prontas */ }
            return true;
        }

        /// <summary>Conjunto fixo de fileiras (placeholders) no começo do planejamento.</summary>
        private void BuildDraftRowSet(RowCtx c)
        {
            // Rascunhos de rodadas antigas não entram (os da rodada nova que chegaram antes ficam).
            var stale = new List<uint>();
            foreach (var kv in _drafts) if (kv.Value == null || kv.Value.RoundNum < _draftLatestRound) stale.Add(kv.Key);
            foreach (var k in stale) { _drafts.Remove(k); _draftGhosts.Remove(k); _draftLockedAt.Remove(k); }
            _draftRowSet.Clear();
            foreach (var u in _tlUnits)
            {
                if (u == null || u.IsDead || IsMineRow(u) || u == c.planUnit) continue;
                if (!DraftEligible(u)) continue;
                uint id = UnitRegistry.GetId(u);
                if (id != 0) _draftRowSet.Add(id);
            }
            foreach (var k in _drafts.Keys) _draftRowSet.Add(k);
            _draftRowSetValid = true;
        }

        /// <summary>Round cuja foto TRAVADA da IA já chegou (fera sem rascunho travado nele = sem plano: instinto).</summary>
        private int _draftAiLockedRound = int.MinValue;

        private bool AiLockedNow => _draftAiLockedRound != int.MinValue && _draftAiLockedRound >= _draftLatestRound;

        private string DraftPlaceholderText(Unit u) => IsAiUnit(u) ? (AiLockedNow ? "– instinto" : "◈ pensando…") : "✎ aguardando rascunho";

        private string DraftStateText(PlanDraft d)
        {
            bool ai = d.Source == DraftSource.AiThinking;
            if (d.Locked) return ai ? "✓ decidido" : "✓ confirmou";
            if (ai && _draftAiLockedRound != int.MinValue && _draftAiLockedRound >= d.RoundNum) return "– instinto";
            return ai ? "◈ pensando…" : "✎ rascunho";
        }

        private static string FairnessLine(Unit u)
        {
            if (u == null || !IsAiUnit(u)) return "";
            return u.HasPlanningVision ? "A fera vê seu rascunho." : "A fera só usa o que está visível.";
        }

        /// <summary>Classes da fileira: pensando (pulsa), aguardando, rascunho humano, travada (contorno sólido + brilho).</summary>
        private void MarkDraftRowState(VisualElement row, Unit u, PlanDraft d)
        {
            row.AddToClassList("bh-draft-row");
            if (d == null) row.AddToClassList(IsAiUnit(u) ? "bh-draft-thinking" : "bh-draft-waiting");
            else if (d.Locked) row.AddToClassList("bh-draft-locked");
            else if (d.Source == DraftSource.AiThinking) row.AddToClassList("bh-draft-thinking");
            else row.AddToClassList("bh-draft-human");
            // 2026-12-06: a fileira refeita (foto da IA a cada ~300 ms) já nasce na fase atual do pulso/brilho — senão
            // cada montagem reiniciava a transição de opacidade e o pulso tremia.
            uint id = UnitRegistry.GetId(u);
            ApplyDraftPulse(row, id, Time.unscaledTime);
        }

        private void ApplyDraftPulse(VisualElement row, uint id, float now)
        {
            bool phase = ((int)(now / DraftPulsePeriod) & 1) == 1;
            row.EnableInClassList("bh-draft-pulse", phase && row.ClassListContains("bh-draft-thinking"));
            row.EnableInClassList("bh-draft-flash", _draftLockedAt.TryGetValue(id, out var t) && now - t < DraftFlashSeconds);
        }

        /// <summary>Coluna do nome da fileira de rascunho: glifo da postura + nome; toque/hover mostra estado e postura.</summary>
        private void DecorateDraftName(Unit u, PlanDraft d, VisualElement nameCol, bool enemy)
        {
            var sb = new StringBuilder();
            sb.Append(u.unitName).Append(": ").Append(d != null ? DraftStateText(d) : DraftPlaceholderText(u));
            if (d != null)
            {
                var chip = new Label(PostureRules.Glyph(d.Posture)) { pickingMode = PickingMode.Ignore, name = "draft-posture" };
                chip.AddToClassList("bh-draft-posture");
                chip.style.width = Length.Percent(20); chip.style.flexShrink = 0;
                chip.style.unityTextAlign = TextAnchor.MiddleCenter;   // fonte no USS (.bh-draft-posture)
                chip.style.color = enemy ? DraftRed : DraftTeal;
                nameCol.Add(chip);
                sb.Append("\nPostura: ").Append(PostureRules.Glyph(d.Posture)).Append(' ').Append(PostureRules.Name(d.Posture))
                  .Append(" (").Append(PostureRules.Effect(d.Posture)).Append(')');
                if (d.Source == DraftSource.AiThinking && !d.Locked) sb.Append($"\nConfiança: {Mathf.Clamp(d.ConfidencePct, 0, 100)}%");
                if (!string.IsNullOrEmpty(d.Note)) sb.Append('\n').Append(d.Note);
            }
            string fair = FairnessLine(u);
            if (fair.Length > 0) sb.Append('\n').Append(fair);
            MakeDraftPickable(nameCol, sb.ToString());
        }

        /// <summary>"+N" quando há mais fileiras de visão do que o limite (a barra não cobre o mapa).</summary>
        private VisualElement DraftSummaryRow(List<string> names)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore, name = "draft-summary" };
            row.AddToClassList("bh-tick-row"); row.AddToClassList("bh-draft-summary");
            row.style.flexDirection = FlexDirection.Row; row.style.alignItems = Align.Center; row.style.marginBottom = 2;
            var n = new Label("+" + names.Count) { pickingMode = PickingMode.Ignore };
            NameColumn(n);
            n.style.fontSize = Fs(13); n.style.color = DraftPurple; n.style.unityFontStyleAndWeight = FontStyle.Bold;
            row.Add(n);
            var txt = new Label(string.Join(", ", names)) { pickingMode = PickingMode.Ignore };
            txt.style.flexGrow = 1; txt.style.flexBasis = 0; txt.style.fontSize = Fs(13); txt.style.overflow = Overflow.Hidden;
            txt.style.whiteSpace = WhiteSpace.NoWrap; txt.style.textOverflow = TextOverflow.Ellipsis;
            txt.style.color = new Color(0.725f, 0.663f, 0.541f);
            row.Add(txt);
            MakeDraftPickable(row, $"Mais {names.Count} com Visão arcana: " + string.Join(", ", names));
            return row;
        }

        // ───────────────────────────────────────────── trilho do rascunho

        /// <summary>
        /// Blocos do rascunho na faixa. Soma dos flex-grow fica = cols do começo ao fim da animação: blocos novos
        /// crescem do 0, o resto também, e o que sumiu (inclusive o que ficou além da régua) vira um espaçador que
        /// encolhe no mesmo tempo/curva. Troca no mesmo lugar e mesmo tamanho = crossfade (sem mexer na largura).
        /// </summary>
        private int BuildDraftTrack(Unit u, PlanDraft d, RowCtx c, VisualElement track, VisualElement row, string uid, int used, bool enemy)
        {
            int cols = c.cols, R = c.R;
            uint uidN = d.UnitId;
            float now = Time.unscaledTime;
            float swap = Mathf.Max(0.05f, c.TB.visionDraftSwapSeconds);
            bool ai = d.Source == DraftSource.AiThinking;
            Color line = ai ? DraftPurple : enemy ? DraftRed : DraftTeal;
            float conf = ai && !d.Locked ? Mathf.Clamp01(d.ConfidencePct / 100f) : 1f;
            float baseOp = 0.55f + 0.45f * conf;
            var steps = new List<Action>();
            _draftSteps[uidN] = steps;
            MarkDraftRowState(row, u, d);

            float sumFrom = used;   // o que já está na faixa (planejando: nada) não anima
            // 2026-12-06: os segmentos entram na faixa DEPOIS (lista), para o espaçador de cada bloco removido ficar na
            // coluna dele (blocos mantidos depois não pulam para a esquerda num quadro).
            var pending = new List<(VisualElement seg, int w, string key, bool enter, int blockId)>();
            void PutD(VisualElement seg, int w, string key, bool enter, int blockId = -1)
            {
                int s0 = used, e0 = used + w;
                if (c.flagCross && e0 > R && s0 < cols) CarryStripe(seg, w > 0 ? (float)(R - s0) / w : 0f);
                sumFrom += GrowFrom(key, Mathf.Max(1, w), enter);
                pending.Add((seg, w, key, enter, blockId));
                used += w;
            }

            if (d.StartTick > 0 && used < cols)
            {   // ticks já tomados antes do plano (custo de reação/tempo perdido do round anterior)
                int cd = Mathf.Min(d.StartTick, cols - used);
                var carried = MakeSegment(cd, TlReact, "", false);
                carried.name = "draft-carried";
                Iconize(carried, cd, "", "dodge");
                carried.style.opacity = 0.7f;
                PutD(carried, cd, uid + ":dcarried", true);
            }

            var keys = new HashSet<string>();
            foreach (var b in d.Blocks)
            {
                if (used >= cols) break;
                int full = Mathf.Max(1, b.Ticks);
                int w = Mathf.Min(full, cols - used);
                SpellDef sp = b.Type == ActionType.Spell && !string.IsNullOrEmpty(b.SpellId) ? SpellCatalog.Get(b.SpellId) : null;
                Unit target = b.TargetUnitId != 0 ? UnitRegistry.Get(b.TargetUnitId) : null;
                var seg = MakeSegment(w, SegColor(b.Type, b.Bonus, sp), "", false);
                seg.name = "draft-block";
                seg.AddToClassList("bh-draft-block");
                Iconize(seg, w, "", IconFor(b.Type, sp), b.Power, w >= full && (b.Type == ActionType.Attack || b.Type == ActionType.Spell));
                Outline(seg, line, d.Locked ? 2 : 1);
                seg.style.borderLeftWidth = seg.style.borderRightWidth = 0;   // borda lateral somaria fora da proporção da régua
                if (!ai && !d.Locked) Stripes(seg, new Color(1f, 1f, 1f, 0.10f));   // rascunho humano: tracejado
                if (b.Carried)
                {
                    var cin = IconImage("round_next", 12); cin.style.position = Position.Absolute;
                    cin.style.left = Length.Percent(2); cin.style.top = Length.Percent(4);
                    seg.Add(cin);
                }
                AddDraftBadges(seg, b, target);
                MakeDraftPickable(seg, DraftBlockText(u, d, b, sp, target, full));

                string key = "draft:" + uid + ":" + b.Id;
                for (int n = 1; !keys.Add(key); n++) key = "draft:" + uid + ":" + b.Id + "#" + n;   // dedupe na fileira
                if (_draftFadeIn.TryGetValue(key, out float ft) && now - ft < swap)
                {
                    var segRef = seg; float t0 = ft, op = baseOp;
                    Action step = () => segRef.style.opacity = op * Mathf.Clamp01((Time.unscaledTime - t0) / swap);
                    step(); steps.Add(step);
                }
                else seg.style.opacity = baseOp;
                PutD(seg, w, key, true, b.Id);
            }

            // Resto da faixa (estado da fileira) + espaçador compensatório antes dele.
            VisualElement rest = null; int restW = 0; string restKey = uid + ":rest";
            if (used < cols)
            {
                restW = cols - used;
                rest = MakeSegment(restW, TlEmpty, DraftStateText(d), false);
                var l = (Label)rest.ElementAt(0);
                l.style.color = d.Locked ? new Color(0.52f, 0.90f, 0.60f) : new Color(0.72f, 0.66f, 1f);
                l.style.fontSize = Fs(13);
                sumFrom += GrowFrom(restKey, restW, true);
            }
            float deficit = cols - sumFrom;
            bool spacers = deficit > 0.01f && _growSeconds > 0.01f;
            // Espaçadores no lugar dos blocos removidos (antes do 1º bloco mantido depois de cada um); a sobra vai na
            // cauda. A soma de todos = déficit, então a soma dos flex-grow continua = cols durante a animação.
            var before = new Dictionary<int, float>();
            if (spacers && _draftGhosts.TryGetValue(uidN, out var gls))
                foreach (var g in gls)
                {
                    if (g.swapped || now - g.t0 >= swap || g.afterId < 0 || deficit <= 0.01f) continue;
                    float take = Mathf.Min(deficit, Mathf.Max(1, g.ticks));
                    before[g.afterId] = (before.TryGetValue(g.afterId, out var acc) ? acc : 0f) + take;
                    deficit -= take;
                }
            foreach (var pd in pending)
            {
                if (pd.blockId >= 0 && before.TryGetValue(pd.blockId, out var sg) && sg > 0.01f) track.Add(DraftSpacer(sg));
                track.Add(pd.seg);
                AnimateGrow(pd.seg, pd.key, Mathf.Max(1, pd.w), pd.enter);
            }
            // blocos removidos cujo "depois" não está mais na faixa (passou da régua): também na cauda
            foreach (var kv in before) { bool placed = false; foreach (var pd in pending) if (pd.blockId == kv.Key) { placed = true; break; } if (!placed) deficit += kv.Value; }
            if (spacers && deficit > 0.01f) track.Add(DraftSpacer(deficit));
            if (rest != null)
            {
                track.Add(rest);
                AnimateGrow(rest, restKey, restW, true);
                used = cols;
            }

            // Fantasmas do que saiu nesta revisão: por cima, somem (opacidade e largura) em visionDraftSwapSeconds.
            if (_draftGhosts.TryGetValue(uidN, out var gl))
                foreach (var g in gl)
                {
                    if (now - g.t0 >= swap) continue;
                    int col = c.start + g.col;
                    if (col >= cols) continue;
                    var gh = new VisualElement { pickingMode = PickingMode.Ignore, name = "draft-ghost" };
                    gh.AddToClassList("bh-draft-ghost");
                    gh.style.position = Position.Absolute; gh.style.top = Length.Percent(6); gh.style.bottom = Length.Percent(6);
                    gh.style.left = Length.Percent(col * 100f / cols);
                    gh.style.width = Length.Percent(Mathf.Min(g.ticks, cols - col) * 100f / cols);
                    gh.style.backgroundColor = new Color(g.color.r, g.color.g, g.color.b, 0.75f);
                    Outline(gh, line, 1);
                    gh.style.borderTopLeftRadius = gh.style.borderTopRightRadius = gh.style.borderBottomLeftRadius = gh.style.borderBottomRightRadius = 4;
                    gh.style.alignItems = Align.Center; gh.style.justifyContent = Justify.Center;
                    if (!string.IsNullOrEmpty(g.icon)) { var gi = IconImage(g.icon, 14); gi.style.opacity = 0.6f; gh.Add(gi); }
                    track.Add(gh);
                    var ghRef = gh; float t0 = g.t0;
                    Action step = () =>
                    {
                        if (ghRef.parent == null) return;
                        float e = (Time.unscaledTime - t0) / swap;
                        if (e >= 1f) { ghRef.RemoveFromHierarchy(); return; }
                        ghRef.style.opacity = 0.9f * (1f - e);
                        ghRef.style.scale = new Scale(new Vector3(Mathf.Max(0f, 1f - e), 1f, 1f));
                    };
                    step(); steps.Add(step);
                }
            // Brilho do travamento POR CIMA dos blocos (o fundo da faixa fica todo coberto): a classe .bh-draft-flash da
            // fileira acende esta camada (USS). 2026-12-06.
            var flash = new VisualElement { pickingMode = PickingMode.Ignore, name = "draft-flash" };
            flash.AddToClassList("bh-draft-flash-overlay");
            flash.style.position = Position.Absolute;
            flash.style.left = 0; flash.style.right = 0; flash.style.top = 0; flash.style.bottom = 0;
            track.Add(flash);
            return used;
        }

        /// <summary>Espaçador que nasce com <paramref name="grow"/> e encolhe a 0 na mesma curva do AnimateGrow.</summary>
        private VisualElement DraftSpacer(float grow)
        {
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore, name = "draft-spacer" };
            spacer.style.flexBasis = 0; spacer.style.flexShrink = 1; spacer.style.flexGrow = grow;
            spacer.style.transitionProperty = GrowProp;
            spacer.style.transitionDuration = new List<TimeValue> { new TimeValue(_growSeconds, TimeUnit.Second) };
            spacer.style.transitionTimingFunction = GrowEase;
            spacer.schedule.Execute(() => spacer.style.flexGrow = 0f).StartingIn(16);   // mesmo quadro/curva do AnimateGrow
            return spacer;
        }

        /// <summary>Valor de partida do flex-grow que o AnimateGrow vai usar (para o espaçador compensar a soma).</summary>
        private float GrowFrom(string key, float target, bool enterFromZero)
        {
            if (_growSeconds <= 0.01f) return target;
            return _segGrow.TryGetValue(key, out var f) ? f : (enterFromZero ? 0f : target);
        }

        /// <summary>Dentro do bloco, sem precisar de hover: "+N" incrementos e a inicial do alvo.</summary>
        private static void AddDraftBadges(VisualElement seg, DraftBlock b, Unit target)
        {
            int n = 0;
            if (b.Boosts != 0) foreach (var bb in SpellBoosts.All) n += SpellBoosts.Level(b.Boosts, bb);
            if (n > 0)
            {
                var bl = new Label("+" + n) { pickingMode = PickingMode.Ignore, name = "draft-badge-boost" };
                bl.AddToClassList("bh-draft-badge");
                bl.style.position = Position.Absolute; bl.style.right = Length.Percent(3); bl.style.bottom = Length.Percent(2);
                bl.style.color = new Color(1f, 0.85f, 0.45f); bl.style.unityFontStyleAndWeight = FontStyle.Bold;
                seg.Add(bl);
            }
            string who = target != null && !string.IsNullOrEmpty(target.unitName) ? target.unitName.Substring(0, 1).ToUpperInvariant()
                       : b.HasTargetTile && (b.Type == ActionType.Attack || b.Type == ActionType.Spell) ? "⌖" : null;
            if (who != null)
            {
                var tl = new Label(who) { pickingMode = PickingMode.Ignore, name = "draft-badge-target" };
                tl.AddToClassList("bh-draft-badge");
                tl.style.position = Position.Absolute; tl.style.left = Length.Percent(3); tl.style.bottom = Length.Percent(2);
                tl.style.color = Color.white; tl.style.unityFontStyleAndWeight = FontStyle.Bold;
                seg.Add(tl);
            }
        }

        /// <summary>Texto completo do bloco (mesma linguagem dos blocos do plano) + estado + linha de justiça.</summary>
        private static string DraftBlockText(Unit u, PlanDraft d, DraftBlock b, SpellDef sp, Unit target, int ticks)
        {
            var sb = new StringBuilder();
            string main = b.Type == ActionType.Spell ? SpellBlockText(u, sp, target, new PlannedSpell { SpellId = b.SpellId, WallAct = b.WallAct }.Name) : BlockText(u, b.Type, b.Bonus, b.Aimed, b.Tiles, target);
            if (target == null && b.HasTargetTile && (b.Type == ActionType.Attack || b.Type == ActionType.Spell))
                main += $" no tile ({b.TargetTile.x}, {b.TargetTile.y})";
            sb.Append(main).Append($" ({ticks} {(ticks == 1 ? "ação" : "ações")})");
            if (b.Type == ActionType.Concentrate && b.Amount > 0) sb.Append($" · +{b.Amount} Mana");
            if (b.Type == ActionType.Breathe && b.Amount > 0) sb.Append($" · +{b.Amount} Stamina");
            if (b.Type == ActionType.Attack)
            {
                if (b.Power) sb.Append("\n◆ Golpe poderoso");
                if (b.Aimed) sb.Append("\n◎ Mirando");
            }
            if (b.Boosts != 0)
            {
                int n = 0; var names = new List<string>();
                foreach (var bb in SpellBoosts.All)
                {
                    int lv = SpellBoosts.Level(b.Boosts, bb);
                    if (lv <= 0) continue;
                    if (sp == null && System.Array.IndexOf(SpellBoosts.Own, bb) >= 0) continue;
                    n += lv;
                    string nm = SpellBoosts.Name(sp, bb);
                    names.Add(lv > 1 ? $"{nm} {lv}" : nm);
                }
                if (n > 0) sb.Append($"\n+{n} {(n == 1 ? "incremento" : "incrementos")}: ").Append(string.Join(", ", names));
            }
            if (b.Carried) sb.Append("\n↷ Veio do round anterior.");
            bool ai = d.Source == DraftSource.AiThinking;
            sb.Append('\n').Append(ai ? (d.Locked ? "Decidido" : "Previsto (pensando)") : (d.Locked ? "Confirmado" : "Rascunho (pode mudar)"));
            string fair = FairnessLine(u);
            if (fair.Length > 0) sb.Append('\n').Append(fair);
            return sb.ToString();
        }

        /// <summary>
        /// Bloco/coluna tocável: hover (PC) e toque (celular) mostram o texto no tooltip da HUD. O toque para a
        /// propagação e não abre nenhum menu do plano local.
        /// </summary>
        private void MakeDraftPickable(VisualElement el, string text)
        {
            el.pickingMode = PickingMode.Position;
            el.RegisterCallback<PointerEnterEvent>(ev => ShowDraftTip(el, text, ev.position, false));
            // 2026-12-06: no toque o PointerLeave vem logo ao levantar o dedo — só o mouse esconde ao sair; o toque fica
            // com o sumiço temporizado (ou outro toque).
            el.RegisterCallback<PointerLeaveEvent>(ev => { if (ev.pointerType == UnityEngine.UIElements.PointerType.mouse) HideDraftTip(); });
            el.RegisterCallback<PointerDownEvent>(ev =>
            {
                ev.StopPropagation();
                ShowDraftTip(el, text, ev.position, true);
            });
        }

        private void ShowDraftTip(VisualElement el, string text, Vector3 pos, bool timed)
        {
            _draftTipHide?.Pause(); _draftTipHide = null;
            ShowButtonTooltip(el, text, new Vector2(pos.x, pos.y));
            if (timed && _tooltipGo != null) _draftTipHide = _tooltipGo.schedule.Execute(HideDraftTip).StartingIn(2600);
        }

        private void HideDraftTip()
        {
            _draftTipHide?.Pause(); _draftTipHide = null;
            HideButtonTooltip();
        }

        // ───────────────────────────────────────────── revisões

        private static List<(int id, int col, int ticks, DraftBlock b)> DraftLayout(PlanDraft d)
        {
            var list = new List<(int, int, int, DraftBlock)>(d.Blocks.Count);
            int col = Mathf.Max(0, d.StartTick);
            foreach (var b in d.Blocks) { int t = Mathf.Max(1, b.Ticks); list.Add((b.Id, col, t, b)); col += t; }
            return list;
        }

        private static string DraftKey(uint uid, int blockId) => "draft:" + uid + ":" + blockId;

        /// <summary>O que saiu vira fantasma (dado com t0); troca no mesmo lugar e tamanho entra por opacidade.</summary>
        private void DiffDraft(uint uid, PlanDraft old, PlanDraft nw)
        {
            var oldL = DraftLayout(old); var newL = DraftLayout(nw);
            var oldIds = new HashSet<int>(); foreach (var o in oldL) oldIds.Add(o.id);
            var newIds = new HashSet<int>(); foreach (var n in newL) newIds.Add(n.id);
            float now = Time.unscaledTime;
            int cols = _rowCtx != null ? _rowCtx.cols : 0, start = _rowCtx != null ? _rowCtx.start : 0;
            for (int oi = 0; oi < oldL.Count; oi++)
            {
                var o = oldL[oi];
                if (newIds.Contains(o.id)) continue;
                SpellDef sp = o.b.Type == ActionType.Spell && !string.IsNullOrEmpty(o.b.SpellId) ? SpellCatalog.Get(o.b.SpellId) : null;
                if (!_draftGhosts.TryGetValue(uid, out var gl)) _draftGhosts[uid] = gl = new List<DraftGhost>();
                bool swapped = false;
                foreach (var n in newL) if (!oldIds.Contains(n.id) && n.col == o.col && n.ticks == o.ticks) { swapped = true; break; }
                int after = -1;
                for (int k = oi + 1; k < oldL.Count; k++) if (newIds.Contains(oldL[k].id)) { after = oldL[k].id; break; }
                gl.Add(new DraftGhost { col = o.col, ticks = o.ticks, color = SegColor(o.b.Type, o.b.Bonus, sp), icon = IconFor(o.b.Type, sp), t0 = now, swapped = swapped, afterId = after });
                foreach (var n in newL)
                {
                    if (oldIds.Contains(n.id) || n.col != o.col || n.ticks != o.ticks) continue;
                    string key = DraftKey(uid, n.id);
                    _draftFadeIn[key] = now;
                    // Começa na largura cheia (sem crescer do 0): a soma da fileira não muda na troca.
                    int col = start + n.col;
                    if (cols > 0 && col < cols) _segGrow[key] = Mathf.Max(1, Mathf.Min(n.ticks, cols - col));
                }
            }
        }

        /// <summary>Refaz só a fileira do rascunho (no máximo a cada 150 ms); a barra inteira só se o conjunto mudou.</summary>
        private void RequestDraftRow(uint uid)
        {
            float wait = _draftRowAt.TryGetValue(uid, out var t) ? t + DraftRowMinInterval - Time.unscaledTime : 0f;
            if (wait <= 0f || _ticksBar == null || _ticksBar.panel == null) { RebuildDraftRow(uid); return; }
            if (!_draftRowPending.Add(uid)) return;
            _ticksBar.schedule.Execute(() => { if (_draftRowPending.Remove(uid)) RebuildDraftRow(uid); })
                     .StartingIn((long)(wait * 1000f) + 1);
        }

        private void RebuildDraftRow(uint uid)
        {
            _draftRowAt[uid] = Time.unscaledTime;
            if (_ticksRows == null || _rowCtx == null || _tlUnits == null || !TimelinePlanning) return;
            if (_rowsDirty) return;   // a barra inteira já vai ser refeita
            var u = UnitRegistry.Get(uid);
            if (u == null || _draftHidden.Contains(uid)) return;
            if (!_rowEls.TryGetValue(uid, out var oldRow) || oldRow.parent != _ticksRows)
            {
                if (ShowDraft(u, _rowCtx)) RebuildTickRows();
                return;
            }
            var row = BuildRow(u, _rowCtx);   // não poda _segGrow: só a montagem inteira poda
            if (row == null) { RebuildTickRows(); return; }
            int idx = _ticksRows.IndexOf(oldRow);
            _ticksRows.RemoveAt(idx);
            _ticksRows.Insert(idx, row);
        }

        // ───────────────────────────────────────────── animações (dados → elementos)

        private void StepDraftAnims()
        {
            foreach (var kv in _draftSteps)
                for (int i = 0; i < kv.Value.Count; i++) kv.Value[i]();
            if (_draftGhosts.Count == 0 && _draftFadeIn.Count == 0) return;
            float now = Time.unscaledTime, swap = Mathf.Max(0.05f, Tuning.Get().visionDraftSwapSeconds);
            List<uint> emptyG = null;
            foreach (var kv in _draftGhosts)
            {
                kv.Value.RemoveAll(g => now - g.t0 >= swap);
                if (kv.Value.Count == 0) (emptyG ??= new List<uint>()).Add(kv.Key);
            }
            if (emptyG != null) foreach (var k in emptyG) _draftGhosts.Remove(k);
            List<string> oldF = null;
            foreach (var kv in _draftFadeIn) if (now - kv.Value >= swap + 0.5f) (oldF ??= new List<string>()).Add(kv.Key);
            if (oldF != null) foreach (var k in oldF) _draftFadeIn.Remove(k);
        }

        /// <summary>Pulso "pensando" e brilho ao travar: só troca classes USS da fileira (120 ms), sem estilo por bloco.</summary>
        private void PulseDraftRows()
        {
            float now = Time.unscaledTime;
            foreach (var kv in _rowEls)
            {
                var row = kv.Value;
                if (row == null || !row.ClassListContains("bh-draft-row")) continue;
                ApplyDraftPulse(row, kv.Key, now);
            }
        }
    }
}
