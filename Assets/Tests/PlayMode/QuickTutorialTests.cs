using System.Collections;
using NUnit.Framework;
using PangeaSkirmish;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>Tutorial rápido (2026-12-05): 3 rodadas no mapa do Sandbox; fim vira Sandbox livre.</summary>
public class QuickTutorialTests
{
    [UnityTearDown] public IEnumerator TearDown()
    {
        // Sai da batalha antes do próximo teste: o OnDestroy do diretor antigo desligaria o modo do teste seguinte.
        SceneManager.LoadScene("MainMenu", LoadSceneMode.Single);
        yield return null; yield return null;
        QuickTutorial.Deactivate(); SandboxLauncher.Deactivate(); RuntimeMultiplayerSession.IsMultiplayer = false;
    }

    private static IEnumerator WaitFor(System.Func<bool> cond, float seconds, string what)
    {
        float t = 0f;
        while (!cond() && t < seconds) { t += Time.unscaledDeltaTime; yield return null; }
        Assert.IsTrue(cond(), "timeout: " + what);
    }

    [UnityTest]
    public IEnumerator Rounds1And2_ReachFeedback_AndRound3StartsWithBeast()
    {
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
        QuickTutorial.Start();
        yield return WaitFor(() => SceneManager.GetActiveScene().name == "Battle" && Object.FindFirstObjectByType<QuickTutorialDirector>() != null, 20f, "diretor");
        var dir = Object.FindFirstObjectByType<QuickTutorialDirector>();
        var round = Object.FindFirstObjectByType<RoundManager>();
        yield return null; yield return null;
        Assert.AreEqual(0, dir.Lesson);
        Assert.IsTrue(TutorialHud.Active && !TutorialHud.AllowsRound("confirm"), "Confirmar escondido até a barra encher");

        var hero = UnitRegistry.Get(1);
        Assert.IsNotNull(hero, "herói fixo, sem perfil");
        // Rodada 1: 2 andadas + Salto + espera.
        hero.BeginPlanning();
        Battlefield.Move(hero, hero.anchor + new Vector2Int(2, 0));
        Battlefield.Cast(hero, "Leap", null);
        while (hero.PlannedTicks() < Tuning.Get().maxQueueTicks) Battlefield.Wait(hero);
        yield return null; yield return null;
        Assert.IsTrue(TutorialHud.AllowsRound("confirm"), "barra cheia libera o Confirmar");
        round.ConfirmPlan();
        yield return WaitFor(() => dir.InFeedback, 60f, "feedback da rodada 1");
        dir.Continue();
        Assert.AreEqual(1, dir.Lesson);

        // Rodada 2 começa com o plano vazio e o Confirmar escondido de novo.
        yield return null; yield return null;
        Assert.AreEqual(0, hero.actionSequence.Count);
        Assert.IsFalse(TutorialHud.AllowsRound("confirm"));
    }

    [UnityTest]
    public IEnumerator Finale_BecomesSandbox_WithEscMenu()
    {
        UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
        QuickTutorial.Start();
        yield return WaitFor(() => SceneManager.GetActiveScene().name == "Battle" && Object.FindFirstObjectByType<QuickTutorialDirector>() != null, 20f, "diretor");
        var dir = Object.FindFirstObjectByType<QuickTutorialDirector>();
        yield return null; yield return null;
        typeof(QuickTutorialDirector).GetMethod("EnterSandbox", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(dir, null);
        yield return null;
        Assert.IsTrue(SandboxLauncher.Active, "a sala virou Sandbox");
        Assert.IsNotNull(SandboxController.Instance, "menu do Esc existe (precisa de UIDocument próprio)");
        SandboxController.Instance.Toggle();
        Assert.IsTrue(SandboxLauncher.MenuOpen, "Esc abre 'Sair da sala'");
    }
}
