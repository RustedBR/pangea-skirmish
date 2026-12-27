using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>Magias de ar dentro de um round de verdade (2026-12-27): onde o corpo está a cada quadro no Passo do vento, a Onda só depois da queda, e a batida da Rajada uma vez só, no contato.</summary>
public class AirFlowTests
{
    private Battlefield _b;
    [UnitySetUp] public IEnumerator SetUp() { LogAssert.ignoreFailingMessages = true; _b = new Battlefield(); yield return _b.Build(64)   /* longe da borda: perto dela o mapa cresce no fim do round e os números mudam */; RuntimeMultiplayerSession.IsMultiplayer = false; }
    [TearDown] public void TearDown() { Battlefield.Clean(); RuntimeMultiplayerSession.IsMultiplayer = false; }

    private static readonly System.Reflection.FieldInfo RootField = typeof(UnitModel3D).GetField("_root", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
    private struct Shot { public float T; public Vector3 At, Body, Foe; public bool Sky, Seen; public int FoeHp; }
    /// <summary>Joga o round e anota, quadro a quadro, a unidade, o corpo desenhado e o inimigo.</summary>
    private IEnumerator Play(Unit me, Unit foe, List<Shot> shots)
    {
        var eye = new GameObject("olho").AddComponent<AirFlowEye>(); eye.Late = () => { var root = (Transform)RootField.GetValue(me.Model3D); shots.Add(new Shot { T = Time.time, At = me.transform.position, Body = root.position, Sky = me.Model3D.InSky, Seen = root.lossyScale.magnitude > 0.05f, Foe = foe.transform.position, FoeHp = foe.currentHP }); };
        foreach (var u in _b.Units) if (u != me) u.remainingReactions = 0;   // sem esquiva: aqui interessa a magia
        _b.Round.InitiativeOverride = u => u == me ? 100 : 0; yield return _b.Step(); Object.Destroy(eye.gameObject);
    }
    private static void Cast(Unit u, string spell, int boosts, Unit target, Vector2Int tile)
    {
        u.plannedSpells.Add(new PlannedSpell { SpellId = spell, Boosts = boosts, TargetUnit = target, TargetTile = target != null ? target.anchor : tile }); u.actionSequence.Add(new ScheduledAction { Type = ActionType.Spell, Index = u.plannedSpells.Count - 1 }); u.RecomputeTickBudget();
    }
    private static int Tough(Unit u) { u.stats.VIT = 60; return u.currentHP = u.stats.MaxHP; }
    private static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return (a - b).magnitude; }

