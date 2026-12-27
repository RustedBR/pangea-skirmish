// TwoMachinesClientTests.cs — o cliente das duas Unitys de verdade (o anfitrião é TwoMachinesHostTests, PlayMode, na outra cópia do projeto). Entra no Play,
// joga alguns rounds, estraga o próprio estado, trava, cai e volta; a cada vez aperta o botão do menu. "Você já estava igual ao anfitrião" no pedido
// seguinte é a prova: a comparação é com o estado que veio pela rede.

using System;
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
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

public class TwoMachinesClientTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly List<string> _notes = new List<string>(), _log = new List<string>(); private int _plannings; private RoundManager _rm;

    // As classes de rede são lidas por nome: este assembly não referencia o Netcode.
    private static object Net(string type) => typeof(UnitStateEntry).Assembly.GetType("PangeaSkirmish." + type).GetProperty("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null);
    private static bool Up(string type) => Net(type) is Object o && o != null;
    private static object Call(object o, string name, params object[] args)
    {
        var m = o.GetType().GetMethod(name, All); return m.Invoke(o, m.GetParameters().Select((p, i) => i < args.Length ? args[i] : Activator.CreateInstance(p.ParameterType)).ToArray());
    }
    private static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, All).GetValue(o);
    private static double Now => Time.realtimeSinceStartupAsDouble;
    private void OnLog(string msg, string stack, LogType type)
    {
        if (msg.StartsWith("[MP] Planejamento")) _plannings++;
        if (msg.StartsWith("[Lockstep]") || msg.StartsWith("[MP]") || msg.Contains("ncerr") || type == LogType.Exception) _log.Add(msg + (type == LogType.Exception ? "\n" + stack : ""));
    }
    private void Watch()
    {
        if (_rm == null) return; var hud = Field<BattleHUD>(_rm, "_hud"); if (hud == null) return; string n = Field<string>(hud, "_planNote"); if (!string.IsNullOrEmpty(n) && (_notes.Count == 0 || _notes[_notes.Count - 1] != n)) { _notes.Add(n); _log.Add("AVISO: " + n); }
    }
    private IEnumerator Until(Func<bool> ok, float seconds, string what)
    {
        double end = Now + seconds; while (!ok() && Now < end) { Watch(); yield return null; }
        Watch(); Assert.IsTrue(ok(), $"esperava: {what}. Avisos: {string.Join(" | ", _notes)}");
    }
    private IEnumerator Real(float seconds) { double end = Now + seconds; while (Now < end) { Watch(); yield return null; } }

    /// <summary>Esc, "Ressincronizar com o anfitrião".</summary>
    private void Press()
    {
        var menu = SandboxController.Instance; menu.Toggle(); var b = menu.GetComponents<UIDocument>().SelectMany(d => d.rootVisualElement.Query<Button>().ToList()).First(x => x.text == "Ressincronizar com o anfitrião");
        Field<BattleHUD>(_rm, "_hud").ShowPlanNote("-"); _notes.Clear(); using (var ev = new NavigationSubmitEvent { target = b }) b.SendEvent(ev);
    }
    private bool Noted(string part) => _notes.Any(n => n.Contains(part));
    private IEnumerator AskAndExpect(string part, string what) { yield return Real(6.5f); Press(); yield return Until(() => Noted(part), 15f, what); }
    private Unit Mine => UnitRegistry.AllUnits.First(u => u != null && u.isPlayerCharacter);
    private bool PlanningRound(int n) => _rm != null && _rm.Phase == RoundPhase.Planning && _rm.RoundNumber == n;

    /// <summary>Uma magia de preparo, espera, e uma última ação que atravessa para o round seguinte.</summary>
    private void Plan(string spell)
    {
        var me = Mine; if (!me.CanPlanThisRound) return; me.plannedSpells.Add(new PlannedSpell { SpellId = spell, TargetTile = me.anchor }); me.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = me.plannedSpells.Count - 1 }); me.RecomputeTickBudget();
        while (me.remainingAP > 1) { me.actionSequence.Add(new ScheduledAction { Type = ActionType.Wait }); me.RecomputeTickBudget(); }
        if (me.remainingAP > 0) { me.actionSequence.Add(new ScheduledAction { Type = ActionType.Concentrate }); me.RecomputeTickBudget(); }
    }

    private IEnumerator Join(NetBootstrap boot, string char_, bool place)
    {
        boot.JoinLoopback(); yield return Until(() => Up("RoomManager") && Up("PlacementSync"), 60f, "entrar na sala");
        if (place) { Call(Net("RoomManager"), "SetPlayerNameServerRpc", "Convidado"); Call(Net("RoomManager"), "SubmitCharacterServerRpc", char_); }
        yield return Until(() => SceneManager.GetActiveScene().name == "Battle" && Object.FindFirstObjectByType<RoundManager>() != null, 60f, "cena de batalha"); _rm = Object.FindFirstObjectByType<RoundManager>();
        if (!place) yield break;
        yield return Until(() => Field<List<Vector2Int>>(Net("PlacementSync"), "_myZoneHighlights").Count > 0, 20f, "zona"); yield return Real(1f);
        foreach (var c in Field<List<Vector2Int>>(Net("PlacementSync"), "_myZoneHighlights").ToList()) { if (UnitRegistry.AllUnits.Any(u => u.isPlayerCharacter)) break; Call(Net("PlacementSync"), "PlaceUnitServerRpc", c.x, c.y); yield return Real(0.15f); }
    }

    [UnityTest, Timeout(560000)]
    public IEnumerator Client()
    {
        string dir = Environment.GetEnvironmentVariable("PANGEA_DUAS_MAQUINAS"); if (string.IsNullOrEmpty(dir)) Assert.Ignore("precisa da outra máquina (PANGEA_DUAS_MAQUINAS)");
        double wait = Now + 200; while (!File.Exists(Path.Combine(dir, "sala")) && Now < wait) yield return null; Assert.IsTrue(File.Exists(Path.Combine(dir, "sala")), "o anfitrião abriu a sala");
        yield return new EnterPlayMode(false); LogAssert.ignoreFailingMessages = true; Application.runInBackground = true; Application.logMessageReceived += OnLog;
        try
        {
            SceneManager.LoadScene("MainMenu"); yield return null; yield return null; RuntimeMultiplayerSession.PlayerName = "Convidado";
            RuntimeMultiplayerSession.PendingRelayCode = ""; RuntimeMultiplayerSession.PendingLobbyId = "";   // só na memória: a sessão guardada por uma partida de verdade tentaria voltar a ela
            string who = JsonUtility.ToJson(new CharacterPreset { presetName = "Visita", weaponId = "IronSword", modelId = "Warrior", level = 1, stats = new UnitStatBlock { STR = 3, VIT = 3, DEX = 3, AGI = 2, INT = 2, WIS = 2, Footprint = 2, AttackRange = 4 } });
            var boot = NetBootstrap.EnsureExists(); yield return Join(boot, who, true); yield return Until(() => PlanningRound(1), 60f, "1º planejamento");

            // 1) Igual ao anfitrião. 2) Estragado, com um plano na tela. 3) Igual de novo.
            yield return AskAndExpect("já estava igual", "começo da partida: iguais");
            var me = Mine; int hp = me.currentHP; var at = me.anchor; Field<PlanningController>(_rm, "_planner").TutorialAddWait(); me.currentHP -= 2; me.anchor += Vector2Int.one; me.physBarrier = 9; me.stoneSkinRounds = 2; SpellField.Current.Add(new SpellZone { Kind = SpellEffect.ZoneMud, TicksLeft = 9, Name = "Lama", Cells = { at } }, _rm.Grid);
            yield return AskAndExpect("Ressincronizado: 2 diferenças", "o estado do anfitrião"); Assert.AreEqual((hp, at, 0, 0), (me.currentHP, me.anchor, me.physBarrier, SpellField.Current.Zones.Count)); Assert.AreEqual(1, me.actionSequence.Count, "o plano ficou"); Assert.IsTrue(PlanningRound(1));

            // 4) Trava no meio do round: antes disto o anfitrião esperava o hash dele para sempre.
            PlanEditor.Clear(me); Plan("StoneSkin"); _rm.ConfirmPlan(); yield return Until(() => _rm.Phase != RoundPhase.Planning, 60f, "round 1"); yield return Real(1f); int seen = _plannings; yield return AskAndExpect("assim que este round acabar", "pedido no meio do round"); _rm.StopAllCoroutines(); _log.Add("TRAVEI");
            yield return Until(() => PlanningRound(2), 120f, "2º planejamento"); yield return Until(() => Noted("Ressincronizado") || Noted("já estava igual"), 5f, "o aviso do fim"); yield return Real(3f); Assert.AreEqual(seen + 1, _plannings, "um planejamento só"); Assert.IsTrue(PlanningRound(2));
            yield return AskAndExpect("já estava igual", "depois de travar");

            // 5) Um round inteiro normal, com escudo e ação atravessando. 6) Confirmado, pede: continua confirmado.
            Plan("MagicShield"); int steps = Mine.actionSequence.Count; yield return Real(6.5f); _rm.ConfirmPlan(); Press(); yield return Until(() => Noted("já estava igual"), 5f, "resposta com o plano confirmado"); Assert.IsTrue(PlanningRound(2) && Field<bool>(_rm, "_waitingLockstep"), "continua confirmado"); Assert.AreEqual(steps, Mine.actionSequence.Count);
            yield return Until(() => PlanningRound(3), 150f, "3º planejamento"); yield return AskAndExpect("já estava igual", "depois de um round inteiro");

            // 7) Cai no meio do round e volta: entra quando o round acabar, com o estado certo.
            Plan("StoneSkin"); _rm.ConfirmPlan(); yield return Until(() => _rm.Phase != RoundPhase.Planning, 60f, "round 3"); yield return Real(2f); _log.Add("CAI"); _rm = null; boot.Shutdown(); yield return Real(1f); SceneManager.LoadScene("MainMenu"); yield return Real(1.5f); RuntimeMultiplayerSession.PlayerName = "Convidado";
            yield return Join(boot, who, false); yield return Until(() => PlanningRound(4), 150f, "4º planejamento, já de volta"); Assert.IsTrue(UnitRegistry.AllUnits.Any(u => u.isPlayerCharacter), "com o meu personagem"); yield return AskAndExpect("já estava igual", "depois de cair e voltar");
            Plan("MagicShield"); _rm.ConfirmPlan(); yield return Until(() => PlanningRound(5), 150f, "e o round seguinte roda inteiro nas duas"); yield return AskAndExpect("já estava igual", "fim");

            // 8) Diverge sem ninguém apertar nada: o hash do round acusa e o anfitrião corrige sozinho, com o mesmo estado.
            Mine.currentHP -= 1; Mine.furyReady = 2f; Plan("StoneSkin"); _rm.ConfirmPlan(); yield return Until(() => PlanningRound(6), 150f, "6º planejamento"); Assert.IsTrue(_log.Any(l => l.Contains("Mismatch")), "a correção automática"); Assert.IsFalse(Noted("Ressincronizado"), "sem aviso: ninguém pediu"); yield return AskAndExpect("já estava igual", "corrigido");
            // O "fim" só sai com tudo conferido: o anfitrião passar prova os dois lados, mesmo quando o executor da Unity se perde ao sair do Play deste lado.
            Assert.AreEqual(1, _log.Count(l => l.Contains("DESYNC")), "só o round que este teste estragou divergiu"); File.WriteAllText(Path.Combine(dir, "fim"), ""); yield return Real(1f); boot.Shutdown();
        }
        finally { Application.logMessageReceived -= OnLog; File.WriteAllLines(Path.Combine(dir, "cliente.txt"), _log); }
        yield return new ExitPlayMode();
    }
}
