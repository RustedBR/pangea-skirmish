using System.Collections;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>Ordem do tick e rounds (2026-11-14): magias → ataques → andadas, fuga por AGI,
/// esquiva com dano primeiro e ação que atravessa o round.</summary>
public class RoundFlowTests
{
    private Battlefield _b;
    [UnitySetUp] public IEnumerator SetUp()
    {
        // Sem domain reload, a instância de input trocada pelo teste de toque pode sobrar e o Input System
        // solta um assert interno ("Map index out of range") aqui. Não é regra do round; os Asserts é que valem.
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
        _b = new Battlefield(); yield return _b.Build();
    }
    [TearDown] public void TearDown() { Battlefield.Clean(); RuntimeMultiplayerSession.IsMultiplayer = false; }

    /// <summary>O alvo termina uma andada no mesmo tick em que o golpe (ou magia) termina.</summary>
    private IEnumerator SameTick(Unit actor, ActionType type, Unit target, string spell, Vector2Int away)
    {
        int d = type == ActionType.Spell ? TickRules.Duration(actor, ActionType.Spell, false, SpellCatalog.Get(spell)) : TickRules.Duration(actor, type, false);
        int mv = TickRules.Duration(target, ActionType.Move, false);
        int waits = Battlefield.Align(target, d, mv);
        Assume.That(waits >= 0, $"alinhar ação ({d}) e andada ({mv})");
        Battlefield.Begin(actor); Battlefield.Begin(target);
        if (type == ActionType.Spell) Battlefield.Cast(actor, spell, target); else Battlefield.Attack(actor, target);
        Battlefield.Wait(target, waits);
        Battlefield.Move(target, away);
        yield return _b.Step();
    }

