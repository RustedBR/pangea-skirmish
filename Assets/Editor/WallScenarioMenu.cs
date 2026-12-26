using UnityEditor;
using UnityEditor.SceneManagement;

namespace PangeaSkirmish.Editor
{
    /// <summary>Atalho do cenário das paredes de terreno (ver Assets/Scripts/Debug/WallScenario.cs).</summary>
    internal static class WallScenarioMenu
    {
        [MenuItem(PangeaMenu.Project + "Cenário: Paredes")]
        private static void Run()
        {
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            PangeaSkirmish.LeapScenario.Pending = false;
            PangeaSkirmish.DefenseScenario.Pending = false;
            PangeaSkirmish.BattleScenario.Pending = false; PangeaSkirmish.ArmyScenario.Pending = false;
            PangeaSkirmish.WallScenario.Pending = true;
            PangeaSkirmish.WallScenario.LaunchRequested = true;
            EditorSceneManager.OpenScene("Assets/Scenes/Battle.unity");
            EditorApplication.isPlaying = true;
        }
    }
}
