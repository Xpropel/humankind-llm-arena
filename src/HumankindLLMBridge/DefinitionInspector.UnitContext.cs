using System;
using System.Collections.Generic;
using System.Globalization;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;
using AIUnitData = Amplitude.Mercury.Interop.AI.Data.Unit;

namespace HumankindLLMBridge
{
    internal static partial class DefinitionInspector
    {
        // v0.6.5 (EFF-001): viewer-owned unit INSTANCE context (own army -> matching unit GUID only).
        private static bool TryPrepareUnitInstance(
            PrepareResult result, AIEmpire viewer, string canonicalType,
            DefinitionDatabaseResolver.ResolvedDefinition resolved, string contextArmyId, string contextUnitId)
        {
            if (!string.Equals(canonicalType, DefinitionInspectionCodes.DefinitionTypeUnit, StringComparison.Ordinal))
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonUnsupported;
                result.FailureMessage = "contextArmyId is only evaluated for definitionType=unit (your own unit instance); remove it for definitionType=" + canonicalType + ".";
                return false;
            }
            if (!TryParseEntityGuid(contextArmyId, out ulong armyGuid))
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonContextNotOwned;
                result.FailureMessage = "contextArmyId '" + contextArmyId + "' is not a valid simulation entity id.";
                return false;
            }
            if (!(resolved.Definition is UnitDefinition))
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
                result.FailureMessage = "contextArmyId requires a UnitDefinition; '" + resolved.ResolvedName + "' is not a unit. Use definitionType=unit with the unit DefinitionName and your army's contextArmyId.";
                return false;
            }
            AIArmy army = FindViewerArmy(viewer, armyGuid);
            if (army == null)
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonContextNotOwned;
                result.FailureMessage = "Use an army GUID from your own view_panel(tab=\"military\").";
                return false;
            }
            ulong requested = 0UL;
            bool exact = !string.IsNullOrWhiteSpace(contextUnitId);
            if (exact && !TryParseEntityGuid(contextUnitId, out requested))
            {
                result.FailureReason = DefinitionInspectionCodes.FailureReasonContextNotOwned;
                return false;
            }
            if (!TryFindUnitInstance(army, resolved.ResolvedName, requested, out ulong unitGuid, out int matches, out string unitNames))
            {
                if (exact)
                {
                    result.FailureReason = DefinitionInspectionCodes.FailureReasonContextNotOwned;
                    result.FailureMessage = "Select a matching unit from your current army roster.";
                    return false;
                }
                result.FailureReason = DefinitionInspectionCodes.FailureReasonDefinitionNotFound;
                result.FailureMessage = "Your army " + armyGuid.ToString(CultureInfo.InvariantCulture) + " contains no '" + resolved.ResolvedName + "' unit. Units in that army: " + unitNames;
                return false;
            }
            if (matches > 1)
                DefinitionResponse.AddWarning(result.Warnings,
                    "MultipleMatchingUnitsInArmy: " + matches + " own units match; showing the first instance (" + unitGuid + "). Select contextUnitId for a specific unit.");
            result.HasArmyContext = true;
            result.ContextArmyGuid = armyGuid;
            result.UnitInstanceGuid = new SimulationEntityGUID(unitGuid);
            return true;
        }

        private static AIArmy FindViewerArmy(AIEmpire viewer, ulong armyGuid)
        {
            try
            {
                AIArmy[] armies = viewer == null ? null : viewer.Armies;
                if (armies == null) return null;
                for (int i = 0; i < armies.Length; i++)
                {
                    if (armies[i] != null && armies[i].EmpireIndex == viewer.EmpireIndex &&
                        (ulong)armies[i].SimulationEntityGUID == armyGuid && SandboxAccess.IsArmyLiveInSandbox(armyGuid)) return armies[i];
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* fail closed: unreadable viewer data means "not owned" */ }
            return null;
        }

        private static bool TryFindUnitInstance(AIArmy army, string definitionName, ulong requested, out ulong unitGuid, out int matches, out string unitNames)
        {
            unitGuid = 0UL;
            matches = 0;
            var names = new List<string>();
            try
            {
                AIUnitData[] units = army == null ? null : army.Units;
                if (units != null)
                {
                    for (int i = 0; i < units.Length; i++)
                    {
                        AIUnitData unit = units[i];
                        if (unit.UnitDefinition == null) continue;
                        string name = DefinitionDatabaseResolver.GetElementName(unit.UnitDefinition, string.Empty);
                        if (names.Count < 6 && !names.Contains(name)) names.Add(name);
                        if (!string.Equals(name, definitionName, StringComparison.OrdinalIgnoreCase)) continue;
                        ulong id = unit.SimulationEntityGUID;
                        if (id == 0 || (requested != 0 && id != requested)) continue;
                        if (matches == 0) unitGuid = id;
                        matches++;
                    }
                }
            }
            catch { matches = 0; unitGuid = 0; }
            unitNames = names.Count == 0 ? "(none)" : string.Join(", ", names.ToArray());
            if (matches == 0 || (requested != 0 && matches != 1)) return false;
            return CompleteHumanStateExtractor.HasLiveOwnUnit(army.EmpireIndex, army.SimulationEntityGUID, unitGuid, definitionName);
        }
    }
}
