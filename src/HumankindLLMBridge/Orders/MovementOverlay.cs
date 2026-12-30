using System;
using System.Linq;
using System.Threading;
using Math = System.Math;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        internal static MovementRange GetMovementRange(int viewer,MovementSelection q)
        {
            var rejected=new MovementRange();
            if (q?.MaxTurns==null || q.MaxTurns<=0 || q.Viewer!=viewer || q.GameId!=SandboxAccess.GameId ||
                !SnapshotSyncHook.MatchesLoad(q.LoadId))return rejected;
            var start=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (start?.Meta?.EmpireIndex!=viewer || start.Meta.GameId!=q.GameId ||
                start.Meta.Turn!=q.Turn || start.Meta.LoadId!=q.LoadId ||
                FieldIdentity.Army(start,q.Army)==null)return rejected;
            MovementRange Failed(string reason,string issue=null) =>
                new MovementRange{Selection=q,RequestStatus=reason,ObservationIssue=issue,SandboxFrame=start.Meta.SandboxFrame};
            var bound=MovementSearch.TrySelect(start,q.Army,q.MaxTurns,out var problem);
            if (!q.Matches(bound))return Failed("Stale",problem??"FormationChanged");
            var army=FieldIdentity.Army(start,q.Army);
            var area=MovementSearch.VisibleArea(start);
            if (!area.Contains(q.Origin))return Failed("Stale","OriginUnavailable");
            RequestReachableTiles request = null;
            string mismatch=null;
            bool lastBusy=false;
            bool SameArmy(bool prepare=false)
            {
                bool ok = CityRead.Locked(() =>
                {
                    bool Changed(string issue) {mismatch=issue;return false;}
                    var game=AISnapshots.Game;
                    var live=FindOwnArmy(viewer,q.Army,out bool mutexBusy);
                    if (mutexBusy)
                    {
                        lastBusy=true;
                        return false;
                    }
                    // The game thread deliberately never waits for the AI mutex.
                    // No row at dispatch can therefore mean a busy producer. Permit
                    // just the existing bound read retry, never an order retry.
                    if (prepare && live==null)return false;
                    if (game==null || game.Turn!=q.Turn || live?.EmpireIndex!=viewer || live.TileIndex!=q.Origin)
                        return Changed("FormationChanged");
                    if (live.PathfindContext.EmpireIndex!=viewer ||
                        !NormalRouteContext(live.PathfindContext.PathfindingFlags))
                        return Changed("ContextUnavailable");
                    if (!CompleteHumanStateExtractor.TryOwnCollection(viewer,q.Army,q.Origin,false,out var units) ||
                        units.Count!=army.Units.Count || !army.Units.All(u=>u.UnitGuid.HasValue && units.ContainsKey(u.UnitGuid.Value)))
                        return Changed("RosterUnavailable");
                    bool Visible(int t)=>t>=0 && game.VisibilityMap!=null && t<game.VisibilityMap.Length &&
                        game.ExplorationMap!=null && t<game.ExplorationMap.Length &&
                        game.IsPositionExploredFor(t,viewer) && game.IsPositionVisibleFor(t,viewer);
                    if (!Visible(q.Origin))return Changed("OriginUnavailable");
                    if (!prepare)return area.All(Visible) || Changed("SightChanged");
                    // Never expand the displayed area. A distant tile lost before dispatch
                    // can safely be omitted from the native search itself.
                    area.RemoveWhere(t=>!Visible(t));
                    var scope=new CustomWorldArea();
                    scope.AddTileIndexes(area.ToArray());
                    request.Area=scope;
                    return true;
                }, out bool lockBusy);
                if (lockBusy) lastBusy = true;
                return ok;
            }
            const int MaxDispatchRetries = 3;
            const int DispatchRetryDelayMs = 25;
            int maxRetries = Math.Max(MaxDispatchRetries, PreviewLockRetry.TotalBudgetMs / DispatchRetryDelayMs);
            string status = "Unavailable";
            bool dispatchBusy = false;
            bool readOk = false;
            for (int attempt = 0; attempt <= maxRetries; attempt++)
            {
                if (attempt > 0)
                {
                    Thread.Sleep(DispatchRetryDelayMs);
                    if (!SnapshotSyncHook.MatchesLoad(q.LoadId))
                        return Failed("Stale", "FormationChanged");
                }
                mismatch = null;
                lastBusy = false;
                request = new RequestReachableTiles
                {
                    EntityGUID = new SimulationEntityGUID(q.Army),
                    MaximumNumberOfTurns = q.MaxTurns.Value
                };
                if (PlayerRequest.Read(request, q.Turn, q.LoadId, () => SameArmy(true), out status, out dispatchBusy))
                {
                    readOk = true;
                    break;
                }
                if (mismatch != null || status != "DispatchUnavailable")
                    break;
            }
            if (!readOk)
            {
                if (mismatch != null) return Failed("Stale", mismatch);
                string issue = status == "DispatchUnavailable"
                    ? ((lastBusy || dispatchBusy) ? "AiSnapshotBusy" : "DispatchUnavailable")
                    : null;
                return Failed(status, issue);
            }
            bool current=false;
            for (int attempt = 0; attempt <= maxRetries; attempt++)
            {
                if (attempt > 0)
                {
                    Thread.Sleep(DispatchRetryDelayMs);
                    if (!SnapshotSyncHook.MatchesLoad(q.LoadId))
                        return Failed("Stale", "FormationChanged");
                }
                mismatch = null;
                lastBusy = false;
                if (MainThreadWork.TryRun(()=>current=SameArmy(),MainThreadWork.DefaultTimeoutMs,out _) && current)
                    break;
                if (mismatch != null || !lastBusy)
                    break;
            }
            if (!current || !SnapshotSyncHook.MatchesLoad(q.LoadId))
                return mismatch == null && lastBusy
                    ? Failed("DispatchUnavailable", "AiSnapshotBusy")
                    : Failed("Stale", mismatch);
            var now=SnapshotSyncHook.GetEmpireHumanView(viewer,true,true);
            if (!q.Current(now) || now.Meta.SandboxFrame<start.Meta.SandboxFrame)return Failed("Stale","FormationChanged");
            if (!area.IsSubsetOf(MovementSearch.VisibleArea(now)))return Failed("Stale","SightChanged");
            // TryGetRequestPathfindData returns BadContext before setting Origin.
            // Do not turn that native verdict into an apparent stale selection.
            var verdict=request.PathResultStatus;
            if (request.EntityGUID!=q.Army || request.MaximumNumberOfTurns!=q.MaxTurns ||
                verdict!=PathResultStatus.BadContext && verdict!=PathResultStatus.OutOfWorld &&
                (!request.Origin.IsWorldPositionValid() || request.Origin.ToTileIndex()!=q.Origin))
                return Failed("Stale","OriginUnavailable");
            var result=request.ReachableTileResults;
            if (result.NumberOfTiles<0 || result.NumberOfTiles>(result.ReachableTileIndexes?.Length??0))
                return Failed("Incomplete");
            if (verdict!=PathResultStatus.Success)
                return new MovementRange {Selection=q,RequestStatus=status,PathResultStatus=verdict.ToString(),
                    NoReachableTiles=verdict==PathResultStatus.Fail && result.NumberOfTiles==0 ? (bool?)true : null,
                    SandboxFrame=now.Meta.SandboxFrame};
            var allowed=MovementSearch.Destinations(start);
            allowed.IntersectWith(area);
            allowed.IntersectWith(MovementSearch.Destinations(now));
            var response=new MovementRange {RequestStatus=status,PathResultStatus=request.PathResultStatus.ToString(),Selection=q,SandboxFrame=now.Meta.SandboxFrame};
            for (int i=0;i<result.NumberOfTiles;i++)
            {
                int t=result.ReachableTileIndexes[i];
                if (t!=q.Origin && allowed.Remove(t)) response.VisibleStops.Add(t);
            }
            return response.Safe(now,q)?response:Failed("Incomplete");
        }
    }
}
