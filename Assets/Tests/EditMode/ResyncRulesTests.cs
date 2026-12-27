// ResyncRulesTests.cs — as decisões da ressincronia sem rede (2026-12-27): quando o anfitrião responde, por quem ele espera, o que faz quem recebe, e os avisos.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PangeaSkirmish;

public class ResyncRulesTests
{
    private const HostStage Round = HostStage.Round, Planning = HostStage.Planning, Between = HostStage.BetweenLayers, Over = HostStage.Over;
    private static HashSet<ulong> Ids(params ulong[] ids) => new HashSet<ulong>(ids);

    // ------------------------------------------------------------------ balcão do anfitrião

    [Test]
    public void Desk_AnswersNow_OnlyWhenTheStateIsGood()
    {
        var d = new ResyncDesk();
        Assert.AreEqual(ResyncDesk.Answer.Now, d.Ask(1, SyncReason.Asked, Planning, 0f)); Assert.AreEqual(0, d.Waiting.Count);
        Assert.AreEqual(ResyncDesk.Answer.Later, d.Ask(2, SyncReason.Asked, Round, 0f)); CollectionAssert.AreEqual(new ulong[] { 2 }, d.Waiting);
        Assert.IsEmpty(d.TakeWaiting(Round, null), "no meio do round ninguém recebe"); Assert.AreEqual(1, d.Waiting.Count);
        CollectionAssert.AreEqual(new[] { (2ul, SyncReason.Asked) }, d.TakeWaiting(Planning, null)); Assert.IsEmpty(d.TakeWaiting(Planning, null), "uma vez só"); Assert.AreEqual(0, d.Waiting.Count);
        Assert.AreEqual(ResyncDesk.Answer.Now, d.Ask(3, SyncReason.Asked, Over, 0f), "no fim da luta o estado também está pronto"); Assert.AreEqual(ResyncDesk.Answer.Now, d.Ask(4, SyncReason.HostAll, Between, 0f));
        Assert.AreEqual(ResyncDesk.Answer.Now, d.Ask(5, SyncReason.Rejoin, Between, 0f), "a votação da descida espera o voto de quem voltou de uma queda");
    }

    [Test]
    public void Desk_CannotBeFlooded_ButARejoinAlwaysPasses()
    {
        var d = new ResyncDesk(); int served = 0;
        for (float t = 0f; t < 20f; t += 0.1f) if (d.Ask(1, SyncReason.Asked, Planning, t) == ResyncDesk.Answer.Now) served++;
        Assert.AreEqual(5, served, "um a cada 4 s"); Assert.Less(ResyncDesk.Gap, ResyncAsk.Gap, "o botão nunca esbarra no limite do anfitrião");
        Assert.AreEqual(ResyncDesk.Answer.Now, d.Ask(2, SyncReason.Asked, Planning, 20f), "o limite é de cada um"); Assert.AreEqual(ResyncDesk.Answer.Now, d.Ask(1, SyncReason.Rejoin, Planning, 20f));
    }

    [Test]
    public void Desk_AlwaysAnswersWhoIsWaiting_AndTheHostButtonIsNotHisTurn()
    {
        var d = new ResyncDesk(); Assert.AreEqual(ResyncDesk.Answer.Later, d.Ask(1, SyncReason.HostAll, Round, 0f)); Assert.AreEqual(ResyncDesk.Answer.Later, d.Ask(1, SyncReason.Asked, Round, 1f), "já está na fila: ele fica sabendo"); Assert.AreEqual(ResyncDesk.Answer.Later, d.Ask(1, SyncReason.Asked, Round, 2f)); Assert.AreEqual(1, d.Waiting.Count);
        d = new ResyncDesk(); Assert.AreEqual(ResyncDesk.Answer.Now, d.Ask(1, SyncReason.HostAll, Planning, 0f)); Assert.AreEqual(ResyncDesk.Answer.Now, d.Ask(1, SyncReason.Asked, Planning, 1f)); Assert.AreEqual(ResyncDesk.Answer.Ignore, d.Ask(1, SyncReason.HostAll, Planning, 2f), "o anfitrião também não inunda");
    }

    [Test]
    public void Desk_ServesInOrder_SkipsWhoLeft_AndRemembersARejoin()
    {
        var d = new ResyncDesk(); foreach (ulong id in new ulong[] { 9, 3, 5 }) d.Ask(id, SyncReason.Asked, Round, 0f);
        d.Ask(7, SyncReason.Rejoin, Round, 0f); d.Ask(7, SyncReason.Asked, Round, 1f); d.Forget(3);
        CollectionAssert.AreEqual(new[] { (7ul, SyncReason.Rejoin), (9ul, SyncReason.Asked) }, d.TakeWaiting(Planning, id => id != 5)); Assert.AreEqual(0, d.Waiting.Count, "quem caiu também sai da espera");
    }

