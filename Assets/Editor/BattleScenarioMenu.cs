using UnityEditor;
using UnityEditor.SceneManagement;

namespace PangeaSkirmish.Editor
{
    /// <summary>Atalho do cenário "Batalha grande" (ver Assets/Scripts/Debug/BattleScenario.cs).</summary>
    internal static class BattleScenarioMenu
    {
        [MenuItem(PangeaMenu.Project + "Cenário: Batalha grande")]
        private static void RunBattle() => Run(false);

        [MenuItem(PangeaMenu.Project + "Cenário: Ursos")]
        private static void RunBears() => Run(true);

        [MenuItem(PangeaMenu.Project + "Cenário: Batalha dos exércitos")]
        private static void RunArmies()
        {
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            PangeaSkirmish.LeapScenario.Pending = PangeaSkirmish.DefenseScenario.Pending = PangeaSkirmish.WallScenario.Pending = PangeaSkirmish.BattleScenario.Pending = false;
            PangeaSkirmish.ArmyScenario.Pending = PangeaSkirmish.ArmyScenario.LaunchRequested = true;
            EditorSceneManager.OpenScene("Assets/Scenes/Battle.unity");
            EditorApplication.isPlaying = true;
        }

        private static void Run(bool bears)
        {
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            PangeaSkirmish.LeapScenario.Pending = false;
            PangeaSkirmish.DefenseScenario.Pending = false;
            PangeaSkirmish.WallScenario.Pending = false;
            PangeaSkirmish.ArmyScenario.Pending = false;
            PangeaSkirmish.BattleScenario.Bears = bears;
            PangeaSkirmish.BattleScenario.Pending = true;
            PangeaSkirmish.BattleScenario.LaunchRequested = true;
            EditorSceneManager.OpenScene("Assets/Scenes/Battle.unity");
            EditorApplication.isPlaying = true;
        }
    }
}
