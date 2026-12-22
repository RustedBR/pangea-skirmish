using UnityEditor;
using UnityEditor.SceneManagement;

namespace PangeaSkirmish.Editor
{
    /// <summary>Visualizador de animações: qualquer ação, em câmera lenta, sem precisar de uma luta.</summary>
    internal static class AnimViewerMenu
    {
        [MenuItem(PangeaMenu.Project + "Ver animações")]
        private static void Open()
        {
            if (EditorApplication.isPlaying) { EditorUtility.DisplayDialog("Ver animações", "Saia do modo Play primeiro.", "OK"); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            PangeaSkirmish.AnimViewerLauncher.LaunchRequested = true;
            EditorApplication.isPlaying = true;
        }
    }
}
