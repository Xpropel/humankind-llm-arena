using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDiplomacyDecision288Tests(Action<string,Action> run)
    {
        static LlmToolCall Call(string action,int peer=2)=>new()
        {
            Id="reply-"+action,Name="diplomacy",ArgumentsJson=JsonSerializer.Serialize(new{empireId=peer,action})
        };
        static GameActionCommandDto Command(EmpireCompleteHumanView v,string action,int peer=2)
        {
            var call=Call(action,peer);
            Assert(TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args),"Bad synthetic input");
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,call.Name,args,v);
            Assert(error==null && cmd?.ActionType=="diplomatic_action" && cmd.Parameters["review"].Length==64 &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null,"Live preflight did not permit "+action);
            return cmd!;
        }
        static void Claim(EmpireCompleteHumanView v,int slot,int peer=2,bool ours=false)
        {
            var term=new DemandDto{InitiatorEmpireIndex=ours?1:peer,TargetEmpireIndex=ours?peer:1,
                GrievanceType="UnprovokedAttack",GrievanceCount=1,TurnCreated=127,Status="Valid",
                TargetGainType="Money",MoneyValue=500,MoneyValueExact=500};
            Assert(DemandIdentity.Bind(v.Meta,term,slot,"synthetic-claim"),"Claim identity");
            v.Diplomacy.Demands.Add(term);
        }
        static EmpireCompleteHumanView View(bool reciprocal=false)
        {
            var v=FieldView(1);var m=v.Meta;
            v.Military=new();v.Map=new(){HexTilesIncluded=true};
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.EmpireGuid=33;m.Turn=127;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(10);m.SeatObservationSequence=7;
            m.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true,IsAlive=true},new(){EmpireIndex=2,IsAlive=true},
                new(){EmpireIndex=3,IsAlive=true}];
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=700000;
            v.Economy.MoneyStockExact=700;v.Economy.MoneyStock=700;
            v.Diplomacy.GrievanceViewerEmpireIndex=1;
            v.Diplomacy.MajorRelations=[];v.Diplomacy.Demands=[];
            foreach(int peer in new[]{2,3})
            {
                v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=peer,OtherIsAlive=true,IsFullyKnown=true,
                    IsAtWar=false,DiplomaticState="Peace",TurnWhenStateBegun=120,
                    Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=peer,RelationState="Peace",EffectiveState="Peace",
                        DemandSourcesRead=true,HasStalled=false,MustAnswerEnforcedDemand=false,CrisisStatus="OnGoing"},
                    AvailableActions=new[]{"AcceptDemands","RefuseDemands","StallForTime","WithdrawDemands"}
                        .Where(a=>a!="WithdrawDemands" || reciprocal && peer==2)
                        .Select(Option).ToList()});
                Claim(v,1,peer);
            }
            if(reciprocal)Claim(v,1,ours:true);
            return v;
        }
        static DiplomaticActionOptionDto Option(string action)=>new()
            {Action=action,FailureFlags="None",IsAvailable=true,CanAfford=true};
        static EmpireCompleteHumanView Proposal(bool agreement,bool countered=false)
        {
            var v=View();var r=v.Diplomacy.MajorRelations[0];
            v.Diplomacy.Demands.RemoveAll(d=>d.InitiatorEmpireIndex==2);
            r.Conflict.CrisisStatus="None";
            string kind=agreement?"Agreement":"Treaty";
            r.AvailableActions=new[]{"Sign","Ignore","Insult","Counter"}.Where(a=>!countered || a!="Counter")
                .Select(a=>Option(a+kind)).ToList();
            int from=countered?1:2;string state=countered?"Countered":"Proposed";
            if(agreement)
            {
                r.CurrentLevels=new(){Military="Skirmish"};r.NextLevels=new(){Military="NonAggression"};
                r.PendingAgreementProposition=new(){Category="Military",Status=state,InitiatorEmpireIndex=from,
                    SignerEmpireIndex=1,TurnProposed=126,Bribe=50,BribeExact=50};
            }
            else r.PendingTreatyPropositions=[new(){TreatyType="Alliance",PropositionStatus=state,
                InitiatorEmpireIndex=from,SignerEmpireIndex=1,TurnProposed=126,Bribe=50,BribeExact=50}];
            return v;
        }
        static void Advance(EmpireCompleteHumanView v,int frames=1)
        {
            v.Meta.SandboxFrame+=frames;v.Meta.SeatObservationSequence++;
            v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
        }
        static void Block(SurrenderDecision decision,EmpireCompleteHumanView v,GameActionCommandDto cmd)
        {
            var stop=decision.Check(cmd,v);
            Assert(stop is {Succeeded:false,ErrorCode:"DiplomacyReviewChanged",AuditedActions:{Count:0}} &&
                ReferenceEquals(stop.UpdatedView,v) && stop.Feedback.Length<=180 && stop.Feedback.Contains("No order sent.") &&
                stop.Feedback.Contains("view_panel(tab=\"diplomacy\"") &&
                !stop.Feedback.Contains(cmd.Parameters["review"]),"Stale selection escaped or produced unsafe feedback");
        }
        // Stop synchronously at the serialized command boundary. No ledger or external transport.
        static void Dispatch(bool changed,bool freeze,bool uncertain=false,bool duty=false,bool unavailable=false)
        {
            var shown=View();var v=View();Advance(v);
            if(changed)Claim(v,2);
            var call=Call("AcceptDemands");var translated=Command(v,"AcceptDemands");
            Assert(DemandBundle.Payment(shown,2) is {MoneyDueOnAcceptance:500,AfterMoneyTerms:200} &&
                DemandBundle.Payment(v,2)?.AfterMoneyTerms==(changed?-300:200),"Expected a different payable bundle");
            Assert((Command(shown,"AcceptDemands").Parameters["review"]!=translated.Parameters["review"])==changed,
                "Preflight must bind the newly observed terms");
            if(duty)Enforce(v,2,true);
            if(unavailable)v.Diplomacy.MajorRelations[0].AvailableActions.RemoveAll(a=>a.Action=="AcceptDemands");
            var posts=new List<GameActionBatchRequest>();var game=new ScriptedObservations();
            if(uncertain)
            {
                var after=View();Advance(after);Advance(after);game.Add(after);
            }
            using var bridge=new BridgeApiClient(new HttpClient(new SurrenderWire286(game,(path,body)=>{
                Assert(path=="/api/v1/empires/1/actions","Unexpected write");
                posts.Add(JsonSerializer.Deserialize<GameActionBatchRequest>(body)!);
                if(uncertain && posts.Count==1)throw new HttpRequestException("Synthetic uncertain submission");
                throw new SurrenderPost286();
            })){BaseAddress=new Uri("https://bridge.invalid/"),Timeout=System.Threading.Timeout.InfiniteTimeSpan});
            bridge.BindLiveMatch(new(){GameId=shown.Meta.GameId,LoadId=shown.Meta.LoadId,Turn=127,IsInGame=true,
                PluginVersion=shown.Meta.BridgeVersion,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(127);
            var session=new EmpireTurnToolSession(127,1,new(){MapDiskSyncMode="Disabled",RequireManualBattles=true},
                bridge,null!,null!,null!);
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var ctx=(ToolSessionContext)typeof(EmpireTurnToolSession).GetField("_ctx",flags)!.GetValue(session)!;
            ctx.CurrentRoundIndex=1;
            var dispatch=typeof(EmpireTurnToolSession).GetMethod("DispatchNonTerminalToolAsync",flags)!;
            var queues=EditableQueueToolHandler.DecisionQueues.Capture(shown);
            var choice=freeze?SurrenderDecision.Capture(shown,1,127):null;
            ToolProcessOutcome? result=null;
            try
            {
                var task=(Task<ToolProcessOutcome>)dispatch.Invoke(session,[call,v,queues,choice,CancellationToken.None])!;
                result=task.GetAwaiter().GetResult();
            }
            catch(SurrenderPost286) { }
            if(uncertain)
            {
                Assert(posts.Count==1 && game.Replies.Count==0 &&
                    result is {Succeeded:false,ErrorCode:"PendingOrUnverified",AuditedActions:[var first]} &&
                    first.Res.OutcomeKind==OrderOutcomeKind.PendingOrUnverified &&
                    result.UpdatedView.Meta.SeatObservationSequence==9,"First POST was not pending with an unchanged bundle");
                choice!.Observe(call,result!);
                var again=Call("AcceptDemands");again.Id+="-second";
                Assert(EmpireTurnToolSession.ValidateOfferedCalls([call,again],["diplomacy"],out _,out _)==null,
                    "This duplicate response was already blocked at parsing");
                var fresh=View();Advance(fresh);Advance(fresh);Advance(fresh);game.Add(fresh);
                var live=ctx.RefreshViewAfterMutationAsync(result!.UpdatedView,true,false,default,0).GetAwaiter().GetResult();
                Assert(live.Meta.SeatObservationSequence==10 && !ctx.LastRefreshFailed,"Expected a fresh observation");
                var second=(Task<ToolProcessOutcome>)dispatch.Invoke(session,[again,live,queues,choice,CancellationToken.None])!;
                var denied=second.GetAwaiter().GetResult();
                Assert(denied is {Succeeded:false,ErrorCode:"DiplomacyReplyPending",AuditedActions:{Count:0}} &&
                    posts.Count==1 && game.Requests.Count==2 && game.Replies.Count==0,
                    "An unresolved order was dispatched a second time after refreshing");
                return;
            }
            Assert(game.Requests.Count==0,"Unexpected live observation");
            if(unavailable)
                Assert(posts.Count==0 && result is {Succeeded:false,ErrorCode:"DiplomacyUnavailable",
                    AuditedActions:[var rejected]} && rejected.Res.OrderType=="PreFlightValidation",
                    "The decision check displaced a live validation failure");
            else if((changed || duty) && freeze)
                Assert(posts.Count==0 && result is {Succeeded:false,ErrorCode:"DiplomacyReviewChanged",AuditedActions:{Count:0}},
                    "A changed claim or obligation would be accepted without the player's review");
            else Assert(result==null && posts is [{ExpectedTurn:127,Commands:[var cmd]}] &&
                cmd.ActionId==call.Id && cmd.Parameters["review"]==translated.Parameters["review"],
                "A valid fresh review should still reach exactly one command POST");
        }
        RunGiftDraft290Tests(run,View);
        run("R288 diplomacy: additional claim during decision does not cross dispatch",()=>Dispatch(true,true));
        run("R288 diplomacy: unchanged response posts once",()=>Dispatch(false,true));
        run("R288 diplomacy: nondecision caller retains the live review",()=>Dispatch(true,false));
        run("R288 diplomacy: two calls on one pending bundle reach one POST",()=>Dispatch(false,true,true));
        run("R288 diplomacy: new duty alone cannot reach POST",()=>Dispatch(false,true,duty:true));
        run("R288 diplomacy: live preflight has priority over changed duty",()=>Dispatch(false,true,duty:true,unavailable:true));

        foreach(string action in new[]{"AcceptDemands","RefuseDemands","StallForTime","WithdrawDemands"})
        {
            run("R288 diplomacy: "+action+" distinguishes a same-price replacement",()=>{
                var v=View(true);var frozen=SurrenderDecision.Capture(v,1,127);
                bool ours=action=="WithdrawDemands";
                v.Diplomacy.Demands.RemoveAll(d=>d.InitiatorEmpireIndex==(ours?1:2));
                Claim(v,2,ours:ours);Advance(v,0);
                Block(frozen,v,Command(v,action));
                Assert(frozen.Check(Command(v,"AcceptDemands",3),v)==null,"Other partner disturbed");
                Assert(SurrenderDecision.Capture(v,1,127).Check(Command(v,action),v)==null,"Fresh decision blocked");
            });
        }
        foreach(bool agreement in new[]{true,false})
        foreach(string prefix in new[]{"Sign","Counter","Ignore","Insult"})
        {
            string action=prefix+(agreement?"Agreement":"Treaty");
            run("R288 diplomacy: "+action+" reviews only the selected offer",()=>{
                var v=Proposal(agreement);var frozen=SurrenderDecision.Capture(v,1,127);
                var r=v.Diplomacy.MajorRelations[0];r.MyWarSupport=97;
                if(agreement)r.CurrentLevels.Cultural="Unrelated";
                Advance(v);Assert(frozen.Check(Command(v,action),v)==null,"Unchanged offer lost");
                if(agreement)r.PendingAgreementProposition.Category="Cultural";
                else r.PendingTreatyPropositions[0].TurnProposed=127;
                Block(frozen,v,Command(v,action));
            });
        }
        run("R288 diplomacy: repriced counter-signatures in either direction",()=>{
            foreach(bool agreement in new[]{true,false})foreach(int price in new[]{30,70})
            {
                var v=Proposal(agreement,true);var frozen=SurrenderDecision.Capture(v,1,127);
                string action=agreement?"SignAgreement":"SignTreaty";var r=v.Diplomacy.MajorRelations[0];
                Assert(frozen.Check(Command(v,action),v)==null,"Legitimate counter-signature lost");
                if(agreement){var a=r.PendingAgreementProposition;a.Bribe=price;a.BribeExact=price;}
                else {var t=r.PendingTreatyPropositions[0];t.Bribe=price;t.BribeExact=price;}
                Advance(v);Block(frozen,v,Command(v,action));
            }
        });
        run("R288 diplomacy: no retrospective authority on a new proposal",()=>{
            var v=Proposal(false);var r=v.Diplomacy.MajorRelations[0];var offer=r.PendingTreatyPropositions[0];
            r.PendingTreatyPropositions.Clear();
            var frozen=SurrenderDecision.Capture(v,1,127);
            r.PendingTreatyPropositions.Add(offer);Advance(v);
            Block(frozen,v,Command(v,"SignTreaty"));
        });
        run("R288 diplomacy: white peace without a published price remains selectable",()=>{
            var v=Proposal(false);var r=v.Diplomacy.MajorRelations[0];var t=r.PendingTreatyPropositions[0];
            r.IsAtWar=true;r.DiplomaticState="War";r.WarStartingTurn=120;r.WarInitiatorEmpireIndex=2;
            r.Conflict.RelationState="War";r.Conflict.EffectiveState="War";t.TreatyType="EndWar";t.Bribe=null;t.BribeExact=null;
            var frozen=SurrenderDecision.Capture(v,1,127);Advance(v);r.TheirWarSupport=99;
            Assert(frozen.Check(Command(v,"SignTreaty"),v)==null,"White peace or a support change was blocked");
            r.WarStartingTurn++;Block(frozen,v,Command(v,"SignTreaty"));
        });
        run("R288 diplomacy: action quote independent from balance and unrelated rows",()=>{
            var v=View();Claim(v,2);var r=v.Diplomacy.MajorRelations[0];
            var frozen=SurrenderDecision.Capture(v,1,127);Advance(v);
            v.Economy.MoneyStockRaw=800000;v.Economy.MoneyStockExact=800;v.Economy.MoneyStock=800;
            v.Diplomacy.Demands.Reverse();r.AvailableActions[1].InfluenceCostExact=20;
            Assert(frozen.Check(Command(v,"AcceptDemands"),v)==null,"Reordering or unrelated quote blocked the response");
            r.AvailableActions[0].InfluenceCostExact=10;r.AvailableActions[0].InfluenceCost=10;
            Block(frozen,v,Command(v,"AcceptDemands"));
        });
        run("R288 diplomacy: no cross-seat, cross-load, turn or clock substitution",()=>{
            foreach(Action<TurnMetaAndVictoryState> change in new Action<TurnMetaAndVictoryState>[]{
                m=>m.GameId+="b",m=>m.LoadId+="b",m=>m.EmpireGuid++,m=>m.Turn++,m=>m.SandboxFrame--,
                m=>m.SeatObservationSequence--,m=>m.CapturedAtUtc=m.CapturedAtUtc.AddSeconds(-1)})
            {
                var v=View();var frozen=SurrenderDecision.Capture(v,1,127);change(v.Meta);
                Block(frozen,v,Command(v,"AcceptDemands"));
            }
            var current=View();Block(SurrenderDecision.Capture(current,0,127),current,Command(current,"AcceptDemands"));
        });
        run("R288 diplomacy: outgoing changes concern acceptance, not incoming-only replies",()=>{
            var v=View(true);var frozen=SurrenderDecision.Capture(v,1,127);
            v.Diplomacy.Demands.RemoveAll(d=>d.InitiatorEmpireIndex==1);Advance(v);
            Block(frozen,v,Command(v,"AcceptDemands"));
            Assert(frozen.Check(Command(v,"RefuseDemands"),v)==null &&
                frozen.Check(Command(v,"StallForTime"),v)==null,"Changed the wrong side of the request");
        });
        run("R288 diplomacy: affordability can change while selected terms stay fixed",()=>{
            var v=Proposal(true,true);var r=v.Diplomacy.MajorRelations[0];
            var a=r.AvailableActions.Single(x=>x.Action=="SignAgreement");
            a.CanAfford=false;a.FailureFlags="NotEnoughMoney";
            var frozen=SurrenderDecision.Capture(v,1,127);
            Advance(v);a.CanAfford=true;a.FailureFlags="None";
            Assert(frozen.Check(Command(v,"SignAgreement"),v)==null,"Unchanged quote became affordable");
            r.NextLevels.Military="Different";Block(frozen,v,Command(v,"SignAgreement"));
        });
        foreach(string mode in new[]{"confirmed","failed","pending","wrong-id","wrong-review","wrong-seat",
            "new-incoming","changed-again","rollback","same-reference-target","same-reference-late","same-total","reordered"})
        {
            run("R288 diplomacy: withdrawal followed by acceptance, "+mode,()=>{
                var v=View(true);
                var term=v.Diplomacy.Demands.Single(d=>d.InitiatorEmpireIndex==2);
                if(mode.StartsWith("same-reference",StringComparison.Ordinal))
                {
                    term.TargetGainType="Territory";term.TargetTerritoryIndex=4;
                    v.Map.ExploredTerritories=[new(){TerritoryIndex=4},new(){TerritoryIndex=5}];
                    term.MoneyValue=null;term.MoneyValueExact=null;
                }
                if(mode=="reordered")Claim(v,2);
                var frozen=SurrenderDecision.Capture(v,1,127);
                var cmd=Command(v,"WithdrawDemands");var call=Call("WithdrawDemands");
                Assert(frozen.Check(cmd,v)==null,"Same-batch withdrawal must remain legal");
                var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                    OrderType="OrderDiplomaticAction",OrderResponse="Valid",PostOrderResponse="Valid",
                    PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.Applied};
                v.Diplomacy.Demands.RemoveAll(d=>d.InitiatorEmpireIndex==1);
                Advance(v,3);
                if(mode=="pending")ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;
                if(mode=="wrong-id")ticket.ActionId+="2";
                if(mode=="wrong-review")cmd.Parameters["review"]=new string('A',64);
                if(mode=="wrong-seat")v.Meta.EmpireGuid++;
                if(mode=="new-incoming")Claim(v,2);
                if(mode=="same-reference-target")term.TargetTerritoryIndex=5;
                if(mode=="same-total"){term.MoneyValue=250;term.MoneyValueExact=250;term.GrievanceCount=2;}
                if(mode=="reordered")v.Diplomacy.Demands.Reverse();
                frozen.Observe(call,new(mode!="failed","",[(cmd,ticket)],v));
                if(mode=="same-reference-late"){Advance(v);term.TargetTerritoryIndex=5;}
                if(mode=="wrong-seat")v.Meta.EmpireGuid--;
                if(mode=="changed-again")Claim(v,2);
                if(mode=="rollback")v.Meta.SandboxFrame--;
                var accept=Command(v,"AcceptDemands");
                if(mode is "confirmed" or "reordered")Assert(frozen.Check(accept,v)==null,"Verified withdrawal blocked unchanged incoming terms");
                else Block(frozen,v,accept);
            });
        }
        static void Pending(SurrenderDecision decision,EmpireCompleteHumanView v,GameActionCommandDto cmd)
        {
            var stop=decision.Check(cmd,v);
            Assert(stop is {Succeeded:false,ErrorCode:"DiplomacyReplyPending",AuditedActions:{Count:0},TargetKey:"2"} &&
                ReferenceEquals(stop.UpdatedView,v) && stop.Feedback.Length<=180 &&
                stop.Feedback.Contains("No order sent for this call.") && stop.Feedback.Contains("Do not resubmit.") &&
                stop.Feedback.Contains("view_panel(tab=\"diplomacy\"") &&
                !stop.Feedback.Contains(cmd.Parameters["review"]),"Previous unresolved reply was repeated or misreported");
        }
        foreach(var (first,second) in new[]{("AcceptDemands","RefuseDemands"),("WithdrawDemands","AcceptDemands"),
            ("AcceptDemands","WithdrawDemands"),("StallForTime","AcceptDemands"),
            ("SignAgreement","CounterAgreement"),("IgnoreTreaty","SignTreaty")})
        {
            run("R288 diplomacy: unverified "+first+" protects the same selection from "+second,()=>{
                var v=first.EndsWith("Agreement",StringComparison.Ordinal)?Proposal(true):
                    first.EndsWith("Treaty",StringComparison.Ordinal)?Proposal(false):View(true);
                var frozen=SurrenderDecision.Capture(v,1,127);
                var call=Call(first);var cmd=Command(v,first);
                Assert(frozen.Check(cmd,v)==null,"First reply not dispatched");
                var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                    OrderType="OrderDiplomaticAction",OrderResponse="Valid",PostOrderResponse="Valid",
                    PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
                Advance(v);
                frozen.Observe(call,new(false,"",[(cmd,ticket)],v,"PendingOrUnverified","2"));
                Advance(v);
                Pending(frozen,v,Command(v,second));
                Assert(frozen.Check(Command(v,"AcceptDemands",3),v)==null,"Another partner was blocked");
                if(first=="StallForTime")
                    Assert(frozen.Check(Command(v,"WithdrawDemands"),v)==null,"Independent outgoing terms were blocked");
                Assert(SurrenderDecision.Capture(v,1,127).Check(Command(v,second),v)==null,"Another response was blocked");
            });
        }
        run("R288 diplomacy: local denial and confirmed rejection are not pending",()=>{
            foreach(string kind in new[]{"preflight","stale","denied","foreign-id"})
            {
                var v=View();var frozen=SurrenderDecision.Capture(v,1,127);
                var cmd=Command(v,"AcceptDemands");var call=Call("AcceptDemands");
                if(kind=="stale")
                {
                    var changed=View();Claim(changed,2);
                    frozen.Observe(call,frozen.Check(Command(changed,"AcceptDemands"),changed)!);
                }
                else
                {
                    Assert(frozen.Check(cmd,v)==null,"First selection blocked");
                    var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                        OrderType=kind=="preflight"?"PreFlightValidation":"OrderDiplomaticAction",
                        OrderResponse="Invalid",OutcomeKind=OrderOutcomeKind.Failed};
                    if(kind=="foreign-id"){ticket.ActionId+="other";ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;}
                    frozen.Observe(call,new(false,"",[(cmd,ticket)],v,kind=="foreign-id"?"PendingOrUnverified":"Rejected"));
                }
                Advance(v);
                Assert(frozen.Check(Command(v,"RefuseDemands"),v)==null,"Rejection consumed unrelated live choices");
            }
        });
        static EmpireCompleteHumanView Treaty(string kind)
        {
            var v=Proposal(false);var r=v.Diplomacy.MajorRelations[0];
            var t=r.PendingTreatyPropositions[0];t.TreatyType=kind;
            if(kind=="EndWar")
            {
                r.IsAtWar=true;r.DiplomaticState="War";r.WarStartingTurn=120;r.WarInitiatorEmpireIndex=2;
                r.Conflict.RelationState="War";r.Conflict.EffectiveState="War";t.Bribe=null;t.BribeExact=null;
            }
            return v;
        }
        foreach(var (alias,requested) in new[]{("AcceptPeace","EndWar"),("signPEACE","EndWar"),
            ("AcceptPeaceDeal","EndWar"),("acceptALLIANCE","Alliance")})
        {
            run("R288 diplomacy: "+alias+" cannot sign a different kind of treaty",()=>{
                var correct=Treaty(requested);
                var matching=Command(correct,alias);
                Assert(matching.Parameters["action"]=="SignTreaty" && matching.Parameters["review"]==
                    Command(correct,"SignTreaty").Parameters["review"],"Matching alias lost its canonical review");
                foreach(string kind in new[]{"Alliance","EndWar","EndCrisis"}.Where(k=>k!=requested))
                {
                    var v=Treaty(kind);var call=Call(alias);
                    Assert(EmpireTurnToolSession.ValidateOfferedCalls([call],["diplomacy"],out _,out _)==null,
                        "Alias was rejected before translation");
                    Assert(TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args),"Bad alias fixture");
                    var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,call.Name,args,v);
                    Assert(cmd==null && error is {Length:<=180} && error.StartsWith("ERROR [TreatyTypeMismatch]") &&
                        error.Contains("No order sent.") && error.Contains("view_panel(tab=\"diplomacy\"") &&
                        !error.Contains(alias,StringComparison.OrdinalIgnoreCase),"Wrong treaty would be signed");
                    Assert(Command(v,"SignTreaty").Parameters["review"]==Command(v,"AcceptTreaty").Parameters["review"],
                        "A general signing request was assigned a narrower meaning");
                }
            });
        }
        run("R288 diplomacy: generic signature still binds the original treaty type",()=>{
            var before=Treaty("EndWar");var v=Treaty("Alliance");Advance(v);
            var choice=SurrenderDecision.Capture(before,1,127);
            Block(choice,v,Command(v,"SignTreaty"));Block(choice,v,Command(v,"AcceptTreaty"));
            Block(choice,v,Command(v,"AcceptAlliance"));
            var old=Treaty("Alliance");old.Meta.BridgeVersion="0.6.19";
            Assert(Command(old,"AcceptPeace").Parameters["action"]=="SignTreaty","Archived alias policy changed");
        });
        run("R288 diplomacy: cross-category offers do not inherit each other's pending state",()=>{
            var v=Proposal(true);var row=v.Diplomacy.MajorRelations[0];
            row.PendingTreatyPropositions=Treaty("Alliance").Diplomacy.MajorRelations[0].PendingTreatyPropositions;
            row.AvailableActions.Add(Option("SignTreaty"));
            var choice=SurrenderDecision.Capture(v,1,127);var call=Call("SignAgreement");var cmd=Command(v,"SignAgreement");
            Assert(choice.Check(cmd,v)==null,"Initial selection blocked");
            var lost=new GameActionResultDto{ActionId=call.Id,ActionType=cmd.ActionType,
                OrderResponse="NoResponse",OutcomeKind=OrderOutcomeKind.PendingOrUnverified};
            choice.Observe(call,new(false,"",[(cmd,lost)],v,"PendingOrUnverified","2"));
            Advance(v);
            Assert(choice.Check(Command(v,"SignTreaty"),v)==null,"Treaty confused with pending agreement");
            Pending(choice,v,Command(v,"IgnoreAgreement"));
        });
        static void Enforce(EmpireCompleteHumanView v,int peer,bool required)
        {
            v.Diplomacy.MajorRelations.Single(x=>x.OtherEmpireIndex==peer).Conflict.MustAnswerEnforcedDemand=required;
            string key=peer.ToString(System.Globalization.CultureInfo.InvariantCulture);
            v.Meta.MandatoryTurnBlockers.RemoveAll(b=>b.Category=="EnforcedDemand" && b.ReferenceId==key);
            if(required)v.Meta.MandatoryTurnBlockers.Add(new(){Category="EnforcedDemand",ReferenceId=key});
        }
        static void VerifyDuty(EmpireCompleteHumanView v,string action,bool required)
        {
            var gate=MandatoryDecisionService.EvaluateEndTurnGate(v,1,"fixture");
            var spec=TurnToolCatalog.AllSpecs["diplomacy"];
            bool allowed=PlayerReplyScope.Allows(spec,new(){{"empireId","2"},{"action",action}},v);
            Assert(gate.BlockingItems.Any(x=>x.Category=="EnforcedDemand" && x.DiplomaticPeer==2 &&
                x.IsHardEngineLock)==required && (!required || !gate.AllowedToEndTurn) && allowed==required,
                "Hard lock or response authority did not follow the selected partner");
        }
        foreach(bool initial in new[]{false,true})foreach(string action in new[]{"AcceptDemands","RefuseDemands"})
        {
            run($"R288 diplomacy: {action} with enforced={initial} cannot switch duties mid-response",()=>{
                var v=View();Enforce(v,2,initial);VerifyDuty(v,action,initial);
                var old=Command(v,action);var frozen=SurrenderDecision.Capture(v,1,127);
                Advance(v,0);Enforce(v,2,!initial);VerifyDuty(v,action,!initial);
                var fresh=Command(v,action);
                Assert(old.Parameters["review"]==fresh.Parameters["review"],"Fixture changed the negotiated terms");
                Block(frozen,v,fresh);
                Assert(SurrenderDecision.Capture(v,1,127).Check(fresh,v)==null,"Rechecked duty stayed blocked");
            });
        }
        run("R288 diplomacy: an existing wake tool cannot authorize a newly required peer",()=>{
            var v=View();Enforce(v,3,true);VerifyDuty(v,"AcceptDemands",false);
            var palette=EmpireTurnToolSession.PlayerPalette(v,new HashSet<string>(),manual:true,replies:true);
            var call=Call("AcceptDemands");
            Assert(EmpireTurnToolSession.ValidateOfferedCalls([call],palette.ActiveToolNames,out _,out _)==null,
                "Another required contact must make the diplomatic tool available");
            var frozen=SurrenderDecision.Capture(v,1,127);
            Advance(v);Enforce(v,2,true);VerifyDuty(v,"AcceptDemands",true);
            Block(frozen,v,Command(v,"AcceptDemands"));
            Assert(frozen.Check(Command(v,"AcceptDemands",3),v)==null,"Original duty blocked");
        });
        run("R288 diplomacy: unchanged duty ignores wallet and other peer's new lock",()=>{
            var v=View();Enforce(v,2,true);var frozen=SurrenderDecision.Capture(v,1,127);
            Advance(v);Enforce(v,3,true);VerifyDuty(v,"AcceptDemands",true);
            Assert(frozen.Check(Command(v,"AcceptDemands"),v)==null,"Another peer blocked acceptance");
            Advance(v);v.Economy.MoneyStockRaw=600000;v.Economy.MoneyStockExact=600;v.Economy.MoneyStock=600;
            Assert(frozen.Check(Command(v,"AcceptDemands"),v)==null,"Unrelated balance movement blocked a reply");
        });
        run("R288 diplomacy: incoming duty does not bind an outgoing withdrawal",()=>{
            var v=View(true);var frozen=SurrenderDecision.Capture(v,1,127);
            Enforce(v,2,true);Advance(v);
            Assert(frozen.Check(Command(v,"WithdrawDemands"),v)==null,"Incoming duty changed a different selection");
            Block(frozen,v,Command(v,"StallForTime"));
        });
        run("R288 diplomacy: changes to either visible duty source require review",()=>{
            foreach(bool gateOnly in new[]{true,false})
            {
                var v=View();var frozen=SurrenderDecision.Capture(v,1,127);
                if(gateOnly)v.Meta.MandatoryTurnBlockers.Add(new(){Category="EnforcedDemand",ReferenceId="2"});
                else v.Diplomacy.MajorRelations[0].Conflict.MustAnswerEnforcedDemand=true;
                Advance(v);Block(frozen,v,Command(v,"RefuseDemands"));
            }
        });
        run("R288 diplomacy: new decision after section or offer preview recovery",()=>{
            foreach(bool gap in new[]{true,false})
            {
                var v=Proposal(true);var r=v.Diplomacy.MajorRelations[0];var levels=r.NextLevels;
                if(gap)v.UnavailableSections.Add("Domain4.Settlements");else r.NextLevels=null;
                var frozen=SurrenderDecision.Capture(v,1,127);
                v.UnavailableSections.Clear();r.NextLevels=levels;Advance(v);
                var cmd=Command(v,"SignAgreement");Block(frozen,v,cmd);
                Assert(SurrenderDecision.Capture(v,1,127).Check(cmd,v)==null,"Complete fresh review remained blocked");
            }
        });
        run("R288 diplomacy: unreviewed operations and legacy snapshots preserve existing validation",()=>{
            var v=View();var frozen=SurrenderDecision.Capture(v,1,127);Advance(v);
            Assert(frozen.Check(new(){ActionType="diplomatic_action",
                Parameters=new(){{"otherEmpireIndex","2"},{"action","ProposeMilitaryAgreement"}}},v)==null,
                "A proposal is not a reply");
            v.Meta.BridgeVersion="0.6.19";var prior=SurrenderDecision.Capture(v,1,127);
            Claim(v,2);Assert(prior.Check(Command(v,"AcceptDemands"),v)==null,"Legacy protocol changed");
        });
    }
}
