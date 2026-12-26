using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Zona de magia no chão (Vapor, Magma, Lama, Tempestade de areia, Muralha). GDD-019 §3.2.</summary>
    public class SpellZone
    {
        public SpellEffect Kind;
        public readonly List<Vector2Int> Cells = new List<Vector2Int>();
        public int TicksLeft;
        public int TickDamage;
        public int Hp;              // Muralha
        public Unit Caster;
        public string Name;
        public readonly List<GameObject> Visuals = new List<GameObject>();
        /// <summary>Chamado quando a zona sai do campo com Hp ≤ 0 (a Muralha desmorona e devolve o terreno).</summary>
        public System.Action OnBroken;

        public bool Contains(Vector2Int cell) => Cells.Contains(cell);

        /// <summary>A unidade (footprint inteiro) pisa em alguma célula da zona?</summary>
        public bool Touches(Unit u)
        {
            if (u == null) return false;
            int fp = u.stats.Footprint;
            foreach (var c in Cells)
                if (GridManager.FootprintsOverlap(u.anchor, fp, c, 1)) return true;
            return false;
        }
    }

    /// <summary>
    /// Estado das magias no campo (zonas). Um por batalha, criado pelo RoundManager.
    /// Determinístico: só depende da ordem das unidades e do BattleRng.
    /// </summary>
    public class SpellField
    {
        public static SpellField Current;
        public readonly List<SpellZone> Zones = new List<SpellZone>();

        public bool InZone(Unit u, SpellEffect kind)
        {
            foreach (var z in Zones) if (z.Kind == kind && z.Touches(u)) return true;
            return false;
        }

        public SpellZone BarrierAt(Vector2Int cell)
        {
            foreach (var z in Zones) if (z.Kind == SpellEffect.Barrier && z.Contains(cell)) return z;
            return null;
        }

        /// <summary>Primeira Muralha que a linha de 'from' a 'to' cruza (sem contar as pontas), ou null.</summary>
        public SpellZone BarrierOnLine(Vector2Int from, Vector2Int to)
        {
            foreach (var c in LineCells(from, to, includeEnds: false))
            {
                var b = BarrierAt(c);
                if (b != null) return b;
            }
            return null;
        }

        /// <summary>A linha cruza (ou começa/termina em) uma Tempestade de areia?</summary>
        public bool SandstormOnLine(Vector2Int from, Vector2Int to)
        {
            foreach (var c in LineCells(from, to, includeEnds: true))
                foreach (var z in Zones)
                    if (z.Kind == SpellEffect.ZoneSandstorm && z.Contains(c)) return true;
            return false;
        }

        public static IEnumerable<Vector2Int> LineCells(Vector2Int a, Vector2Int b, bool includeEnds)
        {
            int n = Mathf.Max(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
            for (int i = includeEnds ? 0 : 1; i <= (includeEnds ? n : n - 1); i++)
            {
                float t = n == 0 ? 0f : (float)i / n;
                yield return new Vector2Int(Mathf.RoundToInt(Mathf.Lerp(a.x, b.x, t)), Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, t)));
            }
        }

        public void Add(SpellZone z, GridManager grid)
        {
            Zones.Add(z);
            if (grid == null) return;
            // GDD-028: Muralha é estrutura real — registra ocupação (bloqueia passagem e projéteis).
            if (z.Kind == SpellEffect.Barrier && grid.Collision != null)
                foreach (var c in z.Cells)
                    grid.Collision.Occupy(c, 1, z);
            var col = ZoneColor(z.Kind);
            if (Application.isPlaying && FireZone.Attach(z, grid)) col.a *= 0.30f;   // lava e vapor têm desenho próprio: o losango só marca as células
            foreach (var c in z.Cells)
            {
                if (!grid.IsAnchorInBounds(c, 1)) continue;
                if (z.Kind == SpellEffect.Barrier && World3D.Has("WallBlock"))
                {
                    var holder = new GameObject($"Zone_{z.Name}");
                    GridAnchored.Attach(holder, c, 1);
                    var wall = World3D.Spawn("WallBlock", holder.transform);
                    if (wall != null)
                    {
                        // variação determinística por célula, para a muralha não parecer carimbada
                        wall.transform.localRotation = Quaternion.Euler(0f, 90f * ((c.x * 7 + c.y * 13) & 3), 0f);
                        wall.transform.localScale = new Vector3(1f, 0.9f + 0.1f * ((c.x + c.y) & 1), 1f);
                        holder.SetActive(true);
                        z.Visuals.Add(holder);
                        continue;
                    }
                    Object.Destroy(holder);
                }
                var g = new GameObject($"Zone_{z.Name}");
                var sr = g.AddComponent<SpriteRenderer>();
                sr.sprite = World3D.CellDiamondSprite(); sr.color = col; sr.sortingOrder = 4900;
                g.transform.localScale = new Vector3(1f, World3D.GroundStretch, 1f);
                g.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                GridAnchored.Attach(g, c, 1);
                g.SetActive(true);
                z.Visuals.Add(g);
            }
        }

        public void Remove(SpellZone z)
        {
            foreach (var g in z.Visuals) if (g != null) Object.Destroy(g);
            z.Visuals.Clear();
            Zones.Remove(z);
            if (z.Hp <= 0 && z.OnBroken != null) { var cb = z.OnBroken; z.OnBroken = null; cb(); }
        }

        public void Clear()
        {
            foreach (var z in new List<SpellZone>(Zones)) Remove(z);
        }

        /// <summary>
        /// Tira as zonas com tempo (lava, lama, vapor, areia) e deixa a Muralha, que é estrutura do mapa.
        /// Fim de luta (2026-12-24, Marcus: "a área laranja do mapa é um monstro que atacou e morreu, aquilo ficou
        /// marcado"): a rodada para no tick em que o último lado cai, então a zona não terminava de contar e ficava
        /// pintada no chão durante o baú, o inventário e a camada seguinte.
        /// </summary>
        public void ClearTimed()
        {
            foreach (var z in new List<SpellZone>(Zones))
                if (z.Kind != SpellEffect.Barrier) Remove(z);
        }

        private static Color ZoneColor(SpellEffect k)
        {
            switch (k)
            {
                case SpellEffect.ZoneLava:      return new Color(1.00f, 0.35f, 0.10f, 0.55f);
                case SpellEffect.ZoneMud:       return new Color(0.45f, 0.32f, 0.18f, 0.55f);
                case SpellEffect.ZoneSteam:     return new Color(0.90f, 0.92f, 0.95f, 0.45f);
                case SpellEffect.ZoneSandstorm: return new Color(0.85f, 0.72f, 0.40f, 0.45f);
                case SpellEffect.Barrier:       return new Color(0.55f, 0.45f, 0.80f, 0.80f);
                default:                        return new Color(1f, 1f, 1f, 0.4f);
            }
        }
    }

    /// <summary>
    /// Resolve as magias do catálogo (GDD-019). Chamado pelo RoundManager no tick em que a
    /// conjuração termina; o recurso já foi gasto ao montar a fila. Devolve as linhas do histórico.
    /// </summary>
    public static class SpellResolver
    {
        /// <summary>Lado de cada bloco da Muralha, em células (blocos de 3×3 em linha; o corpo médio tem 9).</summary>
        public const int WallSize = 3;

        /// <summary>Um bloco da Muralha vivo: onde está, quanto aguenta e as alturas originais (para desmoronar). Vai no snapshot de reconexão.</summary>
        [System.Serializable]
        public class WallBlockData
        {
            public int x, y, hp, height;
            public List<int> baseHeights = new List<int>();   // 9 valores (−1 = célula que não subiu)
            [System.NonSerialized] public SpellZone zone;
        }

        /// <summary>Muralhas vivas, na ordem em que foram erguidas.</summary>
        public static readonly List<WallBlockData> WallBlocks = new List<WallBlockData>();

        public static IEnumerable<Vector2Int> BlockCells(int x, int y)
        {
            for (int dy = 0; dy < WallSize; dy++) for (int dx = 0; dx < WallSize; dx++) yield return new Vector2Int(x + dx, y + dy);
        }

        /// <summary>Sobe os 3×3 do bloco (guardando as alturas originais) e registra a zona com Hp que bloqueia tiros.</summary>
        public static void RaiseBlock(GridManager grid, SpellField field, WallBlockData b, Unit caster)
        {
            if (b.baseHeights.Count == 0)
                foreach (var c in BlockCells(b.x, b.y))
                    b.baseHeights.Add(grid != null && grid.IsAnchorInBounds(c, 1) && !grid.IsVoid(c.x, c.y) ? grid.GetHeight(c.x, c.y) : -1);
            int i = 0;
            foreach (var c in BlockCells(b.x, b.y))
            {
                int bh = b.baseHeights[i++];
                if (bh < 0 || grid == null) continue;
                grid.SetCell(c.x, c.y, grid.GetTerrainName(c.x, c.y), bh + b.height, grid.GetObjectName(c.x, c.y));
            }
            if (field != null)
            {
                var z = new SpellZone { Kind = SpellEffect.Barrier, TicksLeft = int.MaxValue / 2, Hp = b.hp, Caster = caster, Name = "Muralha" };
                foreach (var c in BlockCells(b.x, b.y)) z.Cells.Add(c);
                z.OnBroken = () => BreakBlock(grid, b);
                // Bloco de pedra 3D alto por cima do terreno erguido: lê como parede intransponível (2026-12-05).
                if (grid != null && Application.isPlaying && World3D.Has("WallBlock"))
                {
                    var holder = new GameObject("Zone_Muralha");
                    GridAnchored.Attach(holder, new Vector2Int(b.x + 1, b.y + 1), 1);
                    var rock = World3D.Spawn("WallBlock", holder.transform);
                    if (rock != null)
                    {
                        rock.transform.localRotation = Quaternion.Euler(0f, 90f * ((b.x * 7 + b.y * 13) & 3), 0f);
                        rock.transform.localScale = new Vector3(WallSize, 1.4f + 0.25f * b.height, WallSize);
                        holder.SetActive(true);
                        z.Visuals.Add(holder);
                    }
                    else Object.Destroy(holder);
                }
                b.zone = z;
                field.Zones.Add(z);   // sem SpellField.Add: o terreno já é o visual e a colisão da parede
            }
            if (!WallBlocks.Contains(b)) WallBlocks.Add(b);
        }

        /// <summary>Desmorona: devolve as alturas originais e tira o bloco da lista.</summary>
        public static void BreakBlock(GridManager grid, WallBlockData b)
        {
            int i = 0;
            var cells = new List<Vector2Int>();
            foreach (var c in BlockCells(b.x, b.y))
            {
                int bh = i < b.baseHeights.Count ? b.baseHeights[i] : -1; i++;
                if (bh < 0 || grid == null) continue;
                grid.SetCell(c.x, c.y, grid.GetTerrainName(c.x, c.y), bh, grid.GetObjectName(c.x, c.y));
                cells.Add(c);
            }
            WallBlocks.Remove(b);
            if (grid != null && cells.Count > 0) ActionFx.GroundFlash(grid, cells, new Color(0.55f, 0.45f, 0.30f), 0.8f, 0.6f);
        }

        /// <summary>Hp atual de um bloco (a zona é a fonte; sem campo, o último valor guardado).</summary>
        public static int HpOf(WallBlockData b) => b.zone != null ? b.zone.Hp : b.hp;

        /// <summary>Dano em Muralhas cujas células cruzam <paramref name="cells"/> (golpe em tile, magia em área). Devolve quantos blocos apanharam.</summary>
        public static int DamageWallsInCells(SpellField field, ICollection<Vector2Int> cells, int dmg, Unit by, List<string> log = null)
        {
            if (field == null || cells == null || dmg <= 0) return 0;
            int hit = 0;
            foreach (var z in new List<SpellZone>(field.Zones))
            {
                if (z.Kind != SpellEffect.Barrier) continue;
                bool touch = false;
                foreach (var c in z.Cells) if (cells.Contains(c)) { touch = true; break; }
                if (!touch) continue;
                z.Hp -= dmg; hit++;
                log?.Add($"{(by != null ? by.unitName : "—")} acerta a {z.Name} (−{dmg}, {Mathf.Max(0, z.Hp)} HP)");
                if (z.Hp <= 0) { field.Remove(z); log?.Add($"   a {z.Name} desmorona"); }
            }
            return hit;
        }

        /// <summary>Potência mágica: INT × spellPotPerINT (GDD-019 §1).</summary>
        public static float Pot(Unit u) => u.stats.INT * Tuning.Get().spellPotPerINT;

        /// <summary>Valor principal da magia para este conjurador (dano, cura, HP da Muralha).</summary>
        public static int Amount(Unit u, SpellDef s)
        {
            var w = WeaponCatalog.Get(u.weaponId);
            float conduit = (w != null && !s.IsPhysical) ? Mathf.Max(0.1f, w.spellPowerMult) : 1f;   // cajados reforçam magia
            return Mathf.RoundToInt((s.baseAmount * Tuning.Get().spellBaseMult + Pot(u) * s.potFactor) * conduit * Tuning.Get().spellValueMult);
        }

        /// <summary>
        /// Descrição da magia com os números reais para esta unidade (o catálogo guarda o texto com
        /// marcadores: {amount} {tick} {dur} {reach} {area} {push} {mult} {crit} {wall} {drain} {skin} {skinEx}).
        /// </summary>
        public static string Describe(Unit u, SpellDef s)
        {
            if (s == null) return "";
            var T = Tuning.Get();
            int r = AreaRadius(s), side = r * 2 + 1;
            string txt = s.description ?? "";
            txt = txt.Replace("{amount}", u != null ? Amount(u, s).ToString() : s.baseAmount.ToString())
                     .Replace("{tick}", TickDamage(s).ToString())
                     .Replace("{dur}", DurationText(s))
                     .Replace("{reach}", u != null ? Reach(u, s).ToString() : s.range.ToString())
                     .Replace("{area}", $"{side}×{side}")
                     .Replace("{push}", s.pushTiles.ToString())
                     .Replace("{mult}", s.multiplier.ToString("0.#"))
                     .Replace("{crit}", Mathf.RoundToInt(s.critBonus * 100).ToString())
                     .Replace("{wall}", (Mathf.Max(1, s.area) * AttributeStats.DefaultFootprint).ToString())
                     .Replace("{drain}", u != null ? Mathf.Max(0, s.Amount(u.stats.INT)).ToString() : "?")
                     .Replace("{pieces}", u != null ? WallPieces(u, WallPower(s)).ToString() : "?")
                     .Replace("{wallh}", u != null ? WallHeight(u, WallPower(s)).ToString() : "5–9")
                     .Replace("{wallhp}", u != null ? WallHp(u, WallPower(s)).ToString() : "?")
                     .Replace("{wallcrush}", u != null ? WallCrush(u, WallPower(s)).ToString() : "?")
                     .Replace("{skin}", Mathf.Max(1, T.ticksPerRound).ToString())
                     .Replace("{skinEx}", Mathf.RoundToInt(new AttributeStats { VIT = 5f }.PhysicalDefense * Mathf.Max(1f, s.multiplier)).ToString());
            return txt;
        }

        /// <summary>Duração da magia em ticks: rounds × ticks por round (2026-11-14).</summary>
        /// <summary>Duração em rounds dos efeitos que ficam na unidade (Unit.RoundBuff).</summary>
        public static int DurationRounds(SpellDef s) => s == null ? 0 : Mathf.Max(0, s.durationRounds);
        /// <summary>Escudos e Esquiva perfeita: 2 rounds, +1 por nível do incremento Duração. O jogo, a IA e a gaveta de magia leem daqui.</summary>
        public static int PrepRounds(SpellDef s) => 2 + DurationRounds(s);
        public static int DurationTicks(SpellDef s) => s == null ? 0 : Mathf.Max(0, s.durationRounds) * Mathf.Max(1, Tuning.Get().ticksPerRound);
        /// <summary>"1 round", "2 rounds" (descrições e histórico).</summary>
        public static string DurationText(SpellDef s) { int r = s != null ? s.durationRounds : 0; return $"{r} round{(r == 1 ? "" : "s")}"; }

        /// <summary>Dano por tick (Queimando, Magma) já com o multiplicador do tuning.</summary>
        public static int TickDamage(SpellDef s) => Mathf.RoundToInt(s.tickDamage * Tuning.Get().spellTickDamageMult * Tuning.Get().spellValueMult);

        /// <summary>Magia de dano mirada num tile (sem travar numa unidade) = mira livre: ganha o mesmo bônus
        /// de dano do ataque livre (2026-11-14). Física, cura, zonas e movimento não.</summary>
        public static bool IsFreeAim(PlannedSpell ps)
        {
            var s = ps.Def;
            return s != null && !s.IsPhysical && ps.TargetUnit == null && s.range > 0
                && (s.effect == SpellEffect.Damage || s.effect == SpellEffect.Push || s.effect == SpellEffect.CancelMove);
        }

        /// <summary>Valor da magia já com o bônus de mira livre (o que a resolução usa).</summary>
        public static int AmountFor(Unit u, PlannedSpell ps)
        {
            int a = Amount(u, ps.Def);
            return IsFreeAim(ps) ? Mathf.RoundToInt(a * Tuning.Get().freeAimDamageMult) : a;
        }

        /// <summary>Raio da área em células da grade (uma unidade ocupa 3).</summary>
        public static int AreaRadius(SpellDef s) => s.area <= 0 ? 0 : Mathf.Max(1, Mathf.RoundToInt(s.area * Tuning.Get().spellAreaMult));

        /// <summary>
        /// Alcance efetivo em células: base × spellRangeMult + INT × spellRangePerINT; o embotamento
        /// tira células. O Salto usa a andada × multiplicador.
        /// </summary>
        public static int Reach(Unit u, SpellDef s)
        {
            if (s.effect == SpellEffect.Leap) return Mathf.Max(1, Mathf.RoundToInt(u.EffectiveMoveStep * s.multiplier));
            if (s.range <= 0) return s.range;
            var T = Tuning.Get();
            var w = WeaponCatalog.Get(u.weaponId);
            // 2026-11-29: alcance = 6 (base 1 × spellRangeMult 6) + INT×1.
            int r = Mathf.RoundToInt(s.range * T.spellRangeMult + u.stats.INT * T.spellRangePerINT)
                  + (w != null ? w.spellRangeBonus : 0);
            return u.IsDulled ? Mathf.Max(1, r - T.dullRangePenalty) : Mathf.Max(1, r);
        }

        /// <summary>Nível de Potência da Muralha (0 a 2): reforça tamanho, altura, vida e esmagamento.</summary>
        public static int WallPower(SpellDef s) => s == null ? 0 : s.BoostLevel(SpellBoost.Power);
        /// <summary>Muralha: blocos 3×3 em linha (3 + INT, 4 a 16; +2 por nível de Potência).</summary>
        public static int WallPieces(Unit u, int power = 0) => Mathf.Clamp(3 + Mathf.FloorToInt(u.stats.INT) + 2 * power, 4, 20);
        /// <summary>Muralha: altura que os blocos sobem. Mínimo 5 (a andada sobe 2): lê como parede, não como degrau. +1 por nível de Potência.</summary>
        public static int WallHeight(Unit u, int power = 0) => Mathf.Clamp(5 + Mathf.FloorToInt(u.stats.INT / 8f) + power, 5, 9);
        /// <summary>Vida de cada bloco da Muralha: tiros e golpes em tile a quebram. +50% por nível de Potência.</summary>
        public static int WallHp(Unit u, int power = 0) => Mathf.RoundToInt((20 + 4 * Mathf.FloorToInt(u.stats.INT)) * (1f + 0.5f * power));
        /// <summary>Dano de pedra em quem estava em cima do bloco quando ele subiu. +50% por nível de Potência.</summary>
        public static int WallCrush(Unit u, int power = 0) => Mathf.RoundToInt((2 + Mathf.FloorToInt(u.stats.INT)) * (1f + 0.5f * power));

        /// <summary>Limite de dano que interrompe a conjuração Elemental (GDD-019 §1).</summary>
        public static int InterruptThreshold(Unit u) =>
            Mathf.Max(1, Mathf.CeilToInt(u.stats.MaxHP * Tuning.Get().spellInterruptHpFraction));

        public static List<string> Resolve(Unit caster, PlannedSpell ps, List<Unit> all, GridManager grid, SpellField field)
        {
            var log = new List<string>();
            var s = ps.Def;
            if (s == null || caster == null || caster.IsDead) return log;
            string head = $"<color=#5a3fa8>◈</color> {caster.unitName} — <b>{s.displayName}</b> [{s.MontageText()}]";

            // ---------------- Física: preparos (consomem-se depois) ----------------
            if (IsPrep(s.effect))
            {
                ApplyPrep(caster, caster, s, head, log);
                // Incremento Compartilhar (2026-12-01): o preparo vale também para aliados colados no conjurador.
                int shareCells = s.BoostLevel(SpellBoost.Share);
                if (shareCells > 0)
                    foreach (var ally in all)
                    {
                        if (ally == null || ally == caster || ally.IsDead || !ally.IsSameSide(caster)) continue;
                        if (GridManager.FootprintGap(caster.anchor, caster.stats.Footprint, ally.anchor, ally.stats.Footprint) > shareCells) continue;
                        ApplyPrep(caster, ally, s, $"  ↳ {ally.unitName}", log);
                    }
                return log;
            }
            // Linha de visão (2026-12-19, Marcus): magia mirada à distância não passa por parede de terreno, mesa nem
            // tronco no caminho. O teleporte atravessa; o Dash já para no degrau.
            // Teleguiado (2026-12-26, Marcus: "deveria funcionar com magias ranged também"): contorna, como a flecha. Antes esta parada vinha primeiro.
            if (s.range > 0 && s.effect != SpellEffect.Teleport && s.effect != SpellEffect.Leap && ps.TargetUnit != caster && !Homes(caster, ps) && !NoDodge)
            {
                if (StopCell(caster, ps, grid) is Vector2Int stopCell)
                {
                    BattleFeedback.Status(caster, "Sem linha de visão", new Color(0.75f, 0.70f, 0.62f));
                    log.Add($"{head}: <color=#6f6a5e>a parede no caminho segurou a magia</color>");
                    if (grid != null && HurtsObjects(s)) { var hr = grid.Hit(stopCell, ObjectDamage(caster), s.elements); if (hr.Hit) log.Add(GridManager.Describe(hr, caster.unitName)); }
                    return log;
                }
            }
            switch (s.effect)
            {
                case SpellEffect.Leap:
                {
                    // Dash (2026-12-08): anda em linha reta até o alvo (2026-12-13: em qualquer ângulo, não só nas
                    // 8 direções), até o alcance. Para antes de obstáculo.
                    // Se um inimigo bloquear, para na célula antes dele e o empurra 2 células (médio) na mesma direção (sem dano).
                    // A âncora só muda ao fim do trajeto (DashTo, sem teleporte): o corpo anda junto com a animação.
                    DashHit = null;
                    var from = caster.anchor;
                    var dir = DashPushDir(from, ps.TargetTile);   // para onde o bloqueador é empurrado
                    if (dir == Vector2Int.zero) { log.Add($"{head}: <color=#6f6a5e>sem direção</color>"); return log; }
                    int fpD = caster.stats.Footprint, reachD = Reach(caster, s);
                    // A conta é a DashRule (2026-12-20): a mesma do simulador, da prévia e da busca da IA. Para antes de corpo,
                    // célula que o corpo não ocupa (parede, prop, Muralha) e degrau maior que maxStepClimb (parede de terreno).
                    var trace = DashRule.Trace(from, ps.TargetTile, fpD, reachD, new GameDashWorld(caster, all, grid, field));
                    var end = trace.End;
                    Unit blocker = trace.Blocker >= 0 ? all[trace.Blocker] : null;
                    if (end == from && blocker == null) { log.Add($"{head}: <color=#6f6a5e>sem espaço para o dash</color>"); return log; }
                    caster.DashTo(end);
                    int dashed = Mathf.Max(Mathf.Abs(end.x - from.x), Mathf.Abs(end.y - from.y));
                    log.Add($"{head}: dash de {dashed} célula(s) (alcance {reachD} = andada {caster.EffectiveMoveStep} × {s.multiplier:0.##}; parou: {trace.Stop})");
                    // Empurrão do bloqueio: médio (2 células). A animação (RoundManager.PlayPendingPushes) faz o alvo deslizar.
                    // Impacto: dano no inimigo que bloqueia, no contato (a animação chama isto antes do empurrão).
                    int impactLvl = s.BoostLevel(SpellBoost.Impact);
                    if (impactLvl > 0 && blocker != null && !blocker.IsSameSide(caster))
                    {
                        var hit = blocker;
                        PendingImpact = () => { var l = new List<string>(); DashImpact(caster, hit, l); return l; };
                    }
                    if (blocker != null && !blocker.IsSameSide(caster))
                    {
                        DashHit = blocker;
                        int pushedDash = Shove(blocker, dir, PushMedium, caster, all, grid, field);
                        log.Add(pushedDash > 0 ? $"  ↳ {blocker.unitName} empurrado {pushedDash} célula(s)" : $"  ↳ {blocker.unitName} não cabe atrás e fica no lugar");
                    }
                    return log;
                }
            }

            // ---------------- Elemental ----------------
            // Mirada num objeto: guarda o ponto agora, porque ele pode cair no meio desta conta.
            bool onObject = ObjectAim(caster, ps, out var objectFace, out _);
            // Rastro de fogo (incremento da Explosão, 2026-12-01): lava no centro por 1 round.
            if (s.id == "Explosion" && s.BoostLevel(SpellBoost.Element) > 0 && field != null)
            {
                var z = new SpellZone { Kind = SpellEffect.ZoneLava, TicksLeft = Mathf.Max(1, Tuning.Get().ticksPerRound), TickDamage = 1, Caster = caster, Name = "Rastro de fogo" };
                z.Cells.Add(onObject ? objectFace : ps.TargetTile);
                field.Add(z, grid);
                log.Add($"{head}: deixa um rastro de fogo");
            }
            // Curva (magia física preparada): a magia segue a unidade mirada e contorna obstáculos.
            bool curved = Homes(caster, ps);
            if (curved)
            {
                ps.TargetTile = ps.TargetUnit.anchor;
                caster.SpendCurve();
                BattleFeedback.Status(caster, "Curva!", new Color(0.55f, 0.85f, 1f));
            }
            int fp = caster.stats.Footprint;
            var center = AimCenter(caster, ps);
            float potInt = caster.stats.INT;                 // limiares por INT (ex.: Rajada empurra +1 com INT ≥ 8)
            int amount = AmountFor(caster, ps);   // + bônus de mira livre (tile, sem trava)
            int radius = AreaRadius(s);

            // Magia de dano em área também quebra Muralha dentro da área.
            if (s.effect == SpellEffect.Damage && s.area > 0 && field != null)
            {
                var areaCells = new HashSet<Vector2Int>();
                for (int dx = -radius; dx <= radius; dx++) for (int dy = -radius; dy <= radius; dy++) areaCells.Add(center + new Vector2Int(dx, dy));
                DamageWallsInCells(field, areaCells, amount, caster, log);
            }
            // Magia de dano em área racha árvore e crista de terreno dentro da área: 1 + INT por bloco, uma vez por magia. A lava também, ao cair (2026-12-26).
            if (HurtsObjects(s) && s.area > 0 && caster.Grid != null)
            {
                var ac = new HashSet<Vector2Int>();
                for (int dx = -radius; dx <= radius; dx++) for (int dy = -radius; dy <= radius; dy++) ac.Add(center + new Vector2Int(dx, dy));
                foreach (var r in caster.Grid.HitCells(ac, ObjectDamage(caster), perBlockFlat: true, elements: s.elements)) log.Add(GridManager.Describe(r, caster.unitName));
            }

            switch (s.effect)
            {
                case SpellEffect.Foresight:
                    caster.foresightRounds = Mathf.Max(caster.foresightRounds, DurationRounds(s)); caster.freshBuffs |= Unit.RoundBuff.Sight;
                    // 2026-12-06: Visão arcana também vale nas próximas fases de PLANEJAMENTO (rascunhos/IA pensando).
                    // Determinístico (toda máquina resolve igual); só cai no início do ActionRoutine.
                    caster.foresightPlans = Mathf.Max(caster.foresightPlans, Mathf.Max(1, s.durationRounds));
                    BattleFeedback.Status(caster, "Visão arcana", new Color(0.78f, 0.62f, 1f));
                    log.Add($"{head}: vê as filas inimigas +2 ações à frente e o planejamento por {DurationText(s)}");
                    return log;

                case SpellEffect.Teleport:
                {
                    var dest = ps.TargetTile;
                    if (!FreeFor(caster, dest, all, grid, field))
                    {
                        // 2026-11-30: como o Salto — ponto ocupado reaparece no livre mais perto, dentro do alcance.
                        int fpT = caster.stats.Footprint, reachT = Reach(caster, s); bool foundT = false;
                        for (int r = 1; r <= 24 && !foundT; r++)
                        for (int dy = -r; dy <= r && !foundT; dy++)
                        for (int dx = -r; dx <= r && !foundT; dx++)
                        {
                            if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                            var c = ps.TargetTile + new Vector2Int(dx, dy);
                            if (GridManager.FootprintGap(caster.anchor, fpT, c, fpT) > reachT || !FreeFor(caster, c, all, grid, field)) continue;
                            dest = c; foundT = true;
                        }
                        if (!foundT) { log.Add($"{head}: <color=#6f6a5e>sem espaço para reaparecer</color>"); return log; }
                    }
                    caster.TeleportTo(dest);
                    log.Add($"{head}: some e reaparece, sem ataque de oportunidade");
                    return log;
                }

                case SpellEffect.Heal:
                {
                    int healed = 0;
                    foreach (var u in all)
                    {
                        if (!Heals(caster, u, center, radius)) continue;
                        int before = u.currentHP;
                        u.currentHP = Mathf.Min(u.stats.MaxHP, u.currentHP + amount);
                        u.burningTicks = 0; u.soakedRounds = 0;
                        healed++;
                        BattleFeedback.Heal(u, u.currentHP - before);
                        log.Add($"{head}: {u.unitName} +{u.currentHP - before} HP ({u.currentHP}/{u.stats.MaxHP})");
                    }
                    if (healed == 0) log.Add($"{head}: <color=#6f6a5e>nenhum aliado na área</color>");
                    return log;
                }

                case SpellEffect.ZoneLava:
                case SpellEffect.ZoneMud:
                case SpellEffect.ZoneSteam:
                case SpellEffect.ZoneSandstorm:
                {
                    var z = new SpellZone { Kind = s.effect, TicksLeft = DurationTicks(s), TickDamage = TickDamage(s), Caster = caster, Name = s.displayName };
                    for (int dx = -radius; dx <= radius; dx++)
                    for (int dy = -radius; dy <= radius; dy++)
                        z.Cells.Add(center + new Vector2Int(dx, dy));
                    field?.Add(z, grid);
                    log.Add($"{head}: zona de {z.Cells.Count} células por {DurationText(s)}");
                    return log;
                }

                case SpellEffect.Barrier:
                {
                    // Muralha (2026-12-05): linha de blocos 3×3 que sobem WallHeight (≥ 3: ninguém passa) e ficam no mapa.
                    // Quem estava em cima é empurrado para fora e leva dano de pedra; cada bloco tem Hp (tiros e golpes em tile quebram).
                    int pw = WallPower(s), h = WallHeight(caster, pw), raised = 0, crushed = 0;
                    var pieces = ps.Pieces != null && ps.Pieces.Count > 0 ? ps.Pieces : new List<Vector2Int> { ps.TargetTile };
                    int maxPieces = WallPieces(caster, pw);
                    var done = new List<WallBlockData>();
                    for (int pi = 0; pi < pieces.Count && pi < maxPieces; pi++)
                    {
                        var p = pieces[pi];
                        if (GridManager.FootprintGap(caster.anchor, fp, p, WallSize) > Reach(caster, s)) continue;
                        if (grid == null || !grid.IsAnchorInBounds(p, 1)) continue;
                        bool dup = false;
                        foreach (var w in WallBlocks) if (w.x == p.x && w.y == p.y) { dup = true; break; }
                        if (dup) continue;
                        var blk = new WallBlockData { x = p.x, y = p.y, hp = WallHp(caster, pw), height = h };
                        done.Add(blk);
                    }
                    // Primeiro afasta quem estava em cima (todos os blocos desta conjuração), em ordem de id.
                    var wallCells = new HashSet<Vector2Int>();
                    foreach (var b in done) foreach (var c in BlockCells(b.x, b.y)) wallCells.Add(c);
                    var ordered = new List<Unit>(all);
                    ordered.Sort((a, b2) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b2)));
                    foreach (var u in ordered)
                    {
                        if (u == null || u.IsDead || !OverlapsCells(u, wallCells)) continue;
                        if (ShoveOut(u, wallCells, all, grid))
                        {
                            if (u != caster) { u.TakeDamage(WallCrush(caster, pw)); crushed++; }
                            BattleFeedback.Status(u, "Empurrado pela Muralha", new Color(0.72f, 0.58f, 0.36f));
                        }
                    }
                    foreach (var b in done) { RaiseBlock(grid, field, b, caster); raised++; }
                    ActionFx.GroundFlash(grid, new List<Vector2Int>(wallCells), new Color(0.72f, 0.58f, 0.36f), 0.8f, 0.6f);
                    log.Add($"{head}: ergue {raised} bloco(s) 3×3 (+{h} de altura, {WallHp(caster, pw)} HP cada)" + (crushed > 0 ? $"; {crushed} unidade(s) esmagada(s) e empurrada(s)" : ""));
                    return log;
                }
            }

            // ---------------- Elemental com alvo: Damage / CancelMove / Push / DrainMana ----------------
            if (onObject && s.area <= 0)
            {   // alvo único num objeto: só ele apanha, uma vez. Não é erro: o Teleguiado fica guardado, como no golpe.
                var or = caster.Grid.Hit(objectFace, ObjectDamage(caster), s.elements);
                if (or.Hit) log.Add(GridManager.Describe(or, caster.unitName));
                return log;
            }
            var targets = HostileTargets(caster, ps, all, center);
            if (targets.Count == 0 && onObject) return log;   // a área já feriu o objeto
            if (targets.Count == 0)
            {
                // 2026-12-01 (log do feedback #71): "sem alvo" não dizia por quê. Mirar longe vale (a magia sai no ponto
                // mais perto), mas quem não está lá na hora não leva nada e a Mana já foi.
                string why = "sem alvo";
                if (ps.TargetUnit != null && !ps.TargetUnit.IsDead)
                {
                    int gapT = GridManager.FootprintGap(caster.anchor, fp, ps.TargetUnit.anchor, ps.TargetUnit.stats.Footprint), reachT = Reach(caster, s);
                    if (gapT > reachT) why = $"{ps.TargetUnit.unitName} estava fora do alcance ({gapT} > {reachT}): a magia caiu num ponto vazio";
                }
                // 2026-12-04 (Teleguiado para magias): cair num ponto vazio é erro. Guarda o ponto para o re-lançamento de graça.
                if (caster.curveReady && s.range > 0 && s.effect != SpellEffect.Leap && s.effect != SpellEffect.Teleport)
                {
                    caster.teleguiadoOrigin = ps.TargetTile;
                    if (!curved) caster.SpendCurve();   // o erro gasta o Teleguiado: sem isso a flag vazava para a próxima magia
                    why += " — pode refazer (Teleguiado)";
                }
                log.Add($"{head}: <color=#6f6a5e>{why}</color>");
                return log;
            }

            // Projétil: prop alto no caminho segura (2026-12-19); Muralha absorve; Tempestade de areia faz errar.
            if (!curved && !NoDodge && s.area == 0 && targets.Count == 1 && targets[0] != caster
                && ShotLine.Blocked(caster.Grid, caster.anchor, caster.stats.Footprint, targets[0].anchor, targets[0].stats.Footprint) is Vector2Int stopAt)
            {
                BattleFeedback.Absorbed(targets[0], "a árvore segurou a magia");
                log.Add($"{head}: <color=#6f6a5e>parou no tronco no caminho</color>");
                if (s.effect == SpellEffect.Damage && caster.Grid != null) { var hr = caster.Grid.Hit(stopAt, amount, s.elements); if (hr.Hit) log.Add(GridManager.Describe(hr, caster.unitName)); }
                return log;
            }
            if (!curved && !NoDodge && s.area == 0 && field != null && targets.Count == 1)
            {
                var t = targets[0];
                var b = field.BarrierOnLine(caster.anchor, t.anchor);
                if (b != null)   // bloqueia projéteis de todos, inclusive do conjurador (GDD-019 §3.2)
                {
                    b.Hp -= amount;
                    BattleFeedback.Absorbed(t, $"{b.Name} absorveu {amount}");
                    log.Add($"{head}: acerta a {b.Name} ({Mathf.Max(0, b.Hp)} HP)");
                    if (b.Hp <= 0) { field.Remove(b); log.Add($"   a {b.Name} desmorona"); }
                    return log;
                }
                if (field.SandstormOnLine(caster.anchor, t.anchor) && BattleRng.Roll10000() < 1000)
                { BattleFeedback.Miss(t); log.Add($"{head}: <color=#6f6a5e>perdeu-se na tempestade de areia</color>"); return log; }
            }

            foreach (var t in targets)
            {
                if (s.effect == SpellEffect.DrainMana)
                {
                    // Dreno não usa os multiplicadores de dano: senão esvaziava qualquer reserva num toque.
                    int drained = Mathf.Min(t.currentMana, Mathf.Max(0, s.Amount(caster.stats.INT)));
                    t.currentMana -= drained;
                    caster.GainMana(drained / 2);
                    BattleFeedback.Mana(t, -drained);
                    BattleFeedback.Mana(caster, drained / 2);
                    log.Add($"{head}: drena {drained} de Mana de {t.unitName} (+{drained / 2} para {caster.unitName})");
                    continue;
                }

                // Dano por tile (GDD-020 §2): o valor da magia é o de pegar a unidade inteira (9 tiles);
                // a área conta os tiles dela dentro do quadrado; alvo único pega todos. Esquivar tira tiles.
                int full = t.stats.Footprint * t.stats.Footprint;
                int tiles = s.area > 0 ? TilesInArea(t, center, radius) : full;
                int dodged = 0;
                if (t.perfectDodges > 0 && !NoDodge && t != caster)
                {
                    // Esquiva perfeita (2026-12-06): também vale contra magia que causa dano; tira tiles por AGI+DEX e o corpo anda.
                    t.perfectDodges--;
                    dodged = curved ? tiles : AttackResolver.PerfectDodgeTilesFor(t, tiles);   // Teleguiado: sai inteiro e o conjurador refaz
                    AttackResolver.PendingAutoDodges.Add((t, caster));
                }
                else if (t.dodgeReactTiles > 0 && !curved && !NoDodge) dodged = AttackResolver.DodgeTilesFor(t, tiles);
                t.dodgeReactTiles = 0;
                int left = tiles - dodged;
                if (left <= 0)
                {
                    BattleFeedback.Dodge(t);
                    log.Add($"{head} -> {t.unitName}: <color=#2456a8>esquivou</color> ({tiles} tiles)");
                    // 2026-12-04 (Teleguiado): esquiva de magia também é erro. O ponto do alvo que esquivou vira a origem.
                    if ((curved || caster.curveReady) && s.range > 0 && s.effect != SpellEffect.Leap && s.effect != SpellEffect.Teleport)
                        caster.teleguiadoOrigin = t.anchor;   // "curved" já gastou a flag; ainda vale como erro do Teleguiado
                    continue;
                }
                float pierce = SpellCatalog.ArmorPierce(s);
                int def = Mathf.RoundToInt(t.stats.MagicDefense * (1f - pierce));
                // 2026-12-01 (feedbacks: "magias elementais fracas"): a área de 3×3 contra um corpo de 81 a 144 células
                // dava no máximo 11% (Média) e 6% (Grande) do dano. Agora o "inteiro" de uma área é o menor entre o
                // corpo e a própria área: a área toda dentro do corpo = dano cheio; pegar só a ponta continua dando menos.
                int whole = s.area > 0 ? Mathf.Max(1, Mathf.Min(full, (2 * radius + 1) * (2 * radius + 1))) : full;
                int raw = Mathf.RoundToInt(amount * Mathf.Min(left, whole) / (float)whole);
                if (s.range > 0) raw += HighGround.Steps(caster, t);   // terreno alto (2026-12-19): +1 por patamar acima do alvo
                int dmg = Mathf.Max(Tuning.Get().minDamageFloor, raw - def);
                dmg = StoneSkin(t, dmg, physical: false);
                if (t.magicShieldRounds > 0 && t.magicBarrier > 0)   // Escudo mágico (2026-12-04): barreira absorve antes da vida
                {
                    int beforeShield = dmg;
                    dmg = t.AbsorbMagBarrier(dmg);
                    int held = beforeShield - dmg;
                    if (t.shieldAbsorb && held >= 2)   // Absorver: metade do que o escudo segurou vira Mana
                    {
                        int gain = held / 2;
                        t.currentMana = Mathf.Min(t.stats.MaxMana, t.currentMana + gain);
                        BattleFeedback.Status(t, $"+{gain} Mana", new Color(0.43f, 0.71f, 1f));
                    }
                }
                t.TakeDamage(dmg);
                t.magicDamageTaken += dmg;
                string hp = t.IsDead ? "<color=#a82c2c>MORTO</color>" : $"{t.currentHP}/{t.stats.MaxHP} HP";
                string extra = "";

                if (!t.IsDead && s.appliesStatus == "Burning")
                { t.burningTicks = Mathf.Max(t.burningTicks, Equipment.HasEffect(t, ItemEffect.FireResist) ? Mathf.Max(1, DurationTicks(s) / 2) : DurationTicks(s)); t.burningDamage = Mathf.Max(t.burningDamage, TickDamage(s)); extra += " · Queimando"; BattleFeedback.Status(t, "Queimando", new Color(1f, 0.55f, 0.20f)); }
                if (!t.IsDead && s.appliesStatus == "Soaked")
                { if (!Equipment.HasEffect(t, ItemEffect.Dry)) { t.soakedRounds = Mathf.Max(t.soakedRounds, DurationRounds(s)); t.freshBuffs |= Unit.RoundBuff.Soaked; } if (t.burningTicks > 0) { t.burningTicks = 0; extra += " · apagou o fogo"; } extra += " · Encharcado"; BattleFeedback.Status(t, "Encharcado", new Color(0.45f, 0.72f, 1f)); }
                if (!t.IsDead && s.effect == SpellEffect.CancelMove)
                {
                    // A andada que termina neste tick também para: a magia resolve antes dela (2026-11-14).
                    bool any = t.moveCancelledThisTick == false && t.pendingMoveThisTick;
                    t.moveCancelledThisTick = true;
                    if (t.queue.Count > 0 && t.queue[0].Type == ActionType.Move) { t.queue.RemoveAt(0); any = true; }
                    if (any) { extra += " · movimento cancelado"; BattleFeedback.Status(t, "Movimento cancelado", new Color(0.80f, 0.70f, 0.55f)); }
                }
                if (!t.IsDead && s.pushTiles > 0)
                {
                    int pushN = PushTilesFor(s, potInt);
                    var from = s.area > 0 ? center - new Vector2Int(t.stats.Footprint / 2, t.stats.Footprint / 2) : caster.anchor;
                    int moved = Push(t, from, pushN, all, grid, field, caster);
                    if (moved > 0) { extra += $" · empurrado {moved}"; BattleFeedback.Status(t, "Empurrado", new Color(0.86f, 0.95f, 0.98f)); }
                }
                string tileTag = left < full ? $" ({left}/{full} tiles{(dodged > 0 ? $", −{dodged} esquiva" : "")})" : "";
                log.Add($"{head} -> {t.unitName}: {dmg}{tileTag}{extra}  ({hp})");
            }
            return log;
        }

        // ---------------------------------------------------------------- ticks

        /// <summary>Um tick global: Queimando, lava, timers de status e zonas. Devolve linhas do histórico.</summary>
        public static List<string> TickEffects(List<Unit> all, SpellField field, System.Func<Unit, bool> only = null, bool zones = true)
        {
            var log = new List<string>();
            foreach (var u in all)
            {
                if (u.IsDead || (only != null && !only(u))) continue;
                if (u.burningTicks > 0)
                {
                    u.TakeDamage(u.burningDamage);
                    AudioManager.I?.PlayNamed("sfx_burn", null, 0.7f);
                    log.Add($"🔥 {u.unitName} queima: {u.burningDamage}  ({(u.IsDead ? "MORTO" : u.currentHP + "/" + u.stats.MaxHP + " HP")})");
                    u.burningTicks--;
                }
            }
            if (field == null || !zones) return log;
            foreach (var z in new List<SpellZone>(field.Zones))
            {
                if (z.Kind == SpellEffect.ZoneLava && z.TickDamage > 0)
                    foreach (var u in all)
                    {
                        if (u.IsDead || u == z.Caster || !z.Touches(u)) continue;
                        u.TakeDamage(z.TickDamage);
                        log.Add($"🌋 {u.unitName} na lava: {z.TickDamage}  ({(u.IsDead ? "MORTO" : u.currentHP + "/" + u.stats.MaxHP + " HP")})");
                    }
                z.TicksLeft--;
                if (z.TicksLeft <= 0) field.Remove(z);
            }
            return log;
        }

        // ---------------------------------------------------------------- Física: preparos

        public static bool IsPrep(SpellEffect fx) => fx == SpellEffect.PrepFury || fx == SpellEffect.PrepCurve
            || fx == SpellEffect.PrepTrueAim || fx == SpellEffect.PrepStoneSkin || fx == SpellEffect.PrepMagicShield || fx == SpellEffect.PrepFlow;

        /// <summary>Aplica o preparo físico em <paramref name="u"/> (o conjurador ou, com Compartilhar, um aliado).
        /// Os números escalam com o atributo de quem RECEBE.</summary>
        private static void ApplyPrep(Unit caster, Unit u, SpellDef s, string head, List<string> log)
        {
            int echo = s.BoostLevel(SpellBoost.Echo);
            int elem = s.BoostLevel(SpellBoost.Element);
            switch (s.effect)
            {
                case SpellEffect.PrepFury:
                    // 2026-12-04 (Marcus): Potência é inteiro. Sem incremento = 1; nível 1 = 2; nível 2 ou mais = 3.
                    // A Fúria soma (STR+VIT) × Potência ao golpe.
                    int potency = Mathf.Min(3, 1 + s.BoostLevel(SpellBoost.Power));
                    u.furyReady = potency; u.furyCharges = echo; u.furyBurn = elem > 0;
                    log.Add($"{head}: {(echo > 0 ? $"os próximos {echo + 1} ataques causam" : "o próximo ataque causa")} +{Mathf.RoundToInt((u.stats.STR + u.stats.VIT) * u.furyReady)} de dano ((STR+VIT) × Potência {u.furyReady})");
                    break;
                case SpellEffect.PrepCurve:
                    u.curveReady = true; u.curveCharges = echo; u.curveRicochet = elem > 0;
                    // 2026-12-05 (log: o texto antigo da Curva ainda aparecia): o Teleguiado só age se o tiro errar.
                    BattleFeedback.Status(u, "Teleguiado", ElementInfo.Color(SpellElement.Air));   // 2026-12-05: cor do elemento, como no resto da HUD
                    log.Add($"{head}: {(echo > 0 ? $"os próximos {echo + 1} ataques à distância são teleguiados" : "o próximo ataque à distância é teleguiado")}: a flecha contorna a cobertura e, se errar, pode refazer o tiro sem Stamina");
                    break;
                case SpellEffect.PrepTrueAim:
                    u.trueAimCrit = Mathf.Max(0.0001f, s.critBonus);
                    log.Add($"{head}: o próximo ataque não erra (+{Mathf.RoundToInt(s.critBonus * 100)}% crítico)");
                    break;
                case SpellEffect.PrepStoneSkin:
                    // 2026-12-04 (Marcus, Escudo físico): barreira de STR+VIT que absorve dano físico antes da vida, por 2 rounds
                    // (ou até quebrar). O incremento Efeito soma tempo, como antes.
                    u.stoneSkinRounds = PrepRounds(s); u.freshBuffs |= Unit.RoundBuff.Stone;
                    u.physBarrier = Mathf.RoundToInt((u.stats.STR + u.stats.VIT) * s.multiplier);
                    u.stoneSkinMult = s.multiplier;
                    u.thornsDamage = elem;   // Espinhos
                    BattleFeedback.Status(u, "Escudo físico", ElementInfo.Color(SpellElement.Earth));
                    log.Add($"{head}: barreira de {u.physBarrier} contra dano físico (STR+VIT), por {u.stoneSkinRounds} rounds ou até quebrar");
                    break;
                case SpellEffect.PrepMagicShield:
                    // 2026-12-04 (Marcus, Escudo mágico): barreira de VIT+WIS contra dano mágico, por 2 rounds ou até quebrar.
                    u.magicShieldRounds = PrepRounds(s); u.freshBuffs |= Unit.RoundBuff.Magic;
                    u.magicShieldMult = s.multiplier;
                    u.magicBarrier = Mathf.RoundToInt((u.stats.VIT + u.stats.WIS) * s.multiplier);
                    u.shieldAbsorb = elem > 0;   // Absorver
                    BattleFeedback.Status(u, "Escudo mágico", ElementInfo.Color(SpellElement.Magic));
                    log.Add($"{head}: barreira de {u.magicBarrier} contra dano mágico (VIT+WIS), por {u.magicShieldRounds} rounds ou até quebrar");
                    break;
                case SpellEffect.PrepFlow:
                    // 2026-12-04 (Esquiva perfeita, Marcus): 2 esquivas automáticas por 2 rounds. O incremento de Poder
                    // soma esquivas; o de Efeito soma rounds.
                    u.perfectDodges = 2 + s.BoostLevel(SpellBoost.Power);
                    u.perfectRounds = PrepRounds(s); u.freshBuffs |= Unit.RoundBuff.Dodge;
                    u.flowDodgeBonus = elem;   // Correnteza: +1 tile de esquiva por nível enquanto durar a Esquiva perfeita
                    BattleFeedback.Status(u, "Fluxo", new Color(0.29f, 0.64f, 0.91f));
                    log.Add($"{head}: esquiva automática em {u.perfectDodges} ataque(s) por {u.perfectRounds} rounds");
                    break;
            }
        }

        /// <summary>Incremento Impacto no Salto (2026-12-01): inimigos colados no pouso levam metade da STR e perdem o passo seguinte.</summary>
        /// <summary>Dano do pouso do Salto por ponto de STR+AGI (2026-12-04, buff do Salto: "empurra quando aterrissa"). Ajustar aqui.</summary>

        // ---------------------------------------------------------------- Física no ataque

        /// <summary>Fúria: o maior entre o golpe atual e base × multiplicador (não acumula com Golpe poderoso).</summary>
        public static int ApplyFury(Unit attacker, int dmg, int aimDmg)
        {
            if (attacker.furyReady <= 0f) return dmg;
            int fury = Mathf.RoundToInt(attacker.stats.PhysicalDamage * attacker.furyReady) + aimDmg;
            attacker.SpendFury();
            return Mathf.Max(dmg, fury);
        }

        /// <summary>Olho certeiro: não erra e soma crítico. Alvo no Vapor anula (GDD-019 §3.2).</summary>
        public static bool TryTrueAim(Unit attacker, Unit target, out HitResult res)
        {
            res = HitResult.Hit;
            if (attacker.trueAimCrit <= 0f) return false;
            float bonus = attacker.trueAimCrit;
            attacker.trueAimCrit = 0f;
            if (SpellField.Current != null && SpellField.Current.InZone(target, SpellEffect.ZoneSteam)) return false;
            float crit = Mathf.Clamp01(attacker.stats.CritChance + bonus);
            res = BattleRng.Roll10000() < Mathf.RoundToInt(crit * 10000f) ? HitResult.Critical : HitResult.Hit;
            return true;
        }

        /// <summary>Pele de pedra: a defesa fixa da VIT conta ×N (a ×1 já foi aplicada). Só dano físico.</summary>
        public static int StoneSkin(Unit target, int dmg, bool physical)
        {
            if (!physical || target.stoneSkinRounds <= 0) return dmg;
            int extra = Mathf.RoundToInt(target.stats.VIT * Mathf.Max(0f, target.stoneSkinMult));   // 2026-11-29: +VIT
            return Mathf.Max(Tuning.Get().minDamageFloor, dmg - extra);
        }

        // ---------------------------------------------------------------- helpers

        private static bool OverlapsCells(Unit u, HashSet<Vector2Int> cells)
        {
            int fp = u.stats.Footprint;
            for (int dx = 0; dx < fp; dx++) for (int dy = 0; dy < fp; dy++)
                if (cells.Contains(new Vector2Int(u.anchor.x + dx, u.anchor.y + dy))) return true;
            return false;
        }

        /// <summary>Leva a unidade ao anchor livre mais próximo fora das células da parede (anéis crescentes, ordem fixa).</summary>
        private static bool ShoveOut(Unit u, HashSet<Vector2Int> wallCells, List<Unit> all, GridManager grid)
        {
            if (grid == null) return false;
            int fp = u.stats.Footprint;
            for (int r = 1; r <= 60; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                    var a = new Vector2Int(u.anchor.x + dx, u.anchor.y + dy);
                    if (!grid.IsAnchorInBounds(a, fp)) continue;
                    if (Mathf.Abs(grid.GetHeight(a.x, a.y) - grid.GetHeight(u.anchor.x, u.anchor.y)) > Tuning.Get().maxStepClimb) continue;   // não joga a unidade num degrau alto demais
                    bool bad = false;
                    for (int ox = 0; ox < fp && !bad; ox++) for (int oy = 0; oy < fp; oy++)
                        if (wallCells.Contains(new Vector2Int(a.x + ox, a.y + oy))) { bad = true; break; }
                    if (bad) continue;
                    foreach (var o in all)
                        if (o != u && !o.IsDead && GridManager.FootprintsOverlap(a, fp, o.anchor, o.stats.Footprint)) { bad = true; break; }
                    if (bad) continue;
                    var before = u.anchor;
                    u.TeleportTo(a);
                    ShiftQueuedMoves(u, before, grid);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Centro da magia (2026-11-14). Alvo travado numa unidade: o centro DELA, onde estiver
        /// (o tamanho é o do alvo, não o de quem conjura). Mirada num tile: o tile + metade de quem conjura.
        /// </summary>
        public static List<Vector2Int> CellsOfPieces(List<Vector2Int> pieces)
        {
            var l = new List<Vector2Int>();
            if (pieces != null) foreach (var p in pieces) for (int dx = 0; dx < WallSize; dx++) for (int dy = 0; dy < WallSize; dy++) l.Add(p + new Vector2Int(dx, dy));
            return l;
        }

        /// <summary>
        /// 2026-11-29: alvo fora do alcance → o ponto ao alcance mais próximo, na linha do conjurador até ele
        /// (passo inteiro, determinístico). Magias sem alcance (em si) não mudam.
        /// </summary>
        public static Vector2Int ClampToReach(Unit caster, SpellDef s, Vector2Int c)
        {
            if (caster == null || s == null || s.range <= 0) return c;
            return ClampAim(caster.anchor, caster.stats.Footprint, Reach(caster, s) + HighGround.Steps(caster, c), c);   // + terreno alto
        }

        /// <summary>O ponto mais perto de <paramref name="c"/> que um corpo em <paramref name="from"/> alcança (a regra e a prévia do planejamento usam a mesma conta).</summary>
        public static Vector2Int ClampAim(Vector2Int from, int fp, int reach, Vector2Int c)
        {
            if (GridManager.FootprintGap(from, fp, c, 1) <= reach) return c;
            var cc = AttackShape.Center(from, fp);
            var d = c - cc;
            int steps = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            for (int i = steps; i >= 0; i--)
            {
                var p = new Vector2Int(cc.x + d.x * i / steps, cc.y + d.y * i / steps);
                if (GridManager.FootprintGap(from, fp, p, 1) <= reach) return p;
            }
            return cc;
        }

        /// <summary>O alvo travado ainda está ao alcance? A regra só segue a unidade nesse caso (+ terreno alto).</summary>
        public static bool LockedInReach(Unit caster, PlannedSpell ps) =>
            caster != null && ps.Def != null && ps.TargetUnit != null && !ps.TargetUnit.IsDead &&
            GridManager.FootprintGap(caster.anchor, caster.stats.Footprint, ps.TargetUnit.anchor, ps.TargetUnit.stats.Footprint)
                <= Reach(caster, ps.Def) + HighGround.Steps(caster, ps.TargetUnit);

        /// <summary>Esta magia sai teleguiada? (Teleguiado pronto e projétil mirado numa unidade: segue o alvo e contorna obstáculos)</summary>
        public static bool Homes(Unit caster, PlannedSpell ps)
        {
            var s = ps.Def;
            return caster != null && s != null && caster.curveReady && s.range > 0 && ps.TargetUnit != null && !ps.TargetUnit.IsDead
                   && (s.effect == SpellEffect.Damage || s.effect == SpellEffect.Push || s.effect == SpellEffect.CancelMove);
        }

        // ---------------- Magia em objeto (2026-12-26, Marcus: "deveria ser possível tentar quebrar objetos com magias") ----------------

        /// <summary>Esta magia fere árvore, rocha e crista? As de dano, empurrão e corte de passo, e a lava ao cair.</summary>
        public static bool HurtsObjects(SpellDef s) => s != null && !s.IsPhysical &&
            (s.effect == SpellEffect.Damage || s.effect == SpellEffect.Push || s.effect == SpellEffect.CancelMove || s.effect == SpellEffect.ZoneLava);

        /// <summary>Dá para mirar num objeto? As que ferem e as zonas (fumaça, lama e areia cobrem o lugar, sem ferir).</summary>
        public static bool CanAimObject(SpellDef s) => s != null && s.range > 0 &&
            (HurtsObjects(s) || (!s.IsPhysical && (s.effect == SpellEffect.ZoneSteam || s.effect == SpellEffect.ZoneMud || s.effect == SpellEffect.ZoneSandstorm)));

        /// <summary>Dano de uma magia num objeto, uma vez por magia; o elemento triplica ou cura (<see cref="BlockElements"/>).</summary>
        public static int ObjectDamage(Unit caster) => 1 + Mathf.RoundToInt(caster.stats.INT);

        /// <summary>
        /// A magia está mirada num objeto que ainda está de pé? <paramref name="face"/> = onde ela bate nele, vista de onde o conjurador está;
        /// <paramref name="held"/> = o que a segura antes. O re-lançamento do Teleguiado mira gente e chão, nunca objeto.
        /// </summary>
        public static bool ObjectAim(Unit caster, PlannedSpell ps, out Vector2Int face, out Vector2Int? held)
        {
            face = default; held = null;
            if (caster == null || caster.Grid == null || ps.TargetUnit != null || NoDodge || caster.teleguiadoOrigin.HasValue || !CanAimObject(ps.Def)) return false;
            int fp = caster.stats.Footprint; var cell = ps.TargetTile + new Vector2Int(fp / 2, fp / 2);
            if (!caster.Grid.TryBlockAt(cell, out _)) return false;
            held = ShotLine.BlockedToObject(caster.Grid, caster.anchor, fp, cell, out face);
            return true;
        }

        /// <summary>Célula que segura a magia no caminho, ou null se ela chega. Regra e desenho usam esta.</summary>
        public static Vector2Int? StopCell(Unit caster, PlannedSpell ps, GridManager grid)
        {
            if (ObjectAim(caster, ps, out _, out var held)) return held;
            bool onUnit = ps.TargetUnit != null && !ps.TargetUnit.IsDead;
            return ShotLine.Blocked(grid, caster.anchor, caster.stats.Footprint, onUnit ? ps.TargetUnit.anchor : ps.TargetTile, onUnit ? ps.TargetUnit.stats.Footprint : 1);
        }

        /// <summary>
        /// Onde DESENHAR a magia na hora em que ela sai (projétil, chão e câmera), igual à regra (2026-12-22): segue o
        /// alvo travado só ao alcance; se ele fugiu, é o ponto mais perto que a magia alcança. Antes o projétil voava
        /// até a unidade a qualquer distância e parecia acertar uma magia que tinha errado.
        /// </summary>
        public static (Vector2Int anchor, int footprint) VisualAim(Unit caster, PlannedSpell ps)
        {
            // Parede, tronco ou rocha no caminho (mesma conta de Resolve): o desenho para ali (2026-12-25).
            var d = ps.Def;
            if (caster != null && caster.Grid != null && d != null && d.range > 0 && d.effect != SpellEffect.Teleport && d.effect != SpellEffect.Leap && ps.TargetUnit != caster && !Homes(caster, ps))
            {
                if (StopCell(caster, ps, caster.Grid) is Vector2Int stop) return (stop, 1);
                if (ObjectAim(caster, ps, out var face, out _)) return (face, 1);
            }
            if (ps.TargetUnit != null && !ps.TargetUnit.IsDead)
                return ps.TargetUnit == caster || LockedInReach(caster, ps)
                    ? (ps.TargetUnit.anchor, ps.TargetUnit.stats.Footprint)
                    : (AimCenter(caster, ps), 1);
            return (ps.TargetTile, caster != null ? caster.stats.Footprint : AttributeStats.DefaultFootprint);
        }

        public static Vector2Int AimCenter(Unit caster, PlannedSpell ps, Vector2Int? targetAnchor = null)
        {
            if (ps.TargetUnit != null && !ps.TargetUnit.IsDead)
            {
                var c = AttackShape.Center(targetAnchor ?? ps.TargetUnit.anchor, ps.TargetUnit.stats.Footprint);
                return targetAnchor.HasValue ? c : ClampToReach(caster, ps.Def, c);
            }
            if (ObjectAim(caster, ps, out var face, out _)) return face;   // bate na face do objeto virada para quem conjura
            int fp = caster != null ? caster.stats.Footprint : AttributeStats.DefaultFootprint;
            return ps.TargetTile + new Vector2Int(fp / 2, fp / 2);
        }

        /// <summary>Células que a magia vai pegar, para a prévia na grade: a área em volta do centro,
        /// ou o corpo inteiro do alvo travado (alvo único pega todos os tiles dele).</summary>
        public static List<Vector2Int> PreviewCells(Unit caster, PlannedSpell ps, Vector2Int? targetAnchor = null)
        {
            var cells = new List<Vector2Int>();
            var s = ps.Def;
            if (s == null) return cells;
            // Muralha (2026-11-30): exatamente os blocos 2×2 que sobem (os empilhados repetem as células).
            if (s.effect == SpellEffect.Barrier)
                return CellsOfPieces(ps.Pieces != null && ps.Pieces.Count > 0 ? ps.Pieces : new List<Vector2Int> { ps.TargetTile });
            var c = AimCenter(caster, ps, targetAnchor);
            if (s.area > 0)
            {
                int r = AreaRadius(s);
                for (int dx = -r; dx <= r; dx++) for (int dy = -r; dy <= r; dy++) cells.Add(new Vector2Int(c.x + dx, c.y + dy));
                return cells;
            }
            if (ObjectAim(caster, ps, out var hit, out _) && caster.Grid.TryBlockAt(hit, out var block)) return caster.Grid.BlockCells(block);   // o objeto inteiro
            Vector2Int a; int fp;
            if (ps.TargetUnit != null && !ps.TargetUnit.IsDead) { a = targetAnchor ?? ps.TargetUnit.anchor; fp = ps.TargetUnit.stats.Footprint; }
            else { a = ps.TargetTile; fp = caster != null ? caster.stats.Footprint : AttributeStats.DefaultFootprint; }
            cells.AddRange(GridManager.FootprintCellsOf(a, fp));
            return cells;
        }

        /// <summary>A cura alcança esta unidade? A regra e o desenho (as fitas do Bálsamo) usam a mesma conta.</summary>
        public static bool Heals(Unit caster, Unit u, Vector2Int center, int radius) => u != null && !u.IsDead && !u.IsHostileTo(caster) && InArea(u, center, radius);

        private static bool InArea(Unit u, Vector2Int center, int r) =>
            GridManager.FootprintGap(u.anchor, u.stats.Footprint, center, 1) <= r;

        /// <summary>Tiles do footprint da unidade dentro do quadrado centro ± r.</summary>
        public static int TilesInArea(Unit u, Vector2Int center, int r)
        {
            int fp = u.stats.Footprint, n = 0;
            foreach (var c in GridManager.FootprintCellsOf(u.anchor, fp))
                if (System.Math.Abs(c.x - center.x) <= r && System.Math.Abs(c.y - center.y) <= r) n++;
            return n;
        }

        /// <summary>Inimigos que a magia de alvo/área vai atingir (sem efeitos). Mesma regra do Resolve.</summary>
        /// <summary>Re-lançamento do Teleguiado: o ponto escolhido não é esquivado (2026-12-07) e, como a magia volta do ponto do erro, a cobertura entre o conjurador e a mira não conta (2026-12-26).</summary>
        public static bool NoDodge;

        /// <summary>Empurrão fraco / médio / forte, em células. O Dash usa o médio.</summary>
        public const int PushWeak = 1, PushMedium = 2, PushStrong = 3;
        public const int DashPushCells = PushMedium;

        /// <summary>Célula do passo <paramref name="step"/> do Dash na reta from→target (no passo Chebyshev(from,
        /// target) é o próprio alvo; depois segue a mesma reta). Só inteiros: igual em toda máquina do lockstep.
        /// Jogo, simulador da IA e prévia do planejamento usam esta conta.</summary>
        public static Vector2Int DashCell(Vector2Int from, Vector2Int target, int step)
        {
            var d = target - from;
            int n = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            if (n == 0) return from;
            int Axis(int v) => System.Math.Sign(v) * ((2 * Mathf.Abs(v) * step + n) / (2 * n));
            return from + new Vector2Int(Axis(d.x), Axis(d.y));
        }

        /// <summary>Direção do empurrão do Dash: a das 8 mais próxima do ângulo da reta.</summary>
        public static Vector2Int DashPushDir(Vector2Int from, Vector2Int target)
        {
            var d = target - from;
            int ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y);
            return new Vector2Int(2 * ax < ay ? 0 : System.Math.Sign(d.x), 2 * ay < ax ? 0 : System.Math.Sign(d.y));
        }

        /// <summary>Força do empurrão de uma magia com pushTiles, dada a INT de quem conjura. Rajada (Push): 1 com INT 0–7,
        /// 2 com INT 8–15, 3 com INT 16+. As demais usam o pushTiles delas. Jogo e simulador usam esta mesma regra.</summary>
        public static int PushTilesFor(SpellDef s, float casterInt)
        {
            if (s.effect != SpellEffect.Push) return s.pushTiles;
            return casterInt >= 16f ? PushStrong : casterInt >= 8f ? PushMedium : PushWeak;
        }

        /// <summary>
        /// Quando true (o RoundManager liga durante a resolução de uma magia), os empurrões ficam pendentes e são
        /// animados pelo RoundManager: o alvo desliza, e o empurrador entra um pouco nele se estiver encostado.
        /// Quando false (testes, tutorial, simulação), o empurrão acontece na hora.
        /// </summary>
        public static bool DeferPushes;

        /// <summary>Um empurrão já decidido: quem, de onde, até onde, na direção Dir, e se quem empurra encosta (entra no alvo).</summary>
        public struct PushOrder
        {
            public Unit Unit, Pusher;
            public Vector2Int From, To, Dir;
            public bool Lunge;
        }

        public static readonly List<PushOrder> PendingPushes = new List<PushOrder>();

        /// <summary>Empurra 'victim' para longe de 'from' (bloqueio, golpe). Usa o mesmo empurrão das magias.</summary>
        public static int PushAway(Unit victim, Unit from, int cells, Unit pusher, List<Unit> all, GridManager grid, SpellField field)
        {
            if (victim == null || from == null) return 0;
            var dir = new Vector2Int(System.Math.Sign(victim.anchor.x - from.anchor.x), System.Math.Sign(victim.anchor.y - from.anchor.y));
            return Shove(victim, dir, cells, pusher, all, grid, field);
        }

        /// <summary>Inimigo em que o último Dash bateu (empurrado ou não). Só para a animação da trombada; null = passou livre.</summary>
        public static Unit DashHit;

        /// <summary>Dano do Impacto do Dash, guardado até o contato. Null = nada pendente.</summary>
        public static System.Func<List<string>> PendingImpact;

        public static List<string> TakePendingImpact()
        {
            var f = PendingImpact;
            PendingImpact = null;
            return f != null ? f() : new List<string>();
        }

        /// <summary>Dano do Impacto do Dash = (STR + AGI) × este fator, contra o bloqueador. Mesma defesa de um golpe.</summary>
        public const float DashImpactAgiPerPoint = 1f;

        private static void DashImpact(Unit caster, Unit target, List<string> log)
        {
            if (target == null || target.IsDead) return;
            int dmg = Mathf.Max(1, Mathf.RoundToInt((caster.stats.STR + caster.stats.AGI) * DashImpactAgiPerPoint));
            int tiles = target.stats.Footprint * target.stats.Footprint, dodged = 0;
            if (target.perfectDodges > 0) { target.perfectDodges--; dodged = AttackResolver.PerfectDodgeTilesFor(target, tiles); AttackResolver.PendingAutoDodges.Add((target, caster)); }
            else if (target.dodgeReactTiles > 0) dodged = AttackResolver.DodgeTilesFor(target, tiles);
            target.dodgeReactTiles = 0;
            int left = tiles - Mathf.Min(dodged, tiles);
            if (left <= 0) { BattleFeedback.Dodge(target); log.Add($"  ↳ impacto em {target.unitName}: <color=#2456a8>esquivou</color>"); return; }
            int taken = Mathf.Max(Tuning.Get().minDamageFloor, Mathf.RoundToInt(dmg * left / (float)tiles) - target.stats.PhysicalDefense);
            taken = StoneSkin(target, taken, physical: true);
            if (target.physBarrier > 0) taken = target.AbsorbPhysBarrier(taken);
            if (taken > 0) { target.TakeDamage(taken); target.physDamageTaken += taken; }
            log.Add($"  ↳ impacto em {target.unitName}: {taken} de dano" + (dodged > 0 ? $" (−{dodged} tiles de esquiva)" : ""));
        }


        /// <summary>Entrega e limpa os empurrões pendentes.</summary>
        public static List<PushOrder> TakePendingPushes()
        {
            var list = new List<PushOrder>(PendingPushes);
            PendingPushes.Clear();
            return list;
        }

        private static List<Unit> HostileTargets(Unit caster, PlannedSpell ps, List<Unit> all, Vector2Int? at = null)
        {
            var targets = new List<Unit>();
            var s = ps.Def;
            if (s == null) return targets;
            int fp = caster.stats.Footprint;
            if (s.area <= 0 && ObjectAim(caster, ps, out _, out _)) return targets;   // só o objeto apanha
            var center = at ?? AimCenter(caster, ps);
            if (s.area > 0)
            {
                int radius = AreaRadius(s);
                foreach (var u in all)
                    if (!u.IsDead && u.IsHostileTo(caster) && InArea(u, center, radius)) targets.Add(u);
            }
            else
            {
                // Alvo travado (GDD-018 UX 1; 2026-11-14): a magia segue a unidade enquanto ela estiver ao
                // alcance, mesmo que outra pise no tile mirado. Sem trava (ou fora de alcance): quem estiver no tile.
                Unit t = null;
                if (LockedInReach(caster, ps)) t = ps.TargetUnit;
                if (t == null && ps.TargetUnit == null) t = UnitAt(ps.TargetTile, fp, all);
                else if (t == null && ps.TargetUnit != null) t = UnitAt(AimCenter(caster, ps), 1, all);   // fora do alcance: quem estiver no ponto mais próximo
                if (t != null && t != caster && t.IsHostileTo(caster)) targets.Add(t);
            }
            return targets;
        }

        /// <summary>Quem vai tomar DANO desta magia (para a reação Esquivar antes de resolver).</summary>
        public static List<Unit> DamageTargets(Unit caster, PlannedSpell ps, List<Unit> all)
        {
            var s = ps.Def;
            if (s == null || s.IsPhysical || caster == null || caster.IsDead) return new List<Unit>();
            switch (s.effect)
            {
                case SpellEffect.Damage: case SpellEffect.Push: case SpellEffect.CancelMove: break;
                default: return new List<Unit>();
            }
            return HostileTargets(caster, ps, all);
        }

        private static Unit UnitAt(Vector2Int anchor, int fp, List<Unit> all)
        {
            foreach (var u in all)
                if (!u.IsDead && GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, anchor, fp)) return u;
            return null;
        }

        private static bool FreeFor(Unit mover, Vector2Int dest, List<Unit> all, GridManager grid, SpellField field)
        {
            int fp = mover.stats.Footprint;
            if (grid != null && !grid.IsAnchorInBounds(dest, fp)) return false;
            foreach (var u in all)
                if (u != mover && !u.IsDead && GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, dest, fp)) return false;
            if (field != null)
                foreach (var z in field.Zones)
                    if (z.Kind == SpellEffect.Barrier)
                        foreach (var c in z.Cells)
                            if (GridManager.FootprintsOverlap(dest, fp, c, 1)) return false;
            return true;
        }

        /// <summary>
        /// Depois de um empurrão (ou de ser tirado de uma Muralha), as andadas que já estavam na fila continuam valendo
        /// a partir do novo lugar: cada Dest anda o mesmo deslocamento. Passo que não cabe (fora do mapa, parede,
        /// degrau alto) fica no último ponto bom, e a unidade apenas não anda esse trecho.
        /// </summary>
        public static void ShiftQueuedMoves(Unit u, Vector2Int oldAnchor, GridManager grid)
        {
            var delta = u.anchor - oldAnchor;
            if (delta == Vector2Int.zero || u.queue == null) return;
            var prev = u.anchor;
            // A andada que sai NESTE tick já foi tirada da fila (RoundManager, "a fila já não inclui este tick"): ela anda o mesmo
            // deslocamento, e as da fila seguem a partir do destino dela.
            if (u.pendingMoveThisTick && !u.moveCancelledThisTick)
            {
                var pd = u.pendingMoveDest + delta;
                bool pok = grid == null || (grid.IsAnchorInBounds(pd, u.stats.Footprint) && (pd == prev || grid.GetMoveRoute(prev, pd, u.stats.Footprint) != null));
                u.pendingMoveDest = pok ? pd : prev;
                prev = u.pendingMoveDest;
            }
            foreach (var q in u.queue)
            {
                if (q.Type != ActionType.Move) continue;
                var nd = q.Dest + delta;
                // Recalcula a rota a partir do lugar novo: obstáculo, parede ou altura no meio a invalidam.
                bool ok = grid == null || (grid.IsAnchorInBounds(nd, u.stats.Footprint) && (nd == prev || grid.GetMoveRoute(prev, nd, u.stats.Footprint) != null));
                q.Dest = ok ? nd : prev;
                prev = q.Dest;
            }
        }

        /// <summary>Empurra t para longe de 'from' até 'tiles' células, parando em obstáculo. Devolve quantas andou.</summary>
        private static int Push(Unit t, Vector2Int from, int tiles, List<Unit> all, GridManager grid, SpellField field, Unit pusher = null)
        {
            var dir = new Vector2Int(System.Math.Sign(t.anchor.x - from.x), System.Math.Sign(t.anchor.y - from.y));
            return Shove(t, dir, tiles, pusher, all, grid, field);
        }

        /// <summary>
        /// O empurrão de todo mundo (Dash, magias): anda até 'cells' células na direção 'dir', parando antes de
        /// obstáculo, unidade ou borda. Com DeferPushes só agenda (o RoundManager anima); senão teleporta.
        /// Encostado (empurrador a 1 célula ou menos) = o empurrador entra um pouco no alvo ao empurrar.
        /// </summary>
        private static int Shove(Unit t, Vector2Int dir, int cells, Unit pusher, List<Unit> all, GridManager grid, SpellField field)
        {
            if (t == null || t.IsDead || dir == Vector2Int.zero || cells <= 0) return 0;
            dir = new Vector2Int(System.Math.Sign(dir.x), System.Math.Sign(dir.y));
            var start = t.anchor;
            var end = start;
            for (int i = 0; i < cells; i++)
            {
                var next = end + dir;
                if (!FreeFor(t, next, all, grid, field)) break;
                if (grid != null && !grid.CanStepBetween(end, next)) break;   // o empurrão respeita altura/parede como uma andada
                end = next;
            }
            int moved = Mathf.Max(Mathf.Abs(end.x - start.x), Mathf.Abs(end.y - start.y));
            if (moved == 0) return 0;
            if (DeferPushes)
            {
                bool lunge = pusher != null && GridManager.FootprintGap(pusher.anchor, pusher.stats.Footprint, start, t.stats.Footprint) <= 1;
                PendingPushes.Add(new PushOrder { Unit = t, Pusher = pusher, From = start, To = end, Dir = dir, Lunge = lunge });
            }
            else
            {
                t.TeleportTo(end);
                ShiftQueuedMoves(t, start, grid);
            }
            return moved;
        }
    }
}
