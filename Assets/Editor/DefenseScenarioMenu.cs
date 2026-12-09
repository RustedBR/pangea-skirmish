using UnityEditor;
using UnityEditor.SceneManagement;

namespace PangeaSkirmish.Editor
{
    /// <summary>Atalhos dos cenários de depuração, um por ação (ver Assets/Scripts/Debug/DefenseScenario.cs).</summary>
    internal static class DefenseScenarioMenu
    {
        [MenuItem(PangeaMenu.Project + "Cenário: Interpor")]
        private static void Interpose() => Run(PangeaSkirmish.DefenseMode.Interpose);

        [MenuItem(PangeaMenu.Project + "Cenário: Bloquear")]
        private static void Block() => Run(PangeaSkirmish.DefenseMode.Block);

        [MenuItem(PangeaMenu.Project + "Cenário: Esquiva")]
        private static void Dodge() => Run(PangeaSkirmish.DefenseMode.Dodge);

        private static void Run(PangeaSkirmish.DefenseMode mode)
        {
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            PangeaSkirmish.LeapScenario.Pending = false;
            PangeaSkirmish.DefenseScenario.Mode = mode;
            PangeaSkirmish.DefenseScenario.Pending = true;
            PangeaSkirmish.DefenseScenario.LaunchRequested = true;
            EditorSceneManager.OpenScene("Assets/Scenes/Battle.unity");
            EditorApplication.isPlaying = true;
        }
    }
}
