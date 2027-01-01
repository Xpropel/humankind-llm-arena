using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunRouteReadHistory316Tests(Action<string,Action> Run)
    {
        static ToolSessionContext Context() => new(3,0,null!,null!,null!,null!);

        static EmpireCompleteHumanView View(int observation=5)
        {
            var v = new EmpireCompleteHumanView
            {
                Meta = new() {BridgeVersion="0.6.20",GameId="synthetic-game",LoadId="synthetic-load",
                    WorldWidth=2,WorldHeight=2,EmpireIndex=0,EmpireGuid=81,NumberOfMajorEmpires=2,
                    IsAlive=true,Turn=3,SandboxFrame=10,SeatObservationSequence=observation,
                    CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(observation)},
                Map = new() {HexTilesIncluded=true,TotalWorldTiles=4,ExploredTileCount=4,VisibleTileCount=4}
            };
            for (int i=0; i<4; i++) v.Map.ExploredHexTiles.Add(new()
            {
                TileIndex=i,Column=i%2,Row=i/2,VisibilityState="LiveVisible",
                VisibleArmyGuid=i==0 ? 7UL : i==3 ? 8UL : 0UL
            });
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;
            foreach (var (id,at) in new[]{(7UL,0),(8UL,3)})
                v.Military.OwnArmies.Add(new(){ArmyGuid=id,OwnerEmpireIndex=0,TileIndex=at,
                    Column=at%2,Row=at/2,UnitsTotalCount=1,Units=[new(){UnitGuid=id+100UL}]});
            return v;
        }

        static (LlmToolCall Call,ToolProcessOutcome Result,ToolCallAuditLine Row) Read(
            EmpireCompleteHumanView v, long batch, string answer, int tile=1, ulong actor=7,
            int horizon=1, bool? direct=null, bool reverse=false, EmpireCompleteHumanView? refreshed=null)
        {
            int x=tile%2,y=tile/2,origin=actor==7 ? 0 : 3;
            string id=actor.ToString(CultureInfo.InvariantCulture);
            var args=new Dictionary<string,object>{{"armyId",id},{"x",x},{"y",y},{"maxTurns",horizon}};
            if (direct.HasValue) args["acceptDirectTransition"]=direct.Value;
            var call=new LlmToolCall {Id=$"read-{batch}-{actor}-{tile}-{answer}",Name="map_route",
                ArgumentsJson=JsonSerializer.Serialize(reverse ? args.Reverse().ToDictionary(p=>p.Key,p=>p.Value) : args)};
            RouteReading? receipt=null;
            if (answer=="Confirmed")
            {
                var opts=new RouteOptions {MaxTurns=horizon,AcceptDirectTransition=direct};
                var q=new RoutePreviewRequestDto {ArmyGuid=actor,TargetTileIndex=tile,ExpectedOriginTileIndex=origin,
                    ExpectedTurn=3,LoadId=v.Meta.LoadId,Options=opts};
                var path=new RoutePreviewResponseDto
                {
                    ViewerEmpireIndex=0,ArmyGuid=actor,OriginTileIndex=origin,TargetTileIndex=tile,
                    LoadId=v.Meta.LoadId,Turn=3,EffectiveOptions=opts,Succeeded=true,RequestStatus="Completed",
                    PathResultStatus="Success",AStarResultStatus="Success",TotalSteps=1,TurnsRequired=1,
                    StepTileIndices=[tile],Steps=[new(){TileIndex=tile,Column=x,Row=y,IsExplored=true,
                        StepIndex=0,TurnIndex=1,TransitionFlags="None"}]
                };
                receipt=RouteReading.Capture(v,q,path,call.ArgumentsJson)
                    ?? throw new InvalidOperationException("The synthetic route was not accepted.");
            }
            var result=new ToolProcessOutcome(answer!="Unavailable",answer,new(),refreshed??v,
                answer=="Unavailable" ? "RoutePreviewUnavailable" : "",
                answer=="Unavailable" ? id : $"{id}->({x},{y})") {Route=receipt};
            var row=new ToolCallAuditLine {Turn=3,EmpireIndex=0,Round=1,ProviderCallSequence=batch,
                ToolCallId=call.Id,ToolName=call.Name,ArgumentsJson=call.ArgumentsJson,TargetKey=result.TargetKey,
                Succeeded=result.Succeeded,ErrorCode=result.ErrorCode,
                Delivery=ToolDeliveryProof.Capture(result.Feedback,0,3,v,result.UpdatedView,call.Name,call.ArgumentsJson,receipt)};
            return (call,result,row);
        }

        static void Commit(ToolSessionContext ctx, EmpireCompleteHumanView v,
            (LlmToolCall Call,ToolProcessOutcome Result,ToolCallAuditLine Row) item)
        {
            var (call,result,row)=item;
            string prior=row.TargetKey;
            var proof=row.Delivery;
            if (!ctx.RememberRoute(call,v,result,row))
                ctx.RecordToolOutcomeForRejectionFeedback(call.Name,result.TargetKey,result.Succeeded,result.ErrorCode,result.Feedback);
            if (prior!=row.TargetKey || result.TargetKey!=prior || !ReferenceEquals(proof,row.Delivery))
                throw new InvalidOperationException("Route history changed the audit or receipt.");
        }

        Run("RouteReadHistory316 retains a busy or concurrent read and clears only a later verified answer", () =>
        {
            var ctx=Context(); var v=View();
            Commit(ctx,v,Read(v,1,"Unavailable"));
            Commit(ctx,v,Read(v,1,"Confirmed"));
            Commit(ctx,v,Read(v,2,"AiSnapshotBusy"));
            var kept=ctx.CollectTopUnrecoverableRejections();
            Assert(kept.Count==1 && kept[0].Contains("map_route(7->(1,0))",StringComparison.Ordinal) &&
                !kept[0].Contains("synthetic",StringComparison.Ordinal) && !kept[0].Contains('\0'),
                "A simultaneous or busy read retired an unresolved request, or exposed an internal key.");
            Commit(ctx,v,Read(v,3,"Confirmed",reverse:true));
            Assert(ctx.CollectTopUnrecoverableRejections().Count==0,"A verified retry did not clear its own issue.");
        });

        Run("RouteReadHistory316 separates armies, destinations, horizons, endpoint options and unrelated tools", () =>
        {
            var ctx=Context(); var v=View();
            Commit(ctx,v,Read(v,1,"Unavailable"));
            Commit(ctx,v,Read(v,2,"Unavailable",tile:2));
            Commit(ctx,v,Read(v,3,"Unavailable",actor:8));
            Commit(ctx,v,Read(v,4,"Unavailable",horizon:2));
            Commit(ctx,v,Read(v,5,"Unavailable",direct:false));
            ctx.RecordToolOutcomeForRejectionFeedback("move_army","7",false,"PlayerPathUnavailable","other tool");
            Commit(ctx,v,Read(v,6,"Confirmed"));
            var left=ctx.CollectTopUnrecoverableRejections(20);
            Assert(left.Count==5 && left.Any(x=>x.Contains("7->(0,1)")) && left.Any(x=>x.Contains("8->(1,0)")) &&
                left.Count(x=>x.Contains("7->(1,0)"))==2,"A retry erased a different request.");
            Commit(ctx,v,Read(v,7,"Confirmed",tile:2));
            Commit(ctx,v,Read(v,8,"Confirmed",actor:8));
            Commit(ctx,v,Read(v,9,"Confirmed",horizon:2));
            Commit(ctx,v,Read(v,10,"Confirmed",direct:false));
            Assert(ctx.CollectTopUnrecoverableRejections() is [var line] && line.Contains("other tool"),
                "A different tool or route was affected.");
        });

        Run("RouteReadHistory316 does not reconcile missing evidence, a different load or an earlier clock", () =>
        {
            var ctx=Context(); var v=View();
            Commit(ctx,v,Read(v,4,"Unavailable"));
            var noProof=Read(v,5,"Confirmed"); noProof.Row.Delivery=null;
            Commit(ctx,v,noProof);
            var wrong=Read(v,6,"Confirmed"); wrong.Row.ArgumentsJson="{}";
            Commit(ctx,v,wrong);
            var changed=View(6); changed.Meta.LoadId="replacement";
            Commit(ctx,changed,Read(changed,7,"Confirmed"));
            var older=View(4);
            Commit(ctx,older,Read(older,8,"Confirmed"));
            var legacy=View(6); legacy.Meta.SeatObservationSequence=null;
            Commit(ctx,legacy,Read(legacy,9,"Confirmed"));
            var changedUnits=View(6); changedUnits.Military.OwnArmies[0].Units[0].UnitGuid=901;
            Commit(ctx,changedUnits,Read(changedUnits,10,"Confirmed"));
            var partial=View(6); partial.Military.OwnArmiesTotalCount=-1;
            Commit(ctx,partial,Read(partial,11,"Confirmed"));
            var mismatch=Read(v,12,"Confirmed"); mismatch.Row.ReceiptId="unrelated";
            Commit(ctx,v,mismatch);
            Assert(ctx.CollectTopUnrecoverableRejections().Count==1,"An unbound or stale result cleared a request.");
            var current=View(7);
            Commit(ctx,current,Read(current,13,"Confirmed"));
            Assert(ctx.CollectTopUnrecoverableRejections().Count==0,"A compatible current answer could not resolve the issue.");
        });

        Run("RouteReadHistory316 keeps legacy failures independent and respects a newer absence check", () =>
        {
            var ctx=Context(); var v=View(); var legacy=View();
            legacy.Meta.BridgeVersion="0.6.19";
            Commit(ctx,legacy,Read(legacy,1,"Unavailable"));
            var after=View(8);
            after.Military.OwnArmies.RemoveAt(0);
            after.Military.OwnArmyCount=after.Military.OwnArmiesTotalCount=1;
            after.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
            Commit(ctx,v,Read(v,2,"Unavailable",refreshed:after));
            Commit(ctx,v,Read(v,3,"Confirmed"));
            var pending=ctx.CollectTopUnrecoverableRejections();
            Assert(pending.Count==2 && pending.Any(s=>s.Contains("Cause unknown.")),
                "An older observation displaced a refreshed absence check or combined it with legacy history.");
            var later=View(9);
            Commit(ctx,later,Read(later,4,"Confirmed"));
            Assert(ctx.CollectTopUnrecoverableRejections() is [var line] && line.Contains("map_route(7)"),
                "A scoped receipt erased an unbound legacy failure.");
        });
    }
}
