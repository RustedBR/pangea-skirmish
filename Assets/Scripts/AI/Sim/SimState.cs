// AI/Sim/SimState.cs
// Estado inteiro da batalha para o simulador + captura (2026-12-06). Capture é o ÚNICO leitor de Units vivas na IA.
// CONTRATO (WP-A): a assinatura de Capture é fixa; o pacote do simulador preenche o resto.
// JUSTIÇA: de quem não é fera, a captura lê só o visível — âncora, HP/Mana/Stamina, postura ATUAL, estados, marcas de
// custo da fila (reação/tempo perdido), a cabeça da fila em andamento e as entradas Carried=true do COMEÇO do plano
// (com o índice correspondente em plannedPath/plannedAttacks/plannedSpells). Nada além do prefixo carregado.

using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Dados imutáveis de uma captura, compartilhados por todos os clones.</summary>
    public sealed class SimShared
    {
        public SimConsts Consts;
        public SimTerrain Terrain;
        public SimUnitInfo[] Infos;
        public int Count;
        public bool[] HostileM;           // [i*Count+j] = Units[i].IsHostileTo(Units[j]) (Unit.cs:707)
        public Dictionary<uint, int> IdToIndex = new Dictionary<uint, int>();
        /// <summary>Unidades reais na ordem dos índices (SÓ para o materializador/HUD; o simulador nunca lê).</summary>
        public Unit[] SourceUnits;

        public bool Hostile(int i, int j) => i != j && HostileM[i * Count + j];
        public int IndexOf(uint id) => IdToIndex.TryGetValue(id, out var i) ? i : -1;
    }

    public class SimState
    {
        public int RoundNum;
        public int BattleSeed;

        // ---------------------------------------------------------------- acrescentado pelo WP-B
        public SimShared Shared;
        public SimUnit[] Units = new SimUnit[0];
        public int Count;
        public SimField Field = new SimField();
        public int GlobalTick;
        // Progresso do round em andamento (prefixos: um clone no meio do round continua de onde parou).
        public bool RoundActive;
        public int TickInRound;
        public int Segment;
        public int[] Order = new int[0];  // índices na ordem de iniciativa da cascata
        public int OrderCount;

        public SimConsts Consts => Shared.Consts;

        /// <summary>
        /// Foto justa (só informação visível) da batalha para a IA. Hostis/humanos: âncora, HP, Mana, Stamina, atributos
        /// com a postura, arma, estados, reações, cabeça visível da fila e as entradas Carried=true do começo do plano.
        /// NUNCA lê plannedAnchor/plannedPath/actionSequence/plannedAttacks/plannedSpells (além do carregado) nem
        /// queue[1..] de não-feras. Feras: estado inteiro. Sem efeitos colaterais.
        /// </summary>
        public static SimState Capture(List<Unit> units, GridManager grid, int roundNum, int seed)
        {
            var c = SimConsts.From(Tuning.Get());
            var live = new List<Unit>();
            if (units != null) foreach (var u in units) if (u != null && u.stats != null && !u.IsDead) live.Add(u);
            // Ordem por id (lockstep); sem id de rede (0) mantém a ordem da lista depois dos registrados.
            var ids = new Dictionary<Unit, uint>();
            for (int i = 0; i < live.Count; i++)
            {
                uint id = UnitRegistry.GetId(live[i]);
                ids[live[i]] = id != 0 ? id : 0x80000000u + (uint)i;
            }
            live.Sort((a, b) => ids[a].CompareTo(ids[b]));

            int n = live.Count;
            var sh = new SimShared { Consts = c, Terrain = new SimTerrain(grid), Infos = new SimUnitInfo[n], Count = n, HostileM = new bool[n * n], SourceUnits = live.ToArray() };
            var s = new SimState { RoundNum = roundNum, BattleSeed = seed, Shared = sh, Units = new SimUnit[n], Count = n, Order = new int[n] };
            var index = new Dictionary<Unit, int>();
            for (int i = 0; i < n; i++) { index[live[i]] = i; sh.IdToIndex[ids[live[i]]] = i; }
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    sh.HostileM[i * n + j] = i != j && live[i].IsHostileTo(live[j]);

            for (int i = 0; i < n; i++)
            {
                var u = live[i];
                var info = BuildInfo(c, u, ids[u], i);
                sh.Infos[i] = info;
                s.Units[i] = CaptureUnit(c, u, info, index);
            }

            // Zonas (SpellField.Current, SpellResolver.cs:37): retângulo que cobre as células.
            var field = SpellField.Current;
            if (field != null)
                foreach (var z in field.Zones)
                {
                    if (z == null || z.Cells.Count == 0) continue;
                    int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
                    foreach (var cell in z.Cells) { x0 = Mathf.Min(x0, cell.x); y0 = Mathf.Min(y0, cell.y); x1 = Mathf.Max(x1, cell.x); y1 = Mathf.Max(y1, cell.y); }
                    int ci = z.Caster != null && index.TryGetValue(z.Caster, out var cix) ? cix : -1;
                    var sz = new SimZone { Kind = z.Kind, X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, TicksLeft = z.TicksLeft, TickDamage = z.TickDamage, Hp = z.Hp, CasterIdx = ci };
                    if (z.Kind == SpellEffect.Barrier && SpellResolver.WallBlocks.Find(b => b.zone == z) is SpellResolver.WallBlockData wb)
                    { sz.WallId = wb.wallId; sz.RoundsLeft = wb.roundsLeft; sz.Spikes = wb.spikes; sz.HpMax = wb.hpMax; sz.Heat = wb.heat; sz.InTerrain = grid != null && grid.WallAt(wb.Cell) == wb; if (z.Caster != null) for (int i = 0; i < n && i < 64; i++) if (live[i].IsHostileTo(z.Caster)) sz.Foes |= 1UL << i; }
                    s.Field.Add(sz);
                }
            s.GlobalTick = RoundManager.CurrentGlobalTick;
            return s;
        }

        private static AttributeStats CopyStats(AttributeStats a) => new AttributeStats
        {
            STR = a.STR, VIT = a.VIT, DEX = a.DEX, AGI = a.AGI, INT = a.INT, WIS = a.WIS, Footprint = a.Footprint,
            WeaponDamage = a.WeaponDamage, ArmorPhys = a.ArmorPhys, ArmorMag = a.ArmorMag, OverWeight = a.OverWeight,
            AttackRange = a.AttackRange, WeaponReach = a.WeaponReach,
            SplitStrike = a.SplitStrike, AttrK = a.AttrK, TileBonus = a.TileBonus, TileFloor = a.TileFloor, TileCap = a.TileCap, strScalesDamage = a.strScalesDamage, dexScalesDamage = a.dexScalesDamage,
            ShapeTiles = a.ShapeTiles, ShapeCells = a.ShapeCells, AttackTicks = a.AttackTicks,
        };

        /// <summary>Monta a parte imutável. Atributos por postura: tira a postura atual e põe a alvo (Unit.SetPosture, Unit.cs:504).</summary>
        public static SimUnitInfo BuildInfo(SimConsts c, Unit u, uint id, int idx)
        {
            var T = c.Source;
            var F = AttributeStats.Formulas ?? new StatFormulas();
            var w = WeaponCatalog.Get(u.weaponId);
            var off = Equipment.OffhandWeapon(u.offhandId);
            var info = new SimUnitInfo
            {
                Id = id, Index = idx, Name = u.unitName, Team = u.team, IsBeast = BeastAI.Controls(u),
                AiTier = u.aiTier, AiRole = u.aiRole, Fp = Mathf.Max(1, u.stats.Footprint),
                Weapon = w, Offhand = off, Shape = ShapeTable.Of(w), OffShape = off != null ? ShapeTable.Of(off) : null,
                ShapeTiles = u.stats.ShapeTiles, OffReach = off != null ? c.BaseAttackRange + off.range : 0,
                Melee = RoundManager.CanCounterWith(u),
                AttackTicks = TickRules.AttackTicks(w, u.stats.AttackTicks),
                ConduitMult = w != null ? Mathf.Max(0.1f, w.spellPowerMult) : 1f,
                SpellRangeBonus = w != null ? w.spellRangeBonus : 0,
                FireResist = Equipment.HasEffect(u, ItemEffect.FireResist), Dry = Equipment.HasEffect(u, ItemEffect.Dry),
                LightFeet = Equipment.HasEffect(u, ItemEffect.LightFeet), SharpCounter = Equipment.HasEffect(u, ItemEffect.SharpCounter),
                OverWeight = u.stats.OverWeight,
                Grimoire = u.grimoire != null && u.grimoire.Count > 0 ? u.grimoire.ToArray() : null,
            };
            info.IsSmart = info.IsBeast && u.aiTier > 0;
            info.Large = info.Fp >= BeastAI.FootprintOf(BeastAI.BeastSize.Large);
            var shield = ItemCatalog.Get(u.offhandId);
            int hard = (w != null ? w.blockHardness : 0) + (shield != null && shield.isShield ? shield.shieldHardness : 0);
            float ini0 = F.iniPerAGI, ini1 = F.iniPerDEX;
            for (int p = 0; p < 7; p++)
            {
                var st = CopyStats(u.stats);
                PostureRules.Apply(st, u.posture, -1);
                PostureRules.Apply(st, (Posture)p, +1);
                var ps = new PostureStats
                {
                    STR = st.STR, VIT = st.VIT, DEX = st.DEX, AGI = st.AGI, INT = st.INT, WIS = st.WIS,
                    MaxHp = st.MaxHP, MaxMana = st.MaxMana, MaxSta = st.MaxStamina,
                    PhysDef = st.PhysicalDefense, MagDef = st.MagicDefense, PhysReduction = st.PhysicalReduction,
                    AttackRange = st.AttackRange, WeaponReach = st.WeaponReach, HitChance = st.HitChance, Crit = st.CritChance, CritChance = st.CritChance,
                    DodgeChance = st.DodgeChance, MoveStep = st.MoveStep, DamagePerTile = st.DamagePerTile, Curve = st.Curve,
                    IniMod = Mathf.RoundToInt(st.AGI * ini0) + Mathf.RoundToInt(st.DEX * ini1),
                    InterruptThreshold = Mathf.Max(1, Mathf.CeilToInt(st.MaxHP * c.SpellInterruptHpFraction)),
                    BlockAmount = Mathf.Max(1, Mathf.RoundToInt(st.VIT * (T != null ? T.blockFlatPerVIT : 1f)) + hard),
                    DodgeMoveBase = 1 + Mathf.FloorToInt(st.AGI / Mathf.Max(1f, c.DodgeAgiPerMoveTile)) - st.OverWeight + (info.LightFeet ? 1 : 0),
                    DodgeFrac = Mathf.Clamp01(Mathf.Min(c.DodgeFracCap, st.AGI * c.DodgeFracPerAGI)),
                    ConcentrateMana = c.ConcentrateMana,
                    StaRegenRound = st.StaminaPerRound, ManaRegenRound = st.ManaPerRound,
                };
                if (off != null)
                {
                    // 2ª arma (AttackResolver.ResolveAttack, AttackResolver.cs:128): dano × oneHandDamageMult, forma dela.
                    st.WeaponDamage = Mathf.Max(off.damage > 0 ? 1 : 0, Mathf.RoundToInt(off.damage * c.OneHandDamageMult));
                    st.LoadStrike(off);
                    st.ShapeTiles = AttackShape.CenteredTiles(off);
                    st.ShapeCells = AttackShape.CellCount(off);
                    ps.OffDamagePerTile = st.DamagePerTile;
                    ps.OffCurve = st.Curve;
                }
                info.P[p] = ps;
            }
            // Política Conjurador: magia de dano (não física) conhecida que cabe na Mana máxima, a de maior valor por Mana.
            float best = -1f;
            var pm = info.P[(int)u.posture];
            foreach (var sd in SpellCatalog.All())
            {
                if (sd == null || sd.IsPhysical || sd.effect != SpellEffect.Damage || !info.Knows(sd.id)) continue;
                if (sd.ManaPart <= 0 || sd.ManaPart > pm.MaxMana) continue;
                float v = SimRules.SpellAmount(c, info, pm, sd) / (float)sd.ManaPart;
                if (v > best) { best = v; info.BestDamageSpell = sd; }
            }
            return info;
        }

        private static SimUnit CaptureUnit(SimConsts c, Unit u, SimUnitInfo info, Dictionary<Unit, int> index)
        {
            var su = new SimUnit
            {
                Info = info, Anchor = u.anchor, Posture = u.posture, Hp = u.currentHP * 100, Mana = u.currentMana, Sta = u.currentStamina,
                ReactionsLeft = u.remainingReactions, CarriedTicks = u.carriedTicks,
                DefaultReaction = u.defaultReaction, ReactionMode = u.reactionMode,
                FuryPotency = Mathf.RoundToInt(u.furyReady), FuryCharges = u.furyCharges, FuryBurn = u.furyBurn,
                CurveReady = u.curveReady, CurveCharges = u.curveCharges, CurveRicochet = u.curveRicochet,
                StoneSkinRounds = u.stoneSkinRounds, PhysBarrier = u.physBarrier, Thorns = u.thornsDamage,
                MagicShieldRounds = u.magicShieldRounds, MagicBarrier = u.magicBarrier, ShieldAbsorb = u.shieldAbsorb,
                PerfectDodges = u.perfectDodges, PerfectRounds = u.perfectRounds, FlowDodgeBonus = u.flowDodgeBonus, FlowRounds = u.flowRounds,
                BurnTicks = u.burningTicks, BurnDmg = u.burningDamage, SoakRounds = u.soakedRounds, HasteRounds = u.hasteRounds, HasteStep = u.hasteStep,
                ForesightRounds = u.foresightRounds, ForesightPlans = u.foresightPlans, ForesightReactions = u.foresightReactions, FreshBuffs = u.freshBuffs,
                ProvokeImmuneTick = u.provokeImmuneTick, PendingAutoDodgeFrom = -1,
            };
            su.HpStart = su.Hp;
            if (info.IsBeast)
            {
                // Fera: estado inteiro (é o nosso lado).
                foreach (var q in u.queue) su.QAdd(FromQueued(q, index, -1));
            }
            else
            {
                // Marcas de custo visíveis (reação/tempo perdido) + a cabeça em andamento, nada além.
                for (int i = 0; i < u.queue.Count; i++)
                {
                    var q = u.queue[i];
                    if (q.IsReaction || q.IsLost || i == 0) su.QAdd(FromQueued(q, index, -1));
                    else break;
                }
                // Prefixo Carried=true do plano (visível: veio do round anterior). Para no 1º não carregado.
                for (int i = 0; i < u.actionSequence.Count; i++)
                {
                    var a = u.actionSequence[i];
                    if (!a.Carried) break;
                    if (FromCarried(c, u, a, index, out var it)) su.QAdd(it);
                }
            }
            return su;
        }

        private static int Idx(Unit t, Dictionary<Unit, int> index) => t != null && index.TryGetValue(t, out var i) ? i : -1;

        private static SimQueueItem FromQueued(QueuedAction q, Dictionary<Unit, int> index, int planIndex)
        {
            var it = new SimQueueItem
            {
                Type = q.Type, Dest = q.Dest, Bonus = q.IsBonus, Aimed = q.IsAimed, Duration = q.Duration, Elapsed = q.Elapsed,
                Paid = q.Paid, Interrupted = q.Interrupted, IsReaction = q.IsReaction, IsLost = q.IsLost, DamageTaken = q.DamageTaken * 100,
                PlanIndex = planIndex, TargetIdx = -1,
            };
            if (q.Type == ActionType.Attack)
            {
                it.Mode = q.Attack.Mode; it.TargetIdx = Idx(q.Attack.TargetUnit, index); it.TargetTile = q.Attack.TargetTile;
                it.Vertical = q.Attack.Vertical; it.Clamped = q.Attack.Clamped;
            }
            else if (q.Type == ActionType.Spell)
            {
                it.SpellId = q.Spell.SpellId; it.Boosts = q.Spell.Boosts; it.Def = q.Spell.Def; it.TargetIdx = Idx(q.Spell.TargetUnit, index);
                it.TargetTile = q.Spell.TargetTile; it.Pieces = q.Spell.Pieces; it.WallAct = q.Spell.WallAct; it.WallId = q.Spell.WallId; it.WallDir = q.Spell.WallDir;
            }
            return it;
        }

        private static bool FromCarried(SimConsts c, Unit u, ScheduledAction a, Dictionary<Unit, int> index, out SimQueueItem it)
        {
            it = new SimQueueItem { Type = a.Type, Bonus = a.IsBonus, Aimed = a.IsAimed, TargetIdx = -1, PlanIndex = -1 };
            switch (a.Type)
            {
                case ActionType.Move:
                    if (a.Index < 0 || a.Index >= u.plannedPath.Count) return false;
                    it.Dest = u.plannedPath[a.Index]; break;
                case ActionType.Attack:
                    if (a.Index < 0 || a.Index >= u.plannedAttacks.Count) return false;
                    var pa = u.plannedAttacks[a.Index];
                    it.Mode = pa.Mode; it.TargetIdx = Idx(pa.TargetUnit, index); it.TargetTile = pa.TargetTile; it.Vertical = pa.Vertical; break;
                case ActionType.Spell:
                    if (a.Index < 0 || a.Index >= u.plannedSpells.Count) return false;
                    var ps = u.plannedSpells[a.Index];
                    it.SpellId = ps.SpellId; it.Boosts = ps.Boosts; it.Def = ps.Def; it.TargetIdx = Idx(ps.TargetUnit, index);
                    it.TargetTile = ps.TargetTile; it.Pieces = ps.Pieces; it.WallAct = ps.WallAct; it.WallId = ps.WallId; it.WallDir = ps.WallDir; break;
                case ActionType.UseItem:
                    return false;   // poção: fora do simulador (o efeito é raro; a fila só perde 1 tick)
            }
            // Unit.BuildQueueFromPlan (Unit.cs:327): duração cheia; Elapsed do round anterior; o que já foi pago.
            it.Duration = TickRules.FullDuration(u, a);
            it.Elapsed = Mathf.Min(a.CarriedElapsed, Mathf.Max(0, it.Duration - 1));
            it.Paid = a.CarriedPaid;
            return true;
        }

        // ---------------------------------------------------------------- clone / pool

        /// <summary>Copia tudo de <paramref name="o"/> (reaproveita arrays; só aloca se faltar capacidade).</summary>
        public void CopyFrom(SimState o)
        {
            RoundNum = o.RoundNum; BattleSeed = o.BattleSeed; Shared = o.Shared; GlobalTick = o.GlobalTick;
            RoundActive = o.RoundActive; TickInRound = o.TickInRound; Segment = o.Segment; OrderCount = o.OrderCount;
            if (Units.Length < o.Count)
            {
                var nu = new SimUnit[o.Count];
                for (int i = 0; i < Units.Length; i++) nu[i] = Units[i];
                Units = nu;
            }
            for (int i = 0; i < o.Count; i++) { if (Units[i] == null) Units[i] = new SimUnit(); Units[i].CopyFrom(o.Units[i]); }
            Count = o.Count;
            if (Order.Length < o.Order.Length) Order = new int[o.Order.Length];
            System.Array.Copy(o.Order, Order, o.Order.Length);
            Field.CopyFrom(o.Field);
        }

        /// <summary>Clone de prefixo: tira um estado do pool (ou cria) e copia este para ele.</summary>
        public SimState Clone(SimPool pool)
        {
            var d = pool != null ? pool.Rent() : new SimState();
            d.CopyFrom(this);
            return d;
        }

        /// <summary>Hash do conteúdo (determinismo/testes de justiça).</summary>
        public int ContentHash()
        {
            unchecked
            {
                uint h = 2166136261;
                void Mix(int v) { h = (h ^ (uint)v) * 16777619; }
                Mix(Count); Mix(GlobalTick);
                for (int i = 0; i < Count; i++)
                {
                    var u = Units[i];
                    Mix((int)u.Info.Id); Mix(u.Anchor.x); Mix(u.Anchor.y); Mix((int)u.Posture); Mix(u.Hp); Mix(u.Mana); Mix(u.Sta);
                    Mix(u.ReactionsLeft); Mix(u.ForesightReactions); Mix(u.CarriedTicks); Mix(u.BurnTicks); Mix(u.SoakRounds); Mix(u.HasteRounds); Mix(u.HasteStep); Mix(u.PerfectDodges); Mix(u.PhysBarrier); Mix(u.MagicBarrier);
                    Mix(u.FuryPotency); Mix(u.CurveReady ? 1 : 0); Mix(u.QCount);
                    for (int k = 0; k < u.QCount; k++)
                    {
                        var q = u.Q[k];
                        Mix((int)q.Type); Mix(q.Dest.x); Mix(q.Dest.y); Mix(q.TargetIdx); Mix(q.TargetTile.x); Mix(q.TargetTile.y);
                        Mix(q.Duration); Mix(q.Elapsed); Mix(q.Paid ? 1 : 0); Mix(q.Bonus ? 1 : 0); Mix(q.Aimed ? 1 : 0);
                        if (q.SpellId != null) for (int j = 0; j < q.SpellId.Length; j++) Mix(q.SpellId[j]);
                    }
                }
                Mix(Field.Count);
                for (int i = 0; i < Field.Count; i++) { var z = Field.Zones[i]; Mix((int)z.Kind); Mix(z.X0); Mix(z.Y0); Mix(z.X1); Mix(z.Y1); Mix(z.TicksLeft); Mix(z.Hp); if (z.Kind == SpellEffect.Barrier) { Mix(z.WallId); Mix(z.RoundsLeft); Mix(z.Spikes); } }
                return (int)h;
            }
        }

        public int IndexOf(uint id) => Shared != null ? Shared.IndexOf(id) : -1;
    }

    /// <summary>Pool de estados (sem alocação no laço quente depois de aquecido). Só no main thread.</summary>
    public sealed class SimPool
    {
        private readonly Stack<SimState> _free = new Stack<SimState>();
        public int Created;
        public SimState Rent() { if (_free.Count > 0) return _free.Pop(); Created++; return new SimState(); }
        public void Return(SimState s) { if (s != null) _free.Push(s); }
        public int FreeCount => _free.Count;
    }
}
