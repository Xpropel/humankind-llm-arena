using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFormationFeedback317Tests(Action<string,Action> run)
    {
        const string id="synthetic-formation-read", op="nuclear_strike";
        const string reason="Order OrderNuclearStrike returned Invalid. Check current player restrictions and refresh the target.";
        const string detail="\nEngine rejection. Another member of this squadron still has a listed mission."+
            " The selected member's empty flag mask confirms neither target validity nor the reason for rejection.";

        static EmpireCompleteHumanView Page(bool later=false)
        {
            var v=FieldView();
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsReady=false;m.IsAlive=true;m.EmpireGuid=33;
            m.SandboxFrame=42;m.SeatObservationSequence=later ? 9 : 7;m.ObservationSequence=later ? 19 : 17;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(later ? 21 : 20);
            var side=v.Military;
            side.OwnArmies.Clear();side.VisibleForeignArmies.Clear();
            side.OwnArmyCount=side.OwnArmiesTotalCount=0;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            side.OwnSquadrons.RemoveAt(0);
            var squad=side.OwnSquadrons.Single();
            squad.SquadronState="OnMission";squad.IsLockedByAirStrike=true;squad.OwnSquadronType="Missile";
            squad.Units.Single().OwnAbilityTags=["NuclearStrike"];
            for (ulong member=74; member<=80; member++)
                squad.Units.Add(new(){UnitGuid=member,DefinitionName="Test03",HealthRatio=1,
                    OwnAbilityTags=["NuclearStrike"],Operations=new(){FlightState=member<=76?"OnMission":"Idle"}});
            squad.UnitCount=squad.Units.Count;
            foreach (var (member,cell) in new[]{(74UL,2),(75UL,0),(76UL,3)})
                side.ActiveNuclearStrikes.Add(new(){InstigatorEmpireIndex=m.EmpireIndex,OwnLauncherUnitGuid=member,
                    TurnLaunched=m.Turn,TurnToTrigger=m.Turn+1,TargetTileIndex=cell,TargetColumn=cell,
                    TargetRow=0,Radius=1,IsCanceled=false});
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

        run("FormationFeedback317 rejected order preserves the ticket, tool body and original request count",()=>
        {
            var a=Page();var b=Page(true);var ticket=Ticket();
            PlayerViewBoundary.Check(a,1,a.Meta.GameId,a.Meta.Turn);
            PlayerViewBoundary.Check(b,1,b.Meta.GameId,b.Meta.Turn);
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=a.Meta.Turn,TotalCommands=1,
                FailedCount=1,Results=[ticket]});
            wire.Add(b);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            bridge.BindLiveMatch(new(){IsInGame=true,GameId=a.Meta.GameId,LoadId=a.Meta.LoadId,
                PluginVersion=a.Meta.BridgeVersion,Turn=a.Meta.Turn,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(a.Meta.Turn);
            var ctx=new ToolSessionContext(a.Meta.Turn,1,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!)
                {CurrentRoundIndex=3};
            var call=new LlmToolCall{Id=id,Name="air_command",
                ArgumentsJson="""{"op":"nuclear_strike","squadronId":"701","units":"73","x":2,"y":0}"""};
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[call.Name],
                TurnToolCatalog.ParseArgumentsToStringMap(call.Name,call.ArgumentsJson),a,default).GetAwaiter().GetResult();
            var (cmd,r)=result.AuditedActions.Single();
            Assert(wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                !ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation && cmd.ActionType==op && cmd.ActionId==id &&
                cmd.Parameters.Count==3 && cmd.Parameters["unitGuid"]=="73" && r.ActionId==id &&
                r.Message==reason && r.VerificationMessage==null && r.PostOrderResponseValue==2 &&
                OrderAudit.Kind(r)==OrderAudit.Rejected && OrderAudit.VerifiedActions([r])==0 &&
                !result.Succeeded && result.ErrorCode=="Invalid","Dispatch, refresh or the native rejection changed.");
            const string original="ERROR [Invalid] "+reason;
            ctx.RecordToolOutcomeForRejectionFeedback(call.Name,"selected",false,"Invalid",result.Feedback);
            Assert(ctx.CollectTopUnrecoverableRejections() is [var summary] &&
                summary.EndsWith(original,StringComparison.Ordinal),
                "An earlier mission was presented as current in rejection history.");
            var proof=ToolDeliveryProof.Capture(result.Feedback,1,a.Meta.Turn,a,result.UpdatedView,
                call.Name,call.ArgumentsJson,action:id);
            Assert(result.Feedback==original+detail && proof!=null && proof.HasFullBody(original+detail) &&
                !proof.HasFullBody(original) && detail.Length<=192 && !detail.Any(char.IsDigit),
                "The receipt is not the exact, bounded, identity-free explanation.");
        });

        void Probe(string label,Action<EmpireCompleteHumanView>? post=null,Action<EmpireCompleteHumanView>? pre=null,
            Action<GameActionResultDto>? ticket=null,Action<GameActionCommandDto>? command=null,
            Action<ToolSessionContext>? session=null,string expected="")
        {
            run("FormationFeedback317 "+label,()=>
            {
                var a=Page();var b=Page(true);var r=Ticket();var c=Command();
                var ctx=new ToolSessionContext(a.Meta.Turn,1,new(),null!,null!,null!);
                post?.Invoke(b);pre?.Invoke(a);ticket?.Invoke(r);command?.Invoke(c);session?.Invoke(ctx);
                Assert(SimulationOrderToolHandler.FlightRecheckDetail(ctx,id,c,r,a,b)==expected &&
                    SimulationOrderToolHandler.FlightRecheckDetail(ctx,id,c,r,a,b)==expected,
                    "An ambiguous observation changed the explanation for "+label);
            });
        }
        static SquadronCompleteState Squad(EmpireCompleteHumanView v)=>v.Military.OwnSquadrons[0];
        static NuclearStrikeDto Existing(EmpireCompleteHumanView v)=>v.Military.ActiveNuclearStrikes[0];

        Probe("verified pair with other listed missions",expected:detail);
        Probe("order-independent rows",v=>{Squad(v).Units.Reverse();v.Military.ActiveNuclearStrikes.Reverse();},expected:detail);
        Probe("missing aggregate flags",ticket:r=>r.EngineFailureFlags=null,expected:detail);
        Probe("missing on input",pre:v=>v.Military.ActiveNuclearStrikes.RemoveAt(0));
        Probe("missing on return",v=>v.Military.ActiveNuclearStrikes.RemoveAt(0));
        Probe("other launcher changed",v=>Existing(v).OwnLauncherUnitGuid=77);
        Probe("not a squadron member",v=>Existing(v).OwnLauncherUnitGuid=99);
        Probe("selected member has its own mission",v=>v.Military.ActiveNuclearStrikes[1].OwnLauncherUnitGuid=73);
        Probe("selected member on target",pre:v=>Existing(v).OwnLauncherUnitGuid=73);
        Probe("unknown launcher",v=>Existing(v).OwnLauncherUnitGuid=null);
        Probe("foreign entry",v=>Existing(v).InstigatorEmpireIndex=2);
        Probe("two missions for one member",v=>v.Military.ActiveNuclearStrikes[1].OwnLauncherUnitGuid=74);
        Probe("same target twice",v=>{var s=v.Military.ActiveNuclearStrikes[1];s.TargetTileIndex=s.TargetColumn=2;});
        Probe("contradictory location",pre:v=>Existing(v).TargetRow=1);
        Probe("canceled",v=>Existing(v).IsCanceled=true);
        Probe("unknown cancellation",pre:v=>Existing(v).IsCanceled=null);
        Probe("older launch",v=>Existing(v).TurnLaunched--);
        Probe("due already",v=>Existing(v).TurnToTrigger=v.Meta.Turn);
        Probe("unavailable schedule",v=>Existing(v).TurnToTrigger=int.MaxValue);
        Probe("changed schedule",v=>Existing(v).TurnToTrigger++);
        Probe("unallocated row",v=>Existing(v).Radius=0);
        Probe("changed radius",pre:v=>Existing(v).Radius++);
        Probe("missing selected ability",pre:v=>Squad(v).Units[0].OwnAbilityTags.Clear());
        Probe("missing other ability",v=>Squad(v).Units[1].OwnAbilityTags.Clear());
        Probe("membership changed",v=>Squad(v).Units[7].UnitGuid=99);
        Probe("dupe member",pre:v=>Squad(v).Units[7].UnitGuid=74);
        Probe("other formation",v=>v.Military.OwnSquadrons.Add(new(){SquadronGuid=702,OwnerEmpireIndex=1,
            OwnRosterVerified=true,UnitCount=1,Units=[new(){UnitGuid=74}]}));
        Probe("ground alias",v=>v.Military.OwnArmies.Add(new(){ArmyGuid=19,OwnerEmpireIndex=1,Units=[new(){UnitGuid=74}]}));
        Probe("unverified roster",pre:v=>Squad(v).OwnRosterVerified=false);
        Probe("idle",v=>Squad(v).SquadronState="Idle");
        Probe("lock lifted",v=>Squad(v).IsLockedByAirStrike=false);
        Probe("unknown lock",v=>Squad(v).IsLockedByAirStrike=null);
        Probe("battle lock",v=>Squad(v).IsLockedByBattle=true);
        Probe("lost sight",v=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged");
        Probe("stale frame",v=>v.Meta.SandboxFrame++);
        Probe("stale local clock",v=>v.Meta.SeatObservationSequence=7);
        Probe("stale global clock",v=>v.Meta.ObservationSequence=17);
        Probe("stale time",v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(20));
        Probe("other load",v=>v.Meta.LoadId="other");
        Probe("other seat",v=>v.Meta.EmpireIndex=2);
        Probe("old version",pre:v=>v.Meta.BridgeVersion="0.6.19");
        Probe("missing refresh",session:c=>c.MarkRefreshFailed());
        Probe("other order",command:c=>c.ActionId="another");
        Probe("different selection",command:c=>c.Parameters["unitGuid"]="77");
        Probe("unconfirmed native value",ticket:r=>r.PostOrderResponseValue=null);
        Probe("successful ticket",ticket:r=>r.Succeeded=true);
        Probe("timeout",ticket:r=>r.IsTimeout=true);
        Probe("observed report",ticket:r=>r.ObservedAirReport=new());
        Probe("other member checked",ticket:r=>r.ValidationReadings[0].OwnUnitId=74);
        Probe("extra reading",ticket:r=>r.ValidationReadings.Add(r.ValidationReadings[0]));
        Probe("other mask",ticket:r=>r.ValidationReadings[0].Masks[0].MaskHex="0x1");
        Probe("missing mask",ticket:r=>r.ValidationReadings[0].Masks.Clear());
        Probe("named flag",ticket:r=>r.ValidationReadings[0].Masks[0].Names=["Other"]);
    }
}
