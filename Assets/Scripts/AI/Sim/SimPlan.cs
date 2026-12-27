// AI/Sim/SimPlan.cs
// Plano que a busca monta para uma fera e o PlanMaterializer transforma em UnitPlanWire (2026-12-06).
// CONTRATO (WP-A): os campos abaixo são fixos; o pacote do simulador acrescenta o resto (ações, custos, nota, hash).
// Builder: CanAdd*/Add* projetam Mana/Stamina/âncora a partir dos valores JÁ com a postura do plano
// (Unit.BuildQueueFromPlan chama SetPosture antes de cobrar: Unit.cs:318) e respeitam o orçamento de ticks
// (Unit.RecomputeTickBudget/CanFit, Unit.cs:174/298: a ação precisa COMEÇAR antes de maxQueueTicks).

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Uma ação do plano (espelho de ScheduledAction + listas do Unit, por valor).</summary>
    public struct SimAction
    {
        public ActionType Type;
        public Vector2Int Dest;           // Move: âncora de destino (plannedPath). Leap/Teleport: ONDE O CORPO PARA (Leap: DashRule, pode ser antes do TargetTile)
        public bool Bonus;                // golpe poderoso (Attack). Passo rápido NÃO é gerado pelo builder.
        public bool Aimed;                // Mirar (Attack)
        // Attack
        public AttackMode Mode;           // Unit ou Tile
        public int TargetIdx;             // índice em SimState.Units (−1 = nenhum)
        public uint TargetId;             // UnitRegistry id do alvo (materializador)
        public Vector2Int TargetTile;     // Tile: célula mirada; Spell: tile alvo
        public bool Vertical;
        // Spell
        public string SpellId; public int Boosts; public SpellDef Def; public List<Vector2Int> Pieces; public int WallAct, WallId, WallDir;
        // Wait
        public int WaitTicks;
        // projeção
        public int Ticks;                 // duração com a postura do plano
        public int StartTick;             // tick (relativo ao round) em que começa
        public int ManaCost, StaCost;
    }

    public class SimPlan
    {
        /// <summary>UnitRegistry id da fera.</summary>
        public uint UnitId;
        /// <summary>Postura planejada (nunca Neutral, salvo se nenhuma ajudar).</summary>
        public Posture Posture = Posture.Neutral;
        /// <summary>Reação padrão (UnitPlanWire.defaultReaction).</summary>
        public ReactionKind DefaultReaction = ReactionKind.None;
        /// <summary>Intenção de reação (UnitPlanWire.reactionMode).</summary>
        public BeastReactionMode ReactionMode = BeastReactionMode.Default;

        // ---------------------------------------------------------------- acrescentado pelo WP-B
        public const int MaxActions = 8;
        public readonly SimAction[] Actions = new SimAction[MaxActions];
        public int Count;
        public int TicksUsed;             // ticks do plano (sem os carregados)
        public int ManaCost, StaCost;
        public long Score;
        public int StableHash;
        public string Note;
        // projeção (estado no fim das ações já postas)
        public int UnitIdx = -1;
        public int StartTicks;            // carriedTicks
        public Vector2Int ProjAnchor;
        /// <summary>Onde o corpo está quando a fila que veio do round anterior termina (o plano novo parte daqui).</summary>
        public Vector2Int StartAnchor;
        public int ProjMana, ProjSta, ProjManaLow, ProjStaLow;
        public bool ProjOk = true;
        /// <summary>Stamina dos bônus (golpe poderoso/mirar) — o jogo cobra TUDO no começo do round, antes de qualquer
        /// ação (Unit.BuildQueueFromPlan/ProjectPlan; PlanMaterializer.Project). 2026-12-06.</summary>
        public int UpfrontSta;
        private int _startSta, _carryCost, _carryGain, _haste;   // Pressa que o corpo já tem ou vai ter no fim do plano
        private PostureStats _p;
        private SimState _s;
        private readonly SimDashWorld _dash = new SimDashWorld();

        public int TicksLeft => _s != null ? _s.Shared.Consts.MaxQueueTicks - StartTicks - TicksUsed : 0;

        /// <summary>Começa um plano vazio para a unidade <paramref name="unitIdx"/> com a postura <paramref name="p"/>.</summary>
        public SimPlan Begin(SimState s, int unitIdx, Posture p)
        {
            _s = s; UnitIdx = unitIdx; Posture = p; Count = 0; TicksUsed = 0; ManaCost = 0; StaCost = 0; Score = 0; StableHash = 0; Note = null;
            var u = s.Units[unitIdx];
            UnitId = u.Info.Id;
            StartTicks = u.CarriedTicks;
            ProjAnchor = u.Anchor;
            _p = u.Info.P[(int)p]; _haste = u.HasteRounds > 0 ? u.HasteStep : 0;
            for (int i = 0; i < u.QCount; i++)
            {
                var q = u.Q[i];
                if (q.Type == ActionType.Move) ProjAnchor = q.Dest;
                else if (q.Type == ActionType.Spell && q.Def != null)
                {
                    // Dash da fila que veio do round anterior: o corpo para onde a regra manda (parede, degrau), não no ponto mirado.
                    if (q.Def.effect == SpellEffect.Leap) ProjAnchor = LeapLanding(ProjAnchor, q.TargetTile, q.Def);
                    else if (q.Def.effect == SpellEffect.Teleport) { ProjAnchor = WindRule.Aim(ProjAnchor, q.TargetTile, SimRules.SpellReach(C, u, s.Field, q.Def)); _haste = Mathf.Max(_haste, WindRule.HasteOf(q.Def)); }
                }
            }
            PostureValues(u, p, out ProjMana, out ProjSta, out _);
            // O que veio do round anterior ainda pode ter conta a pagar (magia que não começou) ou a receber (Concentrar, Respirar): o plano novo só conta com a sobra.
            // Só para quem mantém a fila (CarriedTicks > 0, como ApplyPlan): a do jogador volta para o plano dele e já é contada lá.
            _carryCost = _carryGain = 0;
            for (int i = 0; i < u.QCount && u.CarriedTicks > 0; i++)
            {
                var q = u.Q[i]; if (q.IsLost || q.IsReaction) continue;
                if (q.Type == ActionType.Spell && !q.Paid && q.Def != null) { ProjMana = Mathf.Max(0, ProjMana - q.Def.ManaPart); _carryCost += q.Def.StaminaPart; }
                else if (q.Type == ActionType.Concentrate) ProjMana = Mathf.Min(_p.MaxMana, ProjMana + C.ConcentrateMana);
                else if (q.Type == ActionType.Breathe) _carryGain += C.BreatheStamina;
            }
            StartAnchor = ProjAnchor;
            _startSta = ProjSta; UpfrontSta = 0; ProjSta = Mathf.Min(_p.MaxSta, Mathf.Max(0, ProjSta - _carryCost) + _carryGain);
            ProjManaLow = ProjMana; ProjStaLow = ProjSta; ProjOk = true;
            return this;
        }

        /// <summary>Mana/Stamina/HP(centi) depois de SetPosture(p) (Unit.cs:504), sem mexer na unidade.</summary>
        public static void PostureValues(SimUnit u, Posture p, out int mana, out int sta, out int hpCenti)
        {
            var a = u.S; var b = u.Info.P[(int)p];
            int hp = u.Hp, m = u.Mana, st = u.Sta;
            if (p != u.Posture)
            {
                if (b.MaxHp > a.MaxHp && !u.IsDead) hp += (b.MaxHp - a.MaxHp) * 100;
                if (b.MaxMana > a.MaxMana) m += b.MaxMana - a.MaxMana;
                if (b.MaxSta > a.MaxSta) st += b.MaxSta - a.MaxSta;
                hp = Mathf.Min(hp, b.MaxHp * 100); m = Mathf.Min(m, b.MaxMana); st = Mathf.Min(st, b.MaxSta);
            }
            mana = m; sta = st; hpCenti = hp;
        }

        private bool HasRoom => _s != null && Count < MaxActions && StartTicks + TicksUsed < _s.Shared.Consts.MaxQueueTicks;
        private SimConsts C => _s.Shared.Consts;
        private SimUnit U => _s.Units[UnitIdx];

        /// <summary>Passo de andada no fim do plano (Unit.EffectiveMoveStep sem Lama: a projeção não sabe da zona futura).</summary>
        public int ProjMoveStep()
        {
            var u = U;
            if (_s.Field.InZone(ProjAnchor, u.Fp, SpellEffect.ZoneMud)) return 1;
            return Mathf.Max(1, _p.MoveStep - (u.SoakRounds > 0 ? 1 : 0) + (u.FlowRounds > 0 ? 1 : 0) + _haste);
        }

        /// <summary>Alcance do Dash com o passo de andada do fim do plano (SpellResolver.Reach, caso Leap).</summary>
        public int LeapReach(SpellDef def) => SimDash.LeapReach(ProjMoveStep(), def);

        /// <summary>
        /// Onde o Dash mirado em <paramref name="aim"/> deixa o corpo saindo de <paramref name="from"/>: a MESMA conta do jogo
        /// (DashRule), só com terreno e Muralha — onde os corpos vão estar não se sabe no planejamento. Antes a busca
        /// assumia pousar no ponto mirado e planejava o resto do round de uma posição que o jogo nunca dava.
        /// </summary>
        public Vector2Int LeapLanding(Vector2Int from, Vector2Int aim, SpellDef def) => LeapLanding(from, aim, LeapReach(def));

        /// <summary>Igual, com o alcance já calculado (laços de geração de candidatos).</summary>
        public Vector2Int LeapLanding(Vector2Int from, Vector2Int aim, int reach) =>
            DashRule.Trace(from, aim, U.Fp, reach, _dash.Set(_s, UnitIdx, false)).End;

        /// <summary>
        /// Como <see cref="LeapLanding(Vector2Int, Vector2Int, int)"/>, mas contando os corpos de quem está no mapa AGORA: a reta que
        /// passa por dentro de um corpo para antes dele. A geração de candidatos usa esta, senão a fera escolhe pousar "do outro lado
        /// do herói" e o round corta o Dash no corpo dele (2026-12-20). O projetado do plano segue sem corpos: eles se mexem.
        /// </summary>
        public Vector2Int LeapLandingBodies(Vector2Int from, Vector2Int aim, int reach) =>
            DashRule.Trace(from, aim, U.Fp, reach, _dash.Set(_s, UnitIdx, true)).End;

        // ---------------------------------------------------------------- legalidade

        public bool CanAddMove(Vector2Int dest)
        {
            if (!HasRoom || dest == ProjAnchor) return false;
            var u = U;
            var r = _s.Shared.Terrain.ReachableMove(ProjAnchor, ProjMoveStep(), u.Fp);
            for (int i = 0; i < r.Length; i++) if (r[i] == dest) return true;
            return false;
        }

        public bool CanAddAttack(AttackMode mode, int targetIdx, bool power, bool aimed)
        {
            if (!HasRoom) return false;
            if (mode == AttackMode.Unit)
            {
                if (targetIdx < 0 || targetIdx >= _s.Count || _s.Units[targetIdx].IsDead || !_s.Shared.Hostile(UnitIdx, targetIdx)) return false;
            }
            else if (mode != AttackMode.Tile) return false;
            // 2026-12-06: o custo do bônus é cobrado no começo do round — tem de caber junto com os outros bônus, e as
            // magias já postas (StaminaPart) ainda precisam caber depois desse débito (mesma regra do materializador).
            int up = SimRules.UpfrontStamina(C, ActionType.Attack, power, aimed);
            return up <= 0 || StaWalk(UpfrontSta + up, out _, out _);
        }

        /// <summary>
        /// Stamina do plano como o jogo/materializador projeta: começa em (inicial − TODOS os bônus); cada magia paga a
        /// StaminaPart ao começar; Respirar devolve (teto MaxSta). False se algum pagamento faltou.
        /// </summary>
        private bool StaWalk(int upfront, out int end, out int low)
        {
            int st = _startSta - upfront;
            low = st; end = st;
            if (st < 0 || (upfront > 0 && st < _carryCost)) return false;   // o bônus é cobrado no começo: não gasta o que a magia trazida ainda vai pagar, nem conta com o Respirar que não terminou
            int maxS = _p.MaxSta; st = Mathf.Min(maxS, Mathf.Max(0, st - _carryCost) + _carryGain); low = Mathf.Min(low, st);
            for (int i = 0; i < Count; i++)
            {
                ref var a = ref Actions[i];
                if (a.Type == ActionType.Spell)
                {
                    int part = a.Def != null ? a.Def.StaminaPart : 0;
                    if (st < part) { end = st - part; low = Mathf.Min(low, end); return false; }
                    st -= part;
                }
                else if (a.Type == ActionType.Breathe) st = Mathf.Min(maxS, st + C.BreatheStamina);
                low = Mathf.Min(low, st);
            }
            end = st;
            return true;
        }

        /// <summary>Refaz ProjSta/ProjStaLow pela regra do jogo (bônus no começo). ProjOk cai se faltou Stamina.</summary>
        private void RecomputeSta()
        {
            if (!StaWalk(UpfrontSta, out int end, out int low)) ProjOk = false;
            ProjSta = end;
            ProjStaLow = Mathf.Min(ProjStaLow, low);
        }

        public bool CanAddSpell(string spellId, int boosts, int targetIdx, Vector2Int tile)
        {
            if (!HasRoom || string.IsNullOrEmpty(spellId) || !U.Info.Knows(spellId)) return false;
            var def = SpellBoosts.Apply(SpellCatalog.Get(spellId), boosts);
            if (def == null) return false;
            if (ProjMana < def.ManaPart || ProjSta < def.StaminaPart) return false;
            if (def.effect == SpellEffect.Leap || def.effect == SpellEffect.Teleport)
            {
                var u = U;
                // Passo do vento (2026-12-27): alcance pelo deslocamento do corpo, como na mira do jogador e na regra, e só onde ele cai inteiro.
                if (def.effect == SpellEffect.Teleport ? ReachSearch.Chebyshev(ProjAnchor, tile) > ReachAtEnd(def) || !_s.Shared.Terrain.LandFits(tile, u.Fp)
                                                       : SimRules.Gap(ProjAnchor, u.Fp, tile, u.Fp) > LeapReach(def) || !_s.Shared.Terrain.Stands(tile, u.Fp)) return false;
                // Dash que não sai do lugar (parede, penhasco ou Muralha logo na frente) é ação jogada fora.
                if (def.effect == SpellEffect.Leap && LeapLanding(ProjAnchor, tile, def) == ProjAnchor) return false;
            }
            if (targetIdx >= 0 && (targetIdx >= _s.Count || _s.Units[targetIdx].IsDead)) return false;
            return true;
        }

        public bool CanAddConcentrate() => HasRoom && _p.MaxMana > 0;
        public bool CanAddBreathe() => HasRoom;
        public bool CanAddWait() => HasRoom;

        /// <summary>Alcance da magia no fim do plano (com a INT da postura do plano).</summary>
        public int ReachAtEnd(SpellDef s)
        {
            if (s.range <= 0) return s.range;
            int r = Mathf.RoundToInt(s.range * C.SpellRangeMult + _p.INT * C.SpellRangePerINT) + U.Info.SpellRangeBonus + s.rangeCells;
            bool dull = _p.MaxMana > 0 && ProjMana < Mathf.CeilToInt(_p.MaxMana * C.DullManaFraction);
            return dull ? Mathf.Max(1, r - C.DullRangePenalty) : Mathf.Max(1, r);
        }

        // ---------------------------------------------------------------- inclusão (sem checar: chame CanAdd* antes)

        private void Push(ref SimAction a)
        {
            a.StartTick = StartTicks + TicksUsed;
            Actions[Count++] = a;
            TicksUsed += a.Ticks;
            ManaCost += a.ManaCost; StaCost += a.StaCost;
            if (a.Type == ActionType.Attack) UpfrontSta += a.StaCost;
            ProjManaLow = Mathf.Min(ProjManaLow, ProjMana);
            if (ProjMana < 0) ProjOk = false;
            RecomputeSta();
        }

        public void AddMove(Vector2Int dest)
        {
            // Espremer: +1 tick por vão da rota (mesma conta de Unit.RefreshSqueeze; corpo 1×1 e espremer desligado pagam 0).
            int gaps = Mathf.Max(0, _s.Shared.Terrain.MoveGaps(ProjAnchor, dest, U.Fp, ProjMoveStep()));
            var a = new SimAction { Type = ActionType.Move, Dest = dest, TargetIdx = -1, Ticks = SimRules.ActionTicks(C, U.Info, _p, ActionType.Move, false, null) + gaps };
            ProjAnchor = dest;
            Push(ref a);
        }

        public void AddAttack(AttackMode mode, int targetIdx, Vector2Int tile, bool vertical, bool power, bool aimed)
        {
            int st = SimRules.UpfrontStamina(C, ActionType.Attack, power, aimed);
            var a = new SimAction
            {
                Type = ActionType.Attack, Mode = mode, TargetIdx = mode == AttackMode.Unit ? targetIdx : -1,
                TargetId = mode == AttackMode.Unit && targetIdx >= 0 ? _s.Units[targetIdx].Info.Id : 0,
                TargetTile = tile, Vertical = vertical, Bonus = power, Aimed = aimed, StaCost = st,
                Ticks = SimRules.ActionTicks(C, U.Info, _p, ActionType.Attack, power, null),
            };
            Push(ref a);   // Stamina refeita em Push (bônus cobrado no começo do round)
        }

        public void AddSpell(string spellId, int boosts, int targetIdx, Vector2Int tile, List<Vector2Int> pieces = null, int wallAct = 0, int wallId = 0, int wallDir = 0)
        {
            var def = SpellBoosts.Apply(SpellCatalog.Get(spellId), boosts);
            // Dest = onde o corpo para: Dash pela DashRule (pode parar antes do ponto mirado); Passo do vento no ponto.
            var dest = def != null && def.effect == SpellEffect.Leap ? LeapLanding(ProjAnchor, tile, def) : tile;
            var a = new SimAction
            {
                Type = ActionType.Spell, SpellId = spellId, Boosts = boosts, Def = def, TargetIdx = targetIdx,
                TargetId = targetIdx >= 0 ? _s.Units[targetIdx].Info.Id : 0, TargetTile = tile, Pieces = pieces, Dest = dest, WallAct = wallAct, WallId = wallId, WallDir = wallDir,
                ManaCost = def != null ? def.ManaPart : 0, StaCost = def != null ? def.StaminaPart : 0,
                Ticks = SimRules.ActionTicks(C, U.Info, _p, ActionType.Spell, false, def),
            };
            ProjMana -= a.ManaCost;   // Stamina: refeita em Push
            if (def != null && (def.effect == SpellEffect.Leap || def.effect == SpellEffect.Teleport)) ProjAnchor = dest;
            _haste = Mathf.Max(_haste, WindRule.HasteOf(def));
            Push(ref a);
        }

        public void AddConcentrate()
        {
            var a = new SimAction { Type = ActionType.Concentrate, TargetIdx = -1, Ticks = SimRules.ActionTicks(C, U.Info, _p, ActionType.Concentrate, false, null) };
            Push(ref a);
            ProjMana = Mathf.Min(_p.MaxMana, ProjMana + C.ConcentrateMana);
        }

        public void AddBreathe()
        {
            var a = new SimAction { Type = ActionType.Breathe, TargetIdx = -1, Ticks = SimRules.ActionTicks(C, U.Info, _p, ActionType.Breathe, false, null) };
            Push(ref a);   // a devolução de Stamina entra no StaWalk
        }

        /// <summary>Esperar <paramref name="ticks"/> ticks (o materializador emite ticks/ticksWait entradas Wait).</summary>
        public void AddWait(int ticks = 1)
        {
            int w = Mathf.Max(1, C.TicksWait);
            int n = Mathf.Max(1, (ticks + w - 1) / w);
            var a = new SimAction { Type = ActionType.Wait, TargetIdx = -1, WaitTicks = n * w, Ticks = n * w };
            Push(ref a);
        }

        /// <summary>Tira a última ação (a projeção é refeita do zero).</summary>
        public void Pop()
        {
            if (Count == 0) return;
            int n = Count - 1;
            var tmp = new SimAction[n];
            System.Array.Copy(Actions, tmp, n);
            Begin(_s, UnitIdx, Posture);
            for (int i = 0; i < n; i++) Replay(tmp[i]);
        }

        /// <summary>Tira os Esperar do fim: tempo que ainda dá para usar.</summary>
        public void TrimWaits() { while (Count > 0 && Actions[Count - 1].Type == ActionType.Wait) Pop(); }
        /// <summary>Sobrou ação sem uso no round? (Esperar no fim também é sobra)</summary>
        public bool Idle => TicksLeft > 0 || (Count > 0 && Actions[Count - 1].Type == ActionType.Wait);
        /// <summary>Ainda falta Mana ou Stamina no fim do plano?</summary>
        public bool NeedsMana => ProjMana < _p.MaxMana; public bool NeedsStamina => ProjSta < _p.MaxSta;

        private void Replay(in SimAction a)
        {
            switch (a.Type)
            {
                case ActionType.Move: AddMove(a.Dest); break;
                case ActionType.Attack: AddAttack(a.Mode, a.TargetIdx, a.TargetTile, a.Vertical, a.Bonus, a.Aimed); break;
                case ActionType.Spell: AddSpell(a.SpellId, a.Boosts, a.TargetIdx, a.TargetTile, a.Pieces, a.WallAct, a.WallId, a.WallDir); break;
                case ActionType.Concentrate: AddConcentrate(); break;
                case ActionType.Breathe: AddBreathe(); break;
                default: AddWait(a.WaitTicks > 0 ? a.WaitTicks : a.Ticks); break;
            }
        }

        /// <summary>Copia o plano (sem alocar se <paramref name="dst"/> já existe).</summary>
        public SimPlan CopyTo(SimPlan dst)
        {
            dst = dst ?? new SimPlan();
            dst.UnitId = UnitId; dst.Posture = Posture; dst.DefaultReaction = DefaultReaction; dst.ReactionMode = ReactionMode;
            System.Array.Copy(Actions, dst.Actions, Count);
            dst.Count = Count; dst.TicksUsed = TicksUsed; dst.ManaCost = ManaCost; dst.StaCost = StaCost; dst.Score = Score;
            dst.StableHash = StableHash; dst.Note = Note; dst.UnitIdx = UnitIdx; dst.StartTicks = StartTicks; dst.StartAnchor = StartAnchor; dst.ProjAnchor = ProjAnchor;
            dst.ProjMana = ProjMana; dst.ProjSta = ProjSta; dst.ProjManaLow = ProjManaLow; dst.ProjStaLow = ProjStaLow; dst.ProjOk = ProjOk;
            dst.UpfrontSta = UpfrontSta; dst._startSta = _startSta; dst._carryCost = _carryCost; dst._carryGain = _carryGain; dst._haste = _haste;
            dst._p = _p; dst._s = _s;
            return dst;
        }

        /// <summary>Hash estável do conteúdo (FNV-1a): postura, reação e ações (sem Score/Note).</summary>
        public int ComputeHash()
        {
            unchecked
            {
                uint h = 2166136261;
                void Mix(int v) { h = (h ^ (uint)v) * 16777619; }
                Mix((int)UnitId); Mix((int)Posture); Mix((int)DefaultReaction); Mix((int)ReactionMode); Mix(Count);
                for (int i = 0; i < Count; i++)
                {
                    var a = Actions[i];
                    Mix((int)a.Type); Mix(a.Dest.x); Mix(a.Dest.y); Mix(a.Bonus ? 1 : 0); Mix(a.Aimed ? 1 : 0);
                    Mix((int)a.Mode); Mix((int)a.TargetId); Mix(a.TargetTile.x); Mix(a.TargetTile.y); Mix(a.Vertical ? 1 : 0);
                    Mix(a.Boosts); Mix(a.WaitTicks);
                    if (a.SpellId != null) for (int k = 0; k < a.SpellId.Length; k++) Mix(a.SpellId[k]);
                    if (a.Pieces != null) for (int k = 0; k < a.Pieces.Count; k++) { Mix(a.Pieces[k].x); Mix(a.Pieces[k].y); }
                    if (a.WallAct != 0 || a.WallId != 0) { Mix(a.WallAct); Mix(a.WallId); Mix(a.WallDir); }
                }
                StableHash = (int)h;
                return StableHash;
            }
        }
    }
}
