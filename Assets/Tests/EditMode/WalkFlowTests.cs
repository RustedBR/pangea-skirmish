// WalkFlowTests.cs — andada de várias ações (2026-12-24): velocidade constante, sem frear entre uma ação e outra.

using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

public class WalkFlowTests
{
    private static float Speed(float k, bool a, bool b, int n) => (WalkClock.Ease(k + 0.005f, a, b, n) - WalkClock.Ease(k - 0.005f, a, b, n)) / 0.01f;

    [Test]
    public void Ease_GoesFromZeroToOne_AndNeverBack([Values(2, 6, 16)] int cells, [Values] bool easeIn, [Values] bool easeOut)
    {
        Assert.AreEqual(0f, WalkClock.Ease(0f, easeIn, easeOut, cells), 1e-4f); Assert.AreEqual(1f, WalkClock.Ease(1f, easeIn, easeOut, cells), 1e-4f);
        float last = 0f; for (int i = 1; i <= 100; i++) { float q = WalkClock.Ease(i / 100f, easeIn, easeOut, cells); Assert.GreaterOrEqual(q, last - 1e-5f); last = q; }
    }

    [Test]
    public void LinkedEnds_KeepFullSpeed_FreeEndsStop()
    {
        Assert.AreEqual(1f, Speed(0.02f, false, false, 16), 0.01f, "ligada dos dois lados: velocidade única");
        Assert.AreEqual(Speed(0.5f, true, false, 16), Speed(0.98f, true, false, 16), 0.02f, "ligada à próxima: não freia");
        Assert.AreEqual(Speed(0.5f, false, true, 16), Speed(0.02f, false, true, 16), 0.02f, "ligada à anterior: não acelera de novo");
        Assert.Less(Speed(0.99f, false, true, 16), 0.4f, "a última freia"); Assert.Less(Speed(0.01f, true, false, 16), 0.4f, "a primeira acelera");
    }
}
