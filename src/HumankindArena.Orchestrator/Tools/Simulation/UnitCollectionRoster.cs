using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // A collection notice contains no reward or recipient unit. Only describe
    // a roster change if the own armies and the live map independently show it.
    private static bool UnitSite(string? kind)=>kind is "Curiosity_Era1_World_Unit01" or SecondEraUnit;
    private const string SecondEraUnit="Curiosity_Era2_World_Unit01";
    private sealed record UnitCollection(int Tile,ulong Army,ArmyCompleteState? Addition,bool MissingMarker=false);

    private static bool CollectionView(EmpireCompleteHumanView v)
    {
        var e=v.EventsAndNotifications;
        return v.Meta is {IsAlive:true,Turn:>0,EmpireGuid:>0,EmpireIndex:>=0,WorldSeed:null,
                SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} && v.Meta.CapturedAtUtc!=default &&
            IdentifiedObservation(v) && v.UnavailableSections?.Count==0 &&
            v.Map is {HexTilesIncluded:true,ExploredHexTiles:not null,VisibleCollectibles:not null} &&
            v.Military is {OwnArmies:{Count:>0},OwnSquadrons:{Count:0}} &&
            e is {NotificationsTruncated:false,UnreadableNotificationCount:0,RecentNotifications:not null} &&
            e.NotificationCount==e.RecentNotifications.Count &&
            e.RecentNotifications.All(n=>n!=null && n.NotificationId>0 && n.ViewerEmpireIndex==v.Meta.EmpireIndex) &&
            e.RecentNotifications.Select(n=>n.NotificationId).Distinct().Count()==e.NotificationCount;
    }

    private static bool CollectionRoster(EmpireCompleteHumanView v)
    {
        var ids=new HashSet<ulong>();
        foreach(var a in v.Military.OwnArmies)
        {
            if(a==null || a.ArmyGuid==0 || !ids.Add(a.ArmyGuid) || a.OwnerEmpireIndex!=v.Meta.EmpireIndex ||
               a.OwnCondition?.OwnRosterVerified!=true || a.Units is not {Count:>0} || a.Units.Count!=a.UnitsTotalCount ||
               !MovementCellsMatch(v.Meta,v.Meta,a,a,a.TileIndex) ||
               a.Units.Any(u=>u?.UnitGuid is not ulong id || id==0 || !ids.Add(id) ||
                   string.IsNullOrWhiteSpace(u.DefinitionName)))return false;
        }
        return true;
    }

    private static UnitCollection? ObserveUnitSite(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(cmd.ActionType!="move_army" || cmd.Parameters==null ||
           !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) ||
           !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
           id==0 || tile<0 || before.Map?.VisibleCollectibles==null ||
           !before.Map.VisibleCollectibles.Any(c=>c?.TileIndex==tile && UnitSite(c.DefinitionName)) ||
           !CollectionView(before) || !CollectionView(after) ||
           !ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20) ||
           !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) ||
           !BoundNativeChange(cmd,ticket,"OrderGoTo",before,after) || !ConsistentNativeResult(ticket) ||
           after.Meta.SeatObservationSequence<=before.Meta.SeatObservationSequence ||
           after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc || before.Meta.EmpireGuid!=after.Meta.EmpireGuid ||
           before.Meta.WorldWrap!=after.Meta.WorldWrap || !RouteDisclosure.CurrentCell(before,tile) ||
           !RouteDisclosure.CurrentCell(after,tile) || !CollectionRoster(before) || !CollectionRoster(after))return null;

        var old=before.Military.OwnArmies;
        var now=after.Military.OwnArmies;
        var first=old.SingleOrDefault(a=>a.ArmyGuid==id);
        var last=now.SingleOrDefault(a=>a.ArmyGuid==id);
        if(first==null || last==null || first.TileIndex==tile || last.TileIndex!=tile ||
           old.Any(a=>a.TileIndex==tile) || now.Count(a=>a.TileIndex==tile)!=1 ||
           first.IsAutoExplore!=false || last.IsAutoExplore!=false || first.IsLocked!=false || last.IsLocked!=false ||
           first.IsRetreating!=false || last.IsRetreating!=false || last.State!="Idle" ||
           first.OwnCondition?.IsLockedByBattle!=false || last.OwnCondition?.IsLockedByBattle!=false ||
           last.GoToDestinationTileIndex.HasValue || last.OwnCondition.HasGoToAction!=false ||
           !MovementCellsMatch(before.Meta,after.Meta,first,last,tile))return null;

        var prior=FieldOperationRules.Visible(before,tile);
        var current=FieldOperationRules.Visible(after,tile);
        if(prior==null || current==null || prior.Column!=last.Column || prior.Row!=last.Row ||
           current.Column!=last.Column || current.Row!=last.Row || last.TerritoryIndex<0 ||
           prior.TerritoryIndex!=last.TerritoryIndex || current.TerritoryIndex!=last.TerritoryIndex ||
           prior.VisibleArmyGuid!=0 || current.VisibleArmyGuid!=0 && current.VisibleArmyGuid!=id ||
           prior.CollectibleIndex<0 || current.CollectibleIndex!=-1 ||
           before.Map.VisibleCollectibles.Any(c=>c==null) ||
           before.Map.VisibleCollectibles.Where(c=>c.TileIndex==tile ||
               c.CollectibleIndex==prior.CollectibleIndex).Take(2).ToArray() is not [var item] ||
           !UnitSite(item.DefinitionName) || item.CollectibleType!=item.DefinitionName || item.TileIndex!=tile ||
           item.CollectibleIndex!=prior.CollectibleIndex || !item.IsVisible || item.IsCollected || item.DetectedThroughFog ||
           item.Column!=prior.Column || item.Row!=prior.Row || item.TerritoryIndex!=prior.TerritoryIndex ||
           item.IsAvailableToCollect!=true || after.Map.VisibleCollectibles.Any(c=>c==null ||
               c.TileIndex==tile || c.CollectibleIndex==item.CollectibleIndex) ||
           !FreshCollection(before,after,item,id))return null;

        var older=old.ToDictionary(a=>a.ArmyGuid);
        var later=now.ToDictionary(a=>a.ArmyGuid);
        if(!older.All(pair=>later.TryGetValue(pair.Key,out var same) && SameMovementRoster(pair.Value,same) &&
           pair.Value.Units.All(u=>same.Units.Single(member=>member.UnitGuid==u.UnitGuid).DefinitionName==u.DefinitionName)))
            return null;
        if(now.Count==old.Count)return new(tile,id,null);
        if(now.Count!=old.Count+1)return null;
        var extra=now.Single(a=>!older.ContainsKey(a.ArmyGuid));
        if(extra.Units.Count!=1 || extra.TileIndex==tile || now.Count(a=>a.TileIndex==extra.TileIndex)!=1 ||
           !RouteDisclosure.CurrentCell(after,extra.TileIndex) || extra.IsLocked!=false || extra.IsRetreating!=false ||
           extra.OwnCondition?.IsLockedByBattle!=false || extra.GoToDestinationTileIndex.HasValue ||
           extra.OwnCondition.HasGoToAction!=false || extra.IsAutoExplore!=false || extra.State!="Idle")return null;
        var cell=FieldOperationRules.Visible(after,extra.TileIndex);
        if(cell==null || (cell.VisibleArmyGuid!=0 && cell.VisibleArmyGuid!=extra.ArmyGuid) ||
           cell.Column!=extra.Column || cell.Row!=extra.Row ||
           extra.TerritoryIndex<0 || cell.TerritoryIndex!=extra.TerritoryIndex)return null;
        if(current.VisibleArmyGuid==0 || cell.VisibleArmyGuid==0)return new(tile,id,null,MissingMarker:true);
        return new(tile,id,extra);
    }

    internal static string? UnitSiteReading(GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(ObserveUnitSite(cmd,ticket,before,after) is not {} proof)return null;
        if(proof.MissingMarker)
            return FormattableString.Invariant($"Unit curiosity collected by army {proof.Army} on tile {proof.Tile}. Rewards unconfirmed. Check the military panel");
        string prefix=FormattableString.Invariant($"Unit curiosity collected by army {proof.Army} on tile {proof.Tile}. Roster F{after.Meta.SandboxFrame}");
        return proof.Addition is {} extra
            ? prefix+FormattableString.Invariant($" shows new own army {extra.ArmyGuid} with unit {extra.Units[0].UnitGuid} at ({extra.Column},{extra.Row}). Cause unconfirmed")
            : prefix+" has no new army yet. Reward unconfirmed. Check the military panel on a later frame before issuing orders";
    }

    private static bool PendingOwnMarker(EmpireCompleteHumanView before,EmpireCompleteHumanView after,MarchReading move,bool unitSite)
    {
        // A roster position and an empty live marker are different reads. Only the focused
        // formation's arrival may trigger this bounded read, never a request for an unseen tile.
        if(!CollectionView(before) || !CollectionView(after) || !CollectionRoster(before) || !CollectionRoster(after) ||
           !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion) || before.Meta.WorldWrap!=after.Meta.WorldWrap ||
           before.Meta.EmpireGuid!=after.Meta.EmpireGuid || before.Military.OwnArmies.Count!=after.Military.OwnArmies.Count ||
           before.Map.VisibleCollectibles.Any(x=>x==null) || after.Map.VisibleCollectibles.Any(x=>x==null) ||
           before.Map.ExploredHexTiles.Any(x=>x==null) || after.Map.ExploredHexTiles.Any(x=>x==null) ||
           before.Military.VisibleForeignArmies==null || before.Military.VisibleForeignArmies.Any(x=>x==null ||
               x.ArmyGuid==move.Army || x.TileIndex==move.Target || x.TileIndex==move.Positions[0].Tile))return false;

        var later=after.Military.OwnArmies.ToDictionary(x=>x.ArmyGuid);
        if(!before.Military.OwnArmies.All(a=>later.TryGetValue(a.ArmyGuid,out var b) && SameMovementRoster(a,b) &&
            a.Units.All(u=>b.Units.Single(k=>k.UnitGuid==u.UnitGuid).DefinitionName==u.DefinitionName)))return false;
        var first=before.Military.OwnArmies.SingleOrDefault(a=>a.ArmyGuid==move.Army);
        var last=later.GetValueOrDefault(move.Army);
        static bool Available(ArmyCompleteState a)=>a is {State:"Idle",IsLocked:false,IsAutoExplore:false,
            IsRetreating:false,GoToDestinationTileIndex:null,GoToDestinationTurn:null,OwnCondition:{IsLockedByBattle:false,
                HasGoToAction:false,CanFurtherGoToAction:false,OwnRosterVerified:true}};
        if(first==null || last==null || !Available(first) || !Available(last) || first.TileIndex!=move.Positions[0].Tile ||
           first.TileIndex==move.Target || last.TileIndex!=move.Target ||
           before.Military.OwnArmies.Any(a=>a.TileIndex==move.Target || a!=first && a.TileIndex==first.TileIndex) ||
           !RouteDisclosure.CurrentCell(before,first.TileIndex) || !RouteDisclosure.CurrentCell(before,move.Target) ||
           !RouteDisclosure.CurrentCell(after,move.Target) ||
           FieldOperationRules.Visible(before,first.TileIndex)?.VisibleArmyGuid!=move.Army ||
           before.Map.ExploredHexTiles.Count(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==move.Army)!=1 ||
           FieldOperationRules.Visible(before,move.Target) is not {VisibleArmyGuid:0} prior ||
           FieldOperationRules.Visible(after,move.Target) is not {VisibleArmyGuid:0,CollectibleIndex:-1} current ||
           last.TerritoryIndex<0 || prior.TerritoryIndex!=last.TerritoryIndex || current.TerritoryIndex!=last.TerritoryIndex ||
           prior.Column!=last.Column || current.Column!=last.Column || prior.Row!=last.Row || current.Row!=last.Row ||
           after.Map.VisibleCollectibles.Any(c=>c.TileIndex==move.Target))return false;

        var items=before.Map.VisibleCollectibles;
        if(prior.CollectibleIndex==-1)return !unitSite && items.All(c=>c.TileIndex!=move.Target);
        // A second-era unit site needs both independent checks. Do not admit a failed site through the marker path.
        return prior.CollectibleIndex>=0 && items.Where(c=>c.TileIndex==move.Target ||
            c.CollectibleIndex==prior.CollectibleIndex).Take(2).ToArray() is [var item] && item.TileIndex==move.Target &&
            item.CollectibleIndex==prior.CollectibleIndex &&
            (unitSite ? item.DefinitionName==SecondEraUnit : !UnitSite(item.DefinitionName)) &&
            !string.IsNullOrWhiteSpace(item.DefinitionName) && item.CollectibleType==item.DefinitionName &&
            item.IsVisible && !item.IsCollected && !item.DetectedThroughFog && item.IsAvailableToCollect==true &&
            item.Column==prior.Column && item.Row==prior.Row && item.TerritoryIndex==prior.TerritoryIndex &&
            after.Map.VisibleCollectibles.All(c=>c.CollectibleIndex!=item.CollectibleIndex) &&
            FreshCollection(before,after,item,move.Army);
    }

    private static Task<EmpireCompleteHumanView> RefreshArrivalRoster(ToolSessionContext ctx,GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MarchWindow? positions,LlmToolCall call,TimeSpan elapsed,CancellationToken ct) =>
        elapsed>=TimeSpan.FromSeconds(45) ? Task.FromResult(after) :
            ReadCollectionWithinAsync(cmd,ticket,before,after,positions,call,
                (v,delay,token)=>ctx.RefreshViewAfterMutationAsync(v,true,true,token,settleDelayMs:delay),
                ()=>ctx.InputClosed || ctx.LastRefreshFailed,ctx.MarkRefreshFailed,ct,TimeSpan.FromSeconds(45)-elapsed);

    // Require the identical public pickup notification. ObserveUnitSite already verifies
    // its army, collectible, tile, viewer and turn in both field representations.
    private static bool RetainedPickup(EmpireCompleteHumanView before, EmpireCompleteHumanView first,
        EmpireCompleteHumanView current)
    {
        var seen=before.EventsAndNotifications.RecentNotifications.Select(n=>n.NotificationId).ToHashSet();
        var additions=first.EventsAndNotifications.RecentNotifications
            .Where(n=>n.DataType=="CuriosityCollectedNotificationData" && !seen.Contains(n.NotificationId)).Take(2).ToArray();
        var latest=current.EventsAndNotifications.RecentNotifications
            .Where(n=>n.DataType=="CuriosityCollectedNotificationData" && !seen.Contains(n.NotificationId)).Take(2).ToArray();
        return additions is [var a] && latest is [var b] && a.NotificationId==b.NotificationId &&
            first.Military.OwnArmies.All(x=>current.Military.OwnArmies.Any(y=>x.ArmyGuid==y.ArmyGuid &&
                x.TileIndex==y.TileIndex && SameMovementRoster(x,y)));
    }

    // One read normally. Only a verified second-era pickup plus an unchanged missing
    // marker on the same frame can use a second read. No order delegate is available.
    internal static Task<EmpireCompleteHumanView> ReadCollectionRosterAsync(GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MarchWindow? positions,LlmToolCall call,
        Func<EmpireCompleteHumanView,int,CancellationToken,Task<EmpireCompleteHumanView>> read,
        Func<bool> stopped,Action markFailed,CancellationToken ct)
        =>ReadCollectionWithinAsync(cmd,ticket,before,after,positions,call,read,stopped,markFailed,ct,TimeSpan.FromMilliseconds(2200));

    internal static async Task<EmpireCompleteHumanView> ReadCollectionWithinAsync(GameActionCommandDto cmd,
        GameActionResultDto ticket,EmpireCompleteHumanView before,EmpireCompleteHumanView after,
        MarchWindow? positions,LlmToolCall call,
        Func<EmpireCompleteHumanView,int,CancellationToken,Task<EmpireCompleteHumanView>> read,
        Func<bool> stopped,Action markFailed,CancellationToken ct,TimeSpan marchRemaining)
    {
        ct.ThrowIfCancellationRequested();
        if(stopped() || positions==null || positions.ArrivalReadStarted)return after;
        var (movement,gap)=positions.ForReceipt(after,cmd,ticket,call);
        if(movement==null)return after;
        bool unitSite=ObserveUnitSite(cmd,ticket,before,after) is {Addition:null,MissingMarker:false};
        bool marker=gap!=null && PendingOwnMarker(before,after,movement,unitSite);
        if(!unitSite && !marker || stopped() || !positions.BeginArrivalRead())return after;
        bool paired=marker && unitSite;
        var budget=TimeSpan.FromMilliseconds(2200);
        if(marchRemaining<budget)budget=marchRemaining;
        if(paired && budget<=TimeSpan.FromMilliseconds(550))return after;
        using var limit=paired ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
        limit?.CancelAfter(budget);
        var timer=paired ? System.Diagnostics.Stopwatch.StartNew() : null;
        var current=after;
        for(int i=0;i<(paired?2:1);i++)
        {
            if(stopped())break;
            ct.ThrowIfCancellationRequested();
            EmpireCompleteHumanView latest;
            try { latest=await read(current,marker?550:280,limit?.Token??ct); }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested && limit?.IsCancellationRequested==true)
            { return current; }
            ct.ThrowIfCancellationRequested();
            if(stopped())return current;
            if(limit?.IsCancellationRequested==true || timer?.Elapsed>=budget ||
               latest?.Meta==null || !PlayerViewBoundary.SameFrameScope(current,latest) ||
               latest.Meta.BridgeVersion!=current.Meta.BridgeVersion || latest.Meta.WorldSeed.HasValue || !latest.Meta.IsAlive ||
               latest.Meta.EmpireGuid!=current.Meta.EmpireGuid || latest.Meta.WorldWidth!=current.Meta.WorldWidth ||
               latest.Meta.WorldHeight!=current.Meta.WorldHeight || latest.Meta.WorldWrap!=current.Meta.WorldWrap ||
               latest.Meta.SeatObservationSequence is not >0 || latest.Meta.SeatObservationSequence<=current.Meta.SeatObservationSequence ||
               latest.Meta.CapturedAtUtc<=current.Meta.CapturedAtUtc || latest.Meta.SandboxFrame<current.Meta.SandboxFrame ||
               latest.UnavailableSections?.Count!=0 || latest.Map?.HexTilesIncluded!=true ||
               latest.Military?.OwnArmies==null)
            {
                markFailed();
                return current;
            }
            if(latest.Meta.SandboxFrame>current.Meta.SandboxFrame)positions.Add(latest);
            else positions.UpdateArrival(latest);
            if(marker)positions.RememberMarkerGap(movement.Positions[^1]);
            current=latest;
            if(!paired || i!=0 || current.Meta.SandboxFrame!=after.Meta.SandboxFrame ||
               limit!.IsCancellationRequested || timer!.Elapsed+TimeSpan.FromMilliseconds(550)>=budget ||
               positions.ForReceipt(current,cmd,ticket,call) is not ({} updated,not null) ||
               ObserveUnitSite(cmd,ticket,before,current) is not {Addition:null,MissingMarker:false} ||
               !PendingOwnMarker(before,current,updated,true) || !RetainedPickup(before,after,current))break;
        }
        return current;
    }
}
