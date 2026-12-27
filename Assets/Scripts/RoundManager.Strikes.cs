using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Golpes da mesma ação ao mesmo tempo (2026-12-25, Marcus). Antes cada golpe esperava o anterior inteiro (animação, golpe de
    /// oportunidade, esquiva, empurrão), mesmo do outro lado do mapa. Agora um golpe começa assim que nenhum golpe ANTES dele na iniciativa
    /// envolva as mesmas pessoas, nem alguém perto delas. Quem disputa a mesma pessoa continua em ordem de iniciativa.
    /// Um por vez, como sempre: em rede (a ordem dos dados e das janelas tem de ser igual em toda máquina) e quando alguém envolvido
    /// ainda pode reagir (a janela de reação é uma só na tela). Na batalha dos exércitos não há janela: lá todos podem sair juntos.
    /// </summary>
    public partial class RoundManager
    {
        /// <summary>Distância entre dois golpes para não se misturarem: empurrão e esquiva andam até 3 casas.</summary>
        public const int StrikeSpacing = 4;

        /// <summary>Há mais de um golpe tocando agora: ninguém mexe na câmera lenta.</summary>
        private bool _together;

        /// <summary>Quem um golpe envolve. <see cref="Alone"/>: precisa da tela só para ele.</summary>
        public struct StrikeCast
        {
            public List<Unit> Units;
            public bool Alone;
        }

        /// <summary>Os dois golpes podem se misturar? Mesma pessoa, ou corpos a menos de <see cref="StrikeSpacing"/> casas.</summary>
        public static bool Clash(StrikeCast a, StrikeCast b)
        {
            if (a.Alone || b.Alone) return true;
            foreach (var x in a.Units)
                foreach (var y in b.Units)
                    if (x == y || GridManager.FootprintGap(x.anchor, x.stats.Footprint, y.anchor, y.stats.Footprint) <= StrikeSpacing) return true;
            return false;
        }

        /// <summary>
        /// Quais golpes da fila podem começar agora: cada um só espera os que já estão tocando e os que vêm antes dele na iniciativa.
        /// </summary>
        public static List<int> Ready(List<StrikeCast> waiting, List<StrikeCast> playing)
        {
            var go = new List<int>();
            for (int i = 0; i < waiting.Count; i++)
            {
                bool free = true;
                foreach (var p in playing) if (Clash(waiting[i], p)) { free = false; break; }
                for (int k = 0; k < i && free; k++) if (Clash(waiting[i], waiting[k])) free = false;
                if (free) go.Add(i);
            }
            return go;
        }

        private StrikeCast CastOf(Unit u, PlannedAttack atk)
        {
            var c = new StrikeCast { Units = new List<Unit> { u } };
            if (RuntimeMultiplayerSession.IsMultiplayer) { c.Alone = true; return c; }
            void Add(Unit x) { if (x != null && !x.IsDead && !c.Units.Contains(x)) c.Units.Add(x); }
            bool swing = u.swingVertical; u.swingVertical = atk.Vertical;
            var target = atk.Mode == AttackMode.Unit ? atk.TargetUnit : atk.Mode == AttackMode.Auto ? AttackResolver.FindTargetInRange(u, _units) : null;
            Add(target);
            var aim = atk.Mode == AttackMode.Tile ? atk.TargetTile : target != null ? AttackShape.Center(target.anchor, target.stats.Footprint) : AttackShape.Center(u.anchor, u.stats.Footprint);
            foreach (var (hit, _, _) in AttackResolver.Preview(u, u.anchor, aim, atk.Mode == AttackMode.Tile && !atk.Clamped, _units, target))
            {
                Add(hit);
                // Quem vai se pôr na frente anda até lá: também faz parte do golpe.
                foreach (var a in _units)
                    if (a != hit && a != u && !a.IsDead && !a.IsHostileTo(hit) && a.CanReact(ReactionKind.Intercept)
                        && (!BeastAI.Controls(a) || BeastReactionPolicy.Pick(a, new List<ReactionKind> { ReactionKind.Intercept }, hit) == ReactionKind.Intercept)
                        && GuardPlan(a, hit, u) != null) Add(a);
            }
            if (WillProvokeShot(u)) foreach (var e in CounterCandidates(u, u.anchor, null)) Add(e);
            u.swingVertical = swing;
            foreach (var x in c.Units) if (x.perfectDodges > 0 || (!ArmyScenario.Running && x.remainingReactions > 0)) c.Alone = true;
            return c;
        }

        private IEnumerator RunStrikes(List<(Unit u, PlannedAttack atk, bool incr, bool aimed)> sorted, StrikeSlot slot)
        {
            _together = false;
            var waiting = new List<(Unit u, PlannedAttack atk, bool incr, bool aimed)>(sorted);
            var playing = new List<StrikeCast>(); int ended = 0;
            var outside = new StrikeState(); outside.Save(this);
            while (waiting.Count > 0 || playing.Count > 0)
            {
                waiting.RemoveAll(a => a.u.IsDead || !slot.WillHit.ContainsKey(a.u));
                var casts = waiting.ConvertAll(a => CastOf(a.u, a.atk));
                var go = Ready(casts, playing);
                if (playing.Count == 0 && go.Count == 1 && (waiting.Count == 1 || casts[0].Alone))
                {   // sozinho: do jeito de sempre
                    var a = waiting[go[0]]; waiting.RemoveAt(go[0]);
                    yield return StrikeOne(slot, a.u, a.atk, a.incr, a.aimed);
                    outside.Save(this);
                    continue;
                }
                foreach (int i in go)
                {
                    var a = waiting[i]; var cast = casts[i];
                    playing.Add(cast);
                    StartCoroutine(Apart(StrikeOne(slot, a.u, a.atk, a.incr, a.aimed), () => { playing.Remove(cast); ended++; }));
                }
                for (int k = go.Count - 1; k >= 0; k--) waiting.RemoveAt(go[k]);
                int seen = ended;
                _together = playing.Count > 1;
                while (playing.Count > 0 && ended == seen) yield return null;
                _together = playing.Count > 0;
            }
            _together = false;
            outside.Load(this);
        }

        /// <summary>Roda um golpe com o próprio estado: antes de cada pedaço ele volta ao lugar, e depois é guardado.</summary>
        private IEnumerator Apart(IEnumerator strike, System.Action onEnd)
        {
            var flow = Flow.Smooth(strike); var mine = new StrikeState();
            while (true)
            {
                bool more;
                mine.Load(this);
                try { more = flow.MoveNext(); }
                catch (System.Exception ex) { Debug.LogException(ex); more = false; }   // um golpe com erro não prende o round
                mine.Save(this);
                if (!more) break;
                yield return flow.Current;
            }
            onEnd();
        }

        /// <summary>Tudo o que um golpe em andamento guarda fora dele (campos da rodada e do resolvedor).</summary>
        private class StrikeState
        {
            private Unit _attacker, _guard, _guardFor, _counter, _reactor, _againTarget;
            private bool _counterHit, _applied, _defer;
            private ReactionKind _kind;
            private Vector2Int? _againAim, _againEmpty, _lock, _from;
            private AttackResolver.LastStrike _last;
            private readonly List<(Unit u, Vector2Int from)> _dodges = new List<(Unit, Vector2Int)>();
            private readonly List<(Unit target, Unit attacker)> _autoDodges = new List<(Unit, Unit)>();
            private readonly List<SpellResolver.PushOrder> _pushes = new List<SpellResolver.PushOrder>();

            private static void Copy<T>(List<T> from, List<T> to) { to.Clear(); to.AddRange(from); }

            public void Save(RoundManager r)
            {
                _attacker = r._reactionAttacker; _guard = r._interceptedBy; _guardFor = r._interceptFor; _counter = r._pendingCounter; _reactor = r._lastReactor; _againTarget = r._hitAgainTarget;
                _counterHit = r._lastCounterHit; _applied = r._reactionApplied; _kind = r._lastApplied; _againAim = r._hitAgainAim; _againEmpty = r._hitAgainEmptyAim;
                _lock = AttackResolver.AimLock; _from = AttackResolver.GuardedFrom; _last = AttackResolver.Last; _defer = SpellResolver.DeferPushes;
                Copy(r._pendingDodges, _dodges); Copy(AttackResolver.PendingAutoDodges, _autoDodges); Copy(SpellResolver.PendingPushes, _pushes);
            }

            public void Load(RoundManager r)
            {
                r._reactionAttacker = _attacker; r._interceptedBy = _guard; r._interceptFor = _guardFor; r._pendingCounter = _counter; r._lastReactor = _reactor; r._hitAgainTarget = _againTarget;
                r._lastCounterHit = _counterHit; r._reactionApplied = _applied; r._lastApplied = _kind; r._hitAgainAim = _againAim; r._hitAgainEmptyAim = _againEmpty;
                AttackResolver.AimLock = _lock; AttackResolver.GuardedFrom = _from; AttackResolver.Last = _last; SpellResolver.DeferPushes = _defer;
                Copy(_dodges, r._pendingDodges); Copy(_autoDodges, AttackResolver.PendingAutoDodges); Copy(_pushes, SpellResolver.PendingPushes);
            }
        }
    }
}
