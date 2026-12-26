using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Redesenho do planejamento, etapa 3: a prévia do Dash e do Passo do vento contra a resolução.</summary>
public class DashPreviewTests
{
    private static readonly Vector2Int Cur = new Vector2Int(20, 20);
    private const int Fp = 4;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        RuntimeMultiplayerSession.IsMultiplayer = false;
        SpellResolver.DeferPushes = true;   // o empurrão só é agendado: não precisa de grid
        SpellResolver.PendingPushes.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        SpellResolver.DeferPushes = false;
        SpellResolver.PendingPushes.Clear();
        SpellResolver.PendingImpact = null;
    }

    private static PlanBody Me() => new PlanBody(Cur, Fp, "Você", false);
    private static DashPreview Dash(Vector2Int aim, int reach, params PlanBody[] others)
    {
        var bodies = new List<PlanBody> { Me() };
        bodies.AddRange(others);
        return PlanPreview.Dash(Cur, aim, Fp, reach, bodies, 0);
    }

    [Test]
    public void Dash_StraightLine_Ok()
    {
        var p = Dash(Cur + new Vector2Int(6, 0), 8);
        Assert.AreEqual(DashPreviewState.Ok, p.State);
        Assert.AreEqual(Cur + new Vector2Int(6, 0), p.End);
        Assert.AreEqual("Dash: 6 de 8 células", p.Label);
    }

    [Test]
    public void Dash_AnyAngle_EndsWhereAimed()
    {
        foreach (var aim in new[] { new Vector2Int(8, 2), new Vector2Int(-3, 10), new Vector2Int(11, -7), new Vector2Int(1, 9) })
        {
            var p = Dash(Cur + aim, 12);
            Assert.AreEqual(DashPreviewState.Ok, p.State, aim.ToString());
            Assert.AreEqual(Cur + aim, p.End);
        }
    }

    [Test]
    public void DashCell_WalksNeighbourCells_ThroughTheTarget()
    {
        var target = new Vector2Int(9, -4);
        var prev = Vector2Int.zero;
        for (int step = 1; step <= 18; step++)
        {
            var c = SpellResolver.DashCell(Vector2Int.zero, target, step);
            Assert.AreEqual(1, ReachSearch.Chebyshev(prev, c), $"passo {step}");
            prev = c;
        }
        Assert.AreEqual(target, SpellResolver.DashCell(Vector2Int.zero, target, 9));
        Assert.AreEqual(target * 2, SpellResolver.DashCell(Vector2Int.zero, target, 18), "passa do alvo na mesma reta");
    }

    [Test]
    public void Dash_HereAndTooFar()
    {
        Assert.AreEqual(DashPreviewState.Here, Dash(Cur, 8).State);
        var far = Dash(Cur + new Vector2Int(12, 0), 8);
        Assert.AreEqual(DashPreviewState.TooFar, far.State);
        Assert.AreEqual("Longe demais (12 de 8)", far.Label);
        Assert.IsFalse(far.CanCommit);
    }

    [Test]
    public void Dash_EnemyInTheWay_StopsBeforeAndShoves()
    {
        var p = Dash(Cur + new Vector2Int(10, 0), 12, new PlanBody(Cur + new Vector2Int(8, 0), Fp, "Atacante", true));
        Assert.AreEqual(DashPreviewState.Shove, p.State);
        Assert.AreEqual(Cur + new Vector2Int(4, 0), p.End);
        Assert.AreEqual(1, p.BlockerIndex);
    }

    [Test]
    public void Dash_AllyRightInFront_Blocked()
    {
        var p = Dash(Cur + new Vector2Int(10, 0), 12, new PlanBody(Cur + new Vector2Int(4, 0), Fp, "Protegido", false));
        Assert.AreEqual(DashPreviewState.Blocked, p.State);
        Assert.IsFalse(p.CanCommit);
    }

    /// <summary>Mesmo lugar final que o SpellResolver, com o alvo que a prévia manda para o plano.</summary>
    [Test]
    public void Dash_MatchesResolution()
    {
        var cases = new (Vector2Int aim, Vector2Int? body, bool hostile)[]
        {
            (new Vector2Int(6, 0), null, false),
            (new Vector2Int(8, 2), null, false),
            (new Vector2Int(-3, 10), null, false),
            (new Vector2Int(11, 5), new Vector2Int(7, 3), true),     // ângulo livre com inimigo no caminho
            (new Vector2Int(-7, -7), null, false),
            (new Vector2Int(10, 0), new Vector2Int(8, 0), true),
            (new Vector2Int(6, 0), new Vector2Int(6, 0), true),
            (new Vector2Int(10, 0), new Vector2Int(4, 0), true),     // inimigo encostado: não anda, só empurra
            (new Vector2Int(10, 0), new Vector2Int(9, 1), false),
            (new Vector2Int(0, 9), new Vector2Int(2, 7), true),
        };
        foreach (var c in cases)
        {
            var caster = TestKit.Unit("Eu", Cur, Fp);
            var other = c.body.HasValue ? TestKit.Unit("Outro", Cur + c.body.Value, Fp) : null;
            caster.team = Team.Player;
            var all = new List<Unit> { caster };
            if (other != null) { other.team = c.hostile ? Team.Enemy : Team.Player; all.Add(other); }
            try
            {
                SpellResolver.PendingPushes.Clear();
                var def = SpellCatalog.Get("Leap");
                int reach = SpellResolver.Reach(caster, def);
                var bodies = PlanPreview.Bodies(all, caster, out int me);
                var p = PlanPreview.Dash(Cur, Cur + c.aim, Fp, reach, bodies, me);
                Assert.IsTrue(p.CanCommit, $"mira {c.aim}: {p.State}");

                SpellResolver.Resolve(caster, new PlannedSpell { SpellId = "Leap", TargetTile = p.Aim }, all, null, null);

                Assert.AreEqual(p.End, caster.anchor, $"mira {c.aim}, corpo {c.body}: fim");
                Assert.AreEqual(p.State == DashPreviewState.Shove, SpellResolver.PendingPushes.Count > 0, $"mira {c.aim}: empurrão");
            }
            finally
            {
                Object.DestroyImmediate(caster.gameObject);
                if (other != null) Object.DestroyImmediate(other.gameObject);
            }
        }
    }

    [Test]
    public void Teleport_FreeAndOccupied()
    {
        var enemy = new PlanBody(Cur + new Vector2Int(8, 0), Fp, "Atacante", true);
        var bodies = new List<PlanBody> { Me(), enemy };

        var free = PlanPreview.Teleport("Passo do vento", Cur, Cur + new Vector2Int(0, 7), Fp, 8, bodies, 0);
        Assert.AreEqual(DashPreviewState.Ok, free.State);
        Assert.AreEqual(Cur + new Vector2Int(0, 7), free.End);

        var on = PlanPreview.Teleport("Passo do vento", Cur, enemy.Anchor, Fp, 8, bodies, 0);
        Assert.AreEqual(DashPreviewState.Short, on.State);
        Assert.AreEqual(enemy.Anchor, on.Aim);
        Assert.IsFalse(GridManager.FootprintsOverlap(on.End, Fp, enemy.Anchor, Fp));
    }
}
