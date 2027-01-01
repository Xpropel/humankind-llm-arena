using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Exercise the real HTTP client and tool handlers through the in-memory transport.
    // A Bridge refusal does not establish that a game order was posted.
    private static void RunRosterUnavailable308Tests(Action<string,Action> run)
    {
        const string id="synthetic-roster",code="RosterUnavailable";
        const string message="No order sent. Your roster could not be verified. Refresh your player view before deciding.";
        const string denied="ERROR ["+code+"] "+message;
        const string post="POST /api/v1/empires/1/actions";
        const string get="GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true";

        static EmpireCompleteHumanView Page(bool after=false,bool same=false)
        {
            var v=TacticalView();
            var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;m.EmpireGuid=37;
            m.SandboxFrame=after && !same ? 44 : 41;
            m.SeatObservationSequence=after ? 9 : 7;m.ObservationSequence=after ? 27 : 23;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(after ? 12 : 11);
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies=[new(){ArmyGuid=33,OwnerEmpireIndex=1,TileIndex=1,Column=1,Row=0,
                IsLocked=false,UnitsTotalCount=1,Units=[new(){UnitGuid=31,DefinitionName="Scout",HealthRatio=1}]}];
            v.Military.VisibleForeignArmies=[new(){ArmyGuid=50,OwnerEmpireIndex=2,TileIndex=2,Column=2,Row=0}];
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=33;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=50;
            v.Economy.MoneyStock=200;v.Economy.MoneyStockExact=200;
            v.Settlements=[new(){SettlementGuid=51,Name="Hill",TileIndex=0,Column=0,Row=0,
                Status="City",CityFlags="None",IsAbleToProduce=true,Population=4,PopulationLimit=8,
                UiInputs=new(){AssignedPopulation=4},
                Workplaces=[
                    new(){WorkplaceType="Food",AssignedPopulation=1,MaxSlots=2},
                    new(){WorkplaceType="Industry",AssignedPopulation=1,MaxSlots=2},
                    new(){WorkplaceType="Money",AssignedPopulation=1,MaxSlots=2},
                    new(){WorkplaceType="Science",AssignedPopulation=1,MaxSlots=2}],
                ConstructionQueue=[new(){QueueIndex=0,ConstructionId=81,DefinitionName="EarlierHead",
                    TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,FailureFlags="None",
                    BuyoutMoneyCost=12,BuyoutMoneyExact=12,Presentation=new(){FailureFlags="None",
                        MoneyAllowed=true,MoneyAffordable=true,InitialPopulationAffordable=true,Frozen=false}}],
                AvailableConstructions=[
                    new(){DefinitionName="Workshop",Category="Infrastructure",IsPositionable=false,
                        ProviderEmpireIndex=-1,IsAvailable=true,FailureFlags="None",FullFailureFlags="None",
                        CanAffordMoneyBuyout=true,BuyoutMoneyExact=24,OrderMoneyBuyoutExact=24},
                    new(){DefinitionName="Market",Category="Infrastructure",IsPositionable=false,
                        ProviderEmpireIndex=-1,IsAvailable=true,FailureFlags="None",FullFailureFlags="None"}]}];
            PlayerViewBoundary.Check(v,1,m.GameId,m.Turn);
            return v;
        }

        static ToolSessionContext Seat(BridgeApiClient bridge,EmpireCompleteHumanView v)
        {
            bridge.BindLiveMatch(new(){IsInGame=true,GameId=v.Meta.GameId,LoadId=v.Meta.LoadId,
                PluginVersion=v.Meta.BridgeVersion,Turn=v.Meta.Turn,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(v.Meta.Turn);
            return new(v.Meta.Turn,1,new(){MapDiskSyncMode="Disabled"},bridge,null!,null!){CurrentRoundIndex=3};
        }

        static GameActionBatchResponse Reply(EmpireCompleteHumanView v,string action,bool queue=false) =>
            new(){EmpireIndex=1,Turn=v.Meta.Turn,TotalCommands=1,FailedCount=1,Results=[new(){
                ActionId=queue?id+"_0":id,ActionType=action,Succeeded=false,IsTimeout=false,
                OrderType="OwnershipGuard",OrderResponse=code,OutcomeKind=OrderOutcomeKind.Failed,Message=message}]};

        static ToolProcessOutcome Execute(ToolSessionContext ctx,EmpireCompleteHumanView v,LlmToolCall call)
        {
            var spec=TurnToolCatalog.AllSpecs[call.Name];
            var args=TurnToolCatalog.ParseArgumentsToStringMap(call.Name,call.ArgumentsJson);
            ITurnToolHandler handler=call.Name=="city_queue"?new EditableQueueToolHandler():new SimulationOrderToolHandler();
            var outcome=handler.ExecuteAsync(ctx,call,spec,args,v,default).GetAwaiter().GetResult();
            bool observed=true;
            return EmpireTurnToolSession.FinalizeSequentialToolView(ctx,false,v,outcome,ref observed).Outcome;
        }

        static void Verify(ToolSessionContext ctx,EmpireCompleteHumanView v,LlmToolCall call,
            ToolProcessOutcome outcome,string action,bool queue=false)
        {
            var (cmd,ticket)=outcome.AuditedActions.Single();
            string actionId=queue?id+"_0":id;
            Assert(!outcome.Succeeded && outcome.ErrorCode==code && ticket.ActionType==action &&
                cmd.ActionType==action && cmd.ActionId==actionId && ticket.ActionId==actionId &&
                ticket is {Succeeded:false,IsTimeout:false,OutcomeKind:OrderOutcomeKind.Failed,
                    OrderType:"OwnershipGuard",OrderResponse:code,Message:message,FailureCode:null,
                    PostOrderResponse:null,PostOrderResponseValue:null,ValidationReadings:null,
                    EngineFailureFlags:null,PathResultStatus:null,EngagementReceipt:null} &&
                OrderAudit.Kind(ticket)==OrderAudit.Rejected && OrderAudit.VerifiedActions([ticket])==0 &&
                AtomicOrderReceiptLedger.ClassifyOrderOutcome(ticket)==ReceiptOutcomeKinds.Rejected,
                "The guard reply must remain a single rejected Bridge attempt with no native verdict.");
            Assert(outcome.Feedback.StartsWith("ERROR ["+code+"] ",StringComparison.Ordinal) &&
                outcome.Feedback.Contains(message,StringComparison.Ordinal) &&
                !outcome.Feedback.Contains("NotOwned",StringComparison.OrdinalIgnoreCase) &&
                !outcome.Feedback.Contains("PendingOrUnverified",StringComparison.Ordinal) &&
                !outcome.Feedback.Contains("SUCCESS:",StringComparison.Ordinal) &&
                (queue || outcome.Feedback==denied && ticket.VerificationMessage==null),
                "A later view replaced the refusal or attributed a different cause.");
            var proof=ToolDeliveryProof.Capture(outcome.Feedback,1,v.Meta.Turn,v,outcome.UpdatedView,
                call.Name,call.ArgumentsJson,action:call.Id);
            var observation=PlayerOrderObservation.Capture(1,v.Meta.Turn,v,outcome);
            bool changed=!ReferenceEquals(v,outcome.UpdatedView);
            Assert(proof!=null && proof.HasFullBody(outcome.Feedback) && !proof.HasFullBody(outcome.Feedback[..^1]) &&
                proof.InputFrame==v.Meta.SandboxFrame && proof.ReturnedFrame==outcome.UpdatedView.Meta.SandboxFrame &&
                proof.InputObservation==v.Meta.SeatObservationSequence &&
                proof.ReturnedObservation==outcome.UpdatedView.Meta.SeatObservationSequence &&
                observation!=null && observation.ActionIds.SequenceEqual(new[]{actionId}) &&
                observation.ReturnedFrame==(changed ? outcome.UpdatedView.Meta.SandboxFrame : (int?)null),
                "A stale input became a fresh action view or a partial refusal passed the body check.");

            string key=outcome.TargetKey;
            Assert(!string.IsNullOrWhiteSpace(key),"The refusal lost its history scope.");
            ctx.RecordToolOutcomeForRejectionFeedback(call.Name,key,false,code,outcome.Feedback);
            string note=ctx.CollectTopUnrecoverableRejections().Single();
            string prefix=$"[{code} @ {call.Name}({key})] ";
            Assert(note.StartsWith(prefix+"ERROR ["+code+"] ",StringComparison.Ordinal) &&
                note.Length<=prefix.Length+180 && note.Contains("No order sent.",StringComparison.Ordinal) &&
                !note.Contains('\n'),"The next-turn summary lost the no-order boundary.");
            string other=key=="51:queue"?"51:catalog":key=="51:catalog"?"51:queue":"unrelated";
            ctx.RecordToolOutcomeForRejectionFeedback(call.Name,other,true,"","");
            Assert(ctx.CollectTopUnrecoverableRejections().Single()==note,"Unrelated success erased the refusal.");
            ctx.RecordToolOutcomeForRejectionFeedback(call.Name,key,true,"","");
            Assert(ctx.CollectTopUnrecoverableRejections().Count==0,"A resolved refusal persisted.");
        }

        const string expired="No order sent. The time limit expired before your roster could be read. Refresh your player view before deciding.";
        run("RosterUnavailable316 only an exhausted initial wait identifies the deadline",()=>
        {
            static string Compact(string source)=>string.Concat(source.Where(c=>!char.IsWhiteSpace(c)));
            string guard=Compact(V065Code("src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs"));
            string text=Compact(expired);
            Assert(guard.Contains("if(city&&ProtectedCityThread())Monitor.TryEnter(mutex,0,reftaken);"+
                "elseMonitor.TryEnter(mutex,1200,reftaken);if(!taken&&!city){"+
                "varrefusal=RosterUnavailable(actionId,actionType);refusal.Message="+text+";returnrefusal;}"+
                "Func<bool>finish=null;if(!taken&&city&&!TryExtendCityRead(") &&
                guard.IndexOf(text,StringComparison.Ordinal)==guard.LastIndexOf(text,StringComparison.Ordinal),
                "The deadline notice escaped the timed wait or replaced the city extension.");
        });

        foreach(bool movement in new[]{true,false})
        foreach(bool waited in new[]{true,false})
        run("RosterUnavailable316 "+(movement?"move":"approach")+(waited?" deadline":" unknown cause"),()=>
        {
            var v=Page();var after=Page(true,true);
            var wire=new ScriptedObservations();
            string action=movement?"move_army":"goto_and_create_battle";
            var reply=Reply(v,action);
            // Identical elapsed time and same-frame observations cannot identify the cause.
            reply.Results[0].DurationMs=1200;
            if(waited)reply.Results[0].Message=expired;
            wire.Add(reply);wire.Add(after);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Seat(bridge,v);
            var call=new LlmToolCall{Id=id,Name=movement?"move_army":"attack",ArgumentsJson=movement?
                """{"armyId":"33","x":0,"y":0,"maxTurns":2}""":
                """{"armyId":"33","mode":"move","targetId":"50","maxTurns":2}"""};
            var result=Execute(ctx,v,call);
            var (cmd,ticket)=result.AuditedActions.Single();
            string expected=waited?expired:message;
            Assert(wire.Requests.SequenceEqual(new[]{post,get}) && wire.Replies.Count==0 &&
                cmd.ActionType==action && cmd.ActionId==id && ticket.ActionType==action && ticket.ActionId==id &&
                ticket is {Succeeded:false,IsTimeout:false,OutcomeKind:OrderOutcomeKind.Failed,
                    OrderType:"OwnershipGuard",OrderResponse:code,PostOrderResponse:null,PostOrderResponseValue:null,
                    FailureCode:null,PathResultStatus:null,EngineFailureFlags:null,ValidationReadings:null,EngagementReceipt:null} &&
                ticket.Message==expected && !result.Succeeded && result.ErrorCode==code &&
                result.Feedback=="ERROR ["+code+"] "+expected && OrderAudit.Kind(ticket)==OrderAudit.Rejected &&
                AtomicOrderReceiptLedger.ClassifyOrderOutcome(ticket)==ReceiptOutcomeKinds.Rejected &&
                OrderAudit.VerifiedActions([ticket])==0 && !ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation &&
                result.UpdatedView.Meta.SandboxFrame==v.Meta.SandboxFrame &&
                result.UpdatedView.Meta.SeatObservationSequence==after.Meta.SeatObservationSequence &&
                result.UpdatedView.Meta.CapturedAtUtc==after.Meta.CapturedAtUtc,
                "The read deadline was inferred, the refusal was reclassified or another order was sent.");
        });

        var orders=new (string Tool,string Action,string Json)[]
        {
            ("city_buyout","buyout_construction","""{"cityId":"51","index":0,"mode":"money"}"""),
            ("city_buyout","buyout_available_construction","""{"cityId":"51","available":true,"item":"Workshop","mode":"money"}"""),
            ("city_workers","adjust_workplace_population","""{"cityId":"51","job":"industry","toJob":"food","delta":1}"""),
            ("attack","create_battle","""{"armyId":"33","targetId":"50","mode":"direct","useInstantResolve":false}""")
        };
        foreach(var (tool,action,json) in orders)
        foreach(string mode in new[]{"fresh","same frame","missing","busy then fresh","busy twice"})
        run("RosterUnavailable308 "+action+" "+mode,()=>
        {
            var v=Page();var b=Page(true,mode=="same frame");
            var wire=new ScriptedObservations();
            wire.Add(Reply(v,action));
            bool busy=mode.StartsWith("busy",StringComparison.Ordinal);
            bool failed=mode is "missing" or "busy twice";
            if(busy)wire.Miss();
            if(mode=="busy twice")wire.Miss();
            else if(mode=="missing")wire.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            else wire.Add(b);
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Seat(bridge,v);
            var call=new LlmToolCall{Id=id,Name=tool,ArgumentsJson=json};
            var result=Execute(ctx,v,call);
            Verify(ctx,v,call,result,action);
            Assert(wire.Requests.SequenceEqual(busy ? new[]{post,get,get} : new[]{post,get}) &&
                wire.Replies.Count==0 && ctx.LastRefreshFailed==failed &&
                ctx.NeedsFreshViewBeforeNextMutation==(failed || mode=="same frame") &&
                ReferenceEquals(result.UpdatedView,v)==failed &&
                (failed || result.UpdatedView.Meta.SeatObservationSequence==b.Meta.SeatObservationSequence),
                "A read was skipped, an order was retried, or a stale frame enabled a follow-up write.");
            var p=result.AuditedActions.Single().Cmd.Parameters;
            bool selected=action switch
            {
                "buyout_construction"=>result.TargetKey=="51:queue" && p["constructionId"]=="81",
                "buyout_available_construction"=>result.TargetKey=="51:catalog" && p["constructibleName"]=="Workshop",
                "adjust_workplace_population"=>p["workplace"]=="Industry" && p["toWorkplace"]=="Food" && p["delta"]=="1",
                "create_battle"=>p["attackerArmyGuid"]=="33" && p["targetGuid"]=="50" && p["useInstantResolve"]=="false",
                _=>false
            };
            Assert(selected && (tool=="attack" || p["settlementGuid"]=="51"),"The selected action changed.");
        });

        foreach(bool batch in new[]{true,false})
        run("RosterUnavailable308 unrefreshed queue "+(batch?"batch":"remove"),()=>
        {
            var v=Page();var wire=new ScriptedObservations();
            string action=batch?"enqueue_construction":"remove_construction";
            wire.Add(Reply(v,action,true));
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var ctx=Seat(bridge,v);
            var call=new LlmToolCall{Id=id,Name="city_queue",ArgumentsJson=batch?
                """{"op":"add","cityId":"51","items":[{"item":"Workshop"},{"item":"Market"}]}""" :
                """{"op":"remove","cityId":"51","index":0}"""};
            var result=Execute(ctx,v,call);
            Verify(ctx,v,call,result,action,true);
            var (cmd,ticket)=result.AuditedActions.Single();
            Assert(wire.Requests.SequenceEqual(new[]{post}) && wire.Replies.Count==0 &&
                ReferenceEquals(result.UpdatedView,v) && !ctx.LastRefreshFailed && ctx.NeedsFreshViewBeforeNextMutation &&
                result.TargetKey=="51" && cmd.Parameters["settlementGuid"]=="51" &&
                ticket.VerificationMessage=="Rejected. No further orders sent." &&
                result.Feedback.Contains(batch?"Attempted 1/2. Matched replies 1.":"Attempted 1/1. Matched replies 1.") &&
                (batch ? cmd.Parameters["constructibleName"]=="Workshop" &&
                    result.Feedback.Contains("[Applied]=[none]") && result.Feedback.Contains("[Unsubmitted remaining]=[Market]")
                    : cmd.Parameters["constructionIndex"]=="0" && !string.IsNullOrWhiteSpace(cmd.Parameters[QueueIdentity.Field])),
                "An unavailable roster admitted another queue operation or obscured the remaining selection.");
            Assert(result.Feedback.Contains("51:queue") && !result.Feedback.Contains("Live Construction Queue") &&
                !result.Feedback.Contains("EarlierHead") &&
                (!cmd.Parameters.TryGetValue(QueueIdentity.Field,out var token) || !result.Feedback.Contains(token)),
                "An unrefreshed queue supplied a live position, price or private queue identity.");
        });

        foreach(string scenario in new[]{"wrong action","wrong seat","legacy ownership"})
        run("RosterUnavailable308 "+scenario,()=>
        {
            var v=Page();var wire=new ScriptedObservations();
            var (tool,action,json)=orders[3];
            var reply=Reply(v,action);
            if(scenario=="wrong action")reply.Results[0].ActionId="unrelated";
            else if(scenario=="wrong seat")reply.EmpireIndex=2;
            else
            {
                reply.Results[0].OrderResponse="NotOwned";
                reply.Results[0].Message="The selected army roster changed.";
            }
            wire.Add(reply);wire.Add(Page(true));
            using var bridge=new BridgeApiClient(new HttpClient(wire){BaseAddress=new Uri("http://test.invalid")});
            var result=Execute(Seat(bridge,v),v,new(){Id=id,Name=tool,ArgumentsJson=json});
            var ticket=result.AuditedActions.Single().Res;
            Assert(!result.Succeeded && wire.Requests.SequenceEqual(new[]{post,get}) && wire.Replies.Count==0 &&
                !result.Feedback.Contains(message) && !result.Feedback.Contains(code) &&
                (scenario=="legacy ownership" ?
                    result.ErrorCode=="NotOwned" && OrderAudit.Kind(ticket)==OrderAudit.Rejected :
                    result.ErrorCode=="PendingOrUnverified" && OrderAudit.Kind(ticket)==OrderAudit.Pending &&
                    result.Feedback.Contains("Do not resubmit.")),
                "A foreign or uncertain reply certified non-dispatch, or an existing ownership failure was relabeled.");
        });
    }
}
