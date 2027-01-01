using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMissileFeedback317Tests(Action<string,Action> run)
    {
        const string id="synthetic-missile",tool="air_command",op="missile_strike";
        const string reason="Order OrderMissileStrike returned Invalid. Check current player restrictions and refresh the target.";
        const string original="ERROR [Invalid] "+reason;
        const string note="\nThe squadron and selected unit showed no flags on recheck. Target validity and rejection cause remain unknown.";

        static EmpireCompleteHumanView Page(bool later=false)
        {
            var v=FieldView();var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsReady=false;m.IsAlive=true;m.EmpireGuid=33;
            m.SandboxFrame=42;m.SeatObservationSequence=later?9:7;m.ObservationSequence=later?19:17;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(later?21:20);
            v.Military.OwnArmies.Clear();v.Military.VisibleForeignArmies.Clear();
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=0;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Military.OwnSquadrons.RemoveAt(0);
            var squad=v.Military.OwnSquadrons.Single();
            squad.SquadronState="Idle";squad.OwnSquadronType="Missile";
            return v;
        }
        static SquadronCompleteState Squad(EmpireCompleteHumanView v)=>v.Military.OwnSquadrons[0];
        static GameActionCommandDto Command()=>new(){ActionId=id,ActionType=op,
            Parameters=new(){{"squadronGuid","701"},{"unitGuid","73"},{"tileIndex","2"}}};
        static GameActionResultDto Ticket()=>new()
        {
            ActionId=id,ActionType=op,OrderType="OrderMissileStrike",OrderResponse="Invalid",
            PostOrderResponse="Invalid",PostOrderResponseValue=2,Message=reason,OutcomeKind=OrderOutcomeKind.Failed,
            EngineFailureFlags=[],ValidationStatus="Rechecked",ValidationFrame=42,ValidationReadings=[
                new(){Source="SquadronActionHelper.FillMissileStrikeFailures_SquadronPart",
                    Masks=[new(){EnumType="SquadronActionFailureFlags",MaskHex="0x0",Names=[]}]},
                new(){Source="SquadronActionHelper.FillMissileStrikeFailuresPerUnit",OwnUnitId=73,
                    Masks=[new(){EnumType="SquadronActionFailureFlags",MaskHex="0x0",Names=[]}]}]
        };
        static ToolSessionContext Seat(BridgeApiClient bridge,EmpireCompleteHumanView v)
        {
            bridge.BindLiveMatch(new(){IsInGame=true,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                PluginVersion=v.Meta.BridgeVersion,Turn=v.Meta.Turn,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(v.Meta.Turn);
            return new(v.Meta.Turn,1,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!){CurrentRoundIndex=3};
        }

        foreach(string scenario in new[]{"same frame","later frame","another member","refresh failure"})
        run("MissileFeedback317 dispatch "+scenario,()=>
        {
            var a=Page();var b=Page(true);var r=Ticket();
            if(scenario=="later frame")b.Meta.SandboxFrame++;
            if(scenario=="another member")r.ValidationReadings[1].OwnUnitId=74;
            PlayerViewBoundary.Check(a,1,a.Meta.GameId,a.Meta.Turn);
            PlayerViewBoundary.Check(b,1,b.Meta.GameId,b.Meta.Turn);
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=a.Meta.Turn,TotalCommands=1,FailedCount=1,Results=[r]});
            if(scenario=="refresh failure")wire.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            else wire.Add(b);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Seat(bridge,a);
            var call=new LlmToolCall{Id=id,Name=tool,
                ArgumentsJson="""{"op":"missile_strike","squadronId":"701","units":"73","x":2,"y":0}"""};
            using var scope=new InterruptedTool(ctx,call,3,1,"Interactive",1);
            ToolProcessOutcome result;
            bool fresh=true;
            try
            {
                result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],
                    TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson),a,default).GetAwaiter().GetResult();
                result=EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,a,result,ref fresh).Outcome;
            }
            finally { scope.Completed(); }
            var (cmd,ticket)=result.AuditedActions.Single();
            Assert(wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                ctx.LastRefreshFailed==(scenario=="refresh failure") &&
                ctx.NeedsFreshViewBeforeNextMutation==(scenario!="later frame") && fresh==(scenario=="later frame") &&
                cmd.ActionType==op && cmd.ActionId==id && cmd.Parameters.Count==3 &&
                cmd.Parameters["tileIndex"]=="2" && cmd.Parameters["squadronGuid"]=="701" && cmd.Parameters["unitGuid"]=="73" &&
                ticket.ActionId==id && ticket.Message==reason && ticket.VerificationMessage==null &&
                ticket.PostOrderResponseValue==2 && ticket.ValidationReadings.Count==2 &&
                OrderAudit.Kind(ticket)==OrderAudit.Rejected && OrderAudit.VerifiedActions([ticket])==0 &&
                !result.Succeeded && result.ErrorCode=="Invalid","Dispatch, refresh or rejection changed.");
            string expected=scenario=="same frame"?original+note:original;
            var proof=ToolDeliveryProof.Capture(result.Feedback,1,a.Meta.Turn,a,result.UpdatedView,
                call.Name,call.ArgumentsJson,action:id);
            Assert(result.Feedback==expected && proof!=null && proof.HasFullBody(expected) &&
                proof.HasFullBody(original)==(scenario!="same frame"),"Unexpected recheck explanation.");
            ctx.RecordToolOutcomeForRejectionFeedback(tool,result.TargetKey,false,result.ErrorCode,result.Feedback);
            Assert(ctx.CollectTopUnrecoverableRejections().Single()=="[Invalid @ air_command] "+original,
                "A single order's recheck entered later rejection history.");
        });

        void Probe(string label,Action<GameActionResultDto>? ticket=null,Action<EmpireCompleteHumanView>? post=null,
            Action<EmpireCompleteHumanView>? pre=null,Action<GameActionCommandDto>? command=null,
            Action<ToolSessionContext>? session=null,string expected="")
        {
            run("MissileFeedback317 "+label,()=>
            {
                var a=Page();var b=Page(true);var r=Ticket();var c=Command();var wire=new ScriptedObservations();
                using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
                var ctx=Seat(bridge,a);
                ticket?.Invoke(r);post?.Invoke(b);pre?.Invoke(a);command?.Invoke(c);session?.Invoke(ctx);
                Assert(SimulationOrderToolHandler.FlightRecheckDetail(ctx,id,c,r,a,b)==expected &&
                    wire.Requests.Count==0,"Unexpected recheck or extra read for "+label);
            });
        }

        Probe("no aggregate flags",r=>r.EngineFailureFlags=null,expected:note);
        Probe("same-frame refresh required",session:c=>c.NeedsFreshViewBeforeNextMutation=true,expected:note);
        Probe("wrong command",command:c=>c.ActionId="other");
        Probe("wrong member",command:c=>c.Parameters["unitGuid"]="74");
        Probe("other squadron",command:c=>c.Parameters["squadronGuid"]="702");
        Probe("extra key",command:c=>c.Parameters["unitGuids"]="73");
        Probe("noncanonical tile",command:c=>c.Parameters["tileIndex"]="02");
        Probe("other ticket",r=>r.ActionId="other");
        Probe("wrong action",r=>r.ActionType="nuclear_strike");
        Probe("wrong order",r=>r.OrderType="OrderNuclearStrike");
        Probe("local refusal",r=>r.OrderType="PreFlightValidation");
        Probe("no post",r=>r.PostOrderResponse=null);
        Probe("another value",r=>r.PostOrderResponseValue=1);
        Probe("pending",r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
        Probe("timeout",r=>r.IsTimeout=true);
        Probe("accepted",r=>r.Succeeded=true);
        Probe("specific explanation",r=>r.Message+=" More.");
        Probe("specific cause",r=>r.FailureCode="Other");
        Probe("another receipt",r=>r.ObservedAirReport=new());
        Probe("named failure",r=>r.EngineFailureFlags=["Other"]);
        Probe("no recheck",r=>r.ValidationStatus=null);
        Probe("wrong frame",r=>r.ValidationFrame=43);
        Probe("missing reading",r=>r.ValidationReadings.RemoveAt(1));
        Probe("extra reading",r=>r.ValidationReadings.Add(r.ValidationReadings[0]));
        Probe("wrong order of readings",r=>r.ValidationReadings.Reverse());
        Probe("actor with unit",r=>r.ValidationReadings[0].OwnUnitId=73);
        Probe("unbound member",r=>r.ValidationReadings[1].OwnUnitId=null);
        foreach(int i in new[]{0,1})
        {
            Probe("source "+i,r=>r.ValidationReadings[i].Source="Other");
            Probe("accepted predicate "+i,r=>r.ValidationReadings[i].Accepted=true);
            Probe("refused predicate "+i,r=>r.ValidationReadings[i].Accepted=false);
            Probe("foreign provider "+i,r=>r.ValidationReadings[i].ProviderEmpireIndex=2);
            Probe("conditions "+i,r=>r.ValidationReadings[i].Conditions=new());
            Probe("missing mask "+i,r=>r.ValidationReadings[i].Masks.Clear());
            Probe("extra mask "+i,r=>r.ValidationReadings[i].Masks.Add(r.ValidationReadings[i].Masks[0]));
            Probe("different mask "+i,r=>r.ValidationReadings[i].Masks[0].EnumType="Other");
            Probe("set bit "+i,r=>r.ValidationReadings[i].Masks[0].MaskHex="0x1");
            Probe("named bit "+i,r=>r.ValidationReadings[i].Masks[0].Names=["Other"]);
            Probe("missing names "+i,r=>r.ValidationReadings[i].Masks[0].Names=null);
        }
        Probe("moved input clock",pre:v=>v.Meta.SandboxFrame--);
        Probe("stale seat clock",post:v=>v.Meta.SeatObservationSequence=7);
        Probe("stale global clock",post:v=>v.Meta.ObservationSequence=17);
        Probe("missing clock",post:v=>v.Meta.ObservationSequence=null);
        Probe("same time",post:v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(20));
        Probe("offset",post:v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)));
        Probe("other game",pre:v=>v.Meta.GameId="different");
        Probe("other load",post:v=>v.Meta.LoadId="different");
        Probe("other session",pre:v=>v.Meta.LoadId="different",post:v=>v.Meta.LoadId="different");
        Probe("other seat",post:v=>v.Meta.EmpireIndex=2);
        Probe("other owner",post:v=>v.Meta.EmpireGuid++);
        Probe("later turn",post:v=>v.Meta.Turn++);
        Probe("earlier protocol",pre:v=>v.Meta.BridgeVersion="0.6.19");
        Probe("partial",pre:v=>v.UnavailableSections.Add("Domain9.Military"));
        Probe("ready",post:v=>v.Meta.IsReady=true);
        Probe("inactive",pre:v=>v.Meta.IsAlive=false);
        Probe("refresh failed",session:c=>c.MarkRefreshFailed());
        Probe("reply only",session:c=>c.ReplyOnlyGuidance=true);
        Probe("after ready",session:c=>c.AfterReady=true);
        Probe("fogged",pre:v=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged");
        Probe("detected",post:v=>v.Map.ExploredHexTiles[2].VisibilityState="Detected");
        Probe("duplicate target",post:v=>{v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]);v.Map.ExploredTileCount++;});
        Probe("changed unit",post:v=>Squad(v).Units[0].UnitGuid=74);
        Probe("lost ability",pre:v=>Squad(v).Units[0].OwnAbilityTags.Clear());
        Probe("unverified",post:v=>Squad(v).OwnRosterVerified=false);
        Probe("locked",pre:v=>Squad(v).IsLockedByAirStrike=true);
        Probe("battle lock",post:v=>Squad(v).IsLockedByBattle=true);
        Probe("busy squadron",post:v=>Squad(v).SquadronState="OnMission");
        Probe("busy unit",pre:v=>Squad(v).Units[0].Operations.FlightState="OnMission");
        Probe("another member",post:v=>{Squad(v).Units.Add(new(){UnitGuid=74});Squad(v).UnitCount++;});
        Probe("duplicate roster",post:v=>v.Military.OwnSquadrons.Add(Squad(v)));
        Probe("other squadron alias",post:v=>v.Military.OwnSquadrons.Add(new()
            {SquadronGuid=702,OwnerEmpireIndex=1,UnitCount=1,OwnRosterVerified=true,Units=[new(){UnitGuid=73}]}));
        Probe("ground alias",pre:v=>v.Military.OwnArmies.Add(new(){ArmyGuid=12,OwnerEmpireIndex=1,Units=[new(){UnitGuid=73}]}));
    }
}
