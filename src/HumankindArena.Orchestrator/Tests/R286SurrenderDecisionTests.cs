using System.Reflection;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSurrenderDecision286Tests(Action<string,Action> run)
    {
        const string terms="surrender_terms", diplomacy="diplomacy";
        const BindingFlags stat=BindingFlags.NonPublic|BindingFlags.Static, inst=BindingFlags.NonPublic|BindingFlags.Instance;
        // Test-first: the frozen host has no second check. Its real translator
        // and preflight still run so a red result requires a dispatchable order.
        var guard=typeof(SimulationOrderToolHandler).Assembly.GetType("HumankindArena.Orchestrator.Tools.SurrenderDecision");
        object? Freeze(EmpireCompleteHumanView v)=>guard?.GetMethod("Capture",stat)!.Invoke(null,[v,1,127]);
        ToolProcessOutcome? Check(object? frozen,GameActionCommandDto cmd,EmpireCompleteHumanView v)=>
            (ToolProcessOutcome?)guard?.GetMethod("Check",inst)!.Invoke(frozen,[cmd,v]);
        void Observe(object? frozen,LlmToolCall call,ToolProcessOutcome result)=>
            guard?.GetMethod("Observe",inst)!.Invoke(frozen,[call,result]);

        static LlmToolCall Call(string name,object args)=>new(){Id="request",Name=name,ArgumentsJson=JsonSerializer.Serialize(args)};
        static LlmToolCall Send()=>Call(terms,new{empireId=2,op="propose",submit=true});
        static LlmToolCall Add()=>Call(terms,new{empireId=2,op="propose",submit=false,territories="4"});
        static LlmToolCall Cancel()=>Call(terms,new{empireId=2,op="cancel"});
        static LlmToolCall Embassy(string action)=>Call(diplomacy,new{empireId=2,action});
        static GameActionCommandDto Command(EmpireCompleteHumanView v,LlmToolCall call)
        {
            Assert(TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args),"Bad synthetic input");
            var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,call.Name,args,v);
            Assert(error==null && cmd?.ActionType=="configure_surrender_terms" &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null,"Not an executable fresh choice: "+call.Name);
            return cmd!;
        }
        static SurrenderPropositionDto Offer(int peer,bool sent,bool force=false)=>new()
        {
            WinnerEmpireIndex=force==sent?peer:1,LoserEmpireIndex=force==sent?1:peer,EmpireToFill=sent?peer:1,
            OfferReference=new string((char)('0'+peer+(force?4:0)+(sent?2:0)),64),Status=sent?"Proposed":"None",
            IsForced=sent?force:null,ProposedAtTurn=sent?126:null,ReceivesEdits=sent?null:true,
            EditorSlot=sent?null:force?"ForcedOtherToSurrenderProposition":"CurrentSurrenderToOtherProposition",
            IncludedTermsComplete=true,WinnerWarScore=40,WinnerWarScoreExact=40,OverallDemandCostExact=0,
            MoneyRetributionIncluded=true,MoneyRetributionCount=2,MoneyRetributionGainPer=8,MoneyRetributionGainPerExact=8,
            MoneyRetributionWarCostPerExact=1,IncludedTerritoriesCostExact=0,IncludedDemandCostExact=0,
            SubmissionFailureFlags="None",SubmissionWarCostExact=20,MustIncludeDemands=sent?null:false,
            TerritoryTerms=sent?[]:[new(){TerritoryIndex=4,Included=false,WarCostExact=3,FailureFlags="None"}]
        };
        static EmpireCompleteHumanView View(bool sent=false,bool force=false)
        {
            var v=FieldView(1);var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.EmpireGuid=33;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(10);m.SeatObservationSequence=7;
            m.KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true,IsAlive=true},new(){EmpireIndex=2,IsAlive=true},
                new(){EmpireIndex=3,IsAlive=true}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=4},new(){TerritoryIndex=5}];
            v.Diplomacy.MajorRelations.Clear();v.Diplomacy.SurrenderPropositions.Clear();
            foreach(int other in new[]{2,3})
            {
                v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=other,OtherIsAlive=true,IsAtWar=true,
                    IsFullyKnown=true,DiplomaticState="War",WarScoreStatus="Direct",TurnWhenStateBegun=122,
                    WarStartingTurn=122,WarInitiatorEmpireIndex=1,Conflict=new(){RelationState="War",
                        ViewerEmpireIndex=1,PartnerEmpireIndex=other,DemandSourcesRead=true,SurrenderSlotsRead=true},
                    AvailableActions=new[]{"StartToFillSurrenderProposition","AllowToForceOtherToSurrender",
                        "AllowToForceOtherToSurrenderToAlly","CancelSurrenderProposition","DeclareSurrender",
                        "ProposeToSurrender","AcceptSurrender","RefuseSurrender"}.Select(name=>new DiplomaticActionOptionDto
                        {Action=name,FailureFlags="None",IsAvailable=true,CanAfford=true,InfluenceCostExact=7,InfluenceCost=7}).ToList()});
                v.Diplomacy.SurrenderPropositions.Add(Offer(other,other==2 && sent,other==2 && force));
            }
            return v;
        }
        static SurrenderPropositionDto Primary(EmpireCompleteHumanView v)=>v.Diplomacy.SurrenderPropositions[0];
        static void Advance(EmpireCompleteHumanView v,bool next=true)
        {
            if(next)v.Meta.SandboxFrame++;
            v.Meta.SeatObservationSequence++;v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
        }
        static void Increase(SurrenderPropositionDto p){p.MoneyRetributionGainPer=11;p.MoneyRetributionGainPerExact=11;}
        static void Include(SurrenderPropositionDto p)
        {
            p.IncludedTerritoryIndices.Add(4);p.TerritoryTerms.Single().Included=true;p.IncludedTerritoriesCostExact=3;
        }
        void Refused(object? frozen,EmpireCompleteHumanView v,LlmToolCall call,string reason)
        {
            var cmd=Command(v,call);var parameters=JsonSerializer.Serialize(cmd.Parameters);
            var refusal=Check(frozen,cmd,v);
            Assert(refusal is {Succeeded:false,ErrorCode:"SurrenderReviewChanged",AuditedActions:{Count:0}} &&
                ReferenceEquals(v,refusal.UpdatedView) && refusal.Feedback.Contains("No order sent.") &&
                !refusal.Feedback.Contains(Primary(v).OfferReference) &&
                (!cmd.Parameters.TryGetValue("review",out var hash) || !refusal.Feedback.Contains(hash)) &&
                parameters==JsonSerializer.Serialize(cmd.Parameters),"Stale choice dispatchable or leaked: "+reason);
        }
        void Same(object? frozen,EmpireCompleteHumanView v,LlmToolCall call)=>
            Assert(Check(frozen,Command(v,call),v)==null,"Unchanged legal choice blocked: "+call.ArgumentsJson);

        RunBilateralReceipt294Tests(run,()=>View(),()=>Offer(2,false,true));
        RunSurrenderMenu307Tests(run,force=>View(force:force));
        RunFlaggedDraft314Tests(run,force=>View(force:force));
        run("R286 surrender: both submission tools and aliases reject a changed reviewed payment",()=>{
            foreach(var call in new[]{Send(),Embassy("ProposeToSurrender"),Embassy("ProposeSurrender")})
            {
                var v=View();var old=Freeze(v);var previous=Command(v,call).Parameters["review"];
                Advance(v);Increase(Primary(v));
                Assert(previous!=Command(v,call).Parameters["review"],"Latest terms were not rebound by the existing translator");
                Refused(old,v,call,"same object, changed terms");Same(Freeze(v),v,call);
            }
        });
        run("R286 surrender: both directions of a sent offer and both response channels require the same offer",()=>{
            foreach(bool force in new[]{false,true})
            foreach(var call in new[]{Call(terms,new{empireId=2,op="accept"}),Call(terms,new{empireId=2,op="refuse"}),
                Embassy("AcceptSurrender"),Embassy("RefuseSurrender"),Embassy("declinesurrender")})
            {
                var v=View(true,force);var old=Freeze(v);Advance(v,false);Same(old,v,call);
                Primary(v).OfferReference=new string('9',64);
                Refused(old,v,call,"new slot, same text");var selected=Freeze(v);
                Increase(Primary(v));Advance(v);Refused(selected,v,call,"changed quote");
                selected=Freeze(v);Primary(v).Status="Countered";Refused(selected,v,call,"countered");
                selected=Freeze(v);Primary(v).ProposedAtTurn--;Refused(selected,v,call,"changed creation");
                Same(Freeze(v),v,call);
            }
        });
        run("R286 surrender: incomplete terms cannot be accepted, unchanged refusal and cancellation remain legal",()=>{
            var v=View(true);var whole=Freeze(v);Primary(v).IncludedTermsComplete=false;Advance(v);
            Refused(whole,v,Embassy("RefuseSurrender"),"lost visibility");
            Same(Freeze(v),v,Embassy("RefuseSurrender"));
            Assert(new SurrenderSelection{Other=2,Op="accept"}.Check(v)!=null,"Partial agreement accepted");
            v=View();Primary(v).IncludedTermsComplete=false;Same(Freeze(v),v,Cancel());
        });
        run("R286 surrender: stable edits and forcing legal, altered clauses, slots and roles rejected",()=>{
            foreach(var call in new[]{Add(),Cancel(),Call(terms,new{empireId=2,op="propose",vassalize=true,submit=false})})
            {
                var v=View();var old=Freeze(v);Advance(v);Same(old,v,call);
                Primary(v).TerritoryTerms[0].WarCostExact=4;Refused(old,v,call,"clause cost");
            }
            foreach(var call in new[]{Embassy("DeclareSurrender"),Call(terms,new{empireId=2,op="force",submit=true})})
            {
                var v=View(false,true);var old=Freeze(v);Advance(v);Same(old,v,call);
                Include(Primary(v));Refused(old,v,call,"new winner land");Same(Freeze(v),v,call);
            }
            var a=View();var first=Freeze(a);a.Diplomacy.SurrenderPropositions[0]=Offer(2,false,true);
            Refused(first,a,Cancel(),"same command would cancel opposite editor");
            var second=Freeze(a);Primary(a).ReceivesEdits=false;
            a.Diplomacy.SurrenderPropositions.Add(Offer(2,false));
            Refused(second,a,Cancel(),"editor switch");Same(Freeze(a),a,Cancel());
            var stable=Freeze(a);a.Diplomacy.SurrenderPropositions.Reverse();Same(stable,a,Cancel());
            a.Diplomacy.SurrenderPropositions.Add(Offer(2,true));
            Refused(stable,a,Cancel(),"new sibling");
        });
        run("R286 surrender: an open, edit and submission require fresh decisions after changes",()=>{
            var v=View();v.Diplomacy.SurrenderPropositions.RemoveAt(0);
            var old=Freeze(v);
            var open=Call(terms,new{empireId=2,op="propose",submit=false});
            Same(old,v,open);
            Same(old,v,Call(terms,new{empireId=2,op="allow_ally"}));
            v.Diplomacy.SurrenderPropositions.Insert(0,Offer(2,false));Advance(v);
            Refused(old,v,Add(),"unreviewed new editor");Refused(old,v,Send(),"open and send");
            var editing=Freeze(v);Same(editing,v,Add());Include(Primary(v));Advance(v);
            Refused(editing,v,Send(),"edit and send");Same(Freeze(v),v,Send());
            var current=Freeze(v);v.Diplomacy.SurrenderPropositions.RemoveAt(0);
            Refused(current,v,open,"read became reopen");
        });
        run("R286 surrender: a failed or pending edit cannot accidentally submit the unchanged draft",()=>{
            foreach(string mode in new[]{"local","preflight","pending","applied"})
            {
                var v=View();var d=Freeze(v);var call=Add();var cmd=Command(v,call);
                var result=new ToolProcessOutcome(mode=="applied","synthetic",[],v);
                if(mode!="local")result.AuditedActions.Add((cmd,new GameActionResultDto{
                    ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=mode is "applied" or "pending",
                    OrderType=mode=="preflight"?"PreFlightValidation":"OrderChangeSurrenderTerritoryState",
                    OutcomeKind=mode=="pending"?OrderOutcomeKind.PendingOrUnverified:
                        mode=="applied"?OrderOutcomeKind.Applied:OrderOutcomeKind.Failed}));
                Observe(d,call,result);Advance(v);
                Refused(d,v,Embassy("ProposeSurrender"),mode);Refused(d,v,Send(),mode);
                Refused(d,v,Cancel(),mode);Refused(d,v,Add(),mode);
                Same(d,v,Call(terms,new{empireId=3,op="propose",submit=true}));Same(Freeze(v),v,Send());
            }
            var b=View(true);var selected=Freeze(b);
            Observe(selected,Embassy("DeclineSurrender"),new(false,"unverified",[],b));
            Refused(selected,b,Call(terms,new{empireId=2,op="accept"}),"response alias followed by opposite response");
        });
        run("R286 surrender: read-only repeats and independent decisions do not consume an editor",()=>{
            var v=View();var d=Freeze(v);
            Observe(d,Call(terms,new{op="propose",empireId=2,submit=false}),new(true,"Read only.",[],v));
            Observe(d,Embassy("IgnoreTreaty"),new(false,"unrelated",[],v));
            Observe(d,Call("view_panel",new{tab="diplomacy",targetId="2"}),new(false,"unrelated",[],v));
            Observe(d,Call(terms,new{op="force",empireId=3,submit=true}),new(false,"unrelated",[],v));
            Increase(v.Diplomacy.SurrenderPropositions[1]);v.Diplomacy.MajorRelations.Reverse();
            v.Diplomacy.MajorRelations[1].AvailableActions.Reverse();v.Economy.MoneyStockExact=901;
            Advance(v);Same(d,v,Send());
            Assert(Check(d,new(){ActionType="diplomatic_action"},v)==null,"Other action blocked");
            var old=View();old.Meta.BridgeVersion="0.6.19";var legacy=Freeze(old);
            Increase(Primary(old));Advance(old);Same(legacy,old,Send());
        });
        run("R286 surrender: no reuse between scopes or incomplete, stale or ambiguous pages",()=>{
            var bad=new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.LoadId+="2",v=>v.Meta.GameId+="2",v=>v.Meta.Turn++,v=>v.Meta.EmpireGuid++,
                v=>v.Meta.WorldWrap=!v.Meta.WorldWrap,v=>v.Meta.BridgeVersion="0.6.19",v=>v.Meta.SandboxFrame--,
                v=>v.Meta.SeatObservationSequence--,v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(-1),
                v=>v.Meta.SeatObservationSequence=null,v=>v.Meta.SeatObservationSequence++,v=>v.Meta.CapturedAtUtc=default,
                v=>v.Diplomacy.MajorRelations[0].WarStartingTurn--,v=>v.Diplomacy.MajorRelations[0].WarInitiatorEmpireIndex=2,
                v=>v.Diplomacy.MajorRelations[0].Conflict.ViewerEmpireIndex=0,
                v=>v.Diplomacy.MajorRelations[0].Conflict.PartnerEmpireIndex=3,
                v=>v.Diplomacy.MajorRelations[0].Conflict.SurrenderSlotsRead=null,
                v=>v.Diplomacy.MajorRelations.Add(v.Diplomacy.MajorRelations[0]),
                v=>v.Diplomacy.SurrenderPropositions[1].OfferReference=Primary(v).OfferReference,
                v=>Primary(v).OfferReference="bad",v=>Primary(v).EditorSlot="ForcedOtherToSurrenderProposition",
                v=>Primary(v).ReceivesEdits=null,v=>Primary(v).IsForced=false,v=>Primary(v).ProposedAtTurn=120,
                v=>Primary(v).TerritoryTerms.Add(new(){TerritoryIndex=4,FailureFlags="None"}),
                v=>Primary(v).IncludedTerritoryIndices.Add(4),
                v=>v.Diplomacy.MajorRelations[0].AvailableActions.First(a=>a.Action=="ProposeToSurrender").InfluenceCostExact=9,
                v=>v.Diplomacy.MajorRelations[0].AvailableActions.Add(new(){Action="ProposeToSurrender",CanAfford=true,IsAvailable=true})};
            foreach(var change in bad)
            {
                var v=View();var cmd=Command(v,Send());var d=Freeze(v);change(v);
                Assert(Check(d,cmd,v)?.ErrorCode=="SurrenderReviewChanged","Changed second view");
                var broken=Freeze(v);var good=View();Advance(good);
                // Reordered time alone can be a valid earlier page. Shape and role failures
                // are exercised in both directions separately below.
                if(v.Meta.SandboxFrame==good.Meta.SandboxFrame-1 && v.Meta.SeatObservationSequence==7 &&
                    v.Meta.CapturedAtUtc==DateTimeOffset.UnixEpoch.AddMinutes(10))
                    Refused(broken,good,Send(),"changed first page");
            }
            var a=View();a.Diplomacy.MajorRelations[0].Conflict.SurrenderSlotsRead=false;
            Refused(Freeze(a),View(),Send(),"incomplete then complete");
            a=View();a.Meta.EmpireIndex=0;Refused(Freeze(a),View(),Send(),"other seat");
            var b=View();var noReview=Command(b,Send());noReview.Parameters.Remove("review");
            Assert(Check(Freeze(b),noReview,b)!=null,"Missing execution review");
        });
        run("R286 surrender: a current read is never sent and an otherwise executable stale order stops before the bridge",()=>{
            var v=View();var selected=Freeze(v);Advance(v);Increase(Primary(v));
            var runSelected=typeof(SimulationOrderToolHandler).GetMethod("ExecuteDecisionAsync",inst);
            Assert(runSelected!=null && selected!=null,"No live handler seam");
            foreach(var call in new[]{Send(),Embassy("ProposeToSurrender"),Call(terms,new{op="propose",empireId=2,submit=false})})
            {
                Assert(TurnToolCatalog.TryGetSpec(call.Name,out var spec),"No tool");
                Assert(TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args),"No arguments");
                var context=new ToolSessionContext(v.Meta.Turn,1,new(),null!,null!,null!);
                var task=(Task<ToolProcessOutcome>)runSelected!.Invoke(new SimulationOrderToolHandler(),
                    [context,call,spec,args,v,selected,CancellationToken.None])!;
                var result=task.GetAwaiter().GetResult();
                bool read=args.GetValueOrDefault("submit")?.Equals("false",StringComparison.OrdinalIgnoreCase)==true;
                Assert(result.AuditedActions.Count==0 && result.Succeeded==read && result.Feedback.Contains("No order sent.") &&
                    (read?result.Feedback.StartsWith("Read only."):result.ErrorCode=="SurrenderReviewChanged"),
                    "Real dispatch path did not preserve the no-order boundary");
            }
        });

        run("R286 failed edits with unknown operations still consume that peer for this response",()=>
        {
            foreach(var call in new[]{
                Call(terms,new{empireId=2,op="edit",territories="4",submit=false}),
                Call(terms,new{empireId=2,territories="4",submit=false})})
            {
                var v=View();var d=Freeze(v);
                Assert(TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args),"Object required");
                var (error,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,call.Name,args,v);
                Assert(error!=null && cmd==null,"The invalid edit unexpectedly translated.");
                Observe(d,call,new(false,"invalid",[],v,"InvalidArguments"));
                Advance(v);
                Refused(d,v,Send(),"invalid edit");Refused(d,v,Embassy("ProposeToSurrender"),"invalid edit alias");
                Same(d,v,Call(terms,new{empireId=3,op="propose",submit=true}));Same(Freeze(v),v,Send());
            }
        });
        run("R286 failed live refresh bars a second surrender decision even if prices match",()=>
        {
            var v=View(true);var d=Freeze(v);
            Observe(d,Embassy("RefuseSurrender"),new(false,"unavailable",[],v,"SnapshotUnavailable"));
            Advance(v);Refused(d,v,Call(terms,new{empireId=2,op="accept"}),"No fresh turn observation");
            Same(Freeze(v),v,Call(terms,new{empireId=2,op="accept"}));
        });

        run("R286 failed internal surrender steps leave unrelated diplomacy untouched",()=>
        {
            foreach(string op in new[]{"CancelSurrenderProposition","StartToFillSurrenderProposition"})
            {
                var v=View();var frozen=Freeze(v);
                Observe(frozen,Embassy(op),new(false,"invalid",[],v,"InvalidArguments"));
                Refused(frozen,v,Send(),op);
                Same(frozen,v,Call(terms,new{empireId=3,op="propose",submit=true}));
            }
        });

        // Exercise the actual model transport, tool reservation, fresh observation,
        // session dispatch, order handler and command transport. Capture and Observe
        // mirror the two calls in the outer loop, which otherwise writes an archive.
        void SessionProbe(string mode)
        {
            var shown=View();
            shown.Military=new();shown.Map=new(){HexTilesIncluded=true};
            foreach(var row in shown.Diplomacy.SurrenderPropositions)row.TerritoryTerms.Clear();
            PlayerViewBoundary.Check(shown,1,shown.Meta.GameId,127);
            var current=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(shown))!;
            bool legal=mode=="unchanged";
            var fail=Call(terms,new{empireId=2,op="propose",submit=false,territories="99"});
            var read=Call(terms,new{empireId=2,op="propose",submit=false});
            LlmToolCall[] calls=mode switch
            {
                "edit"=>[fail,Embassy("ProposeToSurrender")],
                "identity"=>[Embassy("ProposeToSurrender")],
                "unchanged"=>[read,Send()],
                _=>[Send()]
            };
            for(int i=0;i<calls.Length;i++)calls[i].Id="choice-"+i;
            var palette=EmpireTurnToolSession.PlayerPalette(shown,new HashSet<string>(),manual:true,replies:false);
            var game=new ScriptedObservations();var model=new ScriptedObservations();
            var commands=new List<GameActionBatchRequest>();bool intercepted=false;
            model.Add(new{model="fixture",choices=new[]{new{index=0,finish_reason="tool_calls",
                message=new{role="assistant",tool_calls=calls.Select(c=>new{id=c.Id,type="function",
                    function=new{name=c.Name,arguments=c.ArgumentsJson}}).ToArray()}}},
                usage=new{prompt_tokens=12,completion_tokens=3,total_tokens=15}});
            using var bridge=new BridgeApiClient(new HttpClient(new SurrenderWire286(game,(path,body)=>{
                Assert(path=="/api/v1/empires/1/actions","Unexpected write");
                commands.Add(JsonSerializer.Deserialize<GameActionBatchRequest>(body)!);
                // A success reply would enter BridgeApiClient.ReceiptLedger (optional
                // environment-backed files). Stop synchronously at the serialized POST.
                throw new SurrenderPost286();
            }))
                {BaseAddress=new Uri("https://bridge.invalid/"),Timeout=System.Threading.Timeout.InfiniteTimeSpan});
            bridge.BindLiveMatch(new(){GameId=shown.Meta.GameId,LoadId=shown.Meta.LoadId,Turn=127,
                IsInGame=true,PluginVersion=shown.Meta.BridgeVersion,NumberOfMajorEmpires=4});
            bridge.BindPlayerTurn(127);
            string page=NegotiationMenu.Describe(shown,Primary(shown),2);
            using var client=new OpenAiStreamingClient(new SurrenderWire286(model,(path,body)=>{
                Assert(path=="/v1/chat/completions","Unexpected model endpoint");
                using var envelope=JsonDocument.Parse(body);
                Assert(envelope.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()==page &&
                    game.Requests.Count==0,"Change preceded the decision or followed a game operation");
                // The serialized model input still contains the first quote.
                Advance(current);
                if(mode=="quote")Increase(Primary(current));
                if(mode=="identity")Primary(current).OfferReference=new string('A',64);
                game.Add(current);
            }),(_,_)=>throw new InvalidOperationException("Unexpected model retry"),new TestProviderDeadline().Start);
            var session=new EmpireTurnToolSession(127,1,new(){MapDiskSyncMode="Disabled",RequireManualBattles=true},
                bridge,client,null!,null!);
            var sessionType=typeof(EmpireTurnToolSession);
            var ctx=(ToolSessionContext)sessionType.GetField("_ctx",inst)!.GetValue(session)!;
            ctx.CurrentRoundIndex=1;
            var dispatch=sessionType.GetMethod("DispatchNonTerminalToolAsync",inst)!;
            var queues=EditableQueueToolHandler.DecisionQueues.Capture(shown);
            var choice=SurrenderDecision.Capture(shown,1,127);
            var answer=client.CompleteAsync(new(){ProviderName="offline",Model="fixture",Stream=false,
                BaseUrl="https://model.invalid/v1",MaxOutputTokens=1024,MaxRetries=1},
                [new(){Role="user",Content=page}],default,palette.OpenAiTools,"auto").GetAwaiter().GetResult();
            Assert(answer.Succeeded && model.Requests.Count==1 && answer.ToolCalls.Count==calls.Length &&
                EmpireTurnToolSession.ValidateOfferedCalls(answer.ToolCalls,palette.ActiveToolNames,out _,out _)==null,
                "No complete offered model call");
            var now=ctx.RefreshViewAfterMutationAsync(shown,true,false,default,0).GetAwaiter().GetResult();
            var review=SurrenderSelection.Review(Primary(now));
            Assert(!ReferenceEquals(now,shown) && !ctx.LastRefreshFailed &&
                (review!=SurrenderSelection.Review(Primary(shown)))==(mode is "quote" or "identity") &&
                Command(now,answer.ToolCalls.Last()).Parameters["review"]==review,"Fresh preflight was not executable");
            var results=new List<ToolProcessOutcome>();
            foreach(var call in answer.ToolCalls)
            {
                var task=(Task<ToolProcessOutcome>)dispatch.Invoke(session,[call,now,queues,choice,CancellationToken.None])!;
                ToolProcessOutcome result;
                try{result=task.GetAwaiter().GetResult();}
                catch(SurrenderPost286) when(legal && ReferenceEquals(call,answer.ToolCalls[^1]))
                {
                    intercepted=true;
                    break;
                }
                choice.Observe(call,result);
                results.Add(result);now=result.UpdatedView;
            }
            const string get="GET /api/v1/empires/1/human-view?includeHexes=true&fresh=true";
            Assert(game.Replies.Count==0 && model.Replies.Count==0,"Unused scripted response");
            if(legal)
            {
                Assert(intercepted && results is [{Succeeded:true,AuditedActions:{Count:0}}] &&
                    results[0].Feedback.StartsWith("Read only.") && game.Requests.SequenceEqual(new[]{get}) &&
                    commands is [{ExpectedTurn:127,Commands:[{ActionType:"configure_surrender_terms"} command]}] &&
                    command.ActionId==calls[1].Id && command.Parameters["otherEmpireIndex"]=="2" &&
                    command.Parameters["op"]=="propose" && bool.Parse(command.Parameters["submit"]) &&
                    command.Parameters["review"]==review,"Expected one reviewed proposal and no acceptance");
                return;
            }
            if(mode=="edit")Assert(results[0] is {Succeeded:false,ErrorCode:"InvalidTerms",AuditedActions:[var failed]} &&
                failed.Res.OrderType=="PreFlightValidation","Edit must actually fail live preflight");
            Assert(results[^1] is {Succeeded:false,ErrorCode:"SurrenderReviewChanged",AuditedActions:{Count:0}} &&
                results[^1].Feedback.Contains("No order sent.") && game.Requests.SequenceEqual(new[]{get}) &&
                commands.Count==0,"A stale or dependent command escaped session dispatch");
        }
        run("R286 dispatch: price changed during model wait, zero command posts",()=>SessionProbe("quote"));
        run("R286 dispatch: a new offer at the same price blocks the diplomacy route",()=>SessionProbe("identity"));
        run("R286 dispatch: failed edit then cross-tool submission, zero command posts",()=>SessionProbe("edit"));
        run("R286 dispatch: a read and valid submission send exactly one command",()=>SessionProbe("unchanged"));
    }

    // Both inner handlers are scripted. No socket or default transport exists.
    private sealed class SurrenderPost286 : Exception { }
    private sealed class SurrenderWire286(ScriptedObservations inner,Action<string,string> onPost) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            if(request.Method==HttpMethod.Post)onPost(request.RequestUri!.AbsolutePath,await request.Content!.ReadAsStringAsync(ct));
            return await base.SendAsync(request,ct);
        }
    }
}
