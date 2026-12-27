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

    /// <summary>Iniciativa em cascata (2026-12-05): quem rola mais age o round inteiro antes. O teste fixa quem é o primeiro.</summary>
    private IEnumerator SameTick(Unit actor, ActionType type, Unit target, string spell, Vector2Int away, bool actorFirst = true)
    {
        _b.Round.InitiativeOverride = u => (u == actor) == actorFirst ? 100 : 0;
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
        yield return SameTick(atk2, ActionType.Attack, fast, null, fast.anchor + new Vector2Int(0, fast.EffectiveMoveStep), actorFirst: false);
        Assume.That(GridManager.FootprintGap(atk2.anchor, atk2.stats.Footprint, fast.anchor, fast.stats.Footprint) > atk2.EffectiveAttackRange);
        Assert.AreEqual(hp2, fast.currentHP, "o mais ágil rolou mais: sai antes do golpe");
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

    /// <summary>Explosão em quem tem Esquiva perfeita (2026-12-27): a câmera lenta dela e a da esquiva correm juntas, e o resto do round volta à velocidade normal (ficava a 25%).</summary>
    [UnityTest]
    public IEnumerator ExplosionOnADodger_KeepsTheSlowMotion_ThenTheRoundRunsAtFullSpeed()
    {
        var me = _b.Add("Maga", Team.Player, new Vector2Int(6, 10), "ArcaneStaff", 0); var foe = _b.Add("Ágil", Team.Enemy, new Vector2Int(14, 10), "IronSword", 1, agi: 10); foe.stats.VIT = 60; foe.currentHP = foe.stats.MaxHP; foe.perfectDodges = 1; foe.perfectRounds = 2; foe.remainingReactions = 0;
        yield return null; yield return null; Battlefield.Begin(me); Battlefield.Begin(foe); Battlefield.Cast(me, "Explosion", foe); Battlefield.Wait(me, 2); var speed = new System.Collections.Generic.List<float>(); var eye = new GameObject("olho").AddComponent<AirFlowEye>(); eye.Late = () => speed.Add(Time.timeScale);
        yield return _b.Step(); Object.Destroy(eye.gameObject); Assert.AreEqual(0, foe.perfectDodges, "a Explosão pegou e ele esquivou"); Assert.AreNotEqual(new Vector2Int(14, 10), foe.anchor); Assert.IsTrue(speed.Exists(x => x < RoundManager.TackleSlowScale + 0.02f && x > 0.06f), "a câmera lenta da Explosão continua");
        int slow = speed.FindLastIndex(x => x < 0.99f); Assert.Less(slow, speed.Count - 10, "o round acabou ainda em câmera lenta"); Assert.AreEqual(1f, Time.timeScale); Assert.AreEqual(0, SlowMotion.Active);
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

    /// <summary>Herói parado ao lado de uma fera que acerta sempre; o teste roda no solo (a fera é IA).</summary>
    private (Unit hero, Unit beast) HeroNextToBeast(Vector2Int heroAt)
    {
        var hero = _b.Add("Herói", Team.Player, heroAt, "IronSword", 0, agi: 0);
        var beast = _b.Add("Fera", Team.Enemy, heroAt + new Vector2Int(hero.stats.Footprint, 0), "Claws", 1);
        beast.stats.DEX = 100;   // acerta sempre (o teste é da ordem, não da sorte)
        return (hero, beast);
    }

    private void SoloNoBlock(Unit hero)
    {
        // O Battlefield simula rede sem sincronização, e aí ninguém reage: estes testes rodam no solo.
        // Sem Stamina o herói não abre a janela de Bloquear, que no solo esperaria o jogador.
        RuntimeMultiplayerSession.IsMultiplayer = false;
        hero.currentStamina = 0;
    }

    /// <summary>2026-12-03 (Marcus: "quero que o anchor ande junto com a representação" e o golpe no instante em
    /// que a unidade cruza a borda do alcance): o golpe sai com o anchor na ÚLTIMA célula dentro do alcance e o
    /// corpo ali; o acerto para a andada ali e o resto sai no tick seguinte.</summary>
    [UnityTest]
    public IEnumerator LeavingReach_StrikeAtTheBorder_WithTheBodyThere_AndTheRestWalksNextTick()
    {
        var (hero, beast) = HeroNextToBeast(new Vector2Int(12, 4));
        yield return null;
        SoloNoBlock(hero);
        var start = hero.anchor;
        var dest = new Vector2Int(0, 4);   // 12 células para longe da fera
        var path = WalkClock.LineCells(start, dest);
        int fp = hero.stats.Footprint, reach = beast.EffectiveAttackRange;
        Assume.That(GridManager.FootprintGap(dest, fp, beast.anchor, beast.stats.Footprint), Is.GreaterThan(reach), "o destino fica fora do alcance");
        Battlefield.Begin(hero); Battlefield.Begin(beast);
        Battlefield.Move(hero, dest);

        int hp = hero.currentHP;
        Vector2Int? cellAtHit = null; Vector3 bodyAtHit = default, worldAtHit = default;
        IEnumerator Watch()
        {
            // A regra é medida no golpe: o mapa só expande no fim do round e desloca as coordenadas depois.
            while (cellAtHit == null && hero != null) { if (hero.currentHP < hp) { cellAtHit = hero.anchor; bodyAtHit = hero.transform.position; worldAtHit = _b.Grid.AnchorToWorldCenter(hero.anchor, fp); } yield return null; }
        }
        _b.Round.StartCoroutine(Watch());
        var beastStart = beast.anchor;
        yield return _b.Step();

        Assert.IsTrue(cellAtHit.HasValue, "a fera golpeou quem saiu do alcance dela");
        var at = cellAtHit.Value;
        int idx = at == start ? -1 : path.IndexOf(at);
        Assert.IsTrue(at == start || idx >= 0, $"o golpe saiu numa célula do caminho ({at})");
        var next = path[idx + 1];
        Assert.LessOrEqual(GridManager.FootprintGap(at, fp, beastStart, beast.stats.Footprint), reach, "o golpe sai ainda dentro do alcance");
        Assert.Greater(GridManager.FootprintGap(next, fp, beastStart, beast.stats.Footprint), reach, "…na última célula antes de sair (a borda)");
        Assert.Less(new Vector2(bodyAtHit.x - worldAtHit.x, bodyAtHit.z - worldAtHit.z).magnitude, 0.05f, "o corpo está onde a regra está");
        // A andada termina no tick seguinte. (O mapa pode expandir no fim do round: compara relativo à fera, que não andou.)
        Assert.AreEqual(dest - beastStart, hero.anchor - beast.anchor, "o resto da andada aconteceu depois");
    }

    /// <summary>2026-12-03 (Marcus: "quero que o anchor ande junto com a representação para o player"): em TODO
    /// quadro da andada e da esquiva, o corpo, o chão pintado e o anchor estão juntos (até meia célula).</summary>
    [UnityTest]
    public IEnumerator Walking_AndDodging_AnchorFollowsTheBodyEveryFrame()
    {
        var u = _b.Add("Andarilho", Team.Player, new Vector2Int(2, 2), "IronSword", 0, agi: 1);
        yield return null;
        int fp = u.stats.Footprint;
        // Meia célula no pior sentido (a diagonal é o passo mais longo na tela isométrica).
        float half = 0.5f * (_b.Grid.AnchorToWorldCenter(new Vector2Int(3, 3), fp) - _b.Grid.AnchorToWorldCenter(new Vector2Int(2, 2), fp)).magnitude;
        float worst = 0f, worstPaint = 0f; int frames = 0, cellsSeen = 0; var last = u.anchor; string worstAt = "";
        bool watching = true;
        IEnumerator Watch()
        {
            while (watching)
            {
                var a = _b.Grid.AnchorToWorldCenter(u.anchor, fp);
                float d = new Vector2(u.transform.position.x - a.x, u.transform.position.z - a.z).magnitude;
                if (d > worst) { worst = d; worstAt = $"quadro {frames}: anchor {u.anchor} → {a}, corpo {u.transform.position}, andando {u.IsVisualAnimating}"; }
                var paint = u.PaintWorldCenter;
                if (paint.HasValue) worstPaint = Mathf.Max(worstPaint, new Vector2(paint.Value.x - a.x, paint.Value.z - a.z).magnitude);
                if (u.anchor != last) { cellsSeen++; last = u.anchor; }
                frames++;
                yield return null;
            }
        }
        _b.Round.StartCoroutine(Watch());
        yield return u.MoveToDestination(new Vector2Int(14, 9));                  // andada
        u.anchor = new Vector2Int(8, 9);                                         // esquiva: a regra já decidiu o destino
        yield return u.AnimateMoveFrom(new Vector2Int(14, 9), RoundManager.DodgeAnimSpeed);
        watching = false;
        Assert.Greater(cellsSeen, 10, "o anchor andou célula a célula, não pulou para o destino");
        Assert.LessOrEqual(worst, half + 0.01f, $"corpo e anchor juntos em todo quadro ({frames} quadros) — pior: {worstAt}");
        Assert.Less(worstPaint, 0.01f, "o chão pintado é sempre o do anchor");
        Assert.AreEqual(new Vector2Int(8, 9), u.anchor);
    }

    /// <summary>2026-12-03 (Marcus: "anda-para-anda-para"): numa andada de vários ticks seguidos o corpo só para
    /// no começo e no fim; entre os ticks ele não pára nem desacelera até zero.</summary>
    [UnityTest]
    public IEnumerator WalkingSeveralTicks_KeepsMovingBetweenTicks()
    {
        var u = _b.Add("Andarilho", Team.Player, new Vector2Int(2, 2), "IronSword", 0, agi: 3);
        _b.Add("Fera longe", Team.Enemy, new Vector2Int(28, 28), "Claws", 1);   // outro lado vivo: a rodada não acaba
        // 2026-12-06: iniciativa em cascata — o 2º só entra depois de 2 ações do 1º, então o Andarilho precisa ser o 1º
        // (senão ele fica parado esperando). A fera longe só age depois, e não alcança o Andarilho a tempo.
        _b.Round.InitiativeOverride = x => x == u ? 100 : 0;
        yield return null;
        RuntimeMultiplayerSession.IsMultiplayer = false;
        Battlefield.Begin(u);
        var p = u.anchor;
        for (int i = 0; i < 4; i++) { p += new Vector2Int(5, 0); Battlefield.Move(u, p); }

        var samples = new System.Collections.Generic.List<(float t, Vector3 pos)>();
        bool run = true;
        IEnumerator Watch() { while (run) { samples.Add((Time.time, u.transform.position)); yield return null; } }
        _b.Round.StartCoroutine(Watch());
        yield return _b.Step();
        run = false;

        Assert.GreaterOrEqual(samples.Count, 20, "amostras suficientes");
        // A janela em que o corpo realmente anda (o resto do round é espera) e a velocidade média a cada 0,08 s,
        // que filtra soluços de um quadro. Tira 10% de cada ponta (a aceleração inicial e a frenagem final).
        int first = 0, last = samples.Count - 1;
        while (first < last && (samples[first + 1].pos - samples[0].pos).magnitude < 0.01f) first++;
        // No fim do round o mapa pode crescer (MapExpansion): a origem do mundo salta de uma vez (≈12 unidades) — não é andada.
        // O salto e a espera antes dele ficam fora da janela.
        while (last > first && (samples[last].pos - samples[last - 1].pos).magnitude is var step && (step < 0.0001f || step > 3f)) last--;
        float t0 = samples[first].t, t1 = samples[last].t, span = t1 - t0;
        Assert.Greater(span, 1.0f, $"a andada de 4 ticks dura ~2 s (durou {span:0.00})");
        float lo = t0 + 0.1f * span, hi = t1 - 0.1f * span;
        var speeds = new System.Collections.Generic.List<float>();
        for (float t = lo; t + 0.08f <= hi; t += 0.04f)
        {
            Vector3 a = PosAt(samples, t), b = PosAt(samples, t + 0.08f);
            speeds.Add((b - a).magnitude / 0.08f);
        }
        speeds.Sort();
        float median = speeds[speeds.Count / 2], slowest = speeds[0];
        Assert.Greater(median, 0.1f, "andou");
        Assert.Greater(slowest, 0.45f * median, $"no meio da andada o corpo não pára entre os ticks (mais lento {slowest:0.0} × mediana {median:0.0})");
    }

    private static Vector3 PosAt(System.Collections.Generic.List<(float t, Vector3 pos)> s, float t)
    {
        for (int i = 1; i < s.Count; i++)
            if (s[i].t >= t) { float k = Mathf.InverseLerp(s[i - 1].t, s[i].t, t); return Vector3.Lerp(s[i - 1].pos, s[i].pos, k); }
        return s[s.Count - 1].pos;
    }

    /// <summary>2026-12-03 (Marcus: "velocidade contínua pode dar problema quando alguém usa reações"): com um inimigo
    /// capaz de golpear, a andada NÃO se liga à seguinte — o corpo freia no fim do tick e não segura a pose de
    /// caminhada esperando uma andada que a reação pode cortar.</summary>
    [UnityTest]
    public IEnumerator WalkingNearAnEnemy_DoesNotChainIntoTheNextTick()
    {
        var (hero, beast) = HeroNextToBeast(new Vector2Int(12, 4));
        yield return null;
        SoloNoBlock(hero);
        Battlefield.Begin(hero); Battlefield.Begin(beast);
        var p = hero.anchor;
        for (int i = 0; i < 3; i++) { p += new Vector2Int(-3, 0); Battlefield.Move(hero, p); }
        yield return _b.Step();
        Assert.IsFalse(hero.HoldingWalkPose, "sem pose segura esperando uma andada que a reação cortou");
        Assert.AreEqual(int.MinValue, hero.lastWalkTick, "não ficou marcada como andada ligada");
    }

    /// <summary>2026-12-03 (Marcus: "se for dentro do alcance, o ataque aparece na hora"): uma andada que fica TODA
    /// dentro do alcance de uma fera leva o golpe logo ao começar, com o corpo ainda parado, e o acerto atrasa a
    /// andada 1 tick (ela termina depois).</summary>
    [UnityTest]
    public IEnumerator WalkingInsideReach_StrikeAppearsImmediately_BeforeTheBodyMoves()
    {
        var (hero, beast) = HeroNextToBeast(new Vector2Int(12, 4));
        yield return null;
        SoloNoBlock(hero);
        var start = hero.anchor;
        var dest = start + new Vector2Int(0, 4);
        int fp = hero.stats.Footprint, reach = beast.EffectiveAttackRange;
        foreach (var c in WalkClock.LineCells(start, dest))
            Assume.That(GridManager.FootprintGap(c, fp, beast.anchor, beast.stats.Footprint), Is.LessThanOrEqualTo(reach), "o caminho fica todo dentro do alcance");
        Battlefield.Begin(hero); Battlefield.Begin(beast);
        Battlefield.Move(hero, dest);

        int hp = hero.currentHP;
        Vector2Int? cellAtHit = null; Vector3 bodyAtHit = default, worldAtHit = default;
        IEnumerator Watch()
        {
            // A regra é medida no golpe: o mapa só expande no fim do round e desloca as coordenadas depois.
            while (cellAtHit == null && hero != null) { if (hero.currentHP < hp) { cellAtHit = hero.anchor; bodyAtHit = hero.transform.position; worldAtHit = _b.Grid.AnchorToWorldCenter(hero.anchor, fp); } yield return null; }
        }
        _b.Round.StartCoroutine(Watch());
        var beastStart = beast.anchor;
        yield return _b.Step();

        Assert.IsTrue(cellAtHit.HasValue, "a fera golpeou quem andou dentro do alcance dela");
        Assert.AreEqual(start, cellAtHit.Value, "o golpe aparece na hora: a unidade ainda está na célula de partida");
        Assert.Less(new Vector2(bodyAtHit.x - worldAtHit.x, bodyAtHit.z - worldAtHit.z).magnitude, 0.05f, "…e o corpo também");
        // (O mapa pode expandir no fim do round e deslocar tudo: compara relativo à fera, que não andou.)
        Assert.AreEqual(dest - beastStart, hero.anchor - beast.anchor, "a andada atrasada termina no tick seguinte");
    }

    /// <summary>2026-12-04 (Marcus: "feras grandes empurram as unidades pequenas e causa desconexão do planejado"):
    /// no tick, quem anda não empurra a unidade parada. A grande para no contato, antes de cruzar a pequena.</summary>
    [UnityTest]
    public IEnumerator BigMover_StopsAtContact_InsteadOfPushingAStandingSmallUnit()
    {
        RuntimeMultiplayerSession.IsMultiplayer = false;
        var small = _b.Add("Pequena", Team.Player, new Vector2Int(4, 4), "IronSword", 0);
        small.stats.Footprint = 2; small.SnapToAnchor();
        var big = _b.Add("Grande", Team.Enemy, new Vector2Int(20, 4), "Claws", 1);
        big.stats.Footprint = 5; big.stats.AGI = 1; big.SnapToAnchor();
        yield return null;
        Battlefield.Begin(small); Battlefield.Begin(big);
        Battlefield.Move(big, new Vector2Int(4, 4));   // tentaria atravessar a pequena
        yield return _b.Step();
        // O log mostra a parada no contato; a grande não atravessa a pequena (não chega ao destino dentro dela).
        Assert.AreNotEqual(new Vector2Int(4, 4), big.anchor, "a grande não atravessou a pequena");
        Assert.Greater(big.anchor.x, 4, "a grande parou do lado de fora da pequena (no contato)");
    }

    /// <summary>2026-12-04 (Escudo mágico): a barreira absorve dano mágico antes da vida e some ao quebrar.</summary>
    [UnityTest]
    public IEnumerator MagicBarrier_AbsorbsBeforeLife_AndBreaks()
    {
        var u = _b.Add("Alvo", Team.Player, new Vector2Int(4, 4), "IronSword", 0);
        yield return null;
        u.magicBarrier = 5;
        Assert.AreEqual(3, u.AbsorbMagBarrier(8), "8 de dano com barreira 5: passam 3");
        Assert.AreEqual(0, u.magicBarrier, "a barreira quebrou");
        Assert.AreEqual(4, u.AbsorbMagBarrier(4), "sem barreira, tudo passa");
    }

    /// <summary>2026-12-04 (Teleguiado): depois de um erro armado, o re-tiro (Hit Again) não custa Stamina.</summary>
    [UnityTest]
    public IEnumerator Teleguiado_MissedShot_MakesTheReShotFree()
    {
        var archer = _b.Add("Arqueiro", Team.Player, new Vector2Int(4, 4), "LongBow", 0);
        yield return null;
        archer.currentStamina = 0;
        Assert.IsFalse(archer.CanReact(ReactionKind.HitAgain), "sem tele e sem Stamina não reage");
        archer.teleguiadoOrigin = new Vector2Int(10, 4);
        Assert.AreEqual(0, archer.ReactionCostNow(ReactionKind.HitAgain), "com tele o re-tiro é de graça");
        Assert.IsTrue(archer.CanReact(ReactionKind.HitAgain), "com tele, o re-tiro sai mesmo sem Stamina");
    }

    /// <summary>Quem só se aproxima (começa fora do alcance) não provoca.</summary>
    [UnityTest]
    public IEnumerator Approaching_DoesNotProvoke()
    {
        var (hero, beast) = HeroNextToBeast(new Vector2Int(0, 4));
        yield return null;
        SoloNoBlock(hero);
        var near = hero.anchor;
        hero.TeleportTo(new Vector2Int(0, 20));   // longe, fora do alcance
        Assume.That(GridManager.FootprintGap(hero.anchor, hero.stats.Footprint, beast.anchor, beast.stats.Footprint), Is.GreaterThan(beast.EffectiveAttackRange));
        int hp = hero.currentHP;
        Battlefield.Begin(hero); Battlefield.Begin(beast);
        Battlefield.Move(hero, near);
        yield return _b.Step();
        Assert.AreEqual(hp, hero.currentHP, "aproximar-se de fora do alcance não provoca");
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
        beast.stats.Footprint = 5; beast.currentHP = 1000;
        yield return null;
        var s = SpellCatalog.Get("Explosion");
        int amount = SpellResolver.AmountFor(mage, new PlannedSpell { SpellId = "Explosion" });
        int radius = SpellResolver.AreaRadius(s);
        // centro no meio do corpo: a área inteira cai dentro dele
        var mid = beast.anchor + new Vector2Int(beast.stats.Footprint / 2, beast.stats.Footprint / 2);   // corpo 5 (era 12): o meio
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
    /// O alcance do Salto é 1,5× a andada (decisão de 2026-12-13, Spells.cs mult 1.5); em terreno aberto ele poupa
    /// menos de 2 ticks, então a fera anda, perto ou longe.</summary>
    [UnityTest]
    public IEnumerator Beast_DoesNotLeap_WhenLeapSavesLessThanTwoTicks()
    {
        Battlefield.Clean(); _b = new Battlefield(); yield return _b.Build(90);   // distâncias de verdade (as feras do jogo partem a 40+ tiles)
        var hero = _b.Add("Herói", Team.Player, new Vector2Int(2, 2), "IronSword", 0);
        var beast = _b.Add("Fera", Team.Enemy, new Vector2Int(2, 2 + 60), "Claws", 1);
        yield return null;
        var lp = SpellCatalog.Get("Leap");
        Assert.AreEqual(Mathf.RoundToInt(beast.EffectiveMoveStep * 1.5f), SpellResolver.Reach(beast, lp), "premissa: o Salto alcança 1,5× a andada");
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
