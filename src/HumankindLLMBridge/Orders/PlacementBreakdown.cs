using System;
using Math = System.Math;
using Amplitude;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // An additional read-only request only for a selected, engine-valid placement. Do not enqueue
        // a request for every candidate or substitute PreviousFimsOnTile when the tooltip is unavailable.
        private static void TryReadPlacementBreakdown(int viewer, DistrictPlacementPreviewRequestDto preview,
            DistrictPlacementOptionDto tile, int timeoutMs)
        {
            var request = new RequestDistrictPlacementBreakdown
            {
                SettlementGUID = new SimulationEntityGUID(preview.SettlementGuid),
                ExtensionDefinition = new StaticString(preview.DistrictDefinitionName.Trim()),
                TileIndex = tile.TileIndex
            };
            bool StillOwnedCore() =>
                PlacementOwner(viewer, preview) != null && OwnSite(viewer, preview.SettlementGuid, tile.TileIndex);
            bool StillOwned() => CityRead.Locked(StillOwnedCore);

            if (!PreviewLockRetry.TryReadPlayerRequestWithRetry(request,preview.Scope.Turn,preview.Scope.Load,
                StillOwned,out var status,out _,timeoutMs,waitForDispatchMutex:true))
            {
                tile.BreakdownRequestStatus = status;
                return;
            }
            if (request.TileIndex != tile.TileIndex || (ulong)request.SettlementGUID != preview.SettlementGuid ||
                request.ExtensionDefinition.ToString() != preview.DistrictDefinitionName)
            {
                tile.BreakdownRequestStatus = "Stale";
                return;
            }
            if (!PreviewLockRetry.TryWorkerLocked(StillOwnedCore,out bool ownBusy,preview.Scope.Load,maxElapsedMs:timeoutMs))
            {
                tile.BreakdownRequestStatus = ownBusy ? "DispatchUnavailable" : "Stale";
                return;
            }
            tile.BreakdownRequestStatus = status;
            tile.BreakdownFailureFlags = NativeFlags.Describe(request.FailureFlags);
            if (request.FailureFlags != RequestDistrictPlacementBreakdown.RequestDistrictPlacementBreakdownFailureFlags.None) return;

            // IL-verified seat-safe outputs from RequestDistrictPlacementBreakdown:
            // DistrictGain comes from FillExtensionDistrictDefinitionGain and SynergieOnDistrictGain /
            // SynergieOnNeighbourGain come from FillSynergyGainWithNeighbours (observer = Settlement.Empire).
            // All three preserve PublicOrder stability delta via MapFimsPublic.
            tile.BreakdownDistrictGain = CompleteHumanStateExtractor.MapFimsPublic(request.DistrictGain);
            tile.SynergyOnDistrictGain = CompleteHumanStateExtractor.MapFimsPublic(request.SynergieOnDistrictGain);
            tile.SynergyOnNeighbourGain = CompleteHumanStateExtractor.MapFimsPublic(request.SynergieOnNeighbourGain);

            // The primary projection already captured exploitation and overbuild on
            // the game thread. A delayed callback must not mutate a published tile.
            // Only the optional detection read needs an additional district identity.
            ulong Replacement()
            {
                if (string.IsNullOrEmpty(tile.OverbuiltDistrictDefinitionName))return 0;
                var city=PlacementOwner(viewer,preview);
                if(city?.Districts==null || !OwnSite(viewer,preview.SettlementGuid,tile.TileIndex))return 0;
                ulong found=0;
                foreach(var district in city.Districts)
                {
                    if(district.TileIndex!=tile.TileIndex || district.DistrictType!=Amplitude.Mercury.Simulation.DistrictTypes.Extension)continue;
                    if(found!=0 || district.ConstructibleDefinition==null ||
                       district.ConstructibleDefinition.Name.ToString()!=tile.OverbuiltDistrictDefinitionName ||
                       (ulong)district.SimulationEntityGUID==0)return 0;
                    found=district.SimulationEntityGUID;
                }
                return found;
            }
            ulong overbuiltDistrictGuid=0;
            if(!string.IsNullOrEmpty(tile.OverbuiltDistrictDefinitionName) &&
                PreviewLockRetry.TryWorkerLocked(()=> (overbuiltDistrictGuid=Replacement())!=0,
                    out _,preview.Scope.Load,maxElapsedMs:timeoutMs))
            {
                var propEval=new DistrictPropertiesEvaluation();
                var propReq=new RequestDistrictPropertiesEvaluation
                {
                    DistrictGuid=new SimulationEntityGUID(overbuiltDistrictGuid),
                    DistrictProperties=propEval
                };
                bool SameDistrictCore()=>Replacement()==overbuiltDistrictGuid;
                bool SameDistrict()=>CityRead.Locked(SameDistrictCore);
                int propTimeoutMs=Math.Min(timeoutMs,MainThreadWork.DefaultTimeoutMs);
                if (PreviewLockRetry.TryReadPlayerRequestWithRetry(propReq,preview.Scope.Turn,preview.Scope.Load,
                    SameDistrict,out _,out _,propTimeoutMs,waitForDispatchMutex:true) &&
                    (ulong)propReq.DistrictGuid==overbuiltDistrictGuid &&
                    PreviewLockRetry.TryWorkerLocked(SameDistrictCore,out _,preview.Scope.Load,maxElapsedMs:propTimeoutMs))
                {
                    decimal? exactDet=NativeValue.Exact(propEval.Detection);
                    if (exactDet.HasValue)
                    {
                        tile.OverbuiltDistrictLostStealthDetectionExact=exactDet;
                        if (tile.OverbuiltDistrictLostFims!=null)
                            tile.OverbuiltDistrictLostFims.StealthDetection=NativeValue.Number(propEval.Detection);
                    }
                }
            }

            tile.HasExactEngineBreakdown = tile.BreakdownDistrictGain != null;
        }
    }
}
