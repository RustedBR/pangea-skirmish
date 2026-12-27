using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Pós-batalha em tempo real (2026-12-27): fila de duas ações, trecho de andada, alcance do baú.</summary>
public class ExploreRulesTests
{
    private static ExploreOrder Walk(int x, int y) => new ExploreOrder(ExploreKind.Walk, new Vector2Int(x, y));

    [Test]
    public void Queue_FirstOrderStartsNow_SecondWaits()
    {
        var q = new ExploreQueue();
        Assert.IsTrue(q.Push(Walk(1, 1)), "fila vazia: a primeira começa já");
        Assert.IsFalse(q.Push(Walk(2, 2)), "com uma rodando, a segunda espera");
        Assert.AreEqual(2, q.Count);
        Assert.AreEqual(new Vector2Int(1, 1), q.Running.Value.Target);
        Assert.AreEqual(new Vector2Int(2, 2), q.Waiting.Value.Target);
    }

    [Test]
    public void Queue_NeverHoldsMoreThanTwo_NewOrderReplacesTheNext()
    {
        var q = new ExploreQueue();
        q.Push(Walk(1, 1)); q.Push(Walk(2, 2)); q.Push(Walk(3, 3));
        Assert.AreEqual(ExploreQueue.MaxActions, q.Count);
        Assert.AreEqual(new Vector2Int(1, 1), q.Running.Value.Target, "a ação em curso não é trocada");
        Assert.AreEqual(new Vector2Int(3, 3), q.Waiting.Value.Target, "o clique novo troca a próxima");
    }

    [Test]
    public void Queue_NoneClearsOnlyTheNext()
    {
        var q = new ExploreQueue();
        q.Push(Walk(1, 1)); q.Push(Walk(2, 2));
        Assert.IsFalse(q.Push(new ExploreOrder(ExploreKind.None, Vector2Int.zero)));
        Assert.IsTrue(q.Running.HasValue);
        Assert.IsFalse(q.Waiting.HasValue);
    }

    [Test]
    public void Queue_Advance_RunsTheNext()
    {
        var q = new ExploreQueue();
        q.Push(Walk(1, 1)); q.Push(Walk(2, 2));
        Assert.IsTrue(q.Advance(arrived: true));
        Assert.AreEqual(new Vector2Int(2, 2), q.Running.Value.Target);
        Assert.AreEqual(1, q.Count);
        Assert.IsFalse(q.Advance(arrived: true));
        Assert.AreEqual(0, q.Count);
    }

    [Test]
    public void Queue_Advance_NotArrived_ContinuesSameOrderWhenNothingElse()
    {
        var q = new ExploreQueue();
        q.Push(Walk(9, 9));
        Assert.IsTrue(q.Advance(arrived: false), "trecho curto: segue sozinho até o destino");
        Assert.AreEqual(new Vector2Int(9, 9), q.Running.Value.Target);
    }

    [Test]
    public void Queue_Advance_NotArrived_TheNextOrderWins()
    {
        var q = new ExploreQueue();
        q.Push(Walk(9, 9)); q.Push(Walk(2, 2));
        Assert.IsTrue(q.Advance(arrived: false));
        Assert.AreEqual(new Vector2Int(2, 2), q.Running.Value.Target, "o jogador mudou de ideia: vale a ordem nova");
        Assert.IsFalse(q.Waiting.HasValue);
    }

    [Test]
    public void Queue_Drop_SkipsToTheNext()
    {
        var q = new ExploreQueue();
        q.Push(Walk(1, 1)); q.Push(Walk(2, 2));
        Assert.IsTrue(q.Drop());
        Assert.AreEqual(new Vector2Int(2, 2), q.Running.Value.Target);
        Assert.IsFalse(q.Drop());
    }

