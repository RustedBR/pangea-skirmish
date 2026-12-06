// AI/Sim/SimReactions.cs
// Escolha de reação usada DENTRO do simulador (2026-12-06). PickBeast é pura (só números visíveis/replicados): o WP-D
// pode chamá-la de BeastReactionPolicy montando ReactorView/ProtectView a partir de Unit, e então a simulação e o jogo
// decidem igual. PickHuman é a heurística para humanos (o simulador não sabe o que o jogador vai clicar).
// Base: RoundManager.AutoPickReaction (RoundManager.cs:3279) + regras do design (Counter com HP > 30%, protege
// conjuração em andamento, HitAgain com reserva de Stamina, defaultReaction do wire).

namespace PangeaSkirmish
{
    /// <summary>O que a política de reação de uma fera enxerga dela mesma.</summary>
    public struct ReactorView
    {
        public int Hp, MaxHp, Sta;
        public float AGI, VIT;
        public bool Large;
        public ReactionKind DefaultReaction;
        public BeastReactionMode Mode;
        public bool CastInProgress;       // cabeça da fila é magia NÃO física já começada (reagir recomeça a magia)
        public int ExpectedIncoming;      // dano esperado do golpe que motivou a reação (pontos; 0 = desconhecido)
        public int HitAgainCost, Reserve; // custo do Hit Again e reserva mínima de Stamina (aiReactionStaminaReserve)
    }

    /// <summary>Quem seria protegido num Interpor.</summary>
    public struct ProtectView
    {
        public bool Valid;
        public int Hp, MaxHp;
    }

    public static class SimReactions
    {
        public static int Bit(ReactionKind k) => 1 << (int)k;
        public static bool Has(int mask, ReactionKind k) => (mask & Bit(k)) != 0;

        /// <summary>Reação determinística de uma fera entre as opções do <paramref name="mask"/>. None = não reage.</summary>
        public static ReactionKind PickBeast(in ReactorView r, int mask, in ProtectView p)
        {
            if (mask == 0) return ReactionKind.None;
            bool guardCast = r.Mode == BeastReactionMode.ProtectCast && r.CastInProgress;
            bool lethal = r.ExpectedIncoming > 0 && r.ExpectedIncoming >= r.Hp;
            if (Has(mask, ReactionKind.CounterAttack))
            {
                if (guardCast) return ReactionKind.None;
                bool ok = r.Mode == BeastReactionMode.Aggressive || r.Hp * 10 > r.MaxHp * 3;
                return ok ? ReactionKind.CounterAttack : ReactionKind.None;
            }
            if (Has(mask, ReactionKind.HitAgain))
            {
                if (guardCast) return ReactionKind.None;
                return r.Sta - r.HitAgainCost >= r.Reserve ? ReactionKind.HitAgain : ReactionKind.None;
            }
            if (Has(mask, ReactionKind.Intercept))
            {
                if (guardCast) return ReactionKind.None;
                // AutoPickReaction (RoundManager.cs:3285): só protege aliada ferida, e se estiver mais inteira que ela.
                bool worth = p.Valid && p.Hp > 0 && (r.Large
                    ? p.Hp * 4 <= p.MaxHp * 3 && r.Hp * 2 > r.MaxHp
                    : p.Hp * 2 <= p.MaxHp && (long)r.Hp * p.MaxHp > (long)p.Hp * r.MaxHp);
                if (r.Mode == BeastReactionMode.Defensive && p.Valid && p.Hp > 0 && p.Hp * 3 <= p.MaxHp && r.Hp * 2 > r.MaxHp) worth = true;
                return worth ? ReactionKind.Intercept : ReactionKind.None;
            }
            bool dodge = Has(mask, ReactionKind.Dodge), block = Has(mask, ReactionKind.Block);
            if (!dodge && !block) return ReactionKind.None;
            if (guardCast && !lethal) return ReactionKind.None;   // proteger a conjuração: aguenta o golpe
            if (r.DefaultReaction == ReactionKind.Dodge && dodge) return ReactionKind.Dodge;
            if (r.DefaultReaction == ReactionKind.Block && block) return ReactionKind.Block;
            if (r.Mode == BeastReactionMode.Defensive && block && r.VIT >= r.AGI) return ReactionKind.Block;
            if (dodge && block) return r.AGI >= r.VIT ? ReactionKind.Dodge : ReactionKind.Block;
            return dodge ? ReactionKind.Dodge : ReactionKind.Block;
        }

