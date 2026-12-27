using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using PangeaSkirmish;

/// <summary>Testes da mecânica de colisão real (GDD-028 fase 2).</summary>
public class CollisionTests
{
    [Test]
    public void CollisionGrid_OccupyRelease_IsFootprintFree()
    {
        var c = new CollisionGrid();
        c.Configure(20, 20);
        Assert.IsTrue(c.IsFootprintFree(new Vector2Int(3, 3), 3));
        object who = new object();
        c.Occupy(new Vector2Int(3, 3), 3, who);
        Assert.IsFalse(c.IsFootprintFree(new Vector2Int(3, 3), 3));
        Assert.IsFalse(c.IsFootprintFree(new Vector2Int(4, 4), 3)); // sobreposição parcial
        Assert.IsTrue(c.IsFootprintFree(new Vector2Int(3, 3), 3, who)); // ignore = quem ocupa
        c.Release(new Vector2Int(3, 3), 3);
        Assert.IsTrue(c.IsFootprintFree(new Vector2Int(3, 3), 3));
    }

    [Test]
    public void CollisionGrid_Walkable_Blocks()
    {
        var c = new CollisionGrid();
        c.Configure(10, 10);
        Assert.IsTrue(c.IsWalkable(2, 2));
        c.SetWalkable(2, 2, false);
        Assert.IsFalse(c.IsWalkable(2, 2));
    }

    [Test]
    public void CollisionGrid_ZLevel_RampDelta()
    {
        var c = new CollisionGrid();
        c.Configure(10, 10);
        c.SetZLevel(2, 2, 1);
        c.SetZLevel(3, 2, 2);
        Assert.AreEqual(1, c.HeightDelta(2, 2, 3, 2)); // Δ<=1 = rampa jogável
        c.SetZLevel(4, 2, 5);
        Assert.AreEqual(3, c.HeightDelta(3, 2, 4, 2)); // Δ>1 = bloqueia
    }

