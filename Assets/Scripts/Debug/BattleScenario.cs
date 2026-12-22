using System.Collections;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace PangeaSkirmish
{
    /// <summary>
    /// Cenário de depuração "Batalha grande", SOMENTE no editor (o menu fica em Editor/BattleScenarioMenu.cs).
    /// Todos contra todos, em cima do Sandbox: você joga de Arqueiro contra uma fera, um Guerreiro e um Mago,
    /// cada um por si, planejados pela mesma busca de IA das feras do Coop. Vale derrota e vitória, o round tem o
    /// tempo normal (sem os 30 s do Sandbox).
    /// </summary>
    public static class BattleScenario
    {
        /// <summary>A batalha em andamento é este cenário: todos são hostis a todos.</summary>
        public static bool Running { get; private set; }

        /// <summary>Unidade planejada pela IA neste cenário (ganha fileira de rascunho com Visão arcana).</summary>
        public static bool IsBot(Unit u) => Running && u != null && _botSet.Contains(u);
        static readonly HashSet<Unit> _botSet = new HashSet<Unit>();

        public static void Stop()
        {
            Running = false;
#if UNITY_EDITOR
            CancelThinking();
#endif
        }

#if UNITY_EDITOR
        const string PendingKey = "PangeaSkirmish.BattleScenario.Pending";
        const string LaunchKey = "PangeaSkirmish.BattleScenario.Launch";
        const int Tier = 5;
        const int BeastLayer = 2, BeastBudget = 30;   // 15 pontos de atributo, como os heróis prontos

        public static bool Pending
        {
            get => SessionState.GetBool(PendingKey, false);
            set => SessionState.SetBool(PendingKey, value);
        }

        /// <summary>Variante "Ursos" (2026-12-21): você contra dois ursos, um bruto e um conjurador, já perto.</summary>
        public static bool Bears
        {
            get => SessionState.GetBool("PangeaSkirmish.BattleScenario.Bears", false);
            set => SessionState.SetBool("PangeaSkirmish.BattleScenario.Bears", value);
        }

        public static bool LaunchRequested
        {
            get => SessionState.GetBool(LaunchKey, false);
            set => SessionState.SetBool(LaunchKey, value);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoStart()
        {
            if (!LaunchRequested) return;
            LaunchRequested = false;
            SandboxLauncher.Start();
        }

        static readonly List<Unit> _bots = new List<Unit>();
        static readonly List<(Unit unit, AiDirector ai)> _thinking = new List<(Unit, AiDirector)>();
        static int _seed;

        /// <summary>O personagem do jogador neste cenário (não mexe no perfil).</summary>
        public static CharacterPreset HeroPreset() => Build("Arqueiro").Create();

        static QuickBuilds.Build Build(string name)
        {
            foreach (var b in QuickBuilds.All) if (b.Name == name) return b;
            return QuickBuilds.All[0];
        }

        public static Vector2Int HeroStart(GridManager grid) => new Vector2Int(grid.width / 4, grid.height / 4);

        /// <summary>Chamado no Attach do Sandbox, antes do round. Consome o pedido (Pending).</summary>
        public static void Setup(GridManager grid, GameTuning tuning, List<Unit> units)
        {
            Pending = false;
            Running = true;
            _bots.Clear();
            _botSet.Clear();
            DraftStream.Reset();
            CancelThinking();
            _seed = System.Environment.TickCount;

            if (Bears) { SetupBears(grid, tuning, units); return; }

            var beast = BeastAI.BuildPreset(0, BeastLayer, BeastBudget, BeastAI.BeastSize.Medium);
            beast.presetName = "Fera";
            Add(grid, tuning, units, 2, beast, new Vector2Int(grid.width * 3 / 4, grid.height * 3 / 4), BeastRole.Brute, true);

            var warrior = Build("Guerreiro").Create();
            warrior.grimoire = BeastAI.GrimoireFor(BeastRole.Brute, BeastLayer);
            Add(grid, tuning, units, 3, warrior, new Vector2Int(grid.width * 3 / 4, grid.height / 4), BeastRole.Brute, false);

            var mage = Build("Mago").Create();
            mage.grimoire = BeastAI.GrimoireFor(BeastRole.Caster, BeastLayer + 1);
            Add(grid, tuning, units, 4, mage, new Vector2Int(grid.width / 4, grid.height * 3 / 4), BeastRole.Caster, false);
        }

        static void SetupBears(GridManager grid, GameTuning tuning, List<Unit> units)
        {
            Bears = false;
            var hero = HeroStart(grid);
            var brute = BeastAI.BuildPreset(0, BeastLayer, BeastBudget, BeastAI.BeastSize.Medium);
            brute.presetName = "Urso";   // o nome escolhe o modelo (UnitModel3D.MonsterModelFor)
            brute.grimoire = BeastAI.GrimoireFor(BeastRole.Brute, BeastLayer);
            Add(grid, tuning, units, 2, brute, grid.NearestFreeAnchor(hero + new Vector2Int(14, 0), brute.stats.Footprint), BeastRole.Brute, true);

            var caster = BeastAI.BuildPreset(0, BeastLayer, BeastBudget, BeastAI.BeastSize.Medium);
            caster.presetName = "Urso Conjurador";
            caster.stats.INT = Mathf.Max(caster.stats.INT, 6);
            caster.stats.WIS = Mathf.Max(caster.stats.WIS, 6);
            caster.grimoire = BeastAI.GrimoireFor(BeastRole.Caster, BeastLayer + 1);
            Add(grid, tuning, units, 3, caster, grid.NearestFreeAnchor(hero + new Vector2Int(0, 14), caster.stats.Footprint), BeastRole.Caster, true);
        }

        static void Add(GridManager grid, GameTuning tuning, List<Unit> units, uint id, CharacterPreset preset,
                        Vector2Int at, BeastRole role, bool isBeast)
        {
            var go = new GameObject(preset.presetName);
            var u = go.AddComponent<Unit>();
            u.unitName = preset.presetName;
            u.team = Team.Enemy;
            u.ownerId = 100 + id;   // um dono para cada: ninguém é aliado de ninguém
            u.weaponId = preset.weaponId;
            if (!isBeast)
            {
                Equipment.EnsureKit(preset);
                u.offhandId = preset.offhandId ?? ""; u.headId = preset.headId ?? "";
                u.torsoId = preset.torsoId ?? ""; u.legsId = preset.legsId ?? "";
                if (Equipment.IsTwoHanded(u.weaponId)) u.offhandId = "";
            }
            else u.definitionId = "monster";
            u.modelId = preset.modelId ?? "";
            u.stats = preset.stats.ToAttributeStats();
            u.grimoire = new List<string>(preset.grimoire ?? new List<string>());
            u.aiTier = Tier;
            u.aiRole = (int)role;
            u.Init(grid, at, tuning.enemyTeamColor,
                !string.IsNullOrEmpty(preset.spritePath) ? preset.spritePath : CharacterSpriteCatalog.Default);
            UnitRegistry.Register(id, u);
            units.Add(u);
            _bots.Add(u);
            _botSet.Add(u);
        }

        /// <summary>
        /// Começo do planejamento: cada adversário pensa por conta própria enquanto você monta o seu plano. A busca
        /// das feras planeja "o time das feras"; aqui só a unidade da vez vai como fera na foto, o resto é oponente.
        /// </summary>
        public static void StartThinking(MonoBehaviour host, List<Unit> units, GridManager grid, int round)
        {
            if (!Running) return;
            CancelThinking();
            foreach (var bot in _bots)
            {
                if (bot == null || bot.IsDead || bot.IsBusy || !bot.CanPlanThisRound) continue;
                var teams = new Team[units.Count];
                for (int i = 0; i < units.Count; i++) { teams[i] = units[i].team; units[i].team = units[i] == bot ? Team.Enemy : Team.Player; }
                ulong owner = bot.ownerId;
                bot.ownerId = BeastAI.OwnerId;
                AiDirector ai = null;
                try
                {
                    var state = SimState.Capture(units, grid, round, _seed + (int)UnitRegistry.GetId(bot));
                    // Com host, a IA reproduz o pensamento aos poucos; a barra mostra com Visão arcana, como no multiplayer.
                    ai = new AiDirector(state, AiConfig.ForTier(Tier)) { PacePlayback = host != null };
                    var director = ai;
                    director.Snapshot += (drafts, locked) => Publish(director, drafts);
                }
                catch (System.Exception e) { Debug.LogWarning($"[Batalha] IA de {bot.unitName} não começou: {e}"); }
                finally
                {
                    bot.ownerId = owner;
                    for (int i = 0; i < units.Count; i++) units[i].team = teams[i];
                }
                _thinking.Add((bot, ai));
                if (ai == null) continue;
                if (host != null) host.StartCoroutine(ai.Run()); else ai.RunSync();   // sem host: verificação fora do Play
            }
        }

        static void Publish(AiDirector director, List<PlanDraft> drafts)
        {
            if (director.Cancelled || drafts == null) return;
            foreach (var d in drafts) if (d != null && d.RoundNum == director.RoundNum) DraftStream.Accept(d);
        }

        /// <summary>Fechamento do round: espera até 4 s quem ainda pensa e põe os planos nas unidades.</summary>
        public static IEnumerator ApplyPlans(List<Unit> units, GridManager grid)
        {
            if (!Running) yield break;
            foreach (var t in _thinking) if (t.ai != null) t.ai.Hurry = true;   // plano fechado: a reprodução anda mais rápido
            float until = Time.realtimeSinceStartup + 4f;
            while (Time.realtimeSinceStartup < until && _thinking.Exists(t => t.ai != null && !t.ai.Done && !t.ai.Cancelled))
                yield return null;

            foreach (var (bot, ai) in _thinking)
            {
                if (bot == null || bot.IsDead) continue;
                ulong owner = bot.ownerId;
                bot.ownerId = BeastAI.OwnerId;
                try
                {
                    ai?.ForceFinish();
                    SimPlan plan = null;
                    var result = ai?.Result;
                    if (result != null)
                        foreach (var p in result) if (p != null && p.UnitId == UnitRegistry.GetId(bot)) plan = p;
                    if (plan != null)
                    {
                        UnitPlanWire.ApplyToUnit(PlanMaterializer.ToWire(plan, bot), bot);
                        bot.physDamageTaken = 0; bot.magicDamageTaken = 0;
                    }
                    else BeastAI.Plan(bot, units, grid);
                }
                catch (System.Exception e) { Debug.LogWarning($"[Batalha] plano de {bot.unitName} falhou: {e}"); }
                finally { bot.ownerId = owner; }
            }
            _thinking.Clear();
        }

        static void CancelThinking()
        {
            foreach (var t in _thinking) t.ai?.Cancel();
            _thinking.Clear();
        }
#endif
    }
}