    [Test]
    public void LegEnd_StopsAtLegLength_OrAtTheEnd()
    {
        var route = new List<Vector2Int>();
        for (int i = 1; i <= 10; i++) route.Add(new Vector2Int(i, 0));
        Assert.AreEqual(3, ExploreRules.LegEnd(route, 4, _ => true));
        Assert.AreEqual(9, ExploreRules.LegEnd(route, 40, _ => true));
        Assert.AreEqual(-1, ExploreRules.LegEnd(new List<Vector2Int>(), 4, _ => true));
    }

    [Test]
    public void LegEnd_TakenStop_StepsBack_ThenForward()
    {
        var route = new List<Vector2Int>();
        for (int i = 1; i <= 10; i++) route.Add(new Vector2Int(i, 0));
        Assert.AreEqual(1, ExploreRules.LegEnd(route, 4, c => c.x <= 2), "recua até a casa livre");
        Assert.AreEqual(6, ExploreRules.LegEnd(route, 4, c => c.x >= 7), "nada livre antes: avança");
        Assert.AreEqual(-1, ExploreRules.LegEnd(route, 4, _ => false));
    }

    [Test]
    public void LegTiles_IsDoubleTheCombatWalk_AtLeastFour()
    {
        Assert.AreEqual(4, ExploreRules.LegTiles(1));
        Assert.AreEqual(24, ExploreRules.LegTiles(12));
    }

    [Test]
    public void ChestReach_SideCountsTopDoesNot()
    {
        var chest = new Vector2Int(10, 10);   // ocupa 10..12
        Assert.IsTrue(ExploreRules.InChestReach(new Vector2Int(6, 10), 4, chest), "encostado à esquerda (6..9)");
        Assert.IsTrue(ExploreRules.InChestReach(new Vector2Int(5, 10), 4, chest), "uma célula de folga ainda conta");
        Assert.IsFalse(ExploreRules.InChestReach(new Vector2Int(4, 10), 4, chest), "duas células: longe");
        Assert.IsFalse(ExploreRules.InChestReach(new Vector2Int(9, 9), 4, chest), "em cima do baú não conta");
    }

    [Test]
    public void ChestSpots_AllInReach_NearestFirst_Deterministic()
    {
        var chest = new Vector2Int(10, 10);
        var from = new Vector2Int(0, 10);
        var spots = ExploreRules.ChestSpots(chest, 4, from);
        Assert.IsNotEmpty(spots);
        foreach (var s in spots) Assert.IsTrue(ExploreRules.InChestReach(s, 4, chest));
        for (int i = 1; i < spots.Count; i++)
            Assert.LessOrEqual(ExploreRules.Chebyshev(spots[i - 1], from), ExploreRules.Chebyshev(spots[i], from));
        CollectionAssert.AreEqual(spots, ExploreRules.ChestSpots(chest, 4, from));
    }

    [Test]
    public void ChestClick_OnOrNextToTheChest()
    {
        var chest = new Vector2Int(10, 10);
        Assert.IsTrue(ExploreRules.IsChestClick(new Vector2Int(11, 11), chest));
        Assert.IsTrue(ExploreRules.IsChestClick(new Vector2Int(13, 12), chest), "rente à borda");
        Assert.IsFalse(ExploreRules.IsChestClick(new Vector2Int(15, 11), chest));
    }

    [Test]
    public void Nearest_PrefersTheSpotItself_ThenRings()
    {
        var a = new Vector2Int(5, 5);
        Assert.AreEqual(a, ExploreRules.Nearest(a, 3, _ => true));
        var n = ExploreRules.Nearest(a, 3, c => c.x >= 7);
        Assert.IsTrue(n.HasValue);
        Assert.AreEqual(2, ExploreRules.Chebyshev(a, n.Value));
        Assert.IsNull(ExploreRules.Nearest(a, 3, _ => false));
    }

