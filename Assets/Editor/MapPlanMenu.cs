using UnityEditor;

namespace PangeaSkirmish.Editor
{
    /// <summary>Menu "Mapa do Sandbox": força uma planta de batalha (BattlePlan) para testar; "Sortear" volta ao normal.</summary>
    internal static class MapPlanMenu
    {
        private const string Root = PangeaMenu.Project + "Mapa do Sandbox/";

        [MenuItem(Root + "Sortear")] private static void SetNone() => MapPlanChoice.Forced = PlanKind.None;
        [MenuItem(Root + "Sortear", true)] private static bool CheckNone() { Menu.SetChecked(Root + "Sortear", MapPlanChoice.Forced == PlanKind.None); return true; }

        [MenuItem(Root + "Clareira do Marco")] private static void SetClearing() => MapPlanChoice.Forced = PlanKind.Clearing;
        [MenuItem(Root + "Clareira do Marco", true)] private static bool CheckClearing() { Menu.SetChecked(Root + "Clareira do Marco", MapPlanChoice.Forced == PlanKind.Clearing); return true; }

        [MenuItem(Root + "Duas Margens")] private static void SetTwoBanks() => MapPlanChoice.Forced = PlanKind.TwoBanks;
        [MenuItem(Root + "Duas Margens", true)] private static bool CheckTwoBanks() { Menu.SetChecked(Root + "Duas Margens", MapPlanChoice.Forced == PlanKind.TwoBanks); return true; }

        [MenuItem(Root + "Portão")] private static void SetGate() => MapPlanChoice.Forced = PlanKind.Gate;
        [MenuItem(Root + "Portão", true)] private static bool CheckGate() { Menu.SetChecked(Root + "Portão", MapPlanChoice.Forced == PlanKind.Gate); return true; }

        [MenuItem(Root + "Três Trilhas")] private static void SetThreeTrails() => MapPlanChoice.Forced = PlanKind.ThreeTrails;
        [MenuItem(Root + "Três Trilhas", true)] private static bool CheckThreeTrails() { Menu.SetChecked(Root + "Três Trilhas", MapPlanChoice.Forced == PlanKind.ThreeTrails); return true; }

        [MenuItem(Root + "Ilhas de Cobertura")] private static void SetIslands() => MapPlanChoice.Forced = PlanKind.Islands;
        [MenuItem(Root + "Ilhas de Cobertura", true)] private static bool CheckIslands() { Menu.SetChecked(Root + "Ilhas de Cobertura", MapPlanChoice.Forced == PlanKind.Islands); return true; }

        [MenuItem(Root + "Roda")] private static void SetWheel() => MapPlanChoice.Forced = PlanKind.Wheel;
        [MenuItem(Root + "Roda", true)] private static bool CheckWheel() { Menu.SetChecked(Root + "Roda", MapPlanChoice.Forced == PlanKind.Wheel); return true; }

        [MenuItem(Root + "Covil")] private static void SetDen() => MapPlanChoice.Forced = PlanKind.Den;
        [MenuItem(Root + "Covil", true)] private static bool CheckDen() { Menu.SetChecked(Root + "Covil", MapPlanChoice.Forced == PlanKind.Den); return true; }
    }
}
