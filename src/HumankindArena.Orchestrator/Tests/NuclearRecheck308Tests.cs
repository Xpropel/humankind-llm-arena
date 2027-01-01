using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunNuclearRecheck308Tests(Action<string,Action> run)
    {
        const string id="synthetic-unit-check",tool="air_command",op="nuclear_strike";
        const string reason="Order OrderNuclearStrike returned Invalid. Check current player restrictions and refresh the target.";
        const string original="ERROR [Invalid] "+reason;
        const string selector="nuclear:701:2,0";
        const string extra=" Engine rejection. Unit check only. No target verdict or cause."+
            " No flags for unit 73 at F42. Check view_panel(tab=\"military\",targetId=\""+selector+"\").";

        static EmpireCompleteHumanView Page(bool after=false)
        {
            var v=FieldView();
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsReady=false;m.IsAlive=true;m.EmpireGuid=33;
            m.SandboxFrame=42;m.SeatObservationSequence=after ? 9 : 7;m.ObservationSequence=after ? 19 : 17;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(after ? 21 : 20);
            v.Military.OwnArmies.Clear();v.Military.VisibleForeignArmies.Clear();
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Military.OwnSquadrons.RemoveAt(0);
            var s=v.Military.OwnSquadrons.Single();
            s.SquadronState="Idle";s.OwnSquadronType="Missile";
            s.Units.Single().OwnAbilityTags=["NuclearStrike"];
            // A different launcher targeted the same tile earlier. It explains nothing about this order.
            v.Military.ActiveNuclearStrikes.Add(new(){InstigatorEmpireIndex=m.EmpireIndex,
                OwnLauncherUnitGuid=89,TurnLaunched=m.Turn-1,TurnToTrigger=m.Turn,TargetTileIndex=2,
                TargetColumn=2,TargetRow=0,Radius=1,IsCanceled=false});
            return v;
        }

        static GameActionCommandDto Command()=>new(){ActionId=id,ActionType=op,
            Parameters=new(){{"squadronGuid","701"},{"unitGuid","73"},{"tileIndex","2"}}};
        static GameActionResultDto Ticket()=>new()
        {
            ActionId=id,ActionType=op,OrderType="OrderNuclearStrike",OrderResponse="Invalid",
            PostOrderResponse="Invalid",PostOrderResponseValue=2,Message=reason,OutcomeKind=OrderOutcomeKind.Failed,
            EngineFailureFlags=[],ValidationStatus="Rechecked",ValidationFrame=42,ValidationReadings=[
                new(){Source="SquadronActionHelper.FillNuclearFailuresPerUnit",OwnUnitId=73,
                    Masks=[new(){EnumType="SquadronActionFailureFlags",MaskHex="0x0",Names=[]}]}]
        };

        static ToolSessionContext Seat(BridgeApiClient bridge,EmpireCompleteHumanView v)
        {
            bridge.BindLiveMatch(new(){IsInGame=true,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                PluginVersion=v.Meta.BridgeVersion,Turn=v.Meta.Turn,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(v.Meta.Turn);
            return new(v.Meta.Turn,1,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!){CurrentRoundIndex=3};
        }

        foreach(string kind in new[]{"another launcher","no launches","another unit checked","refresh unavailable"})
        run("NuclearRecheck308 dispatch "+kind,()=>
        {
            var a=Page();var b=Page(true);var r=Ticket();
            if(kind=="no launches")
            {
                a.Military.ActiveNuclearStrikes.Clear();
                b.Military.ActiveNuclearStrikes.Clear();
            }
            if(kind=="another unit checked")r.ValidationReadings[0].OwnUnitId=89;
            PlayerViewBoundary.Check(a,1,a.Meta.GameId,a.Meta.Turn);
            PlayerViewBoundary.Check(b,1,b.Meta.GameId,b.Meta.Turn);
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=a.Meta.Turn,TotalCommands=1,FailedCount=1,Results=[r]});
            if(kind=="refresh unavailable")wire.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            else wire.Add(b);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Seat(bridge,a);
            var call=new LlmToolCall{Id=id,Name=tool,
                ArgumentsJson="""{"op":"nuclear_strike","squadronId":"701","units":"73","x":2,"y":0}"""};
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],
                TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson),a,default).GetAwaiter().GetResult();
            var (cmd,ticket)=result.AuditedActions.Single();
            Assert(wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                ctx.LastRefreshFailed==(kind=="refresh unavailable") && ctx.NeedsFreshViewBeforeNextMutation &&
                cmd.ActionType==op && cmd.ActionId==id && cmd.Parameters.Count==3 &&
                cmd.Parameters["tileIndex"]=="2" && cmd.Parameters["squadronGuid"]=="701" &&
                cmd.Parameters["unitGuid"]=="73" && ticket.ActionId==id && ticket.Message==reason &&
                ticket.VerificationMessage==null && ticket.PostOrderResponseValue==2 &&
                OrderAudit.Kind(ticket)==OrderAudit.Rejected && OrderAudit.VerifiedActions([ticket])==0 &&
                !result.Succeeded && result.ErrorCode=="Invalid","Rejection, dispatch or refresh changed.");
            bool detail=kind is "another launcher" or "no launches";
            string expected=detail ? original+extra : original;
            Assert(result.Feedback==expected && extra.Length<=224,"Unexpected unit recheck feedback for "+kind);
            var proof=ToolDeliveryProof.Capture(result.Feedback,1,a.Meta.Turn,a,result.UpdatedView,
                call.Name,call.ArgumentsJson,action:id);
            Assert(proof!=null && proof.HasFullBody(expected) && (!detail || !proof.HasFullBody(original)),
                "The extra words must be part of the signed body.");
            Assert(LiveCombatPreviewPanel.TryParseSelector("military",selector,b,out var preview) &&
                preview is {Kind:CombatPreviewChecks.NuclearReadinessKind,SquadronGuid:701,TileIndex:2},
                "The suggested read must select this formation and tile.");
        });

        void Probe(string label,Action<GameActionResultDto>? ticket=null,Action<EmpireCompleteHumanView>? post=null,
            Action<EmpireCompleteHumanView>? pre=null,Action<GameActionCommandDto>? command=null,
            Action<ToolSessionContext>? session=null,string expected="")
        {
            run("NuclearRecheck308 "+label,()=>
            {
                var a=Page();var b=Page(true);var r=Ticket();var c=Command();var wire=new ScriptedObservations();
                using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
                var ctx=Seat(bridge,a);
                ticket?.Invoke(r);post?.Invoke(b);pre?.Invoke(a);command?.Invoke(c);session?.Invoke(ctx);
                Assert(SimulationOrderToolHandler.FlightRecheckDetail(ctx,id,c,r,a,b)==expected &&
                    wire.Requests.Count==0,"Unexpected recheck or extra read for "+label);
            });
        }

        Probe("absent aggregate flags",r=>r.EngineFailureFlags=null,expected:extra);
        Probe("another order",r=>r.ActionId="other");
        Probe("unrelated command",command:c=>c.ActionId="other");
        Probe("other strike type",r=>r.OrderType="OrderMissileStrike");
        Probe("wrong action",r=>r.ActionType="missile_strike");
        Probe("wrong actor",command:c=>c.Parameters["squadronGuid"]="702");
        Probe("changed selection",command:c=>c.Parameters["unitGuid"]="74");
        Probe("second selector",command:c=>c.Parameters["unitGuids"]="73");
        Probe("ambiguous tile",command:c=>c.Parameters["tileIndex"]="02");
        Probe("no post",r=>r.PostOrderResponse=null);
        Probe("different native value",r=>r.PostOrderResponseValue=1);
        Probe("other disposition",r=>r.OrderResponse="InvalidTarget");
        Probe("pending",r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
        Probe("timeout",r=>r.IsTimeout=true);
        Probe("success",r=>r.Succeeded=true);
        Probe("detailed cause",r=>r.Message+=" More.");
        Probe("specific code",r=>r.FailureCode="Other");
        Probe("other receipt",r=>r.ObservedAirReport=new());
        Probe("unrelated evidence",r=>r.ObservedPingAcknowledgement="synthetic");
        Probe("engine flags",r=>r.EngineFailureFlags=["Other"]);
        Probe("incomplete",r=>r.ValidationStatus="Unavailable");
        Probe("wrong source",r=>r.ValidationReadings[0].Source="Other");
        Probe("accepted",r=>r.ValidationReadings[0].Accepted=true);
        Probe("failed check",r=>r.ValidationReadings[0].Accepted=false);
        Probe("duplicate check",r=>r.ValidationReadings.Add(r.ValidationReadings[0]));
        Probe("condition",r=>r.ValidationReadings[0].Conditions=new());
        Probe("absent mask",r=>r.ValidationReadings[0].Masks.Clear());
        Probe("duplicate mask",r=>r.ValidationReadings[0].Masks.Add(r.ValidationReadings[0].Masks[0]));
        Probe("other mask",r=>r.ValidationReadings[0].Masks[0].EnumType="Other");
        Probe("nonzero mask",r=>r.ValidationReadings[0].Masks[0].MaskHex="0x4");
        Probe("named flag",r=>r.ValidationReadings[0].Masks[0].Names=["Other"]);
        Probe("missing names",r=>r.ValidationReadings[0].Masks[0].Names=null);
        Probe("stale check",r=>r.ValidationFrame=41);
        Probe("later check",r=>r.ValidationFrame=43);
        Probe("cross frame",post:v=>v.Meta.SandboxFrame++);
        Probe("old observation",post:v=>v.Meta.SeatObservationSequence=7);
        Probe("global clock",post:v=>v.Meta.ObservationSequence=17);
        Probe("time collision",post:v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(20));
        Probe("offset",pre:v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)));
        Probe("other load",post:v=>v.Meta.LoadId="other");
        Probe("other game",pre:v=>v.Meta.GameId="other");
        Probe("other seat",post:v=>v.Meta.EmpireIndex=2);
        Probe("other empire",post:v=>v.Meta.EmpireGuid++);
        Probe("later turn",post:v=>v.Meta.Turn++);
        Probe("old version",pre:v=>v.Meta.BridgeVersion="0.6.19");
        Probe("partial",pre:v=>v.UnavailableSections.Add("Domain9.Military"));
        Probe("ready",post:v=>v.Meta.IsReady=true);
        Probe("refresh failed",session:c=>c.MarkRefreshFailed());
        Probe("reply only",session:c=>c.ReplyOnlyGuidance=true);
        Probe("fog",pre:v=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged");
        Probe("detected",post:v=>v.Map.ExploredHexTiles[2].VisibilityState="Detected");
        Probe("duplicate target",post:v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]));
        Probe("changed member",post:v=>v.Military.OwnSquadrons[0].Units[0].UnitGuid=74);
        Probe("lost tag",pre:v=>v.Military.OwnSquadrons[0].Units[0].OwnAbilityTags.Clear());
        Probe("unverified",post:v=>v.Military.OwnSquadrons[0].OwnRosterVerified=false);
        Probe("locked",post:v=>v.Military.OwnSquadrons[0].IsLockedByAirStrike=true);
        Probe("duplicate formation",post:v=>v.Military.OwnSquadrons.Add(v.Military.OwnSquadrons[0]));
        Probe("ambiguous unit",post:v=>v.Military.OwnSquadrons.Add(new()
            {SquadronGuid=702,OwnerEmpireIndex=1,UnitCount=1,OwnRosterVerified=true,Units=[new(){UnitGuid=73}]}));
        Probe("another unrelated squadron",post:v=>v.Military.OwnSquadrons.Add(new()
            {SquadronGuid=702,OwnerEmpireIndex=1,UnitCount=1,OwnRosterVerified=true,Units=[new(){UnitGuid=76}]}),expected:extra);
        Probe("same unit strike",post:v=>v.Military.ActiveNuclearStrikes[0].OwnLauncherUnitGuid=73);
        Probe("ambiguous target record",pre:v=>v.Military.ActiveNuclearStrikes[0].OwnLauncherUnitGuid=null);
    }
}
