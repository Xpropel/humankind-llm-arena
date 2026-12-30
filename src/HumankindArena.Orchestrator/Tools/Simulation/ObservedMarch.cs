using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;
public sealed partial class SimulationOrderToolHandler
{
    // Scoped to a single tool invocation. Keep only observed player positions.
    // A same-frame roster reread can restamp the last arrival, never add a step.
    internal sealed class MarchWindow
    {
        readonly EmpireCompleteHumanView start;
        readonly ArmyCompleteState initial;
        readonly int target;
        readonly string roster,orderId;
        readonly List<MarchPosition> points=[];
        bool invalid;
        int arrivalRead;
        MarchPosition? pendingAt;
        internal bool ArrivalReadStarted=>Volatile.Read(ref arrivalRead)!=0;
        internal bool BeginArrivalRead()=>Interlocked.CompareExchange(ref arrivalRead,1,0)==0;
        internal void RememberMarkerGap(MarchPosition position)
        {
            if(!invalid && ArrivalReadStarted && points.Count>=2 && position.Tile==target && points[^1].Tile==target &&
               position.Frame<=points[^1].Frame && position.Observation<points[^1].Observation &&
               position.CapturedAtUtc<points[^1].CapturedAtUtc)pendingAt=position;
        }

        private MarchWindow(EmpireCompleteHumanView view,ArmyCompleteState army,int destination,string signature,string action)
        {
            start=view;initial=army;target=destination;roster=signature;orderId=action;
            Add(view);
        }
        internal static MarchWindow? Open(EmpireCompleteHumanView view,GameActionCommandDto cmd,GameActionResultDto result)
        {
            if(cmd.ActionType!="move_army" || cmd.Parameters==null || !IdentifiedObservation(view) ||
                !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) ||
                !BoundNativeTicket(cmd,result,"OrderGoTo") || !ConsistentNativeResult(result) ||
                !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
                id==0 || !int.TryParse(cmd.Parameters.GetValueOrDefault("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int dest) ||
                view.Military?.OwnArmies?.Where(a=>a?.ArmyGuid==id).Take(2).ToArray() is not [var first] ||
                MarchReading.RosterOf(first) is not string units || first.TileIndex==dest)return null;
            return new(view,first,dest,units,cmd.ActionId);
        }
        internal void Add(EmpireCompleteHumanView v)=>Record(v,false);
        internal void UpdateArrival(EmpireCompleteHumanView v)=>Record(v,true);

        // A listed destination and the GoTo flag are separate player readings.
        // Observe only the existing pending loop. A new frame at the same intermediate
        // position replaces the sample clock, never an extra step or an arrival.
        internal void ObservePendingRoute(EmpireCompleteHumanView prior,EmpireCompleteHumanView current,
            GameActionCommandDto cmd,GameActionResultDto ticket,LlmToolCall call,bool usable)
        {
            if(invalid || ArrivalReadStarted || points.Count<2 || !initial.IsRetreating)return;
            var last=points[^1];
            bool Stationary(EmpireCompleteHumanView v,bool waiting) =>
                v?.Meta is {IsAlive:true,EmpireGuid:>0} m && m.EmpireGuid==start.Meta.EmpireGuid &&
                v.Military?.OwnArmies is {} own && own.Count==v.Military.OwnArmiesTotalCount &&
                own.All(other=>other!=null) && FieldIdentity.Army(v,initial.ArmyGuid) is
                    {State:"Idle",IsLocked:false,IsAutoExplore:false,IsRetreating:true,
                     OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false,
                        HasGoToAction:bool active,CanFurtherGoToAction:false}} a &&
                (!waiting || !active) && !(a.ViewerBattleSlot>=0 || a.NativeBattleIndex>=0) &&
                a.TileIndex==last.Tile && a.GoToDestinationTileIndex==target &&
                a.Units is {Count:>0} units && units.Count==a.UnitsTotalCount &&
                units.All(u=>u is {MovementRatioExact:0,MovementRatio:0}) && MarchReading.RosterOf(a)==roster &&
                RouteDisclosure.CurrentCell(v,last.Tile) && RouteDisclosure.CurrentCell(v,target);

            if(!usable || last.Tile==target || last.Tile==initial.TileIndex || cmd.Parameters is not {Count:3} ||
                initial.GoToDestinationTileIndex!=null || initial.GoToDestinationTurn!=null ||
                initial.OwnCondition?.HasGoToAction!=false || ticket.PathResultStatus!="Success" ||
                !Stationary(prior,true) || !Stationary(current,false) || !SameSelection(cmd,call) ||
                !BoundNativeChange(cmd,ticket,"OrderGoTo",start,prior) ||
                !BoundNativeChange(cmd,ticket,"OrderGoTo",start,current) || !ConsistentNativeResult(ticket) ||
                prior.Meta.SandboxFrame!=last.Frame || prior.Meta.SeatObservationSequence!=last.Observation ||
                prior.Meta.CapturedAtUtc!=last.CapturedAtUtc)
            {
                invalid=true;
                return;
            }
            Add(current);
        }

