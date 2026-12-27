using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>
/// IA nova no lockstep (2026-12-06, WP-E): plano da fera calculado no host não é refeito nas máquinas; sem plano do
/// host, o legado roda; Visão arcana no planejamento conta uma fase por ActionRoutine; envelope em pedaços também
/// roda no host; rascunho local só sai quando o plano muda.
/// </summary>
public class AiLockstepTests
{
    private Battlefield _b;

    private IEnumerator Build()
    {
        LogAssert.ignoreFailingMessages = true;
        _b = new Battlefield();
        yield return _b.Build();
    }

    [TearDown]
    public void TearDown()
    {
        Battlefield.Clean();
        RuntimeMultiplayerSession.IsMultiplayer = false;
        DraftStream.SendOverride = null; DraftStream.Clock = null; DraftStream.PlannedRoundOverride = null;
        DraftStream.Reset();
        LockstepBattleSync.RoundChunkThresholdOverride = 0;
    }

    /// <summary>
    /// Herói e fera esperta (tier 1) longe um do outro; a fera anda para longe do herói no plano do host.
    /// Distância (18 células entre âncoras) maior que corpo + alcance da Garra na escala de corpos 2..7: com 10 a
    /// fera já alcançava o herói parada (golpe de 5 tiles) e o legado nunca "investia".
    /// </summary>
    private (Unit hero, Unit beast) HeroAndBeast(int tier)
    {
        var hero = _b.Add("Herói", Team.Player, new Vector2Int(4, 10), "IronSword", 0);
        var beast = _b.Add("Fera", Team.Enemy, new Vector2Int(22, 10), "Claws", 1);
        beast.ownerId = BeastAI.OwnerId;
        beast.aiTier = tier;
        _b.Round.InitiativeOverride = u => u == beast ? 100 : 0;
        return (hero, beast);
    }

    /// <summary>Wire de host: uma andada para LONGE do herói (o legado andaria para perto).</summary>
    private static UnitPlanWire HostWireAway(Unit beast, Vector2Int dest)
    {
        Battlefield.Begin(beast);
        Battlefield.Move(beast, dest);
        var w = UnitPlanWire.FromUnit(beast);
        w.aiPlanned = true;
        w.hostAi = true;
        beast.ResetPlan();
        return w;
    }

    [UnityTest]
    public IEnumerator HostPlannedWire_IsNotOverwrittenByLegacyPlan()
    {
        yield return Build();
        var (hero, beast) = HeroAndBeast(1);
        var dest = beast.anchor + new Vector2Int(2, 0);   // mais longe do herói
        var w = HostWireAway(beast, dest);
        Battlefield.Begin(hero); Battlefield.Begin(beast);
        Assert.IsTrue(BeastAI.IsSmartPlanned(beast), "fera esperta, livre e viva");

        int applied = LockstepBattleSync.ApplyEnvelope(new RoundPlansWire { roundNum = 1, plans = new List<UnitPlanWire> { w } }, out int hostAi);
        Assert.AreEqual(1, applied);
        Assert.AreEqual(1, hostAi);
        Assert.IsTrue(beast.hostPlanned, "hostPlanned marcado pelo envelope");

        yield return _b.Step();
        Assert.AreEqual(dest, beast.anchor, "a fera seguiu o plano do host (o legado a levaria para perto do herói)");
    }

    [UnityTest]
    public IEnumerator NoHostPlan_FallsBackToLegacyEverywhere()
    {
        yield return Build();
        var (hero, beast) = HeroAndBeast(1);
        Battlefield.Begin(hero); Battlefield.Begin(beast);
        LockstepBattleSync.ApplyEnvelope(new RoundPlansWire { roundNum = 1 }, out int hostAi);   // fera fora do envelope
        Assert.AreEqual(0, hostAi);
        Assert.IsFalse(beast.hostPlanned);
        var before = beast.anchor;
        yield return _b.Step();
        Assert.Less(Mathf.Abs(beast.anchor.x - hero.anchor.x), Mathf.Abs(before.x - hero.anchor.x),
            "sem plano do host a fera roda o legado (investe contra o herói)");
    }

