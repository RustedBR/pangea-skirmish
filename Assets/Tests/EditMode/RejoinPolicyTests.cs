using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;

/// <summary>Regras de reentrada na sala e contagem da votação (2026-12-05).</summary>
public class RejoinPolicyTests
{
    private static readonly Dictionary<string, long> Dropped = new Dictionary<string, long> { { "k1", 1000 } };

    [Test] public void Decide_KnownKeyWithinGrace_Reassumes() =>
        Assert.AreEqual(RejoinDecision.Reassume, RejoinPolicy.Decide("k1", true, Dropped, 999));

    [Test] public void Decide_KnownKeyAfterGrace_BecomesSpectatorInBattle() =>
        Assert.AreEqual(RejoinDecision.Espectador, RejoinPolicy.Decide("k1", true, Dropped, 1001));

    [Test] public void Decide_UnknownKeyInBattle_IsSpectator() =>
        Assert.AreEqual(RejoinDecision.Espectador, RejoinPolicy.Decide("zz", true, Dropped, 10));

    [Test] public void Decide_UnknownKeyInLobby_IsNewPlayer() =>
        Assert.AreEqual(RejoinDecision.NovoJogador, RejoinPolicy.Decide("zz", false, Dropped, 10));

    [Test] public void Resume_OnlyForClientsSeenWithinGrace()
    {
        Assert.IsTrue(RejoinPolicy.CanOfferResume(true, false, 1000, 1000 + 299));
        Assert.IsTrue(RejoinPolicy.CanOfferResume(true, false, 1000, 1000 + 300));
        Assert.IsFalse(RejoinPolicy.CanOfferResume(true, false, 1000, 1000 + 301), "passou dos 5 minutos");
        Assert.IsFalse(RejoinPolicy.CanOfferResume(true, true, 1000, 1100), "host não retoma: a partida acaba com ele");
        Assert.IsFalse(RejoinPolicy.CanOfferResume(false, false, 1000, 1100), "sem sessão guardada");
        Assert.IsFalse(RejoinPolicy.CanOfferResume(true, false, 0, 1100), "nunca visto vivo");
    }

    [Test] public void SecondsLeft_NeverNegative()
    {
        Assert.AreEqual(5, RejoinPolicy.SecondsLeft(105, 100));
        Assert.AreEqual(0, RejoinPolicy.SecondsLeft(100, 105));
    }

    [Test] public void Tally_Majority_DecidesEarly()
    {
        Assert.AreEqual(DropVoteResult.IA, RejoinPolicy.Tally(2, 0, 3, false));
        Assert.AreEqual(DropVoteResult.Esperar, RejoinPolicy.Tally(0, 2, 3, false));
    }

    [Test] public void Tally_Pending_UntilEveryoneVotedOrTimeout() =>
        Assert.AreEqual(DropVoteResult.Pendente, RejoinPolicy.Tally(1, 0, 4, false));

    [Test] public void Tally_TieOrNoVotes_AtTimeout_Waits()
    {
        Assert.AreEqual(DropVoteResult.Esperar, RejoinPolicy.Tally(1, 1, 2, true));
        Assert.AreEqual(DropVoteResult.Esperar, RejoinPolicy.Tally(0, 0, 3, true));
    }

    [Test] public void Tally_SingleVoter_DecidesAlone()
    {
        Assert.AreEqual(DropVoteResult.IA, RejoinPolicy.Tally(1, 0, 1, false));
        Assert.AreEqual(DropVoteResult.Esperar, RejoinPolicy.Tally(0, 0, 0, false));
    }
}

/// <summary>Estado da sala publicado no Lobby (2026-12-05).</summary>
public class LobbyMatchStateTests
{
    [Test] public void Open_RoundTrips_AndStripsSeparators()
    {
        var s = LobbyMatchState.SerializeOpen(new[] { new OpenSlotInfo { Name = "Ana;|B", ExpireAtUnix = 1500 }, new OpenSlotInfo { Name = "Zé", ExpireAtUnix = 1600 } });
        var back = LobbyMatchState.ParseOpen(s);
        Assert.AreEqual(2, back.Count);
        Assert.AreEqual("Ana  B", back[0].Name);
        Assert.AreEqual(1600, back[1].ExpireAtUnix);
    }

    [Test] public void Open_StaysUnderUgsLimit()
    {
        var many = new System.Collections.Generic.List<OpenSlotInfo>();
        for (int i = 0; i < 40; i++) many.Add(new OpenSlotInfo { Name = "Jogador muito comprido " + i, ExpireAtUnix = 1700000000 + i });
        Assert.LessOrEqual(LobbyMatchState.SerializeOpen(many).Length, 500);
    }

    [Test] public void Parse_IgnoresGarbage() => Assert.AreEqual(0, LobbyMatchState.ParseOpen("lixo;sem|numero;|5").Count);

    [Test] public void Badge_OnlyInMatch()
    {
        Assert.AreEqual("", LobbyMatchState.BadgeText(false, 2, 5));
        Assert.AreEqual("Em partida · Camada 2 · Round 5", LobbyMatchState.BadgeText(true, 2, 5));
    }

    [Test] public void OpenText_ShowsCountdown_AndDropsExpired() =>
        Assert.AreEqual("Ana 4:32", LobbyMatchState.OpenSlotsText(new[] { new OpenSlotInfo { Name = "Ana", ExpireAtUnix = 1272 }, new OpenSlotInfo { Name = "Velho", ExpireAtUnix = 900 } }, 1000));

    [Test] public void Debounce_AllowsFirstThenWaits()
    {
        Assert.IsTrue(LobbyMatchState.CanSendNow(-1, 0, 5));
        Assert.IsFalse(LobbyMatchState.CanSendNow(10, 12, 5));
        Assert.IsTrue(LobbyMatchState.CanSendNow(10, 15, 5));
    }
}