    // ------------------------------------------------------------------ fechar o round

    [Test]
    public void Round_ClosesWithoutWhoCannotReport()
    {
        var alive = Ids(0, 1, 2); var none = new List<ulong>();
        CollectionAssert.AreEquivalent(new ulong[] { 0, 1, 2 }, ResyncRules.Reporters(alive, _ => true, none));
        CollectionAssert.AreEquivalent(new ulong[] { 0, 2 }, ResyncRules.Reporters(alive, id => id != 1, none), "caiu"); CollectionAssert.AreEquivalent(new ulong[] { 0, 1 }, ResyncRules.Reporters(alive, _ => true, Ids(2)), "espera o estado");
        Assert.IsFalse(ResyncRules.CanSettle(false, Ids(1), Ids(1)), "o anfitrião ainda está animando: o estado dele é o de uma ação pela metade");
        Assert.IsFalse(ResyncRules.CanSettle(true, Ids(0, 1), Ids(0))); Assert.IsTrue(ResyncRules.CanSettle(true, Ids(0, 1), Ids(0, 1, 8))); Assert.IsTrue(ResyncRules.CanSettle(true, Ids(), null), "só sobrou quem espera: segue");
    }

    [Test]
    public void Hash_OfWhoAskedDoesNotDisturbTheOthers()
    {
        var h = new Dictionary<ulong, ulong> { [0] = 10, [1] = 10, [2] = 99 };
        Assert.IsFalse(ResyncRules.AllMatch(h, Ids(0, 1, 2))); Assert.IsTrue(ResyncRules.AllMatch(h, Ids(0, 1)), "o 2 vai receber o estado: ninguém mais é corrigido por causa dele"); Assert.IsTrue(ResyncRules.AllMatch(null, Ids()));
    }

    // ------------------------------------------------------------------ quem recebe

    [Test]
    public void Receiver_DecidesByWhereBothAre()
    {
        Assert.AreEqual(ResyncRules.Take.KeepPlan, ResyncRules.Decide(4, Planning, 4, true, false)); Assert.AreEqual(ResyncRules.Take.KeepConfirmed, ResyncRules.Decide(4, Planning, 4, true, true));
        Assert.AreEqual(ResyncRules.Take.EnterPlanning, ResyncRules.Decide(4, Planning, 4, false, false), "animando o round que o anfitrião já resolveu, ou travado nele");
        Assert.AreEqual(ResyncRules.Take.EnterPlanning, ResyncRules.Decide(5, Planning, 3, true, true), "planejava outro round: o plano dele não serve"); Assert.AreEqual(ResyncRules.Take.EnterPlanning, ResyncRules.Decide(5, Planning, 0, false, false), "acabou de entrar");
        Assert.AreEqual(ResyncRules.Take.StateOnly, ResyncRules.Decide(4, Round, 4, false, false)); Assert.AreEqual(ResyncRules.Take.StateOnly, ResyncRules.Decide(4, Over, 4, true, false));
        foreach (HostStage s in System.Enum.GetValues(typeof(HostStage))) Assert.AreEqual(ResyncRules.Take.Drop, ResyncRules.Decide(3, s, 4, false, false), "estado velho não volta ninguém no tempo");
    }

    [Test]
    public void TimeLeft_IsWhatRemainsToTheHost()
    {
        Assert.AreEqual(45f, ResyncRules.TimeLeft(60f, 15f, 3f)); Assert.AreEqual(3f, ResyncRules.TimeLeft(60f, 70f, 3f)); Assert.AreEqual(60f, ResyncRules.TimeLeft(60f, -1f, 3f)); Assert.AreEqual(2f, ResyncRules.TimeLeft(2f, 9f, 3f));
    }

    // ------------------------------------------------------------------ o pedido desta máquina

    [Test]
    public void Ask_AnsweredAtOnce()
    {
        var a = new ResyncAsk(); Assert.IsTrue(a.TryAsk(0f, out string note)); Assert.AreEqual(ResyncAsk.Asking, note); Assert.IsFalse(a.TryAsk(0.2f, out note)); Assert.AreEqual(ResyncAsk.Asking, note); Assert.IsNull(a.Tick(1f));
        Assert.AreEqual("Ressincronizado: 3 diferenças corrigidas", a.OnApplied(SyncReason.Asked, 3, 0)); Assert.AreEqual(ResyncAsk.State.Idle, a.Now); Assert.IsNull(a.Tick(100f), "respondido: não reclama depois");
        Assert.IsFalse(a.TryAsk(3f, out note)); StringAssert.Contains("Espere 3 s", note); Assert.IsTrue(a.TryAsk(6f, out _));
        Assert.AreEqual("Você já estava igual ao anfitrião", a.OnApplied(SyncReason.Asked, 0, 0)); StringAssert.Contains("1 diferença corrigida", a.OnApplied(SyncReason.HostAll, 1, 0)); StringAssert.Contains("Uma ação do seu plano", a.OnApplied(SyncReason.Asked, 1, 1)); StringAssert.Contains("2 ações do seu plano", a.OnApplied(SyncReason.Asked, 1, 2));
    }