    [UnityTest]
    public IEnumerator HostAiWire_ForTierZeroBeast_DoesNotMarkHostPlanned()
    {
        yield return Build();
        var (hero, beast) = HeroAndBeast(0);   // tutorial/legado: o predicado não vale
        var w = HostWireAway(beast, beast.anchor + new Vector2Int(2, 0));
        Battlefield.Begin(hero); Battlefield.Begin(beast);
        LockstepBattleSync.ApplyEnvelope(new RoundPlansWire { roundNum = 1, plans = new List<UnitPlanWire> { w } }, out int hostAi);
        Assert.AreEqual(0, hostAi);
        Assert.IsFalse(beast.hostPlanned, "hostPlanned só com BeastAI.IsSmartPlanned na máquina que recebe");
        var before = beast.anchor;
        yield return _b.Step();
        Assert.Less(Mathf.Abs(beast.anchor.x - hero.anchor.x), Mathf.Abs(before.x - hero.anchor.x), "legado replanejou");
    }

    [UnityTest]
    public IEnumerator ForesightPlans_DecrementOncePerActionRoutine()
    {
        yield return Build();
        var hero = _b.Add("Herói", Team.Player, new Vector2Int(4, 4), "IronSword", 0);
        _b.Add("Fera longe", Team.Enemy, new Vector2Int(25, 25), "Claws", 1);
        hero.foresightPlans = 2;
        Assert.IsTrue(hero.HasPlanningVision);
        Battlefield.Begin(hero);
        yield return _b.Step();
        Assert.AreEqual(1, hero.foresightPlans, "uma fase de planejamento a menos por round");
        Battlefield.Begin(hero);
        yield return _b.Step();
        Assert.AreEqual(0, hero.foresightPlans);
        Assert.IsFalse(hero.HasPlanningVision);
        Battlefield.Begin(hero);
        yield return _b.Step();
        Assert.AreEqual(0, hero.foresightPlans, "não fica negativo");
    }

