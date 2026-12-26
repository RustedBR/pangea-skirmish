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
        public PlanBody(Vector2Int anchor, int size, string name, bool hostile)
        { Anchor = anchor; Size = Mathf.Max(1, size); Name = name; Hostile = hostile; }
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
            var trace = DashRule.Trace(cur, aim, fp, reach, new PreviewDashWorld(bodies, myIndex, inBounds, avgHeight, maxStepClimb));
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
        /// Prévia do Passo do vento: destino livre = é ali; ocupado = reaparece no livre mais perto dentro do
        /// alcance (mesma busca em anéis do SpellResolver, SpellEffect.Teleport).
        /// </summary>
        public static DashPreview Teleport(string spellName, Vector2Int cur, Vector2Int aim, int fp, int reach,
                                           IReadOnlyList<PlanBody> bodies, int myIndex,
                                           Func<Vector2Int, bool> inBounds = null)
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
            for (int r = 1; r <= 24; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                        var c = aim + new Vector2Int(dx, dy);
                        if (ReachSearch.Chebyshev(cur, c) > reach || !Free(c)) continue;
                        p.State = DashPreviewState.Short;
                        p.End = c;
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
        /// stats.ShapeTiles de quem ataca (0 = o da arma).
        /// </summary>
        public static AttackPreview Attack(WeaponDef weapon, Vector2Int from, int fp, Vector2Int aim, bool vertical, bool clamped,
                                           IReadOnlyList<PlanBody> bodies, int selfIndex, int shapeTiles = 0)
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
                if (t <= 0) continue;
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
        /// sai no alcance máximo na direção dela, como AttackResolver.ClampIfOutOfRange.
        /// </summary>
        public static AttackPreview AttackUnit(WeaponDef weapon, Vector2Int from, int fp, int reach, bool vertical,
                                               IReadOnlyList<PlanBody> bodies, int selfIndex, int targetIndex,
                                               int shapeTiles = 0)
        {
            var t = bodies[targetIndex];
            var center = AttackShape.Center(t.Anchor, t.Size);
            bool clamped = GridManager.FootprintGap(from, fp, t.Anchor, t.Size) > reach;
            var aim = clamped ? AttackResolver.ClampAim(fp, reach, from, center) : center;
            return Attack(weapon, from, fp, aim, vertical, clamped, bodies, selfIndex, shapeTiles);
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
                list.Add(new PlanBody(u.anchor, u.stats.Footprint, u.unitName, me != null && u != me && u.IsHostileTo(me)));
            }
            return list;
        }
    }
}
