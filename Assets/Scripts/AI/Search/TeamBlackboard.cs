// AI/Search/TeamBlackboard.cs
// Protocolo de coordenação entre as feras (2026-12-06). Só no host, nunca vai pela rede.
// Guarda os planos provisórios de cada fera e o que eles reservam no TEMPO SIMULADO (ticks do round):
//  • células do corpo por intervalo de ticks (nenhuma fera planeja ficar onde a aliada vai estar);
//  • áreas perigosas de aliadas (Magma, Lama, Tempestade, Vapor, Muralha) × ticks;
//  • linhas de tiro de aliadas (Muralha em cima delas bloqueia o tiro; corpo em cima é só desempate);
//  • alvo de foco + dano já comprometido (controle de excesso), pedidos de cura, compromissos de cura/buff;
//  • vagas de formação (linha de frente entre as ameaças e as conjuradoras).
// A cura/buff em si é medida pela simulação (Bálsamo segue o corpo do aliado; Compartilhar pega quem está perto);
// o quadro só dá as prioridades e as restrições duras (reservas).

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Corpo de uma fera numa âncora durante [T0, T1) (ticks relativos ao começo do round).</summary>
    public struct CellReservation
    {
        public int Owner;                 // índice em SimState.Units
        public Vector2Int Anchor; public int Fp;
        public int T0, T1;
    }

    /// <summary>Área perigosa (ou bloqueante) criada por uma aliada, válida a partir de T0.</summary>
    public struct AreaReservation
    {
        public int Owner;
        public SpellEffect Kind;
        public int X0, Y0, X1, Y1;
        public int T0, T1;
        public bool Contains(Vector2Int a, int fp) => a.x <= X1 && a.x + fp - 1 >= X0 && a.y <= Y1 && a.y + fp - 1 >= Y0;
    }

    /// <summary>Linha de tiro (centro de quem atira → centro do alvo) durante [T0, T1).</summary>
    public struct LaneReservation
    {
        public int Owner;
        public Vector2Int From, To;
        public int T0, T1;
    }

    public sealed class TeamBlackboard
    {
        public const int Forever = 1 << 20;

        public readonly List<CellReservation> Cells = new List<CellReservation>();
        public readonly List<AreaReservation> Areas = new List<AreaReservation>();
        public readonly List<LaneReservation> Lanes = new List<LaneReservation>();

        /// <summary>Hostil que o time tenta derrubar (−1 = nenhum).</summary>
        public int FocusTarget = -1;
        /// <summary>Dano (centi-HP) que as feras já planejam pôr em cada unidade (pelo resultado conjunto).</summary>
        public long[] DamageCommitted = new long[0];
        /// <summary>Pedidos de cura: urgência ‰ por unidade aliada (0 = não precisa).</summary>
        public int[] HealRequest = new int[0];
        /// <summary>Quem já recebe cura planejada (índice → índice de quem cura; −1 = ninguém).</summary>
        public int[] HealCommittedBy = new int[0];
        /// <summary>Buff de preparo já planejado (bit por SpellEffect) por unidade, para não repetir o mesmo buff.</summary>
        public int[] BuffCommitted = new int[0];
        /// <summary>2026-12-06: os mesmos bits por QUEM comprometeu ([dono * n + unidade]) — a fera rebuscada não
        /// confunde o próprio compromisso (passada anterior) com o de uma aliada.</summary>
        private int[] _buffBy = new int[0];
        /// <summary>Vaga de linha de frente (âncora sugerida) por fera; (int.MinValue) = sem vaga.</summary>
        public Vector2Int[] FrontSlot = new Vector2Int[0];
        public Vector2Int ThreatCentroid, CasterCentroid;
        public bool HasThreats;

        private SimState _s;
        private readonly SimDashWorld _dash = new SimDashWorld();

        public void Reset(SimState s)
        {
            _s = s;
            int n = s.Count;
            if (DamageCommitted.Length != n)
            {
                DamageCommitted = new long[n]; HealRequest = new int[n]; HealCommittedBy = new int[n]; BuffCommitted = new int[n]; FrontSlot = new Vector2Int[n];
            }
            if (_buffBy.Length != n * n) _buffBy = new int[n * n]; else System.Array.Clear(_buffBy, 0, _buffBy.Length);
            Cells.Clear(); Areas.Clear(); Lanes.Clear();
            FocusTarget = -1;
            for (int i = 0; i < n; i++) { DamageCommitted[i] = 0; HealRequest[i] = 0; HealCommittedBy[i] = -1; BuffCommitted[i] = 0; FrontSlot[i] = new Vector2Int(int.MinValue, int.MinValue); }
        }

        // ================================================================ reconstrução

        /// <summary>
        /// Refaz tudo a partir dos planos provisórios (<paramref name="plans"/> indexado por unidade; null = sem plano esperto)
        /// e do resultado conjunto (<paramref name="joint"/>, pode ser null).
        /// </summary>
        public void Rebuild(SimState s, SimPlan[] plans, SimOutcome joint)
        {
            Reset(s);
            var c = s.Consts;
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                if (u.IsDead || !u.Info.IsBeast) continue;
                var p = plans != null && i < plans.Length ? plans[i] : null;
                if (p == null) { ReserveStatic(i, u); continue; }
                ReservePlan(s, i, p);
            }
            // zonas que já existem (lava/lama/tempestade de qualquer um; quem conjurou não sofre a própria lava)
            for (int z = 0; z < s.Field.Count; z++)
            {
                var zn = s.Field.Zones[z];
                if (zn.Kind != SpellEffect.ZoneLava && zn.Kind != SpellEffect.ZoneMud && zn.Kind != SpellEffect.ZoneSandstorm && zn.Kind != SpellEffect.Barrier) continue;
                Areas.Add(new AreaReservation { Owner = zn.CasterIdx, Kind = zn.Kind, X0 = zn.X0, Y0 = zn.Y0, X1 = zn.X1, Y1 = zn.Y1, T0 = 0, T1 = Mathf.Max(1, zn.TicksLeft) });
            }
            ComputeFormation(s);
            if (joint != null && joint.Count == s.Count) ComputeIntents(s, joint, plans);
        }

        /// <summary>Fera sem plano esperto (ocupada/legado): reserva a âncora atual e os destinos da fila, o round todo.</summary>
        private void ReserveStatic(int i, SimUnit u)
        {
            Cells.Add(new CellReservation { Owner = i, Anchor = u.Anchor, Fp = u.Fp, T0 = 0, T1 = Forever });
            var at = u.Anchor;
            for (int k = 0; k < u.QCount; k++)
            {
                var to = SimDash.AfterQueued(_dash, _s, i, at, u.Q[k]);
                if (to == at) continue;
                at = to;
                Cells.Add(new CellReservation { Owner = i, Anchor = to, Fp = u.Fp, T0 = 0, T1 = Forever });
            }
        }

        /// <summary>Linha do tempo do plano: corpo em cada parada, áreas e linhas de tiro.</summary>
        public void ReservePlan(SimState s, int i, SimPlan p)
        {
            var u = s.Units[i]; var c = s.Consts;
            int t = p.StartTicks;
            Vector2Int at = p.StartAnchor;   // depois da fila carregada (andada, Dash cortado pela regra, Passo do vento)
            int since = 0;
            for (int k = 0; k < p.Count; k++)
            {
                var a = p.Actions[k];
                int t1 = t + Mathf.Max(1, a.Ticks);
                switch (a.Type)
                {
                    case ActionType.Move:
                        Cells.Add(new CellReservation { Owner = i, Anchor = at, Fp = u.Fp, T0 = since, T1 = t1 });
                        at = a.Dest; since = t1 - 1;   // chega no último tick da andada
                        break;
                    case ActionType.Attack:
                        if (a.Mode == AttackMode.Unit && a.TargetIdx >= 0 && u.AttackRange(c) > 1)
                        {
                            var tu = s.Units[a.TargetIdx];
                            Lanes.Add(new LaneReservation { Owner = i, From = SimRules.Center(at, u.Fp), To = SimRules.Center(tu.Anchor, tu.Fp), T0 = t, T1 = t1 });
                        }
                        break;
                    case ActionType.Spell:
                    {
                        var d = a.Def;
                        if (d == null) break;
                        if (d.effect == SpellEffect.Leap || d.effect == SpellEffect.Teleport)
                        {
                            Cells.Add(new CellReservation { Owner = i, Anchor = at, Fp = u.Fp, T0 = since, T1 = t1 });
                            at = a.Dest; since = t1 - 1;   // onde o corpo PARA (Dash cortado por parede/degrau), não o ponto mirado
                            break;
                        }
                        if (d.effect == SpellEffect.ZoneLava || d.effect == SpellEffect.ZoneMud || d.effect == SpellEffect.ZoneSandstorm || d.effect == SpellEffect.ZoneSteam)
                        {
                            int r = SimRules.AreaRadius(c, d);
                            var center = a.TargetIdx >= 0 ? SimRules.Center(s.Units[a.TargetIdx].Anchor, s.Units[a.TargetIdx].Fp) : a.TargetTile + new Vector2Int(u.Fp / 2, u.Fp / 2);
                            Areas.Add(new AreaReservation { Owner = i, Kind = d.effect, X0 = center.x - r, Y0 = center.y - r, X1 = center.x + r, Y1 = center.y + r, T0 = t1 - 1, T1 = Forever });
                        }
                        else if (d.effect == SpellEffect.Barrier)
                        {
                            int nP = a.Pieces != null && a.Pieces.Count > 0 ? a.Pieces.Count : 1;
                            for (int q = 0; q < nP; q++)
                            {
                                var pc = a.Pieces != null && a.Pieces.Count > 0 ? a.Pieces[q] : a.TargetTile;
                                Areas.Add(new AreaReservation { Owner = i, Kind = SpellEffect.Barrier, X0 = pc.x, Y0 = pc.y, X1 = pc.x + SpellResolver.WallSize - 1, Y1 = pc.y + SpellResolver.WallSize - 1, T0 = t1 - 1, T1 = Forever });
                            }
                        }
                        else if (d.area <= 0 && d.range > 0 && a.TargetIdx >= 0)
                        {
                            var tu = s.Units[a.TargetIdx];
                            Lanes.Add(new LaneReservation { Owner = i, From = SimRules.Center(at, u.Fp), To = SimRules.Center(tu.Anchor, tu.Fp), T0 = t, T1 = t1 });
                        }
                        if (SpellResolver.IsPrep(d.effect) && i < BuffCommitted.Length)
                        {
                            BuffCommitted[i] |= 1 << (int)d.effect;
                            MarkBuff(i, i, d.effect);
                            int share = d.BoostLevel(SpellBoost.Share);
                            if (share > 0)
                                for (int j = 0; j < s.Count; j++)
                                {
                                    var al = s.Units[j];
                                    if (j == i || al.IsDead || al.Info.Team != u.Info.Team) continue;
                                    if (SimRules.Gap(at, u.Fp, al.Anchor, al.Fp) <= share) { BuffCommitted[j] |= 1 << (int)d.effect; MarkBuff(i, j, d.effect); }
                                }
                        }
                        if (d.effect == SpellEffect.Heal && a.TargetIdx >= 0 && a.TargetIdx < HealCommittedBy.Length) HealCommittedBy[a.TargetIdx] = i;
                        break;
                    }
                }
                t = t1;
            }
            Cells.Add(new CellReservation { Owner = i, Anchor = at, Fp = u.Fp, T0 = since, T1 = Forever });
        }

        /// <summary>Âncora planejada de <paramref name="unit"/> no fim do plano (última reserva sem fim), ou <paramref name="fallback"/>.</summary>
        public Vector2Int PlannedAnchor(int unit, Vector2Int fallback)
        {
            for (int k = Cells.Count - 1; k >= 0; k--)
                if (Cells[k].Owner == unit && Cells[k].T1 >= Forever) return Cells[k].Anchor;
            return fallback;
        }

        /// <summary>
        /// Âncora de <paramref name="unit"/> no tick <paramref name="t"/> segundo o plano reservado (parada em curso), ou
        /// <paramref name="fallback"/>. Cura/alvo de aliada em movimento: onde ela está QUANDO a magia sai, não onde termina.
        /// </summary>
        public Vector2Int PositionAt(int unit, int t, Vector2Int fallback)
        {
            int bestT0 = -1; var at = fallback;
            for (int k = 0; k < Cells.Count; k++)
            {
                var r = Cells[k];
                if (r.Owner != unit || t < r.T0 || t >= r.T1) continue;
                if (r.T0 > bestT0) { bestT0 = r.T0; at = r.Anchor; }
            }
            return at;
        }

        private void MarkBuff(int owner, int unit, SpellEffect e)
        {
            int n = BuffCommitted.Length;
            if (owner >= 0 && owner < n && unit >= 0 && unit < n && _buffBy.Length == n * n) _buffBy[owner * n + unit] |= 1 << (int)e;
        }

        /// <summary>Buff <paramref name="e"/> já comprometido para <paramref name="unit"/> por OUTRA fera que não <paramref name="self"/>?</summary>
        public bool BuffCommittedByOther(int unit, int self, SpellEffect e)
        {
            int n = BuffCommitted.Length;
            if (unit < 0 || unit >= n || _buffBy.Length != n * n) return false;
            int bit = 1 << (int)e;
            for (int o = 0; o < n; o++)
                if (o != self && (_buffBy[o * n + unit] & bit) != 0) return true;
            return false;
        }

        /// <summary>Centro das ameaças (hostis vivos) e das conjuradoras/suportes; vaga de frente para Brutos.</summary>
        private void ComputeFormation(SimState s)
        {
            long tx = 0, ty = 0, cx = 0, cy = 0; int tn = 0, cn = 0; int self = -1;
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                if (u.IsDead) continue;
                if (u.Info.IsBeast)
                {
                    if (self < 0) self = i;
                    var role = CandidateGen.RoleOf(u.Info);
                    if (role == BeastRole.Caster || role == BeastRole.Support) { var cc = SimRules.Center(u.Anchor, u.Fp); cx += cc.x; cy += cc.y; cn++; }
                }
            }
            if (self < 0) return;
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                if (u.IsDead || !s.Shared.Hostile(self, i)) continue;
                var cc = SimRules.Center(u.Anchor, u.Fp); tx += cc.x; ty += cc.y; tn++;
            }
            HasThreats = tn > 0;
            if (tn == 0) return;
            ThreatCentroid = new Vector2Int((int)(tx / tn), (int)(ty / tn));
            CasterCentroid = cn > 0 ? new Vector2Int((int)(cx / cn), (int)(cy / cn)) : ThreatCentroid;
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                if (u.IsDead || !u.Info.IsBeast) continue;
                var role = CandidateGen.RoleOf(u.Info);
                if (role != BeastRole.Brute && role != BeastRole.Skirmisher) continue;
                // 1/3 do caminho das ameaças às conjuradoras (ou a própria ameaça, sem conjuradoras).
                var d = CasterCentroid - ThreatCentroid;
                var slot = cn > 0 ? ThreatCentroid + new Vector2Int(d.x / 3, d.y / 3) : ThreatCentroid;
                FrontSlot[i] = slot - new Vector2Int(u.Fp / 2, u.Fp / 2);
            }
        }

        /// <summary>Foco (maior chance de morte do hostil no resultado conjunto), dano comprometido e pedidos de cura.</summary>
        private void ComputeIntents(SimState s, SimOutcome o, SimPlan[] plans)
        {
            int self = -1;
            for (int i = 0; i < s.Count; i++) if (s.Units[i].Info.IsBeast && !s.Units[i].IsDead) { self = i; break; }
            if (self < 0) return;
            long bestKey = long.MinValue;
            for (int i = 0; i < s.Count; i++)
            {
                var u = s.Units[i];
                DamageCommitted[i] = o.DmgFromBeasts[i];
                if (u.IsDead) continue;
                if (s.Shared.Hostile(self, i))
                {
                    // chance de morte ‰ domina; depois a fração de vida que as feras já tiram; depois menos vida
                    long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
                    long key = o.DeathPermille[i] * 1000000L + (o.DmgFromBeasts[i] * 1000 / Mathf.Max(1, u.Hp)) * 1000 + (1000 - u.Hp * 1000 / maxC);
                    // pela ficha: quem conjura (e depois quem atira) vira o foco quando as chances são parecidas
                    var foe = EnemyProfile.Of(s, i, self, s.Units[self].Anchor);
                    key += foe.Caster ? 2000000L : foe.Ranged ? 1000000L : 0L;   // acima da fração de vida: a ficha decide o foco
                    if (key > bestKey) { bestKey = key; FocusTarget = i; }
                }
                else
                {
                    long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
                    long missing = maxC - Mathf.Max(0, (int)o.HpEnd[i]);
                    int urg = (int)(missing * 1000 / maxC);
                    HealRequest[i] = urg >= 300 || o.DeathPermille[i] >= 150 ? Mathf.Max(urg, (int)o.DeathPermille[i]) : 0;
                }
            }
        }

        // ================================================================ consultas

        /// <summary>O corpo em <paramref name="a"/> durante [t0,t1) bate no corpo reservado de outra fera?</summary>
        public bool CellConflict(int self, Vector2Int a, int fp, int t0, int t1)
        {
            for (int k = 0; k < Cells.Count; k++)
            {
                var r = Cells[k];
                if (r.Owner == self) continue;
                if (r.T1 <= t0 || t1 <= r.T0) continue;
                if (SimRules.Overlap(a, fp, r.Anchor, r.Fp)) return true;
            }
            return false;
        }

        /// <summary>Quantas áreas perigosas de aliadas tocam o corpo em <paramref name="a"/> a partir do tick <paramref name="t"/>.</summary>
        public int HazardAt(int self, Vector2Int a, int fp, int t)
        {
            int n = 0;
            for (int k = 0; k < Areas.Count; k++)
            {
                var r = Areas[k];
                if (t >= r.T1) continue;
                if (r.Owner == self && r.Kind != SpellEffect.Barrier && r.Kind != SpellEffect.ZoneMud) continue;
                if (r.Kind == SpellEffect.ZoneSteam) continue;   // Vapor só atrapalha hostis que atacam de dentro
                if (r.Contains(a, fp)) n++;
            }
            return n;
        }

        /// <summary>A área [x0..x1]×[y0..y1] (zona/Muralha) cobre o corpo reservado de uma aliada ou corta a linha de tiro dela?</summary>
        public bool AreaHitsAllies(int self, int x0, int y0, int x1, int y1, bool blocksLanes, int t)
        {
            for (int k = 0; k < Cells.Count; k++)
            {
                var r = Cells[k];
                if (r.Owner == self || r.T1 <= t) continue;
                if (r.Anchor.x <= x1 && r.Anchor.x + r.Fp - 1 >= x0 && r.Anchor.y <= y1 && r.Anchor.y + r.Fp - 1 >= y0) return true;
            }
            if (blocksLanes)
                for (int k = 0; k < Lanes.Count; k++)
                {
                    var l = Lanes[k];
                    if (l.Owner == self || l.T1 <= t) continue;
                    if (SegmentHitsRect(l.From, l.To, x0, y0, x1, y1)) return true;
                }
            return false;
        }

        /// <summary>O corpo em <paramref name="a"/> fica em cima da linha de tiro de uma aliada durante [t0,t1)?</summary>
        public bool OnAllyLane(int self, Vector2Int a, int fp, int t0, int t1)
        {
            for (int k = 0; k < Lanes.Count; k++)
            {
                var l = Lanes[k];
                if (l.Owner == self || l.T1 <= t0 || t1 <= l.T0) continue;
                if (SegmentHitsRect(l.From, l.To, a.x, a.y, a.x + fp - 1, a.y + fp - 1)) return true;
            }
            return false;
        }

        private static bool SegmentHitsRect(Vector2Int a, Vector2Int b, int x0, int y0, int x1, int y1)
        {
            int n = Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
            for (int i = 1; i < n; i++)   // sem as pontas (quem atira e o alvo)
            {
                var c = SimField.LineCell(a, b, i, n);
                if (c.x >= x0 && c.x <= x1 && c.y >= y0 && c.y <= y1) return true;
            }
            return false;
        }
    }
}