    [UnityTest]
    public IEnumerator SpellLandsBeforeMove()
    {
        var mage = _b.Add("Maga", Team.Player, new Vector2Int(4, 10), "ArcaneStaff", 0);
        var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(9, 10), "IronSword", 1);
        int hp = foe.currentHP; var start = foe.anchor;
        yield return SameTick(mage, ActionType.Spell, foe, "StoneShard", start + new Vector2Int(0, 2));
        Assert.Less(foe.currentHP, hp, "a magia acertou");
        Assert.AreEqual(start, foe.anchor, "pegou antes da andada, e a Lasca de pedra a cancelou");
    }

    [UnityTest]
    public IEnumerator AttackLandsBeforeMove_UnlessTargetIsMoreAgile()
    {
        var atk = _b.Add("Espada", Team.Player, new Vector2Int(10, 6), "IronSword", 0, agi: 3);
        var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(10, 10), "IronSword", 1, agi: 3);
        int hp = foe.currentHP;
        yield return SameTick(atk, ActionType.Attack, foe, null, foe.anchor + new Vector2Int(0, foe.EffectiveMoveStep));
        Assert.Less(foe.currentHP, hp, "AGI empatada: o golpe pega antes de ele sair");

        var fast = _b.Add("Ágil", Team.Enemy, new Vector2Int(20, 10), "IronSword", 1, agi: 8);
        var atk2 = _b.Add("Espada 2", Team.Player, new Vector2Int(20, 6), "IronSword", 0, agi: 3);
        foe.currentHP = 0; foe.gameObject.SetActive(false);
        int hp2 = fast.currentHP;
        yield return SameTick(atk2, ActionType.Attack, fast, null, fast.anchor + new Vector2Int(0, fast.EffectiveMoveStep));
        Assume.That(GridManager.FootprintGap(atk2.anchor, atk2.stats.Footprint, fast.anchor, fast.stats.Footprint) > atk2.EffectiveAttackRange);
        Assert.AreEqual(hp2, fast.currentHP, "mais ágil que o atacante: sai antes do golpe");
    }

    [UnityTest]
    public IEnumerator Dodge_DamageFirst_ThenStepsTwiceAsFast()
    {
        var foe = _b.Add("Ágil", Team.Enemy, new Vector2Int(10, 10), "IronSword", 1, agi: 10);
        var atk = _b.Add("Atacante", Team.Player, new Vector2Int(10, 4), "IronSword", 0);
        yield return null;
        var start = foe.anchor; var startPos = foe.transform.position;
        var cells = new System.Collections.Generic.List<Vector2Int>();
        for (int x = 9; x <= 13; x++) for (int y = 9; y <= 13; y++) cells.Add(new Vector2Int(x, y));
        yield return _b.Round.StartCoroutine((IEnumerator)_b.Call("DodgeMove", foe, cells, atk));
        Assert.AreNotEqual(start, foe.anchor, "a esquiva já vale para o dano");
        Assert.AreEqual(startPos, foe.transform.position, "mas o corpo ainda não andou");
        float t0 = Time.time;
        yield return _b.Round.StartCoroutine((IEnumerator)_b.Call("PlayPendingDodges"));
        var T = Tuning.Get();
        float normal = Mathf.Max(T.moveDurationMin, T.moveDurationBase / Mathf.Max(1f, foe.stats.AGI));
        Assert.LessOrEqual(Time.time - t0, normal / 2f + 0.1f, "passo 2× mais rápido");
        Assert.Less(Vector3.Distance(_b.Grid.AnchorToWorldCenter(foe.anchor, foe.stats.Footprint), foe.transform.position), 0.05f);
    }

    [UnityTest]
    public IEnumerator ActionCrossingTheRound_StillLetsTheUnitPlan()
    {
        var u = _b.Add("Herói", Team.Player, new Vector2Int(4, 4), "IronSword", 0);
        _b.Add("Fera longe", Team.Enemy, new Vector2Int(25, 25), "Claws", 1);   // só um lado vivo encerra o round no 1º tick
        int max = Tuning.Get().maxQueueTicks;
        u.queue.Add(new QueuedAction { Type = ActionType.Wait, Duration = max + 1 });   // atravessa 1 tick do round seguinte
        yield return _b.Step();
        Battlefield.Begin(u);
        Assert.IsTrue(u.CanPlanThisRound, $"ainda planeja no round seguinte (carried {u.carriedTicks}, fila {u.queue.Count}, resta {u.QueueTicksRemaining}, max {max})");
        // 2026-11-30: a ação carregada vira parte do plano (editável): ocupa o tick que sobra dela.
        Assert.AreEqual(max - 1, u.remainingAP);
        var dest = u.anchor + new Vector2Int(0, 2);
        Battlefield.Move(u, dest);
        yield return _b.Step();
        Assert.AreEqual(dest, u.anchor, "a andada planejada depois da ação antiga aconteceu");
    }

    /// <summary>2026-12-02 (feedback #77: "eu já tinha me distanciado e mesmo assim ele me atacou"): quem começa a
    /// andar no alcance leva o golpe com o corpo AINDA na célula de partida; o acerto empurra a andada 1 tick.</summary>
    [UnityTest]
    public IEnumerator WalkingInReach_StrikeLandsBeforeTheBodyLeaves_AndDelaysTheWalk()
    {
        var hero = _b.Add("Herói", Team.Player, new Vector2Int(4, 4), "IronSword", 0, agi: 0);
        var beast = _b.Add("Fera", Team.Enemy, new Vector2Int(4 + hero.stats.Footprint, 4), "Claws", 1);
        beast.stats.DEX = 100;   // acerta sempre (o teste é da ordem, não da sorte)
        yield return null;
        // O Battlefield simula rede sem sincronização, e aí ninguém reage: este teste roda no solo (a fera é IA).
        // Sem Stamina o herói não abre a janela de Bloquear, que no solo esperaria o jogador.
        RuntimeMultiplayerSession.IsMultiplayer = false;
        hero.currentStamina = 0;
        var start = hero.anchor;
        var dest = start + new Vector2Int(0, 6);
        Battlefield.Begin(hero); Battlefield.Begin(beast);
        Battlefield.Move(hero, dest);

        int hp = hero.currentHP;
        Vector2Int? cellAtHit = null; Vector3 bodyAtHit = default;
        IEnumerator Watch()
        {
            while (cellAtHit == null && hero != null) { if (hero.currentHP < hp) { cellAtHit = hero.anchor; bodyAtHit = hero.transform.position; } yield return null; }
        }
        _b.Round.StartCoroutine(Watch());
        yield return _b.Step();

        Assert.IsTrue(cellAtHit.HasValue, "a fera golpeou quem começou a andar no alcance dela");
        Assert.AreEqual(start, cellAtHit.Value, "o golpe sai antes de a regra mover a unidade");
        var startWorld = _b.Grid.AnchorToWorldCenter(start, hero.stats.Footprint);
        Assert.Less(new Vector2(bodyAtHit.x - startWorld.x, bodyAtHit.z - startWorld.z).magnitude, 0.05f, "e antes de o corpo sair do lugar na tela");
        // A andada sai no tick seguinte. (No fim do round o mapa pode expandir e deslocar o x; o y não muda.)
        Assert.AreEqual(dest.y, hero.anchor.y, "a andada acontece depois (1 tick atrasada)");
    }

    /// <summary>2026-12-01 (Marcus): o golpe de oportunidade não gasta a Fúria e o Bloquear que segura tudo zera o dano.</summary>
    [UnityTest]
    public IEnumerator OpportunityStrike_KeepsFury_AndFullBlockIsZero()
    {
        var archer = _b.Add("Arqueiro", Team.Player, new Vector2Int(4, 4), "LongBow", 0);
        var beast = _b.Add("Fera", Team.Enemy, new Vector2Int(4 + archer.stats.Footprint, 4), "Claws", 1);
        yield return null;
        beast.furyReady = 1f;
        for (int i = 0; i < 8; i++)
        {
            int hp = archer.currentHP;
            archer.blockFlat = 999;
            AttackResolver.ResolveOpportunityStrike(beast, archer, _b.Units);
            Assert.AreEqual(hp, archer.currentHP, "bloqueio que segura tudo: 0 de dano (sem o dano mínimo)");
            Assert.IsFalse(AttackResolver.Last.AnyHit, "sem dano não conta como acerto (não atrasa o tiro)");
        }
        Assert.AreEqual(1f, beast.furyReady, "a Fúria fica para o ataque planejado");
    }

    /// <summary>2026-12-01 (feedback #71): a Explosão (área pequena) contra um corpo grande dava ~1/16 do dano;
    /// com a área toda dentro do corpo agora dá o dano cheio, e pegar só a ponta dá menos.</summary>
    [UnityTest]
    public IEnumerator AreaSpell_FullDamage_WhenWholeBlastLandsInsideALargeBody()
    {
        var mage = _b.Add("Maga", Team.Player, new Vector2Int(2, 2), "WoodenStaff", 0, intel: 10);
        var beast = _b.Add("Fera Grande", Team.Enemy, new Vector2Int(14, 10), "Claws", 1);
        beast.stats.Footprint = 12; beast.currentHP = 1000;
        yield return null;
        var s = SpellCatalog.Get("Explosion");
        int amount = SpellResolver.AmountFor(mage, new PlannedSpell { SpellId = "Explosion" });
        int radius = SpellResolver.AreaRadius(s);
        // centro no meio do corpo: a área inteira cai dentro dele
        var mid = beast.anchor + new Vector2Int(6, 6);
        Assert.AreEqual((2 * radius + 1) * (2 * radius + 1), SpellResolver.TilesInArea(beast, mid, radius), "a área cabe toda no corpo");
        mage.TeleportTo(new Vector2Int(8, 8));
        mage.plannedSpells.Clear();
        int hp0 = beast.currentHP;
        var log = SpellResolver.Resolve(mage, new PlannedSpell { SpellId = "Explosion", TargetTile = mid - new Vector2Int(mage.stats.Footprint / 2, mage.stats.Footprint / 2) }, _b.Units, _b.Grid, new SpellField());
        int dealt = hp0 - beast.currentHP;
        Assert.GreaterOrEqual(dealt, Mathf.Max(1, amount - beast.stats.MagicDefense), "área toda dentro do corpo grande = dano cheio (menos a defesa mágica)");
    }

    /// <summary>2026-12-01 (log do feedback #71): o Salto planejado de um ponto, depois de a unidade ser empurrada/esquivar,
    /// não falha mais por "longe demais": pula o mais perto do destino que o alcance permite.</summary>
    [UnityTest]
    public IEnumerator Leap_AfterBeingMoved_JumpsAsFarAsItCanInsteadOfFailing()
    {
        var beast = _b.Add("Fera", Team.Enemy, new Vector2Int(2, 2), "Claws", 1);
        yield return null;
        var leap = SpellCatalog.Get("Leap");
        int reach = SpellResolver.Reach(beast, leap);
        var far = new Vector2Int(2 + reach + beast.stats.Footprint + 8, 2);   // destino além do alcance de onde ela está
        var start = beast.anchor;
        var log = SpellResolver.Resolve(beast, new PlannedSpell { SpellId = "Leap", TargetTile = far }, _b.Units, _b.Grid, new SpellField());
        Assert.AreNotEqual(start, beast.anchor, "saltou em vez de falhar: " + string.Join(" | ", log));
        Assert.LessOrEqual(GridManager.FootprintGap(start, beast.stats.Footprint, beast.anchor, beast.stats.Footprint), reach, "dentro do alcance");
        Assert.Less(GridManager.FootprintGap(beast.anchor, beast.stats.Footprint, far, beast.stats.Footprint),
                    GridManager.FootprintGap(start, beast.stats.Footprint, far, beast.stats.Footprint), "chegou mais perto do destino");
    }

    /// <summary>2026-12-01 (Marcus, feedback #71): a fera só planeja Salto quando ele poupa 2+ ticks de andada.
    /// No jogo o alcance do Salto é igual ao da andada (1 tick cada), então em terreno aberto ele nunca poupa:
    /// a fera anda, perto ou longe.</summary>
    [UnityTest]
    public IEnumerator Beast_DoesNotLeap_WhenLeapSavesLessThanTwoTicks()
    {
        Battlefield.Clean(); _b = new Battlefield(); yield return _b.Build(90);   // distâncias de verdade (as feras do jogo partem a 40+ tiles)
        var hero = _b.Add("Herói", Team.Player, new Vector2Int(2, 2), "IronSword", 0);
        var beast = _b.Add("Fera", Team.Enemy, new Vector2Int(2, 2 + 60), "Claws", 1);
        yield return null;
        var lp = SpellCatalog.Get("Leap");
        Assert.AreEqual(beast.EffectiveMoveStep, SpellResolver.Reach(beast, lp), "premissa: o Salto alcança o mesmo que uma andada");
        Battlefield.Begin(beast);
        IntentBuilder.BeastCharge(beast, hero, _b.Units, _b.Grid, false, false);
        Assert.IsFalse(beast.plannedSpells.Exists(sp => sp.SpellId == "Leap"), "longe, em terreno aberto: Salto não poupa ticks, então anda");
        Assert.Greater(beast.plannedMoveCount, 0, "e anda em direção ao alvo");
    }

    /// <summary>2026-12-01: a auditoria 3D (VisualAudit) acusa quando o corpo está longe de onde a regra diz e a unidade
    /// não está animando — o tipo de erro do "a fera teleporta" (feedback #71).</summary>
    [UnityTest]
    public IEnumerator VisualAudit_FlagsABodyThatIsNotWhereTheRuleSays()
    {
        var u = _b.Add("Fera", Team.Enemy, new Vector2Int(4, 4), "Claws", 1);
        yield return null; yield return null;
        VisualAudit.Reset();
        Assert.IsFalse(VisualAudit.UnitLine("tick 1", u, _b.Grid).Contains("DESALINHADO"), "no lugar: sem alarme");
        var real = u.transform.position;
        u.transform.position = real + new Vector3(15f, 0f, 0f);   // o corpo "ficou para trás" 15 unidades, como no bug
        yield return null;
        var line = VisualAudit.UnitLine("tick 2", u, _b.Grid);
        Assert.IsTrue(line.Contains("DESALINHADO"), "longe e parado: acusa — " + line);
        Assert.AreEqual(1, VisualAudit.DesyncCount);
    }
}
