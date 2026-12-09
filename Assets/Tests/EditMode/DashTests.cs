using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>
/// Dash (antigo Salto, 2026-12-08): anda em linha reta, para antes de obstáculo e empurra o inimigo que bloquear.
/// EditMode, tabuleiro plano (grid null), sem cena.
/// </summary>
public class DashTests
{
    private readonly List<Unit> _made = new List<Unit>();

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        UnitRegistry.Clear();
        SpellField.Current = null;
        RuntimeMultiplayerSession.IsMultiplayer = false;
        SpellResolver.DeferPushes = true;   // o empurrão fica pendente para a animação
        SpellResolver.PendingPushes.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var u in _made) if (u != null) Object.DestroyImmediate(u.gameObject);
        _made.Clear();
        UnitRegistry.Clear();
        SpellField.Current = null;
    }

    private Unit Make(string name, Vector2Int at, Team team, uint id)
    {
        var u = TestKit.Unit(name, at, 1);
        u.team = team;
        u.ownerId = team == Team.Enemy ? BeastAI.OwnerId : 0;
        UnitRegistry.Register(id, u);
        _made.Add(u);
        return u;
    }

    [Test]
    public void Dash_MovesStraight_UpToReach_AndStops()
    {
        var beast = Make("Fera", new Vector2Int(2, 2), Team.Enemy, 1);
        var target = new Vector2Int(40, 2);
        int reach = SpellResolver.Reach(beast, SpellCatalog.Get("Leap"));
        var log = SpellResolver.Resolve(beast, new PlannedSpell { SpellId = "Leap", TargetTile = target }, new List<Unit> { beast }, null, new SpellField());
        Assert.AreEqual(new Vector2Int(2 + reach, 2), beast.anchor, "anda em linha reta até o alcance: " + string.Join(" | ", log));
    }

    [Test]
    public void Dash_StopsBeforeEnemy_AndPushesIt_TwoCells()
    {
        var beast = Make("Fera", new Vector2Int(2, 2), Team.Enemy, 1);
        var hero = Make("Heroi", new Vector2Int(6, 2), Team.Player, 2);
        var all = new List<Unit> { beast, hero };
        var log = SpellResolver.Resolve(beast, new PlannedSpell { SpellId = "Leap", TargetTile = new Vector2Int(40, 2) }, all, null, new SpellField());
        Assert.AreEqual(new Vector2Int(6, 2), hero.anchor, "o empurrão é animado depois (a âncora não muda aqui)");
        Assert.Less(beast.anchor.x, hero.anchor.x, "parou antes do inimigo: " + string.Join(" | ", log));
        var pushes = SpellResolver.TakePendingPushes();
        Assert.AreEqual(1, pushes.Count, "um empurrão");
        Assert.AreSame(hero, pushes[0].Unit, "o inimigo bloqueado é o empurrado");
        Assert.AreEqual(new Vector2Int(8, 2), pushes[0].To, "empurra 2 células na direção do dash (SpellResolver.DashPushCells)");
        Assert.IsTrue(pushes[0].Lunge, "a fera encostou e entra no alvo");
    }

    [Test]
    public void Dash_DealsNoDamage_WithoutImpact()
    {
        var beast = Make("Fera", new Vector2Int(2, 2), Team.Enemy, 1);
        var hero = Make("Heroi", new Vector2Int(6, 2), Team.Player, 2);
        int hp = hero.currentHP;
        SpellResolver.Resolve(beast, new PlannedSpell { SpellId = "Leap", TargetTile = new Vector2Int(40, 2) }, new List<Unit> { beast, hero }, null, new SpellField());
        Assert.AreEqual(hp, hero.currentHP, "o dash não causa dano");
    }
}