    [UnityTest]
    public IEnumerator WindStep_BodyLeavesUpwards_NeverSlides_AndTheWaveWaitsForTheFall()
    {
        var me = _b.Add("Maga", Team.Player, new Vector2Int(22, 30), "ArcaneStaff", 0); var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(35, 30), "IronSword", 1); yield return null; yield return null;
        Vector3 from = me.transform.position, to = me.WorldOf(new Vector2Int(31, 30)), foeAt = foe.transform.position; int boosts = SpellBoosts.WithLevel(SpellBoosts.WithLevel(0, SpellBoosts.Haste, 1), SpellBoosts.Wave, 1);
        Battlefield.Begin(me); Battlefield.Begin(foe); Cast(me, "WindStep", boosts, null, new Vector2Int(31, 30)); var s = new List<Shot>(); yield return Play(me, foe, s);
        Assert.AreEqual(new Vector2Int(31, 30), me.anchor); Assert.AreEqual(3, me.hasteStep, "a Pressa entrou"); Assert.AreEqual(new Vector2Int(37, 30), foe.anchor, "a Onda empurrou 2 casas");
        int sky = s.FindIndex(x => x.Sky), land = s.FindLastIndex(x => x.Sky); Assert.GreaterOrEqual(sky, 0, "ele saltou"); Assert.Greater(land, sky + 3);
        float top = 0f; for (int i = 0; i < s.Count; i++)
        {
            float home = Flat(s[i].At, from), there = Flat(s[i].At, to); Assert.Less(Mathf.Min(home, there), 0.6f, $"quadro {i}: a unidade deslizou pelo chão ({s[i].At})");
            if (s[i].Seen) { if (i < sky) Assert.Less(Flat(s[i].Body, from), 0.6f, $"quadro {i}: apareceu longe antes de saltar"); if (i > land) Assert.Less(Flat(s[i].Body, to), 0.6f, $"quadro {i}: não está onde caiu"); }
            top = Mathf.Max(top, s[i].Body.y - from.y); if (i <= land) Assert.Less(Flat(s[i].Foe, foeAt), 0.05f, $"quadro {i}: a Onda empurrou antes da queda");
        }
        Assert.Greater(top, me.Model3D.ModelScale, "o corpo subiu"); Assert.IsFalse(me.Model3D.InSky); Assert.Less((((Transform)RootField.GetValue(me.Model3D)).position - me.transform.position).magnitude, 0.05f);
    }

    [UnityTest]
    public IEnumerator Gust_SlamsOnce_WhenTheBodyReachesTheOther()
    {
        var me = _b.Add("Maga", Team.Player, new Vector2Int(22, 30), "ArcaneStaff", 0, intel: 16); var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(32, 30), "IronSword", 1); var wall = _b.Add("Atrás", Team.Enemy, new Vector2Int(38, 30), "IronSword", 1);
        int hp = Tough(foe); Tough(wall); yield return null; yield return null; Vector3 start = foe.transform.position;
        Battlefield.Begin(me); Battlefield.Begin(foe); Battlefield.Begin(wall); Cast(me, "Gust", 0, foe, default); var s = new List<Shot>(); yield return Play(me, foe, s);
        Assert.AreEqual(new Vector2Int(34, 30), foe.anchor, "parou encostado no outro"); Assert.AreEqual(hp - 4, wall.currentHP, "faltavam 4 casas"); Assert.Less(Flat(foe.transform.position, foe.WorldOf(foe.anchor)), 0.05f);
        int moved = s.FindIndex(x => Flat(x.Foe, start) > 0.1f), arrived = s.FindIndex(x => Flat(x.Foe, foe.WorldOf(foe.anchor)) < 0.05f), slam = s.FindLastIndex(x => x.FoeHp >= foe.currentHP + 4); Assert.Greater(moved, 0); Assert.Greater(arrived, moved + 1, "ele desliza, não pula"); Assert.GreaterOrEqual(slam + 1, arrived, "a batida só dói no contato");
        for (int i = 1; i < s.Count; i++) Assert.LessOrEqual(s[i].FoeHp, s[i - 1].FoeHp);
    }

    [UnityTest]
    public IEnumerator Pull_ThenStrike_TheSwordReachesWhoCameClose()
    {
        var me = _b.Add("Espada", Team.Player, new Vector2Int(22, 30), "IronSword", 0, intel: 16); var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(34, 30), "IronSword", 1); int hp = Tough(foe); yield return null; yield return null;
        Battlefield.Begin(me); Battlefield.Begin(foe); Cast(me, "Gust", SpellBoosts.WithLevel(0, SpellBoosts.Pull, 1), foe, default); Battlefield.Attack(me, foe); var s = new List<Shot>(); yield return Play(me, foe, s);
        Assert.AreEqual(new Vector2Int(28, 30), foe.anchor, "veio 6 casas"); int spell = SpellResolver.Amount(me, SpellCatalog.Get("Gust")); Assert.Less(foe.currentHP, hp - 1, "feriu"); Assert.Less(s[s.Count - 1].FoeHp, s.Find(x => x.FoeHp < hp).FoeHp, $"a magia (até {spell}) e depois a espada"); Assert.Less(Flat(foe.transform.position, foe.WorldOf(foe.anchor)), 0.05f);
    }

    /// <summary>A Rajada do rival e o Passo do vento terminam na mesma ação, e a Rajada resolve antes: ela cai no ponto mirado do mesmo jeito, e a andada de depois vai aonde foi planejada.</summary>
    [UnityTest]
    public IEnumerator Shoved_InTheSameAction_TheWalkAfterTheLeapGoesWhereItWasPlanned()
    {
        var foe = _b.Add("Rival", Team.Enemy, new Vector2Int(33, 30), "ArcaneStaff", 1, intel: 9); var me = _b.Add("Maga", Team.Player, new Vector2Int(26, 30), "ArcaneStaff", 0); Tough(me); yield return null; yield return null;
        Battlefield.Begin(me); Battlefield.Begin(foe); Cast(me, "WindStep", 0, null, new Vector2Int(26, 38)); Battlefield.Move(me, new Vector2Int(33, 38)); Battlefield.Wait(foe, 3); Cast(foe, "Gust", 0, me, default);   // ela começa 2 ações depois e o salto leva 2; a Rajada sai na 4ª: as duas juntas, na ordem dos ids
        int hp = me.currentHP; bool shoved = false; IEnumerator Watch() { while (!me.Model3D.InSky) { shoved |= me.anchor.x < 26 && me.currentHP < hp; yield return null; } } _b.Round.StartCoroutine(Watch()); var s = new List<Shot>(); yield return Play(foe, me, s); Assert.IsTrue(shoved, "a Rajada pegou antes do salto"); Assert.AreEqual(new Vector2Int(33, 38), me.anchor); Assert.IsFalse(me.pendingLeapThisTick);
    }

    /// <summary>Onda contra a Muralha com espinhos: o inimigo só sangra depois de sair do lugar, com ela já no chão.</summary>
    [UnityTest]
    public IEnumerator Wave_OnTheSpikes_HurtsOnlyWhenTheBodyGetsThere()
    {
        var me = _b.Add("Maga", Team.Player, new Vector2Int(28, 30), "ArcaneStaff", 0, intel: 12); var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(35, 30), "IronSword", 1); int hp = Tough(foe); yield return null; yield return null; var wall = new Vector2Int(41, 30);
        SpellResolver.Resolve(me, new PlannedSpell { SpellId = "Rampart", Boosts = SpellBoosts.WithLevel(0, SpellBoost.Element, 2), WallAct = (int)WallAct.Pillars, TargetTile = wall, Pieces = new List<Vector2Int> { wall } }, _b.Units, _b.Grid, SpellField.Current); Assert.AreEqual(1, SpellResolver.WallBlocks.Count); Vector3 start = foe.transform.position;
        Battlefield.Begin(me); Battlefield.Begin(foe); Cast(me, "WindStep", SpellBoosts.WithLevel(0, SpellBoosts.Wave, 2), null, new Vector2Int(31, 30)); var s = new List<Shot>(); yield return Play(me, foe, s); SpellResolver.WallBlocks.Clear();
        Assert.AreEqual(new Vector2Int(37, 30), foe.anchor, "encostado na Muralha"); int bled = s.FindIndex(x => x.FoeHp < hp), land = s.FindLastIndex(x => x.Sky), moved = s.FindIndex(x => Flat(x.Foe, start) > 0.1f); Assert.Greater(land, 0); Assert.Greater(moved, land); Assert.Greater(bled, moved, "a dor vem no contato"); Assert.AreEqual(hp - 2, s[bled].FoeHp);
    }

    /// <summary>A tela de planejamento de verdade: tirar as andadas de antes avisa e muda de onde o resto parte; e mirar em quem a Rajada vai puxar não dá a nota falsa de alcance.</summary>
    [UnityTest]
    public IEnumerator Planner_FollowsTheQueue_WhenAStepLeaves_AndNotesTheRealReach()
    {
        const System.Reflection.BindingFlags P = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance; var me = _b.Add("Maga", Team.Player, new Vector2Int(10, 40), "IronSword", 0, intel: 9); var step = SpellCatalog.Get("WindStep"); var ember = SpellCatalog.Get("Ember"); int walk = me.EffectiveMoveStep, reach = SpellResolver.Reach(me, step);
        var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(10 + 3 + SpellResolver.Reach(me, ember), 40), "IronSword", 1); yield return null; var planner = new GameObject("Planner").AddComponent<PlanningController>(); planner.Setup(_b.Grid, _b.Cam, _b.Units); planner.SetHUD(_b.Hud); Battlefield.Begin(me); planner.Begin(me);
        object Call(string f, params object[] a) => typeof(PlanningController).GetMethod(f, P).Invoke(planner, a); string Note() => (string)typeof(BattleHUD).GetField("_planNote", P).GetValue(_b.Hud) ?? ""; void Aim(SpellDef s) { typeof(PlanningController).GetField("_pendingSpell", P).SetValue(planner, s); Call("CommitSpellTile", foe.anchor, foe); }
        var to = new Vector2Int(10, 40 - walk); Assert.IsTrue(planner.TutorialAddMove(to)); var aim = to - new Vector2Int(0, reach); Call("AppendSpell", step, null, aim, null, null, 0, 0, 0); Assert.AreEqual(aim, me.plannedAnchor); Assert.IsFalse(planner.PlanSteps[1].Warn);
        Call("RemoveAction", 0); Assert.AreEqual(1, planner.PlanSteps.Count); Assert.AreEqual($"Longe demais daqui ({walk + reach} de {reach})", planner.PlanSteps[0].Warning); Assert.AreEqual(SpellResolver.WindLanding(me, me.plannedSpells[0], _b.Units, _b.Grid).Value, me.plannedAnchor, "o que vier depois parte de onde a regra cai"); Assert.AreEqual(me.plannedAnchor, planner.PlanSteps[0].Pos);
        Call("OnClearClick"); Aim(SpellBoosts.Apply(SpellCatalog.Get("Gust"), SpellBoosts.WithLevel(0, SpellBoosts.Pull, 1))); StringAssert.DoesNotContain("fora do alcance", Note(), "a própria Rajada não conta para ela mesma"); Assert.IsTrue(planner.TutorialAddMove(new Vector2Int(7, 40))); Aim(ember); StringAssert.DoesNotContain("fora do alcance", Note(), "puxado 4 casas, ele alcança"); Assert.IsFalse(planner.PlanSteps[2].Warn, planner.PlanSteps[2].Warning);
        Call("OnClearClick"); Assert.IsTrue(planner.TutorialAddMove(new Vector2Int(7, 40))); Aim(ember); StringAssert.Contains("fora do alcance", Note(), "sem a Rajada, a nota é verdadeira"); planner.End(); Object.Destroy(planner.gameObject); yield return null;
    }

    [UnityTest]
    public IEnumerator Caster_DyingInTheSky_LeavesNoGhost()
    {
        var me = _b.Add("Maga", Team.Player, new Vector2Int(22, 30), "ArcaneStaff", 0); var foe = _b.Add("Alvo", Team.Enemy, new Vector2Int(44, 30), "IronSword", 1); yield return null; yield return null;
        Battlefield.Begin(me); Battlefield.Begin(foe); Cast(me, "WindStep", 0, null, new Vector2Int(31, 30)); IEnumerator Kill() { while (!me.Model3D.InSky) yield return null; yield return null; me.TakeDamage(999); }
        _b.Round.StartCoroutine(Kill()); var s = new List<Shot>(); float t0 = Time.realtimeSinceStartup; yield return Play(me, foe, s); Assert.IsTrue(me.IsDead); Assert.Less(Time.realtimeSinceStartup - t0, 25f, "a batalha não fica esperando quem morreu"); Assert.IsFalse(me.Model3D.InSky);
    }
}

/// <summary>Olha o quadro depois de todo mundo ter andado.</summary>
[DefaultExecutionOrder(1000)] public class AirFlowEye : MonoBehaviour { public System.Action Late; private void LateUpdate() => Late?.Invoke(); }
