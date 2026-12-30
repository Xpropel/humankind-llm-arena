using System.Collections.Generic;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Retain the actual project type. The player UI exposes only city participation.
        private static void BindOwnProjectType(WondersAndProjectsState wp, int viewer,
            List<SandboxWondersL1Access.EwcL1View> rows)
        {
            if (viewer < 0 || rows == null) return;
            foreach (var project in wp.EmpireWideConstructions)
            {
                if (project.EmpireIndex != viewer || !project.IsAllocated || project.PoolAllocationIndex < 0) continue;
                foreach (var row in rows)
                {
                    if (row.EmpireIndex != viewer || row.PoolAllocationIndex != project.PoolAllocationIndex ||
                        row.DefinitionName != project.DefinitionName || row.TileIndex != project.TileIndex ||
                        row.Definition == null || row.StatusRaw < 0) continue;
                    var status = (EmpireWideConstructionStatuses)row.StatusRaw;
                    if (!System.Enum.IsDefined(typeof(EmpireWideConstructionStatuses), status)) continue;
                    project.IsArtificialWonder = row.Definition is ArtificialWonderDefinition;
                    if (row.IsInConstruction && row.ParticipationDefinitionName==project.ParticipationDefinitionName)
                        project.ProjectReference = SharedProjectExit.Bind(SnapshotSyncHook.CacheKey,viewer,row.PoolAllocationIndex,
                            row.TileIndex,row.DefinitionName,row.ParticipationDefinitionName);
                    break;
                }
            }
        }
    }
}
