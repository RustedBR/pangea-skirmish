// AI/AiDirector.cs
// Dono de UMA busca da fase de planejamento (2026-12-06): fatias de tempo por quadro, prazo, fotos do pensamento
// (Visão arcana) e alimentação de rascunhos. Roda só no HOST (MP), em corrotina no main thread (WebGL sem threads).
// CONTRATO (WP-A): assinaturas públicas fixas. Corpo: WP-D (busca em TeamPlanner/BeastSearch, AI/Search/).

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Parâmetros da busca para um tier (montado do GameTuning). Valores inteiros.</summary>
    public class AiConfig
    {
        /// <summary>Tier 1..5 (clamp(camada,1,5)).</summary>
        public int Tier = 1;
        /// <summary>Host em WebGL/celular (fatias menores, orçamento reduzido).</summary>
        public bool Web;
        public int SliceMs = 4;
        public int NodeBudget = 800;
        public int Beam = 3;
        public int MovePrune = 4;
        public int TeamPasses = 1;
        public int LookaheadRounds = 1;
        public int MaxBoostLevel = 0;
        public int MistakePermille = 250;
        public int RiskAversionPct = 20;
        public int OpponentArchetypes = 1;
        public float MinThinkSeconds = 3f;
        public float GraceAfterCloseSeconds = 1.5f;
        public float MaxExtraSeconds = 4f;
        public int SnapshotIntervalMs = 300;
        public int PlaybackStepMs = 350;
        public int MinPlaybackRevisions = 3;
        /// <summary>Tuning de onde saíram os valores (pesos do Evaluator são lidos daqui).</summary>
        public GameTuning T;

        private static int At(int[] a, int i, int fallback) =>
            a != null && a.Length > 0 ? a[Mathf.Clamp(i, 0, a.Length - 1)] : fallback;

        /// <summary>Monta a configuração do tier dado (1..5; fora disso é limitado) a partir do GameTuning.</summary>
        public static AiConfig From(GameTuning t, int tier, bool web)
        {
            if (t == null) t = Tuning.Get();
            tier = Mathf.Clamp(tier, 1, 5);
            int i = tier - 1;
            int budget = At(t.aiNodeBudgetByTier, i, 800);
            if (web) budget = Mathf.Max(50, budget * Mathf.Clamp(t.aiWebBudgetPct, 1, 100) / 100);
            return new AiConfig
            {
                Tier = tier, Web = web, T = t,
                SliceMs = Mathf.Max(1, web ? t.aiSliceMsWeb : t.aiSliceMs),
                NodeBudget = budget,
                Beam = Mathf.Max(1, At(t.aiBeamByTier, i, 3)),
                MovePrune = Mathf.Max(1, At(t.aiMovePruneByTier, i, 4)),
                TeamPasses = Mathf.Max(1, At(t.aiTeamPassesByTier, i, 1)),
                LookaheadRounds = Mathf.Max(1, At(t.aiLookaheadRoundsByTier, i, 1)),
                MaxBoostLevel = Mathf.Clamp(At(t.aiMaxBoostLevelByTier, i, 0), 0, 3),
                MistakePermille = Mathf.Clamp(At(t.aiMistakePermilleByTier, i, 0), 0, 1000),
                RiskAversionPct = Mathf.Clamp(At(t.aiRiskAversionPctByTier, i, 50), 0, 100),
                OpponentArchetypes = Mathf.Clamp(At(t.aiOpponentArchetypesByTier, i, 1), 1, 4),
                MinThinkSeconds = Mathf.Max(0f, t.aiMinThinkSeconds),
                GraceAfterCloseSeconds = Mathf.Max(0f, t.aiGraceAfterCloseSeconds),
                MaxExtraSeconds = Mathf.Clamp(t.aiMaxExtraSeconds, 0f, 4f),   // teto duro de 4 s (decisão do Marcus)
                SnapshotIntervalMs = Mathf.Max(50, t.aiSnapshotIntervalMs),
                PlaybackStepMs = Mathf.Max(50, t.aiPlaybackStepMs),
                MinPlaybackRevisions = Mathf.Max(0, t.aiMinPlaybackRevisions),
            };
        }

        /// <summary>Plataforma atual é WebGL ou celular?</summary>
        public static bool IsWebPlatform() =>
            Application.platform == RuntimePlatform.WebGLPlayer || Application.isMobilePlatform;

        /// <summary>Atalho: tuning ativo + plataforma atual.</summary>
        public static AiConfig ForTier(int tier) => From(Tuning.Get(), tier, IsWebPlatform());
    }

    /// <summary>
    /// Busca de uma fase de planejamento. Uso (host):
    /// <code>
    /// var ai = new AiDirector(SimState.Capture(units, grid, roundNum, seed), AiConfig.ForTier(tier));
    /// ai.Snapshot += (drafts, locked) => ...;   // fotos do pensamento (Visão arcana)
    /// StartCoroutine(ai.Run());
    /// ... // depois que todos confirmam: espera Done ou o prazo, então
    /// ai.ForceFinish(); var plans = ai.Result;   // nunca vazio para feras planejáveis (baseline semeado)
    /// </code>
    /// Cancel() para a corrotina sem resultado (fim de batalha, troca de camada, despawn, nova coleta).
    /// 2026-12-06 (WP-D):
    ///  • A busca roda a fatia CHEIA (SliceMs por quadro, menor no WebGL) desde o começo do planejamento, até gastar o
    ///    orçamento em folhas (determinístico: para exatamente no orçamento; quadros ociosos não fazem nada).
    ///  • 1ª fatia: baseline de todas as feras (sempre há plano para ForceFinish).
    ///  • Só a REPRODUÇÃO visual é cadenciada: cada troca de melhor vira uma revisão na fila; a fila anda a cada
    ///    aiPlaybackStepMs (e nunca mais rápido que aiSnapshotIntervalMs), com ≥ aiMinPlaybackRevisions por fera
    ///    (completa com prefixos do plano final, bloco a bloco). Rev monotônica por foto.
    ///  • Done = busca acabou + fila tocada + foto TRAVADA emitida (rev = máx + 1). ForceFinish descarta a fila e
    ///    trava na hora. Rascunho (FeedDraft) depois de Done é ignorado: a fera fica travada até o round.
    ///  • Exceção na busca: a fera que estava sendo buscada sai do Result (o chamador a deixa FORA do envelope e toda
    ///    máquina roda o legado BeastAI.Plan); exceção fora de uma fera → Result vazio.
    ///  • Resultado com prazo cortado (ForceFinish antes do fim) ou com rascunhos (FeedDraft) é só do host: não é
    ///    reprodutível, e não precisa ser (o plano vai no envelope).
    /// </summary>
    public class AiDirector
    {
        private readonly SimState _state;
        private readonly AiConfig _cfg;
        private readonly List<SimPlan> _result = new List<SimPlan>();
        private readonly TeamPlanner _planner;
        private IEnumerator<bool> _work;
        private bool _searchDone, _finalized, _started;
        // reprodução
        private Queue<SimPlan>[] _queue = new Queue<SimPlan>[0];
        private SimPlan[] _shown = new SimPlan[0];
        private int[] _shownCount = new int[0];
        private int[] _lastVer = new int[0];
        private int _rev;
        private readonly System.Diagnostics.Stopwatch _clock = new System.Diagnostics.Stopwatch();
        private readonly System.Diagnostics.Stopwatch _slice = new System.Diagnostics.Stopwatch();
        private long _lastEmitMs = -100000, _lastStepMs = -100000;
        private readonly Dictionary<uint, PlanDraft> _pending = new Dictionary<uint, PlanDraft>();

        public AiDirector(SimState state, AiConfig cfg)
        {
            _state = state;
            _cfg = cfg ?? AiConfig.ForTier(1);
            RoundNum = state != null ? state.RoundNum : 0;
            if (state == null) return;
            try
            {
                _planner = new TeamPlanner(state, _cfg);
                _planner.TakeDrafts = TakePending;
                _planner.HasPendingDrafts = () => _pending.Count > 0;
                int n = _planner.Beasts.Count;
                _queue = new Queue<SimPlan>[n]; _shown = new SimPlan[n]; _shownCount = new int[n]; _lastVer = new int[n];
                for (int k = 0; k < n; k++) _queue[k] = new Queue<SimPlan>();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[IA] diretor sem planejador (round {RoundNum}): {e.Message}");
                _planner = null;
            }
        }

        /// <summary>Round que esta busca planeja (carimbo das fotos; foto de outro round é descartada).</summary>
        public int RoundNum { get; private set; }
        /// <summary>Busca terminou (orçamento, ForceFinish ou falha com baseline).</summary>
        public bool Done { get; private set; }
        /// <summary>Cancelada: Result não deve ser usado.</summary>
        public bool Cancelled { get; private set; }
        /// <summary>Time.realtimeSinceStartup quando Run começou.</summary>
        public float StartTime { get; private set; }
        /// <summary>ForceFinish cortou a busca antes do orçamento (registro).</summary>
        public bool CutByDeadline { get; private set; }
        /// <summary>Folhas simuladas até agora (todas as feras).</summary>
        public int Leaves => _planner != null ? _planner.LeavesTotal : 0;
        /// <summary>Planejador (testes/depuração).</summary>
        public TeamPlanner Planner => _planner;
        /// <summary>Cadencia a reprodução (false = sem fotos intermediárias; testes).</summary>
        public bool PacePlayback = true;
        /// <summary>Última rev emitida.</summary>
        public int LastRev => _rev;

        /// <summary>Melhor plano por fera, ordenado por UnitId. Vazio se cancelado/sem feras.</summary>
        public IReadOnlyList<SimPlan> Result => _result;

        /// <summary>Foto do pensamento (lista de rascunhos das feras, travado?). Já limitada por aiSnapshotIntervalMs.</summary>
        public event Action<List<PlanDraft>, bool> Snapshot;

        /// <summary>Corrotina: fatias de SliceMs por quadro até o orçamento (ou ForceFinish/Cancel).</summary>
        public IEnumerator Run()
        {
            if (_started) yield break;
            _started = true;
            StartTime = Time.realtimeSinceStartup;
            _clock.Start();
            if (_planner == null) { Finish(); yield break; }
            _work = _planner.Work();
            while (!Done && !Cancelled)
            {
                _slice.Restart();
                int sliceMs = Hurry ? Mathf.Max(_cfg.SliceMs * 3, 12) : _cfg.SliceMs;
                while (!_searchDone && !Done && !Cancelled && (_slice.ElapsedMilliseconds < sliceMs || !_planner.BaselineDone))
                {
                    Step();
                    if (_planner.Idle) break;   // esperando rascunho (Visão arcana): não gira a fatia à toa
                }
                if (Done || Cancelled) yield break;
                // 2026-12-06: reprodução/fotos nunca podem matar a corrotina (Done ficaria false para sempre e todo
                // round esperaria o prazo inteiro). Falha aqui → fecha com o melhor achado.
                bool finishNow = false;
                try
                {
                    CaptureRevisions();
                    if (_searchDone && !_finalized) FinalizeResult(true);
                    if (PacePlayback) Pump();
                    finishNow = _finalized && (!PacePlayback || QueuesEmpty());
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[IA] falha na reprodução do pensamento (round {RoundNum}): {e} — fechando com o melhor achado.");
                    _searchDone = true;
                    finishNow = true;
                }
                if (finishNow) { Finish(); yield break; }
                yield return null;
            }
        }

        /// <summary>Busca inteira de uma vez, sem fatias nem reprodução (testes / ferramentas). Emite só a foto travada.</summary>
        public void RunSync()
        {
            if (Done || Cancelled) return;
            _started = true;
            StartTime = Time.realtimeSinceStartup;
            if (_planner != null)
            {
                _planner.DraftsClosed = true;   // síncrono: não espera rascunho
                if (_work == null) _work = _planner.Work();
                while (!_searchDone) Step();
            }
            Finish();
        }

        /// <summary>Uma folha da busca, protegida: falha marca a fera atual (ou todas) e encerra a busca.</summary>
        private void Step()
        {
            try
            {
                if (!_work.MoveNext()) _searchDone = true;
            }
            catch (Exception e)
            {
                int cur = _planner.Current;
                Debug.LogWarning($"[IA] falha na busca (round {RoundNum}, fera #{cur}): {e}");
                if (cur >= 0) _planner.MarkFailed(cur);
                else for (int k = 0; k < _planner.Beasts.Count; k++) _planner.MarkFailed(k);
                _searchDone = true;
            }
        }

        private void FinalizeResult(bool padPlayback)
        {
            if (_finalized) return;
            _finalized = true;
            _result.Clear();
            if (_planner == null) return;
            try
            {
                if (!_planner.BaselineDone) _planner.SeedBaselines();
                _result.AddRange(_planner.Finalize());
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[IA] falha ao fechar o resultado (round {RoundNum}): {e}");
                _result.Clear();
            }
            if (!padPlayback || !PacePlayback) return;
            // completa a trilha: ≥ MinPlaybackRevisions por fera (prefixos do plano final antes dele)
            for (int k = 0; k < _planner.Beasts.Count; k++)
            {
                var fin = FinalOf(_planner.State.Units[_planner.Beasts[k]].Info.Id);
                if (fin == null) { _queue[k].Clear(); continue; }
                var items = new List<SimPlan>(_queue[k]);
                if (items.Count > 0 && items[items.Count - 1].StableHash == fin.StableHash) items.RemoveAt(items.Count - 1);
                int have = _shownCount[k] + items.Count + 1;
                int need = Mathf.Max(0, _cfg.MinPlaybackRevisions - have);
                for (int len = 1; len < fin.Count && need > 0; len++, need--) items.Add(Prefix(fin, len));
                items.Add(fin);
                _queue[k].Clear();
                foreach (var it in items) _queue[k].Enqueue(it);
            }
        }

        private SimPlan FinalOf(uint id)
        {
            for (int i = 0; i < _result.Count; i++) if (_result[i].UnitId == id) return _result[i];
            return null;
        }

        private static SimPlan Prefix(SimPlan p, int len)
        {
            var q = p.CopyTo(new SimPlan());
            q.Count = Mathf.Min(len, p.Count);
            q.ComputeHash();
            return q;
        }

        /// <summary>Troca de melhor de cada fera vira uma revisão na fila (no máximo 6 pendentes por fera).</summary>
        private void CaptureRevisions()
        {
            if (_planner == null || _finalized || !PacePlayback) return;
            for (int k = 0; k < _planner.Beasts.Count; k++)
            {
                var p = _planner.PlanOf(k);
                if (p == null || _planner.Versions[k] == _lastVer[k]) continue;
                _lastVer[k] = _planner.Versions[k];
                var copy = p.CopyTo(new SimPlan());
                copy.ComputeHash();
                if (_queue[k].Count >= 6) _queue[k].Dequeue();
                _queue[k].Enqueue(copy);
            }
        }

        private bool QueuesEmpty()
        {
            for (int k = 0; k < _queue.Length; k++) if (_queue[k].Count > 0) return false;
            return true;
        }

        /// <summary>Anda a fila de cada fera um passo (cadência aiPlaybackStepMs, mínimo aiSnapshotIntervalMs entre fotos).</summary>
        private void Pump()
        {
            long now = _clock.ElapsedMilliseconds;
            if (now - _lastStepMs < _cfg.PlaybackStepMs || now - _lastEmitMs < _cfg.SnapshotIntervalMs) return;
            bool changed = false;
            for (int k = 0; k < _queue.Length; k++)
            {
                if (_queue[k].Count == 0) continue;
                var p = _queue[k].Dequeue();
                if (_shown[k] != null && _shown[k].StableHash == p.StableHash) continue;
                _shown[k] = p; _shownCount[k]++; changed = true;
            }
            _lastStepMs = now;
            if (!changed || Snapshot == null) return;
            var list = new List<PlanDraft>(_shown.Length);
            _rev++;
            for (int k = 0; k < _shown.Length; k++)
            {
                if (_shown[k] == null || _planner.Failed[k]) continue;
                var d = PlanMaterializer.ToDraft(_shown[k], _state, false);
                d.RoundNum = RoundNum; d.Rev = _rev; d.ConfidencePct = _planner.ConfidencePct(k);
                list.Add(d);
            }
            _lastEmitMs = now;
            if (list.Count > 0) RaiseSnapshot(list, false);
        }

        /// <summary>Fecha: resultado + foto travada (rev = máx + 1) a partir do wire materializado.</summary>
        private void Finish()
        {
            if (Done || Cancelled) return;
            FinalizeResult(false);
            for (int k = 0; k < _queue.Length; k++) _queue[k].Clear();
            _rev++;
            var list = new List<PlanDraft>(_result.Count);
            var src = _state != null && _state.Shared != null ? _state.Shared.SourceUnits : null;
            foreach (var p in _result)
            {
                // 2026-12-06: a foto travada é só exibição; falha numa fera não impede Done nem as outras fotos.
                try
                {
                    PlanDraft d;
                    int idx = _state.IndexOf(p.UnitId);
                    var unit = src != null && idx >= 0 && idx < src.Length ? src[idx] : null;
                    try { d = unit != null ? PlanMaterializer.ToLockedDraft(PlanMaterializer.ToWire(p, unit), unit) : PlanMaterializer.ToDraft(p, _state, true); }
                    catch (Exception) { d = PlanMaterializer.ToDraft(p, _state, true); }
                    d.Locked = true; d.Source = DraftSource.AiThinking; d.RoundNum = RoundNum; d.Rev = _rev;
                    int k = _planner != null ? _planner.Beasts.IndexOf(idx) : -1;
                    d.ConfidencePct = _planner != null && k >= 0 ? _planner.ConfidencePct(k) : 100;
                    list.Add(d);
                }
                catch (Exception e) { Debug.LogWarning($"[IA] foto travada sem a fera {p?.UnitId}: {e.Message}"); }
            }
            Done = true;
            Debug.Log($"[IA] round {RoundNum}: {(CutByDeadline ? "busca CORTADA pelo prazo" : "busca completa")}, {_result.Count} plano(s), {Leaves} folhas, tier {_cfg.Tier}{(_cfg.Web ? " (web)" : "")}.");
            if (list.Count > 0) RaiseSnapshot(list, true);
        }

        /// <summary>
        /// A coleta fechou (2026-12-06): a busca para de esperar rascunhos (fera com Visão arcana termina a rebusca
        /// pendente e fecha sozinha) e ganha fatia maior por quadro (o host só espera).
        /// </summary>
        public void CloseDrafts()
        {
            Hurry = true;
            if (_planner != null) _planner.DraftsClosed = true;
        }

        /// <summary>Fatia maior por quadro (coleta fechada: o host só espera a IA).</summary>
        public bool Hurry;

        /// <summary>Para a busca e fixa o melhor achado (com a foto final travada). Idempotente.</summary>
        public void ForceFinish()
        {
            if (Cancelled || Done) return;
            CutByDeadline = !_searchDone;
            _searchDone = true;
            Finish();
        }

        /// <summary>Cancela sem resultado (para a corrotina no próximo quadro).</summary>
        public void Cancel()
        {
            Cancelled = true;
            _result.Clear();
            for (int k = 0; k < _queue.Length; k++) _queue[k].Clear();
        }

        /// <summary>Rascunho de um humano (só usado por feras com Visão arcana). Aplicado em limite de passada.</summary>
        public void FeedDraft(uint unitId, PlanDraft d)
        {
            if (d == null || Done || Cancelled) return;
            if (_state != null)
            {
                int i = _state.IndexOf(unitId);
                if (i < 0 || _state.Units[i].Info.IsBeast) return;   // só rascunho de não-fera
            }
            var c = d.Clone(); c.UnitId = unitId;
            _pending[unitId] = c;
        }

        private List<PlanDraft> TakePending()
        {
            if (_pending.Count == 0) return null;
            var l = new List<PlanDraft>(_pending.Values);
            _pending.Clear();
            return l;
        }

        /// <summary>Dispara Snapshot (para o WP-D e testes).</summary>
        /// <remarks>2026-12-06: fotos são só exibição — exceção de quem escuta (HUD, RPC) é registrada e engolida,
        /// nunca quebra a busca nem o broadcast do round.</remarks>
        protected void RaiseSnapshot(List<PlanDraft> drafts, bool locked)
        {
            try { Snapshot?.Invoke(drafts, locked); }
            catch (Exception e) { Debug.LogWarning($"[IA] falha ao repassar a foto do pensamento (round {RoundNum}): {e}"); }
        }
    }
}
