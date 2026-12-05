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
        }

        public void Clear()
        {
            foreach (var z in new List<SpellZone>(Zones)) Remove(z);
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
                     .Replace("{pieces}", u != null ? WallPieces(u).ToString() : "?")
                     .Replace("{wallh}", u != null ? WallHeight(u).ToString() : "2–4")
                     .Replace("{skin}", Mathf.Max(1, T.ticksPerRound).ToString())
                     .Replace("{skinEx}", Mathf.RoundToInt(new AttributeStats { VIT = 5f }.PhysicalDefense * Mathf.Max(1f, s.multiplier)).ToString());
            return txt;
        }

        /// <summary>Duração da magia em ticks: rounds × ticks por round (2026-11-14).</summary>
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

        /// <summary>Muralha: blocos 2×2 que o conjurador planeja (1 a cada 2 INT, mínimo 1).</summary>
        public static int WallPieces(Unit u) => Mathf.Max(1, Mathf.FloorToInt(u.stats.INT / 2f));
        /// <summary>Muralha: altura que os blocos sobem (2 a 4, cresce com INT: 3 a partir de INT 10, 4 a partir de INT 15). 2026-12-04: teto 4.</summary>
        public static int WallHeight(Unit u) => Mathf.Clamp(1 + Mathf.FloorToInt(u.stats.INT / 5f), 2, 4);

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
                        if (ally == null || ally == caster || ally.IsDead || ally.team != caster.team) continue;
                        if (GridManager.FootprintGap(caster.anchor, caster.stats.Footprint, ally.anchor, ally.stats.Footprint) > shareCells) continue;
                        ApplyPrep(caster, ally, s, $"  ↳ {ally.unitName}", log);
                    }
                return log;
            }
            switch (s.effect)
            {
                case SpellEffect.Leap:
                {
                    var dest = ps.TargetTile;
                    if (!FreeFor(caster, dest, all, grid, field))
                    {
                        // 2026-11-29: ponto ocupado → pousa no livre mais perto dele, dentro do alcance (anéis, ordem fixa).
                        int fpL = caster.stats.Footprint, reachL = Reach(caster, s); bool found = false;
                        for (int r = 1; r <= 24 && !found; r++)
                        for (int dy = -r; dy <= r && !found; dy++)
                        for (int dx = -r; dx <= r && !found; dx++)
                        {
                            if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                            var c = ps.TargetTile + new Vector2Int(dx, dy);
                            if (GridManager.FootprintGap(caster.anchor, fpL, c, fpL) > reachL || !FreeFor(caster, c, all, grid, field)) continue;
                            dest = c; found = true;
                        }
                        if (!found) { log.Add($"{head}: <color=#6f6a5e>sem espaço para pousar</color>"); return log; }
                    }
                    if (GridManager.FootprintGap(caster.anchor, caster.stats.Footprint, dest, caster.stats.Footprint) > Reach(caster, s))
                    {
                        // 2026-12-01 (log do feedback #71): a fera esquivou antes do Salto, saiu do ponto de onde ele foi
                        // planejado e o pouso ficou fora do alcance — o Salto falhava e a Mana ia embora. Agora pula o
                        // mais perto do destino que o alcance de onde ela está permite.
                        int fpC = caster.stats.Footprint, reachC = Reach(caster, s);
                        Vector2Int bestC = caster.anchor; int bestGapC = GridManager.FootprintGap(caster.anchor, fpC, dest, fpC);
                        for (int dx = -reachC - fpC; dx <= reachC + fpC; dx++)
                        for (int dy = -reachC - fpC; dy <= reachC + fpC; dy++)
                        {
                            var c = new Vector2Int(caster.anchor.x + dx, caster.anchor.y + dy);
                            if (GridManager.FootprintGap(caster.anchor, fpC, c, fpC) > reachC) continue;
                            int g = GridManager.FootprintGap(c, fpC, dest, fpC);
                            if (g >= bestGapC || !FreeFor(caster, c, all, grid, field)) continue;
                            bestGapC = g; bestC = c;
                        }
                        if (bestC == caster.anchor) { log.Add($"{head}: <color=#6f6a5e>longe demais</color>"); return log; }
                        dest = bestC;
                        log.Add($"{head}: <color=#6f6a5e>o destino ficou longe — salta até onde alcança</color>");
                    }
                    caster.TeleportTo(dest);
                    log.Add($"{head}: salta por cima de tudo, sem ataque de oportunidade");
                    LeapLanding(caster, all, grid, field, log);   // 2026-12-04 (Marcus): ao pousar, empurra e dá dano
                    if (s.BoostLevel(SpellBoost.Impact) > 0) LeapImpact(caster, all, log, s.BoostLevel(SpellBoost.Impact));
                    return log;
                }
            }

            // ---------------- Elemental ----------------
            // Rastro de fogo (incremento da Explosão, 2026-12-01): lava no centro por 1 round.
            if (s.id == "Explosion" && s.BoostLevel(SpellBoost.Element) > 0 && field != null)
            {
                var z = new SpellZone { Kind = SpellEffect.ZoneLava, TicksLeft = Mathf.Max(1, Tuning.Get().ticksPerRound), TickDamage = 1, Caster = caster, Name = "Rastro de fogo" };
                z.Cells.Add(ps.TargetTile);
                field.Add(z, grid);
                log.Add($"{head}: deixa um rastro de fogo");
            }
            // Curva (magia física preparada): a magia segue a unidade mirada e contorna obstáculos.
            bool curved = caster.curveReady && s.range > 0 && ps.TargetUnit != null && !ps.TargetUnit.IsDead
                          && (s.effect == SpellEffect.Damage || s.effect == SpellEffect.Push || s.effect == SpellEffect.CancelMove);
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

            switch (s.effect)
            {
                case SpellEffect.Foresight:
                    caster.foresightTicks = Mathf.Max(caster.foresightTicks, DurationTicks(s));
                    BattleFeedback.Status(caster, "Visão arcana", new Color(0.78f, 0.62f, 1f));
                    log.Add($"{head}: vê as filas inimigas +2 ticks à frente por {DurationText(s)}");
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
                        if (u.IsDead || u.IsHostileTo(caster) || !InArea(u, center, radius)) continue;
                        int before = u.currentHP;
                        u.currentHP = Mathf.Min(u.stats.MaxHP, u.currentHP + amount);
                        u.burningTicks = 0; u.soakedTicks = 0;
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
                    // Terreno de verdade (2026-11-29): cada bloco 2×2 sobe WallHeight acima do chão, para sempre.
                    // Células com alguém em cima ficam como estão. Ordem fixa → igual em todas as máquinas.
                    int h = WallHeight(caster), raised = 0;
                    var pieces = ps.Pieces != null && ps.Pieces.Count > 0 ? ps.Pieces : new List<Vector2Int> { ps.TargetTile };
                    int maxPieces = WallPieces(caster);
                    for (int pi = 0; pi < pieces.Count && pi < maxPieces; pi++)
                    {
                        var p = pieces[pi];
                        if (GridManager.FootprintGap(caster.anchor, fp, p, 2) > Reach(caster, s)) continue;
                        for (int dx = 0; dx < 2; dx++)
                        for (int dy = 0; dy < 2; dy++)
                        {
                            int x = p.x + dx, y = p.y + dy;
                            if (grid == null || !grid.IsAnchorInBounds(new Vector2Int(x, y), 1) || grid.IsVoid(x, y)) continue;
                            bool occupied = false;
                            foreach (var u in all)
                                if (!u.IsDead && GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, new Vector2Int(x, y), 1)) { occupied = true; break; }
                            if (occupied) continue;
                            grid.SetCell(x, y, grid.GetTerrainName(x, y), grid.GetHeight(x, y) + h, grid.GetObjectName(x, y));
                            raised++;
                        }
                    }
                    ActionFx.GroundFlash(grid, CellsOfPieces(pieces), new Color(0.72f, 0.58f, 0.36f), 0.8f, 0.6f);
                    log.Add($"{head}: ergue {raised} células de terreno (+{h} de altura)");
                    return log;
                }
            }

            // ---------------- Elemental com alvo: Damage / CancelMove / Push / DrainMana ----------------
            var targets = HostileTargets(caster, ps, all);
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
                    why += " — pode refazer (Teleguiado)";
                }
                log.Add($"{head}: <color=#6f6a5e>{why}</color>");
                return log;
            }

            // Projétil: Muralha no caminho absorve; Tempestade de areia faz errar 50%.
            if (!curved && s.area == 0 && field != null && targets.Count == 1)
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
                int dodged = t.dodgeReactTiles > 0 && !curved ? AttackResolver.DodgeTilesFor(t, tiles) : 0;
                t.dodgeReactTiles = 0;
                int left = tiles - dodged;
                if (left <= 0)
                {
                    BattleFeedback.Dodge(t);
                    log.Add($"{head} -> {t.unitName}: <color=#2456a8>esquivou</color> ({tiles} tiles)");
                    // 2026-12-04 (Teleguiado): esquiva de magia também é erro. O ponto do alvo que esquivou vira a origem.
                    if (caster.curveReady && s.range > 0 && s.effect != SpellEffect.Leap && s.effect != SpellEffect.Teleport)
                        caster.teleguiadoOrigin = t.anchor;
                    continue;
                }
                float pierce = SpellCatalog.ArmorPierce(s);
                int def = Mathf.RoundToInt(t.stats.MagicDefense * (1f - pierce));
                // 2026-12-01 (feedbacks: "magias elementais fracas"): a área de 3×3 contra um corpo de 81 a 144 células
                // dava no máximo 11% (Média) e 6% (Grande) do dano. Agora o "inteiro" de uma área é o menor entre o
                // corpo e a própria área: a área toda dentro do corpo = dano cheio; pegar só a ponta continua dando menos.
                int whole = s.area > 0 ? Mathf.Max(1, Mathf.Min(full, (2 * radius + 1) * (2 * radius + 1))) : full;
                int raw = Mathf.RoundToInt(amount * Mathf.Min(left, whole) / (float)whole);
                int dmg = Mathf.Max(Tuning.Get().minDamageFloor, raw - def);
                dmg = StoneSkin(t, dmg, physical: false);
                if (t.magicShieldTicks > 0 && t.magicBarrier > 0)   // Escudo mágico (2026-12-04): barreira absorve antes da vida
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
                { if (!Equipment.HasEffect(t, ItemEffect.Dry)) t.soakedTicks = Mathf.Max(t.soakedTicks, DurationTicks(s)); if (t.burningTicks > 0) { t.burningTicks = 0; extra += " · apagou o fogo"; } extra += " · Encharcado"; BattleFeedback.Status(t, "Encharcado", new Color(0.45f, 0.72f, 1f)); }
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
                    int pushN = s.pushTiles + ((s.effect == SpellEffect.Push && potInt >= 8f) ? 1 : 0);
                    var from = s.area > 0 ? center - new Vector2Int(t.stats.Footprint / 2, t.stats.Footprint / 2) : caster.anchor;
                    int moved = Push(t, from, pushN, all, grid, field);
                    if (moved > 0) { extra += $" · empurrado {moved}"; BattleFeedback.Status(t, "Empurrado", new Color(0.86f, 0.95f, 0.98f)); }
                }
                string tileTag = left < full ? $" ({left}/{full} tiles{(dodged > 0 ? $", −{dodged} esquiva" : "")})" : "";
                log.Add($"{head} -> {t.unitName}: {dmg}{tileTag}{extra}  ({hp})");
            }
            return log;
        }

        // ---------------------------------------------------------------- ticks

        /// <summary>Um tick global: Queimando, lava, timers de status e zonas. Devolve linhas do histórico.</summary>
        public static List<string> TickEffects(List<Unit> all, SpellField field)
        {
            var log = new List<string>();
            foreach (var u in all)
            {
                if (u.IsDead) continue;
                if (u.burningTicks > 0)
                {
                    u.TakeDamage(u.burningDamage);
                    AudioManager.I?.PlayNamed("sfx_burn", null, 0.7f);
                    log.Add($"🔥 {u.unitName} queima: {u.burningDamage}  ({(u.IsDead ? "MORTO" : u.currentHP + "/" + u.stats.MaxHP + " HP")})");
                    u.burningTicks--;
                }
                if (u.soakedTicks > 0) u.soakedTicks--;
                if (u.stoneSkinTicks > 0 && --u.stoneSkinTicks == 0) { u.thornsDamage = 0; u.physBarrier = 0; }
                if (u.magicShieldTicks > 0 && --u.magicShieldTicks == 0) { u.shieldAbsorb = false; u.magicBarrier = 0; }
                if (u.flowTicks > 0 && --u.flowTicks == 0) u.flowDodgeBonus = 0;
                if (u.perfectTicks > 0 && --u.perfectTicks == 0) u.perfectDodges = 0;
                if (u.foresightTicks > 0) u.foresightTicks--;
            }
            if (field == null) return log;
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
            int roundTicks = Mathf.Max(1, Tuning.Get().ticksPerRound);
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
                    log.Add($"{head}: {(echo > 0 ? $"os próximos {echo + 1} ataques à distância são teleguiados" : "o próximo ataque à distância é teleguiado")}: se errar, pode refazer o tiro sem Stamina");
                    break;
                case SpellEffect.PrepTrueAim:
                    u.trueAimCrit = Mathf.Max(0.0001f, s.critBonus);
                    log.Add($"{head}: o próximo ataque não erra (+{Mathf.RoundToInt(s.critBonus * 100)}% crítico)");
                    break;
                case SpellEffect.PrepStoneSkin:
                    // 2026-12-04 (Marcus, Escudo físico): barreira de STR+VIT que absorve dano físico antes da vida, por 2 rounds
                    // (ou até quebrar). O incremento Efeito soma tempo, como antes.
                    u.stoneSkinTicks = roundTicks * 2 + DurationTicks(s);
                    u.physBarrier = Mathf.RoundToInt((u.stats.STR + u.stats.VIT) * s.multiplier);
                    u.stoneSkinMult = s.multiplier;
                    u.thornsDamage = elem;   // Espinhos
                    BattleFeedback.Status(u, "Escudo físico", ElementInfo.Color(SpellElement.Earth));
                    log.Add($"{head}: barreira de {u.physBarrier} contra dano físico (STR+VIT), por {u.stoneSkinTicks} ticks ou até quebrar");
                    break;
                case SpellEffect.PrepMagicShield:
                    // 2026-12-04 (Marcus, Escudo mágico): barreira de VIT+WIS contra dano mágico, por 2 rounds ou até quebrar.
                    u.magicShieldTicks = roundTicks * 2 + DurationTicks(s);
                    u.magicShieldMult = s.multiplier;
                    u.magicBarrier = Mathf.RoundToInt((u.stats.VIT + u.stats.WIS) * s.multiplier);
                    u.shieldAbsorb = elem > 0;   // Absorver
                    BattleFeedback.Status(u, "Escudo mágico", ElementInfo.Color(SpellElement.Magic));
                    log.Add($"{head}: barreira de {u.magicBarrier} contra dano mágico (VIT+WIS), por {u.magicShieldTicks} ticks ou até quebrar");
                    break;
                case SpellEffect.PrepFlow:
                    // 2026-12-04 (Esquiva perfeita, Marcus): 2 esquivas automáticas por 2 rounds. O incremento de Poder
                    // soma esquivas; o de Efeito soma rounds.
                    u.perfectDodges = 2 + s.BoostLevel(SpellBoost.Power);
                    u.perfectTicks = roundTicks * 2 + DurationTicks(s);
                    u.flowDodgeBonus = elem;   // Correnteza
                    BattleFeedback.Status(u, "Fluxo", new Color(0.29f, 0.64f, 0.91f));
                    log.Add($"{head}: esquiva automática em {u.perfectDodges} ataque(s) por {u.perfectTicks} ticks");
                    break;
            }
        }

        /// <summary>Incremento Impacto no Salto (2026-12-01): inimigos colados no pouso levam metade da STR e perdem o passo seguinte.</summary>
        /// <summary>Dano do pouso do Salto por ponto de STR+AGI (2026-12-04, buff do Salto: "empurra quando aterrissa"). Ajustar aqui.</summary>
        public const float LeapLandingAgiPerPoint = 1f;

        /// <summary>
        /// Pouso do Salto (2026-12-04): quem está encostado no ponto de chegada leva dano físico que escala com AGI e
        /// é empurrado 1 célula para longe do pouso. Se o empurrão bater em algo, fica onde está.
        /// </summary>
        private static void LeapLanding(Unit caster, List<Unit> all, GridManager grid, SpellField field, List<string> log)
        {
            int dmg = Mathf.Max(1, Mathf.RoundToInt((caster.stats.STR + caster.stats.AGI) * LeapLandingAgiPerPoint));
            foreach (var e in all.ToArray())
            {
                if (e == null || e.IsDead || e.team == caster.team) continue;
                if (GridManager.FootprintGap(caster.anchor, caster.stats.Footprint, e.anchor, e.stats.Footprint) > 1) continue;
                e.TakeDamage(dmg);
                e.physDamageTaken += dmg;
                int moved = Push(e, caster.anchor, 1, all, grid, field);
                BattleFeedback.Status(e, moved > 0 ? "Empurrado!" : "Pouso!", ElementInfo.Color(SpellElement.Physical));
                log.Add($"  ↳ pouso em {e.unitName}: {dmg} de dano" + (moved > 0 ? " e empurrado" : ""));
            }
        }

        private static void LeapImpact(Unit caster, List<Unit> all, List<string> log, int level)
        {
            int dmg = Mathf.Max(1, Mathf.RoundToInt(caster.stats.STR * SpellBoosts.ImpactStrFraction * level));
            foreach (var e in all)
            {
                if (e == null || e.IsDead || e.team == caster.team) continue;
                if (GridManager.FootprintGap(caster.anchor, caster.stats.Footprint, e.anchor, e.stats.Footprint) > 1) continue;
                e.TakeDamage(dmg);
                e.moveCancelledThisTick = true;
                if (e.queue.Count > 0 && e.queue[0].Type == ActionType.Move) e.queue.RemoveAt(0);
                BattleFeedback.Status(e, "Impacto!", new Color(0.86f, 0.62f, 0.35f));
                log.Add($"  ↳ impacto em {e.unitName}: {dmg} de dano e perde o próximo passo");
            }
        }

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
            if (!physical || target.stoneSkinTicks <= 0) return dmg;
            int extra = Mathf.RoundToInt(target.stats.VIT * Mathf.Max(0f, target.stoneSkinMult));   // 2026-11-29: +VIT
            return Mathf.Max(Tuning.Get().minDamageFloor, dmg - extra);
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        /// Centro da magia (2026-11-14). Alvo travado numa unidade: o centro DELA, onde estiver
        /// (o tamanho é o do alvo, não o de quem conjura). Mirada num tile: o tile + metade de quem conjura.
        /// </summary>
        public static List<Vector2Int> CellsOfPieces(List<Vector2Int> pieces)
        {
            var l = new List<Vector2Int>();
            if (pieces != null) foreach (var p in pieces) for (int dx = 0; dx < 2; dx++) for (int dy = 0; dy < 2; dy++) l.Add(p + new Vector2Int(dx, dy));
            return l;
        }

        /// <summary>
        /// 2026-11-29: alvo fora do alcance → o ponto ao alcance mais próximo, na linha do conjurador até ele
        /// (passo inteiro, determinístico). Magias sem alcance (em si) não mudam.
        /// </summary>
        public static Vector2Int ClampToReach(Unit caster, SpellDef s, Vector2Int c)
        {
            if (caster == null || s == null || s.range <= 0) return c;
            int fp = caster.stats.Footprint, reach = Reach(caster, s);
            if (GridManager.FootprintGap(caster.anchor, fp, c, 1) <= reach) return c;
            var cc = AttackShape.Center(caster.anchor, fp);
            var d = c - cc;
            int steps = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            for (int i = steps; i >= 0; i--)
            {
                var p = new Vector2Int(cc.x + d.x * i / steps, cc.y + d.y * i / steps);
                if (GridManager.FootprintGap(caster.anchor, fp, p, 1) <= reach) return p;
            }
            return cc;
        }

        public static Vector2Int AimCenter(Unit caster, PlannedSpell ps, Vector2Int? targetAnchor = null)
        {
            if (ps.TargetUnit != null && !ps.TargetUnit.IsDead)
            {
                var c = AttackShape.Center(targetAnchor ?? ps.TargetUnit.anchor, ps.TargetUnit.stats.Footprint);
                return targetAnchor.HasValue ? c : ClampToReach(caster, ps.Def, c);
            }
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
            Vector2Int a; int fp;
            if (ps.TargetUnit != null && !ps.TargetUnit.IsDead) { a = targetAnchor ?? ps.TargetUnit.anchor; fp = ps.TargetUnit.stats.Footprint; }
            else { a = ps.TargetTile; fp = caster != null ? caster.stats.Footprint : AttributeStats.DefaultFootprint; }
            cells.AddRange(GridManager.FootprintCellsOf(a, fp));
            return cells;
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
        private static List<Unit> HostileTargets(Unit caster, PlannedSpell ps, List<Unit> all)
        {
            var targets = new List<Unit>();
            var s = ps.Def;
            if (s == null) return targets;
            int fp = caster.stats.Footprint;
            var center = AimCenter(caster, ps);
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
                if (ps.TargetUnit != null && !ps.TargetUnit.IsDead &&
                    GridManager.FootprintGap(caster.anchor, fp, ps.TargetUnit.anchor, ps.TargetUnit.stats.Footprint) <= Reach(caster, s))
                    t = ps.TargetUnit;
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

        /// <summary>Empurra tile a tile para longe de 'from' até bater em algo. Devolve quantos tiles andou.</summary>
        private static int Push(Unit t, Vector2Int from, int tiles, List<Unit> all, GridManager grid, SpellField field)
        {
            var dir = new Vector2Int(System.Math.Sign(t.anchor.x - from.x), System.Math.Sign(t.anchor.y - from.y));
            if (dir == Vector2Int.zero) return 0;
            int moved = 0;
            for (int i = 0; i < tiles; i++)
            {
                var next = t.anchor + dir;
                if (!FreeFor(t, next, all, grid, field)) break;
                t.TeleportTo(next);
                moved++;
            }
            return moved;
        }
    }
}