        private void Record(EmpireCompleteHumanView v,bool refreshArrival)
        {
            if(invalid)return;
            invalid=true;
            if(!PlayerViewBoundary.SameFrameScope(start,v) || v.Meta.BridgeVersion!=start.Meta.BridgeVersion ||
                v.UnavailableSections?.Count!=0 || v.Meta.WorldSeed.HasValue || v.Meta.CapturedAtUtc==default ||
                v.Meta.SeatObservationSequence is not >0 || v.Meta.SandboxFrame<0 || v.Meta.Turn<1 ||
                v.Military?.OwnArmies?.Where(a=>a?.ArmyGuid==initial.ArmyGuid).Take(2).ToArray() is not [var army] ||
                !MovementCellsMatch(start.Meta,v.Meta,initial,army,target) || MarchReading.RosterOf(army)!=roster ||
                !RouteDisclosure.CurrentCell(v,army.TileIndex) || army.IsAutoExplore==true ||
                army.OwnCondition?.IsLockedByBattle!=false || !SameMovementRoster(initial,army))return;
            var point=new MarchPosition(v.Meta.SandboxFrame,v.Meta.SeatObservationSequence.Value,
                v.Meta.CapturedAtUtc.ToUniversalTime(),army.TileIndex);
            if(points.Count==0){points.Add(point);invalid=false;return;}
            var last=points[^1];
            if(point.Frame<last.Frame || point.Observation<=last.Observation || point.CapturedAtUtc<=last.CapturedAtUtc ||
                point.Frame==last.Frame && (!refreshArrival || points.Count<2 || last.Tile!=target || point.Tile!=target) ||
                refreshArrival && (last.Frame!=point.Frame || army.OwnCondition.HasGoToAction!=false ||
                    army.GoToDestinationTileIndex.HasValue || army.IsLocked!=false || army.State!="Idle") ||
                army.GoToDestinationTileIndex is >=0 && army.GoToDestinationTileIndex!=target && point.Tile!=initial.TileIndex ||
                last.Tile==target && point.Tile!=target)return;
            if(point.Tile!=last.Tile){
                if(points.Count>=12)return;
                points.Add(point);
            }else if(points.Count>1)points[^1]=point;
            invalid=false;
        }

