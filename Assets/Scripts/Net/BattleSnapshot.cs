// Net/BattleSnapshot.cs
// O estado da batalha que o anfitrião manda para quem está diferente (correção automática, reconexão e o botão de
// ressincronizar). Leva TUDO o que a regra lê entre um round e outro; o que vive só dentro do round é zerado em quem recebe.
// Sem rede nem cena: quem envia e quem cancela a execução local são o LockstepBattleSync e o RoundManager.
//
// Criou um campo de regra no Unit, na fila ou na zona? Leve aqui (From e ApplyTo). O BattleSnapshotTests falha se esquecer.
// O BattleRng não vai: o round é semeado pelo envelope, e entre um round e outro ninguém sorteia.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Uma ação da fila que atravessou o round: alvo por id, a magia inteira, quanto já andou e se já foi paga.</summary>
    [Serializable]
    public class QueuedWire
    {
        public int type, destX, destY;
        public AttackWire attack = new AttackWire();
        public SpellWire spell = new SpellWire();
        public string itemId;
        public bool isBonus, isAimed, interrupted, paid, isReaction, isLost;
        public int duration, elapsed, damageTaken, lostTicks, pushedAtTick;

        public static QueuedWire From(QueuedAction q) => new QueuedWire
        {
            type = (int)q.Type, destX = q.Dest.x, destY = q.Dest.y, attack = AttackWire.From(q.Attack), spell = SpellWire.From(q.Spell), itemId = q.ItemId ?? "",
            isBonus = q.IsBonus, isAimed = q.IsAimed, interrupted = q.Interrupted, paid = q.Paid, isReaction = q.IsReaction, isLost = q.IsLost,
            duration = q.Duration, elapsed = q.Elapsed, damageTaken = q.DamageTaken, lostTicks = q.LostTicks, pushedAtTick = q.PushedAtTick,
        };

        public QueuedAction ToAction() => new QueuedAction
        {
            Type = (ActionType)type, Dest = new Vector2Int(destX, destY), Attack = attack.ToAttack(), Spell = spell.ToSpell(), ItemId = string.IsNullOrEmpty(itemId) ? null : itemId,
            IsBonus = isBonus, IsAimed = isAimed, Interrupted = interrupted, Paid = paid, IsReaction = isReaction, IsLost = isLost,
            Duration = duration, Elapsed = elapsed, DamageTaken = damageTaken, LostTicks = lostTicks, PushedAtTick = pushedAtTick,
        };

        public static List<QueuedWire> FromQueue(List<QueuedAction> queue) => queue.ConvertAll(From);
        /// <summary>As duas filas são a mesma?</summary>
        public static bool Same(List<QueuedWire> a, List<QueuedWire> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (JsonUtility.ToJson(a[i]) != JsonUtility.ToJson(b[i])) return false;
            return true;
        }
    }

    /// <summary>Uma zona do campo, na ordem do anfitrião (a lava fere nessa ordem). A da Muralha só aponta o bloco dela.</summary>
    [Serializable]
    public class ZoneWire
    {
        public int kind, ticksLeft, tickDamage, hp;
        public uint caster;
        public string name;
        public List<int> cells = new List<int>();   // x,y,x,y...
        /// <summary>Bloco da Muralha dono desta zona (posição em StateSnapshot.walls); −1 = zona com tempo (lava, lama, vapor, areia).</summary>
        public int wall = -1;

        public static ZoneWire From(SpellZone z, int wall) => new ZoneWire
        {
            kind = (int)z.Kind, ticksLeft = z.TicksLeft, tickDamage = z.TickDamage, hp = z.Hp, caster = z.Caster != null ? UnitRegistry.GetId(z.Caster) : 0u,
            name = z.Name ?? "", cells = wall >= 0 ? new List<int>() : RoundPlansWire.PackPieces(z.Cells), wall = wall,
        };

        public SpellZone ToZone()
        {
            var z = new SpellZone { Kind = (SpellEffect)kind, TicksLeft = ticksLeft, TickDamage = tickDamage, Hp = hp, Name = name, Caster = caster != 0 ? UnitRegistry.Get(caster) : null };
            for (int i = 0; i + 1 < cells.Count; i += 2) z.Cells.Add(new Vector2Int(cells[i], cells[i + 1]));
            return z;
        }

        /// <summary>Mesmo lugar e mesmo dono: só o tempo pode ter andado diferente.</summary>
        public bool SamePlace(ZoneWire o)
        {
            if (o == null || kind != o.kind || caster != o.caster || tickDamage != o.tickDamage || (name ?? "") != (o.name ?? "") || cells.Count != o.cells.Count) return false;
            for (int i = 0; i < cells.Count; i++) if (cells[i] != o.cells[i]) return false;
            return true;
        }
    }

    [Serializable]
    public class TerrainBlockEntry { public int kind, gx, gy, hp, burn; }

    [Serializable]
    public class UnitStateEntry
    {
        public uint unitId;
        public int  hp, mana, stamina;
        public int  physTaken, magicTaken;   // memória da IA das feras
        public int  anchorX, anchorY, spawnX, spawnY;
        public bool isDead;
        public List<StatusEffect> effects = new List<StatusEffect>();
        // 2026-12-06 (IA nova): estado que a simulação lê e que o presetJson não recria.
        public int  posture;            // postura APLICADA (Posture como int)
        public int  plannedPosture;     // a do começo do planejamento: a que o anfitrião está escolhendo agora é segredo dele
        public int  defaultReaction;    // ReactionKind
        public int  reactionMode;       // BeastReactionMode
        public int  foresightPlans;     // Visão arcana no planejamento
        public int  remainingReactions = 1;
        public bool swingVertical;
        public int  provokeImmuneTick = -1;
        // 2026-12-27: efeitos de magia, com o que entrou neste round (freshBuffs)
        public int   hasteRounds, hasteStep, freshBuffs;   // Pressa (Passo do vento)
        public float furyReady, trueAimCrit;
        public int   furyCharges, curveCharges;
        public bool  furyBurn, curveReady, curveRicochet, shieldAbsorb;
        public int   stoneSkinRounds, physBarrier, thornsDamage, magicShieldRounds, magicBarrier;
        public float stoneSkinMult = 1f, magicShieldMult = 1f;
        public int   perfectDodges, perfectRounds, flowDodgeBonus, flowRounds;
        public int   burningTicks, burningDamage, soakedRounds, foresightRounds, foresightReactions;   // o último é a Premonição
        /// <summary>A fila que atravessou o round, como estava ao entrar no planejamento.</summary>
        public List<QueuedWire> queue = new List<QueuedWire>();
        // Equipamento, mochila e atributos prontos: mudam na descida, e o presetJson guarda só os do começo.
        public string weaponId, offhandId, headId, torsoId, legsId;
        public List<string> bag = new List<string>();
        public AttributeStats stats;
        public List<int> itemBonus = new List<int>();
        // Para recriar a unidade num cliente que não a tem.
        public ulong  owner;
        public int    team;
        public string presetJson;

        public static UnitStateEntry From(Unit u)
        {
            var start = u.PlanStart;
            var e = new UnitStateEntry
            {
                unitId  = UnitRegistry.GetId(u),
                hp      = u.currentHP,
                mana    = u.currentMana,
                stamina = u.currentStamina,
                physTaken  = u.physDamageTaken,
                magicTaken = u.magicDamageTaken,
                anchorX = u.anchor.x, anchorY = u.anchor.y,
                spawnX  = u.spawnAnchor.x, spawnY = u.spawnAnchor.y,
                isDead  = u.IsDead,
                owner   = u.ownerId,
                team    = u.teamId,
                posture         = (int)u.posture,
                plannedPosture  = (int)(start != null ? start.Posture : u.plannedPosture),
                defaultReaction = (int)(start != null ? start.Reaction : u.defaultReaction),
                swingVertical   = start != null ? start.Swing : u.swingVertical,
                reactionMode    = (int)u.reactionMode,
                foresightPlans  = u.foresightPlans,
                remainingReactions = u.remainingReactions,
                provokeImmuneTick  = u.provokeImmuneTick,
                hasteRounds = u.hasteRounds, hasteStep = u.hasteStep, freshBuffs = (int)u.freshBuffs,
                furyReady = u.furyReady, furyCharges = u.furyCharges, furyBurn = u.furyBurn, trueAimCrit = u.trueAimCrit,
                curveReady = u.curveReady, curveCharges = u.curveCharges, curveRicochet = u.curveRicochet,
                stoneSkinRounds = u.stoneSkinRounds, physBarrier = u.physBarrier, stoneSkinMult = u.stoneSkinMult, thornsDamage = u.thornsDamage,
                magicShieldRounds = u.magicShieldRounds, magicBarrier = u.magicBarrier, magicShieldMult = u.magicShieldMult, shieldAbsorb = u.shieldAbsorb,
                perfectDodges = u.perfectDodges, perfectRounds = u.perfectRounds, flowDodgeBonus = u.flowDodgeBonus, flowRounds = u.flowRounds,
                burningTicks = u.burningTicks, burningDamage = u.burningDamage, soakedRounds = u.soakedRounds, foresightRounds = u.foresightRounds, foresightReactions = u.foresightReactions,
                queue = QueuedWire.FromQueue(u.CarriedQueue),
                weaponId = u.weaponId ?? "", offhandId = u.offhandId ?? "", headId = u.headId ?? "", torsoId = u.torsoId ?? "", legsId = u.legsId ?? "",
                bag = new List<string>(u.backpack), itemBonus = u.ItemBonus,
                stats = u.stats != null ? JsonUtility.FromJson<AttributeStats>(JsonUtility.ToJson(u.stats)) : new AttributeStats(),
            };
            foreach (var se in u.statusEffects) e.effects.Add(JsonUtility.FromJson<StatusEffect>(JsonUtility.ToJson(se)));
            if (PlacementSync.Instance != null && PlacementSync.Instance.TryGetSpawnInfo(e.unitId, out _, out _, out var pj))
                e.presetJson = pj;
            return e;
        }

        /// <summary>
        /// Copia o estado do anfitrião para a unidade. O plano desta máquina e as marcas do round em andamento saem. As outras unidades já têm de
        /// existir: a fila mira nelas pelo id.
        /// </summary>
        public void ApplyTo(Unit u)
        {
            bool wasDead = u.IsDead;
            u.DropRoundState();
            // Os atributos já vêm com a postura e os itens somados: a postura entra sem somar nem cortar nada.
            u.TakeGear(weaponId, offhandId, headId, torsoId, legsId, stats, itemBonus);
            u.posture            = (Posture)posture;
            u.plannedPosture     = (Posture)plannedPosture;
            u.defaultReaction    = (ReactionKind)defaultReaction;
            u.reactionMode       = (BeastReactionMode)reactionMode;
            u.swingVertical      = swingVertical;
            u.foresightPlans     = foresightPlans;
            u.remainingReactions = remainingReactions;
            u.provokeImmuneTick  = provokeImmuneTick;
            u.ownerId = owner; u.teamId = team;
            u.hasteRounds = hasteRounds; u.hasteStep = hasteStep; u.freshBuffs = (Unit.RoundBuff)freshBuffs;
            u.furyReady = furyReady; u.furyCharges = furyCharges; u.furyBurn = furyBurn; u.trueAimCrit = trueAimCrit;
            u.curveReady = curveReady; u.curveCharges = curveCharges; u.curveRicochet = curveRicochet;
            u.stoneSkinRounds = stoneSkinRounds; u.physBarrier = physBarrier; u.stoneSkinMult = stoneSkinMult; u.thornsDamage = thornsDamage;
            u.magicShieldRounds = magicShieldRounds; u.magicBarrier = magicBarrier; u.magicShieldMult = magicShieldMult; u.shieldAbsorb = shieldAbsorb;
            u.perfectDodges = perfectDodges; u.perfectRounds = perfectRounds; u.flowDodgeBonus = flowDodgeBonus; u.flowRounds = flowRounds;
            u.burningTicks = burningTicks; u.burningDamage = burningDamage; u.soakedRounds = soakedRounds; u.foresightRounds = foresightRounds; u.foresightReactions = foresightReactions;
            u.currentHP      = hp;
            u.currentMana    = mana;
            u.currentStamina = stamina;
            u.physDamageTaken  = physTaken;
            u.magicDamageTaken = magicTaken;
            u.anchor      = new Vector2Int(anchorX, anchorY);
            u.spawnAnchor = new Vector2Int(spawnX, spawnY);
            u.statusEffects.Clear();
            foreach (var se in effects) u.statusEffects.Add(JsonUtility.FromJson<StatusEffect>(JsonUtility.ToJson(se)));
            u.backpack.Clear(); u.backpack.AddRange(bag);
            foreach (var q in queue) u.queue.Add(q.ToAction());
            u.ResetPlan();   // o plano vazio parte de onde a fila deixa
            u.SyncLife(wasDead);
            u.SnapToAnchor();
        }

        /// <summary>Texto com cada campo diferente: "HP 3→0, pos (57,49)→(55,49)". Vazio se igual.</summary>
        public string DiffTo(UnitStateEntry host)
        {
            var sb = new StringBuilder();
            void Add(string k, object a, object b) { if (!Equals(a, b)) sb.Append(sb.Length > 0 ? ", " : "").Append($"{k} {a}→{b}"); }
            Add("HP", hp, host.hp);
            Add("mana", mana, host.mana);
            Add("stamina", stamina, host.stamina);
            Add("pos", $"({anchorX},{anchorY})", $"({host.anchorX},{host.anchorY})");
            Add("morto", isDead, host.isDead);
            Add("efeitos", effects.Count, host.effects.Count);
            Add("dano físico (IA)", physTaken, host.physTaken);
            Add("dano mágico (IA)", magicTaken, host.magicTaken);
            Add("dono", owner, host.owner);
            Add("postura", (Posture)posture, (Posture)host.posture);
            Add("visão (planos)", foresightPlans, host.foresightPlans);
            Add("reações", remainingReactions, host.remainingReactions);
            Add("Pressa", $"{hasteRounds}r +{hasteStep}", $"{host.hasteRounds}r +{host.hasteStep}");
            Add("Escudo físico", $"{stoneSkinRounds}r {physBarrier}", $"{host.stoneSkinRounds}r {host.physBarrier}");
            Add("Escudo mágico", $"{magicShieldRounds}r {magicBarrier}", $"{host.magicShieldRounds}r {host.magicBarrier}");
            Add("Fúria", $"{furyReady} ×{furyCharges}", $"{host.furyReady} ×{host.furyCharges}");
            Add("Teleguiado", $"{curveReady} ×{curveCharges}", $"{host.curveReady} ×{host.curveCharges}");
            Add("Olho certeiro", trueAimCrit > 0f, host.trueAimCrit > 0f);
            Add("Esquiva perfeita", $"{perfectRounds}r ×{perfectDodges}", $"{host.perfectRounds}r ×{host.perfectDodges}");
            Add("Queimando", $"{burningTicks}×{burningDamage}", $"{host.burningTicks}×{host.burningDamage}");
            Add("Encharcado", soakedRounds, host.soakedRounds);
            Add("Visão arcana", $"{foresightRounds}r +{foresightReactions}", $"{host.foresightRounds}r +{host.foresightReactions}");
            if (!QueuedWire.Same(queue, host.queue)) Add("fila", Describe(queue), Describe(host.queue) + " ");
            Add("mãos", weaponId + "+" + offhandId, host.weaponId + "+" + host.offhandId);
            Add("mochila", string.Join("/", bag), string.Join("/", host.bag));
            if (JsonUtility.ToJson(stats) != JsonUtility.ToJson(host.stats)) sb.Append(sb.Length > 0 ? ", " : "").Append("atributos diferentes");
            // O que não tem nome na lista de cima também conta: a ressincronia não pode dizer "igual" e estar diferente.
            if (sb.Length == 0 && Key() != host.Key()) sb.Append("outros campos diferentes");
            return sb.ToString();
        }

        private static string Describe(List<QueuedWire> q) => "[" + string.Join(" ", q.ConvertAll(x => $"{(ActionType)x.type}{x.elapsed}/{x.duration}")) + "]";

        /// <summary>Tudo menos o presetJson, que só o anfitrião guarda.</summary>
        private string Key()
        {
            string pj = presetJson; presetJson = null;
            try { return JsonUtility.ToJson(this); } finally { presetJson = pj; }
        }
    }

    [Serializable]
    public class StateSnapshot
    {
        public List<UnitStateEntry> entries = new List<UnitStateEntry>();
        /// <summary>2026-12-06: último round executado no host (cliente que reconecta acerta o round dos rascunhos).</summary>
        public int roundNum;
        /// <summary>Muralhas vivas (posição, Hp, alturas originais): sem isso quem reconecta volta com o mapa original.</summary>
        public List<SpellResolver.WallBlockData> walls = new List<SpellResolver.WallBlockData>();
        /// <summary>Número da última parede erguida (SpellResolver.NextWallId).</summary>
        public int nextWallId;
        /// <summary>Zonas do campo (lava, lama, vapor, areia e a dos blocos da Muralha), na ordem do anfitrião.</summary>
        public List<ZoneWire> zones = new List<ZoneWire>();
        /// <summary>Como o mapa cresceu (GridManager.Growths): quem reconecta parte do mapa inicial.</summary>
        public List<int> growths = new List<int>();
        /// <summary>
        /// Os objetos de pé no anfitrião, só quando o mapa cresceu: o que é plantado numa faixa nova depende do que estava de pé na hora, e quem
        /// reconecta plantaria outra coisa. 4 números por objeto: índice em <see cref="propIds"/>, x e y globais e o giro.
        /// </summary>
        public List<string> propIds = new List<string>();
        public List<int> props = new List<int>();
        /// <summary>O anfitrião mandou a lista de objetos (vazia também vale: não sobrou nenhum).</summary>
        public bool hasProps;
        /// <summary>Exploração: unidades e onde cada corpo está ou vai parar (x, y por unidade).</summary>
        public List<uint> exploreUnits = new List<uint>();
        public List<int> exploreXY = new List<int>();
        /// <summary>Exploração: quem já descansou nesta camada.</summary>
        public List<uint> exploreRested = new List<uint>();
        public List<uint> voteUnits = new List<uint>();       // votação de descida aberta: quem já escolheu...
        public List<int> voteChoices = new List<int>();       // ...o quê, na mesma ordem
        public List<uint> absentUnits = new List<uint>();     // unidades de quem caiu
        public bool camped;                                   // o grupo já acampou nesta camada
        /// <summary>Blocos de terreno feridos/destruídos (árvores e cristas), em ordem total de id global.</summary>
        public List<TerrainBlockEntry> terrainBlocks = new List<TerrainBlockEntry>();

        // ── Onde o anfitrião está (2026-12-27) ──
        /// <summary>HostStage: planejando, com o round resolvido, entre camadas ou no fim.</summary>
        public int stage;
        /// <summary>SyncReason: por que este estado foi mandado.</summary>
        public int reason;
        /// <summary>Número do round na placa e tick global: a imunidade a provocação e os efeitos são contados por eles.</summary>
        public int battleRound, globalTick;
        /// <summary>Camada da descida e fase do dia (0 dia, 1 entardecer, 2 noite).</summary>
        public int layer = 1, hour;
        /// <summary>Relógio do dia em horas (2026-12-27); −1 = estado antigo, sem relógio.</summary>
        public float clock = -1f;
        /// <summary>Janelas de reação e de incremento já abertas: a próxima tem de ter o mesmo número em toda máquina, senão a escolha não vale aqui.</summary>
        public int reactSeq, windowSeq;
        /// <summary>A coleta de planos ainda está aberta, quantos segundos faltam e quem já enviou.</summary>
        public bool collecting; public float timeLeft; public List<ulong> submitted = new List<ulong>();
        /// <summary>Baú do grupo.</summary>
        public List<string> stash = new List<string>();
    }

    /// <summary>Quantas diferenças havia e quais, para o aviso e para o log.</summary>
    public sealed class SnapshotReport
    {
        public int Count;
        public readonly StringBuilder Text = new StringBuilder();
        public void Add(string line, int n = 1) { Count += n; Text.Append("  ").Append(line).Append('\n'); }
    }

    public static class BattleSnapshot
    {
        // ------------------------------------------------------------------ tirar

        public static StateSnapshot Capture(IEnumerable<Unit> units, GridManager grid, SpellField field)
        {
            var s = new StateSnapshot { nextWallId = SpellResolver.NextWallId, hour = DayNight.Current, clock = DayNight.Hour };
            if (grid != null) { s.growths.AddRange(grid.Growths); s.terrainBlocks = Blocks(grid); grid.ExportPropState(s.propIds, s.props); s.hasProps = true; }
            var walls = WallsHere(grid);
            foreach (var w in walls) s.walls.Add(w.Clone());
            if (field != null) foreach (var z in field.Zones) if (z != null) s.zones.Add(ZoneWire.From(z, walls.FindIndex(w => w.zone == z)));
            foreach (var u in Sorted(units)) s.entries.Add(UnitStateEntry.From(u));
            return s;
        }

        private static List<Unit> Sorted(IEnumerable<Unit> units)
        {
            var l = new List<Unit>(); foreach (var u in units) if (u != null) l.Add(u);
            l.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            return l;
        }

        private static List<SpellResolver.WallBlockData> WallsHere(GridManager grid) => SpellResolver.WallBlocks.FindAll(b => grid == null || b.grid == null || b.grid == grid);

        private static List<TerrainBlockEntry> Blocks(GridManager grid)
        {
            var l = new List<TerrainBlockEntry>();
            foreach (var kv in grid.DamagedBlocks()) l.Add(new TerrainBlockEntry { kind = (int)kv.Key.Kind, gx = kv.Key.Gx, gy = kv.Key.Gy, hp = kv.Value, burn = grid.BurnRoundsLeft(kv.Key) });
            return l;
        }

        // ------------------------------------------------------------------ aplicar

        /// <summary>
        /// Deixa esta batalha igual à do anfitrião e conta o que estava diferente. Nesta ordem: mapa, blocos, unidades que faltam, estado das unidades
        /// (a fila mira por id) e só então as zonas (o dono pode ter sido recriado agora). Aplicar em quem já está igual não muda nada.
        /// </summary>
        public static SnapshotReport Apply(StateSnapshot s, List<Unit> units, GridManager grid, SpellField field, Func<UnitStateEntry, Unit> create = null, Action<Unit> remove = null)
        {
            var r = new SnapshotReport();
            var blocks = s.terrainBlocks ?? new List<TerrainBlockEntry>();
            if (grid != null) AlignMap(s, blocks, grid, field, r);
            if (grid != null && s.hasProps)
            {
                int moved = grid.AlignProps(s.propIds, s.props);
                if (moved > 0) r.Add($"objetos do mapa: {moved}", moved);
            }
            // A foto desta máquina sai com o mapa no tamanho certo e antes de mexer nos blocos (quem está em cima de um que cai muda de lugar).
            var mine = new Dictionary<uint, UnitStateEntry>();
            foreach (var u in Sorted(units)) mine[UnitRegistry.GetId(u)] = UnitStateEntry.From(u);

            var fresh = new List<SpellResolver.WallBlockData>();
            if (grid != null)
            {
                DropWrongWalls(s, grid, field, fresh, r);
                AlignBlocks(blocks, grid, r);
                SpellResolver.RaiseWalls(grid, field, fresh, null);   // o dono é religado depois das unidades
                int Order(SpellResolver.WallBlockData b) => s.walls.FindIndex(w => w.x == b.x && w.y == b.y);
                SpellResolver.WallBlocks.Sort((a, b) => Order(a).CompareTo(Order(b)));   // a mesma ordem do anfitrião
            }
            SpellResolver.NextWallId = s.nextWallId;

            var hostIds = new HashSet<uint>(); var missing = new HashSet<uint>();
            foreach (var e in s.entries)
            {
                hostIds.Add(e.unitId);
                if (UnitRegistry.Get(e.unitId) != null) continue;
                var made = create != null ? create(e) : null;
                missing.Add(e.unitId);
                r.Add($"uid={e.unitId}: FALTAVA aqui, {(made != null ? "recriada" : "não deu para recriar")}");
                if (made != null && !units.Contains(made)) units.Add(made);
            }
            foreach (var u in new List<Unit>(units))
            {
                if (u == null || hostIds.Contains(UnitRegistry.GetId(u))) continue;
                r.Add($"uid={UnitRegistry.GetId(u)} {u.unitName}: SOBRANDO aqui, removida");
                units.Remove(u);
                remove?.Invoke(u);
            }
            foreach (var e in s.entries)
            {
                var u = UnitRegistry.Get(e.unitId); if (u == null) continue;
                if (!missing.Contains(e.unitId) && mine.TryGetValue(e.unitId, out var was))
                {
                    string d = was.DiffTo(e);
                    if (d.Length > 0) r.Add($"uid={e.unitId} {u.unitName}: {d}");
                }
                e.ApplyTo(u);
            }
            AlignZones(s, grid, field, r);
            return r;
        }

        /// <summary>O mapa daqui cresce como o do anfitrião. Se já cresceu diferente, ou se um bloco caiu só aqui, volta ao mapa do começo e refaz tudo.</summary>
        private static void AlignMap(StateSnapshot s, List<TerrainBlockEntry> blocks, GridManager grid, SpellField field, SnapshotReport r)
        {
            int had = grid.Growths.Count;
            bool ok = MapExpansion.Replay(grid, s.growths), fell = grid.FellOnlyHere(blocks.ConvertAll(HpOf));
            if (ok && !fell) { if (grid.Growths.Count != had) r.Add("o mapa cresceu"); return; }
            SpellResolver.DropWalls(grid, field, WallsHere(grid), WallEnd.Silent);
            if (!grid.ReloadMap()) { r.Add("o mapa está diferente e não há como refazer"); Debug.LogWarning("[Ressincronia] o mapa daqui está diferente do anfitrião e não há mapa inicial para refazer"); return; }
            MapExpansion.Replay(grid, s.growths);
            r.Add(ok ? "um bloco do terreno tinha caído só aqui: mapa refeito" : "o mapa tinha crescido diferente: refeito");
        }

        private static KeyValuePair<BlockId, int> HpOf(TerrainBlockEntry t) => new KeyValuePair<BlockId, int>(new BlockId((BlockKind)t.kind, t.gx, t.gy), t.hp);
        private static KeyValuePair<BlockId, int> BurnOf(TerrainBlockEntry t) => new KeyValuePair<BlockId, int>(new BlockId((BlockKind)t.kind, t.gx, t.gy), t.burn);

        private static void AlignBlocks(List<TerrainBlockEntry> host, GridManager grid, SnapshotReport r)
        {
            grid.ClearHeat();   // quente e molhado só valem dentro do round
            var here = Blocks(grid); int diff = 0;
            bool Has(List<TerrainBlockEntry> l, TerrainBlockEntry t) => l.Exists(o => o.kind == t.kind && o.gx == t.gx && o.gy == t.gy && o.hp == t.hp && o.burn == t.burn);
            foreach (var t in host) if (!Has(here, t)) diff++;
            foreach (var t in here) if (!host.Exists(o => o.kind == t.kind && o.gx == t.gx && o.gy == t.gy)) diff++;
            if (diff == 0) return;
            grid.ApplyBlockStates(host.ConvertAll(HpOf));
            grid.ApplyBurnStates(host.ConvertAll(BurnOf));
            r.Add($"terreno destrutível: {diff} bloco(s)", diff);
        }

        /// <summary>
        /// Tira os blocos da Muralha que o anfitrião não tem (ou tem de outro jeito) e acerta os que ficam. Os que faltam vão para <paramref name="fresh"/>
        /// e só sobem depois do terreno.
        /// </summary>
        private static void DropWrongWalls(StateSnapshot s, GridManager grid, SpellField field, List<SpellResolver.WallBlockData> fresh, SnapshotReport r)
        {
            var here = WallsHere(grid); int raised = 0, gone = 0, fixedUp = 0;
            bool Stands(SpellResolver.WallBlockData a, SpellResolver.WallBlockData b)
            {
                if (a.x != b.x || a.y != b.y || a.height != b.height || a.baseHeights.Count != b.baseHeights.Count) return false;
                for (int i = 0; i < a.baseHeights.Count; i++) if (a.baseHeights[i] != b.baseHeights[i]) return false;
                return true;
            }
            var wrong = here.FindAll(m => !s.walls.Exists(w => Stands(w, m)));
            gone = wrong.Count;
            SpellResolver.DropWalls(grid, field, wrong, WallEnd.Silent);
            foreach (var host in s.walls)
            {
                var m = here.Find(w => !wrong.Contains(w) && w.x == host.x && w.y == host.y);
                if (m == null) { fresh.Add(host.Clone()); raised++; continue; }
                if (m.hp != host.hp || m.hpMax != host.hpMax || m.wallId != host.wallId || m.caster != host.caster || m.roundsLeft != host.roundsLeft || m.spikes != host.spikes) fixedUp++;
                m.hp = host.hp; m.hpMax = host.hpMax; m.wallId = host.wallId; m.caster = host.caster; m.roundsLeft = host.roundsLeft; m.spikes = host.spikes; m.heat = 0;
                if (m.zone != null) m.zone.Hp = host.hp;
            }
            int n = Mathf.Max(raised, gone) + fixedUp;   // um bloco que mudou de lugar é uma diferença, não duas
            if (n > 0) r.Add($"Muralha: {raised} bloco(s) erguido(s), {gone} desmoronado(s), {fixedUp} acertado(s)", n);
        }

        private static void AlignZones(StateSnapshot s, GridManager grid, SpellField field, SnapshotReport r)
        {
            if (field == null) return;
            foreach (var b in SpellResolver.WallBlocks) if (b.zone != null && b.caster != 0) b.zone.Caster = UnitRegistry.Get(b.caster);
            var walls = WallsHere(grid);
            var here = field.Zones.FindAll(z => !walls.Exists(w => w.zone == z));
            var host = (s.zones ?? new List<ZoneWire>()).FindAll(z => z.wall < 0);
            int diff = 0; bool same = here.Count == host.Count;
            for (int i = 0; i < Mathf.Max(here.Count, host.Count); i++)
            {
                if (i >= here.Count || i >= host.Count) { diff++; continue; }
                var m = ZoneWire.From(here[i], -1);
                if (!m.SamePlace(host[i])) { diff++; same = false; }
                else if (m.ticksLeft != host[i].ticksLeft || m.hp != host[i].hp) diff++;
            }
            if (same) for (int i = 0; i < here.Count; i++) { here[i].TicksLeft = host[i].ticksLeft; here[i].Hp = host[i].hp; }
            else
            {
                foreach (var z in here) { z.OnBroken = null; field.Remove(z); }
                here.Clear();
                foreach (var w in host) { var z = w.ToZone(); field.Add(z, grid); here.Add(z); }
            }
            if (diff > 0) r.Add($"zonas do campo: {diff}", diff);
            if (s.zones == null || s.zones.Count == 0) return;
            // A ordem do anfitrião, com as zonas da Muralha no meio das outras.
            var order = new List<SpellZone>(); int k = 0;
            foreach (var w in s.zones)
            {
                var z = w.wall < 0 ? (k < here.Count ? here[k++] : null) : w.wall < walls.Count ? walls[w.wall].zone : null;
                if (z != null && !order.Contains(z)) order.Add(z);
            }
            foreach (var z in field.Zones) if (!order.Contains(z)) order.Add(z);
            field.Zones.Clear(); field.Zones.AddRange(order);
        }
    }
}
