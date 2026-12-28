using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PangeaSkirmish
{
    /// <summary>As regras do Sandbox. Treino não acaba nunca; os outros três são os modos da sala de jogo.</summary>
    public enum SandboxMode { Treino, Coop, Times, Livre }

    /// <summary>
    /// Sandbox com as regras do jogo (2026-12-28, Marcus: "mudar de modo e adicionar inimigos e aliados, para testes mais rápidos"): uma partida de
    /// verdade em que o anfitrião é o único jogador, sem internet (SinglePlayerTransport, que também funciona na web). O modo, a IA das feras, o
    /// lockstep, o baú e a exploração são os mesmos da partida em rede. Não dá XP nem moedas.
    /// </summary>
    public class SandboxMatch : MonoBehaviour
    {
        /// <summary>Uma unidade que o jogador pôs na sala. Continua valendo quando a sala recomeça.</summary>
        public class Extra
        {
            public bool Ally; public BeastRole Role; public BeastAI.BeastSize Size = BeastAI.BeastSize.Medium;
            /// <summary>Herói pronto (QuickBuilds.All); −1 = fera.</summary>
            public int Hero = -1;
            /// <summary>Força: a de uma unidade do node 1 a 5.</summary>
            public int Level = 1;
        }

        public const int MaxExtras = 10;
        public static bool Active { get; private set; }
        public static SandboxMode Mode { get; private set; }
        public static readonly List<Extra> Extras = new List<Extra>();
        /// <summary>Unidades pedidas que ainda não entraram (elas entram no planejamento).</summary>
        public static int Waiting { get { int n = 0; foreach (var e in Extras) if (!_placed.Contains(e)) n++; return n; } }

        private static readonly HashSet<Extra> _placed = new HashSet<Extra>();
        private static SandboxMatch _run;
        private static bool _skip;   // "Ir para a exploração": falta confirmar o round
        private bool _starting; private uint _battleOf;

        public static string Name(SandboxMode m) => m == SandboxMode.Treino ? "Treino livre" : m == SandboxMode.Coop ? "Coop" : m == SandboxMode.Times ? "Times" : "Todos contra todos";
        public static string About(SandboxMode m) =>
            m == SandboxMode.Treino ? "Sem vitória nem derrota: se você cair, volta de pé no round seguinte."
            : m == SandboxMode.Coop ? "As feras do node 1. Vencendo, abre a exploração e o próximo node."
            : m == SandboxMode.Times ? "Você e seus aliados contra o time inimigo." : "Cada unidade luta contra todas as outras.";

        /// <summary>Abre (ou recomeça) a sala neste modo.</summary>
        public static void Begin(SandboxMode mode)
        {
            Mode = mode; Active = true; _placed.Clear(); _skip = false;
            // Um modo de luta sem ninguém para lutar não testa nada: entra um herói inimigo.
            if ((mode == SandboxMode.Times || mode == SandboxMode.Livre) && !Extras.Exists(e => !e.Ally)) Extras.Add(new Extra { Hero = 0 });
            if (_run == null) { var go = new GameObject("SandboxMatch"); DontDestroyOnLoad(go); _run = go.AddComponent<SandboxMatch>(); }
            _run.StopAllCoroutines(); _run.StartCoroutine(_run.Open());
        }

        /// <summary>Sai da sala: desliga a partida local. As unidades escolhidas ficam para a próxima.</summary>
        public static void Stop()
        {
            if (!Active) return;
            Active = false; _placed.Clear();
            if (_run != null) { Destroy(_run.gameObject); _run = null; }
            if (NetBootstrap.Instance != null) NetBootstrap.Instance.Shutdown();
        }

        public static void Add(Extra e) { if (Extras.Count < MaxExtras) Extras.Add(e); }

        /// <summary>Coop: derruba as feras e fecha o round, para chegar logo na exploração.</summary>
        public static bool CanSkip { get { var r = Round; return Active && Mode == SandboxMode.Coop && r != null && r.Phase == RoundPhase.Planning && !r.Exploring; } }
        public static void SkipToExplore()
        {
            if (!CanSkip) return;
            foreach (var u in UnitRegistry.AllUnits) if (u != null && !u.IsDead && Me != null && u.IsHostileTo(Me)) u.TakeDamage(u.currentHP + 1);
            _skip = true;
        }

        private static RoundManager Round => FindAnyObjectByType<RoundManager>();
        private static Unit Me { get { foreach (var u in UnitRegistry.AllUnits) if (u != null && u.isPlayerCharacter && !BeastAI.Controls(u)) return u; return null; } }

        private IEnumerator Open()
        {
            _starting = true; _battleOf = 0;
            var net = NetBootstrap.EnsureExists();
            net.Shutdown();
            yield return null;
            for (float t = 5f; t > 0f && !net.Idle; t -= Time.unscaledDeltaTime) yield return null;
            yield return null;
            PlayerProfile.Load();
            var preset = PlayerProfile.Selected ?? QuickBuilds.All[0].Create();
            RuntimeMultiplayerSession.PlayerName = string.IsNullOrEmpty(PlayerProfile.Name) ? "Jogador" : PlayerProfile.Name;
            net.HostSolo("SANDBOX" + Random.Range(0, 100000));   // o código sorteia o mapa
            for (float t = 5f; t > 0f && (RoomManager.Instance == null || PlacementSync.Instance == null); t -= Time.unscaledDeltaTime) yield return null;
            var room = RoomManager.Instance;
            if (room == null) { Debug.LogError("[Sandbox] a partida local não abriu."); Stop(); SceneManager.LoadScene("MainMenu"); yield break; }
            room.SetConfigServerRpc(new RoomConfigNet
            {
                GameMode = Mode == SandboxMode.Coop ? GameModes.Coop : Mode == SandboxMode.Livre ? GameModes.PvpFreeForAll : GameModes.PvpTeams,
                AttributeBudget = PlayerProfile.AttributeBudget, PlanningTime = Mode == SandboxMode.Treino ? SandboxLauncher.RoundSeconds : 300f, MaxPlayers = 8,
            });
            yield return null;
            room.HostSoloCharacter(preset);
            room.AdvancePhaseServerRpc();
            _starting = false;
        }

        private void Update()
        {
            var room = RoomManager.Instance; var ps = PlacementSync.Instance;
            if (_starting || !Active || room == null || ps == null) return;
            if (room.CurrentPhase == RoomPhase.Placement) { if (ps.SandboxPlace()) _placed.Clear(); return; }   // também no "Jogar de novo"
            var round = Round;
            if (room.CurrentPhase != RoomPhase.Battle || round == null || round.Phase != RoundPhase.Planning || round.Exploring) return;
            if (_skip) { _skip = false; round.ConfirmPlan(); return; }
            var me = Me; if (me == null) return;
            foreach (var e in Extras)
                if (!_placed.Contains(e)) { _placed.Add(e); ps.SandboxSpawn(e, me, Mode == SandboxMode.Livre ? 100 + Extras.IndexOf(e) : e.Ally ? me.teamId : 1 - me.teamId); }
        }

        /// <summary>Fim de round na sala: true se a luta acabou (o RoundManager já mostrou). Quem cai no Treino levanta.</summary>
        internal static bool Decide(RoundManager round, IEnumerable<Unit> units, out bool cleared, out string over)
        {
            cleared = false; over = null; Unit me = null; bool foes = false;
            foreach (var u in units) if (u != null && u.isPlayerCharacter && !BeastAI.Controls(u)) me = u;
            if (me == null) return false;
            foreach (var u in units) if (u != null && !u.IsDead && u.IsHostileTo(me)) foes = true;
            if (me.IsDead)
            {
                if (Mode != SandboxMode.Treino) { over = "Você caiu. Recomece a sala ou mude de modo no menu do Esc."; return true; }
                me.spawnAnchor = me.anchor; me.RestoreForNextLayer(1f, 1f, 1f);
                return false;
            }
            cleared = Mode == SandboxMode.Coop && !foes;
            return cleared;
        }
    }
}
