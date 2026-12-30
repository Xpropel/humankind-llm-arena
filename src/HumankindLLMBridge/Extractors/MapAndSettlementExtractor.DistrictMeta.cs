using System;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.Simulation.Prerequisites;
using Amplitude.Mercury.Data.World;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static DistrictCompleteState PopulateDistrictDefinitionMetadata(
            DistrictCompleteState dto, ConstructibleDefinition def)
        {
            if (dto == null || def == null) return dto;
            dto.ConstructibleType = def.ConstructibleType.ToString();
            var district = def as DistrictDefinition;
            if (district != null)
            {
                dto.IsHolySite = district.IsHolySite;
                dto.ExtractorPoiConstraint = district.PointOfInterestPrerequisite.Constraint.ToString();
            }
            var ext = def as ExtensionDistrictDefinition;
            if (ext != null)
            {
                dto.ExtractResource = ext.ExtractResource;
                dto.IsWondrous = ext.IsWondrous;
            }
            dto.ExtractorResourceName = ResolveExtractorResourceName(district, ext);
            return dto;
        }

        private static ConstructibleDefinition ResolveEffectiveDistrictDefinition(ConstructibleDefinition def)
        {
            if (def == null || def is DistrictDefinition) return def;
            var participation = def as EmpireWideConstructionParticipationDefinition;
            if (participation == null) return def;
            StaticString parentName = participation.EmpireWideConstructionReference.ElementName;
            if (StaticString.IsNullOrEmpty(parentName)) return def;
            try
            {
                var catalog = AISnapshots.Data?.ConstructibleDataPerName;
                if (catalog != null && catalog.TryGetValue(parentName, out var row) && row.Definition != null)
                    return row.Definition;
            }
            catch { CaptureDiagnostics.Unavailable(); }
            try
            {
                var db = Databases.GetDatabase<ConstructibleDefinition>(false);
                if (db != null && db.TryGetValue(parentName, out var parentDef) && parentDef != null)
                    return parentDef;
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return def;
        }

        private static AvailableConstructionDto PopulateAvailableConstructionMetadata(
            AvailableConstructionDto dto, ConstructibleDefinition def)
        {
            if (dto == null || def == null) return dto;
            ConstructibleDefinition resolved = ResolveEffectiveDistrictDefinition(def);
            var district = resolved as DistrictDefinition;
            if (district != null)
            {
                dto.IsHolySite = district.IsHolySite;
                dto.ExtractorPoiConstraint = district.PointOfInterestPrerequisite.Constraint.ToString();
            }
            var ext = resolved as ExtensionDistrictDefinition;
            if (ext != null)
            {
                dto.ExtractResource = ext.ExtractResource;
                dto.IsWondrous = ext.IsWondrous;
            }
            dto.ExtractorResourceName = ResolveExtractorResourceName(district, ext);
            return dto;
        }

        private static void PopulateEmpireWideConstructionMetadata(
            EmpireWideConstructionDto dto, ConstructibleDefinition def)
        {
            if (dto == null || def == null) return;
            dto.ConstructibleType = def.ConstructibleType.ToString();
            var district = def as DistrictDefinition;
            if (district != null)
                dto.IsHolySite = district.IsHolySite;
        }

        private static string ResolveExtractorResourceName(DistrictDefinition district, ExtensionDistrictDefinition ext)
        {
            if (ext != null && ext.IsWondrous && ext.WondrousResourceType != ResourceType.Count)
            {
                string raw = ext.WondrousResourceType.ToString();
                string ledger = ResourceAliases.LedgerName(raw);
                if (!string.IsNullOrEmpty(ledger))
                    return ledger;
                try
                {
                    var resDb = Databases.GetDatabase<ResourceDefinition>(false);
                    if (resDb != null)
                    {
                        foreach (var resDef in resDb)
                        {
                            if (resDef != null && resDef.ResourceType == ext.WondrousResourceType &&
                                !StaticString.IsNullOrEmpty(resDef.Name))
                                return resDef.Name.ToString();
                        }
                    }
                }
                catch { CaptureDiagnostics.Unavailable(); }
                return raw;
            }

            if (district != null &&
                district.PointOfInterestPrerequisite.Constraint == PointOfInterestPrerequisite.POIConstraint.Authorized)
            {
                StaticString[] poiNames = district.PointOfInterestPrerequisite.PointOfInterestNames;
                if (poiNames != null && poiNames.Length == 1 && !StaticString.IsNullOrEmpty(poiNames[0]))
                {
                    try
                    {
                        var poiDb = Databases.GetDatabase<PointOfInterestDefinition>(false);
                        if (poiDb != null && poiDb.TryGetValue(poiNames[0], out var poiDef) &&
                            poiDef is ResourceDepositDefinition depositDef)
                        {
                            if (depositDef.ResourceDefinition != null &&
                                !StaticString.IsNullOrEmpty(depositDef.ResourceDefinition.Name))
                                return depositDef.ResourceDefinition.Name.ToString();
                            if (!StaticString.IsNullOrEmpty(depositDef.ResourceDefinitionReference.ElementName))
                                return depositDef.ResourceDefinitionReference.ElementName.ToString();
                        }
                    }
                    catch { CaptureDiagnostics.Unavailable(); }

                    string poiKey = poiNames[0].ToString();
                    if (poiKey.StartsWith("POI_ResourceDeposit", StringComparison.OrdinalIgnoreCase))
                    {
                        string ledger = ResourceAliases.LedgerName(poiKey);
                        if (!string.IsNullOrEmpty(ledger))
                            return ledger;
                    }
                }
            }

            return null;
        }
    }
}
