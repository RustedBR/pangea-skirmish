// AI/BeastReactionPolicy.cs
// Escolha DETERMINÍSTICA da reação de uma fera (2026-12-06). Roda igual em toda máquina: lê só estado replicado
// (HP, Stamina, atributos, papel, fila, defaultReaction/reactionMode vindos do wire).
//  • Fera legada (aiTier 0: tutorial) = regra antiga do RoundManager.AutoPickReaction, intacta.
//  • Fera esperta: SimReactions.PickBeast (a MESMA regra que o simulador usa, para o jogo e a busca concordarem):
//    protege conjuração em andamento (modo ProtectCast), Hit Again só com Stamina acima da reserva, oportunidade com
//    HP > 30% (ou modo Agressivo), defaultReaction do wire. Por cima, duas regras de papel:
//      – Interpor: Bruto inteiro protege Conjurador/Suporte ferido(a) mesmo fora do limiar comum;
//      – Reserva: Esquivar/Bloquear que deixariam a Stamina abaixo de aiReactionStaminaReserve são recusados com
//        HP > 60% (golpe pequeno não vale a reação que falta depois), salvo golpe letal conhecido.

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public static class BeastReactionPolicy
    {
        /// <summary>
        /// Reação escolhida entre <paramref name="options"/> (não vazia). <paramref name="interceptFor"/> = quem seria
        /// protegido num pedido de Interpor (pode ser null). None = não reage.
        /// </summary>
        public static ReactionKind Pick(Unit reactor, List<ReactionKind> options, Unit interceptFor)
        {
            if (reactor == null || options == null || options.Count == 0) return ReactionKind.None;
            if (reactor.aiTier <= 0) return Legacy(reactor, options, interceptFor);

            var T = Tuning.Get();
            int mask = 0;
            for (int i = 0; i < options.Count; i++) mask |= SimReactions.Bit(options[i]);
            var view = ViewOf(reactor, T);
            var prot = new ProtectView();
            if (interceptFor != null && interceptFor.stats != null)
                prot = new ProtectView { Valid = true, Hp = interceptFor.currentHP, MaxHp = Mathf.Max(1, interceptFor.stats.MaxHP) };
            var pick = PickPure(view, mask, prot, reactor.aiRole, interceptFor != null && BeastAI.Controls(interceptFor) ? interceptFor.aiRole : 0,
                                Unit.ReactionCost(ReactionKind.Dodge), Unit.ReactionCost(ReactionKind.Block));
            return pick != ReactionKind.None && !options.Contains(pick) ? ReactionKind.None : pick;
        }

        /// <summary>Vista replicada da fera (o que PickBeast precisa).</summary>
        public static ReactorView ViewOf(Unit u, GameTuning T)
        {
            bool casting = false;
            if (u.queue.Count > 0)
            {
                var q = u.queue[0];
                if (q.Type == ActionType.Spell)
                {
                    var d = q.Spell.Def;
                    casting = SimRules.ProvokesOnCast(d) && (q.Elapsed > 0 || q.Paid);
                }
            }
            return new ReactorView
            {
                Hp = u.currentHP, MaxHp = Mathf.Max(1, u.stats.MaxHP), Sta = u.currentStamina,
                AGI = u.stats.AGI, VIT = u.stats.VIT,
                Large = u.stats.Footprint >= BeastAI.FootprintOf(BeastAI.BeastSize.Large),
                DefaultReaction = u.defaultReaction, Mode = u.reactionMode, CastInProgress = casting,
                ExpectedIncoming = 0,
                HitAgainCost = T != null ? T.reactCostTrueAim : 1,
                Reserve = T != null ? Mathf.Max(0, T.aiReactionStaminaReserve) : 2,
            };
        }

        /// <summary>
        /// Regra pura (testável): PickBeast + Interpor por papel + reserva de Stamina. Mesma entrada → mesma saída.
        /// </summary>
        public static ReactionKind PickPure(in ReactorView r, int mask, in ProtectView p, int reactorRole, int protectRole, int dodgeCost, int blockCost)
        {
            if (mask == 0) return ReactionKind.None;
            bool guardCast = r.Mode == BeastReactionMode.ProtectCast && r.CastInProgress;
            // Interpor por papel: Bruto (ou Escaramuçador) inteiro protege Conjurador/Suporte ferido(a)
            if (SimReactions.Has(mask, ReactionKind.Intercept) && !SimReactions.Has(mask, ReactionKind.CounterAttack) && !SimReactions.Has(mask, ReactionKind.HitAgain) && !guardCast)
            {
                var rr = (BeastRole)reactorRole; var pr = (BeastRole)protectRole;
                bool front = rr == BeastRole.Brute || rr == BeastRole.Skirmisher;
                bool fragile = pr == BeastRole.Caster || pr == BeastRole.Support;
                if (front && fragile && p.Valid && p.Hp > 0 && p.Hp * 4 <= p.MaxHp * 3 && r.Hp * 2 > r.MaxHp) return ReactionKind.Intercept;
            }
            var k = SimReactions.PickBeast(r, mask, p);
            // reserva de Stamina para Esquivar/Bloquear com HP alto (golpe letal conhecido sempre reage)
            if (k == ReactionKind.Dodge || k == ReactionKind.Block)
            {
                int cost = k == ReactionKind.Dodge ? dodgeCost : blockCost;
                bool lethal = r.ExpectedIncoming > 0 && r.ExpectedIncoming >= r.Hp;
                if (!lethal && r.Sta - cost < r.Reserve && r.Hp * 10 > r.MaxHp * 6) return ReactionKind.None;
            }
            return k;
        }

        /// <summary>Cópia fiel do RoundManager.AutoPickReaction (2026-12-01): feras legadas (tutorial, aiTier 0).</summary>
        public static ReactionKind Legacy(Unit reactor, List<ReactionKind> options, Unit interceptFor)
        {
            if (options.Contains(ReactionKind.CounterAttack)) return ReactionKind.CounterAttack;
            if (options.Contains(ReactionKind.Intercept))
            {
                var p = interceptFor;
                bool large = reactor.stats.Footprint >= BeastAI.FootprintOf(BeastAI.BeastSize.Large);
                bool worth = p != null && !p.IsDead && (large
                    ? p.currentHP * 4 <= p.stats.MaxHP * 3 && reactor.currentHP * 2 > reactor.stats.MaxHP
                    : p.currentHP * 2 <= p.stats.MaxHP
                      && reactor.currentHP * p.stats.MaxHP > p.currentHP * reactor.stats.MaxHP);
                if (worth) return ReactionKind.Intercept;
                if (options.Count == 1) return ReactionKind.None;
            }
            if (options.Contains(ReactionKind.Dodge) && options.Contains(ReactionKind.Block))
                return reactor.stats.AGI >= reactor.stats.VIT ? ReactionKind.Dodge : ReactionKind.Block;
            return options[0];
        }
    }
}
