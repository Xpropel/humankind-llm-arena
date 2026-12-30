using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISettlement = Amplitude.Mercury.Interop.AI.Entities.Settlement;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static AISettlement TerraformationOwner(
            int seat,
            DistrictPlacementPreviewRequestDto query,
            out TerraformationDefinition terraDef,
            out string issue)
        {
            terraDef = null;
            issue = "ScopeChanged";
            var scope = query != null ? query.Scope : null;
            if (scope == null || !scope.Valid(seat) || query.SettlementGuid == 0UL ||
                query.BreakdownColumn.HasValue != query.BreakdownRow.HasValue ||
                string.IsNullOrWhiteSpace(query.DistrictDefinitionName) ||
                !SnapshotSyncHook.MatchesLoad(scope.Load) ||
                scope.Game != SandboxAccess.GameId ||
                AISnapshots.Game == null ||
                AISnapshots.Game.Turn != scope.Turn)
            {
                return null;
            }
            issue = "FrameBehind";
            if (AISnapshots.Game.SandboxFrame < scope.Frame)
                return null;
            issue = "CityUnavailable";
            var me = FindMajorEmpire(seat);
            var owned = me != null ? me.Settlements : null;
            if (owned == null)
                return null;
            for (int i = 0; i < owned.Length; i++)
            {
                var city = owned[i];
                if (city == null || (ulong)city.SimulationEntityGUID != query.SettlementGuid ||
                    city.Empire == null || city.Empire.EmpireIndex != seat ||
                    city.AvailableConstructions == null)
                {
                    continue;
                }
                issue = "QueueChanged";
                var queue = city.ConstructionQueue != null ? city.ConstructionQueue.Constructions : null;
                int queueLen = queue != null ? queue.Length : 0;
                if (queueLen != scope.Queue.Length)
                    return null;
                for (int j = 0; j < scope.Queue.Length; j++)
                {
                    if (queue[j].Id != scope.Queue[j] || queue[j].TileIndex != scope.QueueSites[j])
                        return null;
                }
                issue = "DefinitionChanged";
                TerraformationDefinition matched = null;
                for (int k = 0; k < city.AvailableConstructions.Length; k++)
                {
                    var def = city.AvailableConstructions[k].ConstructibleDefinition as TerraformationDefinition;
                    if (def == null || !def.IsPositionable || def.Name.ToString() != query.DistrictDefinitionName)
                        continue;
                    if (matched != null)
                        return null;
                    matched = def;
                }
                if (matched == null)
                    return null;
                terraDef = matched;
                issue = null;
                return city;
            }
            return null;
        }

        private static bool TryPreviewTerraformationPlacement(
            int empireIndex,
            DistrictPlacementPreviewRequestDto request,
            PlacementScope scope,
            int timeoutMs,
            out DistrictPlacementPreviewResponseDto response)
        {
            response = null;
            TerraformationDefinition terraDef = null;
            if (!CityRead.Locked(() =>
                {
                    string checkIssue;
                    return TerraformationOwner(empireIndex, request, out terraDef, out checkIssue) != null;
                }) || terraDef == null)
            {
                return false;
            }

            DistrictPlacementPreviewResponseDto Reply(string state, string message, string detail = null) => new DistrictPlacementPreviewResponseDto
            {
                ViewerEmpireIndex = empireIndex,
                SettlementGuid = request.SettlementGuid,
                DistrictDefinitionName = request.DistrictDefinitionName,
                Scope = scope.Valid(empireIndex) ? scope : null,
                BreakdownColumn = request.BreakdownColumn,
                BreakdownRow = request.BreakdownRow,
                RequestStatus = state,
                ObservationIssue = detail,
                Message = message
            };
            DistrictPlacementPreviewResponseDto Stale(string category)
            {
                var stale = Reply("Stale", "Could not verify the current player selection.");
                stale.ObservationIssue = category;
                return stale;
            }

            string issue = null;
            bool WithTerra()
            {
                issue = "SnapshotBusy";
                return CityRead.Locked(() =>
                {
                    TerraformationDefinition currentDef;
                    return TerraformationOwner(empireIndex, request, out currentDef, out issue) != null &&
                           currentDef != null && currentDef.Name.ToString() == terraDef.Name.ToString();
                });
            }

            var eval = new PlacementEvaluation();
            var evalReq = new RequestTerraformationPlacementEvaluation
            {
                SettlementGUID = new SimulationEntityGUID(request.SettlementGuid),
                TerraformationName = terraDef.Name,
                PlacementEvaluation = eval
            };
            if (!PreviewLockRetry.TryReadPlayerRequestWithRetry(evalReq, scope.Turn, scope.Load, WithTerra,
                    out string status, out bool reqBusy, timeoutMs, waitForDispatchMutex: true))
            {
                if (status == "DispatchUnavailable" && !reqBusy && issue != null && issue != "SnapshotBusy")
                    response = Stale(issue);
                else
                    response = Reply(status, "Terraformation placement evaluation did not complete. Refresh the selected city.",
                        (status == "DispatchUnavailable" || status == "Timeout") && reqBusy && issue == "SnapshotBusy" ? issue : null);
                return true;
            }
            if ((ulong)evalReq.SettlementGUID != request.SettlementGuid ||
                evalReq.TerraformationName.ToString() != request.DistrictDefinitionName)
            {
                response = Stale("SelectionMismatch");
                return true;
            }
            var pe = evalReq.PlacementEvaluation;
            if (pe == null || pe.ValidTileCount < 0 || (pe.ValidTileCount > 0 && pe.ValidTiles == null) ||
                (pe.ValidTiles != null && pe.ValidTileCount > pe.ValidTiles.Length))
            {
                response = Reply("Incomplete", "Missing or incomplete terraformation placement evaluation.");
                return true;
            }

            var resp = Reply(status, string.Empty);
            bool projectedDispatched = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
            {
                resp.ValidTiles.Clear();
                resp.SnapshotOnlyTiles = null;
                resp.Boroughs = null;
                resp.ResultFrame = -1;
                TerraformationDefinition liveDef;
                var city = TerraformationOwner(empireIndex, request, out liveDef, out issue);
                if (city == null || liveDef == null || liveDef.Name.ToString() != terraDef.Name.ToString())
                    return false;
                var gameSnap = AISnapshots.Game;
                var worldSnap = AISnapshots.World;
                var me = FindMajorEmpire(empireIndex);
                if (gameSnap == null || worldSnap == null || worldSnap.Tiles == null || me == null)
                {
                    issue = "SnapshotUnavailable";
                    return false;
                }
                var visible = new HashSet<int>();
                for (int i = 0; i < pe.ValidTileCount; i++)
                {
                    int tileIdx = pe.ValidTiles[i];
                    if (tileIdx < 0 || tileIdx >= worldSnap.Tiles.Length ||
                        !CompleteHumanStateExtractor.IsVisibleCityPlacement(gameSnap, worldSnap, empireIndex,
                            request.SettlementGuid, tileIdx, out int terrIdx) ||
                        !visible.Add(tileIdx))
                    {
                        continue;
                    }
                    var tileInfo = worldSnap.Tiles[tileIdx];
                    var optDto = new DistrictPlacementOptionDto
                    {
                        TileIndex = tileIdx,
                        Column = tileInfo.WorldPosition.Column,
                        Row = tileInfo.WorldPosition.Row,
                        TerritoryIndex = terrIdx,
                        RawTileFims = CompleteHumanStateExtractor.MapSafeTileFimsPublic(worldSnap, tileIdx, me)
                    };
                    if (request.BreakdownColumn.HasValue &&
                        optDto.Column == request.BreakdownColumn.Value &&
                        optDto.Row == request.BreakdownRow.Value)
                    {
                        optDto.BreakdownRequestStatus = "Unavailable";
                    }
                    resp.ValidTiles.Add(optDto);
                }
                resp.ResultFrame = gameSnap.SandboxFrame;
                return true;
            }, out bool projectedOk, timeoutMs);
            if (!projectedDispatched)
            {
                response = !SnapshotSyncHook.MatchesLoad(scope.Load)
                    ? Stale("ScopeChanged")
                    : Reply("DispatchUnavailable", "Terraformation placement projection unavailable.");
                return true;
            }
            if (!projectedOk)
            {
                response = Stale(issue);
                return true;
            }
            if (!SnapshotSyncHook.MatchesLoad(scope.Load))
            {
                response = Stale("ScopeChanged");
                return true;
            }
            if (resp.ResultFrame < scope.Frame)
            {
                response = Stale("FrameBehind");
                return true;
            }
            resp.Succeeded = true;
            resp.Message = "Evaluated " + resp.ValidTiles.Count + " explored terraformation site(s).";
            response = resp;
            return true;
        }
    }
}