    [Test]
    public void ChunkAssembler_RebuildsEnvelope_AndDropsStalePartials()
    {
        var data = new byte[1000];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 7);
        var asm = new RoundChunkAssembler();
        // descartar parcial velho / pedaço fora de ordem é o comportamento testado: o assembler loga erro ao fazê-lo
        LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[Lockstep\] pedaço fora de ordem/tamanho"));
        var chunks = RoundChunkAssembler.Split(data, 64);
        Assert.AreEqual(16, chunks.Count);
        // round 3 parcial, depois o round 4 começa: o parcial do 3 morre
        Assert.IsFalse(asm.Add(3, 0, data.Length, false, chunks[0], out _));
        byte[] full = null;
        for (int i = 0; i < chunks.Count; i++)
        {
            bool done = asm.Add(4, i, data.Length, i == chunks.Count - 1, chunks[i], out var c);
            Assert.AreEqual(i == chunks.Count - 1, done);
            if (done) full = c;
        }
        CollectionAssert.AreEqual(data, full);
        Assert.AreEqual(0, asm.Pending, "nenhum parcial sobrando");
        Assert.IsFalse(asm.Add(3, 1, data.Length, true, chunks[1], out _), "pedaço de round descartado não completa nada");
        // fora de ordem descarta o round
        Assert.IsFalse(asm.Add(5, 0, data.Length, false, chunks[0], out _));
        Assert.IsFalse(asm.Add(5, 2, data.Length, false, chunks[2], out _));
        Assert.AreEqual(0, asm.Pending);
    }

    [UnityTest]
    public IEnumerator DraftStream_SendsOnlyWhenPlanChanges_AndFlushAlwaysSends()
    {
        yield return Build();
        var hero = _b.Add("Herói", Team.Player, new Vector2Int(4, 4), "IronSword", 0);
        var sent = new List<(int round, int rev)>();
        float now = 100f;
        DraftStream.SendOverride = (r, rev, gz) =>
        {
            var env = DraftEnvelopeWire.FromGz(gz);
            Assert.IsNotNull(env);
            Assert.AreEqual(r, env.roundNum);
            Assert.AreEqual(UnitRegistry.GetId(hero), env.drafts[0].unitId);
            sent.Add((r, rev));
        };
        DraftStream.Clock = () => now;
        DraftStream.PlannedRoundOverride = () => 3;
        Battlefield.Begin(hero);
        DraftStream.NotifyLocalPlanChanged(hero);
        Assert.AreEqual(1, sent.Count, "primeiro rascunho sai na hora");
        DraftStream.NotifyLocalPlanChanged(hero);
        Assert.AreEqual(1, sent.Count, "sem mudança, sem envio");
        Battlefield.Move(hero, hero.anchor + new Vector2Int(0, 2));
        DraftStream.NotifyLocalPlanChanged(hero);
        Assert.AreEqual(1, sent.Count, "mudou antes do intervalo: fica pendente");
        now += 1f;
        DraftStream.Tick();
        Assert.AreEqual(2, sent.Count, "envio atrasado no Tick");
        DraftStream.FlushNow(hero);
        Assert.AreEqual(3, sent.Count, "FlushNow sempre manda (rascunho final antes do plano)");
        Assert.IsTrue(sent.All(s => s.round == 3));
        Assert.AreEqual(new[] { 1, 2, 3 }, sent.Select(s => s.rev).ToArray(), "rev monotônica");
    }

    [Test]
    public void DraftStream_HumanLockComesFromReceiver_AndAiLockSticks()
    {
        DraftStream.Reset();
        var seen = new List<PlanDraft>();
        System.Action<PlanDraft> h = d => seen.Add(d);
        DraftStream.Changed += h;
        try
        {
            bool submitted = false;
            DraftStream.HumanLockedOf = _ => submitted;
            var human = new PlanDraft { UnitId = 7, Source = DraftSource.HumanDraft, Rev = 1, Locked = true };
            DraftStream.OnRemoteDrafts(DraftEnvelopeWire.FromDrafts(2, 1, new[] { human }));
            Assert.AreEqual(1, seen.Count);
            Assert.IsFalse(seen[0].Locked, "travado vem de quem já confirmou NESTA máquina, não do rascunho");
            DraftStream.OnRemoteDrafts(DraftEnvelopeWire.FromDrafts(2, 1, new[] { human }));
            Assert.AreEqual(1, seen.Count, "mesma rev do fio: ignorado");
            submitted = true;
            DraftStream.RefreshHumanLocks();
            Assert.AreEqual(2, seen.Count);
            Assert.IsTrue(seen[1].Locked);
            Assert.Greater(seen[1].Rev, seen[0].Rev, "rev local de exibição sobe (a HUD ignora rev ≤ atual)");

            var aiLocked = new PlanDraft { UnitId = 9, Source = DraftSource.AiThinking, Rev = 5, Locked = true };
            var aiLate = new PlanDraft { UnitId = 9, Source = DraftSource.AiThinking, Rev = 6, Locked = false };
            DraftStream.OnRemoteDrafts(DraftEnvelopeWire.FromDrafts(2, 5, new[] { aiLocked }));
            DraftStream.OnRemoteDrafts(DraftEnvelopeWire.FromDrafts(2, 6, new[] { aiLate }));
            Assert.IsTrue(DraftStream.Drafts[9].Locked, "IA travada não destrava no mesmo round");

            DraftStream.Clear(3);
            Assert.AreEqual(0, DraftStream.Drafts.Count, "Clear apaga rodadas anteriores");
            DraftStream.OnRemoteDrafts(DraftEnvelopeWire.FromDrafts(4, 1, new[] { new PlanDraft { UnitId = 9, Source = DraftSource.AiThinking, Rev = 1 } }));
            DraftStream.Clear(3);
            Assert.AreEqual(1, DraftStream.Drafts.Count, "Clear nunca apaga rodada mais nova");
        }
        finally
        {
            DraftStream.Changed -= h;
            DraftStream.HumanLockedOf = null;
        }
    }

    [UnityTest]
    public IEnumerator StateEntry_CarriesPosture_AndAppliesItSilently()
    {
        yield return Build();
        var host = _b.Add("Fera host", Team.Enemy, new Vector2Int(4, 4), "Claws", 1);
        var rejoined = _b.Add("Fera recriada", Team.Enemy, new Vector2Int(10, 4), "Claws", 1);
        var target = PostureRules.All.First(p => p != Posture.Neutral);
        host.SetPosture(target);
        host.currentHP = Mathf.Max(1, host.currentHP - 2);
        host.foresightPlans = 2; host.remainingReactions = 0; host.defaultReaction = ReactionKind.Block;
        var back = JsonUtility.FromJson<UnitStateEntry>(JsonUtility.ToJson(UnitStateEntry.From(host)));
        back.ApplyTo(rejoined);
        Assert.AreEqual(host.posture, rejoined.posture);
        Assert.AreEqual(host.stats.MaxHP, rejoined.stats.MaxHP, "máximos com a postura do host");
        Assert.AreEqual(host.currentHP, rejoined.currentHP, "postura aplicada sem somar ganho ao atual");
        Assert.AreEqual(2, rejoined.foresightPlans);
        Assert.AreEqual(0, rejoined.remainingReactions);
        Assert.AreEqual(ReactionKind.Block, rejoined.defaultReaction);
        var units = new List<Unit> { rejoined };
        ulong h1 = LockstepBattleSync.ComputeStateHash(units);
        rejoined.SetPostureSilently(Posture.Neutral);
        Assert.AreNotEqual(h1, LockstepBattleSync.ComputeStateHash(units), "postura entra no hash");
    }

    [Test]
    public void ProtocolMismatch_HasPtBrMessage()
    {
        Assert.AreEqual(1, NetProtocol.ParseLobby(null), "sem chave = build antigo");
        Assert.AreEqual(NetProtocol.Version, NetProtocol.ParseLobby(NetProtocol.Version.ToString()));
        StringAssert.Contains("Versão do jogo diferente", NetProtocol.MismatchMessage(NetProtocol.Version + 1, NetProtocol.Version));
        StringAssert.Contains("Atualize", NetProtocol.MismatchMessage(NetProtocol.Version + 1, NetProtocol.Version));
        StringAssert.Contains("anfitrião", NetProtocol.MismatchMessage(1, NetProtocol.Version));
    }

    // ── Rede de verdade (host local): envelope em pedaços também roda NO HOST ──


    private static T Field<T>(object o, string name) =>
        (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);

    private static IEnumerator WaitFor(System.Func<bool> cond, float seconds, string what)
    {
        float t = seconds;
        while (!cond() && t > 0f) { t -= Time.unscaledDeltaTime; yield return null; }
        Assert.IsTrue(cond(), "esperava: " + what);
    }

    [TearDown] public void RestoreProfile() => ProfileBackup.Restore();

    [UnityTest]
    public IEnumerator ForcedChunking_HostStillRunsTheRound()
    {
        LogAssert.ignoreFailingMessages = true;
        ProfileBackup.Take();
        var tuning = Resources.Load<GameTuning>("GameTuning");
        RuntimeTuning.Active = tuning; AttributeStats.Formulas = tuning.statFormulas;
        PlayerProfile.ResetForTests(true);
        PlayerProfile.SetName("Anfitrião");
        var preset = new CharacterPreset
        {
            presetName = "Escudeiro", weaponId = "IronSword", modelId = "Tank", level = 1,
            stats = new UnitStatBlock { STR = 3, VIT = 3, DEX = 3, AGI = 2, INT = 2, WIS = 2, Footprint = 2, AttackRange = 4 },
        };
        Assert.GreaterOrEqual(PlayerProfile.Put(-1, preset), 0, "personagem válido no perfil");
        RuntimeMultiplayerSession.PlayerName = PlayerProfile.Name;
        LockstepBattleSync.RoundChunkThresholdOverride = 1;   // qualquer envelope vai em pedaços

        var boot = NetBootstrap.EnsureExists();
        try
        {
            boot.HostLoopback();
            yield return WaitFor(() => RoomManager.Instance != null && PlacementSync.Instance != null, 5f, "rede de pé");
            var room = RoomManager.Instance;
            room.SetConfigServerRpc(new RoomConfigNet { GameMode = GameModes.Coop, AttributeBudget = PlayerProfile.AttributeBudget, PlanningTime = 15f, MaxPlayers = 4 });
            yield return null;
            room.SubmitCharacterServerRpc(JsonUtility.ToJson(preset));
            yield return WaitFor(() => room.Slots.Count > 0 && room.Slots[0].ReadyChar, 3f, "personagem aceito na sala");
            room.AdvancePhaseServerRpc();
            yield return WaitFor(() => SceneManager.GetActiveScene().name == "Battle" && Object.FindFirstObjectByType<GridManager>() != null, 15f, "cena de batalha");
            var ps = PlacementSync.Instance;
            yield return WaitFor(() => Field<List<Vector2Int>>(ps, "_myZoneHighlights").Count > 0, 5f, "zona de posicionamento");
            // O mapa sai de uma planta sorteada pela sala: tenta as células da entrada até uma servir (a (4,12) fixa era do mapa antigo).
            foreach (var c in Field<List<Vector2Int>>(ps, "_myZoneHighlights").ToList()) { if (UnitRegistry.AllUnits.Any()) break; ps.PlaceUnitServerRpc(c.x, c.y); }
            yield return WaitFor(() => UnitRegistry.AllUnits.Count(u => u != null) >= 2, 8f, "jogador e fera");
            var rm = Object.FindFirstObjectByType<RoundManager>();
            yield return WaitFor(() => rm.Phase == RoundPhase.Planning && LockstepBattleSync.Instance != null, 15f, "planejamento do 1º round");
            var beasts = UnitRegistry.AllUnits.Where(u => u != null && BeastAI.Controls(u)).ToList();
            Assert.IsTrue(beasts.Count > 0 && beasts.All(b => b.aiTier >= 1), "feras da camada 1 são espertas (tier 1)");
            yield return null;
            rm.ConfirmPlan();
            // fechamento (janela de desfazer 2,5 s) + espera da IA (teto 4 s) + pedaços
            yield return WaitFor(() => LockstepBattleSync.Instance.LastChunkedRound >= 1, 20f, "host montou o envelope em pedaços");
            Assert.AreNotEqual(RoundPhase.Planning, rm.Phase, "o host rodou a fase de ação a partir dos pedaços");
            if (!beasts.Any(b => b.hostPlanned))
                Debug.LogWarning("[AiLockstepTests] nenhuma fera com hostPlanned (busca falhou?) — o round rodou no legado.");
        }
        finally
        {
            LockstepBattleSync.RoundChunkThresholdOverride = 0;
            boot.Shutdown();
            ProfileBackup.Restore();
            DayNight.Reset();
        }
        yield return null;
        var empty = SceneManager.CreateScene("AiLockstepEmpty");
        SceneManager.SetActiveScene(empty);
        if (SceneManager.GetSceneByName("Battle").isLoaded) yield return SceneManager.UnloadSceneAsync("Battle");
        foreach (var o in Object.FindObjectsByType<Unit>(FindObjectsSortMode.None)) Object.Destroy(o.gameObject);
        if (NetBootstrap.Instance != null) Object.Destroy(NetBootstrap.Instance.gameObject);
        yield return null;
    }
}
