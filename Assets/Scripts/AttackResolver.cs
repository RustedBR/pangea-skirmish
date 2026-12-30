using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// Resolve ataques de arma pela FORMA da arma e pelos tiles pegos (GDD-020):
    ///   Unit — clique na unidade: a forma centraliza no alvo; dano comum.
    ///   Tile — mira livre: a forma fica onde o jogador mirou; +25% de dano e +15% de acerto.
    ///   Auto — IA / reserva: o inimigo mais próximo ao alcance, centralizado.
    /// Dano de cada unidade = dano por tile × tiles dela dentro da forma (+ mira), menos a defesa
    /// fixa uma vez. A esquiva tira tiles (AGI); Bloquear soma à defesa; aliados não são atingidos.
    /// Tudo determinístico (BattleRng, ordem por unitId).
    /// </summary>
    public static class AttackResolver
    {
        /// <summary>Resultado do último golpe resolvido (lido pelo RoundManager para reações em cadeia).</summary>
        /// <summary>Esquivas automáticas (Esquiva perfeita) que o corpo ainda precisa fazer; o RoundManager anda entre os ticks.</summary>
        public static readonly List<(Unit target, Unit attacker)> PendingAutoDodges = new List<(Unit, Unit)>();

        public struct LastStrike
        {
            public bool AnyHit;          // alguma unidade tomou dano
            public bool AbsorbedAll;     // o bloqueio de algum alvo absorveu o golpe inteiro
            public Unit BlockedBy;       // quem bloqueou o golpe inteiro (o atacante é empurrado por ele)
            public List<Unit> Hit;       // quem tomou dano
            public List<Unit> Missed;    // quem estava na forma e escapou (errou ou esquivou tudo)
            public bool Ranged;          // golpe à distância (mais de 1 célula até o alvo)
            public bool Ricocheted;      // o Ricochete da Curva já pulou neste golpe
            public Vector2Int? EmptyMissAim; // Curva: o golpe caiu em ponto vazio (ponto de partida do Teleguiado)
        }
        public static LastStrike Last;

        public static Unit FindTargetInRange(Unit attacker, IEnumerable<Unit> all)
        {
            Unit best    = null;
            int  bestGap = int.MaxValue;
            foreach (var u in all)
            {
                if (u == attacker || u.IsDead || !u.IsHostileTo(attacker)) continue;
                int gap = GridManager.FootprintGap(attacker.anchor, attacker.stats.Footprint,
                                                   u.anchor, u.stats.Footprint);
                if (gap < bestGap && gap <= attacker.RangeTo(attacker.anchor, u))
                {
                    best    = u;
                    bestGap = gap;
                }
            }
            return best;
        }

        /// <summary>
        /// Onde a cobertura segura o tiro que vai sair agora (2026-12-25, Marcus: "minhas flechas não estavam parando na cobertura": a regra
        /// parava, o desenho atravessava). Mesma conta de <see cref="Strike"/>. <c>curved</c>: o Teleguiado passa ao lado dela. null = caminho livre.
        /// </summary>
        public static (Vector2Int? stop, bool curved) ShotStop(Unit attacker, PlannedAttack atk, IEnumerable<Unit> all)
        {
            if (attacker == null || attacker.Grid == null) return (null, false);
            var target = atk.Mode == AttackMode.Unit ? atk.TargetUnit : atk.Mode == AttackMode.Auto ? FindTargetInRange(attacker, all) : null;
            if (target == null && atk.Mode == AttackMode.Tile)
            {
                var cells = CellsFor(attacker, atk.TargetTile);
                foreach (var u in Sorted(all))
                    if (u != attacker && !u.IsDead && u.IsHostileTo(attacker) && AttackShape.TilesOn(cells, u.anchor, u.stats.Footprint) > 0 && Catches(attacker, attacker.anchor, u.anchor, u.stats.Footprint)) { target = u; break; }
            }
            if (target == null || target.IsDead || GridManager.FootprintGap(attacker.anchor, attacker.stats.Footprint, target.anchor, target.stats.Footprint) <= 1) return (null, false);
            var stop = ShotLine.Blocked(attacker.Grid, attacker.anchor, attacker.stats.Footprint, target.anchor, target.stats.Footprint);
            return (stop, stop.HasValue && attacker.curveReady);
        }

        /// <summary>Esquece o que um golpe cortado no meio deixou pendente (a execução desta máquina foi cancelada: ressincronia).</summary>
        public static void DropPending()
        {
            PendingAutoDodges.Clear();
            AimLock = null; GuardedFrom = null; Last = default;
        }

        /// <summary>Contra-atacar (golpe de oportunidade, GDD-020 §8): golpe comum centralizado no provocador.</summary>
        public static string ResolveOpportunityStrike(Unit attacker, Unit target, IEnumerable<Unit> all, Vector2Int? aim = null)
        {
            Last = new LastStrike { Hit = new List<Unit>(), Missed = new List<Unit>() };
            if (target == null || target.IsDead || !attacker.IsHostileTo(target)) return null;
            // O gatilho já garante o alcance (o provocador estava nele ao andar, reagir ou conjurar).
            BeginAttack();
            float mult = Tuning.Get().aooDamageMult * (Equipment.HasEffect(attacker, ItemEffect.SharpCounter) ? 1.3f : 1f);
            // 2026-12-01 (Marcus): o golpe de oportunidade não usa nem gasta preparos (Fúria, Curva, Golpe poderoso, Mira).
            string log = Strike(attacker, aim ?? AttackShape.Center(target.anchor, target.stats.Footprint), false, target, all,
                                mult, null, null, opportunity: true);
            return log != null ? "<color=#a4541a>⚔ Oportunidade</color> " + log : null;
        }

        /// <summary>Resolve um ataque planejado e devolve linha(s) de log; null = sem alvo.</summary>
        /// <summary>
        /// Mira travada (2026-11-13): o golpe fica nos tiles de onde foi mirado, mesmo que o alvo
        /// tenha esquivado para longe. Definida pela resolução do tick em volta de ResolveAttack.
        /// </summary>
        public static Vector2Int? AimLock;

        /// <summary>
        /// Alvo fora do alcance (2026-12-05): o golpe sai no campo, na linha até o alvo, no alcance máximo.
        /// Passo inteiro e determinístico (lockstep). Dentro do alcance devolve o próprio centro.
        /// </summary>
        public static Vector2Int ClampAim(Unit attacker, Vector2Int center) => ClampAim(attacker, attacker.anchor, center);

        public static Vector2Int ClampAim(Unit attacker, Vector2Int from, Vector2Int center) =>
            HighGround.ClampAim(attacker.Grid, from, attacker.stats.Footprint, attacker.EffectiveAttackRange, attacker.IsRanged, center);   // cada célula com a altura dela

        /// <summary>
        /// Terreno alto na forma (2026-12-27, <see cref="HighGround.Catches"/>): quem está em outro patamar só é pego pela beirada se estiver ao alcance com a
        /// altura contada. O alvo do clique não passa por aqui: o alcance até ele já foi medido. <paramref name="reach"/> 0 = a arma principal.
        /// </summary>
        public static bool Catches(Unit a, Vector2Int from, Vector2Int body, int fp, int reach = 0, bool? ranged = null) =>
            HighGround.Catches(reach > 0 ? reach : a.EffectiveAttackRange, ranged ?? a.IsRanged, HighGround.Levels(a.Grid, from, a.stats.Footprint, body, fp), GridManager.FootprintGap(from, a.stats.Footprint, body, fp));

        /// <summary>O golpe sai com alguém para acertar? (saiu do RoundManager para a regra, a tela e os testes usarem a mesma conta)</summary>
        public static bool WillHit(Unit u, PlannedAttack atk, IEnumerable<Unit> all)
        {
            if (atk.Mode == AttackMode.Auto) return FindTargetInRange(u, all) != null;
            var t = atk.TargetUnit; int fp = u.stats.Footprint;
            if (atk.Mode == AttackMode.Unit) return t != null && !t.IsDead && GridManager.FootprintGap(u.anchor, fp, t.anchor, t.stats.Footprint) <= u.RangeTo(u.anchor, t);
            // Mira livre: no alcance e com algum inimigo dentro da forma.
            return GridManager.FootprintGap(u.anchor, fp, atk.TargetTile, 1) <= u.AimRangeTo(u.anchor, atk.TargetTile) && Preview(u, u.anchor, atk.TargetTile, !atk.Clamped, all).Count > 0;
        }

        /// <summary>Dá para mirar o Hit Again nesta célula? Ao alcance, ou no corpo de um inimigo que está (como o clique na unidade).</summary>
        public static bool CanAim(Unit a, Vector2Int aim, IEnumerable<Unit> all)
        {
            int fp = a.stats.Footprint; if (GridManager.FootprintGap(a.anchor, fp, aim, 1) <= a.AimRangeTo(a.anchor, aim)) return true;
            if (all != null) foreach (var u in all)
                if (u != null && u != a && !u.IsDead && u.IsHostileTo(a) && GridManager.FootprintsOverlap(u.anchor, u.stats.Footprint, aim, 1)
                    && GridManager.FootprintGap(a.anchor, fp, u.anchor, u.stats.Footprint) <= a.RangeTo(a.anchor, u)) return true;
            return false;
        }

        /// <summary>
        /// Mesma conta do ClampAim acima, sem Unit (prévia do planejamento, 2026-12-13): corpo de tamanho
        /// <paramref name="fp"/> em <paramref name="from"/> com alcance <paramref name="reach"/>. As sobrecargas
        /// de cima ficam intactas (resolução, lockstep); um teste prende as duas no mesmo resultado.
        /// </summary>
        public static Vector2Int ClampAim(int fp, int reach, Vector2Int from, Vector2Int center)
        {
            if (GridManager.FootprintGap(from, fp, center, 1) <= reach) return center;
            var cc = AttackShape.Center(from, fp);
            var d = center - cc;
            int steps = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            for (int i = steps; i >= 0; i--)
            {
                var q = new Vector2Int(cc.x + d.x * i / steps, cc.y + d.y * i / steps);
                if (GridManager.FootprintGap(from, fp, q, 1) <= reach) return q;
            }
            return cc;
        }

        /// <summary>Converte ataque a unidade fora do alcance em golpe livre no alcance máximo (sem bônus de mira livre).</summary>
        public static PlannedAttack ClampIfOutOfRange(Unit attacker, PlannedAttack atk)
        {
            if (atk.Mode != AttackMode.Unit || atk.TargetUnit == null || atk.TargetUnit.IsDead) return atk;
            var t = atk.TargetUnit;
            if (GridManager.FootprintGap(attacker.anchor, attacker.stats.Footprint, t.anchor, t.stats.Footprint)
                <= attacker.RangeTo(attacker.anchor, t)) return atk;
            atk.Mode = AttackMode.Tile; atk.Clamped = true;
            atk.TargetTile = ClampAim(attacker, AttackShape.Center(t.anchor, t.stats.Footprint));
            return atk;
        }

        public static string ResolveAttack(Unit attacker, PlannedAttack attack, IEnumerable<Unit> all,
                                           Unit interceptor = null, Unit protectedUnit = null)
        {
            BeginAttack();
            string log = ResolveMainHand(attacker, attack, all, interceptor, protectedUnit);
            var off = Equipment.OffhandWeapon(attacker.offhandId);
            if (off == null || log == null || attacker.IsDead) return log;
            var main = Last;
            if (main.Hit.Count == 0 && main.Missed.Count == 0) return log;   // o golpe principal não saiu

            // Segunda arma (GDD-021 §2.2): acerta junto, mais fraca, na forma dela e no mesmo ponto.
            Vector2Int aim;
            if (AimLock.HasValue) aim = AimLock.Value;
            else if (attack.Mode == AttackMode.Tile) aim = attack.TargetTile;
            else
            {
                var t = attack.Mode == AttackMode.Unit ? attack.TargetUnit : FindTargetInRange(attacker, all);
                if (t == null || t.IsDead) return log;
                aim = AttackShape.Center(t.anchor, t.stats.Footprint);
            }
            var T = Tuning.Get();
            int baseReach = T.baseAttackRange + off.range; bool offRanged = off.KindRange > 1;
            int offLevels = attack.Mode == AttackMode.Tile ? HighGround.AimLevels(attacker.Grid, attacker.anchor, attacker.stats.Footprint, aim) : HighGround.TopLevels(attacker.Grid, attacker.anchor, attacker.stats.Footprint, aim);
            if (GridManager.FootprintGap(attacker.anchor, attacker.stats.Footprint, aim, 1) > HighGround.Range(baseReach, offRanged, offLevels)) return log;

            var st = attacker.stats;
            int saveDmg = st.WeaponDamage, saveTiles = st.ShapeTiles, saveCells = st.ShapeCells; string saveW = attacker.weaponId;
            bool saveSplit = st.SplitStrike; int saveK = st.AttrK, saveBonus = st.TileBonus, saveFloor = st.TileFloor, saveCap = st.TileCap;
            attacker.weaponId = off.id;
            st.WeaponDamage = Mathf.Max(off.damage > 0 ? 1 : 0, Mathf.RoundToInt(off.damage * T.oneHandDamageMult));
            st.LoadStrike(off);
            st.ShapeTiles = AttackShape.CenteredTiles(off);
            st.ShapeCells = AttackShape.CellCount(off);
            string extra = null;
            try { extra = Strike(attacker, aim, attack.Mode == AttackMode.Tile && !attack.Clamped, null, all, T.offhandDamageMult, null, null, offReach: baseReach); }
            finally { attacker.weaponId = saveW; st.WeaponDamage = saveDmg; st.ShapeTiles = saveTiles; st.ShapeCells = saveCells; st.SplitStrike = saveSplit; st.AttrK = saveK; st.TileBonus = saveBonus; st.TileFloor = saveFloor; st.TileCap = saveCap; }
            var second = Last;
            main.Hit.AddRange(second.Hit); main.AnyHit |= second.AnyHit;
            Last = main;
            return extra != null ? log + "\n<color=#2456a8>2ª arma</color> " + extra : log;
        }

        private static string ResolveMainHand(Unit attacker, PlannedAttack attack, IEnumerable<Unit> all,
                                              Unit interceptor, Unit protectedUnit)
        {
            Last = new LastStrike { Hit = new List<Unit>(), Missed = new List<Unit>() };
            if (AimLock.HasValue && attack.Mode != AttackMode.Tile)
            {
                var lt = attack.Mode == AttackMode.Unit ? attack.TargetUnit : FindTargetInRange(attacker, all);
                return Strike(attacker, AimLock.Value, false, lt != null && !lt.IsDead ? lt : null, all, 1f, interceptor, protectedUnit);
            }
            switch (attack.Mode)
            {
                case AttackMode.Tile:
                {
                    var aim = attack.TargetTile;
                    if (GridManager.FootprintGap(attacker.anchor, attacker.stats.Footprint, aim, 1) > attacker.AimRangeTo(attacker.anchor, aim))
                        return $"<color=#6f6a5e>x</color> {attacker.unitName}: mira fora de alcance";
                    // Golpe limitado ao alcance: ainda é "no alvo" para a Curva (ela recentra nele e vira reação se errar).
                    // Fora de alcance o golpe cai no alcance máximo e erra de verdade (Marcus 2026-12-05): a Curva não o redireciona ao alvo;
                    // errando, ela gasta a carga e abre o Hit Again a partir do ponto do erro.
                    Unit clampedPrimary = null;
                    return Strike(attacker, aim, !attack.Clamped, clampedPrimary, all, 1f, interceptor, protectedUnit);
                }
                case AttackMode.Unit:
                {
                    var t = attack.TargetUnit;
                    if (t == null || t.IsDead || GridManager.FootprintGap(attacker.anchor, attacker.stats.Footprint,
                            t.anchor, t.stats.Footprint) > attacker.RangeTo(attacker.anchor, t))
                        return $"<color=#6f6a5e>x</color> {attacker.unitName} nao alcancou {(t != null ? t.unitName : "alvo")}";
                    return Strike(attacker, AttackShape.Center(t.anchor, t.stats.Footprint), false, t, all, 1f, interceptor, protectedUnit);
                }
                default:
                {
                    var t = FindTargetInRange(attacker, all);
                    if (t == null) return null;
                    return Strike(attacker, AttackShape.Center(t.anchor, t.stats.Footprint), false, t, all, 1f, interceptor, protectedUnit);
                }
            }
        }

        /// <summary>
        /// Reação Hit Again (2026-11-29, junta Olho certeiro + mira livre): o golpe que errou alguém é
        /// refeito na célula que o atacante escolher, com o bônus de mira livre, e não erra.
        /// </summary>
        public static string ResolveHitAgain(Unit attacker, Vector2Int aim, IEnumerable<Unit> all)
        {
            if (attacker == null || attacker.IsDead) return null;
            BeginAttack();
            // Teleguiado (2026-12-04): o re-tiro parte de onde o tiro errou, com alcance DEX+INT. Sem isso, o alcance normal.
            bool tele = attacker.teleguiadoOrigin.HasValue;
            var from = tele ? attacker.teleguiadoOrigin.Value : attacker.anchor;
            attacker.teleguiadoOrigin = null;   // o re-tiro volta do ponto do erro: a altura não conta nele
            if (tele ? GridManager.FootprintGap(from, attacker.stats.Footprint, aim, 1) > Mathf.Max(1, Mathf.RoundToInt(attacker.stats.DEX + attacker.stats.INT)) : !CanAim(attacker, aim, all))
                return $"<color=#6f6a5e>x</color> {attacker.unitName}: Hit Again fora de alcance";
            string log = Strike(attacker, aim, true, null, all, 1f, null, null, null, forceHit: true, teleRetry: tele);
            return log != null ? "<color=#2456a8>◎ Hit Again</color> " + log : null;
        }

        /// <summary>
        /// O Hit Again sairia nesta mira e pegaria <paramref name="target"/>? A mesma conta de alcance de <see cref="ResolveHitAgain"/> (do ponto do erro com
        /// DEX+INT no Teleguiado; senão <see cref="CanAim"/>) e a forma da arma em cima do corpo dele. Só consulta.
        /// </summary>
        public static bool HitAgainLands(Unit attacker, Vector2Int aim, Unit target, IEnumerable<Unit> all)
        {
            if (attacker == null || target == null || target.IsDead || !target.IsHostileTo(attacker)) return false;
            int fp = attacker.stats.Footprint; bool tele = attacker.teleguiadoOrigin.HasValue;
            if (tele ? GridManager.FootprintGap(attacker.teleguiadoOrigin.Value, fp, aim, 1) > Mathf.Max(1, Mathf.RoundToInt(attacker.stats.DEX + attacker.stats.INT)) : !CanAim(attacker, aim, all)) return false;
            if (AttackShape.TilesOn(CellsFor(attacker, aim), target.anchor, target.stats.Footprint) <= 0) return false;
            return tele || Catches(attacker, attacker.anchor, target.anchor, target.stats.Footprint);   // o re-tiro do Teleguiado volta do ponto do erro e não mede a altura
        }

        /// <summary>
        /// Mira do Hit Again de quem não clica (fera, IA): o meio de quem escapou, se o golpe chega nele; senão o meio de outro inimigo ao alcance, o mais perto
        /// do ponto de onde o golpe sai (empate: menor id). null = o re-golpe não pegaria ninguém, e a fera guarda a reação (2026-12-30, Marcus: "alguns mobs
        /// usaram o hit again do teleguiado mas não conseguiram usar direito": a mira ia para o ponto vazio do erro ou para onde o alvo já tinha saído).
        /// Determinística: só lê estado de regra.
        /// </summary>
        public static Vector2Int? AutoHitAgainAim(Unit attacker, Unit escaped, IEnumerable<Unit> all)
        {
            if (attacker == null || attacker.IsDead) return null;
            if (escaped != null && HitAgainLands(attacker, AttackShape.Center(escaped.anchor, escaped.stats.Footprint), escaped, all)) return AttackShape.Center(escaped.anchor, escaped.stats.Footprint);
            var from = attacker.teleguiadoOrigin ?? attacker.anchor; Unit best = null; int bestGap = int.MaxValue;
            foreach (var u in Sorted(all))
            {
                if (u == null || u == escaped || u == attacker || u.IsDead || !u.IsHostileTo(attacker)) continue;
                var c = AttackShape.Center(u.anchor, u.stats.Footprint); if (!HitAgainLands(attacker, c, u, all)) continue;
                int gap = GridManager.FootprintGap(from, attacker.stats.Footprint, u.anchor, u.stats.Footprint);
                if (gap < bestGap) { best = u; bestGap = gap; }   // Sorted já vem por id: o primeiro empate fica
            }
            return best != null ? AttackShape.Center(best.anchor, best.stats.Footprint) : (Vector2Int?)null;
        }

        /// <summary>Células que o golpe planejado pega, da posição atual de quem ataca.</summary>
        public static List<Vector2Int> CellsFor(Unit attacker, Vector2Int aim) =>
            AttackShape.Cells(WeaponCatalog.Get(attacker.weaponId), AttackShape.Center(attacker.anchor, attacker.stats.Footprint), aim, attacker.swingVertical);

        /// <summary>Prévia sem sorte (para a HUD): tiles e dano esperado por unidade inimiga atingida. <paramref name="primary"/> = o alvo do clique, que a altura não tira da forma.</summary>
        public static List<(Unit unit, int tiles, int damage)> Preview(Unit attacker, Vector2Int fromAnchor, Vector2Int aim,
                                                                       bool freeAim, IEnumerable<Unit> all, Unit primary = null)
        {
            var result = new List<(Unit, int, int)>();
            var w = WeaponCatalog.Get(attacker.weaponId);
            var cells = AttackShape.Cells(w, AttackShape.Center(fromAnchor, attacker.stats.Footprint), aim, attacker.swingVertical);
            float aimMult = freeAim ? Tuning.Get().freeAimDamageMult : 1f;
            foreach (var u in Sorted(all))
            {
                if (u == attacker || u.IsDead || !u.IsHostileTo(attacker)) continue;
                int tiles = AttackShape.TilesOn(cells, u.anchor, u.stats.Footprint);
                if (tiles <= 0 || (u != primary && !Catches(attacker, fromAnchor, u.anchor, u.stats.Footprint))) continue;
                // Atrás de prop alto, à distância: o tiro vai parar no tronco (a prévia avisa antes).
                if (GridManager.FootprintGap(fromAnchor, attacker.stats.Footprint, u.anchor, u.stats.Footprint) > 1
                    && ShotLine.Blocked(attacker.Grid, fromAnchor, attacker.stats.Footprint, u.anchor, u.stats.Footprint).HasValue) continue;
                tiles = EffectiveTiles(attacker, u, tiles);
                int raw = HighGround.Damage(Mathf.RoundToInt(attacker.stats.PerTileFor(tiles) * aimMult * tiles), HighGround.Levels(attacker.Grid, fromAnchor, attacker.stats.Footprint, u.anchor, u.stats.Footprint));
                int dmg = Mathf.Max(Tuning.Get().minDamageFloor, raw - u.stats.PhysicalDefense);
                result.Add((u, tiles, dmg));
            }
            return result;
        }

        /// <summary>
        /// Tiles que contam no dano. Alvo menor que 3×3 (fera pequena 1×1, média 2×2) não pode
        /// "esconder" o corpo da forma: cada tile pego vale 9/área, até o que a forma pegaria num
        /// alvo 3×3 centralizado. Alvos 3×3 ou maiores contam os tiles como estão.
        /// </summary>
        public static int EffectiveTiles(Unit attacker, Unit target, int tiles)
        {
            int fp = target != null && target.stats != null ? target.stats.Footprint : AttributeStats.DefaultFootprint;
            int std = AttributeStats.DefaultFootprint;
            if (tiles <= 0) return tiles;
            if (fp < std)
            {
                int cap = attacker != null ? Mathf.Max(1, attacker.stats.ShapeTiles) : tiles;
                tiles = Mathf.Min(cap, Mathf.CeilToInt(tiles * (std * std) / (float)(fp * fp)));
            }
            // Piso e teto da arma (conta nova de dano, 2026-12-20): a forma que encosta no alvo vale pelo menos o piso.
            return attacker != null ? attacker.stats.CountTiles(tiles) : tiles;
        }

        /// <summary>
        /// Mesma conta do EffectiveTiles acima, sem Unit (prévia do planejamento, 2026-12-13):
        /// <paramref name="shapeTiles"/> = stats.ShapeTiles de quem ataca (teto da conversão).
        /// </summary>
        public static int EffectiveTiles(int shapeTiles, int targetFp, int tiles)
        {
            int std = AttributeStats.DefaultFootprint;
            if (targetFp >= std || tiles <= 0) return tiles;
            return Mathf.Min(Mathf.Max(1, shapeTiles), Mathf.CeilToInt(tiles * (std * std) / (float)(targetFp * targetFp)));
        }

        /// <summary>Tiles que a esquiva tira de um golpe (AGI, mínimo 1).</summary>
        /// <summary>Fração dos tiles que a esquiva tira (AGI × dodgeFracPerAGI, até dodgeFracCap).</summary>
        public static float DodgeFrac(Unit u) =>
            Mathf.Clamp01(Mathf.Min(Tuning.Get().dodgeFracCap, u.stats.AGI * Tuning.Get().dodgeFracPerAGI));

        /// <summary>
        /// Tiles tirados por uma esquiva (balanceamento 2026-11-13): uma FRAÇÃO dos tiles do golpe,
        /// mínimo 1; contra golpe de 1 tile vira CHANCE de errar (antes anulava toda flecha).
        /// </summary>
        public static int DodgeTilesFor(Unit u, int tiles)
        {
            float f = DodgeFrac(u);
            if (tiles <= 1) return BattleRng.Roll10000() < Mathf.RoundToInt(f * 10000f) ? tiles : 0;
            return Mathf.Clamp(Mathf.RoundToInt(tiles * f), 1, tiles);
        }

        /// <summary>Tiles tirados por uma carga de Esquiva perfeita (2026-12-06): AGI+DEX, número inteiro, sem sorteio (mín. 1, até o golpe todo).</summary>
        public static int PerfectDodgeTilesFor(Unit u, int tiles) =>
            tiles <= 0 ? 0 : Mathf.Clamp(Mathf.FloorToInt(u.stats.AGI + u.stats.DEX), 1, tiles);

        /// <summary>Legado (texto): tiles de um golpe 3×1 típico.</summary>
        public static int DodgeTiles(Unit u) =>
            Mathf.Max(1, Mathf.FloorToInt(u.stats.AGI) / Mathf.Max(1, Tuning.Get().dodgeAgiPerTile));

        private static List<Unit> Sorted(IEnumerable<Unit> all)
        {
            var list = new List<Unit>(all);
            list.Sort((a, b) => UnitRegistry.GetId(a).CompareTo(UnitRegistry.GetId(b)));
            return list;
        }

        /// <summary>
        /// O golpe em si. <paramref name="primary"/> é o alvo do clique (para a Muralha/Tempestade no
        /// caminho e o Olho certeiro); null na mira livre. Interpor: os tiles do protegido se dividem.
        /// </summary>
        /// <summary>Interpor: anchor do protegido antes de recuar (o golpe mede o que ele levaria dali).</summary>
        public static Vector2Int? GuardedFrom;

        private static string Strike(Unit attacker, Vector2Int aim, bool freeAim, Unit primary, IEnumerable<Unit> all,
                                     float dmgMult, Unit interceptor, Unit protectedUnit,
                                     Unit onlyTarget = null, bool forceHit = false, bool opportunity = false, bool teleRetry = false, int offReach = 0)
        {
            var T = Tuning.Get();
            var F = AttributeStats.Formulas;
            Last = new LastStrike { Hit = new List<Unit>(), Missed = new List<Unit>() };
            // Teleguiado (2026-12-05, Marcus: "seguir o alvo também"): o tiro armado segue o alvo se ele se mover ou esquivar
            // (como a Curva). Se errar, guarda o ponto do erro para o re-tiro (Hit Again) de graça, com alcance DEX+INT.
            bool curve = !opportunity && !teleRetry && attacker.curveReady;   // o re-tiro do Teleguiado não gasta Eco nem reaplica Curva/Ricochete
            if (curve && primary != null && !primary.IsDead && !primary.perfectDodged) aim = AttackShape.Center(primary.anchor, primary.stats.Footprint);
            var cells = CellsFor(attacker, aim);

            // Quem está dentro da forma (só inimigos, GDD-020 §2) e quantos tiles cada um tem nela.
            var tilesOf = new Dictionary<Unit, int>();
            var order = new List<Unit>();
            foreach (var u in Sorted(all))
            {
                if (u == attacker || u.IsDead || !u.IsHostileTo(attacker)) continue;
                if (onlyTarget != null && u != onlyTarget) continue;
                int n = AttackShape.TilesOn(cells, u.anchor, u.stats.Footprint);
                if (n <= 0) continue;
                // Outro patamar, fora do alcance com a altura: a beirada da forma não pega. O re-tiro do Teleguiado volta do ponto do erro e não mede.
                if (!teleRetry && u != primary && !Catches(attacker, attacker.anchor, u.anchor, u.stats.Footprint, offReach)) continue;
                n = EffectiveTiles(attacker, u, n);
                tilesOf[u] = n; order.Add(u);
            }
            // Interpor: o protetor entra na frente e fica com todos os tiles do protegido.
            // 2026-11-30: o protegido já recuou; conta os tiles de onde ele estava (o que ele levaria).
            if (interceptor != null && protectedUnit != null && GuardedFrom.HasValue && !protectedUnit.IsDead)
            {
                int n0 = AttackShape.TilesOn(cells, GuardedFrom.Value, protectedUnit.stats.Footprint);
                if (n0 > 0 && (protectedUnit == primary || Catches(attacker, attacker.anchor, GuardedFrom.Value, protectedUnit.stats.Footprint, offReach)))
                {
                    tilesOf[protectedUnit] = EffectiveTiles(attacker, protectedUnit, n0);
                    if (!order.Contains(protectedUnit)) order.Add(protectedUnit);
                }
            }
            if (interceptor != null && protectedUnit != null && tilesOf.TryGetValue(protectedUnit, out int pt) && !interceptor.IsDead)
            {
                int toGuard = pt;   // 2026-11-30: o protetor fica entre os dois e leva todo o dano do protegido
                tilesOf[protectedUnit] = 0;
                tilesOf[interceptor] = toGuard;
                if (!order.Contains(interceptor)) order.Insert(order.IndexOf(protectedUnit) + 1, interceptor);
                BattleFeedback.Status(interceptor, $"Interpôs: {toGuard} tile{(toGuard == 1 ? "" : "s")}", new Color(1f, 0.86f, 0.40f));
            }

            bool power  = !opportunity && ConsumeBonus(attacker);
            int  aimDmg = !opportunity && ConsumeAim(attacker) ? Mathf.RoundToInt(attacker.stats.DEX * T.aimDexMultiplier) : 0;
            float fury  = opportunity ? 0f : attacker.furyReady;
            bool furyBurn = fury > 0f && attacker.furyBurn;
            if (!opportunity) attacker.SpendFury();

            // Patamar, distância e caminho são os de ANTES de os blocos caírem (2026-12-27): quem estava em cima muda de lugar com a queda. O simulador já conta assim.
            var lineTarget = primary ?? (order.Count > 0 ? order[0] : null); Vector2Int strikeAt = attacker.anchor, lineAt = lineTarget != null ? lineTarget.anchor : strikeAt;
            bool far = lineTarget != null && GridManager.FootprintGap(strikeAt, attacker.stats.Footprint, lineAt, lineTarget.stats.Footprint) > 1;
            bool open = !far || !ShotLine.Blocked(attacker.Grid, strikeAt, attacker.stats.Footprint, lineAt, lineTarget.stats.Footprint).HasValue;
            var levelsOf = new Dictionary<Unit, int>(); foreach (var u in order) levelsOf[u] = HighGround.Levels(attacker, u);

            // Golpe em tile (mira livre) também racha árvore e crista de terreno nas células atingidas (2026-12-20).
            if (freeAim && !opportunity && attacker.Grid != null)
            {
                var tl = new List<string>();
                foreach (var r in attacker.Grid.HitCells(cells, Mathf.Max(1, Mathf.RoundToInt(attacker.stats.DamagePerTile)))) tl.Add(GridManager.Describe(r, attacker.unitName));
                if (tl.Count > 0 && order.Count == 0) { ConsumeStrBuffOnHit(attacker); return string.Join("\n", tl); }
            }
            if (order.Count == 0)
            {
                if (!opportunity) ConsumeStrBuffOnHit(attacker);
                // Curva: errar até em ponto vazio conta como erro — gasta a carga e abre o Teleguiado (Hit Again).
                if (curve && !attacker.IsDead)
                {
                    attacker.SpendCurve();
                    attacker.teleguiadoOrigin = aim;
                    Last.EmptyMissAim = aim;
                    BattleFeedback.Status(attacker, "Curva!", new Color(0.55f, 0.85f, 1f));
                }
                return $"<color=#6f6a5e>x</color> {attacker.unitName}: o golpe não pegou ninguém";
            }

            // Muralha / Tempestade no caminho de golpes à distância (GDD-019 §3.2), contra o alvo do clique.
            var field = SpellField.Current;
            Last.Ranged = far;
            bool ricochet = false, pastCover = false;
            if (curve && Last.Ranged)
            {
                ricochet = attacker.curveRicochet;
                pastCover = !open;
                attacker.SpendCurve();
                BattleFeedback.Status(attacker, pastCover ? "Contornou a cobertura!" : "Curva!", new Color(0.55f, 0.85f, 1f));
            }
            else if (curve && freeAim)
            {
                // 2026-12-01: a Curva libera a mira livre também no corpo a corpo; gasta uma carga.
                attacker.SpendCurve();
                curve = false;
            }
            else curve = false;
            // Prop alto (tronco gigante, rocha) no caminho segura o tiro inteiro (2026-12-19, Marcus: cobertura "só bloqueia").
            // O re-tiro do Teleguiado volta do ponto do erro: a cobertura entre os dois não conta (2026-12-26).
            if (!curve && !teleRetry && Last.Ranged && !open && ShotLine.Blocked(attacker.Grid, attacker.anchor, attacker.stats.Footprint,
                                                          lineTarget.anchor, lineTarget.stats.Footprint) is Vector2Int stopCell)
            {
                BattleFeedback.Absorbed(lineTarget, "algo no caminho segurou o tiro");
                string extra = "";
                var hr = attacker.Grid.Hit(stopCell, Mathf.Max(1, Mathf.RoundToInt(attacker.stats.PerTileFor(tilesOf[lineTarget]) * Mathf.Max(1, tilesOf[lineTarget]))));   // tiro parado fere o que o parou
                if (hr.Hit) extra = " — " + GridManager.Describe(hr, attacker.unitName);
                return $"<color=#6f6a5e>x</color> {attacker.unitName}: o tiro parou no caminho de {lineTarget.unitName}{extra}";
            }
            if (!curve && !teleRetry && field != null && far)
            {
                if (field.SandstormOnLine(strikeAt, lineAt) && BattleRng.Roll10000() < SpellResolver.SandstormMiss)
                {
                    ActionFx.SandMiss(attacker, lineTarget, field);
                    BattleFeedback.Miss(lineTarget);
                    return $"<color=#6f6a5e>x</color> {attacker.unitName} errou na tempestade de areia";
                }
            }

            float strikeMult = dmgMult
                          * (power ? T.powerStrikeMult : 1f)
                          * (freeAim ? T.freeAimDamageMult : 1f);
            float hitChance = attacker.EffectiveHitChance + (freeAim ? T.freeAimHitBonus : 0f);
            var lines = new List<string>();
            bool firstTarget = true;

            foreach (var t in order)
            {
                int tiles = tilesOf[t];
                if (tiles <= 0) continue;

                // Acerto e crítico (o Olho certeiro vale para o alvo do clique, ou o primeiro).
                HitResult res;
                bool trueAim = (t == primary || (primary == null && firstTarget)) && SpellResolver.TryTrueAim(attacker, t, out res);
                if (!trueAim)
                {
                    if (BattleRng.Roll10000() < Mathf.RoundToInt(attacker.stats.CritChance * 10000f)) res = HitResult.Critical;
                    else res = BattleRng.Roll10000() < Mathf.RoundToInt(Mathf.Clamp01(hitChance) * 10000f) ? HitResult.Hit : HitResult.Miss;
                }
                else res = HitResult.Hit;
                if (forceHit && res == HitResult.Miss) res = HitResult.Hit;
                firstTarget = false;
                if (trueAim) BattleFeedback.Status(attacker, "Olho certeiro!", new Color(0.33f, 0.80f, 1f));

                if (res == HitResult.Miss)
                {
                    BattleFeedback.Miss(t);
                    lines.Add($"<color=#6f6a5e>x</color> {attacker.unitName} errou {t.unitName}");
                    Last.Missed.Add(t);
                    if (curve && !attacker.IsDead) attacker.teleguiadoOrigin = t.anchor;   // Teleguiado ("curve" vale para este golpe; a flag já foi gasta acima)
                    DefensePool(t);   // guarda o bloqueio do ataque antes de zerar: a 2ª arma ainda pode usá-lo (pool compartilhado)
                    ClearDefense(t);
                    continue;
                }

                // Esquiva tira tiles (GDD-020 §4). A reação Esquivar garante; senão rola pela AGI (crítico não se esquiva).
                int removed = 0;
                if (curve || forceHit || t.perfectDodged) removed = 0;   // Curva/Olho certeiro acertam; já esquivou: vale a posição
                else if (t.perfectDodges > 0 && !trueAim)
                {
                    // 2026-12-06 (Esquiva perfeita): automática e mais forte que a esquiva normal — tira uma fração dos
                    // tiles que cresce com AGI+DEX (até crítico); o corpo anda entre os ticks (RoundManager).
                    t.perfectDodges--;
                    removed = PerfectDodgeTilesFor(t, tiles);
                    PendingAutoDodges.Add((t, attacker));
                }
                else if (t.dodgeReactTiles > 0) removed = DodgeTilesFor(t, tiles);
                else if (res != HitResult.Critical && !trueAim &&
                         BattleRng.Roll10000() < Mathf.RoundToInt(t.stats.DodgeChance * 10000f))
                    removed = DodgeTilesFor(t, tiles);
                removed = Mathf.Min(removed, tiles);
                int left = tiles - removed;
                if (removed > 0)
                {
                    if (t.Model3D != null) t.Model3D.PlayDodge();
                    BattleFeedback.Status(t, left == 0 ? "Esquivou!" : $"Esquivou {removed} tile{(removed == 1 ? "" : "s")}", new Color(0.55f, 0.85f, 1f));
                }
                if (left <= 0)
                {
                    BattleFeedback.Dodge(t);
                    lines.Add($"<color=#2456a8>↯</color> {t.unitName} esquivou o golpe de {attacker.unitName} ({tiles}/{tiles} tiles)");
                    Last.Missed.Add(t);
                    DefensePool(t);   // mesmo motivo do erro acima: a 2ª arma ainda pode usar o bloqueio do ataque
                    ClearDefense(t);
                    continue;
                }

                int raw = Mathf.RoundToInt(attacker.stats.PerTileFor(tiles) * strikeMult * left) + aimDmg;
                if (fury > 0f) raw += Mathf.RoundToInt((attacker.stats.STR + attacker.stats.VIT) * fury);   // Fúria (2026-12-04): +STR+VIT (× Potência) no golpe
                int levels = levelsOf[t]; raw = HighGround.Damage(raw, levels);   // terreno alto (2026-12-27): +1 por patamar em cima, −1 embaixo, qualquer arma
                int gross = attacker.stats.RollGross(raw, t.stats);
                if (res == HitResult.Critical) gross = Mathf.RoundToInt(gross * F.critDamageMul);

                // Defesa somada (2026-11-29): VIT/armadura + Bloquear + Pele de pedra saem UMA vez do
                // dano total de todos os tiles que pegaram na unidade neste ataque (2ª arma inclusa).
                var pool = DefensePool(t);
                int before = gross;
                int useFixed = Mathf.Min(gross, pool.fix); gross -= useFixed; pool.fix -= useFixed;
                int useBlock = Mathf.Min(gross, pool.block); gross -= useBlock; pool.block -= useBlock;
                int useStone = Mathf.Min(gross, pool.stone); gross -= useStone; pool.stone -= useStone;
                _defPool[t] = pool;
                if (useBlock > 0 || t.blockFlat > 0)
                {
                    BattleFeedback.Block(t, useBlock);
                    if (gross == 0) { Last.AbsorbedAll = true; Last.BlockedBy = t; }
                }
                int rolled = Mathf.Max(Tuning.Get().minDamageFloor, gross);
                if (before == 0) rolled = 0;
                // 2026-12-01 (Marcus): bloqueio que segura tudo = 0 de dano (o dano mínimo não fura o Bloquear).
                // Sem dano não há acerto: o golpe de oportunidade não atrasa nada.
                bool blockedAll = gross == 0 && before > 0 && (useBlock > 0 || t.blockFlat > 0);
                if (blockedAll) rolled = 0;   // armadura + bloqueio seguraram tudo
                bool struck = rolled > 0;   // acertou, mesmo que a barreira segure tudo
                // 2026-12-04 (Escudo físico): a barreira física absorve antes da vida.
                if (rolled > 0 && t.physBarrier > 0)
                {
                    int before2 = rolled;
                    rolled = t.AbsorbPhysBarrier(rolled);
                    BattleFeedback.Absorbed(t, $"barreira absorveu {before2 - rolled}");
                    if (rolled == 0) Last.AbsorbedAll = true;
                }
                if (rolled > 0)
                {
                    t.TakeDamage(rolled, res == HitResult.Critical);
                    t.physDamageTaken += rolled;
                    Last.AnyHit = true; Last.Hit.Add(t);
                    // Incrementos da combinação (2026-12-01).
                    if (furyBurn && !t.IsDead)   // Lâmina em brasa
                    {
                        int burnTicks = Mathf.Max(1, Tuning.Get().ticksPerRound);
                        t.burningTicks = Mathf.Max(t.burningTicks, Equipment.HasEffect(t, ItemEffect.FireResist) ? Mathf.Max(1, burnTicks / 2) : burnTicks);
                        t.burningDamage = Mathf.Max(t.burningDamage, 1);
                        BattleFeedback.Status(t, "Queimando", new Color(1f, 0.55f, 0.20f));
                    }
                    if (ricochet && !Last.Ricocheted)   // Ricochete: metade pula para outro inimigo a até 2 células
                    {
                        Last.Ricocheted = true;
                        Unit best = null; int bestGap = int.MaxValue;
                        foreach (var o in all)
                        {
                            if (o == null || o == t || o.IsDead || !o.IsHostileTo(attacker)) continue;
                            int g = GridManager.FootprintGap(t.anchor, t.stats.Footprint, o.anchor, o.stats.Footprint);
                            if (g <= 2 && g < bestGap) { best = o; bestGap = g; }
                        }
                        if (best != null)
                        {
                            int half = Mathf.Max(1, rolled / 2);
                            best.TakeDamage(half);
                            best.physDamageTaken += half;
                            BattleFeedback.Status(best, $"Ricochete −{half}", new Color(0.55f, 0.85f, 1f));
                        }
                    }
                }
                if (struck && t.thornsDamage > 0 && t.stoneSkinRounds > 0 && !Last.Ranged && !attacker.IsDead)
                {   // Espinhos (2026-12-26, Marcus: "Todo golpe corpo a corpo"): quem acerta de perto leva, mesmo com a barreira segurando
                    if (t.Model3D != null) t.Model3D.JabThorns(attacker.transform.position);
                    attacker.TakeDamage(t.thornsDamage);
                    BattleFeedback.Status(attacker, $"Espinhos −{t.thornsDamage}", new Color(0.82f, 0.63f, 0.44f));
                }
                ClearDefense(t);

                string hp   = t.IsDead ? "<color=#a82c2c>MORTO</color>" : $"{t.currentHP}/{t.stats.MaxHP} HP";
                string icon = res == HitResult.Critical ? "<color=#8f5a0c>★</color>" : (power ? "<color=#8f5a0c>*</color>" : ">");
                string tags = (freeAim ? " <color=#2456a8>MIRA LIVRE</color>" : "")
                            + (power ? " <color=#8f5a0c>PODEROSO</color>" : "")
                            + (aimDmg > 0 ? $" <color=#2456a8>+MIRA({aimDmg})</color>" : "")
                            + (fury > 0f ? " <color=#a4541a>FÚRIA</color>" : "")
                            + (levels > 0 ? $" <color=#2456a8>DO ALTO +{levels}</color>" : levels < 0 ? $" <color=#6f6a5e>DE BAIXO −{-levels}</color>" : "")
                            + (blockedAll ? " <color=#2456a8>BLOQUEADO</color>" : "")
                            + (removed > 0 ? $" <color=#2456a8>−{removed} esquiva</color>" : "");
                lines.Add($"{icon} {attacker.unitName} -> {t.unitName}: {rolled} ({left} tile{(left == 1 ? "" : "s")}){tags}  ({hp})");
            }
            if (fury > 0f) BattleFeedback.Status(attacker, "Fúria!", new Color(1f, 0.69f, 0.38f));
            if (!opportunity) ConsumeStrBuffOnHit(attacker);
            return lines.Count > 0 ? string.Join("\n", lines) : null;
        }

        // Defesa que ainda sobra para cada unidade no ataque atual (main + 2ª arma).
        private struct DefLeft { public int fix, block, stone; }
        private static readonly Dictionary<Unit, DefLeft> _defPool = new Dictionary<Unit, DefLeft>();
        private static DefLeft DefensePool(Unit t)
        {
            if (_defPool.TryGetValue(t, out var d)) return d;
            d = new DefLeft
            {
                fix = Mathf.Max(0, t.stats.PhysicalDefense),
                block = Mathf.Max(0, t.blockFlat),
                stone = 0,   // 2026-12-04: a Pele de pedra virou barreira (Unit.physBarrier), não defesa somada
            };
            _defPool[t] = d; return d;
        }
        /// <summary>Começa um ataque novo: a defesa de cada unidade volta inteira.</summary>
        public static void BeginAttack() => _defPool.Clear();

        private static void ClearDefense(Unit t) { t.dodgeReactBonus = 0f; t.dodgeReactTiles = 0; t.blockFlat = 0; }

        // ---- Helpers ----
        /// <summary>Dano de um golpe centralizado (base × golpe poderoso) + dano da mira. Usado pela IA e pela HUD.</summary>
        public static int PowerDamage(Unit u, bool power, int aimDmg) =>
            Mathf.RoundToInt(u.stats.PhysicalDamage * (power ? Tuning.Get().powerStrikeMult : 1f)) + aimDmg;

        private static bool ConsumeBonus(Unit u)
        {
            if (!u.bonusDamageThisAttack) return false;
            u.bonusDamageThisAttack = false;
            return true;
        }

        private static bool ConsumeAim(Unit u)
        {
            if (!u.aimBonusThisAttack) return false;
            u.aimBonusThisAttack = false;
            return true;
        }

        public static void ConsumeStrBuffOnHit(Unit attacker)
        {
            StatusEffectSystem.ConsumeStrBuffOnHit(attacker.statusEffects);
        }
    }
}
