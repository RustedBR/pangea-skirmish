using NUnit.Framework;
using PangeaSkirmish;

public class QuickBuildsTests
{
    [Test]
    public void Rival_KeepsGear_AndIsPlayedByTheAi()
    {
        foreach (var b in QuickBuilds.All)
        {
            var c = BeastAI.BuildRivalPreset(b, 3, 15);
            Assert.AreEqual(b.Weapon, c.weaponId, b.Name);
            Assert.AreEqual(3, c.aiTier, b.Name);
            Assert.IsNotEmpty(c.grimoire, b.Name);
            Assert.IsNotEmpty(c.modelId, b.Name + ": aparência de herói, não de fera");
            Assert.GreaterOrEqual(c.stats.STR, 1);
        }
        Assert.IsFalse(BeastAI.RivalAppears(1, 0), "camada 1 só tem feras");
    }

    [Test]
    public void EveryBuild_IsValid_AndNotOverweight()
    {
        Assert.AreEqual(8, QuickBuilds.All.Length);
        foreach (var b in QuickBuilds.All)
        {
            var c = b.Create();
            Assert.AreEqual("", PlayerProfile.WhyInvalid(c), b.Name);
            Assert.IsNotNull(WeaponCatalog.Get(c.weaponId), b.Name + ": arma");
            Assert.LessOrEqual(Equipment.TotalWeight(Equipment.Of(c)), Equipment.WeightLimit(c.stats.VIT), b.Name + ": peso");
            if (Equipment.IsTwoHanded(c.weaponId)) Assert.AreEqual("", c.offhandId, b.Name + ": duas mãos");
        }
    }
}