    [Test]
    public void Ask_InTheMiddleOfARound_WaitsForTheEndOfIt()
    {
        var a = new ResyncAsk(); a.TryAsk(0f, out _); Assert.AreEqual(ResyncAsk.AfterRound, a.OnLater(0.1f)); StringAssert.Contains("assim que este round acabar", ResyncAsk.AfterRound);
        Assert.IsNull(a.Tick(60f), "um round longo não é falta de resposta"); Assert.IsFalse(a.TryAsk(60f, out string note), "não pede de novo"); Assert.AreEqual(ResyncAsk.AfterRound, note);
        Assert.IsNull(a.OnApplied(SyncReason.Mismatch, 4, 0), "a correção automática não é a resposta"); Assert.AreEqual(ResyncAsk.State.Queued, a.Now); Assert.IsNotNull(a.OnApplied(SyncReason.Asked, 0, 0)); Assert.IsNull(a.Tick(999f));
    }

    [Test]
    public void Ask_WithoutAnswer_GivesUpOnce_AndALateStateStillCounts()
    {
        var a = new ResyncAsk(); a.TryAsk(0f, out _); Assert.IsNull(a.Tick(5.9f)); Assert.AreEqual("O anfitrião não respondeu", a.Tick(6f)); Assert.IsNull(a.Tick(6.1f)); Assert.IsNull(a.OnLater(7f), "resposta de um pedido que já desistiu"); Assert.IsNull(a.Tick(500f));
        Assert.IsNotNull(a.OnApplied(SyncReason.Asked, 2, 0)); Assert.IsNull(a.OnApplied(SyncReason.Mismatch, 2, 0)); Assert.IsNull(a.OnApplied(SyncReason.Rejoin, 2, 0), "quem voltou de uma queda não apertou nada");
    }

    // ------------------------------------------------------------------ os dois lados juntos

    /// <summary>Anfitrião e clientes de mentira, passo a passo: nunca um round fecha sem o anfitrião, ninguém espera para sempre, e quem pediu recebe uma vez só.</summary>
    [Test]
    public void ManyRounds_WithStuckClients_NeverHang()
    {
        for (int seed = 0; seed < 300; seed++)
        {
            var r = new System.Random(seed); var desk = new ResyncDesk(); var clients = new ulong[] { 1, 2, 3 }; var gone = new HashSet<ulong>(); float now = 0f; var got = new Dictionary<ulong, int>();
            for (int round = 1; round <= 12; round++)
            {
                var asked = new HashSet<ulong>(); var reported = new HashSet<ulong>(); bool hostDone = false, closed = false; int answered = 0;
                var stuck = Ids(clients.Where(_ => r.Next(6) == 0).ToArray());
                for (int step = 0; step < 60 && !closed; step++)
                {
                    now += 0.5f; ulong c = clients[r.Next(3)];
                    if (!hostDone && step > 5 && r.Next(4) == 0) { hostDone = true; reported.Add(0); }
                    if (!stuck.Contains(c) && !gone.Contains(c) && step > 4) reported.Add(c);
                    bool press = stuck.Contains(c) ? step > 15 : r.Next(20) == 0;   // quem trava aperta o botão mais cedo ou mais tarde
                    if (press && !gone.Contains(c) && desk.Ask(c, SyncReason.Asked, Round, now) == ResyncDesk.Answer.Later) asked.Add(c);
                    if (r.Next(150) == 0) { gone.Add(c); desk.Forget(c); }
                    var expected = ResyncRules.Reporters(new ulong[] { 0, 1, 2, 3 }, id => !gone.Contains(id), desk.Waiting); closed = ResyncRules.CanSettle(hostDone, expected, reported);
                    if (closed) Assert.IsTrue(hostDone);
                }
                Assert.IsTrue(closed, $"sorteio {seed}, round {round}: o anfitrião ficou esperando");
                foreach (var (id, _) in desk.TakeWaiting(Planning, id => !gone.Contains(id))) { answered++; Assert.IsTrue(asked.Contains(id)); got[id] = got.TryGetValue(id, out int n) ? n + 1 : 1; }
                Assert.AreEqual(asked.Count(id => !gone.Contains(id)), answered, "todo pedido é respondido, uma vez"); Assert.AreEqual(0, desk.Waiting.Count);
            }
        }
    }
}
