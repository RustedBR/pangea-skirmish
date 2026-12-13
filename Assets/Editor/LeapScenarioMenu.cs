using UnityEditor;
using UnityEditor.SceneManagement;

namespace PangeaSkirmish.Editor
{
    /// <summary>Atalho do cenário de depuração do Salto (ver Assets/Scripts/Debug/LeapScenario.cs).</summary>
    internal static class LeapScenarioMenu
    {
        [MenuItem(PangeaMenu.Project + "Cenário: Dash com visão arcana")]
        private static void Run()
        {
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            PangeaSkirmish.LeapScenario.Pending = true;
            PangeaSkirmish.LeapScenario.LaunchRequested = true;
            EditorSceneManager.OpenScene("Assets/Scenes/Battle.unity");
            EditorApplication.isPlaying = true;
        }
    }
}
