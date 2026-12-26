using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Log de tempos do combate (2026-12-19, Marcus: "comparar o tempo completo dos rounds, e de cada ação").
    /// Mede cada round (planejamento, fase de ação, total) e cada passo da fase de ação (magia, golpe, andada,
    /// reação, espera do tick), em tempo real (com câmera lenta e espera da escolha) e em tempo de jogo.
    /// Ao fim de cada round escreve o resumo no LOG ([Tempo]) e acrescenta linhas no CSV
    /// <c>Application.persistentDataPath/tempos_combate.csv</c> (uma sessão por partida, para comparar entre versões).
    /// Só mede; não muda nada do jogo.
    /// </summary>
    public static class CombatTimeline
    {
        private struct Entry
        {
            public string Kind, Who;
            public int Tick;
            public float RealStart, RealDur, GameStart, GameDur;
        }

        private sealed class Open
        {
            public string Kind, Who; public int Tick; public float Real, Game;
        }

        private static readonly List<Entry> _entries = new List<Entry>();
        private static readonly Dictionary<string, Open> _groups = new Dictionary<string, Open>();
        private static float _roundReal, _roundGame, _actionReal, _actionGame;
        private static int _round, _ticks;
        private static bool _inAction;
        private static string _session;
        private static bool _pathLogged;

        public static string CsvPath => Path.Combine(Application.persistentDataPath, "tempos_combate.csv");

        private static float Real => Time.realtimeSinceStartup;
        private static float Game => Time.time;

        /// <summary>Entrada no planejamento do round.</summary>
        public static void RoundStart(int round)
        {
            if (_session == null) _session = System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            _entries.Clear(); _groups.Clear();
            _round = round; _ticks = 0; _inAction = false;
            _roundReal = Real; _roundGame = Game;
        }

        /// <summary>Fim do planejamento, começo da fase de ação.</summary>
        public static void ActionStart()
        {
            if (_inAction) return;
            _inAction = true;
            _actionReal = Real; _actionGame = Game;
            Add("Planejamento", "", -1, _roundReal, _actionReal - _roundReal, _roundGame, _actionGame - _roundGame);
        }

        public static void Tick() => _ticks++;

        /// <summary>Começa um passo de um grupo (fecha o anterior do mesmo grupo). Ex.: grupo "magia", um por conjurador.</summary>
        public static void Step(string group, string kind, string who, int tick)
        {
            EndGroup(group);
            _groups[group] = new Open { Kind = kind, Who = who, Tick = tick, Real = Real, Game = Game };
        }

        /// <summary>Fecha o passo aberto do grupo (se houver).</summary>
        public static void EndGroup(string group)
        {
            if (!_groups.TryGetValue(group, out var o)) return;
            _groups.Remove(group);
            Add(o.Kind, o.Who, o.Tick, o.Real, Real - o.Real, o.Game, Game - o.Game);
        }

        private static void Add(string kind, string who, int tick, float rs, float rd, float gs, float gd)
        {
            _entries.Add(new Entry { Kind = kind, Who = who, Tick = tick, RealStart = rs, RealDur = rd, GameStart = gs, GameDur = gd });
        }

        /// <summary>Fim da fase de ação: escreve o resumo do round no LOG e no CSV.</summary>
        public static void RoundEnd()
        {
            if (!_inAction) ActionStart();
            foreach (var g in new List<string>(_groups.Keys)) EndGroup(g);
            float actionReal = Real - _actionReal, actionGame = Game - _actionGame;
            float totalReal = Real - _roundReal, totalGame = Game - _roundGame;
            Add("Fase de ação", $"{_ticks} ticks", -1, _actionReal, actionReal, _actionGame, actionGame);
            Add("Round inteiro", "", -1, _roundReal, totalReal, _roundGame, totalGame);

            var sb = new StringBuilder();
            sb.Append($"[Tempo] round {_round}: total {totalReal:0.00}s (planejamento {totalReal - actionReal:0.00}s, ação {actionReal:0.00}s em {_ticks} ticks");
            if (Mathf.Abs(actionReal - actionGame) > 0.05f) sb.Append($", {actionGame:0.00}s de jogo");
            sb.Append(")");
            // soma por tipo de passo (magia, golpe, andada, reação, espera)
            var sums = new Dictionary<string, (float real, int n)>();
            foreach (var e in _entries)
            {
                if (e.Tick < 0) continue;
                string k = e.Kind.Split(':')[0];
                sums.TryGetValue(k, out var v); sums[k] = (v.real + e.RealDur, v.n + 1);
            }
            foreach (var kv in sums) sb.Append($"\n   {kv.Key}: {kv.Value.n}× = {kv.Value.real:0.00}s (média {kv.Value.real / kv.Value.n:0.00}s)");
            foreach (var e in _entries)
                if (e.Tick >= 0) sb.Append($"\n     t{e.Tick} {e.Kind}{(string.IsNullOrEmpty(e.Who) ? "" : " — " + e.Who)}: {e.RealDur:0.00}s");
            Debug.Log(sb.ToString());
            WriteCsv();
        }

        private static void WriteCsv()
        {
            try
            {
                bool fresh = !File.Exists(CsvPath);
                var inv = CultureInfo.InvariantCulture;
                var sb = new StringBuilder();
                if (fresh) sb.AppendLine("sessao;round;passo;quem;tick;inicio_real_s;duracao_real_s;duracao_jogo_s");
                foreach (var e in _entries)
                    sb.AppendLine(string.Join(";", _session, _round.ToString(inv), Csv(e.Kind), Csv(e.Who), e.Tick.ToString(inv),
                        (e.RealStart - _roundReal).ToString("0.000", inv), e.RealDur.ToString("0.000", inv), e.GameDur.ToString("0.000", inv)));
                File.AppendAllText(CsvPath, sb.ToString());
                if (!_pathLogged) { _pathLogged = true; Debug.Log($"[Tempo] CSV dos tempos: {CsvPath}"); }
            }
            catch (System.Exception ex) { Debug.LogWarning($"[Tempo] não consegui gravar o CSV: {ex.Message}"); }
        }

        private static string Csv(string s) => (s ?? "").Replace(";", ",").Replace("\n", " ");
    }
}
