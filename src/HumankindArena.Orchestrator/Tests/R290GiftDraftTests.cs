using System.Reflection;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunGiftDraft290Tests(Action<string,Action> run,Func<bool,EmpireCompleteHumanView> basis)
    {
        static LlmToolCall Call(string id,object args)=>new(){Id=id,Name="diplomacy",ArgumentsJson=JsonSerializer.Serialize(args)};
        static LlmToolCall Send(int peer=2)=>Call("offer",new{empireId=peer,action="ProposeGift"});
        static LlmToolCall Money()=>Call("amount",new{empireId=2,action="SetGiftAmount",currency="Money",amount=20});
        static LlmToolCall Add()=>Call("asset",new{empireId=2,action="SetGiftEntity",giftEntityId="451",include=true});
        static MajorDiplomaticRelationDto Peer(EmpireCompleteHumanView v,int peer=2)=>
            v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==peer);
        EmpireCompleteHumanView Page(int delta=0)
        {
            var v=basis(false);v.Diplomacy.Demands.Clear();
            v.Meta.SandboxFrame+=delta;v.Meta.SeatObservationSequence+=delta;
            v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(delta);
            v.Settlements=[new(){SettlementGuid=451,Status="Camp"}];
            foreach(int peer in new[]{2,3}){
                var r=Peer(v,peer);r.Conflict.CrisisStatus="None";
                r.GiftDraft=new(){Sender=1,Recipient=peer,Money=90,Influence=5,Review=new string(peer==2?'A':'B',64),Entities=[]};
                r.GiftCandidates=[new(){EntityGuid=451,GiftType="Camp",FailureFlags="None"}];
                r.AvailableActions=[new(){Action="ProposeGift",FailureFlags="None",CanAfford=true,IsAvailable=true}];
            }
            return v;
        }
        static GameActionCommandDto Cmd(EmpireCompleteHumanView v,LlmToolCall call)
        {
            Assert(TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args),"Malformed fixture.");
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,call.Name,args,v);
            Assert(error==null && cmd?.ActionType=="configure_gift","Gift selection did not translate.");
            return cmd!;
        }
        static SurrenderDecision Freeze(EmpireCompleteHumanView shown)=>SurrenderDecision.Capture(shown,1,127);
        static bool Held(SurrenderDecision review,EmpireCompleteHumanView v)
        {
            var cmd=Cmd(v,Send());var stop=review.Check(cmd,v);
            return stop is {Succeeded:false,ErrorCode:"GiftReviewChanged",AuditedActions:{Count:0}} &&
                ReferenceEquals(v,stop.UpdatedView) && stop.Feedback.Contains("No order sent for this call.") &&
                !stop.Feedback.Contains(cmd.Parameters["review"]);
        }
        // Follow the real session boundary. Only the mock POST handler can see an outbound proposal.
        void Dispatch(string mode,bool allowed,int recipient=2)
        {
            var original=Page();var current=Page(1);
            LlmToolCall? edit=mode switch{
                "blocked"=>Add(),
                "missing"=>Call("partial",new{empireId=2,action="SetGiftAmount",currency="Money"}),
                "extra"=>Call("extra",new{empireId=2,action="SetGiftEntity",giftEntityId="451",include=true,amount=5}),
                _=>null
            };
            if(mode=="blocked")Peer(current).GiftCandidates.Single().FailureFlags="Blocked";
            if(mode=="changed"){Peer(current).GiftDraft!.Money=40;Peer(current).GiftDraft!.Review=new string('C',64);}
            var proposal=Send(recipient);
            LlmToolCall[] calls=edit==null?[proposal]:[edit,proposal];
            Assert(EmpireTurnToolSession.ValidateOfferedCalls(calls,["diplomacy"],out _,out _)==null,"Invalid model batch.");
            var expected=Cmd(current,proposal);
            var writes=new List<GameActionBatchRequest>();var game=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(new SurrenderWire286(game,(path,body)=>{
                Assert(path=="/api/v1/empires/1/actions","Wrong route.");
                writes.Add(JsonSerializer.Deserialize<GameActionBatchRequest>(body)!);
                throw new SurrenderPost286();
            })){BaseAddress=new Uri("https://bridge.invalid/"),Timeout=System.Threading.Timeout.InfiniteTimeSpan});
            bridge.BindLiveMatch(new(){GameId=original.Meta.GameId,LoadId=original.Meta.LoadId,Turn=127,IsInGame=true,
                PluginVersion=original.Meta.BridgeVersion,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(127);
            var session=new EmpireTurnToolSession(127,1,new(){MapDiskSyncMode="Disabled",RequireManualBattles=true},
                bridge,null!,null!,null!);
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var ctx=(ToolSessionContext)typeof(EmpireTurnToolSession).GetField("_ctx",flags)!.GetValue(session)!;
            ctx.CurrentRoundIndex=1;
            var dispatch=typeof(EmpireTurnToolSession).GetMethod("DispatchNonTerminalToolAsync",flags)!;
            var queues=EditableQueueToolHandler.DecisionQueues.Capture(original);
            var choice=Freeze(original);ToolProcessOutcome? last=null;
            foreach(var call in calls){
                try{
                    var task=(Task<ToolProcessOutcome>)dispatch.Invoke(session,[call,current,queues,choice,CancellationToken.None])!;
                    last=task.GetAwaiter().GetResult();
                }catch(SurrenderPost286) when(ReferenceEquals(call,proposal)){last=null;break;}
                choice.Observe(call,last);
                if(ReferenceEquals(call,edit))
                    Assert(last is {Succeeded:false,AuditedActions:{Count:0}},"The failed edit reached the Bridge.");
                current=last.UpdatedView;
            }
            Assert(game.Requests.Count==0,"Unexpected extra read.");
            if(allowed)
                Assert(last==null && writes is [{Commands:[var cmd]}] && cmd.ActionId==proposal.Id &&
                    cmd.ActionType=="configure_gift" && cmd.Parameters["op"]=="propose" &&
                    cmd.Parameters["otherEmpireIndex"]==expected.Parameters["otherEmpireIndex"] &&
                    cmd.Parameters["review"]==expected.Parameters["review"],"Valid proposal lost or changed.");
            else Assert(writes.Count==0 && last is {ErrorCode:"GiftReviewChanged",AuditedActions:{Count:0}},
                "A failed edit or a replaced draft reached the proposal POST.");
        }
        foreach(string mode in new[]{"blocked","missing","extra","changed"})
            run("R290 gift blocks an obsolete proposal at dispatch: "+mode,()=>Dispatch(mode,false));
        run("R290 gift unchanged proposal reaches one POST",()=>Dispatch("ordinary",true));
        run("R290 gift an unrelated recipient is independent",()=>Dispatch("blocked",true,3));
        run("R290 gift cannot reuse an unchanged private review across identity or value changes",()=>{
            var choice=Freeze(Page());
            var v=Page(1);v.Meta.LoadId="other";
            Assert(Held(choice,v),"The same amount crossed loads.");
            v=Page(1);v.Meta.EmpireGuid++;
            Assert(Held(choice,v),"The same seat changed owner.");
            v=Page(1);Peer(v).Conflict.ViewerEmpireIndex=0;
            Assert(Held(choice,v),"Another viewer's relation was accepted.");
            v=Page(1);Peer(v).GiftDraft!.Influence=0;
            Assert(Held(choice,v),"A changed amount survived an unchanged review.");
            v=Page(1);Peer(v).GiftDraft!.Entities.Add(451);
            Assert(Held(choice,v),"An unreviewed asset was included.");
        });

        static GameActionResultDto Ticket(GameActionCommandDto cmd,string kind)=>new(){
            ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType=kind,Succeeded=true,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.Applied};
        foreach(string mode in new[]{"confirmed","pending","timeout","wrong-id","wrong-ticket","other-load",
            "other-seat","other-peer","changed-assets","changed-influence","same-review","same-frame","stale-observation","wrong-call"})
            run("R290 gift advances only the selected edit: "+mode,()=>{
                var start=Page();var v=Page(1);var after=Page(2);var call=Money();
                var choice=Freeze(start);var cmd=Cmd(v,call);
                Assert(choice.Check(cmd,v)==null,"A valid edit was blocked.");
                var t=Ticket(cmd,"OrderUpdateGiftFimsInfo");var row=Peer(after).GiftDraft!;
                row.Money=20;row.Review=new string('C',64);
                switch(mode){
                    case "pending":t.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                    case "timeout":t.IsTimeout=true;break;
                    case "wrong-id":t.ActionId="other";break;
                    case "wrong-ticket":t.OrderType="OrderDiplomaticAction";break;
                    case "other-load":after.Meta.LoadId="other";break;
                    case "other-seat":after.Meta.EmpireIndex=0;break;
                    case "other-peer":row.Recipient=3;break;
                    case "changed-assets":row.Entities.Add(451);break;
                    case "changed-influence":row.Influence=6;break;
                    case "same-review":row.Review=Peer(v).GiftDraft!.Review;break;
                    case "same-frame":after.Meta.SandboxFrame=v.Meta.SandboxFrame;break;
                    case "stale-observation":after.Meta.SeatObservationSequence=v.Meta.SeatObservationSequence;break;
                    case "wrong-call":call=Call("amount",new{empireId=2,action="SetGiftAmount",currency="Money",amount=12});break;
                }
                choice.Observe(call,new(mode!="pending","",[(cmd,t)],after));
                var later=Page(3);Peer(later).GiftDraft!.Money=20;Peer(later).GiftDraft!.Review=new string('C',64);
                if(mode=="confirmed")Assert(choice.Check(Cmd(later,Send()),later)==null,"Proven edit did not advance.");
                else Assert(Held(choice,later),"The later view supplied missing edit evidence.");
            });
        run("R290 gift opening and two proven edits preserve the selected money and asset",()=>{
            var v=Page();Peer(v).GiftDraft=null;
            Peer(v).AvailableActions=[new(){Action="StartToFillGiftProposition",IsAvailable=true,CanAfford=true,FailureFlags="None"}];
            var choice=Freeze(v);
            void Apply(LlmToolCall call,int frame,decimal money,bool add,string order){
                var cmd=Cmd(v,call);
                Assert(choice.Check(cmd,v)==null,"Valid editor sequence blocked.");
                var after=Page(frame);var draft=Peer(after).GiftDraft!;
                draft.Money=money;draft.Influence=0;draft.Review=new string((char)('C'+frame),64);
                if(add)draft.Entities.Add(451);
                choice.Observe(call,new(true,"",[(cmd,Ticket(cmd,order))],after));
                v=after;
            }
            Apply(Call("open",new{action="OpenGift",empireId=2}),1,0,false,"OrderDiplomaticAction");
            Apply(Money(),2,20,false,"OrderUpdateGiftFimsInfo");
            Apply(Add(),3,20,true,"OrderUpdateGiftInfo");
            Assert(choice.Check(Cmd(v,Send()),v)==null,"The reviewed complete draft was lost.");
            Peer(v).GiftDraft!.Entities.Clear();
            Assert(Held(choice,v),"A mutable draft changed the original selection.");
        });
        run("R290 gift an earlier unconfirmed edit cannot be repaired by a different edit or a later read",()=>{
            var v=Page();var choice=Freeze(v);
            choice.Observe(Add(),new(false,"",[],v,"GiftAssetUnavailable"));
            var cmd=Cmd(v,Money());Assert(choice.Check(cmd,v)==null,"An independent editor change was blocked.");
            var after=Page(1);Peer(after).GiftDraft!.Money=20;Peer(after).GiftDraft!.Review=new string('C',64);
            choice.Observe(Money(),new(true,"",[(cmd,Ticket(cmd,"OrderUpdateGiftFimsInfo"))],after));
            Assert(Held(choice,after) && Freeze(after).Check(Cmd(after,Send()),after)==null,
                "A different edit erased the failure or the next response inherited it.");
        });
        run("R290 gift an exact zero clears Influence and an explicit removal preserves Money",()=>{
            var v=Page();Peer(v).GiftDraft!.Entities.Add(451);
            var choice=Freeze(v);var call=Call("clear",new{action="SetGiftAmount",empireId=2,amount=0,currency="Influence"});
            var clear=Cmd(v,call);
            Assert(choice.Check(clear,v)==null,"A valid zero was lost.");
            var next=Page(1);var d=Peer(next).GiftDraft!;
            d.Entities.Add(451);d.Influence=0;d.Review=new string('C',64);
            choice.Observe(call,new(true,"",[(clear,Ticket(clear,"OrderUpdateGiftFimsInfo"))],next));
            var remove=Call("remove",new{action="SetGiftEntity",empireId=2,giftEntityId="451",include=false});
            var cmd=Cmd(next,remove);
            Assert(choice.Check(cmd,next)==null,"A valid removal was lost.");
            var after=Page(2);Peer(after).GiftDraft!.Influence=0;Peer(after).GiftDraft!.Review=new string('D',64);
            choice.Observe(remove,new(true,"",[(cmd,Ticket(cmd,"OrderUpdateGiftInfo"))],after));
            Assert(choice.Check(Cmd(after,Send()),after)==null,"A confirmed Money-only proposal was lost.");
        });
        run("R290 gift incoming replies and safe cancellation stay independent of a failed outgoing edit",()=>{
            var v=Page();var choice=Freeze(v);
            choice.Observe(Add(),new(false,"",[],v,"GiftAssetUnavailable"));
            Assert(choice.Check(Cmd(v,Call("cancel",new{action="CancelGift",empireId=2})),v)==null,
                "Safe cancellation was blocked.");
            Peer(v).GiftDraft=null;
            foreach(string action in new[]{"AcceptGift","RefuseGift"})
                Peer(v).AvailableActions.Add(new(){Action=action,IsAvailable=true,CanAfford=true,FailureFlags="None"});
            v.Diplomacy.PendingGifts.Add(new(){InitiatorEmpireIndex=2,OtherEmpireIndex=1,IsInitiator=false,
                ProposedAtTurn=127,Status="Proposed",Review=new string('E',64),MoneyCurrent=15,MoneyExact=15,
                InfluenceCurrent=0,InfluenceExact=0,AvailableEntities=[]});
            foreach(string action in new[]{"AcceptGift","RefuseGift"})
                Assert(choice.Check(Cmd(v,Call(action,new{action,empireId=2})),v)==null,"Incoming reply was blocked.");
        });
        run("R290 gift legacy selection retains its live validation",()=>{
            var v=Page();v.Meta.BridgeVersion="0.6.19";var choice=Freeze(v);
            choice.Observe(Add(),new(false,"",[],v,"GiftAssetUnavailable"));
            Assert(choice.Check(Cmd(v,Send()),v)==null,"Legacy scope changed.");
        });
    }
}
