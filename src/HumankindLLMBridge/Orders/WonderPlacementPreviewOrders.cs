using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using HumankindArena.Contracts;
using Math = System.Math;
using Stopwatch = System.Diagnostics.Stopwatch;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 2 (P0-B): read-only wonder / empire-wide-construction placement preview.
    ///
    /// Runs the exact engine evaluation the human placement cursor uses:
    /// <c>SandboxManager.PostAndTrackRequest(RequestEmpireWideConstructionPlacement)</c> ->
    /// <c>Sandbox.ProcessEmpireWideConstructionPlacement</c> ->
    /// <c>SimulationEvaluator.EvaluateEmpireWideConstructionPlacement</c> (returns
    /// <c>DistrictPlacementEvaluation.ValidTiles/ValidTileCount/ExclusionRadius</c>).
    /// The player cursor initializes an empty selection when no city is under it.
    /// Only a named city menu entry may reach the evaluator here.
    ///
    /// Strictly viewer-only: the caller passes one empire index (its own); returned tiles are additionally FoW-gated
    /// and only that empire's settlements are ever reported. The engine's batch-debug predicate
    /// <c>CanEmpireBuildEmpireWideConstructionAtVerbose</c> is deliberately NOT used (it spams engine error logs).
    /// </summary>
    internal static class WonderPlacementPreviewOrders
    {
        private const int TransientDispatchRetryCount = PreviewLockRetry.DefaultMaxAttempts;
        private const int TransientDispatchRetryDelayMs = PreviewLockRetry.DefaultRetryDelayMs;
        /// <summary>
        /// Async entry point used by the bridge HTTP route
        /// <c>POST /api/v1/empires/{empireIndex}/wonder-placement-preview</c>.
        /// Never throws; returns a fail-closed <see cref="WonderPlacementPreviewDto"/> on any failure.
        /// </summary>
        public static Task<WonderPlacementPreviewDto> TryPreviewAsync(int empireIndex, WonderPlacementPreviewRequestDto request)
        {
            return Task.Run(() => PreviewWonderPlacement(empireIndex, request));
        }

        /// <summary>Synchronous variant (same semantics; kept for callers that already run on a worker thread).</summary>
        public static WonderPlacementPreviewDto TryPreview(int empireIndex, WonderPlacementPreviewRequestDto request)
        {
            return PreviewWonderPlacement(empireIndex, request);
        }

        /// <summary>
        /// Evaluates the engine-valid placement tiles of one wonder / empire-wide construction for one empire.
        /// The target must identify one viewer-owned settlement.
        /// </summary>
        public static WonderPlacementPreviewDto PreviewWonderPlacement(int empireIndex, WonderPlacementPreviewRequestDto request)
        {
            var response = new WonderPlacementPreviewDto
            {
                EmpireIndex = empireIndex,
                SettlementGuid = request != null && request.SettlementGuid.HasValue ? request.SettlementGuid.Value : 0UL
            };
            if (!SandboxManager.IsStarted)
            {
                response.Message = "Sandbox not started.";
                response.Warnings.Add("SandboxNotStarted");
                return response;
            }
            if (request?.ExpectedTurn==null || !request.SettlementGuid.HasValue || request.SettlementGuid.Value==0 ||
                !SnapshotSyncHook.MatchesLoad(request.LoadId))
            {
                response.Message="Select a current game, turn, and settlement scope.";
                return response;
            }
            response.Turn=request.ExpectedTurn;
            response.LoadId=request.LoadId;
            ulong scope=request.SettlementGuid.Value;
            if (string.IsNullOrWhiteSpace(request.DefinitionName))
            {
                response.Message = "Missing definitionName.";
                response.Warnings.Add("MissingDefinitionName");
                return response;
            }
            if (empireIndex < 0)
            {
                response.Message = "Invalid empireIndex.";
                response.Warnings.Add("InvalidEmpireIndex");
                return response;
            }

            string definitionName=request.DefinitionName.Trim();
            response.DefinitionName=definitionName;
            bool Current()
            {
                var latest=FindMajorEmpire(AISnapshots.Game,empireIndex);
                return latest?.Settlements!=null && AISnapshots.Game.Turn==request.ExpectedTurn &&
                    SnapshotSyncHook.MatchesLoad(request.LoadId) &&
                    HasCursorSelection(latest,scope,definitionName);
            }

            var evaluation = new DistrictPlacementEvaluation();
            var engineRequest = new RequestEmpireWideConstructionPlacement
            {
                EmpireIndex = empireIndex,
                SettlementGuid = scope,
                Construction = new StaticString(definitionName),
                Evaluation = evaluation
            };

            const int timeoutMs = MainThreadWork.DefaultTimeoutMs;
            // PlayerRequest.Read can also fail before a ticket is published, after entering the callback.
            var dispatchClock = Stopwatch.StartNew();
            bool checkedSelection = false;
            bool Prepare()
            {
                Volatile.Write(ref checkedSelection, true);
                bool selected = CityRead.Locked(Current, out bool mutexBusy);
                if (mutexBusy) Volatile.Write(ref checkedSelection, false);
                return selected && dispatchClock.ElapsedMilliseconds < timeoutMs;
            }
            string status;
            bool completed = PreviewLockRetry.TryReadPlayerRequestWithRetry(
                engineRequest, request.ExpectedTurn.Value, request.LoadId,
                Prepare, out status, out bool dispatchBusy, timeoutMs,
                TransientDispatchRetryCount, TransientDispatchRetryDelayMs, waitForDispatchMutex: true);
            if (!completed && dispatchBusy && status == "Unavailable") status = "DispatchUnavailable";
            if (dispatchClock.ElapsedMilliseconds >= timeoutMs)
                return FailedProjectReply(response,"Timeout");
            if (!completed && status == "DispatchUnavailable")
            {
                if (!SnapshotSyncHook.MatchesLoad(request.LoadId)) status = "Stale";
                else if (Volatile.Read(ref checkedSelection)) status = "Incomplete";
            }
            response.RequestStatus=status;
            if (!completed || engineRequest.EmpireIndex!=empireIndex || engineRequest.SettlementGuid!=scope ||
                engineRequest.Construction.ToString()!=definitionName || engineRequest.Evaluation==null)
            {
                response.Message="Placement request unavailable or stale.";
                return response;
            }
            evaluation=engineRequest.Evaluation;
            int totalValidTiles=evaluation.ValidTileCount;
            var validTiles=evaluation.ValidTiles;
            if(totalValidTiles<0 || totalValidTiles>(validTiles?.Length??0))
                return FailedProjectReply(response,"Incomplete");
            bool enteredProjection = false;
            bool Project()
            {
                Volatile.Write(ref enteredProjection, true);
                response.ValidTiles.Clear();
                response.ValidTileIndices.Clear();
                response.Warnings.Clear();
                response.PerSettlement.Clear();
                if (!Current())return false;
                var gameSnap=AISnapshots.Game;
                var worldSnap=AISnapshots.World;
                var me=FindMajorEmpire(gameSnap,empireIndex);
                if(worldSnap?.Tiles==null)return false;
                response.ExclusionRadius = SocietyRead.Count(evaluation.ExclusionRadius);
                if (!response.ExclusionRadius.HasValue) return false;
                int exclusionRadius = response.ExclusionRadius.Value;
                var perSettlement = BuildPerSettlementBreakdown(me,scope);
                if (perSettlement == null || perSettlement.Count != 1 || (totalValidTiles > 0 &&
                    (worldSnap.TileInfo == null || worldSnap.TerritoryInfo == null || perSettlement.Count == 0)))
                    return false;
                var seen = new HashSet<int>();
                int[] radiusBuf = null;
                bool omittedForUnseenRadius = false;
                for (int i = 0; i < totalValidTiles; i++)
                {
                    int tileIndex = validTiles[i].TileIndex;
                    if (tileIndex < 0 || tileIndex >= worldSnap.Tiles.Length || tileIndex >= worldSnap.TileInfo.Length ||
                        gameSnap.ExplorationMap==null || tileIndex>=gameSnap.ExplorationMap.Length ||
                        !gameSnap.IsPositionExploredFor(tileIndex, empireIndex)) continue;
                    int territoryIndex = worldSnap.TileInfo[tileIndex].TerritoryIndex;
                    if (territoryIndex < 0 || territoryIndex >= worldSnap.TerritoryInfo.Length) continue;
                    ulong guid = worldSnap.TerritoryInfo[territoryIndex].SettlementGUID;
                    if (!perSettlement.TryGetValue(guid,out var city) || !CompleteHumanStateExtractor.IsVisibleCityPlacement(
                        gameSnap,worldSnap,empireIndex,guid,tileIndex,out int bound) || bound!=territoryIndex) continue;
                    // Close FoW radius oracle: when ExclusionRadius > 0, require center and every tile within
                    // ExclusionRadius to be explored AND live-visible so fogged border enemy infrastructure
                    // cannot leak through silent tile exclusion.
                    if (exclusionRadius > 0 &&
                        CompleteHumanStateExtractor.HasUnseenTileInPlacementRadius(
                            empireIndex, tileIndex, exclusionRadius, gameSnap, worldSnap, ref radiusBuf))
                    {
                        omittedForUnseenRadius = true;
                        continue;
                    }
                    if (!seen.Add(tileIndex)) continue;
                    city.ValidTileCount++;
                    city.ValidTileIndices.Add(tileIndex);
                    var tileInfo=worldSnap.Tiles[tileIndex];
                    var option=new DistrictPlacementOptionDto
                    {
                        TileIndex=tileIndex,Column=tileInfo.WorldPosition.Column,Row=tileInfo.WorldPosition.Row,
                        TerritoryIndex=territoryIndex,
                        RawTileFims=CompleteHumanStateExtractor.MapSafeTileFimsPublic(worldSnap,tileIndex,me)
                    };
                    // The evaluator skips per-tile details when a positive exclusion radius is active.
                    if (response.ExclusionRadius==0)
                        CompleteHumanStateExtractor.PopulateDistrictBreakdownFromValidTile(validTiles[i],option,me,guid,definitionName);
                    response.ValidTiles.Add(option);
                    response.ValidTileIndices.Add(tileIndex);
                }
                // Return the observed native site list. The ranking mixes desktop-only yields.
                response.EngineFimsSortedTileIndices=null;
                if (!Current())return false;
                response.ResultFrame=AISnapshots.Game.SandboxFrame;
                response.ValidTileCount=seen.Count;
                if (seen.Count == 0) response.Warnings.Add("NoValidPlacementTile");
                if (omittedForUnseenRadius) response.Warnings.Add("SomeSitesOmittedForUnseenRadius");
                response.PerSettlement = new List<WonderPlacementSiteDto>(perSettlement.Values);
                response.Message = $"{seen.Count} explored placement site(s) across {perSettlement.Count} own settlement(s).";
                return true;
            }
            // Execute Project() directly on Sandbox.ThreadStart under apiMutex via
            // TryExecuteOnSandboxSyncThread so PopulateDistrictBreakdownFromValidTile runs
            // inline with zero cross-thread hops and zero apiMutex nesting.
            bool projectedRan = false;
            bool projectedReady = false;
            Stopwatch projectClock = Stopwatch.StartNew();
            for (int attempt = 0; attempt <= TransientDispatchRetryCount; attempt++)
            {
                if (attempt > 0)
                {
                    if (projectClock.ElapsedMilliseconds + TransientDispatchRetryDelayMs >= timeoutMs)
                        break;
                    Thread.Sleep(TransientDispatchRetryDelayMs);
                    if (!SnapshotSyncHook.MatchesLoad(request.LoadId))
                        break;
                }
                int remainingMs = timeoutMs - (int)projectClock.ElapsedMilliseconds;
                if (remainingMs <= 0)
                    break;
                projectedReady = false;
                projectedRan = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(Project, out projectedReady, remainingMs);
                if (projectedRan || Volatile.Read(ref enteredProjection) || MainThreadWork.IsInsideDispatchedWork ||
                    projectClock.ElapsedMilliseconds >= timeoutMs)
                    break;
            }
            // The evaluation already ran. Never re-post it to recover an incomplete projection.
            if (projectClock.ElapsedMilliseconds >= timeoutMs)
                return FailedProjectReply(response,"Timeout");
            if (!SnapshotSyncHook.MatchesLoad(response.LoadId) || projectedRan && !projectedReady)
                return FailedProjectReply(response,"Stale");
            if (!projectedRan || !Volatile.Read(ref enteredProjection))
                return FailedProjectReply(response,"Incomplete");
            response.Succeeded = true;
            return response;
        }

        // A failed projection can leave a partial list. Keep only the validated
        // request identity and a status so the reader can reject stale replies.
        private static WonderPlacementPreviewDto FailedProjectReply(WonderPlacementPreviewDto input,string status)
        {
            return new WonderPlacementPreviewDto
            {
                EmpireIndex=input.EmpireIndex, SettlementGuid=input.SettlementGuid,
                DefinitionName=input.DefinitionName, LoadId=input.LoadId, Turn=input.Turn,
                Succeeded=false, RequestStatus=status
            };
        }

        private static AIEmpire FindMajorEmpire(AIGameSnapshot gameSnap, int empireIndex)
        {
            try
            {
                var empires = gameSnap.MajorEmpires;
                for (int i = 0; i < empires.Length; i++)
                {
                    if (empires[i] != null && empires[i].EmpireIndex == empireIndex) return empires[i];
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                // A missing definition never authorizes a different item.
            }
            return null;
        }

        private static bool HasCursorSelection(AIEmpire me,ulong cityGuid,string name)
        {
            if (me?.Settlements==null || cityGuid==0 || string.IsNullOrWhiteSpace(name))return false;
            bool found=false;
            foreach (var city in me.Settlements)
            {
                if (city==null || (ulong)city.SimulationEntityGUID!=cityGuid)continue;
                if (found || city.Empire?.EmpireIndex!=me.EmpireIndex || city.AvailableConstructions==null)return false;
                foreach (var row in city.AvailableConstructions)
                {
                    if (row.ConstructibleDefinition==null || row.ConstructibleDefinition.Name.ToString()!=name)continue;
                    if (found || !(row.ConstructibleDefinition is EmpireWideConstructionDefinition definition) ||
                        !definition.IsPositionable || row.ProviderEmpireIndex < -1 ||
                        row.ProviderEmpireIndex>=0 && row.ProviderEmpireIndex!=me.EmpireIndex)return false;
                    if (definition is ArtificialWonderDefinition wonder &&
                        (!row.IsAvailable || !SandboxWondersL1Access.OwnWonderPlacement(me.EmpireIndex,wonder)))return false;
                    found=true;
                }
                if (!found)return false;
            }
            return found;
        }

        private static Dictionary<ulong, WonderPlacementSiteDto> BuildPerSettlementBreakdown(
            AIEmpire me,
            ulong requestedSettlementGuid)
        {
            var result = new Dictionary<ulong, WonderPlacementSiteDto>();
            try
            {
                if (me?.Settlements == null) return result;
                for (int i = 0; i < me.Settlements.Length; i++)
                {
                    var settlement = me.Settlements[i];
                    if (settlement == null) continue;
                    ulong guid = (ulong)settlement.SimulationEntityGUID;
                    if (guid == 0UL) continue;
                    if (guid != requestedSettlementGuid) continue;
                    result[guid] = new WonderPlacementSiteDto
                    {
                        SettlementGuid = guid,
                        SettlementName = settlement.Name ?? string.Empty,
                        ValidTileCount = 0
                    };
                }
            }
            catch
            {
                SocietyRead.Unavailable();
                return null;
            }
            return result;
        }
    }
}
