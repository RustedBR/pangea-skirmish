using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using PangeaSkirmish;

/// <summary>
/// Garantias das feras híbridas (2026-12-06): papéis por índice, atributos inteiros que somam o orçamento,
/// mínimos (1; INT/WIS 2), tetos, piso de Mana, grimório por papel/camada e réplica pelo JSON do preset.
/// </summary>
public class BeastPresetTests
{
    private static readonly BeastAI.BeastSize[] Sizes = { BeastAI.BeastSize.Small, BeastAI.BeastSize.Medium, BeastAI.BeastSize.Large };

    private static int Sum(UnitStatBlock s) => Mathf.RoundToInt(s.STR + s.VIT + s.DEX + s.AGI + s.INT + s.WIS);

    /// <summary>Índice de spawn que cai no papel pedido (0 Bruto, 1 Conjurador, 2 Suporte, 3 Escaramuçador).</summary>
    private static int IndexOf(BeastRole r) => r == BeastRole.Brute ? 0 : r == BeastRole.Caster ? 1 : r == BeastRole.Support ? 2 : 3;

    private static readonly BeastRole[] Roles = { BeastRole.Brute, BeastRole.Caster, BeastRole.Support, BeastRole.Skirmisher };

    [Test]
    public void RoleFor_FixedComposition()
    {
        Assert.AreEqual(BeastRole.Brute, BeastAI.RoleFor(0, 1, 1));
        Assert.AreEqual(BeastRole.Caster, BeastAI.RoleFor(1, 2, 1));
        Assert.AreEqual(BeastRole.Support, BeastAI.RoleFor(2, 3, 1));
        Assert.AreEqual(BeastRole.Skirmisher, BeastAI.RoleFor(3, 7, 1));
        Assert.AreEqual(BeastRole.Caster, BeastAI.RoleFor(4, 7, 1));
        Assert.AreEqual(BeastRole.Brute, BeastAI.RoleFor(5, 7, 1));
        Assert.AreEqual(BeastRole.Support, BeastAI.RoleFor(6, 7, 1));
        Assert.AreEqual(BeastRole.Skirmisher, BeastAI.RoleFor(7, 9, 1));
    }

    [Test]
    public void Composition_FrontlineAlways_HealerFromThree()
    {
        for (int count = 1; count <= 8; count++)
        for (int layer = 1; layer <= 6; layer++)
        {
            bool brute = false, support = false, balm = false;
            for (int i = 0; i < count; i++)
            {
                var p = BeastAI.BuildPreset(i, layer, 20, BeastAI.SizeFor(i, layer), 0, count);
                brute |= p.aiRole == (int)BeastRole.Brute;
                support |= p.aiRole == (int)BeastRole.Support;
                balm |= p.grimoire.Contains("Balm");
            }
            Assert.IsTrue(brute, $"count {count} camada {layer}: sem Bruto");
            if (count >= 3)
            {
                Assert.IsTrue(support, $"count {count} camada {layer}: sem Suporte");
                Assert.IsTrue(balm, $"count {count} camada {layer}: ninguém tem Bálsamo");
            }
        }
    }

    [Test]
    public void BuildPreset_IsDeterministic()
    {
        for (int i = 0; i < 6; i++)
        for (int layer = 1; layer <= 6; layer++)
        {
            string a = JsonUtility.ToJson(BeastAI.BuildPreset(i, layer, 24, BeastAI.SizeFor(i, layer), 0, 6));
            string b = JsonUtility.ToJson(BeastAI.BuildPreset(i, layer, 24, BeastAI.SizeFor(i, layer), 0, 6));
            Assert.AreEqual(a, b);
        }
    }

    [Test]
    public void Attributes_SumToPoints_AndRespectMinimums_EveryRoleLayerSize()
    {
        var T = Tuning.Get();
        Assume.That(T.beastSizeMul == Vector3.one, "beastSizeMul ≠ 1 muda STR/VIT depois da soma");
        int extra = T.beastExtraWisLarge;
        foreach (int budget in new[] { 12, 20, 30 })
        foreach (var role in Roles)
        for (int layer = 1; layer <= 6; layer++)
        foreach (var size in Sizes)
        {
            var p = BeastAI.BuildPreset(IndexOf(role), layer, budget, size, 0, 4);
            var s = p.stats;
            string ctx = $"{role} camada {layer} {size} orçamento {budget}";
            Assert.AreEqual((int)role, p.aiRole, ctx);
            // Inteiros
            foreach (float v in new[] { s.STR, s.VIT, s.DEX, s.AGI, s.INT, s.WIS })
                Assert.AreEqual(Mathf.Round(v), v, ctx + ": atributo não inteiro");
            // Mínimos
            Assert.GreaterOrEqual(s.STR, 1f, ctx); Assert.GreaterOrEqual(s.VIT, 1f, ctx);
            Assert.GreaterOrEqual(s.DEX, 1f, ctx); Assert.GreaterOrEqual(s.AGI, 1f, ctx);
            Assert.GreaterOrEqual(s.INT, 2f, ctx + ": INT < 2");
            Assert.GreaterOrEqual(s.WIS, 2f, ctx + ": WIS < 2");
            // Soma = pontos do orçamento (+ WIS bônus da Grande e do piso de Mana, por cima do orçamento)
            int pts = BeastAI.PointsFor(layer, budget);
            int bonusMax = (size == BeastAI.BeastSize.Large ? extra : 0) + extra;
            int sum = Sum(s);
            Assert.GreaterOrEqual(sum, pts, ctx + ": soma abaixo dos pontos");
            Assert.LessOrEqual(sum, pts + bonusMax, ctx + ": soma passou do orçamento + bônus de WIS");
        }
    }

