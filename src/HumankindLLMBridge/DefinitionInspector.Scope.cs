using System;
using Amplitude.Mercury.Data.Simulation;
using HumankindArena.PlayerScope;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class DefinitionInspector
    {
        private static AIEmpire FindViewerEmpire(AIGameSnapshot game, int empireIndex)
        {
            try
            {
                var empires = game.MajorEmpires;
                for (int i = 0; i < empires.Length; i++)
                    if (empires[i] != null && empires[i].EmpireIndex == empireIndex) return empires[i];
            }
            catch { CaptureDiagnostics.Unavailable(); /* fail closed: caller reports NoViewerContext/SandboxUnavailable */ }
            return null;
        }

        // The native tooltip gets the exact definition supplied by the
        // construction row. A blocked ceremony can still have a visible card.
        private static RepeatableDefinition VisibleCeremony(AIEmpire viewer, ulong city, string name)
        {
            if (viewer?.Settlements == null || city == 0 || string.IsNullOrEmpty(name)) return null;
            RepeatableDefinition found = null;
            bool matched = false;
            foreach (var s in viewer.Settlements)
            {
                if (s == null || (ulong)s.SimulationEntityGUID != city) continue;
                if (matched || s.Empire?.EmpireIndex != viewer.EmpireIndex || s.AvailableConstructions == null)
                    return null;
                matched = true;
                foreach (var row in s.AvailableConstructions)
                {
                    if (!(row.ConstructibleDefinition is RepeatableDefinition item) ||
                        !string.Equals(item.Name.ToString(), name, StringComparison.Ordinal)) continue;
                    int peer = row.ProviderEmpireIndex;
                    if (peer < -1) continue;
                    if (peer >= 0 && peer != viewer.EmpireIndex)
                    {
                        var peers = viewer.EmbassiesByEmpireIndex;
                        var embassy = peers != null && peer < peers.Length ? peers[peer] : null;
                        if (embassy == null || (embassy.OtherEmpire != null && embassy.OtherEmpire.EmpireIndex != peer) ||
                            !DiplomaticViewerRules.BoundContact(viewer.EmpireIndex, peer, embassy.OwnerEmpireIndex,
                                embassy.OtherEmpireIndex, embassy.IsKnown) || DiplomacyRelationFacts.FullyKnown(embassy) != true)
                            continue;
                    }
                    if (found != null) return null;
                    found = item;
                }
            }
            return found;
        }

        private static bool ViewerOwnsSettlement(AIEmpire viewer, ulong settlementGuid)
        {
            if (viewer == null || settlementGuid == 0UL) return false;
            try
            {
                var settlements = viewer.Settlements;
                if (settlements == null) return false;
                for (int i = 0; i < settlements.Length; i++)
                {
                    var settlement = settlements[i];
                    if (settlement == null || (ulong)settlement.SimulationEntityGUID != settlementGuid) continue;
                    // A transfer can complete between the AI snapshot and tooltip evaluation.
                    return settlement.Empire?.EmpireIndex == viewer.EmpireIndex &&
                        CompleteHumanStateExtractor.OwnsLiveSettlement(
                            SandboxAccess.TryGetSimulationEntity(settlementGuid),
                            SandboxAccess.TryGetSimMajorEmpire(viewer.EmpireIndex));
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* fail closed: unreadable viewer data means "not owned" */ }
            return false;
        }
    }
}