    [Test]
    public void CenteredAnchor_PutsTheBodyCenterOnTheClick()
    {
        Assert.AreEqual(new Vector2Int(9, 9), ExploreRules.CenteredAnchor(new Vector2Int(10, 10), 4));
        Assert.AreEqual(new Vector2Int(9, 9), ExploreRules.CenteredAnchor(new Vector2Int(10, 10), 3));
        Assert.AreEqual(new Vector2Int(10, 10), ExploreRules.CenteredAnchor(new Vector2Int(10, 10), 1));
    }

    [Test]
    public void WalkSeconds_SteadyPace_RunsWhenLong()
    {
        Assert.AreEqual(0f, ExploreRules.WalkSeconds(0, 0.2f, 0.12f, 5));
        Assert.AreEqual(0.8f, ExploreRules.WalkSeconds(4, 0.2f, 0.12f, 5), 1e-4f);
        Assert.AreEqual(2.4f, ExploreRules.WalkSeconds(20, 0.2f, 0.12f, 5), 1e-4f, "corrida: 20 × 0,12");
        Assert.AreEqual(1.0f, ExploreRules.WalkSeconds(6, 0.2f, 0.12f, 5), 1e-4f, "corrida curta nunca leva menos que a caminhada mais longa");
        Assert.Greater(ExploreRules.WalkSeconds(48, 0.2f, 0.12f, 5), ExploreRules.WalkSeconds(24, 0.2f, 0.12f, 5), "sem teto: mais longe leva mais tempo");
    }

    [Test]
    public void LongActions_LockTheCharacter_AboveThree()
    {
        Assert.IsFalse(ExploreRules.Locks(1));
        Assert.IsFalse(ExploreRules.Locks(3), "até 3 ações a próxima ainda entra na fila");
        Assert.IsTrue(ExploreRules.Locks(4), "mais de 3 ações prende até acabar");
        Assert.IsTrue(ExploreRules.Locks(ExploreRules.RestCost), "descansar (8 horas) prende");
        Assert.AreEqual(3f * ExploreRules.ActionSeconds, ExploreRules.ActSeconds(3), 1e-4f);
        Assert.AreEqual(ExploreRules.ActionSeconds, ExploreRules.ActSeconds(0), 1e-4f, "nunca menos que uma ação");
    }

    [Test]
    public void InPlaceActions_DoNotWalk()
    {
        Assert.IsTrue(ExploreRules.InPlace(ExploreKind.Attack));
        Assert.IsTrue(ExploreRules.InPlace(ExploreKind.Spell));
        Assert.IsTrue(ExploreRules.InPlace(ExploreKind.Talk));
        Assert.IsTrue(ExploreRules.InPlace(ExploreKind.Rest));
        Assert.IsTrue(ExploreRules.InPlace(ExploreKind.Inventory));
        Assert.IsFalse(ExploreRules.InPlace(ExploreKind.Walk));
        Assert.IsFalse(ExploreRules.InPlace(ExploreKind.OpenChest), "vai até o baú antes de abrir");
        Assert.IsFalse(ExploreRules.InPlace(ExploreKind.Interact), "vai até o objeto antes de interagir");
    }

    [Test]
    public void Phrase_IndexIsClamped()
    {
        Assert.AreEqual(ExploreRules.Phrases[0], ExploreRules.Phrase(-5));
        Assert.AreEqual(ExploreRules.Phrases[ExploreRules.Phrases.Length - 1], ExploreRules.Phrase(999));
    }

    [Test]
    public void SpotsAround_OneCellObject_AllTouchIt()
    {
        var obj = new Vector2Int(20, 20);
        var spots = ExploreRules.SpotsAround(obj, 1, 4, new Vector2Int(0, 0));
        Assert.IsNotEmpty(spots);
        foreach (var s in spots) Assert.IsTrue(ExploreRules.InReach(s, 4, obj, 1));
    }

    [Test]
    public void EveryKind_HasALabel()
    {
        foreach (ExploreKind k in System.Enum.GetValues(typeof(ExploreKind)))
            if (k != ExploreKind.None) Assert.AreNotEqual("—", ExploreRules.Label(k), k.ToString());
    }
}
