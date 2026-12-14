using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Redesenho do planejamento, etapa 5: tirar, reordenar e limpar a fila sem deixar dado órfão.</summary>
public class PlanEditorTests
{
    private Unit _me;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        _me = TestKit.Unit("Você", new Vector2Int(10, 10), 4);
        Add(ActionType.Move, 0); _me.plannedPath.Add(new Vector2Int(12, 10)); _me.plannedMoveCount++;
        Add(ActionType.Attack, 0); _me.plannedAttacks.Add(new PlannedAttack { Mode = AttackMode.Tile, TargetTile = new Vector2Int(17, 11) });
        Add(ActionType.Move, 1); _me.plannedPath.Add(new Vector2Int(12, 14)); _me.plannedMoveCount++;
        Add(ActionType.UseItem, 0); _me.plannedItems.Add("pocao");
        _me.RecomputePlannedAnchor();
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_me.gameObject);

    private void Add(ActionType t, int index) => _me.actionSequence.Add(new ScheduledAction { Type = t, Index = index });

    [Test]
    public void OneFreeSlot_StillTakesALongActionIntoTheNextRound()
    {
        PlanEditor.Clear(_me);
        for (int i = 0; i < 3; i++) Add(ActionType.Wait, 0);
        _me.RecomputeTickBudget();
        var storm = System.Array.Find(SpellCatalog.All(), s => s.ticksBase >= 4);
        Assert.IsTrue(_me.CanFitSpell(storm, out string why), why);
        Add(ActionType.Concentrate, 0);   // 2 ações: começa na 4ª casa e termina no próximo round
        _me.RecomputeTickBudget();
        Assert.Greater(_me.PlannedTicks(), Tuning.Get().maxQueueTicks);
        Assert.IsTrue(_me.PlanStartsInRound());
        Assert.IsFalse(_me.CanFit(ActionType.Wait), "depois da que atravessa não entra mais nada");
    }

    [Test]
    public void RemoveAt_DropsTheDataAndReindexes()
    {
        Assert.IsTrue(PlanEditor.RemoveAt(_me, 0));
        Assert.AreEqual(1, _me.plannedMoveCount);
        Assert.AreEqual(new Vector2Int(12, 14), _me.plannedPath[0]);
        Assert.AreEqual(0, _me.actionSequence[1].Index, "a andada que sobrou passou a ser a 0");
        Assert.AreEqual(1, _me.plannedAttacks.Count);
        Assert.AreEqual(new Vector2Int(12, 14), _me.plannedAnchor);
        Assert.IsFalse(PlanEditor.RemoveAt(_me, 7));
    }

    [Test]
    public void RemoveAt_LastMove_GoesBackToThePreviousStop()
    {
        Assert.IsTrue(PlanEditor.RemoveAt(_me, 2));
        Assert.AreEqual(new Vector2Int(12, 10), _me.plannedAnchor);
        Assert.AreEqual(1, _me.plannedPath.Count);
    }

    [Test]
    public void Move_ReordersAndRecomputesTheFinalStop()
    {
        PlanEditor.RemoveAt(_me, 3);   // com a poção, a fila de teste já passa do fim do round
        Assert.IsTrue(PlanEditor.Move(_me, 2, 0));
        Assert.AreEqual(ActionType.Move, _me.actionSequence[0].Type);
        Assert.AreEqual(1, _me.actionSequence[0].Index);
        Assert.AreEqual(new Vector2Int(12, 10), _me.plannedAnchor, "a andada para (12,10) ficou por último");
    }

    [Test]
    public void Move_RefusesAnOrderThatStartsAfterTheRoundEnds()
    {
        for (int i = 0; i < 8; i++) Add(ActionType.Concentrate, 0);
        var before = _me.actionSequence.ToArray();
        Assert.IsFalse(PlanEditor.Move(_me, 2, 0));
        CollectionAssert.AreEqual(before, _me.actionSequence);
    }

    [Test]
    public void Clear_EmptiesEverything()
    {
        PlanEditor.Clear(_me);
        Assert.AreEqual(0, _me.actionSequence.Count);
        Assert.AreEqual(0, _me.plannedPath.Count + _me.plannedAttacks.Count + _me.plannedSpells.Count + _me.plannedItems.Count);
        Assert.AreEqual(0, _me.plannedMoveCount);
        Assert.AreEqual(_me.anchor, _me.plannedAnchor);
    }
}
