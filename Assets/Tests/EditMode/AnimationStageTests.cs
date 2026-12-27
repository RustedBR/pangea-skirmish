using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>"Ver animações" (2026-12-23): só modelos e clipes novos, em todas as versões que existem.</summary>
public class AnimationStageTests
{
    private AnimationStage _stage;
    [SetUp] public void SetUp() { TestKit.LoadTuning(); _stage = AnimationStage.Create(64); }
    [TearDown] public void TearDown() { if (_stage != null) Object.DestroyImmediate(_stage.gameObject); }

    [Test]
    public void EveryActor_HasItsOwnClip_ForEveryListedAnimation()
    {
        foreach (var (id, label) in AnimationStage.Actors)
        {
            _stage.SetActor(id);
            var m = _stage.Actor.Model3D;
            Assert.IsNotNull(m, label);
            bool bear = id == AnimationStage.BearActor;
            var beast = m.GetComponentInChildren<MonsterClips>();
            var set = m.GetComponentInChildren<WeaponClips>();
            if (bear) Assert.IsNotNull(beast, label); else Assert.IsTrue(m.UsesOwnClips, label + " usa a biblioteca antiga");
            var hands = id.Split('/');
            foreach (var (clip, name) in AnimationStage.ClipsFor(id))
            {
                var c = AnimationStage.Clips.First(x => x.id == clip);
                bool shield = hands.Length > 2 && hands[2] == "WoodenShield"; object own = bear ? beast.Get(c.beast)
                    : new[] { "snap", "burst", "boil", "magma", "lance", "jet", "cure", "mire", "tide", "shard", "sand", "wall", "gust", "pull", "step", "sight" }.Contains(c.human) ? set.GetFire(c.human, shield, hands[2] != "" && !shield, hands[1].EndsWith("Staff"), hands[1] == "IronAxe", hands[1].EndsWith("Bow"), hands[1] == "" && hands[2] == "")
                    : set.Get(c.human, hands[2] == "WoodenShield", hands[2] != "" && hands[2] != "WoodenShield", hands[1] == "Hatchet", false, hands[1] == "Scepter" || hands[1] == "ApprenticeWand", false, hands[1].EndsWith("Staff"), hands[1] == "IronAxe", hands[1].EndsWith("Bow"), hands[1] == "" && hands[2] == "");
                Assert.IsNotNull(own, $"{label}: {name}");
            }
        }
    }

    [Test]
    public void List_ShowsEveryNewClip_AndEveryPairOfHands()
    {
        var ids = AnimationStage.Actors.Select(a => a.id).ToArray();
        Assert.AreEqual(ids.Length, ids.Distinct().Count());
        foreach (var id in new[] { "Aventureiro/IronSword/", "Aventureiro/IronSword/WoodenShield", "Aventureiro/IronSword/IronSword", "Aventureiro/IronSword/Hatchet",
                                   "Aventureiro/Hatchet/", "Aventureiro/Hatchet/WoodenShield", "Aventureiro/Hatchet/IronSword", "Aventureiro/Hatchet/Hatchet",
                                   "Aventureiro/Scepter/", "Aventureiro/ApprenticeWand/WoodenShield", "Aventureiro/Scepter/Hatchet", "Aventureiro/WoodenStaff/", "Aventureiro/ArcaneStaff/", "Aventureiro/IronAxe/", "Aventureiro/ShortBow/", "Aventureiro/LongBow/", "Aventureiro//", "Mago/WoodenStaff/", "Mago/ArcaneStaff/", "Mago/Scepter/", "Mago/ApprenticeWand/WoodenShield", "Mago/Scepter/IronSword", "Mago/Scepter/Hatchet", "Mago/ApprenticeWand/Scepter", "Mago/IronSword/", "Mago/IronSword/WoodenShield", "Mago/IronSword/Hatchet", "Mago/Hatchet/", "Mago/Hatchet/WoodenShield", "Mago/Hatchet/Hatchet", "Mago/Hatchet/Scepter", "Mago/IronAxe/", "Mago/ShortBow/", "Mago/LongBow/", "Mago//", "Guerreiro/IronSword/", "Guerreiro/IronSword/WoodenShield", "Guerreiro/IronAxe/", "Guerreiro/IronSword/Hatchet", "Guerreiro/Hatchet/", "Guerreiro/Scepter/WoodenShield", "Guerreiro/ApprenticeWand/Scepter", "Guerreiro/WoodenStaff/", "Guerreiro/ArcaneStaff/", "Guerreiro/ShortBow/", "Guerreiro/LongBow/", "Guerreiro//", "Tanque/IronSword/", "Tanque/IronSword/WoodenShield", "Tanque/IronSword/Hatchet", "Tanque/Hatchet/WoodenShield", "Tanque/Scepter/", "Tanque/ApprenticeWand/Scepter", "Tanque/IronAxe/", "Tanque/WoodenStaff/", "Tanque/ArcaneStaff/", "Tanque/ShortBow/", "Tanque/LongBow/", "Tanque//", "Arqueira/IronSword/", "Arqueira/IronSword/WoodenShield", "Arqueira/IronSword/Hatchet", "Arqueira/Hatchet/", "Arqueira/Scepter/WoodenShield", "Arqueira/ApprenticeWand/Scepter", "Arqueira/IronAxe/", "Arqueira/WoodenStaff/", "Arqueira/ArcaneStaff/", "Arqueira/ShortBow/", "Arqueira/LongBow/", "Arqueira//", "Urso" })
            CollectionAssert.Contains(ids, id);
        var bear = Resources.Load<GameObject>("Models/Base/Urso").GetComponentInChildren<MonsterClips>();
        foreach (var c in bear.Clips) Assert.IsTrue(AnimationStage.Clips.Any(x => x.beast == c.name), "urso sem " + c.name + " na lista");
        var hero = Resources.Load<GameObject>("Models/Base/AventureiroFbx").GetComponentInChildren<WeaponClips>();
        foreach (var c in hero.Sword.Concat(hero.SwordShield).Concat(hero.DualWield).Concat(hero.Axe).Concat(hero.Wand).Concat(hero.Staff).Concat(hero.GreatAxe).Concat(hero.Bow).Concat(hero.Unarmed))
            Assert.IsTrue(AnimationStage.Clips.Any(x => x.human == c.name.Split('_')[0]), "Aventureiro sem " + c.name + " na lista");
    }

    [Test]
    public void Bite_PlaysTheBite()
    {
        _stage.SetActor(AnimationStage.BearActor); _stage.Play("bite");
        var f = typeof(UnitModel3D).GetField("_beastAttack", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.AreEqual("bite", f.GetValue(_stage.Actor.Model3D));
    }
}