    [Test]
    public void Attributes_RespectCaps()
    {
        var T = Tuning.Get();
        int attrMax = T.attributeMax, agiMax = Mathf.Min(attrMax, T.agiMax);
        foreach (var role in Roles)
        for (int layer = 1; layer <= 6; layer++)
        foreach (var size in Sizes)
        {
            var s = BeastAI.BuildPreset(IndexOf(role), layer, 400, size, 0, 4).stats;
            foreach (float v in new[] { s.STR, s.VIT, s.DEX, s.INT, s.WIS })
                Assert.LessOrEqual(v, attrMax, $"{role} {layer} {size}");
            Assert.LessOrEqual(s.AGI, agiMax, $"{role} {layer} {size}: AGI");
        }
    }

    [Test]
    public void MaxMana_ReachesFloor()
    {
        foreach (int budget in new[] { 20, 30 })
        foreach (var role in Roles)
        for (int layer = 1; layer <= 6; layer++)
        foreach (var size in Sizes)
        {
            var p = BeastAI.BuildPreset(IndexOf(role), layer, budget, size, 0, 4);
            int mana = p.stats.ToAttributeStats().MaxMana;
            int floor = BeastAI.ManaFloorFor(layer);
            string ctx = $"{role} camada {layer} {size} orçamento {budget}: Mana {mana}";
            if (size == BeastAI.BeastSize.Large && layer > 2)
                // Grande (1 Mana por WIS): melhor esforço nas camadas fundas, mas nunca abaixo do piso da camada 1.
                Assert.GreaterOrEqual(mana, BeastAI.ManaFloorFor(1), ctx);
            else
                Assert.GreaterOrEqual(mana, floor, ctx + $" < piso {floor}");
        }
    }

    [Test]
    public void Grimoire_GrowsWithLayer_AndAllSpellsExist()
    {
        foreach (var role in Roles)
        {
            List<string> prev = null;
            for (int layer = 1; layer <= 6; layer++)
            {
                var g = BeastAI.BuildPreset(IndexOf(role), layer, 20, BeastAI.BeastSize.Medium, 0, 4).grimoire;
                Assert.IsNotEmpty(g, $"{role} camada {layer}");
                foreach (var id in g) Assert.IsNotNull(SpellCatalog.Get(id), $"magia inexistente: {id}");
                Assert.AreEqual(g.Count, new HashSet<string>(g).Count, $"{role} camada {layer}: repetida");
                if (prev != null)
                {
                    foreach (var id in prev) Assert.Contains(id, g, $"{role} camada {layer} perdeu {id}");
                    Assert.GreaterOrEqual(g.Count, prev.Count);
                }
                prev = g;
            }
        }
    }

    [Test]
    public void Grimoire_EveryRole_HasPhysicalFromLayer1_FrontlineOnlyPhysical()
    {
        // 2026-12-06 (Marcus): feras preferiam magias de INT. Todo papel tem física na camada 1; Bruto e Escaramuçador
        // começam só com físicas; Conjurador e Suporte têm elementais.
        foreach (var role in Roles)
        {
            var g = BeastAI.GrimoireFor(role, 1);
            bool phys = false, elem = false;
            foreach (var id in g)
            {
                var s = SpellCatalog.Get(id);
                if (s == null) continue;
                if (s.kind == SpellKind.Physical) phys = true; else elem = true;
            }
            Assert.IsTrue(phys, $"{role}: sem magia física na camada 1");
            bool front = role == BeastRole.Brute || role == BeastRole.Skirmisher;
            if (front) Assert.IsFalse(elem, $"{role}: linha de frente começa só com físicas");
            else Assert.IsTrue(elem, $"{role}: sem magia elemental na camada 1");
        }
    }

    [Test]
    public void Tier_ClampedFromLayer_AndNameInPtBr()
    {
        Assert.AreEqual(1, BeastAI.BuildPreset(0, 1, 20, BeastAI.BeastSize.Medium, 0, 1).aiTier);
        Assert.AreEqual(3, BeastAI.BuildPreset(0, 3, 20, BeastAI.BeastSize.Medium, 0, 3).aiTier);
        Assert.AreEqual(5, BeastAI.BuildPreset(0, 9, 20, BeastAI.BeastSize.Medium, 0, 9).aiTier);
        Assert.AreEqual("Fera Conjuradora Média 2", BeastAI.BuildPreset(1, 1, 20, BeastAI.BeastSize.Medium, 0, 2).presetName);
        Assert.AreEqual("Fera Bruta Grande 1", BeastAI.BuildPreset(0, 1, 20, BeastAI.BeastSize.Large, 0, 1).presetName);
        // Corpo menor que o tamanho (fallback do spawn): nome segue o corpo real.
        Assert.AreEqual("Fera Suporte Pequena 3", BeastAI.BuildPreset(2, 1, 20, BeastAI.BeastSize.Medium, 3, 3).presetName);
    }

    [Test]
    public void Preset_JsonRoundTrip_KeepsAiFields()
    {
        var p = BeastAI.BuildPreset(2, 3, 24, BeastAI.BeastSize.Small, 0, 4);
        var back = JsonUtility.FromJson<CharacterPreset>(JsonUtility.ToJson(p));
        Assert.AreEqual(p.aiTier, back.aiTier);
        Assert.AreEqual(p.aiRole, back.aiRole);
        CollectionAssert.AreEqual(p.grimoire, back.grimoire);
        Assert.AreEqual(p.stats.WIS, back.stats.WIS);
    }

    [Test]
    public void PlayerPreset_DefaultsToLegacy()
    {
        var p = new CharacterPreset();
        Assert.AreEqual(0, p.aiTier);
        Assert.AreEqual(0, p.aiRole);
        Assert.IsEmpty(p.grimoire);
    }
}
