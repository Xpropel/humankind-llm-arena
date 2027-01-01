using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFlightReview307Tests(Action<string,Action> run)
    {
        RunNuclearRecheck308Tests(run);
        RunFormationFeedback317Tests(run);
        RunAirVisibility317Tests(run);
        RunMissileFeedback317Tests(run);
        RunPreflightCapture317Tests(run);
        const string id="synthetic-flight",tool="air_command";
        const string reason="Order OrderFlyTo returned Invalid. Check current player restrictions and refresh the target.";
        const string original="ERROR [Invalid] "+reason;
        const string prefix=" Squadron 700 passed the formation and movement rechecks at F";
        const string scope=". No destination recheck for (2,0). Cause unknown.";
        const string site=" Both settlement readings showed Ruin (Damaged) there.";
        const string next=" Check the intended base and its status. See view_panel(tab=\"military\",targetId=\"air\").";

        static EmpireCompleteHumanView Page(bool later=false,bool sameFrame=false,bool ruin=true)
        {
            var v=FieldView();
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsReady=false;m.IsAlive=true;m.EmpireGuid=33;
            m.SandboxFrame=later && !sameFrame ? 48 : 42;
            m.SeatObservationSequence=later ? 9 : 7;m.ObservationSequence=later ? 28 : 22;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(later ? 7 : 6);
            v.Military.OwnArmies.Clear();v.Military.VisibleForeignArmies.Clear();
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Military.OwnSquadrons.RemoveAt(1);
            var s=v.Military.OwnSquadrons.Single();
            s.SquadronState="Idle";s.OwnSquadronType="Missile";s.CanFlyWholeSquadronNow=true;
            s.MovementRatioExact=1m;s.MovementRatio=1f;
            foreach(var unit in s.Units)
            {
                unit.OwnAbilityTags=["MissileStrike"];
                unit.MovementRatio=1f;unit.MovementRatioExact=1m;
            }
            if (ruin) v.Settlements.Add(new(){SettlementGuid=9,Status="City",TileIndex=1,Column=1,
                Districts=[new(){TileIndex=2,Column=2,DistrictGuid=59,DistrictType="Ruin",DefinitionName="Ruin",
                    Status="Damaged"}]});
            return v;
        }

        static GameActionCommandDto Command()=>new(){ActionId=id,ActionType="fly_squadron",
            Parameters=new(){{"squadronGuid","700"},{"tileIndex","2"}}};
        static GameActionResultDto Ticket(int frame=48)=>new()
        {
            ActionId=id,ActionType="fly_squadron",OrderType="OrderFlyTo",OrderResponse="Invalid",
            PostOrderResponse="Invalid",PostOrderResponseValue=2,Message=reason,OutcomeKind=OrderOutcomeKind.Failed,
            ValidationStatus="Rechecked",ValidationFrame=frame,ValidationReadings=[
                new(){Source="DepartmentOfTransportation.ValidateOrderFlyTo_ValidateSquadron",Accepted=true},
                new(){Source="DepartmentOfTransportation.ValidateOrderFlyTo_ValidateSquadronMovement",Accepted=true}]
        };
        static ToolSessionContext Seat(BridgeApiClient bridge,EmpireCompleteHumanView v)
        {
            bridge.BindLiveMatch(new(){IsInGame=true,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                PluginVersion=v.Meta.BridgeVersion,Turn=v.Meta.Turn,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(v.Meta.Turn);
            return new(v.Meta.Turn,1,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!){CurrentRoundIndex=3};
        }

        run("FlightReview307 live examples require whole-squadron readiness while the operation stays selectable",()=>
        {
            var v=Page();
            var parameters=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[tool].OpenAiDefinition)!
                ["function"]!["parameters"]!.AsObject();
            void Check(bool expected)
            {
                DynamicActionSchemaPersonalizer.EnrichMilitarySchema(tool,parameters,v);
                var op=parameters["properties"]!["op"]!.AsObject();
                var text=op["description"]!.GetValue<string>().Split(" Live now:",StringSplitOptions.None);
                var examples=op["examples"]?.AsArray().Select(x=>x!.GetValue<string>()).ToArray() ?? [];
                const string warning=" At least one squadron reports flight readiness. Check the destination base separately.";
                Assert(!op.ContainsKey("enum") && text[0].Contains("fly_to") && text.Length<=2 &&
                    (text.Length==2 && text[1].Contains("fly_to"))==expected && examples.Contains("fly_to")==expected &&
                    op["description"]!.GetValue<string>().Split(warning,StringSplitOptions.None).Length==(expected?2:1),
                    "An example was stale, contradicted the formation reading, or restricted the operation.");
            }
            var s=v.Military.OwnSquadrons.Single();
            Check(true);
            Check(true);
            s.CanFlyWholeSquadronNow=false;s.MovementRatioExact=0.5m;s.MovementRatio=0.5f;
            s.Units[0].MovementRatio=0.5f;s.Units[0].MovementRatioExact=0.5m;
            Check(false);
            s.CanFlyWholeSquadronNow=null;
            Check(false);
            s.CanFlyWholeSquadronNow=false;
            var other=Page().Military.OwnSquadrons.Single();
            other.SquadronGuid=701;other.Units[0].UnitGuid=73;other.Units[1].UnitGuid=74;
            v.Military.OwnSquadrons.Add(other);
            Check(true);
            other.IsLockedByAirStrike=true;
            Check(false);
            other.IsLockedByAirStrike=false;other.OwnRosterVerified=false;
            Check(false);
        });

        foreach(string kind in new[]{"visible ruin","same frame without a listed district","failed movement check",
            "not ready","refresh unavailable"})
        run("FlightReview307 dispatch "+kind,()=>
        {
            bool same=kind=="same frame without a listed district";
            var a=Page(ruin:!same);var b=Page(true,same,!same);var r=Ticket(b.Meta.SandboxFrame);
            if (kind=="failed movement check") r.ValidationReadings[1].Accepted=false;
            if (kind=="not ready")
                foreach (var s in a.Military.OwnSquadrons.Concat(b.Military.OwnSquadrons))
                {
                    s.CanFlyWholeSquadronNow=false;s.MovementRatio=0.5f;s.MovementRatioExact=0.5m;
                    s.Units[0].MovementRatio=0.5f;s.Units[0].MovementRatioExact=0.5m;
                }
            PlayerViewBoundary.Check(a,1,a.Meta.GameId,a.Meta.Turn);
            PlayerViewBoundary.Check(b,1,b.Meta.GameId,b.Meta.Turn);
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{EmpireIndex=1,Turn=a.Meta.Turn,TotalCommands=1,FailedCount=1,Results=[r]});
            if (kind=="refresh unavailable")wire.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            else wire.Add(b);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Seat(bridge,a);
            var call=new LlmToolCall{Id=id,Name=tool,ArgumentsJson="""{"op":"fly_to","squadronId":"700","x":2,"y":0}"""};
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],
                TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson),a,default).GetAwaiter().GetResult();
            var (cmd,ticket)=result.AuditedActions.Single();
            Assert(wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/1/actions",
                    "GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                ctx.LastRefreshFailed==(kind=="refresh unavailable") &&
                ctx.NeedsFreshViewBeforeNextMutation==(same || kind=="refresh unavailable") &&
                cmd.ActionType=="fly_squadron" && cmd.Parameters.Count==2 &&
                cmd.Parameters["tileIndex"]=="2" && cmd.Parameters["squadronGuid"]=="700" &&
                ticket.ActionId==id && ticket.Message==reason && ticket.VerificationMessage==null &&
                OrderAudit.Kind(ticket)==OrderAudit.Rejected && OrderAudit.VerifiedActions([ticket])==0 &&
                !result.Succeeded && result.ErrorCode=="Invalid","Rejection, read count or dispatch changed.");
            string tail=kind switch
            {
                "visible ruin"=>prefix+"48"+scope+site+next,
                "same frame without a listed district"=>prefix+"42"+scope+next,
                "failed movement check"=>" Validation verdict [DepartmentOfTransportation.ValidateOrderFlyTo_ValidateSquadronMovement: Accepted=false].",
                _=>""
            };
            Assert(result.Feedback==original+tail,"Unexpected flight response for "+kind);
            var stamp=ToolDeliveryProof.Capture(result.Feedback,1,a.Meta.Turn,a,result.UpdatedView,
                call.Name,call.ArgumentsJson,action:id);
            Assert(stamp!=null && stamp.HasFullBody(original+tail) && (tail.Length==0 || !stamp.HasFullBody(original)),
                "Receipt length or the signed prefix did not cover the observation.");
        });

        void Probe(string key,Action<GameActionResultDto>? ticket=null,Action<EmpireCompleteHumanView>? updated=null,
            Action<GameActionCommandDto>? command=null,Action<EmpireCompleteHumanView>? before=null,string expected="")
        {
            run("FlightReview307 "+key,()=>
            {
                var a=Page();var b=Page(true);var r=Ticket();var c=Command();var wire=new ScriptedObservations();
                using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
                var ctx=Seat(bridge,a);
                ticket?.Invoke(r);updated?.Invoke(b);command?.Invoke(c);before?.Invoke(a);
                string note=SimulationOrderToolHandler.FlightRecheckDetail(ctx,id,c,r,a,b);
                Assert(note==expected && wire.Requests.Count==0,"Unbound or unexpected flight reading for "+key);
            });
        }
        const string generic=prefix+"48"+scope+next;
        Probe("one validator",r=>r.ValidationReadings.RemoveAt(0));
        Probe("duplicate validator",r=>r.ValidationReadings[1]=r.ValidationReadings[0]);
        Probe("unreported verdict",r=>r.ValidationReadings[1].Accepted=null);
        Probe("mask conflict",r=>r.ValidationReadings[0].Masks=[new(){Names=["Blocked"]}]);
        Probe("engine conflict",r=>r.EngineFailureFlags=["Blocked"]);
        Probe("earlier recheck",r=>r.ValidationFrame=41);
        Probe("later recheck",r=>r.ValidationFrame=49);
        Probe("wrong ticket",r=>r.ActionId="other");
        Probe("accepted order",r=>r.Succeeded=true);
        Probe("no native response",r=>r.PostOrderResponse=null);
        Probe("wrong operation",r=>r.OrderType="OrderFlyToAndMerge");
        Probe("pending",r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
        Probe("extra selection",command:c=>c.Parameters.Add("unitGuids","71"));
        Probe("own origin",command:c=>c.Parameters["tileIndex"]="0");
        Probe("missing actor",command:c=>c.Parameters["squadronGuid"]="702");
        Probe("other load",updated:v=>v.Meta.LoadId="other");
        Probe("other seat",updated:v=>v.Meta.EmpireIndex=2);
        Probe("changed empire",updated:v=>v.Meta.EmpireGuid++);
        Probe("other turn",updated:v=>v.Meta.Turn++);
        Probe("old observation",updated:v=>v.Meta.SeatObservationSequence=7);
        Probe("earlier clock",updated:v=>v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch);
        Probe("partial view",updated:v=>v.UnavailableSections.Add("Domain9.Military"));
        Probe("changed members",updated:v=>v.Military.OwnSquadrons[0].Units[1].UnitGuid=76);
        Probe("duplicate actor",updated:v=>v.Military.OwnSquadrons.Add(v.Military.OwnSquadrons[0]));
        Probe("lock",updated:v=>v.Military.OwnSquadrons[0].IsLockedByBattle=true);
        Probe("unknown readiness",updated:v=>v.Military.OwnSquadrons[0].CanFlyWholeSquadronNow=null);
        Probe("input fog",before:v=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged");
        Probe("later detection",updated:v=>v.Map.ExploredHexTiles[2].VisibilityState="Detected");
        Probe("duplicate target",updated:v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]));
        Probe("other settlement",updated:v=>v.Settlements[0].SettlementGuid++,expected:generic);
        Probe("other district",updated:v=>v.Settlements[0].Districts[0].DistrictGuid++,expected:generic);
        Probe("changed status",updated:v=>v.Settlements[0].Districts[0].Status="Other",expected:generic);
        Probe("map conflict",updated:v=>v.Map.ExploredHexTiles[2].VisibleDistrictGuid=56,expected:generic);
        Probe("name conflict",before:v=>v.Map.ExploredHexTiles[2].DistrictName="Other",expected:generic);
        Probe("ambiguous district",before:v=>v.Settlements[0].Districts.Add(v.Settlements[0].Districts[0]),
            expected:generic);
    }
}
