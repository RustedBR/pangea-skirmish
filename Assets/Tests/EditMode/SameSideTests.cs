using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;

/// <summary>
/// De que lado cada um está (2026-12-27). Em rede, unit.team é só a cor na tela de cada jogador: no todos contra todos, quem olha vê os outros como um time só.
/// A regra tem de dar o mesmo resultado nas três máquinas, no jogo e no simulador da IA.
/// </summary>
public class SameSideTests
{
    private readonly List<Unit> _units = new List<Unit>(); private RoomConfigData _room; private bool _defer;
    [SetUp] public void SetUp() { TestKit.LoadTuning(); _room = RuntimeMultiplayerSession.CurrentConfig; _defer = SpellResolver.DeferPushes; SpellResolver.DeferPushes = false; SpellResolver.PendingPushes.Clear(); SpellField.Current = null; }
    [TearDown] public void TearDown() { Clear(); RuntimeMultiplayerSession.IsMultiplayer = false; RuntimeMultiplayerSession.CurrentConfig = _room; SpellResolver.DeferPushes = _defer; }
    private void Clear() { foreach (var u in _units) if (u != null) Object.DestroyImmediate(u.gameObject); _units.Clear(); UnitRegistry.Clear(); }

    /// <summary>A mesma batalha vista da máquina de um dos jogadores: só a cor (team) muda.</summary>
    private void SeenBy(ulong viewer, int mode, params (ulong owner, int teamId, Vector2Int at)[] who)
    {
        Clear(); RuntimeMultiplayerSession.IsMultiplayer = true; RuntimeMultiplayerSession.CurrentConfig = new RoomConfigData { gameMode = mode }; uint id = 1; int mine = who.First(w => w.owner == viewer).teamId;
        foreach (var (owner, teamId, at) in who)
        {
            var u = TestKit.Unit("J" + owner, at, 4); u.ownerId = owner; u.teamId = teamId; u.team = mode == GameModes.PvpFreeForAll ? (owner == viewer ? Team.Player : Team.Enemy) : teamId == mine ? Team.Player : Team.Enemy;
            u.stats.STR = 6; u.stats.VIT = 6; u.stats.AGI = 6; u.currentHP = u.stats.MaxHP; u.currentStamina = u.stats.MaxStamina; u.currentMana = u.stats.MaxMana; UnitRegistry.Register(id++, u); _units.Add(u);
        }
    }
    private string State() => string.Join(" ", _units.Select(u => $"{u.unitName}{u.anchor}{u.currentHP}/{u.furyReady:0.##}"));
    private string Cast(int by, string spell, int boosts, Vector2Int at) { SpellResolver.Resolve(_units[by], new PlannedSpell { SpellId = spell, Boosts = boosts, TargetTile = at }, _units, null, new SpellField()); return State(); }
    private string CastInSim(int by, string spell, int boosts, Vector2Int at)
    {
        var ps = new PlannedSpell { SpellId = spell, Boosts = boosts, TargetTile = at }; var s = SimState.Capture(_units, null, 1, 1); var run = SimExecutor.Start(s, null, OpponentPolicySet.Default(s)); foreach (var u in s.Units) u?.QClear();
        typeof(SimRun).GetMethod("ResolveSpell", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(run, new object[] { by, new SimQueueItem { Type = ActionType.Spell, SpellId = spell, Boosts = boosts, Def = ps.Def, TargetIdx = -1, TargetTile = at } });
        return string.Join(" ", _units.Select((u, i) => $"{u.unitName}{s.Units[i].Anchor}{s.Units[i].Hp / 100}/{s.Units[i].FuryPotency}"));
    }

    private static readonly (ulong, int, Vector2Int)[] Three = { (1, 0, new Vector2Int(40, 40)), (2, 1, new Vector2Int(10, 20)), (3, 2, new Vector2Int(20, 20)) };

    [Test]
    public void FreeForAll_DashWithImpact_IsTheSameOnEveryMachine()
    {
        int impact = SpellBoosts.WithLevel(0, SpellBoost.Impact, 1); var seen = new List<string>(); var sim = new List<string>(); int full = 0;
        foreach (ulong v in new ulong[] { 1, 2, 3 }) { SeenBy(v, GameModes.PvpFreeForAll, Three); full = _units[2].stats.MaxHP; sim.Add(CastInSim(1, "Leap", impact, new Vector2Int(40, 20))); Cast(1, "Leap", impact, new Vector2Int(40, 20)); SpellResolver.TakePendingImpact(); seen.Add(State()); }
        Assert.AreEqual(1, seen.Distinct().Count(), string.Join("\n", seen)); Assert.AreEqual(new Vector2Int(22, 20), _units[2].anchor, "empurrado 2 casas em todas"); Assert.AreEqual(1, sim.Distinct().Count(), string.Join("\n", sim)); Assert.Less(_units[2].currentHP, full, "o Impacto feriu");
        StringAssert.Contains("J3(22, 20)", sim[0]);
    }

    [Test]
    public void FreeForAll_SharedFury_NeverGoesToAnotherPlayer()
    {
        int share = SpellBoosts.WithLevel(0, SpellBoost.Share, 2); var near = new[] { ((ulong)1, 0, new Vector2Int(40, 40)), ((ulong)2, 1, new Vector2Int(10, 20)), ((ulong)3, 2, new Vector2Int(14, 20)) }; var seen = new List<string>(); var sim = new List<string>();
        foreach (ulong v in new ulong[] { 1, 2, 3 }) { SeenBy(v, GameModes.PvpFreeForAll, near); sim.Add(CastInSim(1, "Fury", share, new Vector2Int(10, 20))); seen.Add(Cast(1, "Fury", share, new Vector2Int(10, 20))); Assert.Greater(_units[1].furyReady, 0f); Assert.AreEqual(0f, _units[2].furyReady, $"máquina {v}"); }
        Assert.AreEqual(1, seen.Distinct().Count(), string.Join("\n", seen)); Assert.AreEqual(1, sim.Distinct().Count(), string.Join("\n", sim));
    }

    [Test]
    public void Teams_StillShareWithTheMate_AndPushTheOther([Values(GameModes.Coop, GameModes.PvpTeams)] int mode)
    {
        int share = SpellBoosts.WithLevel(0, SpellBoost.Share, 2); var who = new[] { ((ulong)1, 0, new Vector2Int(10, 20)), ((ulong)2, 0, new Vector2Int(10, 24)), ((ulong)3, 1, new Vector2Int(20, 20)) };
        foreach (ulong v in new ulong[] { 1, 2, 3 }) { SeenBy(v, mode, who); Cast(0, "Fury", share, new Vector2Int(10, 20)); Assert.Greater(_units[1].furyReady, 0f, "o aliado recebe"); Assert.AreEqual(0f, _units[2].furyReady); Cast(0, "Leap", 0, new Vector2Int(40, 20)); Assert.AreEqual(new Vector2Int(22, 20), _units[2].anchor); }
    }

    [Test]
    public void SameSide_IsAlwaysTheOppositeOfHostile()
    {
        foreach (int mode in new[] { GameModes.Coop, GameModes.PvpTeams, GameModes.PvpFreeForAll }) foreach (ulong v in new ulong[] { 1, 2, 3 }) { SeenBy(v, mode, Three); foreach (var a in _units) foreach (var b in _units) Assert.AreEqual(a == b || !a.IsHostileTo(b), a.IsSameSide(b), $"modo {mode}, máquina {v}: {a.unitName} e {b.unitName}"); }
        RuntimeMultiplayerSession.IsMultiplayer = false; foreach (var a in _units) foreach (var b in _units) Assert.AreEqual(a.team == b.team, a.IsSameSide(b), "sozinho vale o time, como antes");
    }
}
