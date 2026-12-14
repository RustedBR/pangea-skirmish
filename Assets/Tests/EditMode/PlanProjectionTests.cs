using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Redesenho do planejamento, etapa 9: o "fim do plano" do cartão conta as poções da fila.</summary>
public class PlanProjectionTests
{
    private Unit _me;

    [SetUp]
    public void SetUp()
    {
        TestKit.LoadTuning();
        _me = TestKit.Unit("Você", new Vector2Int(10, 10), 4);
        _me.currentHP = 2; _me.currentMana = 0; _me.currentStamina = 0;
    }

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_me.gameObject);

    private void Drink(string id)
    {
        _me.actionSequence.Add(new ScheduledAction { Type = ActionType.UseItem, Index = _me.plannedItems.Count });
        _me.plannedItems.Add(id);
        _me.RecomputeTickBudget();
    }

    [Test]
    public void HealingPotion_RaisesTheProjectedLife()
    {
        Drink("pot:heal");
        int expected = Mathf.Min(_me.PlanMaxHP, 2 + Mathf.CeilToInt(_me.PlanMaxHP * 0.5f));
        Assert.AreEqual(expected, _me.ProjectCard().hp);
        Assert.AreEqual(2, _me.currentHP, "mostrar não gasta nem cura");
    }

    [Test]
    public void ManaAndStaminaPotions_ShowButDoNotChangeTheRule()
    {
        Drink("pot:mana"); Drink("pot:stamina");
        var card = _me.ProjectCard();
        Assert.AreEqual(Mathf.Min(_me.PlanMaxMana, Mathf.CeilToInt(_me.PlanMaxMana * 0.5f)), card.mana);
        Assert.AreEqual(_me.PlanMaxStamina, card.stamina);
        Assert.AreEqual(0, _me.ProjectedManaEnd, "o que cabe no plano continua sem contar poção");
        Assert.AreEqual(0, _me.ProjectedStaminaEnd);
    }

    [Test]
    public void ApplyEffect_UsesTheSameNumbers()
    {
        Assert.IsTrue(Loot.ApplyEffect(_me, "pot:heal"));
        Assert.AreEqual(Mathf.Min(_me.stats.MaxHP, 2 + Mathf.CeilToInt(_me.stats.MaxHP * 0.5f)), _me.currentHP);
    }
}
