using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>Zona de nascimento (2026-12-14): o corpo inteiro cabe nela e a beirada é clicável.</summary>
public class SpawnZoneTests
{
    [Test]
    public void TeamZones_SplitTheMap_WithoutGapOrOverlap()
    {
        var a = SpawnZone.ZoneRect(false, 0, 0, 90, 90);
        var b = SpawnZone.ZoneRect(false, 1, 1, 90, 90);
        Assert.AreEqual(new RectInt(0, 0, 45, 90), a);
        Assert.AreEqual(new RectInt(45, 0, 45, 90), b);
    }

    [Test]
    public void EveryZoneCell_SnapsToABodyInsideTheZone()
    {
        var zone = SpawnZone.ZoneRect(true, 3, 0, 91, 91);
        foreach (int fp in new[] { 1, 3, 4 })
            foreach (var cell in zone.allPositionsWithin)
            {
                var anchor = SpawnZone.SnapAnchor(zone, cell, fp);
                Assert.IsTrue(SpawnZone.BodyInZone(zone, anchor, fp), $"fp {fp} em {cell}");
                var body = new RectInt(anchor.x, anchor.y, fp, fp);
                Assert.IsTrue(body.Contains(cell), $"o corpo cobre a célula apontada: fp {fp} em {cell}");
            }
    }
}
