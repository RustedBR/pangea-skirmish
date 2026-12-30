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
        /// <summary>O mesmo para um corpo que ainda vai estar em <paramref name="at"/> (planejamento).</summary>
        public bool InZone(Vector2Int at, int fp, SpellEffect kind)
        {
            foreach (var z in Zones) if (z.Kind == kind) foreach (var c in z.Cells) if (GridManager.FootprintsOverlap(at, fp, c, 1)) return true;
            return false;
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
            var col = ZoneColor(z.Kind);
            if (Application.isPlaying && FireZone.Attach(z, grid)) col.a *= 0.30f;   // lava e vapor têm desenho próprio: o losango só marca as células
            foreach (var c in z.Cells)
            {
                if (!grid.IsAnchorInBounds(c, 1)) continue;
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

        /// <summary>O mapa cresceu ou foi aparado e as células já andaram (MapExpansion): o desenho no chão anda junto.</summary>
        public void ShiftVisuals(Vector2Int off, GridManager grid)
        {
            if (grid == null) return;
            foreach (var z in Zones)
                for (int i = z.Visuals.Count - 1; i >= 0; i--)
                {
                    var g = z.Visuals[i];
                    if (g == null) { z.Visuals.RemoveAt(i); continue; }
                    if (g.TryGetComponent(out FireZone fire)) { fire.Shift(off); continue; }
                    if (!g.TryGetComponent(out GridAnchored mark)) continue;
                    var c = mark.Cell + off;
                    if (c.x >= 0 && c.y >= 0 && c.x < grid.width && c.y < grid.height) { GridAnchored.Attach(g, c, 1); continue; }
                    if (Application.isPlaying) Object.Destroy(g); else Object.DestroyImmediate(g);
                    z.Visuals.RemoveAt(i);
                }
        }

        public void Remove(SpellZone z)
        {
            foreach (var g in z.Visuals) if (g != null) { if (Application.isPlaying) Object.Destroy(g); else Object.DestroyImmediate(g); }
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
    public static partial class SpellResolver
    {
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
                     .Replace("{gust}", s.effect == SpellEffect.Push ? GustText(u, s) : "")
                     .Replace("{mult}", s.multiplier.ToString("0.#"))
                     .Replace("{crit}", Mathf.RoundToInt(s.critBonus * 100).ToString())
                     .Replace("{wall}", (Mathf.Max(1, s.area) * AttributeStats.DefaultFootprint).ToString())
                     .Replace("{drain}", u != null ? Mathf.Max(0, s.Amount(u.stats.INT)).ToString() : "?")
                     .Replace("{pieces}", u != null ? WallPieces(u, s).ToString() : "3 a 15")
                     .Replace("{wallh}", u != null ? WallHeight(u).ToString() : "8–10")
                     .Replace("{wallhp}", u != null ? WallHp(u, s).ToString() : "?")
                     .Replace("{wallcrush}", u != null ? WallCrush(u).ToString() : "?")
                     .Replace("{skin}", Mathf.Max(1, T.ticksPerRound).ToString())
                     .Replace("{skinEx}", Mathf.RoundToInt(new AttributeStats { VIT = 5f }.PhysicalDefense * Mathf.Max(1f, s.multiplier)).ToString());
            return txt;
        }
        private static string GustText(Unit u, SpellDef s)
        {
            string n = u != null ? PushTilesFor(s, u.stats.INT).ToString() : "2, 4 ou 6";
            return s.BoostLevel(SpellBoosts.Pull) > 0 ? $"puxa o alvo {n} casas, até encostar em você" : $"empurra {n} casas para longe";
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
        public static int Reach(Unit u, SpellDef s) => Reach(u, s, s.effect == SpellEffect.Leap ? u.EffectiveMoveStep : 0);
        /// <summary>O mesmo com a andada que a unidade vai ter na hora (só o Salto a lê): no plano, a Pressa da fila já conta.</summary>
        public static int Reach(Unit u, SpellDef s, int moveStep)
        {
            if (s.effect == SpellEffect.Leap) return Mathf.Max(1, Mathf.RoundToInt(moveStep * s.multiplier));
            if (s.range <= 0) return s.range;
            var T = Tuning.Get();
            var w = WeaponCatalog.Get(u.weaponId);
            // 2026-11-29: alcance = 6 (base 1 × spellRangeMult 6) + INT×1.
            int r = Mathf.RoundToInt(s.range * T.spellRangeMult + u.stats.INT * T.spellRangePerINT)
                  + (w != null ? w.spellRangeBonus : 0) + s.rangeCells;
            return u.IsDulled ? Mathf.Max(1, r - T.dullRangePenalty) : Mathf.Max(1, r);
        }

        /// <summary>Limite de dano que interrompe a conjuração Elemental (GDD-019 §1).</summary>
        public static int InterruptThreshold(Unit u) =>
            Mathf.Max(1, Mathf.CeilToInt(u.stats.MaxHP * Tuning.Get().spellInterruptHpFraction));

        public static List<string> Resolve(Unit caster, PlannedSpell ps, List<Unit> all, GridManager grid, SpellField field)
        {
            _spiked.Clear(); var log = Cast(caster, ps, all, grid, field); log.AddRange(LandSpikes()); return log;
        }

        private static List<string> Cast(Unit caster, PlannedSpell ps, List<Unit> all, GridManager grid, SpellField field)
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
            if (s.range > 0 && s.effect != SpellEffect.Teleport && s.effect != SpellEffect.Leap && s.effect != SpellEffect.Barrier && ps.TargetUnit != caster && !Homes(caster, ps) && !NoDodge)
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
            // Curva (magia física preparada): a magia segue a unidade mirada e contorna obstáculos.
            bool curved = Homes(caster, ps);
            if (curved)
            {
                if (ps.TargetUnit != null && !ps.TargetUnit.IsDead) ps.TargetTile = ps.TargetUnit.anchor;
                caster.SpendCurve();
                BattleFeedback.Status(caster, "Curva!", new Color(0.55f, 0.85f, 1f));
            }
            int fp = caster.stats.Footprint;
            var center = AimCenter(caster, ps);
            // Rastro de fogo (incremento da Explosão, 2026-12-01): lava no centro por 1 round. No centro da explosão, não na âncora do alvo.
            if (s.id == "Explosion" && s.BoostLevel(SpellBoost.Element) > 0 && field != null)
            {
                var z = new SpellZone { Kind = SpellEffect.ZoneLava, TicksLeft = Mathf.Max(1, Tuning.Get().ticksPerRound), TickDamage = 1, Caster = caster, Name = "Rastro de fogo" };
                z.Cells.Add(center);
                field.Add(z, grid);
                log.Add($"{head}: deixa um rastro de fogo");
            }
            float potInt = caster.stats.INT;                 // limiares por INT (ex.: Rajada empurra +1 com INT ≥ 8)
            int amount = AmountFor(caster, ps);   // + bônus de mira livre (tile, sem trava)
            int radius = AreaRadius(s);
            // Quem a magia pega, com quantos tiles e em que patamar, sai ANTES de os blocos caírem (2026-12-27): a Explosão derrubava a crista, tirava da
            // área quem estava no alto e dava "sem alvo". O simulador já conta assim.
            var targets = HostileTargets(caster, ps, all, center);
            var tilesOf = targets.ConvertAll(u => s.area > 0 ? TilesInArea(u, center, radius) : u.stats.Footprint * u.stats.Footprint); var levelsOf = targets.ConvertAll(u => HighGround.Levels(caster, u));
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
                    int react = SightRule.ReactionsOf(s), cells = SightRule.ShareOf(s); caster.remainingReactions += SightRule.Gain(caster.foresightReactions, react); caster.foresightReactions = Mathf.Max(caster.foresightReactions, react);
                    foreach (var ally in all)
                    {
                        if (ally == null || ally == caster || ally.IsDead || !ally.IsSameSide(caster) || !SightRule.Reaches(caster.anchor, caster.stats.Footprint, ally.anchor, ally.stats.Footprint, cells)) continue;
                        ally.foresightRounds = Mathf.Max(ally.foresightRounds, DurationRounds(s)); ally.foresightPlans = Mathf.Max(ally.foresightPlans, Mathf.Max(1, s.durationRounds)); ally.freshBuffs |= Unit.RoundBuff.Sight;
                        BattleFeedback.Status(ally, "Visão arcana", new Color(0.78f, 0.62f, 1f)); log.Add($"{ally.unitName} também vê: Visão compartilhada de {caster.unitName}");
                    }
                    if (react > 0) log.Add($"{caster.unitName}: Premonição, +{react} reação por round enquanto a visão durar");
                    BattleFeedback.Status(caster, "Visão arcana", new Color(0.78f, 0.62f, 1f));
                    log.Add($"{head}: vê as filas inimigas +2 ações à frente e o planejamento por {DurationText(s)}");
                    return log;

                case SpellEffect.Teleport:
                {
                    var land = WindLanding(caster, ps, all, grid);
                    if (!land.HasValue) { log.Add($"{head}: <color=#6f6a5e>sem espaço para reaparecer</color>"); return log; }   // sem salto não há Pressa nem Onda
                    caster.TeleportTo(land.Value); log.Add($"{head}: some e cai do céu, sem ataque de oportunidade");
                    int haste = WindRule.HasteOf(s), wave = WindRule.WaveOf(s);
                    if (haste > 0)
                    {   // duas não somam: vale a maior, e o tempo recomeça. O round em que entra não conta: 1 = até o fim do próximo
                        caster.hasteStep = Mathf.Max(caster.hasteRounds > 0 ? caster.hasteStep : 0, haste); caster.hasteRounds = 1; caster.freshBuffs |= Unit.RoundBuff.Haste;
                        log.Add($"  ↳ Pressa: +{caster.hasteStep} casas por andada até o fim do próximo round");
                    }
                    int swept = wave > 0 ? Wave(caster, wave, all, grid, field) : 0; if (swept > 0) log.Add($"  ↳ a onda empurra {swept} inimigo(s)");
                    return log;
                }

                case SpellEffect.Heal:
                {
                    int healed = 0; HealArea(caster, ps, out var healAt, out int healSize);
                    foreach (var u in all)
                    {
                        if (!Heals(caster, u, ps)) continue;
                        int before = u.currentHP;
                        u.currentHP = Mathf.Min(u.stats.MaxHP, u.currentHP + HealShare(amount, u.anchor, u.stats.Footprint, healAt, healSize));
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
                    log.AddRange(LavaLanding(z, all));
                    return log;
                }

                case SpellEffect.Barrier:
                {
                    ResolveWall(caster, ps, s, all, grid, field, head, log);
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
            if (targets.Count == 0 && onObject) return log;   // a área já feriu o objeto
            if (targets.Count == 0)
            {
                // 2026-12-01 (log do feedback #71): "sem alvo" não dizia por quê. Mirar longe vale (a magia sai no ponto
                // mais perto), mas quem não está lá na hora não leva nada e a Mana já foi.
                string why = "sem alvo";
                if (ps.TargetUnit != null && !ps.TargetUnit.IsDead)
                {
                    int gapT = GridManager.FootprintGap(caster.anchor, fp, ps.TargetUnit.anchor, ps.TargetUnit.stats.Footprint), reachT = ReachTo(caster, s, ps.TargetUnit);
                    if (gapT > reachT) why = $"{ps.TargetUnit.unitName} estava fora do alcance ({gapT} > {reachT}): a magia caiu num ponto vazio";
                }
                // 2026-12-04 (Teleguiado para magias): cair num ponto vazio é erro. Guarda o ponto para o re-lançamento de graça.
                // 2026-12-27 (Marcus: "Teleguiado com magias não está funcionando"): a magia travada num alvo já gastou a carga lá em cima, e com uma
                // carga só este erro não contava. O ponto é onde a magia CAIU, não onde o alvo está: dali vale o alcance DEX+INT.
                if ((curved || caster.curveReady) && s.range > 0 && s.effect != SpellEffect.Leap && s.effect != SpellEffect.Teleport)
                {
                    caster.teleguiadoOrigin = curved ? center : ps.TargetTile;
                    if (!curved && !NoDodge) caster.SpendCurve();   // o erro gasta o Teleguiado: sem isso a flag vazava para a próxima magia. O re-lançamento não gasta Eco, como o re-tiro
                    if (!NoDodge) why += caster.CanReact(ReactionKind.HitAgain) ? " — pode refazer (Teleguiado)" : " — sem reação para refazer (Teleguiado)";
                }
                log.Add($"{head}: <color=#6f6a5e>{why}</color>");
                return log;
            }

            // Projétil: prop alto no caminho segura (2026-12-19); Muralha absorve; Tempestade de areia faz errar.
            if (!curved && !NoDodge && s.area == 0 && targets.Count == 1 && targets[0] != caster
                && ShotLine.Blocked(caster.Grid, caster.anchor, caster.stats.Footprint, targets[0].anchor, targets[0].stats.Footprint) is Vector2Int stopAt)
            {
                BattleFeedback.Absorbed(targets[0], "algo no caminho segurou a magia");
                log.Add($"{head}: <color=#6f6a5e>parou no que estava no caminho</color>");
                if (s.effect == SpellEffect.Damage && caster.Grid != null) { var hr = caster.Grid.Hit(stopAt, amount, s.elements); if (hr.Hit) log.Add(GridManager.Describe(hr, caster.unitName)); }
                return log;
            }
            if (!curved && !NoDodge && s.area == 0 && field != null && targets.Count == 1)
            {
                var t = targets[0];
                if (field.SandstormOnLine(caster.anchor, t.anchor) && BattleRng.Roll10000() < SandstormMiss)
                { ActionFx.SandMiss(caster, t, field); BattleFeedback.Miss(t); log.Add($"{head}: <color=#6f6a5e>perdeu-se na tempestade de areia</color>"); return log; }
            }

            var after = new List<string>();   // os empurrões da Rajada: entram no histórico depois da linha do dano
            bool slipped = false;   // alguém já esquivou desta magia: a carga do Teleguiado sai uma vez só
            for (int k = 0; k < targets.Count; k++)
            {
                var t = targets[k];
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
                int tiles = tilesOf[k];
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
                    if ((curved || slipped || caster.curveReady) && s.range > 0 && s.effect != SpellEffect.Leap && s.effect != SpellEffect.Teleport)
                    {
                        caster.teleguiadoOrigin = t.anchor;   // "curved" já gastou a flag; ainda vale como erro do Teleguiado
                        if (!curved && !slipped && !NoDodge) caster.SpendCurve();   // sem alvo travado, a esquiva também gasta (2026-12-27): a próxima saía teleguiada sem preparo
                        slipped = true;
                    }
                    continue;
                }
                float pierce = SpellCatalog.ArmorPierce(s);
                int def = Mathf.RoundToInt(t.stats.MagicDefense * (1f - pierce));
                // 2026-12-01 (feedbacks: "magias elementais fracas"): a área de 3×3 contra um corpo de 81 a 144 células
                // dava no máximo 11% (Média) e 6% (Grande) do dano. Agora o "inteiro" de uma área é o menor entre o
                // corpo e a própria área: a área toda dentro do corpo = dano cheio; pegar só a ponta continua dando menos.
                int whole = s.area > 0 ? Mathf.Max(1, Mathf.Min(full, (2 * radius + 1) * (2 * radius + 1))) : full;
                int raw = Mathf.RoundToInt(amount * Mathf.Min(left, whole) / (float)whole);
                if (s.range > 0) raw = HighGround.Damage(raw, levelsOf[k]);   // terreno alto (2026-12-27): +1 por patamar em cima do alvo, −1 embaixo
                int dmg = Mathf.Max(Tuning.Get().minDamageFloor, raw - def), shard = (dmg + 1) / 2;   // Estilhaços: metade, para cima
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
                foreach (var o in ShardNeighbours(caster, s, t, all))
                {   // Estilhaços (2026-12-26): as lascas saltam para quem está colado; o passo só é cortado no alvo
                    int got = o.magicShieldRounds > 0 && o.magicBarrier > 0 ? o.AbsorbMagBarrier(shard) : shard; if (got > 0) { o.TakeDamage(got); o.magicDamageTaken += got; }
                    BattleFeedback.Status(o, $"Estilhaço −{got}", new Color(0.72f, 0.62f, 0.48f)); extra += $" · estilhaço em {o.unitName}: {got}";
                }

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
                    if (any) { extra += " · movimento cancelado"; if (t.Model3D != null) t.Model3D.PinFeet(); BattleFeedback.Status(t, "Movimento cancelado", new Color(0.80f, 0.70f, 0.55f)); }
                }
                if (s.effect == SpellEffect.Push) Gust(caster, s, t, all, grid, after);   // mesmo com o alvo morto: o Furacão segue
                else if (!t.IsDead && s.pushTiles > 0)
                {
                    int pushN = PushTilesFor(s, potInt);
                    var from = s.area > 0 ? center - new Vector2Int(t.stats.Footprint / 2, t.stats.Footprint / 2) : caster.anchor;
                    int moved = Push(t, from, pushN, all, grid, field, caster);
                    if (moved > 0) { extra += $" · empurrado {moved}"; BattleFeedback.Status(t, "Empurrado", new Color(0.86f, 0.95f, 0.98f)); }
                }
                string tileTag = left < full ? $" ({left}/{full} tiles{(dodged > 0 ? $", −{dodged} esquiva" : "")})" : "";
                log.Add($"{head} -> {t.unitName}: {dmg}{tileTag}{extra}  ({hp})");
            }
            log.AddRange(after);
            return log;
        }

        /// <summary>
        /// Magma ao cair (2026-12-30, Marcus: "Magma não está dando dano quando cai no chão, somente quando passam em cima"): quem já está
        /// embaixo leva o dano de uma ação na hora, menos quem conjurou, como a lava a cada ação depois. Antes só os ticks feriam, e a magia
        /// que saía no fim da fila (round em cascata) não contava tick nenhum naquele round: no seguinte o alvo já tinha saído.
        /// </summary>
        public static List<string> LavaLanding(SpellZone z, List<Unit> all)
        {
            var log = new List<string>();
            if (z == null || z.Kind != SpellEffect.ZoneLava || z.TickDamage <= 0 || all == null) return log;
            foreach (var u in all)
            {
                if (u == null || u.IsDead || u == z.Caster || !z.Touches(u)) continue;
                u.TakeDamage(z.TickDamage);
                BattleFeedback.Status(u, "Lava!", new Color(1f, 0.45f, 0.12f));
                log.Add($"  ↳ 🌋 {u.unitName} pego pela lava: {z.TickDamage}  ({(u.IsDead ? "MORTO" : u.currentHP + "/" + u.stats.MaxHP + " HP")})");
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

        /// <summary>
        /// Centro da magia (2026-11-14). Alvo travado numa unidade: o centro DELA, onde estiver
        /// (o tamanho é o do alvo, não o de quem conjura). Mirada num tile: o tile + metade de quem conjura.
        /// </summary>
        /// <summary>Muralha na prévia: os blocos que sobem; no empurrão, onde a parede para; na explosão, a parede e 1 célula em volta.</summary>
        public static List<Vector2Int> WallCells(Unit caster, PlannedSpell ps)
        {
            if (!WallPlan.Reuses(ps.WallAct)) return CellsOfPieces(WallPlan.PiecesOf(ps.WallAct, ps.Pieces, WallTarget(caster, ps)));
            var grid = caster != null ? caster.Grid : null; var at = CellsAt(WallsOf(grid, ps.WallId)); if (at.Count == 0) return new List<Vector2Int>();
            if (ps.WallAct == (int)WallAct.Push) { var dir = WallPlan.Dir(ps.WallDir); int n = WallPlan.Slide(at, dir, (p, q) => grid.CanShiftWall(p, q, ps.WallId)); return CellsOfPieces(at.ConvertAll(p => p + dir * n)); }
            var seen = new HashSet<Vector2Int>(); var l = new List<Vector2Int>();
            foreach (var p in at) for (int dx = -1; dx <= WallSize; dx++) for (int dy = -1; dy <= WallSize; dy++) { var c = p + new Vector2Int(dx, dy); if (seen.Add(c)) l.Add(c); }
            return l;
        }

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
        public static Vector2Int ClampToReach(Unit caster, SpellDef s, Vector2Int c) => caster == null || s == null ? c : ClampFrom(caster, s, caster.anchor, c);
        /// <summary>O mesmo, de onde o corpo vai estar (planejamento). Cada ponto do caminho é medido com a altura dele.</summary>
        public static Vector2Int ClampFrom(Unit u, SpellDef s, Vector2Int from, Vector2Int c) =>
            s.range <= 0 ? c : HighGround.ClampAim(UsesHeight(s) ? u.Grid : null, from, u.stats.Footprint, Reach(u, s), true, c);

        // ---- terreno alto (2026-12-27): a magia mirada à distância é tiro
        /// <summary>O alcance desta magia conta a altura? As miradas à distância, sim; em si, Muralha, Dash e Passo do vento, não.</summary>
        public static bool UsesHeight(SpellDef s) => s != null && s.range > 0 && s.effect != SpellEffect.Barrier && s.effect != SpellEffect.Teleport && s.effect != SpellEffect.Leap;
        /// <summary>Alcance até um corpo de tamanho <paramref name="fp"/> em <paramref name="at"/>: os pés dos dois.</summary>
        public static int ReachTo(Unit u, SpellDef s, Vector2Int from, Vector2Int at, int fp) =>
            UsesHeight(s) ? HighGround.Range(Reach(u, s), true, HighGround.Levels(u.Grid, from, u.stats.Footprint, at, fp)) : Reach(u, s);
        public static int ReachTo(Unit u, SpellDef s, Unit t) => ReachTo(u, s, u.anchor, t.anchor, t.stats.Footprint);
        /// <summary>Alcance de uma mira em célula: chão, ou Muralha, crista e objeto do pé ao topo.</summary>
        public static int AimReachTo(Unit u, SpellDef s, Vector2Int from, Vector2Int cell) =>
            UsesHeight(s) ? HighGround.Range(Reach(u, s), true, HighGround.AimLevels(u.Grid, from, u.stats.Footprint, cell)) : Reach(u, s);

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
                <= ReachTo(caster, ps.Def, ps.TargetUnit);

        /// <summary>Esta magia sai teleguiada? (Teleguiado pronto e magia mirada numa unidade ou no chão: segue o alvo e contorna obstáculos. No chão desde 2026-12-27, Marcus. Mirada num objeto, não: ela vai bater nele)</summary>
        public static bool Homes(Unit caster, PlannedSpell ps)
        {
            var s = ps.Def;
            if (caster == null || !caster.curveReady || NoDodge || !Follows(s)) return false;   // o re-lançamento de graça não é outro tiro teleguiado
            return (ps.TargetUnit != null && !ps.TargetUnit.IsDead) || !ObjectAim(caster, ps, out _, out _);
        }

        /// <summary>O Teleguiado conduz esta magia? As de dano, empurrão e corte de passo, à distância.</summary>
        public static bool Follows(SpellDef s) => s != null && s.range > 0 &&
            (s.effect == SpellEffect.Damage || s.effect == SpellEffect.Push || s.effect == SpellEffect.CancelMove);

        /// <summary>
        /// Quem a mira trava quando o clique cai no chão embaixo de alguém. Dois corpos colados cobrem o mesmo quadrado: a magia que fere prefere o
        /// inimigo e a cura prefere o aliado (2026-12-27). Antes valia o primeiro da lista, e a magia de dano travava no aliado e se perdia.
        /// </summary>
        public static Unit UnderAim(SpellDef s, Unit caster, IEnumerable<Unit> all, Vector2Int tile, int fp)
        {
            Unit first = null;
            bool hurts = Follows(s) || (s != null && s.effect == SpellEffect.DrainMana), heals = s != null && s.effect == SpellEffect.Heal;
            foreach (var u in all)
            {
                if (u == null || u.IsDead || u == caster || !GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, tile, fp)) continue;
                if (hurts ? u.IsHostileTo(caster) : !heals || !u.IsHostileTo(caster)) return u;
                if (first == null) first = u;
            }
            return first;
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
            if (NoDodge) return null;   // o re-lançamento do Teleguiado volta do ponto do erro: a cobertura não conta
            if (ObjectAim(caster, ps, out _, out var held)) return held;
            bool onUnit = ps.TargetUnit != null && !ps.TargetUnit.IsDead;
            return ShotLine.Blocked(grid, caster.anchor, caster.stats.Footprint, onUnit ? ps.TargetUnit.anchor : ps.TargetTile, onUnit ? ps.TargetUnit.stats.Footprint : 1, tile: !onUnit);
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
            if (caster != null && caster.Grid != null && d != null && d.range > 0 && d.effect != SpellEffect.Teleport && d.effect != SpellEffect.Leap && d.effect != SpellEffect.Barrier && ps.TargetUnit != caster && !Homes(caster, ps))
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
            if (s.effect == SpellEffect.Barrier) return WallCells(caster, ps);
            if (s.effect == SpellEffect.Heal && caster != null && !targetAnchor.HasValue) { HealArea(caster, ps, out var from, out int side); return GridManager.FootprintCellsOf(from, side); }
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

        /// <summary>
        /// Onde a cura pega (2026-12-26): o corpo mirado e a Área em volta DELE; no chão, o lugar de um corpo e a Área em volta. Antes ela saía do centro
        /// do corpo, e 3×3 casas nunca passavam de um corpo de 4×4: quem estava encostado, até quem conjura, ficava sem cura.
        /// </summary>
        public static void HealArea(Unit caster, PlannedSpell ps, out Vector2Int at, out int size)
        {
            int r = AreaRadius(ps.Def); var out_ = new Vector2Int(r, r); var t = ps.TargetUnit;
            if (t != null && !t.IsDead)
            {
                if (t == caster || LockedInReach(caster, ps)) { at = t.anchor - out_; size = t.stats.Footprint + 2 * r; return; }
                at = AimCenter(caster, ps) - out_; size = 2 * r + 1; return;   // fugiu do alcance: cai no ponto mais perto
            }
            at = ps.TargetTile - out_; size = caster.stats.Footprint + 2 * r;
        }

        /// <summary>
        /// Cura por sub-tiles (2026-12-26, Marcus: "distribuída por sub-tiles, assim como as magias de dano e golpes físicos"): <paramref name="amount"/> é a do
        /// corpo inteiro; cada um recebe pela parte das células dele que a área cobre, com a mesma conta do dano em área. Quem é tocado recebe ao menos 1.
        /// </summary>
        public static int HealShare(int amount, Vector2Int body, int fp, Vector2Int at, int size)
        {
            int w = Mathf.Min(body.x + fp, at.x + size) - Mathf.Max(body.x, at.x), h = Mathf.Min(body.y + fp, at.y + size) - Mathf.Max(body.y, at.y); if (w <= 0 || h <= 0 || amount <= 0) return 0;
            int whole = Mathf.Max(1, Mathf.Min(fp * fp, size * size)); return Mathf.Max(1, Mathf.RoundToInt(amount * Mathf.Min(w * h, whole) / (float)whole));
        }

        /// <summary>A cura alcança esta unidade? A regra e o desenho (as fitas do Bálsamo) usam a mesma conta.</summary>
        public static bool Heals(Unit caster, Unit u, PlannedSpell ps)
        {
            if (u == null || u.IsDead || u.IsHostileTo(caster)) return false;
            HealArea(caster, ps, out var at, out int size); return GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, at, size);
        }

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

        /// <summary>Rajada, em casas (2026-12-27): até 7 de INT, de 8 a 15, 16 ou mais; e quanto soma cada nível de Vento forte. Não são as do Dash, do Interpor e do Bloqueio.</summary>
        public const int GustWeak = 2, GustMedium = 4, GustStrong = 6, GustMore = 2;

        /// <summary>Força do empurrão de uma magia, dada a INT de quem conjura. Só a Rajada escala; as demais usam o pushTiles delas. Jogo, simulador e prévia usam esta mesma regra.</summary>
        public static int PushTilesFor(SpellDef s, float casterInt)
        {
            if (s.effect != SpellEffect.Push) return s.pushTiles;
            return (casterInt >= 16f ? GustStrong : casterInt >= 8f ? GustMedium : GustWeak) + GustMore * s.BoostLevel(SpellBoosts.StrongWind);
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
            public List<Vector2Int> Path;   // casas do caminho; null = reta
            /// <summary>A dor, no contato. Hurt = batida da Rajada mais os espinhos da Muralha; StruckHurt são só as casas que faltavam, e é o que Struck também leva.</summary>
            public int Hurt, StruckHurt; public Unit Struck;
        }

        public static readonly List<PushOrder> PendingPushes = new List<PushOrder>();
        /// <summary>Onde a unidade vai estar quando os empurrões já decididos acabarem: quem é empurrado depois já a vê no lugar novo, como no simulador.</summary>
        private static Vector2Int Where(Unit u) { for (int i = PendingPushes.Count - 1; i >= 0; i--) if (PendingPushes[i].Unit == u) return PendingPushes[i].To; return u.anchor; }

        /// <summary>Empurra 'victim' para longe de 'from' (bloqueio, golpe). Usa o mesmo empurrão das magias.</summary>
        public static int PushAway(Unit victim, Unit from, int cells, Unit pusher, List<Unit> all, GridManager grid, SpellField field)
        {
            if (victim == null || from == null) return 0;
            var dir = new Vector2Int(System.Math.Sign(victim.anchor.x - from.anchor.x), System.Math.Sign(victim.anchor.y - from.anchor.y));
            int moved = Shove(victim, dir, cells, pusher, all, grid, field); LandSpikes(); return moved;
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

        /// <summary>Esquece o que uma magia cortada no meio deixou pendente (a execução desta máquina foi cancelada: ressincronia).</summary>
        public static void DropPending()
        {
            PendingPushes.Clear(); _spiked.Clear();
            DeferPushes = false; NoDodge = false; DashHit = null; PendingImpact = null;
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

        /// <summary>A Maré mental vai tirar Mana de alguém? Só consulta, para o desenho não prometer a volta da Mana quando a magia cai no vazio.</summary>
        public static bool WouldDrain(Unit caster, PlannedSpell ps, IEnumerable<Unit> all)
        {
            if (caster == null || StopCell(caster, ps, caster.Grid).HasValue) return false;
            foreach (var t in HostileTargets(caster, ps, new List<Unit>(all))) if (t.currentMana > 0) return true; return false;
        }

        /// <summary>Tempestade de areia: chance de errar (em 10.000) de tudo que a cruza, flecha ou magia de alvo único (2026-12-26, Marcus: 50% para tudo).</summary>
        public const int SandstormMiss = 5000;

        /// <summary>Estilhaços: os inimigos encostados no alvo (a até 1 célula), na ordem da lista. Regra, prévia e desenho usam esta.</summary>
        public static List<Unit> ShardNeighbours(Unit caster, SpellDef s, Unit target, IEnumerable<Unit> all)
        {
            var l = new List<Unit>(); if (caster == null || target == null || s == null || s.id != "StoneShard" || s.BoostLevel(SpellBoost.Element) <= 0) return l;
            foreach (var o in all) if (o != null && o != target && o != caster && !o.IsDead && o.IsHostileTo(caster) && GridManager.FootprintGap(target.anchor, target.stats.Footprint, o.anchor, o.stats.Footprint) <= 1) l.Add(o);
            return l;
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

        /// <summary>Onde o Passo do vento cai agora (null = não há lugar). A regra, o desenho e a câmera perguntam aqui.</summary>
        public static Vector2Int? WindLanding(Unit caster, PlannedSpell ps, List<Unit> all, GridManager grid)
        {
            int fp = caster.stats.Footprint;
            return WindRule.Landing(caster.anchor, ps.TargetTile, Reach(caster, ps.Def), a => (grid == null || grid.LandFits(a, fp)) && Vacant(caster, a, all), a => grid != null && grid.OnTop(a, fp));
        }

        /// <summary>Onda (incremento do Passo do vento): a queda empurra, sem dano, todo inimigo encostado, para longe de quem caiu. Devolve quantos saíram do lugar.</summary>
        private static int Wave(Unit caster, int cells, List<Unit> all, GridManager grid, SpellField field)
        {
            int fp = caster.stats.Footprint, n = 0;
            var near = all.FindAll(t => t != null && !t.IsDead && t.IsHostileTo(caster) && GridManager.FootprintGap(caster.anchor, fp, t.anchor, t.stats.Footprint) <= 1);
            near.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            foreach (var t in near) if (Shove(t, WindRule.Away(caster.anchor, fp, t.anchor, t.stats.Footprint), cells, null, all, grid, field) > 0) n++;   // sem empurrador: quem caiu não avança em cada um
            return n;
        }

        /// <summary>
        /// Depois de um empurrão (ou de ser tirado de uma Muralha), as andadas que já estavam na fila continuam valendo
        /// a partir do novo lugar: cada Dest anda o mesmo deslocamento. Passo que não cabe (fora do mapa, parede,
        /// degrau alto) fica no último ponto bom, e a unidade apenas não anda esse trecho.
        /// Dash e Passo do vento miram um ponto fixo (2026-12-27): dali em diante a fila parte de onde eles caem e não se desloca, contando o que sai neste
        /// mesmo tick e já deixou a fila. Antes a andada depois do salto era desviada, ou virava "volte para onde você estava".
        /// </summary>
        public static void ShiftQueuedMoves(Unit u, Vector2Int oldAnchor, GridManager grid)
        {
            var delta = u.anchor - oldAnchor;
            if (delta == Vector2Int.zero || u.queue == null || u.pendingLeapThisTick) return;
            var prev = u.anchor;
            // A andada que sai NESTE tick já foi tirada da fila (RoundManager, "a fila já não inclui este tick"): ela anda o mesmo
            // deslocamento, e as da fila seguem a partir do destino dela.
            if (u.pendingMoveThisTick && !u.moveCancelledThisTick)
            {
                var pd = u.pendingMoveDest + delta;
                bool pok = grid == null || (grid.Stands(pd, u.stats.Footprint) && (pd == prev || grid.GetMoveRoute(prev, pd, u.stats.Footprint) != null));
                u.pendingMoveDest = pok ? pd : prev;
                prev = u.pendingMoveDest;
            }
            foreach (var q in u.queue)
            {
                if (q.Type == ActionType.Spell && Unit.SpellMoveDest(q.Spell).HasValue) break;
                if (q.Type != ActionType.Move) continue;
                var nd = q.Dest + delta;
                // Recalcula a rota a partir do lugar novo: obstáculo, parede ou altura no meio a invalidam.
                bool ok = grid == null || (grid.Stands(nd, u.stats.Footprint) && (nd == prev || grid.GetMoveRoute(prev, nd, u.stats.Footprint) != null));
                q.Dest = ok ? nd : prev;
                prev = q.Dest;
            }
        }

        // ---------------------------------------------------------------- Rajada (contas na PushRule)

        /// <summary>Joga (ou puxa) o alvo; com Furacão, também quem está atrás dele na linha do vento. O dano da magia é só do alvo.</summary>
        private static void Gust(Unit caster, SpellDef s, Unit t, List<Unit> all, GridManager grid, List<string> log)
        {
            var who = new List<Unit>(); foreach (var u in all) if (u != null && !u.IsDead) who.Add(u);
            var bodies = who.ConvertAll(u => new PushBody { At = Where(u), Fp = u.stats.Footprint, Foe = u.IsHostileTo(caster), Id = UnitRegistry.GetId(u) });
            int cells = PushTilesFor(s, caster.stats.INT), fp = t.stats.Footprint; bool pull = s.BoostLevel(SpellBoosts.Pull) > 0; var at = Where(t);
            var hit = PushRule.Line(bodies, who.IndexOf(caster), caster.anchor, caster.stats.Footprint, who.IndexOf(t), at, fp, cells, pull, s.BoostLevel(SpellBoosts.Hurricane) > 0,
                                    i => ShotLine.Blocked(grid, at, fp, bodies[i].At, bodies[i].Fp).HasValue);
            Blow(caster, who, bodies, hit, cells, pull, grid, log);
        }

        /// <summary>Joga estes corpos com batida. Primeiro todos andam, depois todas as batidas. Com DeferPushes só agenda: o RoundManager anima e chama <see cref="Land"/> no contato.</summary>
        private static void Blow(Unit caster, List<Unit> who, List<PushBody> bodies, List<int> hit, int cells, bool pull, GridManager grid, List<string> log)
        {
            var orders = new List<PushOrder>();
            foreach (var m in PushRule.Blow(bodies, who.IndexOf(caster), caster.anchor, caster.stats.Footprint, hit, cells, pull, (start, a, b, n) => grid == null ? PushStep.Free : grid.PushStepAt(start, a, b, n)))
            {
                var u = who[m.Who]; int spikes = grid != null && grid.WallBars(m.From, m.Into, m.Fp) ? SpikesOn(u, m.To, grid) : 0;   // contra a Muralha com espinhos: soma no mesmo golpe
                if (m.Cells > 0) BattleFeedback.Status(u, pull ? "Puxado" : "Empurrado", new Color(0.86f, 0.95f, 0.98f));
                string moved = m.Cells > 0 ? $"{(pull ? "puxado" : "empurrado")} {m.Cells} casa(s)" : "", into = m.Crash <= 0 ? "" : $"bate contra {(m.Struck >= 0 ? who[m.Struck].unitName : grid != null ? grid.BumpName(m.To, m.Into, m.Fp) : "algo")} com {m.Crash} casa(s) por andar";
                if (moved + into != "") log.Add($"  ↳ {u.unitName} {moved}{(moved != "" && into != "" ? " e " : "")}{into}");
                if (m.Cells == 0 && m.Crash + spikes == 0) continue;
                orders.Add(new PushOrder { Unit = u, Pusher = caster, From = m.From, To = m.To, Dir = m.Crash > 0 ? m.Into - m.To : m.To - m.From, Path = m.Path, Hurt = m.Crash + spikes, Struck = m.Struck >= 0 && bodies[m.Struck].Foe ? who[m.Struck] : null, StruckHurt = m.Crash });
            }
            if (DeferPushes) { PendingPushes.AddRange(orders); return; }
            foreach (var o in orders) if (o.From != o.To) { o.Unit.TeleportTo(o.To); ShiftQueuedMoves(o.Unit, o.From, grid); }
            foreach (var o in orders) log.AddRange(Land(o));
        }

        /// <summary>Espinhos de quem foi jogado na Muralha com o empurrão na hora (sem DeferPushes): doem no fim, depois de todos andarem, como na animação e no simulador.</summary>
        private static readonly List<PushOrder> _spiked = new List<PushOrder>();
        private static List<string> LandSpikes() { var log = new List<string>(); foreach (var o in _spiked) log.AddRange(Land(o)); _spiked.Clear(); return log; }

        /// <summary>A batida, no contato. Dano fixo, sem defesa nem barreira, como o esmagamento da Muralha. Aliado de quem conjurou só segura: Struck é sempre inimigo dele.</summary>
        public static List<string> Land(PushOrder o)
        {
            var log = new List<string>(); if (o.Hurt <= 0) return log; string what = o.StruckHurt > 0 ? "batida" : "espinhos";
            if (o.Hurt > o.StruckHurt && o.Unit != null && !o.Unit.IsDead) BattleFeedback.Status(o.Unit, "Espinhos", WallTint);
            void Hit(Unit u, int d) { if (u == null || u.IsDead || d <= 0) return; u.TakeDamage(d); log.Add($"  ↳ {what}: {u.unitName} −{d} ({(u.IsDead ? "MORTO" : $"{u.currentHP}/{u.stats.MaxHP} HP")})"); }
            Hit(o.Unit, o.Hurt); Hit(o.Struck, o.StruckHurt); return log;
        }

        /// <summary>Empurra t para longe de 'from' até 'tiles' células, parando em obstáculo. Devolve quantas andou.</summary>
        private static int Push(Unit t, Vector2Int from, int tiles, List<Unit> all, GridManager grid, SpellField field, Unit pusher = null)
        {
            var dir = new Vector2Int(System.Math.Sign(t.anchor.x - from.x), System.Math.Sign(t.anchor.y - from.y));
            return Shove(t, dir, tiles, pusher, all, grid, field);
        }

        /// <summary>
        /// O empurrão da Rajada tem conta própria (PushRule); este é o dos outros (Dash, bloqueio, Interpor, Explosão, ondas): anda até
        /// 'cells' células na direção 'dir', parando antes de obstáculo, unidade ou borda. Com DeferPushes só agenda (o RoundManager anima);
        /// senão teleporta. Encostado (empurrador a 1 célula ou menos) = o empurrador entra um pouco no alvo ao empurrar.
        /// Batida (2026-12-30, Marcus: "qualquer coisa que empurra deveria dar dano se bater num objeto"): parou antes do fim contra árvore,
        /// rocha, parede, Muralha, borda do mapa ou outro corpo = <see cref="CrashDamage"/> por casa que faltava, no contato, sem defesa,
        /// como a batida da Rajada. Inimigo de quem empurra em que ele bateu leva o mesmo; aliado só segura. Beira (só desce) não dói.
        /// </summary>
        private static int Shove(Unit t, Vector2Int dir, int cells, Unit pusher, List<Unit> all, GridManager grid, SpellField field)
        {
            if (t == null || t.IsDead || dir == Vector2Int.zero || cells <= 0) return 0;
            dir = new Vector2Int(System.Math.Sign(dir.x), System.Math.Sign(dir.y));
            var start = Where(t); int n = t.stats.Footprint, code = SqueezeRule.FitFull;
            Vector2Int end = start, cur = start; int spikes = 0; bool bumped = false; Unit struck = null;
            for (int i = 0; i < cells; i++)
            {   // respeita altura e parede como uma andada; meio corpo na beira do alto só passa, não para
                var next = cur + dir; int fit = grid == null ? SqueezeRule.FitFull : grid.PushFit(start, cur, code, next, n);
                bool vacant = Vacant(t, next, all);
                if (fit == SqueezeRule.FitNo || !vacant)
                {
                    if (grid != null && grid.WallBars(start, next, n)) spikes = SpikesOn(t, end, grid);
                    if (!vacant) { bumped = true; struck = BodyIn(t, next, pusher, all); }
                    else bumped = grid.PushStepAt(start, cur, next, n) == PushStep.Hit;   // parede, Muralha, árvore, rocha, borda; a beira não
                    break;
                }
                cur = next; code = fit; if (fit == SqueezeRule.FitFull) end = cur;
            }
            int moved = Mathf.Max(Mathf.Abs(end.x - start.x), Mathf.Abs(end.y - start.y));
            int crash = bumped ? CrashDamage(cells - moved) : 0;
            if (moved == 0 && spikes == 0 && crash == 0) return 0;
            // Jogado contra a Muralha com espinhos: fura uma vez, no contato, mesmo sem ter andado (2026-12-27: antes sangrava com o corpo ainda no lugar).
            var o = new PushOrder { Unit = t, Pusher = pusher, From = start, To = end, Dir = dir, Hurt = crash + spikes, StruckHurt = crash,
                                    Struck = crash > 0 && struck != null && pusher != null && struck.IsHostileTo(pusher) ? struck : null };
            if (DeferPushes)
            {
                o.Lunge = moved > 0 && pusher != null && GridManager.FootprintGap(pusher.anchor, pusher.stats.Footprint, start, t.stats.Footprint) <= 1;
                PendingPushes.Add(o);
                return moved;
            }
            if (moved > 0)
            {
                t.TeleportTo(end);
                ShiftQueuedMoves(t, start, grid);
            }
            if (o.Hurt > 0) _spiked.Add(o);
            return moved;
        }

        /// <summary>Batida do empurrão que não é da Rajada: <c>pushCrashDamagePerCell</c> (tuning, padrão 1) por casa que faltava andar. 0 casas = nada.</summary>
        public static int CrashDamage(int missingCells) => missingCells <= 0 ? 0 : missingCells * Mathf.Max(0, Tuning.Get().pushCrashDamagePerCell);

        /// <summary>O corpo que segura o empurrado em <paramref name="a"/>: inimigo de quem empurra primeiro, depois o de menor id (igual em toda máquina).</summary>
        private static Unit BodyIn(Unit t, Vector2Int a, Unit pusher, List<Unit> all)
        {
            Unit best = null; int fp = t.stats.Footprint;
            foreach (var o in all)
            {
                if (o == null || o == t || o.IsDead || !GridManager.FootprintsOverlap(a, fp, Where(o), o.stats.Footprint)) continue;
                bool foe = pusher != null && o.IsHostileTo(pusher), bestFoe = best != null && pusher != null && best.IsHostileTo(pusher);
                if (best == null || (foe != bestFoe ? foe : UnitRegistry.GetId(o) < UnitRegistry.GetId(best))) best = o;
            }
            return best;
        }
    }
}