    [Test]
    public void UnitBridge_RegistersAndClearsOccupancy()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        var u = TestKit.Unit("U", new Vector2Int(2, 2));
        u.Init(grid, new Vector2Int(2, 2), Color.white, "");
        UnitCollisionBridge.SyncAll(grid);
        Assert.IsFalse(grid.Collision.IsFootprintFree(new Vector2Int(2, 2), u.stats.Footprint));
        Object.DestroyImmediate(u.gameObject);
        UnitCollisionBridge.SyncAll(grid);
        Assert.IsTrue(grid.Collision.IsFootprintFree(new Vector2Int(2, 2), 3));
        Object.DestroyImmediate(grid.gameObject);
    }

    [Test]
    public void Wall_IsPartOfTheTerrain_AndBarsWhoComesFromOutside()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build(); SpellResolver.WallBlocks.Clear();
        var block = new SpellResolver.WallBlockData { x = 5, y = 5, hp = 10, hpMax = 10, height = 6, wallId = 1, roundsLeft = 3 };
        SpellResolver.RaiseWalls(grid, new SpellField(), new System.Collections.Generic.List<SpellResolver.WallBlockData> { block }, null);
        Assert.AreSame(block, grid.WallAt(8, 8)); Assert.AreEqual(grid.GroundHeight(8, 8) + 6, grid.Collision.GetZLevel(8, 8)); Assert.IsTrue(grid.WallBars(new Vector2Int(2, 5), new Vector2Int(3, 5), 3));
        SpellResolver.WallBlocks.Clear();
        Object.DestroyImmediate(grid.gameObject);
    }

    [Test]
    public void Grid_IsAnchorInBounds_RejectsNonWalkableCell()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        grid.Collision.SetWalkable(5, 5, false);
        // Footprint 3x3 em (3,3) cobre (5,5) → inválido; em (10,10) → válido.
        Assert.IsFalse(grid.IsAnchorInBounds(new Vector2Int(3, 3), 3));
        Assert.IsTrue(grid.IsAnchorInBounds(new Vector2Int(10, 10), 3));
        Object.DestroyImmediate(grid.gameObject);
    }

    [Test]
    public void Grid_CanStepBetween_BlocksZJumpAndNonWalkable()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        grid.Collision.SetZLevel(2, 2, 1);
        grid.Collision.SetZLevel(3, 2, 2);
        Assert.IsTrue(grid.CanStepBetween(new Vector2Int(2, 2), new Vector2Int(3, 2))); // Δ1 = rampa
        grid.Collision.SetZLevel(3, 2, 3);
        Assert.IsTrue(grid.CanStepBetween(new Vector2Int(2, 2), new Vector2Int(3, 2))); // Δ2 = ainda atravessa (GDD-029)
        grid.Collision.SetZLevel(3, 2, 4);
        Assert.IsFalse(grid.CanStepBetween(new Vector2Int(2, 2), new Vector2Int(3, 2))); // Δ3 = parede
        grid.Collision.SetZLevel(3, 2, 1);
        grid.Collision.SetWalkable(3, 2, false);
        Assert.IsFalse(grid.CanStepBetween(new Vector2Int(2, 2), new Vector2Int(3, 2))); // chão sólido
        Object.DestroyImmediate(grid.gameObject);
    }

    // ── GDD-029: sobreposição na ação + empurrão no planejamento ──

    [Test]
    public void Overlap_EqualSizes_BothMoveHalf()
    {
        var bodies = new List<OverlapResolver.Body> { new OverlapResolver.Body(new Vector2Int(10, 10), 9), new OverlapResolver.Body(new Vector2Int(16, 10), 9) };
        var r = OverlapResolver.Separate(bodies, (i, a) => true, 32);
        Assert.AreEqual(new Vector2Int(8, 10), r[0]);   // sobreposição de 3 colunas: 2 para um lado, 1 para o outro
        Assert.AreEqual(new Vector2Int(17, 10), r[1]);
        Assert.LessOrEqual(r[0].x + 9, r[1].x);
    }

    [Test]
    public void Overlap_BiggerMovesLess()
    {
        var bodies = new List<OverlapResolver.Body> { new OverlapResolver.Body(new Vector2Int(10, 10), 18), new OverlapResolver.Body(new Vector2Int(22, 14), 9) };
        var r = OverlapResolver.Separate(bodies, (i, a) => true, 32);
        int bigMoved = Mathf.Abs(r[0].x - 10) + Mathf.Abs(r[0].y - 10);
        int smallMoved = Mathf.Abs(r[1].x - 22) + Mathf.Abs(r[1].y - 14);
        Assert.Less(bigMoved, smallMoved);
        Assert.LessOrEqual(r[0].x + 18, r[1].x);
    }

    [Test]
    public void Overlap_BlockedSide_OtherTakesAll()
    {
        var bodies = new List<OverlapResolver.Body> { new OverlapResolver.Body(new Vector2Int(0, 0), 9), new OverlapResolver.Body(new Vector2Int(4, 0), 9) };
        var r = OverlapResolver.Separate(bodies, (i, a) => a.x >= 0 && a.y >= 0, 32);  // unidade 0 colada na borda
        Assert.AreEqual(new Vector2Int(0, 0), r[0]);
        Assert.AreEqual(new Vector2Int(9, 0), r[1]);
    }

    [Test]
    public void Overlap_ThreeStacked_AllSeparated()
    {
        var bodies = new List<OverlapResolver.Body> { new OverlapResolver.Body(new Vector2Int(30, 30), 9), new OverlapResolver.Body(new Vector2Int(31, 30), 9), new OverlapResolver.Body(new Vector2Int(32, 31), 9) };
        var r = OverlapResolver.Separate(bodies, (i, a) => true, 64);
        for (int i = 0; i < 3; i++)
            for (int j = i + 1; j < 3; j++)
                Assert.IsFalse(GridManager.FootprintsOverlap(r[i], 9, r[j], 9), $"{i} e {j} ainda sobrepostos");
    }

    [Test]
    public void Overlap_RandomPiles_NeverLeftOverlapping()
    {
        var rng = new System.Random(1);
        int[] sizes = { 9, 9, 9, 4, 18 };
        for (int t = 0; t < 1000; t++)
        {
            int n = rng.Next(2, 7);
            var bodies = new List<OverlapResolver.Body>();
            for (int i = 0; i < n; i++)
                bodies.Add(new OverlapResolver.Body(new Vector2Int(rng.Next(40, 56), rng.Next(40, 56)), sizes[rng.Next(sizes.Length)]));
            var r = OverlapResolver.Separate(bodies, (i, a) => true, 32);
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    Assert.IsFalse(GridManager.FootprintsOverlap(r[i], bodies[i].Size, r[j], bodies[j].Size), $"caso {t}: {i} e {j} sobrepostos");
        }
    }

    // ── GDD-029: expansão do mapa ──

    [Test]
    public void Expansion_OnlyTriggeredSide()
    {
        var s = MapExpansion.Plan(90, 90, new[] { (new Vector2Int(78, 40), 9) }, 9, 9);
        Assert.AreEqual(9, s.Right);
        Assert.AreEqual(0, s.Left); Assert.AreEqual(0, s.Up); Assert.AreEqual(0, s.Down);
        Assert.IsFalse(MapExpansion.Plan(90, 90, new[] { (new Vector2Int(40, 40), 9) }, 9, 9).Any);
    }

    [Test]
    public void Expansion_StripCopiesBorderHeight()
    {
        var grid = new GameObject("g").AddComponent<GridManager>();
        grid.width = 20; grid.height = 20;
        grid.Build();
        grid.SetCell(19, 5, grid.GetTerrainName(19, 5), 2, "");
        var u = TestKit.Unit("U", new Vector2Int(10, 5));
        u.Init(grid, new Vector2Int(10, 5), Color.white, "");
        var units = new List<Unit> { u };
        bool grew = MapExpansion.ExpandIfNeeded(grid, units, null);
        Assert.IsTrue(grew);
        Assert.Greater(grid.width, 20);
        int strip = GridManager.ChunkSize;   // 2026-12-27: a faixa é um chunk inteiro
        Assert.AreEqual(2, grid.GetHeight(grid.width - 1, 5 + strip), "faixa nova não seguiu a altura da borda"); // grid 20x20 também cresce para baixo (+1 chunk)
        Assert.AreEqual(new Vector2Int(10, 5 + strip), u.anchor, "unidade não foi deslocada junto com a faixa de baixo");
        Object.DestroyImmediate(u.gameObject);
        Object.DestroyImmediate(grid.gameObject);
    }

    // ── Tamanho na escala de sub-tiles (UnitSize ×3) ──

    [Test]
    public void UnitSize_NormalUnitIsMedium()
    {
        Assert.AreEqual(SizeCategory.Medium, UnitSize.Category(AttributeStats.DefaultFootprint));
        // 2026-12-05: escala 2,3,4,5,6,7 (Tiny..Gargantuan)
        Assert.AreEqual(SizeCategory.Tiny, UnitSize.Category(2));
        Assert.AreEqual(SizeCategory.Small, UnitSize.Category(3));
        Assert.AreEqual(SizeCategory.Large, UnitSize.Category(5));
        Assert.AreEqual(SizeCategory.Gargantuan, UnitSize.Category(7));
        Assert.AreEqual(3, UnitSize.Of(AttributeStats.DefaultFootprint).reach);
    }

    // ── Formas das armas num alvo padrão 4×4 (recortadas pelo corpo; escala de 2026-12-05) ──

    [TestCase("Hatchet", 12)]
    [TestCase("IronAxe", 16)]
    [TestCase("WoodenSword", 4)]
    [TestCase("IronSword", 8)]
    [TestCase("WoodenStaff", 15)]
    [TestCase("ArcaneStaff", 15)]
    [TestCase("Scepter", 9)]
    [TestCase("ApprenticeWand", 9)]
    [TestCase("ShortBow", 9)]
    [TestCase("LongBow", 9)]
    [TestCase("Claws", 5)]
    public void WeaponShape_TilesOnStandardTarget(string id, int tiles)
    {
        Assert.AreEqual(tiles, AttackShape.CenteredTiles(WeaponCatalog.Get(id)), id);
    }

    // Alcances atuais do GameTuning (2026-11-30).
    [TestCase("WoodenStaff", 20)]
    [TestCase("ShortBow", 21)]
    [TestCase("LongBow", 25)]
    [TestCase("Scepter", 20)]
    public void RangedWeapons_Range(string id, int range)
    {
        Assert.AreEqual(range, WeaponCatalog.Get(id).range, id);
    }

    // Conta nova (2026-12-20): golpe cheio = STR × k + bônus × teto de tiles (forma inteira no alvo).
    [TestCase("Hatchet", 9f)]        // 5×1 + 1×4
    [TestCase("IronAxe", 18f)]       // 5×2 + 1×8
    [TestCase("WoodenSword", 11f)]   // 5×1 + 2×3
    [TestCase("IronSword", 10f)]     // 5×1 + 1×5
    public void FullStrike_IsAttributeTimesKPlusTileBonus(string id, float expected)
    {
        var st = new AttributeStats { STR = 5 };
        WeaponDef.ApplyTo(st, WeaponCatalog.Get(id), Tuning.Get());
        var c = st.Curve;
        Assert.AreEqual(expected, c.Total(c.Count(99)), 0.01f, id);
    }

    /// <summary>2026-12-02 (feedback #77): arma rara/épica de corpo a corpo continua escalando com STR e contra-atacando.</summary>
    [TestCase("IronAxe@1")]
    [TestCase("IronAxe@2")]
    [TestCase("IronSword@2")]
    public void RareMeleeWeapon_StillScalesWithStr(string id)
    {
        var w = WeaponCatalog.Get(id);
        var st = new AttributeStats { STR = 20, DEX = 1 };
        WeaponDef.ApplyTo(st, w, Tuning.Get());
        Assert.IsTrue(st.strScalesDamage, id + ": a raridade tirou a arma do corpo a corpo");
        var cv = st.Curve;
        Assert.AreEqual(w.damage + 20f * w.attrK + w.tileBonus * w.tileCap, cv.Total(cv.Count(99)), 0.01f, id);
        Assert.LessOrEqual(w.KindRange, 1, id + ": golpe de oportunidade precisa de arma corpo a corpo");
        Assert.Greater(w.range, WeaponCatalog.Get(WeaponCatalog.BaseId(id)).range, id + ": a raridade ainda dá alcance");
    }

    [Test]
    public void PartialHit_GetsFractionOfStrike()
    {
        var st = new AttributeStats { STR = 5 };
        var axe = WeaponCatalog.Get("IronAxe");
        WeaponDef.ApplyTo(st, axe, Tuning.Get());
        // Conta nova: 2 tiles tocando valem o piso da arma (4): STR 5 × 2 + 4 = 14. Tiles demais param no teto (8): 18.
        var c = st.Curve;
        Assert.AreEqual(4, c.Count(2));
        Assert.AreEqual(14, Mathf.RoundToInt(c.PerTile(4) * 4));
        Assert.AreEqual(8, c.Count(13));
        Assert.AreEqual(18, Mathf.RoundToInt(c.PerTile(8) * 8));
    }

    [TestCase("Hatchet")]
    [TestCase("IronAxe")]
    [TestCase("IronSword")]
    public void MeleeShape_Diagonal_HasNoHoles(string id)
    {
        var w = WeaponCatalog.Get(id);
        var straight = AttackShape.Cells(w, new Vector2Int(0, -20), Vector2Int.zero).Count;
        var cells = new HashSet<Vector2Int>(AttackShape.Cells(w, new Vector2Int(-20, -20), Vector2Int.zero));
        foreach (var c in new List<Vector2Int>(cells))
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                var n = c + new Vector2Int(dx, dy);
                if (cells.Contains(n)) continue;
                int around = 0;
                foreach (var o in new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right })
                    if (cells.Contains(n + o)) around++;
                Assert.Less(around, 4, $"{id}: buraco em {n}");
            }
        Assert.That(cells.Count, Is.InRange(straight * 3 / 4, straight * 5 / 4), $"{id}: {cells.Count} vs {straight}");
    }
}
