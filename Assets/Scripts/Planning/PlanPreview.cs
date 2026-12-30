using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Um corpo no campo para as prévias: anchor ATUAL (nunca o plannedAnchor da IA), tamanho, nome e se é inimigo de quem planeja.</summary>
    public struct PlanBody
    {
        public Vector2Int Anchor;
        public int Size;
        public string Name;
        public bool Hostile;
        public uint Id;   // o mesmo desempate da regra (PushRule)
        public PlanBody(Vector2Int anchor, int size, string name, bool hostile)
        { Anchor = anchor; Size = Mathf.Max(1, size); Name = name; Hostile = hostile; Id = 0; }
    }

    public enum MovePreviewState { Ok, Here, TooFar, Blocked, Over }

    /// <summary>Prévia de uma andada até <see cref="To"/>.</summary>
    public struct MovePreview
    {
        public MovePreviewState State;
        public Vector2Int To;
        public int Dist;            // Ok/Over: passos da BFS; TooFar/Blocked: Chebyshev; Here: 0
        public int Reach;
        public int OverIndex;       // Over: índice (em bodies) de quem fica embaixo; senão −1
        public string OverName;
        public Vector2Int SepAnchor; // Over: onde você para depois da separação do próximo planejamento
        public int SepSteps;        // Over: Chebyshev(To, SepAnchor)
        public string Label;
        /// <summary>Pode ir para a fila (em cima de outra unidade é permitido, com aviso).</summary>
        public bool CanCommit => State == MovePreviewState.Ok || State == MovePreviewState.Over;
    }

    /// <summary>Short = termina em outro ponto que não o mirado; Shove = para antes de um inimigo e empurra.</summary>
    public enum DashPreviewState { Ok, Short, Shove, Here, TooFar, Blocked }

    /// <summary>Prévia de uma magia que move quem conjura (Dash, Passo do vento).</summary>
    public struct DashPreview
    {
        public DashPreviewState State;
        public Vector2Int Aim;         // onde o mouse está
        public Vector2Int End;         // onde você para
        public int Steps, MaxSteps;
        public int BlockerIndex;       // índice em bodies de quem está no caminho/no destino; −1 = ninguém
        public string Label;
        public bool CanCommit => State == DashPreviewState.Ok || State == DashPreviewState.Short || State == DashPreviewState.Shove;
    }

    /// <summary>Tiles do golpe num corpo.</summary>
    public struct BodyHit
    {
        public int Index;
        public string Name;
        public int Tiles;
        public BodyHit(int index, string name, int tiles) { Index = index; Name = name; Tiles = tiles; }
    }

    /// <summary>Prévia de um golpe: forma real, quem ela pega e a etiqueta.</summary>
    public struct AttackPreview
    {
        public Vector2Int Aim;
        public bool Clamped;        // ataque a unidade fora do alcance: sai no alcance máximo
        public bool Vertical;
        public List<Vector2Int> Cells;
        public List<BodyHit> Enemies;
        public List<BodyHit> Allies;
        public int EnemyTiles;
        public int AllyTiles;
        public string Label;
        /// <summary>Pega inimigo e nenhum aliado (vermelho); senão âmbar.</summary>
        public bool Good => EnemyTiles > 0 && AllyTiles == 0;
    }

    /// <summary>Prévia de uma magia mirada (2026-12-26): as células de verdade, quem ela pega e a etiqueta, como no golpe.</summary>
    public struct SpellPreview
    {
        public Vector2Int Aim;        // centro (já no alcance)
        public int GapShort;          // alvo travado fora do alcance: quantas células faltam
        public List<Vector2Int> Cells;
        public List<BodyHit> Hits;    // quem ela atinge (inimigos; na cura, o seu time)
        public List<BodyHit> Harmed;  // gente do seu time que a zona também fere
        public bool Held;             // parede ou tronco no caminho segura a magia
        public List<BlockGuess> Blocks; // árvores, rochas e cristas que ela fere (ou cura)
        public List<PushMove> Pushes; // Rajada: para onde vai cada um e em que bate (Who e Struck são índices em bodies)
        public string Label;
        /// <summary>Sem aviso: cor do elemento; senão âmbar.</summary>
        public bool Good;
    }

    /// <summary>
    /// Contas das prévias do planejamento (redesenho 2026-12-13, spec §2): estados e etiquetas de Andar e de
    /// Atacar. Só lógica, sem cena; reaproveita as contas do jogo (OverlapResolver, AttackShape, ClampAim).
    /// </summary>
    public static class PlanPreview
    {
        public const string OutOfBandLabel = "Fora do alcance da arma";

        // ------------------------------------------------------------------ ANDAR

        /// <summary>
        /// Prévia de Andar de <paramref name="cur"/> (onde você estará no passo N) até <paramref name="to"/>.
        /// <paramref name="reachDist"/> = GridManager.GetReachableAnchorDistances(cur, reach, fp).
        /// <paramref name="bodies"/> na ordem das unidades do round; <paramref name="myIndex"/> é você nela
        /// (−1 = fora da lista: entra no fim). A separação usa OverlapResolver.Separate com você em <paramref name="to"/>;
        /// <paramref name="canPlace"/>(índice, anchor) é o mesmo do ResolveUnits (null = sempre pode).
        /// <paramref name="inBounds"/>(anchor) = o corpo cabe ali (GridManager.IsAnchorInBounds; null = sempre cabe).
        /// </summary>
        public static MovePreview Move(Vector2Int cur, Vector2Int to, int fp, int reach,
                                       IReadOnlyDictionary<Vector2Int, int> reachDist,
                                       IReadOnlyList<PlanBody> bodies, int myIndex,
                                       Func<int, Vector2Int, bool> canPlace, int maxPasses,
                                       Func<Vector2Int, bool> inBounds = null)
        {
            var p = new MovePreview { To = to, Reach = reach, OverIndex = -1, SepAnchor = to };
            int cheb = ReachSearch.Chebyshev(cur, to);
            if (to == cur)
            {
                p.State = MovePreviewState.Here;
                p.Label = "Você já está aqui";
                return p;
            }
            if (cheb > reach)
            {
                p.State = MovePreviewState.TooFar; p.Dist = cheb;
                p.Label = $"Longe demais ({cheb} de {reach})";
                return p;
            }
            if (inBounds != null && !inBounds(to))
            {
                p.State = MovePreviewState.Blocked; p.Dist = cheb;
                p.Label = "Não cabe aqui";
                return p;
            }
            if (reachDist == null || !reachDist.TryGetValue(to, out int d))
            {
                p.State = MovePreviewState.Blocked; p.Dist = cheb;
                p.Label = "Caminho bloqueado (altura ou parede)";
                return p;
            }
            p.Dist = d;

            int n = bodies != null ? bodies.Count : 0;
            for (int i = 0; i < n; i++)
            {
                if (i == myIndex) continue;
                if (!GridManager.FootprintsOverlap(to, fp, bodies[i].Anchor, bodies[i].Size)) continue;
                p.OverIndex = i; p.OverName = bodies[i].Name;
                break;
            }
            if (p.OverIndex < 0)
            {
                p.State = MovePreviewState.Ok;
                p.Label = $"Andar: {d} de {reach} células";
                return p;
            }

            p.State = MovePreviewState.Over;
            p.SepAnchor = SeparationAnchor(to, fp, bodies, myIndex, canPlace, maxPasses);
            p.SepSteps = ReachSearch.Chebyshev(to, p.SepAnchor);
            p.Label = p.SepSteps > 0
                ? $"Em cima de {p.OverName}: no próximo planejamento vocês se afastam (você anda {p.SepSteps})"
                : $"Em cima de {p.OverName}: no próximo planejamento vocês se afastam ({p.OverName} sai, você fica)";
            return p;
        }

        /// <summary>Onde você para depois que o OverlapResolver separar os corpos, com você em <paramref name="to"/>.</summary>
        public static Vector2Int SeparationAnchor(Vector2Int to, int fp, IReadOnlyList<PlanBody> bodies, int myIndex,
                                                  Func<int, Vector2Int, bool> canPlace, int maxPasses)
        {
            int n = bodies != null ? bodies.Count : 0;
            var list = new List<OverlapResolver.Body>(n + 1);
            for (int i = 0; i < n; i++)
                list.Add(i == myIndex ? new OverlapResolver.Body(to, fp) : new OverlapResolver.Body(bodies[i].Anchor, bodies[i].Size));
            int me = myIndex;
            if (me < 0 || me >= n) { me = list.Count; list.Add(new OverlapResolver.Body(to, fp)); }
            var result = OverlapResolver.Separate(list, canPlace ?? ((i, a) => true), maxPasses);
            return result[me];
        }

        // ------------------------------------------------------------------ DASH E PASSO DO VENTO

        /// <summary>
        /// Prévia do Dash de <paramref name="cur"/> mirado em <paramref name="aim"/>: o mesmo laço do SpellResolver
        /// (SpellEffect.Leap). Linha reta até o alvo em qualquer ângulo (SpellResolver.DashCell), até o alcance
        /// (deslocamento do corpo, até reach células); para antes de qualquer corpo e empurra o inimigo que
        /// estiver na frente. Os corpos vão pelo anchor atual, então é uma estimativa.
        /// </summary>
        public static DashPreview Dash(Vector2Int cur, Vector2Int aim, int fp, int reach,
                                       IReadOnlyList<PlanBody> bodies, int myIndex,
                                       Func<Vector2Int, bool> inBounds = null,
                                       Func<Vector2Int, int> avgHeight = null, int maxStepClimb = int.MaxValue)
        {
            var p = new DashPreview { Aim = aim, End = cur, MaxSteps = reach, BlockerIndex = -1 };
            if (aim == cur)
            {
                p.State = DashPreviewState.Here;
                p.Label = "Você já está aqui";
                return p;
            }
            if (ReachSearch.Chebyshev(cur, aim) > reach)
            {
                p.State = DashPreviewState.TooFar;
                p.Label = $"Longe demais ({ReachSearch.Chebyshev(cur, aim)} de {p.MaxSteps})";
                return p;
            }

            // A conta é a DashRule (2026-12-20), a mesma do jogo: corpos, célula que o corpo não ocupa (inBounds) e degrau
            // acima de maxStepClimb (parede de terreno) param o Dash. Sem avgHeight a altura não conta (testes sem grade).
            var trace = DashEnd(cur, aim, fp, reach, bodies, myIndex, inBounds, avgHeight, maxStepClimb);
            var end = trace.End;
            p.BlockerIndex = trace.Blocker;

            p.End = end;
            p.Steps = ReachSearch.Chebyshev(cur, end);
            bool hasBlocker = p.BlockerIndex >= 0;
            string who = hasBlocker ? bodies[p.BlockerIndex].Name : null;

            if (hasBlocker && bodies[p.BlockerIndex].Hostile)
            {
                p.State = DashPreviewState.Shove;
                p.Label = p.Steps > 0 ? $"Dash: para antes de {who} e empurra ({p.Steps} de {p.MaxSteps})"
                                      : $"Dash: {who} está na frente, você não anda e só empurra";
            }
            else if (end == cur)
            {
                p.State = DashPreviewState.Blocked;
                p.Label = hasBlocker ? $"{who} está na frente: o Dash não sai do lugar" : "Sem espaço para o Dash";
            }
            else if (hasBlocker)
            {
                p.State = DashPreviewState.Short;
                p.Label = $"Dash: para antes de {who}, do seu time ({p.Steps} de {p.MaxSteps})";
            }
            else if (end != aim)
            {
                p.State = DashPreviewState.Short;
                p.Label = trace.Stop == DashStop.Step
                    ? $"Dash: parede ou degrau alto na frente, para aqui ({p.Steps} de {p.MaxSteps})"
                    : $"Dash: o caminho fecha, para aqui ({p.Steps} de {p.MaxSteps})";
            }
            else
            {
                p.State = DashPreviewState.Ok;
                p.Label = $"Dash: {p.Steps} de {p.MaxSteps} células";
            }
            return p;
        }

        /// <summary>Onde e por que o Dash para, pela DashRule, com os corpos da lista. Mirado além do alcance ele anda até onde dá, como na regra.</summary>
        public static DashTrace DashEnd(Vector2Int cur, Vector2Int aim, int fp, int reach, IReadOnlyList<PlanBody> bodies, int myIndex,
                                         Func<Vector2Int, bool> inBounds, Func<Vector2Int, int> avgHeight, int maxStepClimb) =>
            DashRule.Trace(cur, aim, fp, reach, new PreviewDashWorld(bodies, myIndex, inBounds, avgHeight, maxStepClimb));

        /// <summary>O mundo do Dash na prévia: os corpos da lista (anchor atual) e callbacks do terreno.</summary>
        private sealed class PreviewDashWorld : IDashWorld
        {
            private readonly IReadOnlyList<PlanBody> _bodies;
            private readonly int _me;
            private readonly Func<Vector2Int, bool> _inBounds;
            private readonly Func<Vector2Int, int> _avgHeight;

            public PreviewDashWorld(IReadOnlyList<PlanBody> bodies, int me, Func<Vector2Int, bool> inBounds, Func<Vector2Int, int> avgHeight, int maxStepClimb)
            { _bodies = bodies; _me = me; _inBounds = inBounds; _avgHeight = avgHeight; MaxStepClimb = maxStepClimb; }

            public int MaxStepClimb { get; }

            public int BodyAt(Vector2Int anchor, int fp)
            {
                int n = _bodies != null ? _bodies.Count : 0;
                for (int i = 0; i < n; i++)
                    if (i != _me && GridManager.FootprintsOverlap(_bodies[i].Anchor, _bodies[i].Size, anchor, fp)) return i;
                return -1;
            }

            public bool CellFree(Vector2Int anchor, int fp) => _inBounds == null || _inBounds(anchor);
            public int AvgHeight(Vector2Int anchor, int fp) => _avgHeight != null ? _avgHeight(anchor) : 0;
        }

        /// <summary>
        /// Prévia do Passo do vento: destino livre = é ali; ocupado = reaparece no livre mais perto dentro do alcance. A conta é a da regra
        /// (<see cref="WindRule.Landing"/>); <paramref name="top"/> diz se o lugar é o alto de algo: mirando no chão, o chão vem antes.
        /// </summary>
        public static DashPreview Teleport(string spellName, Vector2Int cur, Vector2Int aim, int fp, int reach,
                                           IReadOnlyList<PlanBody> bodies, int myIndex,
                                           Func<Vector2Int, bool> inBounds = null, Func<Vector2Int, bool> top = null)
        {
            var p = new DashPreview { Aim = aim, End = aim, MaxSteps = reach, BlockerIndex = -1 };
            p.Steps = ReachSearch.Chebyshev(cur, aim);
            if (aim == cur)
            {
                p.State = DashPreviewState.Here;
                p.Label = "Você já está aqui";
                return p;
            }
            if (ReachSearch.Chebyshev(cur, aim) > reach)
            {
                p.State = DashPreviewState.TooFar;
                p.Label = $"Longe demais ({p.Steps} de {p.MaxSteps})";
                return p;
            }

            int n = bodies != null ? bodies.Count : 0;
            int Occupant(Vector2Int a)
            {
                for (int i = 0; i < n; i++)
                    if (i != myIndex && GridManager.FootprintsOverlap(bodies[i].Anchor, bodies[i].Size, a, fp)) return i;
                return -1;
            }
            bool Free(Vector2Int a) => (inBounds == null || inBounds(a)) && Occupant(a) < 0;

            if (Free(aim))
            {
                p.State = DashPreviewState.Ok;
                p.Label = $"{spellName}: {p.Steps} de {p.MaxSteps} células";
                return p;
            }

            p.BlockerIndex = Occupant(aim);
            if (WindRule.Landing(cur, aim, reach, Free, a => top != null && top(a)) is Vector2Int land)
            {
                p.State = DashPreviewState.Short;
                p.End = land;
                p.Label = p.BlockerIndex >= 0
                    ? $"Em cima de {bodies[p.BlockerIndex].Name}: você reaparece no ponto livre mais perto"
                    : "Não cabe aqui: você reaparece no ponto livre mais perto";
                return p;
            }

            p.State = DashPreviewState.Blocked;
            p.Label = "Sem espaço para reaparecer";
            return p;
        }

        // ------------------------------------------------------------------ ATACAR

        /// <summary>
        /// Prévia de um golpe mirado em <paramref name="aim"/> por um corpo <paramref name="fp"/> em <paramref name="from"/>:
        /// forma real (AttackShape.Cells a partir do centro do corpo) e tiles em cada corpo (aliados contam para o aviso).
        /// <paramref name="selfIndex"/> é quem ataca em <paramref name="bodies"/> (−1 = fora da lista).
        /// Os tiles são os que valem no dano (AttackResolver.EffectiveTiles): <paramref name="shapeTiles"/> =
        /// stats.ShapeTiles de quem ataca (0 = o da arma). <paramref name="caught"/>: a altura deixa a forma pegar o corpo i? (AttackResolver.Catches; null = todos)
        /// </summary>
        public static AttackPreview Attack(WeaponDef weapon, Vector2Int from, int fp, Vector2Int aim, bool vertical, bool clamped,
                                           IReadOnlyList<PlanBody> bodies, int selfIndex, int shapeTiles = 0, Func<int, bool> caught = null)
        {
            var p = new AttackPreview
            {
                Aim = aim, Clamped = clamped, Vertical = vertical,
                Cells = AttackShape.Cells(weapon, AttackShape.Center(from, fp), aim, vertical),
                Enemies = new List<BodyHit>(), Allies = new List<BodyHit>()
            };
            if (shapeTiles <= 0) shapeTiles = AttackShape.CenteredTiles(weapon);
            int n = bodies != null ? bodies.Count : 0;
            for (int i = 0; i < n; i++)
            {
                if (i == selfIndex) continue;
                int t = AttackShape.TilesOn(p.Cells, bodies[i].Anchor, bodies[i].Size);
                if (t <= 0 || (caught != null && !caught(i))) continue;
                t = AttackResolver.EffectiveTiles(shapeTiles, bodies[i].Size, t);
                if (weapon != null && !weapon.splitAcrossShape) t = weapon.CountTiles(t);
                var hit = new BodyHit(i, bodies[i].Name, t);
                if (bodies[i].Hostile) { p.Enemies.Add(hit); p.EnemyTiles += t; }
                else { p.Allies.Add(hit); p.AllyTiles += t; }
            }
            p.Label = AttackLabel(p);
            return p;
        }

        /// <summary>
        /// Golpe na unidade <paramref name="targetIndex"/>: mira no centro dela; fora do alcance (FootprintGap &gt; reach)
        /// sai no alcance máximo na direção dela, como AttackResolver.ClampIfOutOfRange. <paramref name="reach"/> já inclui o terreno alto;
        /// <paramref name="far"/> = onde o golpe cai quando ela está longe demais (null = a conta sem relevo).
        /// </summary>
        public static AttackPreview AttackUnit(WeaponDef weapon, Vector2Int from, int fp, int reach, bool vertical,
                                               IReadOnlyList<PlanBody> bodies, int selfIndex, int targetIndex,
                                               int shapeTiles = 0, Vector2Int? far = null, Func<int, bool> caught = null)
        {
            var t = bodies[targetIndex];
            var center = AttackShape.Center(t.Anchor, t.Size);
            bool clamped = GridManager.FootprintGap(from, fp, t.Anchor, t.Size) > reach;
            var aim = clamped ? far ?? AttackResolver.ClampAim(fp, reach, from, center) : center;
            return Attack(weapon, from, fp, aim, vertical, clamped, bodies, selfIndex, shapeTiles, i => (!clamped && i == targetIndex) || caught == null || caught(i));   // o alvo do clique, ao alcance, sempre conta
        }

        /// <summary>As 5 frases da spec (§2), com nomes e tiles.</summary>
        public static string AttackLabel(AttackPreview p)
        {
            int ne = p.Enemies != null ? p.Enemies.Count : 0, na = p.Allies != null ? p.Allies.Count : 0;
            // Nomes sem artigo nem pronome: há unidades de nome feminino ("Fera de Treino").
            if (ne > 0 && na > 0)
            {
                var parts = new List<string>();
                foreach (var e in p.Enemies) parts.Add($"{e.Name} ({e.Tiles})");
                foreach (var a in p.Allies) parts.Add($"{a.Name}, do seu time ({a.Tiles})");
                return "Pega " + JoinE(parts);
            }
            if (ne > 0)
            {
                if (ne == 1) return $"Pega {p.Enemies[0].Name}: {Tiles(p.EnemyTiles)} do golpe";
                var parts = new List<string>();
                foreach (var e in p.Enemies) parts.Add($"{e.Name} ({e.Tiles})");
                return $"Pega {JoinE(parts)}: {Tiles(p.EnemyTiles)} do golpe";
            }
            if (na > 0)
            {
                if (na == 1) return $"Só pega {p.Allies[0].Name}, do seu time ({Tiles(p.AllyTiles)})";
                var parts = new List<string>();
                foreach (var a in p.Allies) parts.Add($"{a.Name} ({a.Tiles})");
                return $"Só pega o seu time: {JoinE(parts)}";
            }
            return p.Clamped ? "Fora do alcance: o golpe sai no máximo e não pega ninguém"
                             : "Golpe no vazio: não pega ninguém";
        }

        // ------------------------------------------------------------------ MAGIA

        /// <summary>
        /// Prévia de uma magia de alvo ou de área conjurada de <paramref name="from"/> (onde você estará no passo). Com
        /// <paramref name="locked"/> &gt;= 0 ela segue essa unidade; senão mira o corpo em <paramref name="tile"/>, como SpellResolver.AimCenter.
        /// <paramref name="reach"/> já inclui o terreno alto; <paramref name="held"/> = uma parede no caminho segura a magia;
        /// <paramref name="far"/> = onde ela cai se o alvo está longe demais (null = a conta sem relevo).
        /// </summary>
        public static SpellPreview Spell(SpellDef s, Vector2Int from, int fp, int reach, Vector2Int tile, int locked,
                                         IReadOnlyList<PlanBody> bodies, int selfIndex, bool held = false, Vector2Int? far = null)
        {
            var p = new SpellPreview { Cells = new List<Vector2Int>(), Hits = new List<BodyHit>(), Harmed = new List<BodyHit>(), Held = held };
            if (s == null) { p.Label = ""; return p; }
            bool onUnit = locked >= 0 && bodies != null && locked < bodies.Count;
            var center = onUnit ? AttackShape.Center(bodies[locked].Anchor, bodies[locked].Size) : tile + new Vector2Int(fp / 2, fp / 2);
            if (onUnit && locked != selfIndex) p.GapShort = OutOfRangeBy(GridManager.FootprintGap(from, fp, bodies[locked].Anchor, bodies[locked].Size), reach);
            p.Aim = p.GapShort > 0 || (onUnit && s.area > 0) ? far ?? SpellResolver.ClampAim(from, fp, reach, center) : center;
            Vector2Int at; int size;
            if (s.effect == SpellEffect.Heal && p.GapShort == 0) { int r = SpellResolver.AreaRadius(s); at = (onUnit ? bodies[locked].Anchor : tile) - new Vector2Int(r, r); size = (onUnit ? bodies[locked].Size : fp) + 2 * r; p.Aim = center; }   // SpellResolver.HealArea: o corpo e a área em volta dele
            else if (s.area > 0) { int r = SpellResolver.AreaRadius(s); at = p.Aim - new Vector2Int(r, r); size = 2 * r + 1; }
            else if (p.GapShort > 0) { at = p.Aim; size = 1; }
            else if (onUnit) { at = bodies[locked].Anchor; size = bodies[locked].Size; }
            else { at = tile; size = fp; }
            foreach (var c in GridManager.FootprintCellsOf(at, size)) p.Cells.Add(c);

            bool heals = s.effect == SpellEffect.Heal, lava = s.effect == SpellEffect.ZoneLava;
            for (int i = 0; bodies != null && i < bodies.Count; i++)
            {
                if (!GridManager.FootprintsOverlap(at, size, bodies[i].Anchor, bodies[i].Size)) continue;
                int t = 0; foreach (var c in p.Cells) if (GridManager.FootprintsOverlap(c, 1, bodies[i].Anchor, bodies[i].Size)) t++;
                var hit = new BodyHit(i, bodies[i].Name, t);
                if (heals ? !bodies[i].Hostile : bodies[i].Hostile) p.Hits.Add(hit); else if (lava && i != selfIndex) p.Harmed.Add(hit);
            }
            if (s.area <= 0 && p.Hits.Count > 1) p.Hits.RemoveRange(1, p.Hits.Count - 1);   // alvo único: só o primeiro, como UnitAt
            p.Good = !held && p.Harmed.Count == 0 && (p.Hits.Count > 0 || IsZone(s.effect)) && (p.GapShort == 0 || p.Hits.Count > 0);
            p.Label = SpellLabel(s, p);
            if (heals && p.Hits.Count > 0 && p.GapShort == 0) p.Label = "Cura " + JoinE(p.Hits.ConvertAll(h => h.Tiles >= bodies[h.Index].Size * bodies[h.Index].Size ? h.Name : $"{h.Name} ({h.Tiles} de {bodies[h.Index].Size * bodies[h.Index].Size})"));   // quem é pego só em parte recebe só a parte
            return p;
        }

        /// <summary>Junta à prévia os objetos que a magia pega. Só objeto na mira também vale: a magia não sai "no vazio" se fere algum.</summary>
        public static SpellPreview WithBlocks(SpellDef s, SpellPreview p, List<BlockGuess> blocks)
        {
            p.Blocks = blocks; if (blocks == null || blocks.Count == 0 || p.Held) return p;
            bool alone = p.Hits.Count == 0 && p.Harmed.Count == 0 && p.GapShort == 0 && !IsZone(s.effect);
            if (!alone) { p.Label += " · " + BlocksShort(blocks); return p; }
            p.Good = blocks.Exists(b => b.Damage > 0); p.Label = BlocksAlone(blocks); return p;
        }

        /// <summary>"Árvore: tira 18 e Crista (2): tira 9": os iguais entram uma vez, com a conta.</summary>
        private static string BlocksShort(List<BlockGuess> blocks)
        {
            var keys = new List<(string name, string what)>(); var many = new List<int>();
            foreach (var b in blocks)
            {
                var k = (b.Label, b.Damage < 0 ? "não fere" : b.Falls ? "cai" : $"tira {b.Damage}"); int i = keys.IndexOf(k);
                if (i < 0) { keys.Add(k); many.Add(1); } else many[i]++;
            }
            var parts = new List<string>(); for (int i = 0; i < keys.Count; i++) parts.Add($"{keys[i].name}{(many[i] > 1 ? $" ({many[i]})" : "")}: {keys[i].what}");
            return JoinE(parts);
        }

        private static string BlocksAlone(List<BlockGuess> blocks)
        {
            var b = blocks[0]; string life = $"{b.TheLabel} ({b.Hp}/{b.Max})";
            if (blocks.TrueForAll(o => o.Damage < 0))
            { var names = new List<string>(); foreach (var o in blocks) if (!names.Contains(o.TheLabel)) names.Add(o.TheLabel); return $"Não fere {JoinE(names)}: esse elemento fortalece"; }
            if (blocks.Count > 1) return BlocksShort(blocks);
            if (b.Falls) return $"{char.ToUpperInvariant(b.FellVerb[0])}{b.FellVerb.Substring(1)} {life}";
            return b.Burns ? $"Queima {life}: tira {b.Damage} e deixa em chamas" : $"Racha {life}: tira {b.Damage}";
        }

        private static bool IsZone(SpellEffect fx) => fx == SpellEffect.ZoneLava || fx == SpellEffect.ZoneMud || fx == SpellEffect.ZoneSteam || fx == SpellEffect.ZoneSandstorm;

        /// <summary>A frase da magia mirada, no mesmo jeito das do golpe.</summary>
        public static string SpellLabel(SpellDef s, SpellPreview p)
        {
            if (p.Held) return "Parede no caminho: a magia para ali";
            string Names(List<BodyHit> l, bool tiles) { var parts = new List<string>(); foreach (var h in l) parts.Add(tiles ? $"{h.Name} ({h.Tiles})" : h.Name); return JoinE(parts); }
            string far = p.GapShort > 0 ? $"Fora do alcance (faltam {p.GapShort})" : null;
            if (IsZone(s.effect))
            {
                int side = 2 * SpellResolver.AreaRadius(s) + 1; string zone = $"{s.displayName} em {side}×{side} por {SpellResolver.DurationText(s)}";
                if (p.Harmed.Count > 0) return $"{zone}: cuidado, também fere {Names(p.Harmed, false)}, do seu time";
                if (far != null) return p.Hits.Count > 0 ? $"{far}: {zone}, pega só a ponta de {Names(p.Hits, false)}" : $"{far}: sai no ponto mais perto e não pega ninguém";
                return p.Hits.Count > 0 ? $"{zone}: pega {Names(p.Hits, false)}" : zone;
            }
            if (p.Hits.Count == 0)
                return far != null ? $"{far}: a magia sai no ponto mais perto e não pega ninguém" : s.effect == SpellEffect.Heal ? "Não cura ninguém: só o seu time na área" : "Magia no vazio: não pega ninguém";
            string verb = s.effect == SpellEffect.Heal ? "Cura" : s.effect == SpellEffect.DrainMana ? "Drena a Mana de" : "Pega";
            string who = s.area > 0 && s.effect != SpellEffect.Heal ? p.Hits.Count == 1 ? $"{p.Hits[0].Name}: {Tiles(p.Hits[0].Tiles)} da área" : Names(p.Hits, true) : Names(p.Hits, false);
            string extra = s.effect == SpellEffect.CancelMove ? " e corta o passo" : s.pushTiles > 0 ? " e empurra" : s.appliesStatus == "Burning" ? " e deixa queimando" : s.appliesStatus == "Soaked" ? " e encharca" : "";
            return (far != null ? $"{far}, mas ainda pega " : verb + " ") + who + extra;
        }

        /// <summary>
        /// A frase da Rajada: até onde o alvo vai, em que bate e quem mais o vento leva. Cada número é um dano a mais: o do alvo, e na lista do Furacão o que
        /// cada um leva além dele. <paramref name="into"/>: em que ele bateu, com artigo; <paramref name="off"/>: de cima do que caiu (null = de nada);
        /// <paramref name="spikes"/>: espinhos da Muralha, somados à batida.
        /// </summary>
        public static string PushLabel(SpellPreview p, IReadOnlyList<PlanBody> bodies, int main, Vector2Int from, int fp, bool pull, Func<PushMove, string> into, Func<PushMove, string> off, Func<PushMove, int> spikes)
        {
            string head = (p.GapShort > 0 ? $"Fora do alcance (faltam {p.GapShort}), mas ainda pega " : "Pega ") + bodies[main].Name; var tail = new List<string>(); int also = 0;
            foreach (var m in p.Pushes)
            {
                int hurt = m.Crash + spikes(m); if (m.Who != main) { if (m.Struck == main) also += m.Crash; continue; }
                string top = off(m), go = m.Cells == 0 ? null : top != null ? $"derruba d{top}" : $"{(pull ? "puxa" : "empurra")} {m.Cells} casa{(m.Cells == 1 ? "" : "s")}";
                if (m.Crash > 0)
                {
                    string at = m.Struck < 0 ? $"bate contra {into(m)}: +{hurt} de dano" : bodies[m.Struck].Hostile ? $"bate em {bodies[m.Struck].Name}: +{hurt} nos dois" : $"bate em {bodies[m.Struck].Name}, do seu time: +{hurt} em {bodies[main].Name}";
                    head += go == null ? $" e {at}" : $", {go} e {at}";
                }
                else if (go == null) head += m.Stop == PushStop.Edge ? ": já está na beira e não sai" : pull && GridManager.FootprintGap(m.To, m.Fp, from, fp) <= 1 ? ": já encosta em você" : " e não sai do lugar";
                else head += $" e {go}" + (m.Stop == PushStop.Edge ? ": para na beira" : pull && top == null && GridManager.FootprintGap(m.To, m.Fp, from, fp) <= 1 ? ": encosta em você" : "") + (hurt > 0 ? $", +{hurt} dos espinhos" : "");
            }
            foreach (var m in p.Pushes)
            {
                if (m.Who == main) continue; int hurt = m.Crash + spikes(m); foreach (var o in p.Pushes) if (o.Who != main && o.Struck == m.Who) hurt += o.Crash;
                tail.Add(bodies[m.Who].Name + (hurt > 0 ? $" (+{hurt})" : ""));
            }
            return head + (tail.Count > 0 ? $" · leva também {JoinE(tail)}" : "") + (also > 0 ? $" · {bodies[main].Name}: mais {also}" : "");
        }

        /// <summary>O fim da frase do Passo do vento com Onda: quem ela empurra e quantas casas. <paramref name="off"/> e <paramref name="spikes"/>: como em <see cref="PushLabel"/>.</summary>
        public static string WaveLabel(List<PushMove> pushes, IReadOnlyList<PlanBody> bodies, Func<PushMove, string> off, Func<PushMove, int> spikes)
        {
            if (pushes == null) return "";
            if (pushes.Count == 0) return " · a Onda não pega ninguém";
            var far = new List<string>(); var down = new List<string>(); var stuck = new List<string>();
            foreach (var m in pushes)
            {
                int sp = spikes(m), d = sp + m.Crash;   // m.Crash da Onda já é dano (PlanSimulator.Wave)
                string who = bodies[m.Who].Name, hurt = d <= 0 ? "" : $" (+{d} {(m.Crash > 0 && sp > 0 ? "da batida e dos espinhos" : m.Crash > 0 ? "da batida" : "dos espinhos")})";
                if (m.Cells == 0) stuck.Add(who + hurt); else if (off(m) is string top) down.Add($"{who} d{top}{hurt}"); else far.Add($"{who} {m.Cells} casa{(m.Cells == 1 ? "" : "s")}{hurt}");
            }
            var parts = new List<string>(); if (far.Count > 0) parts.Add("empurra " + JoinE(far)); if (down.Count > 0) parts.Add("derruba " + JoinE(down));
            if (stuck.Count > 0) parts.Add((parts.Count == 0 ? $"pega {JoinE(stuck)}, que" : JoinE(stuck)) + (stuck.Count == 1 ? " não sai do lugar" : " não saem do lugar"));
            return " · a Onda " + string.Join("; ", parts);
        }

        /// <summary>Etiqueta do alvo mais perto com uma magia armada.</summary>
        public static string SpellRangeLabel(int gap, int reach) => gap <= reach ? "No alcance" : $"Fora do alcance: a magia sai no ponto mais perto (faltam {OutOfRangeBy(gap, reach)})";

        /// <summary>Quantas células faltam para o alvo entrar no alcance (0 = já está).</summary>
        public static int OutOfRangeBy(int gap, int reach) => Mathf.Max(0, gap - reach);

        /// <summary>Etiqueta da pegada do inimigo com Atacar armado: no alcance ou quanto falta.</summary>
        public static string TargetRangeLabel(int gap, int reach) =>
            gap <= reach ? "No alcance" : $"Fora do alcance: o golpe sai no máximo (faltam {OutOfRangeBy(gap, reach)})";

        /// <summary>Sufixo da etiqueta do golpe mirado: " · golpe horizontal (R gira)".</summary>
        public static string SwingSuffix(bool vertical) => vertical ? " · golpe vertical (R gira)" : " · golpe horizontal (R gira)";

        private static string Tiles(int n) => n == 1 ? "1 tile" : $"{n} tiles";

        private static string JoinE(List<string> parts)
        {
            if (parts.Count == 0) return "";
            if (parts.Count == 1) return parts[0];
            return string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " e " + parts[parts.Count - 1];
        }

        // ------------------------------------------------------------------ CORPOS

        /// <summary>
        /// Corpos vivos de <paramref name="units"/> na ordem dela, pelo anchor ATUAL. <paramref name="myIndex"/> = índice
        /// de <paramref name="me"/> na lista devolvida (−1 se não está). Hostil = inimigo de <paramref name="me"/>.
        /// </summary>
        public static List<PlanBody> Bodies(IEnumerable<Unit> units, Unit me, out int myIndex)
        {
            var list = new List<PlanBody>();
            myIndex = -1;
            if (units == null) return list;
            foreach (var u in units)
            {
                if (u == null || u.IsDead) continue;
                if (u == me) myIndex = list.Count;
                list.Add(new PlanBody(u.anchor, u.stats.Footprint, u.unitName, me != null && u != me && u.IsHostileTo(me)) { Id = UnitRegistry.GetId(u) });
            }
            return list;
        }
    }
}
