#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace PangeaSkirmish
{
    /// <summary>Abre o visualizador de animações ao entrar em Play, SOMENTE no editor. Menu: Pangea Skirmish > Project > Ver animações.</summary>
    public static class AnimViewerLauncher
    {
        const string LaunchKey = "PangeaSkirmish.AnimViewer.Launch";
        public static bool LaunchRequested { get => SessionState.GetBool(LaunchKey, false); set => SessionState.SetBool(LaunchKey, value); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoStart()
        {
            if (!LaunchRequested) return;
            LaunchRequested = false;
            // A cena vazia não tem sol: sem luz o modelo sairia preto.
            var sun = new GameObject("Sol").AddComponent<Light>();
            sun.type = LightType.Directional; sun.intensity = 1.1f; sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            var viewer = UI.PangeaScreen.Spawn<UI.AnimViewerScreen>("AnimViewerScreen");
            viewer.OnBack = () => EditorApplication.isPlaying = false;
        }
    }
}
#endif
