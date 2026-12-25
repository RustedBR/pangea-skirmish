using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Toda fera da descida e do tutorial aparece como o urso, em qualquer papel e tamanho (2026-12-24).</summary>
public class BeastModelTests
{
    [Test]
    public void EveryBeast_IsTheBear()
    {
        TestKit.LoadTuning();
        var go = new GameObject("fera"); var u = go.AddComponent<Unit>();
        u.definitionId = "monster";
        try
        {
            for (int i = 0; i < 6; i++)
                foreach (BeastAI.BeastSize size in System.Enum.GetValues(typeof(BeastAI.BeastSize)))
                {
                    u.unitName = BeastAI.BuildPreset(i, 2, 30, size).presetName;
                    Assert.AreEqual("Urso", UnitModel3D.MonsterModelFor(u), u.unitName);
                }
            foreach (var n in new[] { "Fera", "Lobo Alfa", "Espreitador", "" }) { u.unitName = n; Assert.AreEqual("Urso", UnitModel3D.MonsterModelFor(u), n); }
        }
        finally { Object.DestroyImmediate(go); }
    }
}
