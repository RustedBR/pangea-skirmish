// AI/Search/OpponentModel.cs
// Previsão JUSTA dos oponentes (2026-12-06, DECISIONS): só o que está visível na captura (SimState já é justa).
// Cada oponente recebe um arquétipo REATIVO (OpponentPolicy) escolhido pelo estado visível (arma, INT×STR, HP%,
// distância); o modelo devolve até cfg.OpponentArchetypes VARIANTES (conjuntos de arquétipos) com peso ‰:
//   0 = o mais provável por unidade; 1 = todos focam a fera mais fraca (pior caso de foco);
//   2 = segurar/defender (quem está ferido recua, os outros seguram posição); 3 = todos agressivos (pior caso de pressão).
// O peso do pior caso cresce com a aversão a risco do tier. Feras com Visão arcana leem os rascunhos humanos
// (FeedDraft no host): o rascunho vira plano FIXO (peso 700‰; 900‰ se confirmado) — só para essas feras.
// Também dá o "mapa de ameaça" barato para podar andadas (CandidateGen): dano por golpe dos hostis que alcançam
// a âncora em até 2 andadas.

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    public sealed class OpponentVariant
    {
        public OpponentPolicySet Set;
        public int Weight;                // ‰
    }

    public sealed class OpponentModel
    {
        private readonly List<OpponentVariant> _plain = new List<OpponentVariant>();
        private readonly List<OpponentVariant> _seen = new List<OpponentVariant>();
        private readonly Dictionary<uint, (SimPlan plan, bool locked)> _known = new Dictionary<uint, (SimPlan, bool)>();
        private SimState _s;
        private AiConfig _cfg;
        private int[] _hitDmg = new int[0];     // dano esperado por golpe (pontos) de cada unidade, contra corpo médio
        private int[] _threatReach = new int[0];

        public int KnownCount => _known.Count;

        public void Build(SimState s, AiConfig cfg)
        {
            _s = s; _cfg = cfg;
            int n = s.Count;
            _hitDmg = new int[n]; _threatReach = new int[n];
            for (int i = 0; i < n; i++)
            {
                var u = s.Units[i];
                int tiles = Mathf.Max(1, Mathf.Min(u.Info.ShapeTiles, 4));
                int cnt = u.S.Curve.Count(tiles);
                int phys = Mathf.RoundToInt(u.S.Curve.PerTile(cnt) * cnt);
                int spell = u.Info.BestDamageSpell != null ? SimRules.SpellAmount(s.Consts, u.Info, u.S, u.Info.BestDamageSpell) : 0;
                _hitDmg[i] = Mathf.Max(1, Mathf.Max(phys, spell));
                int reach = u.AttackRange(s.Consts);
                if (u.Info.BestDamageSpell != null) reach = Mathf.Max(reach, SimRules.SpellReach(s.Consts, u, s.Field, u.Info.BestDamageSpell));
                _threatReach[i] = reach + 2 * u.MoveStep(s.Field);
            }
            Rebuild();
        }

        private void Rebuild()
        {
            BuildVariants(_plain, false);
            BuildVariants(_seen, true);
        }

        /// <summary>Arquétipo principal pelo visível.</summary>
        public static OpponentArchetype Primary(SimState s, int i)
        {
            var u = s.Units[i];
            long maxC = Mathf.Max(1, u.S.MaxHp) * 100L;
            if (u.Hp * 100 < maxC * 35) return OpponentArchetype.Defender;
            if (u.Info.BestDamageSpell != null && u.S.INT >= u.S.STR && u.Mana >= u.Info.BestDamageSpell.ManaPart) return OpponentArchetype.Caster;
            return OpponentArchetype.Aggressor;
        }

        private void BuildVariants(List<OpponentVariant> list, bool useKnown)
        {
            list.Clear();
            var s = _s; int n = s.Count;
            int k = Mathf.Clamp(_cfg != null ? _cfg.OpponentArchetypes : 1, 1, 4);
            int risk = _cfg != null ? _cfg.RiskAversionPct : 50;
            var weights = new int[k];
            if (k == 1) weights[0] = 1000;
            else
            {
                // pior caso (último) leva risk/4 ‰·10; o resto dividido com o principal pesando o dobro
                int worst = k >= 3 ? Mathf.Clamp(risk * 3, 100, 300) : 0;
                int rest = 1000 - worst;
                int mids = k - 1 - (worst > 0 ? 1 : 0);
                int unit = rest / (2 + mids);
                weights[0] = rest - unit * mids;
                for (int m = 1; m <= mids; m++) weights[m] = unit;
                if (worst > 0) weights[k - 1] = worst;
            }
            for (int v = 0; v < k; v++)
            {
                var set = new OpponentPolicySet().Resize(n);
                for (int i = 0; i < n; i++)
                {
                    var u = s.Units[i];
                    if (u.Info.IsBeast) { set.ByIndex[i] = OpponentArchetype.Aggressor; continue; }
                    var prim = Primary(s, i);
                    OpponentArchetype a;
                    switch (v)
                    {
                        case 0: a = prim; break;
                        case 1: a = prim == OpponentArchetype.Caster ? OpponentArchetype.Caster : OpponentArchetype.Focuser; break;
                        case 2: a = prim == OpponentArchetype.Defender ? OpponentArchetype.Defender : (k == 3 ? OpponentArchetype.Aggressor : OpponentArchetype.Holder); break;
                        default: a = OpponentArchetype.Aggressor; break;
                    }
                    if (k == 3 && v == 2) a = OpponentArchetype.Aggressor;   // com 3 variantes a última é o pior caso
                    set.ByIndex[i] = a;
                }
                list.Add(new OpponentVariant { Set = set, Weight = weights[v] });
            }
            if (!useKnown || _known.Count == 0) return;
            // Rascunhos vistos: variantes com o plano fixo (peso 700‰ / 900‰ confirmado) + o modelo reativo no resto.
            int wKnown = 700;
            foreach (var kv in _known) if (kv.Value.locked) { wKnown = 900; break; }
            var fixedSet = new OpponentPolicySet().Resize(n);
            System.Array.Copy(list[0].Set.ByIndex, fixedSet.ByIndex, n);
            foreach (var kv in _known)
            {
                int idx = s.IndexOf(kv.Key);
                if (idx >= 0) fixedSet.FixedPlans[idx] = kv.Value.plan;
            }
            for (int v = 0; v < list.Count; v++) list[v].Weight = list[v].Weight * (1000 - wKnown) / 1000;
            list.Insert(0, new OpponentVariant { Set = fixedSet, Weight = wKnown });
        }

        /// <summary>Variantes ponderadas (soma ≈ 1000). <paramref name="withVision"/>: a fera tem Visão arcana.</summary>
        public List<OpponentVariant> Variants(bool withVision) => withVision && _known.Count > 0 ? _seen : _plain;

        // ================================================================ rascunhos (Visão arcana)

        /// <summary>Rascunho humano visto (só aplicado em limite de passada pelo TeamPlanner).</summary>
        public void SetKnownDraft(PlanDraft d)
        {
            if (d == null || _s == null) return;
            var p = FromDraft(_s, d);
            if (p == null) { _known.Remove(d.UnitId); }
            else _known[d.UnitId] = (p, d.Locked || d.Source == DraftSource.HumanConfirmed);
            Rebuild();
        }

        /// <summary>Rascunho → plano simulável do humano (bloco que não cabe é pulado; carregado fica na fila capturada).</summary>
        public static SimPlan FromDraft(SimState s, PlanDraft d)
        {
            int idx = s.IndexOf(d.UnitId);
            if (idx < 0 || s.Units[idx].IsDead || s.Units[idx].Info.IsBeast) return null;
            var p = new SimPlan().Begin(s, idx, d.Posture);
            bool keepCarried = s.Units[idx].CarriedTicks <= 0;
            for (int k = 0; k < d.Blocks.Count; k++)
            {
                var b = d.Blocks[k];
                if (b.Carried && !keepCarried) continue;
                int tgt = b.TargetUnitId != 0 ? s.IndexOf(b.TargetUnitId) : -1;
                switch (b.Type)
                {
                    case ActionType.Move:
                        if (p.CanAddMove(b.Dest)) p.AddMove(b.Dest);
                        break;
                    case ActionType.Attack:
                        if (tgt >= 0 && p.CanAddAttack(AttackMode.Unit, tgt, b.Bonus, b.Aimed)) p.AddAttack(AttackMode.Unit, tgt, s.Units[tgt].Anchor, false, b.Bonus, b.Aimed);
                        else if (b.HasTargetTile && p.CanAddAttack(AttackMode.Tile, -1, b.Bonus, b.Aimed)) p.AddAttack(AttackMode.Tile, -1, b.TargetTile, false, b.Bonus, b.Aimed);
                        break;
                    case ActionType.Spell:
                    {
                        var tile = b.HasTargetTile ? b.TargetTile : (tgt >= 0 ? s.Units[tgt].Anchor : p.ProjAnchor);
                        var def = SpellCatalog.Get(b.SpellId);
                        if (def != null && (def.effect == SpellEffect.Leap || def.effect == SpellEffect.Teleport)) tile = b.Dest;
                        if (p.CanAddSpell(b.SpellId, b.Boosts, tgt, tile)) p.AddSpell(b.SpellId, b.Boosts, tgt, tile, b.Pieces, b.WallAct, b.WallId, b.WallDir);
                        break;
                    }
                    case ActionType.Concentrate: if (p.CanAddConcentrate()) p.AddConcentrate(); break;
                    case ActionType.Breathe: if (p.CanAddBreathe()) p.AddBreathe(); break;
                    case ActionType.Wait: if (p.CanAddWait()) p.AddWait(Mathf.Max(1, b.Ticks)); break;
                }
            }
            return p;
        }

        // ================================================================ mapa de ameaça (poda de andadas)

        /// <summary>
        /// Dano esperado (pontos) que <paramref name="selfIdx"/> leva parado em <paramref name="a"/>: soma do golpe de cada
        /// hostil vivo que alcança a âncora em até 2 andadas. Barato (sem simulação); só prior.
        /// </summary>
        public int Threat(int selfIdx, Vector2Int a, int fp)
        {
            var s = _s; int sum = 0;
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(selfIdx, i)) continue;
                int g = SimRules.Gap(a, fp, e.Anchor, e.Fp);
                if (g <= _threatReach[i]) sum += _hitDmg[i];
            }
            return sum;
        }

        /// <summary>Dano por golpe esperado da unidade <paramref name="i"/> (pontos).</summary>
        public int HitDamage(int i) => i >= 0 && i < _hitDmg.Length ? _hitDmg[i] : 1;

        /// <summary>Maior alcance de golpe corpo a corpo de um hostil (reação de oportunidade) perto de <paramref name="a"/>.</summary>
        public static bool InHostileMeleeReach(SimState s, int selfIdx, Vector2Int a, int fp)
        {
            for (int i = 0; i < s.Count; i++)
            {
                var e = s.Units[i];
                if (e.IsDead || !s.Shared.Hostile(selfIdx, i) || !e.Info.Melee) continue;
                if (SimRules.Gap(a, fp, e.Anchor, e.Fp) <= e.RangeFrom(s.Consts, s.Shared.Terrain, e.Anchor, a, fp)) return true;
            }
            return false;
        }
    }
}
