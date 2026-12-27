using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>
/// Duas Unitys de verdade pela rede local (2026-12-27): esta é o anfitrião; o cliente é TwoMachinesClientTests (EditMode, na outra cópia do projeto).
/// Só roda com a variável PANGEA_DUAS_MAQUINAS apontando para uma pasta vazia, por onde os dois combinam o começo e o fim.
/// </summary>
public class TwoMachinesHostTests
{
    /// <summary>Quanto o anfitrião planeja antes de confirmar: o cliente faz os pedidos dele nesse tempo.</summary>
    private const float ThinkSeconds = 24f;
    private readonly List<string> _log = new List<string>();
    private void OnLog(string msg, string stack, LogType type) { if (msg.StartsWith("[Lockstep]") || msg.StartsWith("[MP]") || msg.Contains("[Resync]") || type == LogType.Exception) _log.Add(msg); }
    private static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(o);
    private static IEnumerator WaitFor(System.Func<bool> cond, float seconds, string what)
    {
        float end = Time.realtimeSinceStartup + seconds; while (!cond() && Time.realtimeSinceStartup < end) yield return null;
        Assert.IsTrue(cond(), "esperava: " + what);
    }

    [UnityTest, Timeout(560000)]
    public IEnumerator Host()
    {
        string dir = System.Environment.GetEnvironmentVariable("PANGEA_DUAS_MAQUINAS"); if (string.IsNullOrEmpty(dir)) Assert.Ignore("precisa da outra máquina (PANGEA_DUAS_MAQUINAS)");
        LogAssert.ignoreFailingMessages = true; ProfileBackup.Take(); Application.runInBackground = true;
        var tuning = Resources.Load<GameTuning>("GameTuning"); RuntimeTuning.Active = tuning; AttributeStats.Formulas = tuning.statFormulas; PlayerProfile.ResetForTests(true); PlayerProfile.SetName("Anfitrião"); RuntimeMultiplayerSession.PlayerName = "Anfitrião";
        var preset = new CharacterPreset { presetName = "Escudeiro", weaponId = "IronSword", modelId = "Tank", level = 1, stats = new UnitStatBlock { STR = 3, VIT = 3, DEX = 3, AGI = 2, INT = 2, WIS = 2, Footprint = 2, AttackRange = 4 } };
        SceneManager.LoadScene("MainMenu"); yield return null; yield return null;
        var boot = NetBootstrap.EnsureExists(); Application.logMessageReceived += OnLog;
        try
        {
            boot.HostLoopback(); yield return WaitFor(() => RoomManager.Instance != null && PlacementSync.Instance != null, 5f, "rede de pé"); File.WriteAllText(Path.Combine(dir, "sala"), "");
            var room = RoomManager.Instance; room.SetConfigServerRpc(new RoomConfigNet { GameMode = GameModes.PvpTeams, AttributeBudget = PlayerProfile.AttributeBudget, PlanningTime = 60f, MaxPlayers = 4 }); room.SubmitCharacterServerRpc(JsonUtility.ToJson(preset));
            yield return WaitFor(() => room.Slots.Count == 2 && room.Slots[0].ReadyChar && room.Slots[1].ReadyChar, 150f, "o cliente na sala com personagem"); room.AdvancePhaseServerRpc();
            yield return WaitFor(() => SceneManager.GetActiveScene().name == "Battle" && Object.FindFirstObjectByType<GridManager>() != null, 30f, "cena de batalha"); var ps = PlacementSync.Instance; yield return WaitFor(() => Field<List<Vector2Int>>(ps, "_myZoneHighlights").Count > 0, 10f, "zona");
            foreach (var c in Field<List<Vector2Int>>(ps, "_myZoneHighlights").ToList()) { if (UnitRegistry.AllUnits.Any(u => u.ownerId == 0)) break; ps.PlaceUnitServerRpc(c.x, c.y); }
            var rm = Object.FindFirstObjectByType<RoundManager>(); yield return WaitFor(() => rm.Phase == RoundPhase.Planning, 60f, "1º planejamento, com os dois posicionados");
            float since = Time.realtimeSinceStartup, limit = since + 480f; bool planning = true;
            while (!File.Exists(Path.Combine(dir, "fim")) && Time.realtimeSinceStartup < limit)
            {
                bool now = rm.Phase == RoundPhase.Planning; if (now && !planning) since = Time.realtimeSinceStartup; planning = now;
                if (now && Time.realtimeSinceStartup - since > ThinkSeconds)
                {   // um escudo por round, e a última ação atravessa para o seguinte
                    since = float.MaxValue; var me = UnitRegistry.AllUnits.First(u => u.ownerId == 0);
                    if (me.CanPlanThisRound) { me.plannedSpells.Add(new PlannedSpell { SpellId = "StoneSkin", TargetTile = me.anchor }); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = me.plannedSpells.Count - 1 }); me.RecomputeTickBudget(); while (me.remainingAP > 1) { me.actionSequence.Add(new ScheduledAction { Type = ActionType.Wait }); me.RecomputeTickBudget(); } if (me.remainingAP > 0) { me.actionSequence.Add(new ScheduledAction { Type = ActionType.Concentrate }); me.RecomputeTickBudget(); } }
                    rm.ConfirmPlan();
                }
                yield return null;
            }
        }
        finally { Application.logMessageReceived -= OnLog; File.WriteAllLines(Path.Combine(dir, "anfitriao.txt"), _log); boot.Shutdown(); ProfileBackup.Restore(); }
        Assert.IsTrue(File.Exists(Path.Combine(dir, "fim")), "o cliente chegou ao fim"); Assert.AreEqual(1, _log.Count(l => l.Contains("DESYNC") && !l.Contains("estado local")) /* o anfitrião escreve duas linhas por desvio: os hashes e o estado */, "só o round que o cliente estragou de propósito divergiu:\n" + string.Join("\n", _log.Where(l => l.Contains("DESYNC"))));
        yield return null; var empty = SceneManager.CreateScene("TwoEmpty"); SceneManager.SetActiveScene(empty); if (SceneManager.GetSceneByName("Battle").isLoaded) yield return SceneManager.UnloadSceneAsync("Battle"); if (NetBootstrap.Instance != null) Object.Destroy(NetBootstrap.Instance.gameObject);
    }
}
