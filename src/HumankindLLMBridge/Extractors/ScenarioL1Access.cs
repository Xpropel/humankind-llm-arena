using System;
using System.Reflection;
using Amplitude.Mercury.Data.Scenario;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Sandbox;
using HarmonyLib;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Synchronous L1 reader for <c>Sandbox.ScenarioController.ScenarioDefinition</c>
    /// (matching <c>SocietyBannerFacts.cs</c> and avoiding 1Hz <c>ScenarioSnapshot.PresentationData</c>
    /// lag in ZeroRender), with <c>Amplitude.Mercury.UI.Helpers.ScenarioUtils</c> strictly as
    /// guarded fallback when L1 ScenarioController is unavailable.
    /// </summary>
    internal static class ScenarioL1Access
    {
        private static readonly Type SandboxType = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo FiScenarioCtrl = SandboxType == null
            ? null
            : AccessTools.Field(SandboxType, "ScenarioController");
        private static readonly FieldInfo FiScenarioDef = FiScenarioCtrl == null
            ? null
            : AccessTools.Field(FiScenarioCtrl.FieldType, "ScenarioDefinition");

        private static readonly Type UiScenarioUtils = AccessTools.TypeByName("Amplitude.Mercury.UI.Helpers.ScenarioUtils");
        private static readonly PropertyInfo PiUiCompetitiveDeeds = UiScenarioUtils == null
            ? null
            : AccessTools.Property(UiScenarioUtils, "AreCompetitiveDeedsEnabled");
        private static readonly PropertyInfo PiUiAffinities = UiScenarioUtils == null
            ? null
            : AccessTools.Property(UiScenarioUtils, "AreAffinitiesEnabled");
        private static readonly PropertyInfo PiUiTechnologies = UiScenarioUtils == null
            ? null
            : AccessTools.Property(UiScenarioUtils, "AreTechnologiesEnabled");
        private static readonly PropertyInfo PiUiCivics = UiScenarioUtils == null
            ? null
            : AccessTools.Property(UiScenarioUtils, "AreCivicsEnabled");
        private static readonly MethodInfo MiUiIsActionEnabled = UiScenarioUtils == null
            ? null
            : AccessTools.Method(UiScenarioUtils, "IsActionEnabled", new[] { typeof(ActionType) });
        private static readonly MethodInfo MiUiIsArmyActionEnabled = UiScenarioUtils == null
            ? null
            : AccessTools.Method(UiScenarioUtils, "IsArmyActionEnabled", new[] { typeof(ArmyActionType) });

        internal static bool TryGetScenarioDefinition(out GameScenarioDefinition definition)
        {
            definition = null;
            if (!SandboxManager.IsStarted || FiScenarioCtrl == null || FiScenarioDef == null)
                return false;
            try
            {
                object ctrl = FiScenarioCtrl.GetValue(null);
                if (ctrl == null)
                    return false;
                definition = FiScenarioDef.GetValue(ctrl) as GameScenarioDefinition;
                // A null definition is an unavailable L1 read, not a scenario in which every
                // system is enabled.  Returning true here used to turn a missing scenario
                // object into affirmative buyout/technology/civic/action gates.
                return definition != null;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        // Exact IL mirror of GameUtils.TryGetActionTypeFromArmyActionType.
        internal static bool TryMapArmyActionToActionType(ArmyActionType armyAction, out ActionType actionType)
        {
            switch (armyAction)
            {
                case ArmyActionType.Ransack:
                    actionType = ActionType.Ransack;
                    return true;
                case ArmyActionType.Siege:
                    actionType = ActionType.Siege;
                    return true;
                case ArmyActionType.CreateCamp:
                    actionType = ActionType.CreateCamp;
                    return true;
                case ArmyActionType.FoundCity:
                case ArmyActionType.FoundCityWithSettler:
                    actionType = ActionType.CreateCity;
                    return true;
                case ArmyActionType.RentArmy:
                    actionType = ActionType.RentArmy;
                    return true;
                case ArmyActionType.CutForest:
                    actionType = ActionType.CuttingForest;
                    return true;
                case ArmyActionType.StealTerritory:
                    actionType = ActionType.ArmyStealTerritory;
                    return true;
                default:
                    actionType = ActionType.Count;
                    return false;
            }
        }

        internal static bool? AreCompetitiveDeedsEnabled()
        {
            if (TryGetScenarioDefinition(out GameScenarioDefinition def))
                return def.WorldDeedSettings.EnableWorldDeeds;
            try { return PiUiCompetitiveDeeds?.GetValue(null, null) as bool?; }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static bool? AreAffinitiesEnabled()
        {
            if (TryGetScenarioDefinition(out GameScenarioDefinition def))
                return def.FactionSettings.EnableAffinities;
            try { return PiUiAffinities?.GetValue(null, null) as bool?; }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static bool? AreTechnologiesEnabled()
        {
            if (TryGetScenarioDefinition(out GameScenarioDefinition def))
                return def.TechnologySettings.EnableTechnology;
            try { return PiUiTechnologies?.GetValue(null, null) as bool?; }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static bool? AreCivicsEnabled()
        {
            if (TryGetScenarioDefinition(out GameScenarioDefinition def))
                return def.IdeologySettings.EnableIdeologicalAxes && def.CivicsSettings.EnableCivics;
            try { return PiUiCivics?.GetValue(null, null) as bool?; }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static bool? IsActionEnabled(ActionType actionType)
        {
            if (TryGetScenarioDefinition(out GameScenarioDefinition def))
                return def.ActionSettings.IsActionValid(actionType);
            try { return MiUiIsActionEnabled?.Invoke(null, new object[] { actionType }) as bool?; }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static bool TryIsArmyActionEnabled(ArmyActionType armyAction, out bool enabled)
        {
            enabled = false;
            if (!TryGetScenarioDefinition(out GameScenarioDefinition def))
                return false;
            if (!TryMapArmyActionToActionType(armyAction, out ActionType mapped))
            {
                // An enum value with no exact ActionType mapping is not evidence that
                // the scenario permits the action. Let the guarded UI helper decide,
                // or fail closed when that helper is unavailable.
                enabled = false;
                return false;
            }
            enabled = def.ActionSettings.IsActionValid(mapped);
            return true;
        }

        internal static bool IsArmyActionEnabled(ArmyActionType armyAction)
        {
            if (TryIsArmyActionEnabled(armyAction, out bool l1Enabled))
                return l1Enabled;
            if (MiUiIsArmyActionEnabled == null)
                return false;
            try { return MiUiIsArmyActionEnabled.Invoke(null, new object[] { armyAction }) is bool ok && ok; }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }
    }
}
