#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Cenário de depuração do Salto, SOMENTE no editor (fora do build).
    /// Menu: Pangea Skirmish > Project > Cenário: Dash com visão arcana.
    /// Monta, no Sandbox: fera Brute em (5,5) e herói em (30,5) com Visão arcana ativa (o Salto virou Dash).
    /// A fera recebe um plano de Dash (Alcance + Impacto) em cima do herói, e o herói
    /// confirma o próprio plano pelo botão Confirmar, como um jogador.
    /// </summary>
    public static class LeapScenario
    {
        const string PendingKey = "PangeaSkirmish.LeapScenario.Pending";
        static readonly Vector2Int BeastAt = new Vector2Int(5, 5);
        static readonly Vector2Int HeroAt = new Vector2Int(30, 5);

        /// <summary>Próximo Attach do Sandbox monta o cenário (persiste entre a troca de cena).</summary>
        public static bool Pending
        {
            get => SessionState.GetBool(PendingKey, false);
            set => SessionState.SetBool(PendingKey, value);
        }

        const string LaunchKey = "PangeaSkirmish.LeapScenario.Launch";

        /// <summary>Pedido do menu: ao entrar em Play, inicia o Sandbox (que monta o cenário).</summary>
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

        static Unit _beast;
        static bool _armed;

        /// <summary>Visão arcana ativa em todas as unidades do cenário (mesmos campos que SpellResolver define ao lançar ArcaneSight).</summary>
        public static void GrantArcaneSight(List<Unit> units)
        {
            foreach (var u in units)
            {
                if (u == null || u.IsDead) continue;
                u.foresightRounds = Mathf.Max(u.foresightRounds, 3);
                u.foresightPlans = Mathf.Max(u.foresightPlans, 1);
            }
        }

        /// <summary>Posição do herói no cenário, ou a posição padrão do Sandbox.</summary>
        public static Vector2Int HeroStart(Vector2Int normal) => Pending ? HeroAt : normal;

        /// <summary>Chamado no Attach do Sandbox, antes do round começar. Consome o pedido (Pending).</summary>
        public static void Setup(GridManager grid, GameTuning tuning, List<Unit> units, Unit hero)
        {
            Pending = false;
            var go = new GameObject("Fera Salto");
            var beast = go.AddComponent<Unit>();
            beast.unitName = "Fera Salto";
            beast.team = Team.Enemy;
            beast.ownerId = BeastAI.OwnerId;
            beast.aiTier = 5;
            beast.aiRole = (int)BeastRole.Brute;
            beast.grimoire = new List<string> { "Leap" };
            beast.stats = new UnitStatBlock { STR = 7, VIT = 6, DEX = 5, AGI = 5, INT = 5, WIS = 5,
                Footprint = AttributeStats.DefaultFootprint, AttackRange = 1 }.ToAttributeStats();
            beast.Init(grid, BeastAt, tuning.enemyTeamColor, CharacterSpriteCatalog.Default);
            UnitRegistry.Register(2, beast);
            units.Add(beast);

            // Visão arcana de verdade: mesmos campos que SpellResolver define ao lançar ArcaneSight.
            hero.foresightRounds = Mathf.Max(hero.foresightRounds, 3);
            hero.foresightPlans = Mathf.Max(hero.foresightPlans, 1);

            _beast = beast;
            _armed = true;
        }

        /// <summary>
        /// Chamado no RoundManager antes de a fila de cada unidade ser montada. Põe o Salto no plano da fera
        /// e marca hostPlanned, para a IA legada não replanejar por cima.
        /// </summary>
        public static void BeforeCommit(List<Unit> units)
        {
            if (!_armed || _beast == null || _beast.IsDead) return;
            Unit hero = null;
            foreach (var u in units) if (u.team == Team.Player && !u.IsDead) { hero = u; break; }
            if (hero == null) return;

            _armed = false;
            _beast.ResetPlan();
            int boosts = SpellBoosts.WithLevel(0, SpellBoost.Range, 1);
            boosts = SpellBoosts.WithLevel(boosts, SpellBoost.Impact, 1);
            _beast.plannedSpells.Add(new PlannedSpell { SpellId = "Leap", Boosts = boosts, TargetUnit = hero, TargetTile = hero.anchor });
            _beast.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = _beast.plannedSpells.Count - 1 });
            _beast.RecomputePlannedAnchor();
            _beast.hostPlanned = true;
        }
    }
}
#endif
