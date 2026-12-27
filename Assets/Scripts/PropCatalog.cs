using System;
using System.Collections.Generic;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>
    /// O que um prop do cenário bloqueia (2026-12-19, Marcus: cobertura "só bloqueia").
    /// Alto: barra a passagem e segura o tiro inteiro (árvore, rocha, tronco caído).
    /// Baixo: barra só a passagem; o tiro passa por cima (raízes de borda, toco, pedra).
    /// Nenhum: decoração (samambaia).
    /// </summary>
    public enum PropBlock { None, Low, High }

    /// <summary>Um tipo de prop: modelo, tamanho no grid (W×H células) e o que ele bloqueia.</summary>
    [Serializable]
    public class PropDef
    {
        public string id;
        public string model;      // prefab em Resources/Models/Base
        public int sizeX = 1, sizeY = 1;
        public PropBlock block = PropBlock.High;
        /// <summary>Largura do modelo em relação ao footprint (1 = encosta na borda; &gt;1 a copa/raízes transbordam).</summary>
        public float fill = 1f;
        /// <summary>Quanto do modelo fica enterrado (fração da altura): pontas de raiz entrando no chão, sem pedestal.</summary>
        public float sink = 0f;
        /// <summary>Vida do prop em pontos inteiros (2026-12-20). 0 = indestrutível. Cai com golpe em tile, magia em área e tiro parado.</summary>
        public int hp = 0;
        /// <summary>Elementos que ferem em triplo e elementos que curam (2026-12-24, Marcus). Fora das duas listas: dano normal.</summary>
        public SpellElement[] weak = BlockElements.None, heals = BlockElements.None;
        /// <summary>Topo firme (Passo do vento, 2026-12-27): maior corpo que fica em cima (0 = ninguém) e onde o pé assenta no modelo, em fração da altura (só desenho).</summary>
        public int standFp = 0; public float seat = 0.95f;
        /// <summary>Níveis do topo na REGRA: o que segura o tiro, 2 patamares; o que o tiro passa por cima, 1. A altura do modelo não entra na conta.</summary>
        public int Rise => block == PropBlock.High ? 2 * HighGround.LevelsPerStep : block == PropBlock.Low ? HighGround.LevelsPerStep : 0;
        /// <summary>Madeira: acertada por Fogo e ainda de pé, queima por alguns rounds. Água apaga.</summary>
        public bool burns;
        /// <summary>Nome no rótulo de dano ("Árvore 35/60") e com artigo, para o log ("derruba a árvore").</summary>
        public string label, theLabel;
        /// <summary>Fim do rótulo e verbo do log quando ele acaba: "caiu!"/"derruba" ou "quebrou!"/"quebra".</summary>
        public string fell = "caiu!", fellVerb = "derruba";
        public string Label => string.IsNullOrEmpty(label) ? id : label;
        public string TheLabel => string.IsNullOrEmpty(theLabel) ? "o " + Label : theLabel;
    }

    /// <summary>
    /// Conta de elemento em objeto e crista (2026-12-24, Marcus): fraco = 3× o dano; resistente = o dano vira cura; o resto fere normal.
    /// Magia de dois elementos: basta um ser fraqueza para ferir em triplo.
    /// </summary>
    public static class BlockElements
    {
        public static readonly SpellElement[] None = new SpellElement[0];
        public const int WeakTimes = 3;
        public const int BurnRounds = 3, BurnDamage = 3;

        /// <summary>Dano com sinal: positivo fere, negativo cura.</summary>
        public static int Signed(int dmg, SpellElement[] attack, SpellElement[] weak, SpellElement[] heals)
        {
            dmg = Mathf.Max(1, dmg);
            if (Any(attack, weak)) return dmg * WeakTimes;
            return Any(attack, heals) ? -dmg : dmg;
        }

        /// <summary>
        /// Parede do mapa e Muralha (2026-12-26, Marcus): Ar tira o triplo, Terra conserta e, no mesmo round, Fogo e Água um depois do outro racham
        /// a pedra (o segundo tira o triplo). <paramref name="heat"/>: 0 normal, 1 quente, 2 molhada; muda aqui e zera no fim do round.
        /// </summary>
        public static readonly SpellElement[] StoneWeak = { SpellElement.Air }, StoneHeals = { SpellElement.Earth };
        public static int Stone(int dmg, SpellElement[] attack, ref int heat)
        {
            bool fire = Has(attack, SpellElement.Fire), water = Has(attack, SpellElement.Water); int s = Signed(dmg, attack, StoneWeak, StoneHeals); if (fire == water) return s;
            bool shock = heat == (fire ? 2 : 1); heat = shock ? 0 : fire ? 1 : 2; return shock && s <= Mathf.Max(1, dmg) ? Mathf.Max(1, dmg) * WeakTimes : s;
        }

        public static bool Has(SpellElement[] list, SpellElement e) => list != null && Array.IndexOf(list, e) >= 0;

        private static bool Any(SpellElement[] a, SpellElement[] b)
        {
            if (a == null || b == null) return false;
            foreach (var e in a) if (Array.IndexOf(b, e) >= 0) return true;
            return false;
        }
    }

    /// <summary>Um prop posto no mapa: canto do footprint (âncora, igual às unidades) e giro de 90° (0–3).</summary>
    [Serializable]
    public class PropPlacement
    {
        public string id;
        public int x, y;
        public int rot;

        public PropPlacement() { }
        public PropPlacement(string id, int x, int y, int rot = 0) { this.id = id; this.x = x; this.y = y; this.rot = rot & 3; }
        public Vector2Int Anchor => new Vector2Int(x, y);
        public PropPlacement Shifted(int dx, int dy) => new PropPlacement(id, x + dx, y + dy, rot);

        /// <summary>Tamanho no grid com o giro aplicado (giro ímpar troca largura e profundidade).</summary>
        public Vector2Int Size
        {
            get
            {
                var d = PropCatalog.Get(id);
                int sx = d != null ? d.sizeX : 1, sy = d != null ? d.sizeY : 1;
                return (rot & 1) == 0 ? new Vector2Int(sx, sy) : new Vector2Int(sy, sx);
            }
        }

        public bool Covers(int cx, int cy)
        {
            var s = Size;
            return cx >= x && cy >= y && cx < x + s.x && cy < y + s.y;
        }
    }

    /// <summary>
    /// Linha de tiro (2026-12-19): reta do centro de quem atira ao centro do alvo; a primeira célula de prop Alto fora
    /// dos dois corpos segura o tiro inteiro. A mesma conta serve ao golpe, à magia, à prévia e à IA (SimTerrain).
    /// </summary>
    public static class ShotLine
    {
        public static Vector2Int? Blocked(Func<int, int, bool> blocksShot, Vector2Int fromAnchor, int fromFp, Vector2Int toAnchor, int toFp)
        {
            if (blocksShot == null) return null;
            Vector2Int a = AttackShape.Center(fromAnchor, fromFp), b = AttackShape.Center(toAnchor, toFp);
            foreach (var c in SpellField.LineCells(a, b, includeEnds: false))
            {
                if (Inside(c, fromAnchor, fromFp) || Inside(c, toAnchor, toFp)) continue;
                if (blocksShot(c.x, c.y)) return c;
            }
            return null;
        }

        /// <summary>
        /// Terreno também segura: célula pelo menos <see cref="WallShotRise"/> níveis acima de quem atira E do alvo
        /// (parede de terreno, mesa entre dois planos). Atirar de cima para baixo ou de baixo para cima num penhasco
        /// não conta — a borda fica na altura de um dos dois.
        /// </summary>
        public const int WallShotRise = 4;

        /// <param name="tile">A mira é a célula, sem corpo nela: conta o chão, não o alto do objeto que a cobre.</param>
        public static Vector2Int? Blocked(GridManager grid, Vector2Int fromAnchor, int fromFp, Vector2Int toAnchor, int toFp, bool tile = false)
        {
            if (grid == null) return null;
            var b = AttackShape.Center(toAnchor, toFp);
            // A altura é a dos pés (2026-12-27): quem está em cima de um objeto atira do alto dele, e o próprio apoio não segura o tiro.
            int hi = Mathf.Max(grid.FeetLevel(fromAnchor, fromFp), tile ? grid.GetHeight(b.x, b.y) : grid.FeetLevel(toAnchor, toFp)), top = hi + WallShotRise;
            var mine = grid.PerchOf(fromAnchor, fromFp); var his = tile ? null : grid.PerchOf(toAnchor, toFp);
            bool Holds(Vector2Int c) => grid.BlocksShot(c) && !(mine != null && mine.Covers(c.x, c.y)) && !(his != null && his.Covers(c.x, c.y));
            // Muralha (2026-12-26): segura o que é mais baixo que ela. Com um dos dois em cima de uma, vale a regra comum: a própria parede não atrapalha quem está nela.
            int wall = grid.AnyWall && grid.WallUnder(fromAnchor, fromFp) + grid.WallUnder(toAnchor, toFp) == 0 ? hi + 1 : top;
            return Blocked((x, y) => { var c = new Vector2Int(x, y); return grid.GetHeight(x, y) >= (grid.WallAt(c) != null ? wall : top) || Holds(c); }, fromAnchor, fromFp, toAnchor, toFp);
        }

        /// <summary>
        /// Mira num objeto (2026-12-26, Marcus: "deveria ser possível tentar quebrar objetos com magias"). Devolve o que segura a magia antes
        /// dele (parede, tronco ou outra crista; null = chega) e, em <paramref name="face"/>, a célula do objeto por onde ela entra: a
        /// primeira na reta de quem conjura. O próprio objeto mirado nunca é "parede no caminho".
        /// </summary>
        public static Vector2Int? BlockedToObject(GridManager grid, Vector2Int fromAnchor, int fromFp, Vector2Int cell, out Vector2Int face)
        {
            face = cell;
            if (grid == null || !grid.TryBlockAt(cell, out var id)) return null;
            var a = AttackShape.Center(fromAnchor, fromFp); var mine = grid.PerchOf(fromAnchor, fromFp);
            int own = grid.FeetLevel(fromAnchor, fromFp) + WallShotRise, top = Mathf.Max(own, grid.GetHeight(cell.x, cell.y) + WallShotRise);
            foreach (var c in SpellField.LineCells(a, cell, includeEnds: false))
            {
                if (Inside(c, fromAnchor, fromFp)) continue;
                if (grid.TryBlockAt(c, out var other) && other.Equals(id)) { face = c; return null; }
                int h = grid.GetHeight(c.x, c.y);
                if (h >= top || (grid.BlocksShot(c) && !(mine != null && mine.Covers(c.x, c.y))) || ((grid.IsRidgeCell(c.x, c.y) || grid.WallAt(c) != null) && h >= own)) return c;
            }
            return null;
        }

        private static bool Inside(Vector2Int c, Vector2Int a, int fp) => c.x >= a.x && c.y >= a.y && c.x < a.x + fp && c.y < a.y + fp;
    }

    /// <summary>Props da Floresta Primordial (PDF do Mario, C13). Tamanhos em células (o corpo de um jogador tem 4×4).</summary>
    public static class PropCatalog
    {
        private static readonly Dictionary<string, PropDef> _defs = new Dictionary<string, PropDef>();

        private static readonly SpellElement[] Fire = { SpellElement.Fire }, Water = { SpellElement.Water }, Earth = { SpellElement.Earth },
            FireAir = { SpellElement.Fire, SpellElement.Air }, FireEarth = { SpellElement.Fire, SpellElement.Earth };

        static PropCatalog()
        {
            // A laje de musgo da base foi cortada no Blender; o resto das raízes afunda um pouco no chão.
            // Colisão 4×4 = tronco e começo das raízes (2026-12-19, Marcus: "colisão poderia ser um pouco menor");
            // o visual segue do tamanho de antes (6 × 1,35 ≈ 8 células), com as raízes passando da área bloqueada.
            Add(new PropDef { id = "GiantTree", model = "GiantTree", sizeX = 4, sizeY = 4, block = PropBlock.High, fill = 2.0f, sink = 0.025f, standFp = 3, seat = 0.90f, hp = 30, weak = Fire, heals = Water, burns = true, label = "Árvore", theLabel = "a árvore" });

            // Vida ÷ 2 (2026-12-25, Marcus: ÷ 4 caía de um golpe) e elementos (2026-12-24): fraqueza = dano triplo, resistência = cura. Arma não tem elemento: sempre fere.
            // 2026-12-24: os outros objetos da arte do Mario. Quem segura o tiro tem pelo menos 2/3 da altura de um personagem;
            // quem deixa o tiro passar não chega à metade.
            Add(new PropDef { id = "HollowTree", model = "HollowTree", sizeX = 5, sizeY = 5, block = PropBlock.High, fill = 1.9f, sink = 0.006f, standFp = 3, seat = 0.93f, hp = 40, weak = FireAir, heals = Water, burns = true, label = "Árvore oca", theLabel = "a árvore oca" });
            Add(new PropDef { id = "FallenLog", model = "FallenLog", sizeX = 8, sizeY = 3, block = PropBlock.High, fill = 1.08f, sink = 0.06f, standFp = 3, seat = 0.67f, hp = 20, weak = Fire, heals = Water, burns = true, label = "Tronco", theLabel = "o tronco", fell = "quebrou!", fellVerb = "quebra" });
            Add(new PropDef { id = "MossBoulder", model = "MossRock", sizeX = 4, sizeY = 4, block = PropBlock.High, fill = 1.05f, sink = 0.16f, standFp = 4, seat = 0.96f, hp = 40, weak = Earth, heals = FireAir, label = "Pedregulho", theLabel = "o pedregulho", fell = "quebrou!", fellVerb = "quebra" });
            Add(new PropDef { id = "MossRock", model = "MossRock", sizeX = 3, sizeY = 3, block = PropBlock.High, fill = 1.08f, sink = 0.10f, standFp = 3, seat = 0.95f, hp = 28, weak = Earth, heals = FireAir, label = "Rocha", theLabel = "a rocha", fell = "quebrou!", fellVerb = "quebra" });
            Add(new PropDef { id = "SmallRock", model = "MossRock", sizeX = 2, sizeY = 2, block = PropBlock.Low, fill = 1.1f, sink = 0.30f, standFp = 2, seat = 0.93f, hp = 10, weak = Earth, heals = Fire, label = "Pedra", theLabel = "a pedra", fell = "quebrou!", fellVerb = "quebra" });
            Add(new PropDef { id = "EdgeRoots", model = "EdgeRoots", sizeX = 7, sizeY = 3, block = PropBlock.Low, fill = 1.1f, sink = 0.14f, standFp = 3, seat = 0.80f, hp = 16, weak = FireEarth, heals = Water, burns = true, label = "Raízes", theLabel = "as raízes", fell = "quebraram!", fellVerb = "quebra" });
            Add(new PropDef { id = "Stump", model = "Stump", sizeX = 4, sizeY = 4, block = PropBlock.Low, fill = 1.35f, sink = 0.03f, standFp = 4, seat = 0.98f, hp = 18, weak = Fire, heals = Water, burns = true, label = "Toco", theLabel = "o toco", fell = "quebrou!", fellVerb = "quebra" });
            Add(new PropDef { id = "Fern", model = "Fern", sizeX = 2, sizeY = 2, block = PropBlock.None, fill = 1.6f, sink = 0.01f, label = "Samambaia", theLabel = "a samambaia" });
        }

        private static void Add(PropDef d) => _defs[d.id] = d;

        /// <summary>Registra (ou troca) um tipo de prop em tempo de execução: testes e props novos antes de irem ao catálogo.</summary>
        public static void Register(PropDef d) { if (d != null && !string.IsNullOrEmpty(d.id)) _defs[d.id] = d; }

        public static PropDef Get(string id) => id != null && _defs.TryGetValue(id, out var d) ? d : null;

        public static IEnumerable<PropDef> All => _defs.Values;
    }
}
