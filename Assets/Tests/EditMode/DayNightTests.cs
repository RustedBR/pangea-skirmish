using NUnit.Framework;
using PangeaSkirmish;

/// <summary>Dia e noite (2026-12-27): relógio de 24 h, descanso de 8 h, fases e escuro.</summary>
public class DayNightTests
{
    [TearDown] public void Clean() => DayNight.Reset();

    [Test]
    public void Phase_ByHour()
    {
        Assert.AreEqual(DayNight.Day, DayNight.PhaseAt(10f));
        Assert.AreEqual(DayNight.Day, DayNight.PhaseAt(7f));
        Assert.AreEqual(DayNight.Dusk, DayNight.PhaseAt(17f));
        Assert.AreEqual(DayNight.Dusk, DayNight.PhaseAt(6f), "amanhecer conta como entardecer para as feras");
        Assert.AreEqual(DayNight.Night, DayNight.PhaseAt(20f));
        Assert.AreEqual(DayNight.Night, DayNight.PhaseAt(2f));
        Assert.AreEqual(DayNight.Night, DayNight.PhaseAt(-2f), "−2 h = 22 h");
        Assert.AreEqual("Amanhecer", DayNight.NameAt(6f));
        Assert.AreEqual("Entardecer", DayNight.NameAt(18f));
    }

    [Test]
    public void Rest_EightHours_FromTenRepeatsTheOldThreeSteps()
    {
        // Partida começa às 10h; cada descanso passa 8 h: dia → entardecer → noite → dia, como os três passos antigos.
        float h = 10f;
        int[] expected = { DayNight.Dusk, DayNight.Night, DayNight.Day };
        foreach (var e in expected) { h = DayNight.Wrap(h + 8f); Assert.AreEqual(e, DayNight.PhaseAt(h), $"{h} h"); }
    }

    [Test]
    public void Clock_Formats()
    {
        Assert.AreEqual("10:00", DayNight.Clock(10f));
        Assert.AreEqual("14:30", DayNight.Clock(14.5f));
        Assert.AreEqual("00:15", DayNight.Clock(24.25f));
        Assert.AreEqual("23:59", DayNight.Clock(23.999f));
    }

    [Test]
    public void HoursFor_RealTime()
    {
        Assert.AreEqual(1f, DayNight.HoursFor(60f, 24f), 1e-4f, "24 min por dia = 1 h de jogo por minuto real");
        Assert.AreEqual(24f, DayNight.HoursFor(24f * 60f, 24f), 1e-3f);
        Assert.AreEqual(0f, DayNight.HoursFor(60f, 0f), "0 = relógio parado");
        Assert.AreEqual(0f, DayNight.HoursFor(-1f, 24f));
    }

    [Test]
    public void Darkness_DayClear_NightFull_SmoothBetween()
    {
        Assert.AreEqual(0f, DayNight.DarknessAt(12f));
        Assert.AreEqual(1f, DayNight.DarknessAt(0f));
        Assert.AreEqual(1f, DayNight.DarknessAt(22f));
        float d18 = DayNight.DarknessAt(18f), d19 = DayNight.DarknessAt(19f);
        Assert.Greater(d18, 0f); Assert.Less(d18, d19); Assert.Less(d19, 1f);
        Assert.AreEqual(UnityEngine.Color.white, DayNight.TintAt(12f));
    }

    [Test]
    public void Advance_And_FastForward()
    {
        DayNight.SetHour(23f);
        DayNight.Advance(2f);
        Assert.AreEqual(1f, DayNight.Hour, 1e-4f, "passa da meia-noite");
        DayNight.SetHourFastForward(9f);
        Assert.AreEqual(9f, DayNight.Hour, 1e-4f, "a hora oficial pula já");
        Assert.AreEqual(1f, DayNight.ShownHour, 1e-4f, "a mostrada corre depois, no Tick");
        for (int i = 0; i < 200; i++) DayNight.Tick(0.05f);
        Assert.AreEqual(9f, DayNight.ShownHour, 1e-3f);
    }
}
