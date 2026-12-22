#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Qual ação o cenário testa. Um cenário por ação.</summary>
    public enum DefenseMode { Interpose = 0, Block = 1, Dodge = 2 }

    /// <summary>
    /// Cenário de depuração de Interpor, Bloquear ou Esquivar (um por ação), SOMENTE no editor (fora do build).
    /// Menu: Pangea Skirmish > Project > Cenário: Interpor / Bloquear / Esquiva.
    /// Monta, no Sandbox: Atacante (fera Brute) em (4,5) planeja um golpe corpo a corpo no Protegido (aliado) em (9,5).
    /// O Protegido tem Broquel e AGI alta (pode bloquear ou esquivar). O Personagem (herói, você) começa em (5,10)
    /// e pode Interpor. Quando a rodada começa, você recebe as escolhas de reação como num combate normal.
    /// </summary>
    public static class DefenseScenario
    {
        const string PendingKey = "PangeaSkirmish.DefenseScenario.Pending";
        const string LaunchKey = "PangeaSkirmish.DefenseScenario.Launch";
        const string ModeKey = "PangeaSkirmish.DefenseScenario.Mode";
        public static readonly Vector2Int AttackerAt = new Vector2Int(4, 5);
        public static readonly Vector2Int ProtectedAt = new Vector2Int(12, 5);
        /// <summary>Interpor: o herói fica no lado do golpe. Bloquear/Esquiva: o herói fica longe, para não atrapalhar.</summary>
        public static readonly Vector2Int InterposeHeroAt = new Vector2Int(8, 9);
        public static readonly Vector2Int FarHeroAt = new Vector2Int(30, 20);

        /// <summary>Ação testada no próximo cenário (persiste entre a troca de cena).</summary>
        public static DefenseMode Mode
        {
            get => (DefenseMode)SessionState.GetInt(ModeKey, 0);
            set => SessionState.SetInt(ModeKey, (int)value);
        }

        public static bool Pending
        {
            get => SessionState.GetBool(PendingKey, false);
            set => SessionState.SetBool(PendingKey, value);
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

        static Unit _attacker, _protected;
        static bool _armed;

        /// <summary>Posição do herói no cenário, ou a posição normal do Sandbox.</summary>
        public static Vector2Int HeroStart(Vector2Int normal) => Pending ? (Mode == DefenseMode.Interpose ? InterposeHeroAt : FarHeroAt) : normal;

        /// <summary>Chamado no Attach do Sandbox, antes do round. Consome o pedido (Pending).</summary>
        public static void Setup(GridManager grid, GameTuning tuning, List<Unit> units, Unit hero)
        {
            Pending = false;

            // Protegido: aliado do jogador. Bloquear: com Broquel e AGI baixa (força o bloqueio).
            // Esquiva: AGI alta (escolha Esquivar na reação). Interpor: com Broquel (o herói é quem interpõe).
            var pgo = new GameObject("Protegido");
            var prot = pgo.AddComponent<Unit>();
            prot.unitName = "Protegido";
            prot.team = Team.Player;
            prot.ownerId = hero.ownerId;
            prot.isPlayerCharacter = true;
            prot.weaponId = "IronSword";
            bool dodgeTest = Mode == DefenseMode.Dodge;
            prot.offhandId = "Buckler";   // também na Esquiva: as animações próprias precisam do escudo; a escolha é do jogador
            prot.modelId = "AventureiroFbx";   // corpo com as animações próprias de espada e escudo (WeaponClips)
            prot.stats = new UnitStatBlock { STR = 5, VIT = 5, DEX = 5, AGI = dodgeTest ? 9 : 3, INT = 3, WIS = 3,
                Footprint = AttributeStats.DefaultFootprint, AttackRange = 1 }.ToAttributeStats();
            prot.Init(grid, ProtectedAt, tuning.playerTeamColor, CharacterSpriteCatalog.Default);
            UnitRegistry.Register(3, prot);
            units.Add(prot);

            // Atacante: fera corpo a corpo que planeja o golpe no protegido.
            var ago = new GameObject("Atacante");
            var att = ago.AddComponent<Unit>();
            att.unitName = "Atacante";
            att.team = Team.Enemy;
            att.ownerId = BeastAI.OwnerId;
            att.aiTier = 5;
            att.aiRole = (int)BeastRole.Brute;
            att.weaponId = "Claws";
            att.stats = new UnitStatBlock { STR = 7, VIT = 6, DEX = 5, AGI = 5, INT = 3, WIS = 3,
                Footprint = AttributeStats.DefaultFootprint, AttackRange = 1 }.ToAttributeStats();
            att.Init(grid, AttackerAt, tuning.enemyTeamColor, CharacterSpriteCatalog.Default);
            UnitRegistry.Register(2, att);
            units.Add(att);

            _attacker = att;
            _protected = prot;
            _armed = true;
        }

        /// <summary>
        /// Chamado no RoundManager antes de montar a fila de cada unidade. Põe o golpe no plano do atacante
        /// e marca hostPlanned, para a IA legada não replanejar por cima.
        /// </summary>
        public static void BeforeCommit(List<Unit> units)
        {
            if (!_armed || _attacker == null || _attacker.IsDead || _protected == null || _protected.IsDead) return;
            _armed = false;
            _attacker.ResetPlan();
            _attacker.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Unit, TargetUnit = _protected, TargetTile = _protected.anchor });
            _attacker.actionSequence.Add(new ScheduledAction { Type = ActionType.Attack, Index = _attacker.plannedAttacks.Count - 1 });
            _attacker.RecomputePlannedAnchor();
            _attacker.hostPlanned = true;
        }
    }
}
#endif
