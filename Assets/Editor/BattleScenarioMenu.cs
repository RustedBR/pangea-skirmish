using UnityEditor;
using UnityEditor.SceneManagement;

namespace PangeaSkirmish.Editor
{
    /// <summary>Atalho do cenário "Batalha grande" (ver Assets/Scripts/Debug/BattleScenario.cs).</summary>
    internal static class BattleScenarioMenu
    {
        [MenuItem(PangeaMenu.Project + "Cenário: Batalha grande")]
        private static void Run()
        {
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            PangeaSkirmish.LeapScenario.Pending = false;
            PangeaSkirmish.DefenseScenario.Pending = false;
            PangeaSkirmish.BattleScenario.Pending = true;
            PangeaSkirmish.BattleScenario.LaunchRequested = true;
            EditorSceneManager.OpenScene("Assets/Scenes/Battle.unity");
            EditorApplication.isPlaying = true;
        }
    }
}
