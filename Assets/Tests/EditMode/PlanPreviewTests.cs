using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>
/// Redesenho do planejamento, etapa 1: estados e etiquetas das prévias de Andar e de Atacar (PlanPreview)
/// e o ClampAim puro preso ao ClampAim da resolução.
/// </summary>
public class PlanPreviewTests
{
    private static readonly Vector2Int Cur = new Vector2Int(17, 9);
    private const int Fp = 4, Reach = 8;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        RuntimeMultiplayerSession.IsMultiplayer = false;
    }

    /// <summary>O cenário do protótipo: você, o Atacante (inimigo) e o Protegido (aliado), corpos 4×4.</summary>
    private static List<PlanBody> Scene() => new List<PlanBody>
    {
        new PlanBody(Cur, Fp, "Você", false),
        new PlanBody(new Vector2Int(13, 5), Fp, "Atacante", true),
        new PlanBody(new Vector2Int(21, 5), Fp, "Protegido", false),
    };

    private static Dictionary<Vector2Int, int> Open(Vector2Int from, int budget) =>
        ReachSearch.Distances(from, budget, a => true, (a, b) => true);

    private static MovePreview MoveTo(Vector2Int to, Dictionary<Vector2Int, int> dist = null) =>
        PlanPreview.Move(Cur, to, Fp, Reach, dist ?? Open(Cur, Reach), Scene(), 0, null, 32);

    // ------------------------------------------------------------------ ANDAR

    [Test]
    public void Move_Here()
    {
        var p = MoveTo(Cur);
        Assert.AreEqual(MovePreviewState.Here, p.State);
        Assert.AreEqual("Você já está aqui", p.Label);
        Assert.IsFalse(p.CanCommit);
    }

    [Test]
    public void Move_TooFar_UsesChebyshev()
    {
        var p = MoveTo(Cur + new Vector2Int(11, -3));
        Assert.AreEqual(MovePreviewState.TooFar, p.State);
        Assert.AreEqual(11, p.Dist);
        Assert.AreEqual("Longe demais (11 de 8)", p.Label);
        Assert.IsFalse(p.CanCommit);
    }

    [Test]
    public void Move_Ok_DistanceFromBfs()
    {
        var p = MoveTo(new Vector2Int(22, 14));
        Assert.AreEqual(MovePreviewState.Ok, p.State);
        Assert.AreEqual(5, p.Dist);
        Assert.AreEqual("Andar: 5 de 8 células", p.Label);
        Assert.IsTrue(p.CanCommit);
        Assert.AreEqual(-1, p.OverIndex);

        // O "d" vem da BFS, não do Chebyshev: com uma parede no caminho a andada fica mais longa.
        var to = Cur + new Vector2Int(4, 0);
        var walled = ReachSearch.Distances(Cur, Reach, a => !(a.x == Cur.x + 2 && a.y >= Cur.y - 3 && a.y <= Cur.y + 3), (a, b) => true);
        var q = MoveTo(to, walled);
        Assert.AreEqual(MovePreviewState.Ok, q.State);
        Assert.AreEqual(walled[to], q.Dist);
        Assert.Greater(q.Dist, 4);
        Assert.AreEqual($"Andar: {q.Dist} de 8 células", q.Label);
    }

    [Test]
    public void Move_Blocked_InsideReachButOutsideBfs()
    {
        var to = Cur + new Vector2Int(5, 0);
        var dist = ReachSearch.Distances(Cur, Reach, a => a != to, (a, b) => true);
        var p = MoveTo(to, dist);
        Assert.AreEqual(MovePreviewState.Blocked, p.State);
        Assert.AreEqual(5, p.Dist);
        Assert.AreEqual("Caminho bloqueado (altura ou parede)", p.Label);
        Assert.IsFalse(p.CanCommit);
    }

    [Test]
    public void Move_Over_SeparationMatchesOverlapResolver()
    {
        var to = new Vector2Int(14, 6);   // em cima do Atacante
        var p = MoveTo(to);
        Assert.AreEqual(MovePreviewState.Over, p.State);
        Assert.AreEqual(1, p.OverIndex);
        Assert.AreEqual("Atacante", p.OverName);
        Assert.AreEqual(3, p.Dist);
        Assert.IsTrue(p.CanCommit);

        var bodies = new List<OverlapResolver.Body>
        {
            new OverlapResolver.Body(to, Fp), new OverlapResolver.Body(new Vector2Int(13, 5), Fp), new OverlapResolver.Body(new Vector2Int(21, 5), Fp)
        };
        var sep = OverlapResolver.Separate(bodies, (i, a) => true, 32);
        Assert.AreEqual(sep[0], p.SepAnchor);
        Assert.AreEqual(new Vector2Int(16, 6), p.SepAnchor);
        Assert.AreEqual(2, p.SepSteps);
        Assert.AreEqual("Em cima de Atacante: no próximo planejamento vocês se afastam (você anda 2)", p.Label);
    }

    [Test]
    public void Move_Over_SameOrderAsUnits_MeInTheMiddleOrAppended()
    {
        var to = new Vector2Int(14, 6);
        var enemy = new PlanBody(new Vector2Int(13, 5), Fp, "Atacante", true);
        var ally = new PlanBody(new Vector2Int(21, 5), Fp, "Protegido", false);
        var me = new PlanBody(Cur, Fp, "Você", false);

        var mid = PlanPreview.Move(Cur, to, Fp, Reach, Open(Cur, Reach), new List<PlanBody> { enemy, me, ally }, 1, null, 32);
        var expMid = OverlapResolver.Separate(new List<OverlapResolver.Body>
            { new OverlapResolver.Body(enemy.Anchor, Fp), new OverlapResolver.Body(to, Fp), new OverlapResolver.Body(ally.Anchor, Fp) }, (i, a) => true, 32);
        Assert.AreEqual(expMid[1], mid.SepAnchor);

        var app = PlanPreview.Move(Cur, to, Fp, Reach, Open(Cur, Reach), new List<PlanBody> { enemy, ally }, -1, null, 32);
        var expApp = OverlapResolver.Separate(new List<OverlapResolver.Body>
            { new OverlapResolver.Body(enemy.Anchor, Fp), new OverlapResolver.Body(ally.Anchor, Fp), new OverlapResolver.Body(to, Fp) }, (i, a) => true, 32);
        Assert.AreEqual(expApp[2], app.SepAnchor);
        Assert.AreEqual(MovePreviewState.Over, app.State);
        Assert.AreEqual(0, app.OverIndex);
    }

    [Test]
    public void Move_Over_YouStay_WhenYourSideIsBlocked()
    {
        var to = new Vector2Int(14, 6);
        var p = PlanPreview.Move(Cur, to, Fp, Reach, Open(Cur, Reach), Scene(), 0, (i, a) => i != 0 || a == to, 32);
        Assert.AreEqual(MovePreviewState.Over, p.State);
        Assert.AreEqual(to, p.SepAnchor);
        Assert.AreEqual(0, p.SepSteps);
        Assert.AreEqual("Em cima de Atacante: no próximo planejamento vocês se afastam (Atacante sai, você fica)", p.Label);
    }

    [Test]
    public void Move_BodyDoesNotFit_SaysSo()
    {
        var to = Cur + new Vector2Int(5, 0);
        System.Func<Vector2Int, bool> fits = a => a.x < Cur.x + 5;   // borda do mapa / vazio
        var dist = ReachSearch.Distances(Cur, Reach, fits, (a, b) => true);
        var p = PlanPreview.Move(Cur, to, Fp, Reach, dist, Scene(), 0, null, 32, fits);
        Assert.AreEqual(MovePreviewState.Blocked, p.State);
        Assert.AreEqual("Não cabe aqui", p.Label);
        Assert.IsFalse(p.CanCommit);

        // Cabe, mas não há caminho: continua sendo caminho bloqueado.
        var q = PlanPreview.Move(Cur, to, Fp, Reach, dist, Scene(), 0, null, 32, a => true);
        Assert.AreEqual("Caminho bloqueado (altura ou parede)", q.Label);
    }

    // ------------------------------------------------------------------ ATACAR

    private static WeaponDef Arc() => new WeaponDef { id = "TestArc", shape = AttackShapeKind.Arc, shapeWidth = 9, shapeLength = 2 };
    private static WeaponDef Square6() => new WeaponDef { id = "TestSquare", shape = AttackShapeKind.Square, shapeWidth = 6, shapeLength = 6 };

    [Test]
    public void Attack_OnEnemy_CountsTiles_Good()
    {
        var bodies = Scene();
        var aim = AttackShape.Center(bodies[1].Anchor, Fp);
        var p = PlanPreview.Attack(Arc(), Cur, Fp, aim, false, false, bodies, 0);
        var cells = AttackShape.Cells(Arc(), AttackShape.Center(Cur, Fp), aim, false);
        int t = AttackShape.TilesOn(cells, bodies[1].Anchor, Fp);
        Assert.Greater(t, 1);
        CollectionAssert.AreEqual(cells, p.Cells, "forma real, a partir do centro do corpo");
        Assert.AreEqual(t, p.EnemyTiles);
        Assert.AreEqual(0, p.AllyTiles);
        Assert.IsTrue(p.Good);
        Assert.AreEqual($"Pega Atacante: {t} tiles do golpe", p.Label);
    }

    [Test]
    public void Attack_Empty_AndClampedEmpty()
    {
        var bodies = Scene();
        var p = PlanPreview.Attack(Arc(), Cur, Fp, new Vector2Int(30, 30), false, false, bodies, 0);
        Assert.AreEqual(0, p.EnemyTiles + p.AllyTiles);
        Assert.IsFalse(p.Good);
        Assert.AreEqual("Golpe no vazio: não pega ninguém", p.Label);

        var c = PlanPreview.Attack(Arc(), Cur, Fp, new Vector2Int(30, 30), false, true, bodies, 0);
        Assert.AreEqual("Fora do alcance: o golpe sai no máximo e não pega ninguém", c.Label);
    }

    [Test]
    public void Attack_OnlyAlly_Warns()
    {
        var bodies = Scene();
        var aim = AttackShape.Center(bodies[2].Anchor, Fp);
        var p = PlanPreview.Attack(Arc(), Cur, Fp, aim, false, false, bodies, 0);
        int t = AttackShape.TilesOn(AttackShape.Cells(Arc(), AttackShape.Center(Cur, Fp), aim, false), bodies[2].Anchor, Fp);
        Assert.Greater(t, 1);
        Assert.AreEqual(0, p.EnemyTiles);
        Assert.AreEqual(t, p.AllyTiles);
        Assert.IsFalse(p.Good);
        Assert.AreEqual($"Só pega Protegido, do seu time ({t} tiles)", p.Label);
    }

    [Test]
    public void Attack_EnemyAndAlly_BothCounted()
    {
        var bodies = new List<PlanBody>
        {
            new PlanBody(Vector2Int.zero, 4, "Você", false),
            new PlanBody(new Vector2Int(10, 0), 4, "Atacante", true),
            new PlanBody(new Vector2Int(10, 5), 4, "Protegido", false),
        };
        // Quadrado 6×6 mirado em (12,4): x 10..15, y 2..7 → 4×2 no Atacante e 4×3 no Protegido.
        var p = PlanPreview.Attack(Square6(), Vector2Int.zero, 4, new Vector2Int(12, 4), false, false, bodies, 0);
        Assert.AreEqual(8, p.EnemyTiles);
        Assert.AreEqual(12, p.AllyTiles);
        Assert.IsFalse(p.Good, "pega aliado: âmbar");
        Assert.AreEqual("Pega Atacante (8) e Protegido, do seu time (12)", p.Label);
    }

    [Test]
    public void Attack_TwoEnemies_NamesBoth()
    {
        var bodies = new List<PlanBody>
        {
            new PlanBody(Vector2Int.zero, 4, "Você", false),
            new PlanBody(new Vector2Int(10, 0), 4, "Atacante", true),
            new PlanBody(new Vector2Int(10, 5), 4, "Lobo", true),
        };
        var p = PlanPreview.Attack(Square6(), Vector2Int.zero, 4, new Vector2Int(12, 4), false, false, bodies, 0);
        Assert.IsTrue(p.Good);
        Assert.AreEqual("Pega Atacante (8) e Lobo (12): 20 tiles do golpe", p.Label);
    }

    [Test]
    public void Attack_SmallTarget_CountsDamageTiles()
    {
        var bodies = new List<PlanBody>
        {
            new PlanBody(Vector2Int.zero, 4, "Você", false),
            new PlanBody(new Vector2Int(10, 2), 2, "Fera de Treino", true),
        };
        var aim = new Vector2Int(12, 4);
        int raw = AttackShape.TilesOn(AttackShape.Cells(Square6(), AttackShape.Center(Vector2Int.zero, 4), aim, false), bodies[1].Anchor, 2);
        Assert.Greater(raw, 1);
        var p = PlanPreview.Attack(Square6(), Vector2Int.zero, 4, aim, false, false, bodies, 0, 9);
        Assert.AreEqual(Mathf.Min(9, raw * 4), p.EnemyTiles);
        Assert.Greater(p.EnemyTiles, raw);
        Assert.AreEqual($"Pega Fera de Treino: {p.EnemyTiles} tiles do golpe", p.Label);
    }

    [Test]
    public void EffectiveTiles_Pure_EqualsUnitOverload()
    {
        var attacker = TestKit.Unit("A", Vector2Int.zero, 4);
        try
        {
            foreach (int fp in new[] { 1, 2, 3, 4, 6 })
            {
                var target = TestKit.Unit("B", new Vector2Int(10, 0), fp);
                try
                {
                    foreach (int cap in new[] { 0, 1, 9, 16, 30 })
                    {
                        attacker.stats.ShapeTiles = cap;
                        for (int t = 0; t <= 36; t++)
                            Assert.AreEqual(AttackResolver.EffectiveTiles(attacker, target, t),
                                            AttackResolver.EffectiveTiles(cap, fp, t), $"fp {fp} teto {cap} tiles {t}");
                    }
                }
                finally { Object.DestroyImmediate(target.gameObject); }
            }
        }
        finally { Object.DestroyImmediate(attacker.gameObject); }
    }

    [Test]
    public void Attack_OwnBody_DoesNotCount()
    {
        var bodies = new List<PlanBody> { new PlanBody(Vector2Int.zero, 4, "Você", false) };
        var p = PlanPreview.Attack(Square6(), Vector2Int.zero, 4, AttackShape.Center(Vector2Int.zero, 4), false, false, bodies, 0);
        Assert.Greater(AttackShape.TilesOn(p.Cells, Vector2Int.zero, 4), 0, "a forma cobre o próprio corpo");
        Assert.AreEqual(0, p.AllyTiles);
        Assert.AreEqual("Golpe no vazio: não pega ninguém", p.Label);
    }

    [Test]
    public void Attack_VerticalShapeDiffersFromHorizontal()
    {
        var aim = AttackShape.Center(Cur, Fp) + new Vector2Int(0, 6);
        var h = PlanPreview.Attack(Arc(), Cur, Fp, aim, false, false, Scene(), 0);
        var v = PlanPreview.Attack(Arc(), Cur, Fp, aim, true, false, Scene(), 0);
        Assert.IsTrue(v.Vertical);
        CollectionAssert.AreNotEquivalent(h.Cells, v.Cells);
        CollectionAssert.AreEquivalent(AttackShape.Cells(Arc(), AttackShape.Center(Cur, Fp), aim, true), v.Cells);
    }

    [Test]
    public void AttackUnit_OutOfRange_ClampsLikeResolution()
    {
        var bodies = new List<PlanBody>
        {
            new PlanBody(Vector2Int.zero, 4, "Você", false),
            new PlanBody(new Vector2Int(20, 0), 4, "Atacante", true),
        };
        var p = PlanPreview.AttackUnit(Arc(), Vector2Int.zero, 4, 3, false, bodies, 0, 1);
        Assert.IsTrue(p.Clamped);
        Assert.AreEqual(AttackResolver.ClampAim(4, 3, Vector2Int.zero, new Vector2Int(22, 2)), p.Aim);
        Assert.LessOrEqual(GridManager.FootprintGap(Vector2Int.zero, 4, p.Aim, 1), 3);
        Assert.AreEqual("Fora do alcance: o golpe sai no máximo e não pega ninguém", p.Label);

        bodies[1] = new PlanBody(new Vector2Int(5, 0), 4, "Atacante", true);
        var q = PlanPreview.AttackUnit(Arc(), Vector2Int.zero, 4, 3, false, bodies, 0, 1);
        Assert.IsFalse(q.Clamped);
        Assert.AreEqual(new Vector2Int(7, 2), q.Aim);
    }

    [Test]
    public void TargetRange_Labels()
    {
        Assert.AreEqual(0, PlanPreview.OutOfRangeBy(2, 3));
        Assert.AreEqual(4, PlanPreview.OutOfRangeBy(7, 3));
        Assert.AreEqual("No alcance", PlanPreview.TargetRangeLabel(3, 3));
        Assert.AreEqual("Fora do alcance: o golpe sai no máximo (faltam 4)", PlanPreview.TargetRangeLabel(7, 3));
        Assert.AreEqual(" · golpe horizontal (R gira)", PlanPreview.SwingSuffix(false));
        Assert.AreEqual(" · golpe vertical (R gira)", PlanPreview.SwingSuffix(true));
    }

    // ------------------------------------------------------------------ CORPOS

    [Test]
    public void Bodies_UseCurrentAnchor_SkipDead_MarkHostile()
    {
        var me = TestKit.Unit("Eu", new Vector2Int(2, 2), 4);
        var foe = TestKit.Unit("Fera", new Vector2Int(10, 2), 4);
        var dead = TestKit.Unit("Morto", new Vector2Int(20, 2), 4);
        var pal = TestKit.Unit("Amigo", new Vector2Int(2, 10), 4);
        try
        {
            me.team = Team.Player; pal.team = Team.Player; foe.team = Team.Enemy; dead.team = Team.Enemy;
            dead.currentHP = 0;
            foe.plannedAnchor = new Vector2Int(30, 30);   // o plano da IA não vaza para a prévia
            var list = PlanPreview.Bodies(new[] { foe, dead, me, pal }, me, out int myIndex);
            Assert.AreEqual(3, list.Count);
            Assert.AreEqual(1, myIndex);
            Assert.AreEqual(new Vector2Int(10, 2), list[0].Anchor);
            Assert.IsTrue(list[0].Hostile);
            Assert.IsFalse(list[1].Hostile, "você");
            Assert.IsFalse(list[2].Hostile, "aliado");
            Assert.AreEqual("Amigo", list[2].Name);
        }
        finally
        {
            Object.DestroyImmediate(me.gameObject); Object.DestroyImmediate(foe.gameObject);
            Object.DestroyImmediate(dead.gameObject); Object.DestroyImmediate(pal.gameObject);
        }
    }

    // ------------------------------------------------------------------ CLAMPAIM PURO

    [Test]
    public void ClampAim_Pure_EqualsUnitOverloads()
    {
        foreach (int fp in new[] { 1, 3, 4, 6 })
            foreach (int reach in new[] { 1, 2, 5, 12 })
            {
                var from = new Vector2Int(20, 20);
                var u = TestKit.Unit("A", from, fp);
                try
                {
                    u.stats.AttackRange = reach;
                    Assume.That(u.EffectiveAttackRange, Is.EqualTo(reach), "sem embotamento");
                    for (int x = -5; x <= 45; x++)
                        for (int y = -5; y <= 45; y++)
                        {
                            var c = new Vector2Int(x, y);
                            var expected = AttackResolver.ClampAim(u, from, c);
                            Assert.AreEqual(expected, AttackResolver.ClampAim(fp, reach, from, c), $"fp {fp} alcance {reach} centro {c}");
                            Assert.AreEqual(AttackResolver.ClampAim(u, c), AttackResolver.ClampAim(fp, reach, u.anchor, c));
                        }
                    // E a partir de outra posição (passo N da fila), não só do anchor.
                    var other = new Vector2Int(3, 31);
                    for (int x = -10; x <= 30; x += 3)
                        for (int y = 10; y <= 50; y += 3)
                            Assert.AreEqual(AttackResolver.ClampAim(u, other, new Vector2Int(x, y)),
                                            AttackResolver.ClampAim(fp, reach, other, new Vector2Int(x, y)));
                }
                finally { Object.DestroyImmediate(u.gameObject); }
            }
    }
}
