using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using Object = UnityEngine.Object;

/// <summary>Baú do grupo por votação (2026-11-30): Preciso > Quero, empate sorteado, ninguém → 0.</summary>
public class LootRollTests
{
    [Test]
    public void Need_BeatsGreed()
    {
        var v = new Dictionary<uint, LootVote> { { 1, LootVote.Greed }, { 2, LootVote.Need }, { 3, LootVote.Pass } };
        Assert.AreEqual(2u, Loot.ResolveRoll(v, 42, 0));
    }

    [Test]
    public void AllPass_NoWinner()
    {
        var v = new Dictionary<uint, LootVote> { { 1, LootVote.Pass }, { 2, LootVote.Pass } };
        Assert.AreEqual(0u, Loot.ResolveRoll(v, 42, 0));
        Assert.AreEqual(0u, Loot.ResolveRoll(new Dictionary<uint, LootVote>(), 42, 0));
    }

    [Test]
    public void Tie_IsDeterministic_AndAmongTied()
    {
        var a = new Dictionary<uint, LootVote> { { 5, LootVote.Greed }, { 9, LootVote.Greed }, { 3, LootVote.Pass } };
        var b = new Dictionary<uint, LootVote> { { 9, LootVote.Greed }, { 3, LootVote.Pass }, { 5, LootVote.Greed } };
        uint w = Loot.ResolveRoll(a, 7, 2);
        Assert.That(w == 5u || w == 9u);
        Assert.AreEqual(w, Loot.ResolveRoll(b, 7, 2), "ordem do dicionário não muda o resultado");
    }

    [Test]
    public void BagAdd_FullBag_GoesToStash()
    {
        var u = TestKit.Unit("A");
        var stash = new List<string>();
        for (int i = 0; i < Unit.BackpackSize; i++) Assert.IsTrue(Loot.BagAdd(u, "Tunic", stash));
        Assert.IsFalse(Loot.BagAdd(u, "Sandals", stash));
        Assert.AreEqual(Unit.BackpackSize, u.backpack.Count);
        CollectionAssert.AreEqual(new[] { "Sandals" }, stash);
        Object.DestroyImmediate(u.gameObject);
    }

    [Test]
    public void BagEquip_SwapsIntoSameSlot()
    {
        var u = TestKit.Unit("A");
        u.torsoId = "Tunic";
        u.backpack.Add("ChainMail");
        Assert.IsTrue(Loot.BagEquip(u, 0));
        Assert.AreEqual("ChainMail", u.torsoId);
        CollectionAssert.AreEqual(new[] { "Tunic" }, u.backpack);
        Object.DestroyImmediate(u.gameObject);
    }

    [Test]
    public void Weapons_UnequipAndTwoHandedMovesOffhandToBag()
    {
        var u = TestKit.Unit("A");
        u.weaponId = "IronSword"; u.offhandId = "WoodenShield";
        Assert.IsTrue(Loot.Unequip(u, ItemSlot.RightHand));
        Assert.AreEqual("", u.weaponId);
        CollectionAssert.AreEqual(new[] { "IronSword" }, u.backpack);
        u.backpack.Add("LongBow");
        Assert.IsTrue(Loot.BagEquip(u, 1));
        Assert.AreEqual("LongBow", u.weaponId);
        Assert.AreEqual("", u.offhandId);
        CollectionAssert.AreEqual(new[] { "IronSword", "WoodenShield" }, u.backpack);
        Object.DestroyImmediate(u.gameObject);
    }

    [Test]
    public void RareWeapon_HasBonuses()
    {
        var b = WeaponCatalog.Get("IronSword");
        var r = WeaponCatalog.Get("IronSword@1");
        var e = WeaponCatalog.Get("IronSword@2");
        Assert.AreEqual(b.range + 1, r.range); Assert.AreEqual(b.damage + 2, r.damage);
        Assert.AreEqual(b.range + 2, e.range); Assert.AreEqual(b.damage + 4, e.damage);
        Assert.IsTrue(Equipment.IsTwoHanded("LongBow@2"));
    }

    [Test]
    public void Rewards_AttrAndPotion()
    {
        var u = TestKit.Unit("A");
        float str = u.stats.STR;
        Assert.IsTrue(Loot.ApplyEffect(u, "attr:STR:2"));
        Assert.AreEqual(str + 2, u.stats.STR);
        u.currentHP = 1;
        Assert.IsTrue(Loot.IsBagItem("pot:heal"));
        Assert.IsTrue(Loot.ApplyEffect(u, "pot:heal"));
        Assert.Greater(u.currentHP, 1);
        Object.DestroyImmediate(u.gameObject);
    }
}