        /// <summary>Heurística para humanos: aceita oportunidade e Hit Again; Esquivar se AGI ≥ VIT; Interpor como a fera pequena.</summary>
        public static ReactionKind PickHuman(in ReactorView r, int mask, in ProtectView p)
        {
            if (mask == 0) return ReactionKind.None;
            if (Has(mask, ReactionKind.CounterAttack)) return ReactionKind.CounterAttack;
            if (Has(mask, ReactionKind.HitAgain)) return ReactionKind.HitAgain;
            if (Has(mask, ReactionKind.Intercept))
            {
                bool worth = p.Valid && p.Hp > 0 && p.Hp * 2 <= p.MaxHp && (long)r.Hp * p.MaxHp > (long)p.Hp * r.MaxHp;
                return worth ? ReactionKind.Intercept : ReactionKind.None;
            }
            bool dodge = Has(mask, ReactionKind.Dodge), block = Has(mask, ReactionKind.Block);
            if (r.DefaultReaction == ReactionKind.Dodge && dodge) return ReactionKind.Dodge;
            if (r.DefaultReaction == ReactionKind.Block && block) return ReactionKind.Block;
            if (dodge && block) return r.AGI >= r.VIT ? ReactionKind.Dodge : ReactionKind.Block;
            return dodge ? ReactionKind.Dodge : block ? ReactionKind.Block : ReactionKind.None;
        }

        /// <summary>Vista de uma unidade simulada.</summary>
        public static ReactorView View(SimState s, int idx, int expectedIncomingCenti)
        {
            var u = s.Units[idx]; var c = s.Consts;
            bool casting = u.QCount > 0 && u.Q[0].Type == ActionType.Spell && SimRules.ProvokesOnCast(u.Q[0].Def) && (u.Q[0].Elapsed > 0 || u.Q[0].Paid);
            return new ReactorView
            {
                Hp = u.HpPoints, MaxHp = u.S.MaxHp, Sta = u.Sta, AGI = u.S.AGI, VIT = u.S.VIT, Large = u.Info.Large,
                DefaultReaction = u.DefaultReaction, Mode = u.ReactionMode, CastInProgress = casting,
                ExpectedIncoming = (expectedIncomingCenti + 99) / 100, HitAgainCost = c.ReactCostHitAgain, Reserve = c.ReactionStaminaReserve,
            };
        }

        /// <summary>
        /// Escolha dentro do simulador. Fera esperta → BeastReactionPolicy.PickPure, a MESMA função que o jogo usa
        /// (Interpor por papel + reserva de Stamina), com ExpectedIncoming = 0 como no jogo (ViewOf não sabe o dano do
        /// golpe). Fera legada → PickBeast; outro → PickHuman. 2026-12-06.
        /// </summary>
        public static ReactionKind Pick(SimState s, int idx, int mask, int protectIdx, int expectedIncomingCenti)
        {
            var u = s.Units[idx];
            var p = new ProtectView();
            int protRole = 0;
            if (protectIdx >= 0)
            {
                var pu = s.Units[protectIdx];
                p = new ProtectView { Valid = true, Hp = pu.HpPoints, MaxHp = pu.S.MaxHp };
                if (pu.Info.IsBeast) protRole = pu.Info.AiRole;
            }
            if (u.Info.IsSmart)
            {
                var c = s.Consts;
                var sv = View(s, idx, 0);
                return BeastReactionPolicy.PickPure(sv, mask, p, u.Info.AiRole, protRole, c.ReactionCost(ReactionKind.Dodge), c.ReactionCost(ReactionKind.Block));
            }
            var v = View(s, idx, expectedIncomingCenti);
            return u.Info.IsBeast ? PickBeast(v, mask, p) : PickHuman(v, mask, p);
        }
    }
}
