using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    // Static DTOs and pure selection / verification methods. No transport, disk or command execution.
    private sealed record District279(LlmCallAuditRecord Call,ToolCallAuditLine Row,EmpireCompleteHumanView Input,
        ToolProcessOutcome Outcome)
    {
        internal GameActionResultDto Ticket=>Outcome.AuditedActions.Single().Res;
        internal EmpireCompleteHumanView After=>Outcome.UpdatedView;
        internal void Offer(PriorDistrictHistory h)=>h.Record(Call,Row,Input,Outcome,Outcome.Feedback,0);
    }

    public static int RunDistrictHistory279Controls()
    {
        int count=0;
        void Check(bool ok,string label){Assert(ok,"PriorDistrict279 "+label);count++;}
        const ulong work=9007199254740994UL;
        const string id="Extension_Base_Military";
        const string booked="""{"cityId":"1025","index":0,"mode":"money"}""";
        const string attempted="""{"available":true,"cityId":"1025","item":"Extension_Base_Military","mode":"money","x":6,"y":34}""";
        static DateTimeOffset Time(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n);
        static EmpireCompleteHumanView View(int stage)
        {
            var snapshot=Batch2BaseView(0); var m=snapshot.Meta;
            m.GameId="synthetic";m.LoadId="load";m.BridgeVersion="0.6.20";m.EmpireGuid=100;
            m.IsAlive=true;m.IsReady=false;m.NumberOfMajorEmpires=4;m.WorldSeed=null;m.WorldWidth=76;m.WorldHeight=43;m.Turn=stage==3?59:58;
            m.SandboxFrame=new[]{49,55,58,141}[stage];m.SeatObservationSequence=new[]{44,47,48,56}[stage];
            m.CapturedAtUtc=Time(new[]{1,5,7,12}[stage]);
            snapshot.UnavailableSections=[];snapshot.Map.HexTilesIncluded=true;
            snapshot.Map.ExploredHexTiles=[
                new(){TileIndex=2590,Column=6,Row=34,TerritoryIndex=5,VisibilityState="LiveVisible"},
                new(){TileIndex=2591,Column=7,Row=34,TerritoryIndex=5,VisibilityState="LiveVisible"}];
            snapshot.Map.ExploredTerritories=[new(){TerritoryIndex=5,OwnerEmpireIndex=0,SettlementGuid=1025}];
            int raw=stage<2?1168383:stage==2?307383:410000;
            snapshot.Economy.MoneyStock=(float)(raw/1000m);snapshot.Economy.MoneyStockExact=raw/1000m;
            snapshot.Economy.FixedPointScale=1000;snapshot.Economy.MoneyStockRaw=raw;
            snapshot.Settlements=[new(){SettlementGuid=1025,TileIndex=2589,Column=5,Row=34,Districts=[],Name="Fixture",Status="City",MainTerritoryIndex=5,
                IsAbleToProduce=true,ObservedConstructionQueueLength=18,
                ConstructionQueue=Enumerable.Range(0,18).Select(n=>new QueuedConstructionDto{
                    QueueIndex=n,ConstructionId=9007199254740993UL+(ulong)n,
                    DefinitionName=n==1?id:"Demo_"+n,LocalizedName="Fixture",FailureFlags="None",
                    Category=n==1?"ExtensionDistrict":"SettlementImprovement",
                    TargetTileIndex=n==1?2590:-1,TargetColumn=n==1?6:-1,TargetRow=n==1?34:-1}).ToList(),
                AvailableConstructions=[new(){DefinitionName=id,Category="ExtensionDistrict",ProviderEmpireIndex=-1,
                    IsPositionable=true,AllowsBoroughExtension=false,IsAvailable=true,IsSharedParticipation=false,
                    IsArtificialWonder=false,IsEmpireWideConstruction=false,FailureFlags="None",FullFailureFlags="None",
                    BuyoutInputs=new(){SettlementStatus="City",Captured=false,BuyoutWithMoney=true,
                        DefinitionAllowsBuyout=true,MoneyOnly=false,InfluenceOnly=false},
                    UiBuyoutPrices=new(){TotalBuyoutWithMoneyCost=64,PopulationInstantCost=0,InfluenceInstantCost=0},
                    CanAffordMoneyBuyout=true,ValidPlacementTiles=[new(){TileIndex=2591,Column=7,Row=34,TerritoryIndex=5}]}]}];
            var c=snapshot.Settlements[0];var q=c.ConstructionQueue;
            q[1].BuyoutMoneyExact=861;q[1].BuyoutMoneyCost=861;
            if(stage>0){
                (q[0],q[1])=(q[1],q[0]);q[0].QueueIndex=0;q[1].QueueIndex=1;
            }
            if(stage>=2){
                q.RemoveAt(0);c.ObservedConstructionQueueLength=q.Count;
                for(int i=0;i<q.Count;i++)q[i].QueueIndex=i;
                var h=snapshot.Map.ExploredHexTiles[0];
                h.VisibleDistrictGuid=701;h.DistrictName=id;
                c.Districts.Add(new(){TileIndex=2590,Column=6,Row=34,DistrictGuid=701,DefinitionName=id,
                    DistrictType="Extension",ConstructibleType="ExtensionDistrict",InactiveFlags="None",ExtractResource=false});
            }
            return snapshot;
        }
        static District279 Event(bool paid)
        {
            var a=View(paid?1:0);var b=paid?View(2):a;
            var call=new LlmToolCall{Id=paid?"purchase":"refused",Name="city_buyout",ArgumentsJson=paid?booked:attempted};
            Assert(TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args),"Synthetic arguments");
            var cmd=Sim.TranslateToBridgeCommand(call.Id,call.Name,args,a).Cmd!;
            var key=ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs[call.Name],args);
            var ticket=new GameActionResultDto{ActionId=call.Id,ActionType=cmd.ActionType,Succeeded=paid};
            string error=paid?"":"DuplicateQueuedHex",body;
            if(!paid){
                ticket.OrderType="PreFlightValidation";ticket.OrderResponse=error;
                body=Sim.ValidateAgainstLiveState(cmd,a)??"";
                ticket.Message=body;Assert(body.StartsWith("ERROR [DuplicateQueuedHex]",StringComparison.Ordinal),"Synthetic conflict");
            }else{
                ticket.OrderType="OrderBuyoutConstructionAt";ticket.OrderResponse="Valid";
                ticket.PostOrderResponse="Valid";ticket.PostOrderResponseValue=1;
                ticket.ObservedBuyout=new(){GameId="synthetic",LoadId="load",ViewerEmpireIndex=0,Turn=58,
                    ActionId=call.Id,SettlementGuid=1025,ConstructionId=work,TileIndex=2590,DefinitionName=id,
                    OrderType=ticket.OrderType,Completed=true,HasBeenBoughtOut=true,OrderCurrencyType="Money",
                    HasBeenBuyWith="Money",FailureFlags="None",MoneyPaidExact=861m};
                var observed=Sim.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                Assert(observed.Outcome==OrderOutcomeKind.Applied,"Synthetic payment");
                ticket.OutcomeKind=observed.Outcome;ticket.VerificationMessage=observed.Feedback;
                body="SUCCESS: "+observed.Feedback;
            }
            var result=new ToolProcessOutcome(paid,body,[(cmd,ticket)],b,error,key);
            if(paid)result=result.AppendTurnAlert("- **Updated this turn** Money=307.383");
            var audit=new LlmCallAuditRecord{Turn=58,Round=paid?12:10,CallSequence=paid?33:30,EmpireIndex=0,
                SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",TimestampUtc=Time(paid?6:2),
                Succeeded=true,ParseSucceeded=true,WireMatches=true,Attempts=1,HttpStatusCode=200,
                FinishReason="tool_calls",RequestSha256=new string('A',64),ActiveTools=["city_buyout"],
                ReturnedToolDigests=ProviderToolReceipt.Digests(new(){ToolCalls=[call]})};
            var row=new ToolCallAuditLine{Turn=58,EmpireIndex=0,Round=audit.Round,ProviderCallSequence=audit.CallSequence,
                ToolName=call.Name,ToolCallId=call.Id,ArgumentsJson=call.ArgumentsJson,OrderRows=1,VerifiedActions=paid?1:0,
                Succeeded=paid,ErrorCode=error,TargetKey=key,TimestampUtc=Time(paid?8:3),
                ReceiptId=paid?"11111111111111111111111111111111":"22222222222222222222222222222222",
                Observation=PlayerOrderObservation.Capture(0,58,a,result),
                Delivery=ToolDeliveryProof.Capture(result.Feedback,0,58,a,b,call.Name,call.ArgumentsJson,action:call.Id)};
            return new(audit,row,a,result);
        }
        var fail=Event(false);var sale=Event(true);var ctx=new ToolSessionContext(58,0,new(),null!,null!,null!);
        ctx.RecordToolOutcomeForRejectionFeedback("city_buyout",fail.Row.TargetKey,false,fail.Row.ErrorCode,fail.Outcome.Feedback);
        ctx.RecordToolOutcomeForRejectionFeedback("city_queue","1025",true,"","");
        ctx.RecordToolOutcomeForRejectionFeedback("city_buyout",sale.Row.TargetKey,true,"","");
        string legacy=ctx.CollectTopUnrecoverableRejections().Single();
        Check(fail.Row.TargetKey=="1025:catalog" && sale.Row.TargetKey=="1025:queue" &&
            legacy.Contains("DuplicateQueuedHex") && legacy.Contains("occupied by queue [1]"),"legacy still present");
        var h=new PriorDistrictHistory();
        var opening=View(3);
        string Render(PriorDistrictHistory tracker,EmpireCompleteHumanView v)=>
            tracker.Opening([new string(legacy.ToCharArray())],v,0,59)!.Single();
        fail.Offer(h);
        Check(Render(h,opening)==legacy,"decline only");
        sale.Offer(h);
        string note=Render(h,opening);
        Check(note.StartsWith("[DuplicateQueuedHex @ city_buyout(1025:catalog)]",StringComparison.Ordinal) &&
            note.Contains("F49 cityId=1025 (6,34)") && note.EndsWith(
            "No order sent. Later F58: same queued item completed. No retry needed.",StringComparison.Ordinal) &&
            !note.Contains("9007199") && !note.Contains("861") && note.Length<=180,"specific historical qualification");
        Check(Render(h,opening)==note && ctx.CollectTopUnrecoverableRejections().Single()==legacy &&
            h.Opening([note],opening,0,59)!.Single()==note,"idempotent copy");
        Check(h.Opening([legacy,legacy],opening,0,59)!.All(x=>x==legacy) &&
            h.Opening(["other",legacy],opening,0,59)!.SequenceEqual(new[]{"other",note}) &&
            h.Opening([legacy+"!"],opening,0,59)!.Single()==legacy+"!","ambiguous or unrelated reminder");
        Check(Render(new(),opening)==legacy && h.Opening([legacy],opening,1,59)!.Single()==legacy &&
            h.Opening([legacy],opening,0,60)!.Single()==legacy,"fresh lifetime and wrong destination");
        foreach(var mutate in new Action<EmpireCompleteHumanView>[]{
            x=>x.Meta.GameId="other",x=>x.Meta.LoadId="other",x=>x.Meta.EmpireGuid++,
            x=>x.Meta.EmpireIndex=1,x=>x.Meta.IsAlive=false,x=>x.Meta.IsReady=true,x=>x.Meta.SandboxFrame=58,
            x=>x.Meta.SeatObservationSequence=48,x=>x.Meta.CapturedAtUtc=Time(8),x=>x.Meta.Turn=60,
            x=>x.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",x=>x.Map.ExploredTerritories[0].OwnerEmpireIndex=1,
            x=>x.Map.ExploredHexTiles[0].VisibleDistrictGuid=702,x=>x.Settlements[0].Districts[0].DistrictGuid=702,
            x=>{x.Map.ExploredHexTiles[0].VisibleDistrictGuid=702;x.Settlements[0].Districts[0].DistrictGuid=702;},
            x=>x.Settlements[0].Districts[0].DefinitionName="Other",x=>x.Settlements[0].Districts[0].InactiveFlags="Ransacked",
            x=>x.Settlements[0].Districts[0].ExtractResource=true,x=>x.Settlements[0].Districts[0].ConstructibleType="Other",
            x=>x.Settlements[0].ConstructionQueue[0].ConstructionId=work,x=>x.UnavailableSections.Add("missing")
        }){
            var v=View(3);mutate(v);Check(Render(h,v)==legacy,"opening "+count);
        }
        foreach(var change in new Action<District279,District279>[]{
            (x,y)=>x.Input.Settlements[0].ConstructionQueue[1].ConstructionId=work+100,
            (x,y)=>x.Input.Settlements[0].ConstructionQueue[1].DefinitionName="Other",
            (x,y)=>x.Input.Settlements[0].ConstructionQueue[1].TargetTileIndex=2591,
            (x,y)=>x.Input.Settlements[0].ConstructionQueue[0].TargetTileIndex=2590,
            (x,y)=>x.Input.Settlements[0].ObservedConstructionQueueLength=null,
            (x,y)=>x.Input.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
            (x,y)=>x.Row.ErrorCode="Other",(x,y)=>x.Call.ReturnedToolDigests![0]=new string('B',64),
            (x,y)=>x.Ticket.PostOrderResponseValue=1,(x,y)=>x.Ticket.ObservedBuyout=y.Ticket.ObservedBuyout,
            (x,y)=>y.Call.Round=y.Row.Round=x.Row.Round,(x,y)=>y.Row.ReceiptId=x.Row.ReceiptId,
            (x,y)=>y.Call.CallSequence=x.Call.CallSequence,(x,y)=>y.Row.ArgumentsJson=attempted,
            (x,y)=>y.Input.Meta.LoadId="other",(x,y)=>y.Input.Meta.EmpireGuid++,(x,y)=>y.Call.SubPhaseIndex=2,
            (x,y)=>y.Row.PendingVerification=true,(x,y)=>y.Row.VerifiedActions=0,(x,y)=>y.Ticket.IsTimeout=true,
            (x,y)=>y.Ticket.PostOrderResponseValue=2,(x,y)=>y.Ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified,
            (x,y)=>y.Ticket.ObservedBuyout.ConstructionId++,(x,y)=>y.Ticket.ObservedBuyout.TileIndex++,
            (x,y)=>y.Ticket.ObservedBuyout.DefinitionName="Other",(x,y)=>y.Ticket.ObservedBuyout.SettlementGuid++,
            (x,y)=>y.Ticket.ObservedBuyout.MoneyPaidExact=null,(x,y)=>y.Ticket.ObservedBuyout.MoneyPaidExact=862,
            (x,y)=>y.Ticket.ObservedBuyout.CompletionMoneyPaidExact=861,(x,y)=>y.After.Economy.MoneyStockRaw++,
            (x,y)=>y.After.Settlements[0].ConstructionQueue[0].ConstructionId=work+123,
            (x,y)=>y.After.Settlements[0].Districts[0].DistrictGuid=0,
            (x,y)=>y.After.Settlements[0].Districts[0].TileIndex=2591,
            (x,y)=>y.After.Map.ExploredHexTiles[0].DistrictName="Other",
            (x,y)=>y.Ticket.ObservedBuyout.ViewerEmpireIndex=1,(x,y)=>y.Ticket.ObservedBuyout.LoadId="other",
            (x,y)=>y.Ticket.ObservedBuyout.Completed=false,(x,y)=>y.Ticket.ObservedBuyout.FailureFlags="Blocked",
            (x,y)=>y.Ticket.VerificationMessage+="!"
        }){
            var before=Event(false);var after=Event(true);change(before,after);
            var candidate=new PriorDistrictHistory();before.Offer(candidate);after.Offer(candidate);
            Check(Render(candidate,opening)==legacy,"different evidence "+count);
        }
        var late=Event(false);late.Call.CallSequence=34;late.Row.ProviderCallSequence=34;
        late.Call.Round=late.Row.Round=13;late.Call.TimestampUtc=Time(9);late.Row.TimestampUtc=Time(10);
        late.Offer(h);
        Check(Render(h,opening)==legacy,"later even identical catalog error remains independent");
        return count;
    }
}
