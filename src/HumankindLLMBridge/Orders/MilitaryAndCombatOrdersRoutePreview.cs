using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Math = System.Math;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using Cursor = Amplitude.Mercury.Presentation.AStarAsyncOperation;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static bool IsRouteTileExploredForViewer(AIGameSnapshot game,int tile,int viewer) =>
            viewer>=0 && tile>=0 && game?.ExplorationMap!=null && tile<game.ExplorationMap.Length &&
            game.IsPositionExploredFor(tile,viewer);

        private static bool VisibleRouteTile(int viewer,int tile)
        {
            var game=AISnapshots.Game;
            return IsRouteTileExploredForViewer(game,tile,viewer) && game.VisibilityMap!=null &&
                tile<game.VisibilityMap.Length && game.IsPositionVisibleFor(tile,viewer);
        }

        private static bool NormalRouteContext(PathfindingFlags flags) =>
            (flags & (PathfindingFlags.IgnoreFogOfWar | PathfindingFlags.DetectEverything))==0;

        // A normal player can point at unexplored terrain. The player cursor
        // never tests alternative endpoint conditions there. In particular the
        // direct-transition shortcut runs before the engine's trespassing check.
        private static bool EndpointAllowed(int seat,int tile,PathfindingFlags flags,RouteOptions options)
        {
            if (VisibleRouteTile(seat,tile))return true;
            if (RouteDisclosure.EndpointOptions(options))return false;
            return (flags & PathfindingFlags.IsTrespassing)==0 ||
                IsRouteTileExploredForViewer(AISnapshots.Game,tile,seat);
        }

        private static CustomWorldArea BuildLiveVisibleWorldArea(int seat, int origin, int target, int? forcedPenultimate)
        {
            var game = AISnapshots.Game;
            var world = AISnapshots.World;
            if (seat < 0 || game == null || game.ExplorationMap == null || game.VisibilityMap == null ||
                world == null || world.Tiles == null)
                return null;
            int count = Math.Min(world.Tiles.Length, Math.Min(game.ExplorationMap.Length, game.VisibilityMap.Length));
            if (origin < 0 || origin >= count || target < 0 || target >= count)
                return null;
            if (!game.IsPositionExploredFor(origin, seat) || !game.IsPositionVisibleFor(origin, seat) ||
                !game.IsPositionExploredFor(target, seat) || !game.IsPositionVisibleFor(target, seat))
                return null;
            if (forcedPenultimate.HasValue)
            {
                int pen = forcedPenultimate.Value;
                if (pen < 0 || pen >= count || !game.IsPositionExploredFor(pen, seat) || !game.IsPositionVisibleFor(pen, seat))
                    return null;
            }
            var tiles = new List<int>(256);
            for (int t = 0; t < count; t++)
            {
                if (game.IsPositionExploredFor(t, seat) && game.IsPositionVisibleFor(t, seat))
                    tiles.Add(t);
            }
            var scope = new CustomWorldArea();
            scope.AddTileIndexes(tiles.ToArray());
            return scope;
        }

        // Read current parameters from the same static value used by the player's world cursor.
        // No AI-only search data or client-supplied visibility, movement budget or origin.
        private static bool QueryPlayerPath(int seat,AIArmy army,int target,RouteOptions o,int turn,string load,
            out RequestPathfindAsync request,out string reason,out string requestStatus,
            bool restrictToLiveVisibleArea=false)
        {
            request=null;
            requestStatus="Unavailable";
            reason="Refresh this army and its destination.";
            if (army==null || !(o?.MaxTurns>0) || !SnapshotSyncHook.MatchesLoad(load)) return false;
            ulong id=0UL;
            int origin=-1;
            bool boundsOk=PreviewLockRetry.TryWorkerLocked(()=>
            {
                var world=AISnapshots.World;
                if (army.EmpireIndex!=seat || world?.Tiles==null || target<0 || target>=world.Tiles.Length ||
                    army.TileIndex<0 || army.TileIndex>=world.Tiles.Length || o?.ForcedPenultimateTile<0 ||
                    o?.ForcedPenultimateTile>=world.Tiles.Length) return false;
                id=army.SimulationEntityGUID;
                origin=army.TileIndex;
                return true;
            }, out bool boundsBusy, load);
            if (!boundsOk)
            {
                if (boundsBusy) { requestStatus="AiSnapshotBusy"; reason="Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent."; }
                return false;
            }
            RequestPathfindAsync q=null;
            bool lastBusy=false;
            bool Current()
            {
                var live=FindOwnArmy(seat,id,out bool mutexBusy);
                if (mutexBusy)
                {
                    lastBusy=true;
                    return false;
                }
                if (live?.EmpireIndex!=seat || live.TileIndex!=origin || live.PathfindContext.EmpireIndex!=seat ||
                    !NormalRouteContext(live.PathfindContext.PathfindingFlags) ||
                    !EndpointAllowed(seat,target,live.PathfindContext.PathfindingFlags,o) ||
                    !VisibleRouteTile(seat,origin) || (o?.ForcedPenultimateTile is int forced && !VisibleRouteTile(seat,forced)))
                    return false;
                return true;
            }
            bool Prepare()
            {
                bool ok = CityRead.Locked(() =>
                {
                    if (!Current())return false;
                    var cursor=Cursor.Parameters.Default;
                    if (cursor.RequestType!=PathfindType.World || cursor.Area!=null ||
                        !NormalRouteContext(cursor.AdditionalPathfindingFlags))return false;
                    var world=AISnapshots.World;
                    if (world?.Tiles==null || target<0 || target>=world.Tiles.Length)return false;
                    if (restrictToLiveVisibleArea)
                    {
                        var visibleScope = BuildLiveVisibleWorldArea(seat, origin, target, o?.ForcedPenultimateTile);
                        if (visibleScope == null) return false;
                        q.Area = visibleScope;
                    }
                    q.EntityGUID=new SimulationEntityGUID(id);
                    q.RequestType=cursor.RequestType;
                    q.AdditionalPathfindingFlags=cursor.AdditionalPathfindingFlags;
                    q.MaximumNumberOfTurns=o?.MaxTurns??cursor.MaxTurnToReach;
                    q.Destination=world.Tiles[target].WorldPosition;
                    q.ForcedPenultimateStep=o?.ForcedPenultimateTile is int pen ?
                        world.Tiles[pen].WorldPosition : cursor.ForcedPenultimateStep;
                    q.AcceptFriendlyAtDestination=o?.AcceptFriendlyAtDestination??cursor.AcceptFriendlyAtDestination;
                    q.AcceptHostileAtDestination=o?.AcceptHostileAtDestination??cursor.AcceptHostileAtDestination;
                    q.OneStepBeforeDestinationMustBeStoppable=o?.OneStepBeforeDestinationMustBeStoppable??cursor.OneStepBeforeDestinationMustBeStoppable;
                    q.LastTransitionShouldNotEmbarkOrDisembark=o?.LastTransitionShouldNotEmbarkOrDisembark??cursor.LastTransitionShouldNotEmbarkOrDisembark;
                    q.AcceptDirectTransition=o?.AcceptDirectTransition??cursor.AcceptDirectTransition;
                    return true;
                }, out bool lockBusy);
                if (lockBusy) lastBusy = true;
                return ok;
            }
            const int MaxBusyRetries=2;
            const int BusyRetryDelayMs=20;
            int maxRetries=Math.Max(MaxBusyRetries, PreviewLockRetry.TotalBudgetMs / BusyRetryDelayMs);
            bool readOk=false;
            bool dispatchBusy=false;
            for (int attempt=0;attempt<=maxRetries;attempt++)
            {
                if (attempt>0)
                {
                    Thread.Sleep(BusyRetryDelayMs);
                    bool turnMatches = SnapshotSyncHook.MatchesLoad(load) &&
                        (CityRead.Locked(() => AISnapshots.Game?.Turn == turn, out bool turnBusy) || turnBusy);
                    if (!turnMatches)
                    {
                        requestStatus="Stale";
                        reason="Refresh this army and its destination.";
                        return false;
                    }
                }
                lastBusy=false;
                q=new RequestPathfindAsync();
                if (PlayerRequest.Read(q,turn,load,Prepare,out requestStatus,out dispatchBusy))
                {
                    readOk=true;
                    break;
                }
                if (requestStatus!="DispatchUnavailable" || (!lastBusy && !dispatchBusy))
                    break;
            }
            if (!readOk)
            {
                if (requestStatus=="DispatchUnavailable" && (lastBusy || dispatchBusy))
                {
                    requestStatus="AiSnapshotBusy";
                    reason="Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent.";
                }
                else
                {
                    reason="Player path request "+requestStatus+". No order sent.";
                }
                return false;
            }
            bool bound=PreviewLockRetry.TryMainThreadLocked(()=>SnapshotSyncHook.MatchesLoad(load) &&
                AISnapshots.Game?.Turn==turn && CurrentMilitaryActor(seat,id,origin) && Current(),
                out bool boundBusy, out bool boundDispatchBusy, load);
            if (!bound)
            {
                if (boundBusy || boundDispatchBusy)
                {
                    requestStatus="AiSnapshotBusy";
                    reason="Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent.";
                    return false;
                }
                requestStatus="Stale";
                return false;
            }
            if (!RouteDisclosure.SameOptions(o,EffectiveOptions(q)) ||
                q.EntityGUID!=id || !q.Destination.IsWorldPositionValid() || q.Destination.ToTileIndex()!=target ||
                q.PathResultStatus!=PathResultStatus.BadContext && q.PathResultStatus!=PathResultStatus.OutOfWorld &&
                    (!q.Origin.IsWorldPositionValid() || q.Origin.ToTileIndex()!=origin))
            { requestStatus="Stale";return false; }
            if (q.AStarResults.StepCount<0 || q.AStarResults.StepCount>(q.AStarResults.Steps?.Length??0))
            { requestStatus="Incomplete";reason="Incomplete player route. No order sent.";return false; }
            request=q;
            reason=null;
            return true;
        }

        private static RouteOptions EffectiveOptions(RequestPathfindAsync q) => new RouteOptions
        {
            MaxTurns=q.MaximumNumberOfTurns,
            ForcedPenultimateTile=q.ForcedPenultimateStep==WorldPosition.Invalid ? (int?)null : q.ForcedPenultimateStep.ToTileIndex(),
            AcceptFriendlyAtDestination=q.AcceptFriendlyAtDestination, AcceptHostileAtDestination=q.AcceptHostileAtDestination,
            OneStepBeforeDestinationMustBeStoppable=q.OneStepBeforeDestinationMustBeStoppable,
            LastTransitionShouldNotEmbarkOrDisembark=q.LastTransitionShouldNotEmbarkOrDisembark,
            AcceptDirectTransition=q.AcceptDirectTransition
        };

        // Call only within the same snapshot lock as the projected output.
        // A-P0-2: Reject 0-step results whenever sourceTile != targetTile (closes 0-step Fail oracle).
        private static bool VisiblePathNow(int seat,RequestPathfindAsync q)
        {
            if (q==null || !q.Origin.IsWorldPositionValid() || !q.Destination.IsWorldPositionValid()) return false;
            int sourceTile = q.Origin.ToTileIndex();
            int targetTile = q.Destination.ToTileIndex();
            if (!VisibleRouteTile(seat,sourceTile) || !VisibleRouteTile(seat,targetTile)) return false;
            if (sourceTile != targetTile && q.AStarResults.StepCount == 0) return false;
            if (q.ForcedPenultimateStep!=WorldPosition.Invalid &&
                (!q.ForcedPenultimateStep.IsWorldPositionValid() ||
                 !VisibleRouteTile(seat,q.ForcedPenultimateStep.ToTileIndex()))) return false;
            return CursorPathVisible(seat,q.AStarResults,sourceTile,targetTile);
        }

        // A-P0-2: Cross-check multi-step RequestArmyActionAt routes against a LiveVisible-scoped
        // RequestPathfindAsync (reusing QueryPlayerPath so zero duplicate RequestPathfindAsync exists).
        private static bool MatchesLiveVisibleCursorPath(
            int viewer, ArmyCursorSelection selection, RequestArmyActionAt cursorRequest)
        {
            if (selection?.Source == null || !selection.Target.HasValue || cursorRequest == null)
                return false;
            var cursorPath = cursorRequest.PathToTarget;
            if (cursorPath.ResultStatus != PathResultStatus.Success)
                return false;
            if (cursorPath.StepCount <= 1)
                return selection.Source.Tile == selection.Target.Value || cursorPath.StepCount == 1;
            if (cursorPath.Steps == null || cursorPath.StepCount > cursorPath.Steps.Length)
                return false;

            AIArmy army = null;
            if (!PreviewLockRetry.TryWorkerLocked(() =>
            {
                army = FindOwnArmy(viewer, selection.Source.Formation);
                return army != null && army.EmpireIndex == viewer && army.TileIndex == selection.Source.Tile;
            }, out _, selection.Source.LoadId) || army == null)
                return false;

            int lastTurn = cursorPath.Steps[cursorPath.StepCount - 1].Turn;
            bool isTransfer = string.Equals(selection.Cursor, "Transfer", StringComparison.Ordinal);
            var options = new RouteOptions
            {
                MaxTurns = Math.Max(1, lastTurn + 1),
                AcceptFriendlyAtDestination = isTransfer,
                AcceptHostileAtDestination = false,
                OneStepBeforeDestinationMustBeStoppable = isTransfer,
                LastTransitionShouldNotEmbarkOrDisembark = false,
                AcceptDirectTransition = false
            };

            if (!QueryPlayerPath(
                    viewer, army, selection.Target.Value, options, selection.Source.Turn, selection.Source.LoadId,
                    out var liveReq, out _, out _, restrictToLiveVisibleArea: true) ||
                liveReq == null)
                return false;

            if (liveReq.PathResultStatus != PathResultStatus.Success)
                return false;

            var livePath = liveReq.AStarResults;
            if (livePath.ResultStatus != PathResultStatus.Success ||
                livePath.StepCount != cursorPath.StepCount ||
                livePath.Steps == null || livePath.StepCount > livePath.Steps.Length)
                return false;

            for (int i = 0; i < cursorPath.StepCount; i++)
            {
                if (livePath.Steps[i].TileIndex != cursorPath.Steps[i].TileIndex)
                    return false;
            }
            return true;
        }

        private static bool EntireRouteVisible(int seat,RequestPathfindAsync q) =>
            PreviewLockRetry.TryWorkerLocked(()=>VisiblePathNow(seat,q),out _);

        private static bool DirectAdjacentFailureVisible(int seat, int origin, int target, RequestPathfindAsync q) =>
            PreviewLockRetry.TryWorkerLocked(() =>
            {
                var world = AISnapshots.World;
                if (q == null || world?.Tiles == null || origin < 0 || target < 0 || origin == target ||
                    origin >= world.Tiles.Length || target >= world.Tiles.Length)
                    return false;
                if (!q.Origin.IsWorldPositionValid() || !q.Destination.IsWorldPositionValid() ||
                    q.Origin.ToTileIndex() != origin || q.Destination.ToTileIndex() != target)
                    return false;
                if (WorldPosition.GetTileIndexDistance(origin, target) != 1)
                    return false;
                if (!VisibleRouteTile(seat, origin) || !VisibleRouteTile(seat, target))
                    return false;
                if (q.PathResultStatus == PathResultStatus.Success || q.AStarResults.StepCount != 0)
                    return false;
                if (q.ForcedPenultimateStep != WorldPosition.Invalid &&
                    (!q.ForcedPenultimateStep.IsWorldPositionValid() ||
                     !VisibleRouteTile(seat, q.ForcedPenultimateStep.ToTileIndex())))
                    return false;
                return true;
            }, out _);

        private static bool MoveSelectionCurrent(int seat,ulong id,int origin,int target,RouteOptions options)
        {
            if (!CurrentMilitaryActor(seat,id,origin))return false;
            return CityRead.Locked(() =>
            {
                var live=FindOwnArmy(seat,id);
                return live?.EmpireIndex==seat && live.TileIndex==origin && live.PathfindContext.EmpireIndex==seat &&
                    NormalRouteContext(live.PathfindContext.PathfindingFlags) && VisibleRouteTile(seat,origin) &&
                    EndpointAllowed(seat,target,live.PathfindContext.PathfindingFlags,options) &&
                    (!(options.ForcedPenultimateTile is int via) || VisibleRouteTile(seat,via));
            });
        }

        private static RouteOptions OrderRouteOptions(Dictionary<string,string> p)
        {
            bool? Optional(string key) => p.ContainsKey(key) ? RequireBool(p,key) : (bool?)null;
            return new RouteOptions
            {
                MaxTurns=StrictInput.Positive(p,"maxTurns"),
                ForcedPenultimateTile=p.ContainsKey("forcedPenultimateTile") ? StrictInput.NonNegative(p,"forcedPenultimateTile") : (int?)null,
                AcceptFriendlyAtDestination=Optional("acceptFriendlyAtDestination"),
                AcceptHostileAtDestination=Optional("acceptHostileAtDestination"),
                OneStepBeforeDestinationMustBeStoppable=Optional("oneStepBeforeDestinationMustBeStoppable"),
                LastTransitionShouldNotEmbarkOrDisembark=Optional("lastTransitionShouldNotEmbarkOrDisembark"),
                AcceptDirectTransition=Optional("acceptDirectTransition")
            };
        }

        private static bool TryOrderPath(int seat,AIArmy army,int tile,Dictionary<string,string> p,
            out AStarResults path,out string error,RouteOptions selected=null)
        {
            path=default;
            var options=selected??OrderRouteOptions(p);
            if (!QueryPlayerPath(seat,army,tile,options,activeCommand.Turn,activeCommand.Load,out var request,out error,out _))return false;
            bool visible=EntireRouteVisible(seat,request);
            bool directAdjFail=!visible && DirectAdjacentFailureVisible(seat,army.TileIndex,tile,request);
            if (visible || directAdjFail)activeCommand.PathResult=request.PathResultStatus.ToString();
            var result=request.AStarResults;
            if (request.PathResultStatus!=PathResultStatus.Success || result.StepCount<=0 ||
                result.Steps[result.StepCount-1].TileIndex!=tile)
            {
                error=visible ? "No complete route for the selected destination and turn horizon. No order sent." :
                    directAdjFail ? "Direct adjacent step failed with native PathResultStatus=" + request.PathResultStatus + " (0 steps returned). No order sent." :
                    "A complete player route could not be confirmed. No order sent.";
                return false;
            }
            if (options.ForcedPenultimateTile is int via &&
                (result.StepCount==1 ? army.TileIndex : result.Steps[result.StepCount-2].TileIndex)!=via)
            {
                error=visible ? "The returned path did not use the selected approach. No order sent." :
                    "A complete player route could not be confirmed. No order sent.";
                return false;
            }
            path=result;
            return true;
        }

        // PresentationBattlePreviewController uses the last and penultimate A* steps.
        // For a single step the attacker remains at the current army position.
        internal static bool PreviewFieldApproach(int viewer,AIArmy army,int tile,BattlePreviewRequestDto p,
            BattlePreviewDto dto,out int origin,out string failReason,out string failMessage)
        {
            origin=army.TileIndex;
            failReason=null;
            failMessage=null;
            if (p.Approach==null)return true;
            if (!QueryPlayerPath(viewer,army,tile,p.Approach,p.ExpectedTurn,p.ExpectedLoadId,
                    out var q,out string pathReason,out string reqStatus,restrictToLiveVisibleArea:true))
            {
                dto.RequestStatus=reqStatus;
                if (reqStatus=="AiSnapshotBusy")
                {
                    failReason="AiSnapshotBusy";
                    failMessage=pathReason ?? "Approach pathfinding hit transient AI snapshot lock contention (AiSnapshotBusy). Retry shortly.";
                }
                else if (reqStatus=="Timeout")
                {
                    failReason="TimedOut";
                    failMessage="The approach path request timed out. Retry on a later round. No order sent.";
                }
                else if (reqStatus=="Stale")
                {
                    failReason="Stale";
                    failMessage="The selected army or visibility changed during approach pathfinding. Refresh your view.";
                }
                else
                {
                    failReason="ApproachUnavailable";
                    failMessage=!string.IsNullOrEmpty(pathReason)
                        ? pathReason
                        : "Cannot confirm this route in the current player view.";
                }
                return false;
            }
            if (!EntireRouteVisible(viewer,q))
            {
                // Fail closed without exposing PathResultStatus or fogged route steps.
                failReason="ApproachUnavailable";
                failMessage="Cannot confirm this route in the current player view.";
                return false;
            }
            dto.RequestStatus=reqStatus;
            dto.PathResultStatus=q.PathResultStatus.ToString();
            // A settlement selector is bound to its public center only after a
            // successful participant refresh. Do not infer it from a failed path.
            if (p.TargetSettlementGuid==0 && dto.BattleTileIndex==tile &&
                q.PathResultStatus is PathResultStatus.Success or PathResultStatus.Fail)
                dto.EffectiveApproach=EffectiveOptions(q);
            var route=q.AStarResults;
            int count=route.StepCount;
            if (q.PathResultStatus!=PathResultStatus.Success || count<1 || route.Steps[count-1].TileIndex!=tile)
            {
                if (q.PathResultStatus==PathResultStatus.Fail)dto.ApproachStatus=FieldApproachStatus.NoPath;
                failReason=q.PathResultStatus==PathResultStatus.Success
                    ? "ApproachIncomplete"
                    : "Approach"+q.PathResultStatus.ToString();
                string optionsNote=$"maxTurns={q.MaximumNumberOfTurns}, acceptHostileAtDestination={q.AcceptHostileAtDestination}";
                failMessage=q.PathResultStatus!=PathResultStatus.Success
                    ? $"Approach path failed with native PathResultStatus={q.PathResultStatus} ({optionsNote})."
                    : $"Approach path did not reach target tile within maxTurns={q.MaximumNumberOfTurns} (PathResultStatus={q.PathResultStatus}, steps={count}).";
                return false;
            }
            if (count>=2)origin=route.Steps[count-2].TileIndex;
            if (p.Approach.ForcedPenultimateTile.HasValue && p.Approach.ForcedPenultimateTile.Value!=origin)
            {
                failReason="ApproachPenultimateMismatch";
                failMessage=$"Returned approach path arrived from tile {origin} instead of forcedPenultimateTile={p.Approach.ForcedPenultimateTile.Value}.";
                return false;
            }
            dto.ApproachStatus=FieldApproachStatus.PathFound;
            return true;
        }

        public static RoutePreviewResponseDto PreviewArmyRoute(int viewer,RoutePreviewRequestDto input)
        {
            var result=new RoutePreviewResponseDto {ViewerEmpireIndex=viewer};
            if (input==null || input.ArmyGuid==0 || input.ExpectedTurn==null || input.TargetTileIndex<0 ||
                input.ExpectedOriginTileIndex<0 || !SnapshotSyncHook.MatchesLoad(input.LoadId))return result;
            AIArmy army=null;
            int armyTile=-1;
            bool targetVisible=false;
            bool turnOk=false;
            bool initOk=PreviewLockRetry.TryWorkerLocked(() =>
            {
                turnOk = input.ExpectedTurn == AISnapshots.Game?.Turn;
                if (!turnOk) return false;
                army = FindOwnArmy(viewer, input.ArmyGuid);
                if (army == null) return false;
                armyTile = army.TileIndex;
                targetVisible = VisibleRouteTile(viewer, input.TargetTileIndex);
                return true;
            }, out bool initBusy, input.LoadId);
            if (!initOk)
            {
                if (initBusy) { result.RequestStatus="AiSnapshotBusy"; result.Message="AI snapshot mutex busy. Retry shortly."; return result; }
                if (!turnOk) return result;
                result.Turn=input.ExpectedTurn; result.LoadId=input.LoadId; result.ArmyGuid=input.ArmyGuid; result.TargetTileIndex=input.TargetTileIndex;
                result.Message=$"Army {input.ArmyGuid} not found for Empire {viewer}.";
                return result;
            }
            result.Turn=input.ExpectedTurn;
            result.LoadId=input.LoadId;
            result.ArmyGuid=input.ArmyGuid;
            result.TargetTileIndex=input.TargetTileIndex;
            result.OriginTileIndex=armyTile;
            if (armyTile!=input.ExpectedOriginTileIndex)
            {
                result.Message="The army moved before pathfinding. Refresh its position.";
                return result;
            }
            if (!targetVisible)return TerrainOnlyRoute(result);
            if (!QueryPlayerPath(viewer,army,input.TargetTileIndex,input.Options,input.ExpectedTurn.Value,input.LoadId,
                out var request,out string error,out string status,restrictToLiveVisibleArea:true))
            {
                result.RequestStatus=status;
                result.Message=error;
                return result;
            }
            // A separately acquired lock can see a different player map.
            // Build privately inside one publication and discard the entire
            // projection, including status and prefix, on any mismatch.
            RoutePreviewResponseDto published=null;
            bool hidden=false;
            bool projected=PreviewLockRetry.TryWorkerLocked(() =>
            {
                var worldSnap=AISnapshots.World;
                var gameSnap=AISnapshots.Game;
                if (worldSnap?.Tiles==null || gameSnap==null || gameSnap.Turn!=input.ExpectedTurn ||
                    !SnapshotSyncHook.MatchesLoad(input.LoadId))return false;
                int frame=gameSnap.SandboxFrame;
                var live=FindOwnArmy(viewer,input.ArmyGuid);
                if (request.EntityGUID!=input.ArmyGuid || live?.EmpireIndex!=viewer || live.TileIndex!=armyTile ||
                    live.PathfindContext.EmpireIndex!=viewer || !NormalRouteContext(live.PathfindContext.PathfindingFlags))
                    return false;
                if (!VisibleRouteTile(viewer,armyTile) || !VisiblePathNow(viewer,request))
                {hidden=true;return false;}
                var path=request.AStarResults;
                var options=EffectiveOptions(request);
                if (!RouteDisclosure.SameOptions(input.Options,options))return false;
                var copy=new RoutePreviewResponseDto
                {
                    ViewerEmpireIndex=viewer,Turn=input.ExpectedTurn,LoadId=input.LoadId,
                    ArmyGuid=input.ArmyGuid,OriginTileIndex=armyTile,TargetTileIndex=input.TargetTileIndex,
                    RequestStatus=status,PathResultStatus=request.PathResultStatus.ToString(),EffectiveOptions=options
                };
                if (path.ResultStatus!=PathResultStatus.Waiting && path.ResultStatus!=PathResultStatus.Unset)
                    copy.AStarResultStatus=path.ResultStatus.ToString();
                copy.Succeeded=request.PathResultStatus==PathResultStatus.Success && path.StepCount>0 &&
                    path.Steps[path.StepCount-1].TileIndex==input.TargetTileIndex;
                // A failed or incomplete search never publishes a path prefix.
                for(int i=0;copy.Succeeded && i<path.StepCount;i++)
                {
                    var step=path.Steps[i];
                    if (step.TileIndex<0 || step.TileIndex>=worldSnap.Tiles.Length)return false;
                    var pos=worldSnap.Tiles[step.TileIndex].WorldPosition;
                    if (!pos.IsWorldPositionValid() || pos.ToTileIndex()!=step.TileIndex)return false;
                    var publicFlags=step.TileFlags & ~(DestinationFlags.InvisibleArmy|DestinationFlags.OpponentOnTile|DestinationFlags.BattleOnTile);
                    copy.Steps.Add(new RouteStepDto
                    {
                        StepIndex=i,TileIndex=step.TileIndex,Column=pos.Column,Row=pos.Row,TurnIndex=step.Turn,
                        TransitionCost=NativeValue.Exact(step.TransitionCost),TransitionCostRaw=step.TransitionCost.Raw,
                        TransitionFlags=NativeFlags.Describe(step.Transition),DestinationFlags=NativeFlags.Describe(publicFlags),
                        ConsumesRemainingMovement=(step.Transition & TransitionFlags.AbsorbRemainingMovements)!=0,
                        RequiresFullMovement=(step.Transition & TransitionFlags.EnterWhenFull)!=0,
                        IsEmbarkation=(step.Transition & (TransitionFlags.Embark|TransitionFlags.Disembark))!=0,
                        CrossesRiver=(step.Transition & TransitionFlags.EnteringRiver)!=0,
                        IsExplored=gameSnap.IsPositionExploredFor(step.TileIndex,viewer)
                    });
                    if (!RouteDisclosure.PublicStep(copy.Steps[i]))return false;
                    copy.StepTileIndices.Add(step.TileIndex);
                }
                if (copy.Succeeded)
                {
                    copy.TotalSteps=path.StepCount;
                    copy.TurnsRequired=path.Steps[path.StepCount-1].Turn;
                    if (path.ResultStatus==PathResultStatus.Unset && status=="Completed" &&
                        request.AcceptDirectTransition && request.ForcedPenultimateStep==WorldPosition.Invalid &&
                        path.StepCount==1 && copy.Steps[0].IsExplored)copy.AStarResultStatus=path.ResultStatus.ToString();
                    // Discard a conflicting projection before publishing any steps or status.
                    if (options.ForcedPenultimateTile.HasValue && !RouteDisclosure.Bound(input,copy))return false;
                }
                if (!ReferenceEquals(gameSnap,AISnapshots.Game) || gameSnap.SandboxFrame!=frame ||
                    !SnapshotSyncHook.MatchesLoad(input.LoadId) || !VisibleRouteTile(viewer,armyTile) ||
                    !VisiblePathNow(viewer,request))return false;
                copy.Message="Player path status "+copy.PathResultStatus+".";
                published=copy;
                return true;
            },out bool stepsBusy,input.LoadId);
            if (projected && published!=null)return published;
            if (hidden)return TerrainOnlyRoute(result);
            result.RequestStatus=stepsBusy ? "AiSnapshotBusy" : "Stale";
            result.Message=stepsBusy ? "AI snapshot mutex busy. Retry shortly." : "Route projection stale. Refresh your view.";
            return result;
        }

        private static RoutePreviewResponseDto TerrainOnlyRoute(RoutePreviewResponseDto result)
        {
            result.TerrainOnly=true;
            result.Message="Current route costs and blockers are unavailable outside live vision.";
            return result;
        }
    }
}
