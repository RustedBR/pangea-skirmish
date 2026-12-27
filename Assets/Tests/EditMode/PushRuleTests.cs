// PushRuleTests.cs — só as contas do empurrão com batida (Rajada, 2026-12-27): quem o vento leva, onde cada um para e em que bate.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class PushRuleTests
{
    private static Vector2Int V(int x, int y) => new Vector2Int(x, y);
    private static PushBody B(int x, int y, uint id, bool foe = true, int fp = 4) => new PushBody { At = V(x, y), Fp = fp, Foe = foe, Id = id };
    private static PushStep Open(Vector2Int start, Vector2Int a, Vector2Int b, int fp) => PushStep.Free;
    /// <summary>Parede que ocupa tudo de x em diante.</summary>
    private static System.Func<Vector2Int, Vector2Int, Vector2Int, int, PushStep> WallAt(int x) => (start, a, b, fp) => b.x + fp > x ? PushStep.Hit : PushStep.Free;

    /// <summary>Quem conjura é sempre o corpo 0; o alvo, o 1.</summary>
    private static List<PushMove> Gust(List<PushBody> b, int cells, bool pull = false, bool gale = false, System.Func<Vector2Int, Vector2Int, Vector2Int, int, PushStep> step = null, System.Func<int, bool> covered = null)
    {
        var at = b[1]; var who = PushRule.Line(b, 0, b[0].At, b[0].Fp, 1, at.At, at.Fp, cells, pull, gale, covered ?? (i => false)); return PushRule.Blow(b, 0, b[0].At, b[0].Fp, who, cells, pull, step ?? Open);
    }

    [Test]
    public void Free_GoesAllTheWay_InAStraightLine()
    {
        var m = Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2) }, 4).Single();
        Assert.AreEqual(V(12, 10), m.To); Assert.AreEqual((4, 0, PushStop.Done, -1), (m.Cells, m.Crash, m.Stop, m.Struck)); CollectionAssert.AreEqual(new[] { V(9, 10), V(10, 10), V(11, 10), V(12, 10) }, m.Path);
        // 10 casas ao lado e 1 acima: quase reto, não a diagonal de antes
        m = Gust(new List<PushBody> { B(0, 10, 1, false), B(10, 11, 2) }, 6).Single(); Assert.AreEqual(V(16, 12), m.To); Assert.AreEqual(6, m.Path.Count);
    }

    [TestCase(20, 4, 0)] [TestCase(14, 2, 2)] [TestCase(12, 0, 4)]
    public void Wall_StopsAndHurts_OnePerMissingCell(int wall, int cells, int crash)
    {
        var m = Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2) }, 4, step: WallAt(wall)).Single(); Assert.AreEqual((cells, crash), (m.Cells, m.Crash)); Assert.AreEqual(crash > 0 ? PushStop.Wall : PushStop.Done, m.Stop); if (crash > 0) Assert.AreEqual(m.To + Vector2Int.right, m.Into);
    }

    [Test]
    public void Edge_StopsWithoutHurting()
    {
        var m = Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2) }, 4, step: (s, a, b, fp) => b.x > 9 ? PushStep.Edge : PushStep.Free).Single(); Assert.AreEqual((1, 0, PushStop.Edge), (m.Cells, m.Crash, m.Stop));
    }

    [Test]
    public void Bodies_HoldTheTarget_FoeOrAlly([Values(true, false)] bool foe)
    {
        var b = new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2), B(13, 10, 3, foe) }; var m = Gust(b, 6).Single();
        Assert.AreEqual((1, 5, PushStop.Body, 2), (m.Cells, m.Crash, m.Stop, m.Struck)); Assert.AreEqual(V(13, 10), b[2].At, "quem é atingido não sai do lugar");
    }

    [Test]
    public void TwoAtOnce_TheFoeCounts_ThenTheSmallerId()
    {
        Assert.AreEqual(3, Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 9), B(12, 7, 2, false), B(12, 13, 5) }, 4).Single().Struck);
        Assert.AreEqual(3, Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 9), B(12, 7, 7), B(12, 13, 5) }, 4).Single().Struck);
    }

    [Test]
    public void WhoWasAlreadyOverlapping_DoesNotHold()
    {
        var m = Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2), B(10, 11, 3) }, 4).Single(); Assert.AreEqual((4, 0), (m.Cells, m.Crash));
    }

    [Test]
    public void Pull_StopsGluedToTheCaster_AndNeverHurtsForThat()
    {
        var m = Gust(new List<PushBody> { B(0, 10, 1, false), B(7, 10, 2) }, 6, pull: true).Single(); Assert.AreEqual(V(4, 10), m.To); Assert.AreEqual((3, 0, PushStop.Done), (m.Cells, m.Crash, m.Stop));
        m = Gust(new List<PushBody> { B(0, 10, 1, false), B(4, 10, 2) }, 6, pull: true).Single(); Assert.AreEqual((0, 0), (m.Cells, m.Crash));
        m = Gust(new List<PushBody> { B(0, 10, 1, false), B(20, 10, 2) }, 6, pull: true).Single(); Assert.AreEqual(V(14, 10), m.To);
        m = Gust(new List<PushBody> { B(0, 10, 1, false), B(20, 10, 2), B(12, 10, 3) }, 6, pull: true).Single(); Assert.AreEqual((4, 2, 2), (m.Cells, m.Crash, m.Struck), "bater em outra coisa no caminho fere");
        m = Gust(new List<PushBody> { B(8, 10, 1, false), B(8, 10, 2) }, 6).Single(); Assert.AreEqual((0, 0), (m.Cells, m.Crash), "mesmo centro: sem direção");
    }

    [Test]
    public void Hurricane_ThreeInARow_TheLastGoesFirst()
    {
        var b = new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2), B(13, 10, 3), B(17, 10, 4) }; var r = Gust(b, 6, gale: true, step: WallAt(24));
        CollectionAssert.AreEqual(new[] { 3, 2, 1 }, r.ConvertAll(m => m.Who)); Assert.AreEqual((3, 3, PushStop.Wall), (r[0].Cells, r[0].Crash, r[0].Stop)); Assert.AreEqual((3, 3, 3), (r[1].Cells, r[1].Crash, r[1].Struck)); Assert.AreEqual((4, 2, 2), (r[2].Cells, r[2].Crash, r[2].Struck));
        b = new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2), B(13, 10, 3) }; r = Gust(b, 6, pull: true, gale: true);
        CollectionAssert.AreEqual(new[] { 1, 2 }, r.ConvertAll(m => m.Who), "puxando, o da frente primeiro"); Assert.AreEqual((V(4, 10), 0), (r[0].To, r[0].Crash)); Assert.AreEqual((V(8, 10), 1, 1), (r[1].To, r[1].Crash, r[1].Struck));
    }

    [Test]
    public void Hurricane_OnlyTakesFoesBehind_InTheLine_InReach_AndUncovered()
    {
        List<PushBody> F() => new List<PushBody> { B(0, 10, 1, false), B(10, 10, 2), B(4, 13, 3), B(16, 10, 4, false), B(16, 20, 5), B(30, 10, 6), B(15, 13, 7), B(15, 7, 8) };
        CollectionAssert.AreEquivalent(new[] { 1, 6, 7 }, Gust(F(), 4, gale: true).Select(m => m.Who), "na frente, aliado, fora da linha e longe ficam"); CollectionAssert.AreEquivalent(new[] { 1, 7 }, Gust(F(), 4, gale: true, covered: i => i == 6).Select(m => m.Who));
        CollectionAssert.AreEqual(new[] { 1 }, Gust(F(), 4).ConvertAll(m => m.Who), "sem Furacão, só o alvo"); 
        var b = F(); var at = b[1].At; b.RemoveAt(1);   // o alvo caiu com o dano: já não é corpo, e os de trás voam
        CollectionAssert.AreEquivalent(new uint[] { 7, 8 }, PushRule.Line(b, 0, b[0].At, 4, -1, at, 4, 4, false, true, i => false).Select(i => b[i].Id)); Assert.AreEqual(0, PushRule.Line(b, 0, b[0].At, 4, -1, at, 4, 4, false, false, i => false).Count);
    }

    [Test]
    public void FallingFromATop_LandsWhole_EvenWithNoStrengthLeft_OrStaysWhenThereIsNoRoom()
    {
        PushStep Top(Vector2Int start, Vector2Int a, Vector2Int b, int fp) => b.x > 8 && b.x < 12 ? PushStep.Fall : PushStep.Free;   // o alto acaba em x = 12
        var m = Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2) }, 2, step: Top).Single(); Assert.AreEqual((V(12, 10), 0), (m.To, m.Crash)); Assert.AreEqual(4, m.Path.Count);
        m = Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2) }, 6, step: Top).Single(); Assert.AreEqual(V(14, 10), m.To);
        m = Gust(new List<PushBody> { B(0, 10, 1, false), B(8, 10, 2), B(14, 10, 3) }, 6, step: Top).Single(); Assert.AreEqual((V(8, 10), 6, 2), (m.To, m.Crash, m.Struck), "embaixo ocupado: fica na beira e bate"); Assert.AreEqual(0, m.Path.Count);
    }

    /// <summary>Puxado do alto de um bloco, com gente em volta: termina inteiro, no topo ou no chão, nunca em cima de quem puxa nem de ninguém, e sem batida por causa de quem puxa.</summary>
    [Test]
    public void Fuzz_PulledFromATop_NeverEndsOnTheCaster()
    {
        var rng = new System.Random(27122026); int fell = 0, stayed = 0;
        for (int n = 0; n < 4000; n++)
        {
            int fp = rng.Next(2, 6), w = fp + rng.Next(0, 4), h = fp + rng.Next(0, 4); bool Up(Vector2Int c) => c.x >= 20 && c.x < 20 + w && c.y >= 20 && c.y < 20 + h; int Over(Vector2Int a, int size) => GridManager.FootprintCellsOf(a, size).Count(Up);
            var b = new List<PushBody>(); int count = rng.Next(2, 8);
            for (int tries = 0; b.Count < count && tries < 200; tries++) { int size = b.Count == 1 ? fp : rng.Next(1, 6); var a = b.Count == 1 ? V(20 + rng.Next(0, w - fp + 1), 20 + rng.Next(0, h - fp + 1)) : V(20 + rng.Next(-9, w + 5), 20 + rng.Next(-9, h + 5)); if ((b.Count == 1 || Over(a, size) == 0) && !b.Exists(o => GridManager.FootprintsOverlap(o.At, o.Fp, a, size))) b.Add(new PushBody { At = a, Fp = size, Foe = b.Count != 0, Id = (uint)b.Count + 1 }); }
            if (b.Count < 2) continue; int all = fp * fp;
            PushStep Step(Vector2Int s, Vector2Int x, Vector2Int y, int size) { int kx = Over(x, size), ky = Over(y, size); return ky > kx ? PushStep.Edge : ky == 0 || ky == all ? PushStep.Free : PushStep.Fall; }
            int cells = rng.Next(2, 9); var from = b[1].At; var m = Gust(b, cells, pull: true, step: Step).Single(); string at = $"sorteio {n}: corpo {fp} de {from} para {m.To}, quem puxa em {b[0].At} ({b[0].Fp})"; int k = Over(m.To, fp); Assert.IsTrue(k == 0 || k == all, at); if (k == 0) fell++; else stayed++;
            for (int i = 0; i < b.Count; i++) if (i != 1) Assert.IsFalse(GridManager.FootprintsOverlap(b[i].At, b[i].Fp, m.To, fp), $"{at}: em cima de {i}"); Assert.AreEqual(m.Cells, m.Path.Count, at); var p = m.From; foreach (var c in m.Path) { Assert.AreEqual(1, ReachSearch.Chebyshev(p, c), at); Assert.IsFalse(GridManager.FootprintsOverlap(b[0].At, b[0].Fp, c, fp), at); p = c; } Assert.AreEqual(m.To, p, at);
            if (m.Stop != PushStop.Wall && m.Stop != PushStop.Body) Assert.AreEqual(0, m.Crash, at);
        }
        Assert.Greater(fell, 800); Assert.Greater(stayed, 200);
    }

    [Test]
    public void Fuzz_EveryPathIsWhole_NobodyEndsOnAnyone_AndTheListOrderDoesNotMatter()
    {
        var rng = new System.Random(20261227);
        for (int n = 0; n < 4000; n++)
        {
            var b = new List<PushBody>(); int count = rng.Next(2, 8);
            for (int tries = 0; b.Count < count && tries < 200; tries++) { int fp = rng.Next(1, 7); var a = V(rng.Next(0, 34), rng.Next(0, 34)); if (!b.Exists(o => GridManager.FootprintsOverlap(o.At, o.Fp, a, fp))) b.Add(new PushBody { At = a, Fp = fp, Foe = b.Count == 1 || (b.Count > 1 && rng.Next(3) > 0), Id = (uint)b.Count + 1 }); }
            if (b.Count < 2) continue; var walls = new HashSet<Vector2Int>(); for (int k = 0; k < 14; k++) { var c = V(rng.Next(0, 40), rng.Next(0, 40)); if (!b.Exists(o => GridManager.InFootprint(o.At, o.Fp, c))) walls.Add(c); }
            PushStep Step(Vector2Int s, Vector2Int x, Vector2Int y, int fp) => y.x < 0 || y.y < 0 || y.x + fp > 40 || y.y + fp > 40 || GridManager.FootprintCellsOf(y, fp).Any(walls.Contains) ? PushStep.Hit : PushStep.Free;
            int cells = rng.Next(2, 11); bool pull = rng.Next(2) == 0, gale = rng.Next(2) == 0; var from = new List<PushBody>(b); var r = Gust(b, cells, pull, gale, Step);
            foreach (var m in r)
            {
                string w = $"sorteio {n}, corpo {m.Who}"; Assert.AreEqual(m.Cells, m.Path.Count, w); Assert.AreEqual(m.To, m.Path.Count > 0 ? m.Path[m.Path.Count - 1] : m.From, w); Assert.LessOrEqual(m.Cells, cells, w); Assert.AreEqual(m.Stop == PushStop.Wall || m.Stop == PushStop.Body ? cells - m.Cells : 0, m.Crash, w);
                var at = m.From; foreach (var c in m.Path) { Assert.AreEqual(1, ReachSearch.Chebyshev(at, c), w); at = c; } if (m.Stop == PushStop.Done && m.Cells < cells) Assert.IsTrue(pull && GridManager.FootprintGap(m.To, m.Fp, b[0].At, b[0].Fp) <= 1 || PushRule.Aim(b[0].At, b[0].Fp, m.From, m.Fp) == Vector2Int.zero, w);
            }
            for (int i = 0; i < b.Count; i++) for (int j = i + 1; j < b.Count; j++) Assert.IsFalse(GridManager.FootprintsOverlap(b[i].At, b[i].Fp, b[j].At, b[j].Fp), $"sorteio {n}: {i} em cima de {j}");
            // mesma lista em outra ordem, com quem conjura e o alvo nos lugares deles
            var order = Enumerable.Range(2, from.Count - 2).OrderBy(_ => rng.Next()).ToList(); var mixed = new List<PushBody> { from[0], from[1] }; mixed.AddRange(order.Select(i => from[i])); Gust(mixed, cells, pull, gale, Step);
            foreach (var x in mixed) Assert.AreEqual(b.Find(o => o.Id == x.Id).At, x.At, $"sorteio {n}: a ordem da lista mudou o resultado");
        }
    }
}
