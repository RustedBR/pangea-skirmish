#if UNITY_EDITOR
using UnityEditor;
#endif

namespace PangeaSkirmish
{
    /// <summary>
    /// Planta escolhida para o Sandbox (menu do Esc → "Trocar mapa", ou o menu do editor); None = sorteada. No editor sobrevive a sair do
    /// Play; no jogo, vale até fechar.
    /// </summary>
    public static class MapPlanChoice
    {
#if UNITY_EDITOR
        private const string Key = "PangeaSkirmish.MapPlan";
        public static PlanKind Forced { get => (PlanKind)SessionState.GetInt(Key, 0); set => SessionState.SetInt(Key, (int)value); }
#else
        public static PlanKind Forced { get; set; }
#endif
    }
}