        private bool BoundPositions(EmpireCompleteHumanView after,GameActionCommandDto cmd,GameActionResultDto result,LlmToolCall call,
            out int horizon)
        {
            horizon=0;
            if(invalid || points.Count<2 || !BoundNativeChange(cmd,result,"OrderGoTo",start,after) ||
                !ConsistentNativeResult(result) || !SameSelection(cmd,call) ||
                points[^1].Frame!=after.Meta.SandboxFrame || points[^1].Observation!=after.Meta.SeatObservationSequence ||
                points[^1].CapturedAtUtc!=after.Meta.CapturedAtUtc ||
                after.Military?.OwnArmies?.Where(a=>a?.ArmyGuid==initial.ArmyGuid).Take(2).ToArray() is not [var last] ||
                points[^1].Tile!=last.TileIndex || last.TileIndex==initial.TileIndex ||
                last.TileIndex!=target && (last.GoToDestinationTileIndex!=target || last.OwnCondition?.HasGoToAction!=true) ||
                MarchReading.RosterOf(last)!=roster ||
                !int.TryParse(cmd.Parameters.GetValueOrDefault("maxTurns"),NumberStyles.None,CultureInfo.InvariantCulture,out horizon) ||
                horizon<1)return false;
            return true;
        }
        internal MarchReading? Finish(EmpireCompleteHumanView after,GameActionCommandDto cmd,GameActionResultDto result,LlmToolCall call)
        {
            if(!BoundPositions(after,cmd,result,call,out int horizon))return null;
            // Even if sight changed during movement this receipt cannot be
            // used to probe a tile that was hidden at either endpoint.
            if(points.Any(p=>!RouteDisclosure.CurrentCell(start,p.Tile) || !RouteDisclosure.CurrentCell(after,p.Tile)))return null;
            var m=start.Meta;
            return new(m.EmpireIndex,m.Turn,initial.ArmyGuid,m.WorldWidth,m.WorldHeight,target,horizon,
                MarchReading.ScopeOf(m),MarchReading.Digest(call.ArgumentsJson),MarchReading.Digest(cmd.ActionId),roster,points.ToArray()){MarkerPendingAt=pendingAt};
        }
        // Keep the observed positions and ticket result independent of map markers.
        internal (MarchReading? Movement,string? Gap) ForReceipt(EmpireCompleteHumanView after,GameActionCommandDto cmd,
            GameActionResultDto result,LlmToolCall call)
        {
            var movement=Finish(after,cmd,result,call);
            if(movement==null || movement.Positions[^1].Tile!=target || initial.OwnCondition?.OwnRosterVerified!=true ||
                initial.UnitsTotalCount!=initial.Units.Count || !start.Meta.IsAlive || start.Meta.EmpireGuid==0 ||
                after.Meta.EmpireGuid!=start.Meta.EmpireGuid)return (movement,null);
            return (movement,LiveMapDatabase.ArrivalMarkerGap(after,initial.ArmyGuid,target));
        }

        internal (MarchReading? Movement,string Message) DescribeArrival(string feedback,
            EmpireCompleteHumanView after,GameActionCommandDto cmd,GameActionResultDto result,LlmToolCall call)
        {
            var (movement,gap)=ForReceipt(after,cmd,result,call);
            if (movement != null && gap == null && initial.IsRetreating)
                feedback = RetreatingRouteRead(feedback,cmd,result,start,after,movement);
            return (movement,movement==null
                ? WithRosterOnlyCaution(feedback,after,cmd,result,call)
                : WithArrivalMarker(feedback,movement,gap));
        }

