using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    // ─────────────────────────────────────────────────────────────────────────────
    // Pós-batalha em tempo real (2026-12-27, Marcus): "uma parte em que a fase de planejamento e ação acontecem ao mesmo
    // tempo, os jogadores podem colocar duas ações e se mexer por aí ao mesmo tempo".
    //
    // Regras puras (sem Unity além de Vector2Int/Mathf), testadas em ExploreRulesTests. Quem usa:
    //   PlacementSync.Explore (host decide destino e ordem das ações) e RoundManager.Explore (toda máquina executa).
    // ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// O que uma ação da exploração faz (2026-12-27, Marcus: "na exploration você vai ter duas ações, mas vai poder castar magia e
    /// ataques como numa batalha normal [...] mexer no inventário, falar, abrir o baú, interagir com o ambiente vão ser ações que você
    /// pode colocar só durante a exploration"). Valores fixos: vão pela rede como int; novos entram no fim.
    /// </summary>
    public enum ExploreKind { None = 0, Walk = 1, OpenChest = 2, Attack = 3, Spell = 4, Talk = 5, Interact = 6, Rest = 7, Inventory = 8, Shake = 9 }

    /// <summary>Uma ordem do jogador.</summary>
    public struct ExploreOrder
    {
        public ExploreKind Kind;
        /// <summary>Walk: âncora pedida (já centrada no clique). OpenChest: âncora do baú. Attack/Spell/Interact: célula mirada.</summary>
        public Vector2Int Target;
        /// <summary>Talk: índice da frase pronta (<see cref="ExploreRules.Phrases"/>). Shake: id da unidade do outro jogador. Spell: incrementos (SpellBoosts).</summary>
        public int Param;
        /// <summary>Spell: id do catálogo.</summary>
        public string SpellId;

        /// <summary>Spell de cura: a unidade do outro jogador mirado (0 = ninguém).</summary>
        public uint Who;

        public ExploreOrder(ExploreKind kind, Vector2Int target, int param = 0, string spellId = null, uint who = 0)
        { Kind = kind; Target = target; Param = param; SpellId = spellId; Who = who; }
    }

    /// <summary>
    /// Fila de UM jogador no pós-batalha: no máximo duas ações, a que está acontecendo e a próxima.
    /// Enquanto a primeira roda, o jogador já escolhe a segunda; um clique novo troca a segunda.
    /// Quem guarda a fila oficial é o host (PlacementSync); as outras máquinas só mostram.
    /// </summary>
    public class ExploreQueue
    {
        public const int MaxActions = 2;

        public ExploreOrder? Running { get; private set; }
        public ExploreOrder? Waiting { get; private set; }
        public int Count => (Running.HasValue ? 1 : 0) + (Waiting.HasValue ? 1 : 0);

        /// <summary>Põe uma ordem. Devolve true se ela começa agora (não havia nada rodando).
        /// Com a fila cheia, a ordem nova toma o lugar da próxima. <see cref="ExploreKind.None"/> só limpa a próxima.</summary>
        public bool Push(ExploreOrder o)
        {
            if (o.Kind == ExploreKind.None) { Waiting = null; return false; }
            if (!Running.HasValue) { Running = o; return true; }
            Waiting = o;
            return false;
        }

        /// <summary>
        /// A ação que rodava terminou. Se o trecho não chegou ao destino (<paramref name="arrived"/> = false) e o jogador
        /// não pediu outra coisa, a mesma ordem continua sozinha. Devolve true se há uma ação para começar.
        /// </summary>
        public bool Advance(bool arrived)
        {
            var cur = Running;
            Running = Waiting;
            Waiting = null;
            if (!Running.HasValue && !arrived && cur.HasValue) Running = cur;
            return Running.HasValue;
        }

        /// <summary>A ação da vez não pôde começar (sem caminho, lugar tomado): passa para a próxima.</summary>
        public bool Drop() { Running = Waiting; Waiting = null; return Running.HasValue; }

        public void ClearWaiting() => Waiting = null;
        public void Clear() { Running = null; Waiting = null; }
    }

    public static class ExploreRules
    {
        /// <summary>Quanto dura UMA ação da exploração, em segundos (o mesmo "1 ação" da fila da batalha).</summary>
        public const float ActionSeconds = 1f;
        /// <summary>Ação que custa mais do que isto prende o personagem: a próxima só entra na fila quando ela terminar.</summary>
        public const int LockAbove = 3;
        /// <summary>Descansar: "8 horas" no jogo. Sem relógio de dia e noite ainda, vale 8 ações (8 s) e prende o personagem.
        /// Quando houver relógio, é aqui que as horas passam (RestHours).</summary>
        public const int RestHours = 8;
        public static int RestCost => RestHours;
        /// <summary>Frases prontas da ação Falar (aparecem sobre o personagem para todos).</summary>
        public static readonly string[] Phrases =
            { "Aqui!", "Vem cá!", "Tem item no baú.", "Vou descansar.", "Vamos avançar?", "Boa luta!" };

        /// <summary>A ação acontece onde o personagem está (sem andar antes)?</summary>
        public static bool InPlace(ExploreKind k) =>
            k == ExploreKind.Attack || k == ExploreKind.Spell || k == ExploreKind.Talk || k == ExploreKind.Rest || k == ExploreKind.Inventory;

        /// <summary>Custo em ações que prende (mais de <see cref="LockAbove"/>).</summary>
        public static bool Locks(int cost) => cost > LockAbove;

        /// <summary>Segundos de uma ação parada que custa <paramref name="cost"/> ações.</summary>
        public static float ActSeconds(int cost) => Mathf.Max(1, cost) * ActionSeconds;

        public static string Phrase(int i) => Phrases[Mathf.Clamp(i, 0, Phrases.Length - 1)];

        /// <summary>Lado do baú em células (o baú ocupa ChestFootprint × ChestFootprint).</summary>
        public const int ChestFootprint = 3;
        /// <summary>Quantas células de folga entre o corpo e o baú ainda contam como "do lado".</summary>
        public const int ChestReach = 1;
        /// <summary>Raio máximo da busca por um lugar livre perto do clique.</summary>
        public const int FreeSearchRadius = 12;

        /// <summary>Casas de UM trecho (uma ação de andar): o dobro de uma andada de combate, nunca menos que 4.
        /// Destino mais longe que isso: o personagem continua sozinho no trecho seguinte, se nada mais estiver na fila.</summary>
        public static int LegTiles(int moveStep) => Mathf.Max(4, moveStep * 2);

        /// <summary>Âncora do corpo com o centro na célula apontada (mesma conta de SpawnZone.SnapAnchor).</summary>
        public static Vector2Int CenteredAnchor(Vector2Int cell, int fp)
        {
            int off = (Mathf.Max(1, fp) - 1) / 2;
            return new Vector2Int(cell.x - off, cell.y - off);
        }

        /// <summary>
        /// Alvo de magia para um clique na célula <paramref name="cell"/>, no formato da batalha (âncora de um corpo): o Dash e o Passo do vento
        /// (<paramref name="moves"/>) levam o corpo até o clique; nas outras o centro da magia é a célula clicada (SpellResolver.AimCenter soma meio corpo).
        /// </summary>
        public static Vector2Int SpellTarget(Vector2Int cell, int fp, bool moves) => moves ? CenteredAnchor(cell, fp) : cell - new Vector2Int(fp / 2, fp / 2);

        /// <summary>A âncora presa ao mapa: clicar na primeira linha ou coluna não pode virar um alvo fora dele (o Dash parava várias casas antes).</summary>
        public static Vector2Int Clamp(Vector2Int anchor, int fp, int width, int height) =>
            new Vector2Int(Mathf.Clamp(anchor.x, 0, Mathf.Max(0, width - fp)), Mathf.Clamp(anchor.y, 0, Mathf.Max(0, height - fp)));

        /// <summary>A célula que foi clicada, a partir do alvo de <see cref="SpellTarget"/>.</summary>
        public static Vector2Int SpellClicked(Vector2Int target, int fp, bool moves) =>
            target + (target - SpellTarget(target, fp, moves));

        /// <summary>
        /// Votação de descer / acampar / recuar. <paramref name="presentVotes"/>: a escolha de cada jogador que está na partida (None =
        /// ainda não escolheu); quem caiu não entra. None = falta alguém (ou não há ninguém). A maioria decide; empate na ordem
        /// Descer > Acampar > Recuar.
        /// </summary>
        public static PlacementSync.DescentChoice DescentTally(IReadOnlyList<PlacementSync.DescentChoice> presentVotes)
        {
            int d = 0, r = 0, q = 0;
            foreach (var c in presentVotes)
                if (c == PlacementSync.DescentChoice.None) return PlacementSync.DescentChoice.None;
                else if (c == PlacementSync.DescentChoice.Descend) d++;
                else if (c == PlacementSync.DescentChoice.Rest) r++;
                else q++;
            if (d + r + q == 0) return PlacementSync.DescentChoice.None;
            return q > d && q > r ? PlacementSync.DescentChoice.Retreat : r > d ? PlacementSync.DescentChoice.Rest : PlacementSync.DescentChoice.Descend;
        }

        public static bool Overlaps(Vector2Int a, int an, Vector2Int b, int bn) =>
            a.x < b.x + bn && b.x < a.x + an && a.y < b.y + bn && b.y < a.y + an;

        /// <summary>Células vazias entre dois quadrados (0 = encostados ou sobrepostos).</summary>
        public static int Gap(Vector2Int a, int an, Vector2Int b, int bn)
        {
            int dx = Mathf.Max(0, Mathf.Max(b.x - (a.x + an), a.x - (b.x + bn)));
            int dy = Mathf.Max(0, Mathf.Max(b.y - (a.y + an), a.y - (b.y + bn)));
            return Mathf.Max(dx, dy);
        }

        public static int Chebyshev(Vector2Int a, Vector2Int b) => Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));

        /// <summary>O corpo em <paramref name="anchor"/> está do lado do alvo (sem estar em cima dele)?</summary>
        public static bool InReach(Vector2Int anchor, int fp, Vector2Int target, int targetFp) =>
            InReach(anchor, fp, new RectInt(target.x, target.y, targetFp, targetFp));

        /// <summary>Igual, para um alvo retangular (tronco caído, raízes).</summary>
        public static bool InReach(Vector2Int anchor, int fp, RectInt t)
        {
            int dx = Mathf.Max(t.xMin - (anchor.x + fp), anchor.x - t.xMax), dy = Mathf.Max(t.yMin - (anchor.y + fp), anchor.y - t.yMax);
            return (dx >= 0 || dy >= 0) && Mathf.Max(dx, dy) <= ChestReach;
        }

        /// <summary>O corpo em <paramref name="anchor"/> está do lado do baú (sem estar em cima dele)?</summary>
        public static bool InChestReach(Vector2Int anchor, int fp, Vector2Int chest) => InReach(anchor, fp, chest, ChestFootprint);

        /// <summary>O clique caiu no baú ou rente a ele?</summary>
        public static bool IsChestClick(Vector2Int cell, Vector2Int chest) => Gap(cell, 1, chest, ChestFootprint) <= ChestReach;

        /// <summary>Lugares (âncoras) de onde um corpo <paramref name="fp"/>×<paramref name="fp"/> alcança o baú,
        /// do mais perto de <paramref name="from"/> para o mais longe (empate: x, depois y — igual em toda máquina).</summary>
        public static List<Vector2Int> ChestSpots(Vector2Int chest, int fp, Vector2Int from) => SpotsAround(chest, ChestFootprint, fp, from);

        /// <summary>Lugares de onde um corpo <paramref name="fp"/> alcança um alvo <paramref name="targetFp"/>×<paramref name="targetFp"/>,
        /// do mais perto de <paramref name="from"/> para o mais longe (empate: x, depois y).</summary>
        public static List<Vector2Int> SpotsAround(Vector2Int target, int targetFp, int fp, Vector2Int from) =>
            SpotsAround(new RectInt(target.x, target.y, targetFp, targetFp), fp, from);

        /// <summary>Igual, para um alvo retangular.</summary>
        public static List<Vector2Int> SpotsAround(RectInt t, int fp, Vector2Int from)
        {
            var l = new List<Vector2Int>();
            for (int x = t.xMin - fp - ChestReach; x <= t.xMax + ChestReach; x++)
                for (int y = t.yMin - fp - ChestReach; y <= t.yMax + ChestReach; y++)
                {
                    var a = new Vector2Int(x, y);
                    if (InReach(a, fp, t)) l.Add(a);
                }
            l.Sort((p, q) =>
            {
                int c = Chebyshev(p, from).CompareTo(Chebyshev(q, from));
                if (c != 0) return c;
                c = p.x.CompareTo(q.x);
                return c != 0 ? c : p.y.CompareTo(q.y);
            });
            return l;
        }

        /// <summary>O lugar que serve mais perto de <paramref name="a"/>, em anéis (ordem fixa). null = nenhum até <paramref name="maxR"/>.</summary>
        public static Vector2Int? Nearest(Vector2Int a, int maxR, System.Func<Vector2Int, bool> ok)
        {
            if (ok(a)) return a;
            for (int r = 1; r <= maxR; r++)
                for (int dx = -r; dx <= r; dx++)
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) != r) continue;
                        var c = new Vector2Int(a.x + dx, a.y + dy);
                        if (ok(c)) return c;
                    }
            return null;
        }

        /// <summary>
        /// Onde o trecho para: a casa <paramref name="legTiles"/> do caminho (ou o fim, se for antes). Se ela estiver
        /// tomada, recua no caminho até uma livre; se nenhuma antes servir, avança. −1 = nenhuma casa livre.
        /// <paramref name="route"/> vem sem a origem e com o destino (GridManager.GetMoveRoute).
        /// </summary>
        public static int LegEnd(IList<Vector2Int> route, int legTiles, System.Func<Vector2Int, bool> free)
        {
            if (route == null || route.Count == 0) return -1;
            int i = Mathf.Min(route.Count, Mathf.Max(1, legTiles)) - 1;
            for (int k = i; k >= 0; k--) if (free(route[k])) return k;
            for (int k = i + 1; k < route.Count; k++) if (free(route[k])) return k;
            return -1;
        }

        /// <summary>Segundos de um trecho de <paramref name="tiles"/> casas: anda no passo normal e corre quando é longo,
        /// sempre na mesma velocidade (sem o teto de tempo da fase de ação, que deixava andadas longas aceleradas demais).</summary>
        public static float WalkSeconds(int tiles, float walkPerTile, float runPerTile, int runFrom)
        {
            if (tiles <= 0) return 0f;
            float w = walkPerTile > 0f ? walkPerTile : 0.2f;
            float r = runPerTile > 0f ? runPerTile : w;
            float t = runFrom > 0 && tiles > runFrom ? Mathf.Max(runFrom * w, tiles * r) : tiles * w;
            return Mathf.Max(0.15f, t);
        }

        public static string Label(ExploreKind k)
        {
            switch (k)
            {
                case ExploreKind.Walk: return "Andar";
                case ExploreKind.OpenChest: return "Abrir o baú";
                case ExploreKind.Attack: return "Atacar";
                case ExploreKind.Spell: return "Magia";
                case ExploreKind.Talk: return "Falar";
                case ExploreKind.Interact: return "Interagir";
                case ExploreKind.Rest: return "Descansar";
                case ExploreKind.Inventory: return "Mexer no inventário";
                case ExploreKind.Shake: return "Dar a mão";
                default: return "—";
            }
        }
    }
}
