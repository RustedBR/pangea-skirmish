using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Sons das ações (2026-12-26): todos existem, com tomadas de tamanho curto, e o som da arma cai no instante do golpe.</summary>
public class ActionSoundTests
{
    private static readonly (string name, int takes)[] Sounds =
    {
        ("sfx_slash", 3), ("sfx_chop", 3), ("sfx_thrust", 2), ("sfx_bow", 3), ("sfx_bite", 3), ("sfx_hit", 4), ("sfx_critical", 1), ("sfx_block", 3), ("sfx_dodge", 3), ("sfx_miss", 2),
        ("sfx_dash", 1), ("sfx_tackle", 1), ("sfx_death", 2), ("sfx_fury", 1), ("sfx_stone", 1), ("sfx_shield_magic", 1), ("sfx_guard", 3), ("sfx_shatter", 1), ("sfx_flow", 1), ("sfx_flow_push", 1),
        ("sfx_aim", 1), ("sfx_spell_fire", 2), ("sfx_spell_water", 2), ("sfx_spell_earth", 2), ("sfx_spell_air", 2), ("sfx_spell_magic", 2), ("sfx_wall", 1), ("sfx_heal", 1), ("sfx_burn", 1),
        ("sfx_cast_start", 1), ("sfx_interrupt", 1), ("sfx_leap", 1), ("sfx_step", 5), ("sfx_step_grass", 5),
        ("sfx_snap", 2), ("sfx_ignite", 2), ("sfx_burst_throw", 1), ("sfx_implode", 1), ("sfx_blast", 2), ("sfx_drop", 1), ("sfx_fire_thread", 1), ("sfx_boil", 1), ("sfx_steam", 2),
        ("sfx_magma_arm", 1), ("sfx_magma_throw", 1), ("sfx_magma_hit", 2), ("sfx_circle", 1), ("sfx_lance", 1), ("sfx_pierce", 2),
    };

    [Test]
    public void EverySound_HasItsTakes([ValueSource(nameof(Sounds))] (string name, int takes) s)
    {
        for (int i = 1; i <= s.takes; i++)
        {
            var c = Resources.Load<AudioClip>("Audio/" + s.name + (i == 1 ? "" : "_" + i));
            Assert.IsNotNull(c, s.name + " tomada " + i); Assert.Less(c.length, 1.7f); Assert.AreEqual(1, c.channels);
        }
    }

    [TestCase("IronSword", 0.16f)]
    [TestCase("IronAxe", 0.23f)]
    [TestCase("WoodenStaff", 0.02f)]
    public void WeaponSound_PeaksWhenTheBlowLands(string weapon, float peak)
    {
        TestKit.LoadTuning(); var u = TestKit.Unit("S", footprint: 4);
        try
        {
            u.modelId = "GuerreiroFbx"; var m = UnitModel3D.Attach(u, null, null, Color.blue, "", 1f, WeaponCatalog.Get(weapon));
            typeof(Unit).GetField("_model", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(u, m);
            float dur = Tuning.Get().attackAnimDuration; Assert.AreEqual(dur * Tuning.Get().attackImpactAt, u.AttackSoundAt(dur) + peak, 0.011f);
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }

    [Test]
    public void BowSound_StartsWhenTheStringIsReleased()
    {
        TestKit.LoadTuning(); var u = TestKit.Unit("S", footprint: 4);
        try
        {
            u.modelId = "ArqueiraFbx"; var m = UnitModel3D.Attach(u, null, null, Color.blue, "", 1f, WeaponCatalog.Get("LongBow"));
            Assert.That(m.ShotAt, Is.InRange(0.3f, 0.45f), "antes do acerto, quando a flecha sai");
        }
        finally { Object.DestroyImmediate(u.gameObject); }
    }
}