        // A position series can be withheld by the two-view sight rule. Keep
        // that series private. Qualify the already reported destination alone.
        internal string WithRosterOnlyCaution(string feedback,EmpireCompleteHumanView after,
            GameActionCommandDto cmd,GameActionResultDto result,LlmToolCall call)
        {
            if(!BoundPositions(after,cmd,result,call,out int horizon) || horizon!=1 || cmd.Parameters.Count!=3 ||
                result.PathResultStatus!="Success" || points[^1].Tile!=target || start.Meta.EmpireGuid==0 ||
                after.Meta.EmpireGuid!=start.Meta.EmpireGuid || !start.Meta.IsAlive || !after.Meta.IsAlive ||
                !RouteDisclosure.CurrentCell(start,target) || !RouteDisclosure.CurrentCell(after,target) ||
                FieldIdentity.Visible(start,target) is not {VisibleArmyGuid:0} prior ||
                FieldIdentity.Visible(after,target) is not {VisibleArmyGuid:0} current ||
                FieldIdentity.Visible(start,initial.TileIndex)?.VisibleArmyGuid!=initial.ArmyGuid ||
                start.Map.ExploredHexTiles.Count(h=>h.VisibilityState=="LiveVisible" && h.VisibleArmyGuid==initial.ArmyGuid)!=1 ||
                start.Military.VisibleForeignArmies==null || start.Military.OwnSquadrons==null ||
                start.Military.VisibleForeignArmies.Any(x=>x==null || x.ArmyGuid==initial.ArmyGuid ||
                    x.TileIndex==target || x.TileIndex==initial.TileIndex) ||
                start.Military.OwnArmies.Any(x=>x==null || x.TileIndex==target || x!=initial && x.TileIndex==initial.TileIndex) ||
                FieldIdentity.Army(after,initial.ArmyGuid) is not {} end || end.TileIndex!=target ||
                end.TerritoryIndex<0 || current.TerritoryIndex!=end.TerritoryIndex || prior.TerritoryIndex!=end.TerritoryIndex)return feedback;
            static bool Ready(ArmyCompleteState a)=>a is {State:"Idle",IsLocked:false,IsRetreating:false,IsAutoExplore:false,
                UnitsTotalCount:1,Units:{Count:1},GoToDestinationTileIndex:null,GoToDestinationTurn:null,
                OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:false,HasGoToAction:false,CanFurtherGoToAction:false}};
            if(!Ready(initial) || !Ready(end) ||
                initial.Units[0].MovementRatioExact is not decimal first || first is <=0 or >1 ||
                end.Units[0].MovementRatioExact is not decimal now || now<0 || now>=first ||
                initial.Units[0].MovementRatio!=(float)first || end.Units[0].MovementRatio!=(float)now ||
                end.MovementSpeed is not float speed || !float.IsFinite(speed) || speed<=0 || initial.MovementSpeed!=speed ||
                (float)first<=(float)now || now>0 && (float)now*speed<0.05f)return feedback;
            var uid=initial.Units[0].UnitGuid;
            if(start.Military.OwnArmies.Any(a=>a!=initial && (a.Units==null || a.Units.Any(u=>u==null || u.UnitGuid==uid))) ||
                start.Military.OwnSquadrons.Any(s=>s?.Units==null || s.Units.Any(u=>u==null || u.UnitGuid==uid)))return feedback;
            int revealed=Math.Max(0,after.Map.ExploredTileCount-start.Map.ExploredTileCount);
            string mp=EnginePanelInspector.FormatArmyMpDisplay((float)now,speed);
            string cost=FormattableString.Invariant($" [Observed MP {(float)first*speed:0.###} -> {(float)now*speed:0.###}. ")+
                "Base terrain costs alone may differ from the actual path. Check map_route before movement.]";
            string prefix=FormattableString.Invariant($"Army `{end.ArmyGuid}` now at `({end.Column},{end.Row})` in Terr#{end.TerritoryIndex} (MP={mp}{cost}, MultiTurnGoTo=`None`, NewlyRevealedHexes=`+{revealed}`, LiveCuriosityPins=`");
            if(string.IsNullOrEmpty(feedback) || !feedback.StartsWith(prefix,StringComparison.Ordinal) ||
                !feedback.EndsWith("`).",StringComparison.Ordinal) || feedback.Length<=prefix.Length+3 ||
                !int.TryParse(feedback.AsSpan(prefix.Length,feedback.Length-prefix.Length-3),NumberStyles.None,CultureInfo.InvariantCulture,out int pins) ||
                pins.ToString(CultureInfo.InvariantCulture)!=feedback[prefix.Length..^3] ||
                LiveMapDatabase.ArrivalMarkerGap(after,initial.ArmyGuid,target) is not {Length:>0} caution)return feedback;
            return feedback+" "+caution;
        }

