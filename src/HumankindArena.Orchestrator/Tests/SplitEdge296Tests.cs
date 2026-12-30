using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSplitEdge296Tests(Action<string,Action> run)
    {
        const string id="synthetic-split", tool="army_transfer";
        const string reason="Order OrderSplitArmy returned Invalid. Check current player restrictions and refresh the target.";
        const string detail=" Input F35 (1,0) to (2,0), elevation difference 2. Stoppable does not confirm passage across this edge. "+
            "Cause unknown. Read-only army_cursor_preview(cursor=\"Move\",armyId=\"42\",units=\"45\",x=2,y=0).";
        static EmpireCompleteHumanView Page(int observation)
        {
            var v=TacticalView(2);
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;m.EmpireGuid=82;m.Turn=17;
            m.SandboxFrame=35;m.SeatObservationSequence=observation;m.ObservationSequence=100+observation*2;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(2).AddMilliseconds(100*observation);
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
            v.Military.OwnArmies=[new(){ArmyGuid=42,OwnerEmpireIndex=2,TileIndex=1,Column=1,Row=0,TerritoryIndex=6,
                State="Idle",MovementSpeed=3,IsLocked=false,IsAutoExplore=false,UnitsTotalCount=3,
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false},
                Units=new ulong[]{43,44,45}.Select(n=>new UnitCompleteState{
                    UnitGuid=n,DefinitionName="Synthetic",MovementRatio=1,MovementRatioExact=1,HealthRatio=1}).ToList()}];
            var a=v.Map.ExploredHexTiles[1];var b=v.Map.ExploredHexTiles[2];
            a.TerritoryIndex=b.TerritoryIndex=6;a.VisibleArmyGuid=42;
            a.NodeFlags=b.NodeFlags="CanGoThrough, Stoppable";
            a.Elevation=5;b.Elevation=3;
            a.Neighbors=[new(){TileIndex=2,Column=2,Row=0,Direction="East",HasRidge=false}];
            b.Neighbors=[new(){TileIndex=1,Column=1,Row=0,Direction="West",HasRidge=false}];
            return v;
        }

        static void OwnBorder(EmpireCompleteHumanView v)
        {
            v.Map.ExploredHexTiles[2].TerritoryIndex=9;
            v.Map.ExploredTerritories=[
                new(){TerritoryIndex=6,Claimed=true,OwnerEmpireIndex=2,SettlementCenterTileIndex=1,
                    SettlementGuid=62,SettlementStatus="City",IsOwnedByCity=true},
                new(){TerritoryIndex=9,Claimed=true,OwnerEmpireIndex=2}];
        }

        static OrderValidationReading Check(string source,ulong? member=null)=>new()
        {
            Source="ArmyActionHelper."+source,OwnUnitId=member,Masks=[
                new(){EnumType="ArmyActionFailureFlags_Part1",MaskHex="0x0",Names=[]},
                new(){EnumType="ArmyActionFailureFlags_Part2",MaskHex="0x0",Names=[]}]
        };
        static GameActionCommandDto Command()=>new(){ActionId=id,ActionType="split_army",
            Parameters=new(){{"armyGuid","42"},{"unitGuids","45"},{"tileIndex","2"}}};
        static GameActionResultDto Ticket()=>new(){ActionId=id,ActionType="split_army",OrderType="OrderSplitArmy",
            OrderResponse="Invalid",PostOrderResponse="Invalid",PostOrderResponseValue=2,Message=reason,
            OutcomeKind=OrderOutcomeKind.Failed,ValidationStatus="Rechecked",ValidationFrame=35,EngineFailureFlags=[],
            ValidationReadings=[Check("FillTransferUnitFailures_SourcePart"),Check("FillCommonArmyFailures"),
                Check("FillTransferUnitFailuresPerUnit",45)]};
        static ToolSessionContext Seat(BridgeApiClient bridge,EmpireCompleteHumanView v)
        {
            bridge.BindLiveMatch(new(){IsInGame=true,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                PluginVersion=v.Meta.BridgeVersion,Turn=17,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(17);
            return new ToolSessionContext(17,2,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!){CurrentRoundIndex=3};
        }

        // The actual failure handler must preserve both the original ticket and its next-mutation guard.
        foreach(string variant in new[]{"bound","owned border","refresh unavailable","member changed","flags","level"})
        run("SplitEdge296 dispatch "+variant,()=>
        {
            var a=Page(8);var b=Page(9);var r=Ticket();
            if(variant=="owned border"){OwnBorder(a);OwnBorder(b);}
            if(variant=="member changed")b.Military.OwnArmies[0].Units[0].UnitGuid=83;
            if(variant=="level")a.Map.ExploredHexTiles[2].Elevation=b.Map.ExploredHexTiles[2].Elevation=5;
            if(variant=="flags")
            {
                r.EngineFailureFlags=["NotEnoughMovement"];
                var mask=r.ValidationReadings[2].Masks[0];
                mask.MaskHex="0x8000";mask.Names=["NotEnoughMovement"];
            }
            PlayerViewBoundary.Check(a,2,a.Meta.GameId,17);
            PlayerViewBoundary.Check(b,2,b.Meta.GameId,17);
            var wire=new ScriptedObservations();
            wire.Add(new GameActionBatchResponse{Turn=17,EmpireIndex=2,TotalCommands=1,FailedCount=1,Results=[r]});
            if(variant=="refresh unavailable")wire.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            else wire.Add(b);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Seat(bridge,a);
            var call=new LlmToolCall{Id=id,Name=tool,ArgumentsJson="""{"op":"split","armyId":"42","units":"45","x":2,"y":0}"""};
            var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,call,TurnToolCatalog.AllSpecs[tool],
                TurnToolCatalog.ParseArgumentsToStringMap(tool,call.ArgumentsJson),a,default).GetAwaiter().GetResult();
            var (command,ticket)=result.AuditedActions.Single();
            Assert(wire.Requests.SequenceEqual(new[]{"POST /api/v1/empires/2/actions",
                "GET /api/v1/empires/2/human-view?includeHexes=true&fresh=true"}) && wire.Replies.Count==0 &&
                ctx.NeedsFreshViewBeforeNextMutation && ctx.LastRefreshFailed==(variant=="refresh unavailable") &&
                !result.Succeeded && result.ErrorCode=="Invalid" && command.ActionType=="split_army" &&
                command.Parameters.Count==3 && command.Parameters["armyGuid"]=="42" &&
                command.Parameters["tileIndex"]=="2" && command.Parameters["unitGuids"]=="45" &&
                ticket.ActionId==id && ticket.Message==reason && ticket.VerificationMessage==null &&
                OrderAudit.Kind(ticket)==OrderAudit.Rejected && OrderAudit.VerifiedActions([ticket])==0,
                "A readback changed dispatch, refresh, selection, ticket or credit.");
            string tail=variant switch
            {
                "bound" or "owned border"=>detail,
                "flags"=>" Engine validation [NotEnoughMovement]. Per-unit validation [unit=45: NotEnoughMovement].",
                _=>""
            };
            Assert(result.Feedback=="ERROR [Invalid] "+reason+tail,"Unexpected split receipt: "+variant);
        });

        void Probe(string name,Action<GameActionResultDto>? ticket=null,Action<EmpireCompleteHumanView>? later=null,
            Action<EmpireCompleteHumanView>? both=null,Action<GameActionCommandDto>? command=null,
            Action<ToolSessionContext>? session=null,Action<EmpireCompleteHumanView>? mutate=null,string expected="")
        {
            run("SplitEdge296 "+name,()=>
            {
                var a=Page(8);var b=Page(9);var c=Command();var r=Ticket();
                var wire=new ScriptedObservations();
                using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
                var ctx=Seat(bridge,a);
                both?.Invoke(a);both?.Invoke(b);
                var pin=SplitEdgeRead.Capture(ctx,a,id,c);
                ctx.NeedsFreshViewBeforeNextMutation=true;
                ticket?.Invoke(r);later?.Invoke(b);command?.Invoke(c);session?.Invoke(ctx);
                mutate?.Invoke(a);mutate?.Invoke(b);
                string suffix=pin?.Hint(ctx,a,id,c,r,b)??"";
                Assert(suffix==expected && wire.Requests.Count==0,"Unexpected hint or extra read: "+name);
            });
        }

        Probe("stable",expected:detail);
        Probe("ascending",both:v=>v.Map.ExploredHexTiles[2].Elevation=7,expected:detail);
        Probe("seat clock alone",both:v=>v.Meta.ObservationSequence=null,expected:detail);
        Probe("missing capture on one page",later:v=>v.Meta.ObservationSequence=null);
        Probe("partial refresh",later:v=>v.UnavailableSections.Add("Domain8.Map"));
        Probe("missing second mask",r=>r.ValidationReadings[0].Masks[1]=null!);
        Probe("native detail",r=>r.Message+=" More detail.");
        Probe("earlier code",r=>r.FailureCode="Other");
        Probe("other path",r=>r.PathResultStatus="Success");
        Probe("named rejection",r=>r.EngineFailureFlags=["Other"]);
        Probe("wrong action",r=>r.ActionId="other");
        Probe("other ticket",r=>r.OrderType="OrderTransferUnits");
        Probe("wrong response",r=>r.OrderResponse="Valid");
        Probe("no post",r=>r.PostOrderResponse=null);
        Probe("wrong native value",r=>r.PostOrderResponseValue=1);
        Probe("timeout",r=>r.IsTimeout=true);
        Probe("pending",r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified);
        Probe("success",r=>r.Succeeded=true);
        Probe("missing check",r=>r.ValidationReadings.RemoveAt(1));
        Probe("extra check",r=>r.ValidationReadings.Add(r.ValidationReadings[1]));
        Probe("duplicate check",r=>r.ValidationReadings[0]=r.ValidationReadings[1]);
        Probe("foreign check",r=>r.ValidationReadings[2].OwnUnitId=44);
        Probe("other probe",r=>r.ValidationReadings[0].Accepted=true);
        Probe("other frame",r=>r.ValidationFrame++);
        Probe("unavailable",r=>r.ValidationStatus="Unavailable");
        Probe("partial flags",r=>r.ValidationReadings[0].Masks.RemoveAt(1));
        Probe("missing raw",r=>r.ValidationReadings[0].Masks[0].MaskHex=null!);
        Probe("unnamed failure",r=>r.ValidationReadings[1].Masks[1].MaskHex="0x1");
        Probe("conflicting names",r=>r.ValidationReadings[2].Masks[0].Names=["Other"]);
        Probe("other enum",r=>r.ValidationReadings[2].Masks[1].EnumType="Other");
        Probe("other conditions",r=>r.ValidationReadings[0].Conditions=new());
        Probe("wrong seat",later:v=>v.Meta.EmpireIndex++);
        Probe("other game",later:v=>v.Meta.GameId="different");
        Probe("reload",later:v=>v.Meta.LoadId="different");
        Probe("other turn",later:v=>v.Meta.Turn++);
        Probe("other owner",later:v=>v.Meta.EmpireGuid++);
        Probe("changed frame",later:v=>v.Meta.SandboxFrame++);
        Probe("old observation",later:v=>v.Meta.SeatObservationSequence--);
        Probe("missing observation",later:v=>v.Meta.SeatObservationSequence=null);
        Probe("skipped observation",later:v=>v.Meta.SeatObservationSequence++);
        Probe("reused capture",later:v=>v.Meta.ObservationSequence-=2);
        Probe("stale UTC",later:v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddMilliseconds(-100));
        Probe("non UTC",later:v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)));
        Probe("ready",later:v=>v.Meta.IsReady=true);
        Probe("old client",both:v=>v.Meta.BridgeVersion="0.6.17");
        Probe("busy read",session:c=>c.MarkRefreshFailed());
        Probe("reply only",session:c=>c.ReplyOnlyGuidance=true);
        Probe("renewed decision",session:c=>c.CurrentRoundIndex++);
        Probe("changed selection",command:c=>c.Parameters["unitGuids"]="44");
        Probe("changed cell",command:c=>c.Parameters["tileIndex"]="0");
        Probe("extra argument",command:c=>c.Parameters.Add("maxTurns","1"));
        Probe("multiple selected",command:c=>c.Parameters["unitGuids"]="44,45");
        Probe("other army",later:v=>v.Military.OwnArmies[0].ArmyGuid=66);
        Probe("missing empire",both:v=>v.Meta.EmpireGuid=0);
        Probe("duplicate member",later:v=>v.Military.OwnArmies[0].Units[1].UnitGuid=45);
        Probe("other army owner",later:v=>v.Military.OwnArmies[0].OwnerEmpireIndex=3);
        Probe("unconfirmed source",later:v=>v.Map.ExploredHexTiles[1].VisibilityState="Detected");
        Probe("foreign position",later:v=>v.Military.OwnArmies[0].Column=4);
        Probe("source changed",later:v=>v.Military.OwnArmies[0].Units[0].MovementRatio=.5f);
        Probe("unverified roster",later:v=>v.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=null);
        Probe("duplicate actor",later:v=>v.Military.OwnArmies.Add(v.Military.OwnArmies[0]));
        Probe("other formation",later:v=>{
            v.Military.OwnArmies.Add(new(){ArmyGuid=99,OwnerEmpireIndex=2,TileIndex=0,Units=[new(){UnitGuid=45}]});
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;});
        Probe("air alias",later:v=>v.Military.OwnSquadrons.Add(new(){SquadronGuid=97,Units=[new(){UnitGuid=45}]}));
        Probe("locked",later:v=>v.Military.OwnArmies[0].IsLocked=true);
        Probe("selected unit exhausted",both:v=>v.Military.OwnArmies[0].Units[2].MovementRatio=0);
        Probe("missing destination",later:v=>v.Map.ExploredHexTiles.RemoveAt(2));
        Probe("fog",later:v=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged");
        Probe("duplicate destination",later:v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]));
        Probe("no marker",later:v=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=0);
        Probe("other marker",later:v=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=99);
        Probe("foreign contact",later:v=>v.Military.VisibleForeignArmies.Add(new(){TileIndex=2,ArmyGuid=99,OwnerEmpireIndex=0}));
        Probe("one direction",later:v=>v.Map.ExploredHexTiles[2].Neighbors.Clear());
        Probe("other direction",later:v=>v.Map.ExploredHexTiles[1].Neighbors[0].Direction=null!);
        Probe("ridge unknown",later:v=>v.Map.ExploredHexTiles[1].Neighbors[0].HasRidge=null);
        Probe("ridge present",later:v=>v.Map.ExploredHexTiles[2].Neighbors[0].HasRidge=true);
        Probe("duplicate edge",later:v=>v.Map.ExploredHexTiles[1].Neighbors.Add(v.Map.ExploredHexTiles[1].Neighbors[0]));
        Probe("water",both:v=>v.Map.ExploredHexTiles[1].IsWater=true);
        Probe("partial flag name",both:v=>v.Map.ExploredHexTiles[2].NodeFlags="NotStoppable");
        Probe("other terrain",later:v=>v.Map.ExploredHexTiles[1].Elevation=6);
        Probe("mutated pair",mutate:v=>v.Map.ExploredHexTiles[1].Elevation=6);
        Probe("territory list reordered",both:OwnBorder,later:v=>v.Map.ExploredTerritories.Reverse(),expected:detail);
        Probe("source changes holder",both:OwnBorder,later:v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=1);
        Probe("target changes holder",both:OwnBorder,later:v=>v.Map.ExploredTerritories[1].OwnerEmpireIndex=3);
        Probe("other owner on both pages",both:v=>{OwnBorder(v);v.Map.ExploredTerritories[1].OwnerEmpireIndex=1;});
        Probe("missing source area",both:OwnBorder,later:v=>v.Map.ExploredTerritories.RemoveAt(0));
        Probe("missing destination area",both:OwnBorder,later:v=>v.Map.ExploredTerritories.RemoveAt(1));
        Probe("first area unconfirmed",both:v=>{
            OwnBorder(v);if(v.Meta.SeatObservationSequence==8)v.Map.ExploredTerritories[0].Claimed=null;});
        Probe("unclaimed",both:OwnBorder,later:v=>v.Map.ExploredTerritories[1].Claimed=false);
        Probe("unknown holder",both:OwnBorder,later:v=>v.Map.ExploredTerritories[0].OwnerEmpireIndex=null);
        Probe("duplicate holder",both:OwnBorder,later:v=>v.Map.ExploredTerritories.Add(v.Map.ExploredTerritories[1]));
        Probe("conflicting holders",both:OwnBorder,later:v=>v.Map.ExploredTerritories.Add(
            new(){TerritoryIndex=6,Claimed=true,OwnerEmpireIndex=0}));
        Probe("endpoints swapped together",both:OwnBorder,later:v=>{
            v.Military.OwnArmies[0].TerritoryIndex=v.Map.ExploredHexTiles[1].TerritoryIndex=9;
            v.Map.ExploredHexTiles[2].TerritoryIndex=6;});
        Probe("different own destination",both:OwnBorder,later:v=>{
            v.Map.ExploredHexTiles[2].TerritoryIndex=v.Map.ExploredTerritories[1].TerritoryIndex=11;});
        Probe("crossing disappears",both:OwnBorder,later:v=>v.Map.ExploredHexTiles[2].TerritoryIndex=6);
        Probe("crossing appears",later:OwnBorder);
    }
}