        bool SameSelection(GameActionCommandDto cmd,LlmToolCall call)=>call.Name=="move_army" &&
            cmd.ActionType==call.Name && cmd.ActionId==orderId && orderId==call.Id &&
            MarchReading.Selected(call.ArgumentsJson,cmd.Parameters,initial.ArmyGuid,target,start.Meta.WorldWidth,start.Meta.WorldHeight);
    }
    // A map notice may qualify a matching success line, never stand in for one.
    internal static string WithArrivalMarker(string feedback,MarchReading? movement,string? gap)
    {
        if(movement is not {Army:>0,Width:>0,Target:>=0,Positions.Length:>=2} ||
            movement.Positions[^1]?.Tile!=movement.Target || string.IsNullOrWhiteSpace(gap) ||
            string.IsNullOrEmpty(feedback) || feedback.IndexOfAny(['\r','\n'])>=0 ||
            gap.IndexOfAny(['\r','\n'])>=0 || feedback.Contains(gap,StringComparison.Ordinal))return feedback;
        string prefix=FormattableString.Invariant($"Army `{movement.Army}` now at `({movement.Target%movement.Width},{movement.Target/movement.Width})` in Terr#");
        return feedback.StartsWith(prefix,StringComparison.Ordinal) &&
            feedback.Contains("MultiTurnGoTo=`None`",StringComparison.Ordinal)?feedback+" "+gap:feedback;
    }

    // MarchReading.Delivered binds a complete line to the sampled positions.
    // An optional route preview must stay outside the observed line.
    internal static string WithMarchDetails(string message,MarchReading? movement,string hazard)
    {
        if(movement==null)return message+hazard;
        var text=message+"\n"+movement.Line();
        return string.IsNullOrWhiteSpace(hazard)?text:text+"\n"+hazard.TrimStart();
    }

    private static async Task<(string Notice,SeaRouteForecast? Forecast)> MarchHazardAsync(ToolSessionContext ctx,EmpireCompleteHumanView after,
        GameActionCommandDto cmd,string? args,CancellationToken ct)
    {
        if(cmd.ActionType!="move_army" || !ulong.TryParse(cmd.Parameters.GetValueOrDefault("armyGuid"),out var id) ||
            id==0 || after.Military.OwnArmies.Where(a=>a.ArmyGuid==id).Take(2).ToArray() is not [var army] ||
            army.OwnerEmpireIndex!=ctx.EmpireIndex || !army.CanLostAtSea || army.OwnCondition?.HasGoToAction!=true ||
            army.GoToDestinationTileIndex is not int target || target<0)return ("",null);
        if(!PlayerRouteInput.Parse(cmd.Parameters,out var options,out _) || options==null ||
            cmd.Parameters.GetValueOrDefault("tileIndex")!=target.ToString(CultureInfo.InvariantCulture))return ("",null);
        var query=new RoutePreviewRequestDto{
            ArmyGuid=id,ExpectedTurn=after.Meta.Turn,LoadId=after.Meta.LoadId,Options=options,
            ExpectedOriginTileIndex=army.TileIndex,TargetTileIndex=target
        };
        var path=await ctx.Bridge.TryPreviewArmyRouteAsync(ctx.EmpireIndex,query,ct);
        string warning=RemainingSeaRoute(after,army,query,path);
        return (warning,SeaRouteForecast.Read(after,army,query,path,cmd,args,warning));
    }

    // A refreshed route is a forecast from the position reached. Recheck
    // every leg against the view that is about to accompany the order reply.
    internal static string RemainingSeaRoute(EmpireCompleteHumanView after,ArmyCompleteState army,
        RoutePreviewRequestDto query,RoutePreviewResponseDto? path)
    {
        if(!IdentifiedObservation(after) || after.Meta is not {IsAlive:true,WorldSeed:null,WorldWidth:>0,WorldHeight:>0} m ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(after,0,6,20) || after.UnavailableSections is not {Count:0} ||
            army is not {ArmyGuid:>0,CanLostAtSea:true,OwnCondition.HasGoToAction:true,GoToDestinationTileIndex:int target} ||
            !ReferenceEquals(FieldIdentity.Army(after,army.ArmyGuid),army) || target==army.TileIndex ||
            !RouteDisclosure.CurrentCell(after,army.TileIndex) || !RouteDisclosure.CurrentCell(after,target) ||
            army.Column!=army.TileIndex%m.WorldWidth || army.Row!=army.TileIndex/m.WorldWidth ||
            query?.Options?.MaxTurns is not >0 || query.ArmyGuid!=army.ArmyGuid || query.LoadId!=m.LoadId ||
            query.ExpectedTurn!=m.Turn || query.TargetTileIndex!=target || query.ExpectedOriginTileIndex!=army.TileIndex ||
            path is not {Succeeded:true,TerrainOnly:false,RequestStatus:"Completed",PathResultStatus:"Success",TotalSteps:>0 and <=8192} ||
            path.ViewerEmpireIndex!=m.EmpireIndex || path.LoadId!=m.LoadId || path.Turn!=m.Turn ||
            path.ArmyGuid!=query.ArmyGuid || path.OriginTileIndex!=army.TileIndex || path.TargetTileIndex!=target ||
            !RouteDisclosure.Bound(query,path) || path.StepTileIndices[^1]!=target)return "";
        int index=1;
        foreach(var step in path.Steps){
            if(step.TurnIndex<index || !RouteDisclosure.CurrentCell(after,step.TileIndex) ||
                step.Column!=step.TileIndex%m.WorldWidth || step.Row!=step.TileIndex/m.WorldWidth)return "";
            index=step.TurnIndex;
        }
        return LiveMapDatabase.FormatGoToDeepWaterHazardBanner(after,army,path);
    }
}
