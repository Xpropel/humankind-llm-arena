using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    Trial(TransitControl fixture,J[] series,J[] index,J manifest,bool heldOpening):this(fixture,series,index,manifest)
    {
        live=m.S("Status")=="Running";preparation=heldOpening;
    }

    // Exercise the production comparison, selection, immediate delivery,
    // action and report paths in memory. No files or provider requests.
    static void ResearchOrderWindowControls(Action<bool,string> check)
    {
        const int t=19,e=1;
        const string kind="move_technology",native="OrderMoveTechnologyInQueue",toolName="research_queue";
        const string department="Simulation.TechnologyQueue",g="sample-game",l="sample-load";
        string[] keys=["Amber","Birch","Cedar","Dogwood","Elm"];
        int[] initial=[0,1,2,3,4],moved=[0,3,1,2,4],final=[0,3,4,1,2];
        int[] frames=[40,44,44,47],observed=[51,53,58,60],stamps=[31,41,41,45];
        static string At(int ticks)=>DateTimeOffset.UnixEpoch.AddSeconds(ticks).ToString("O");
        int[] Sequence(int i)=>i==0?initial:i==3?final:moved;
        int Paid(int key)=>key==0?3:0;
        string Call(int i)=>"synthetic-order-"+i;
        string Id(int i)=>Call(i)+"_0";
        string Receipt(int i)=>(i+1).ToString("x32");
        int Issued(int i)=>41+2*i;
        int Round(int i)=>1+i;
        void C(bool ok,string name)=>check(ok,"ResearchOrderWindow."+name);

        Trial Build(string change)
        {
            J Player(int i){
                int stock=change=="stock" && i==3?4:2;
                int rate=change=="rate" && i==3?11:10;
                int time=change=="premature" && i==2?16:10+6*i;
                int obs=change=="same-observation" && i==2?observed[1]:observed[i];
                return QJson(new{
                    Meta=new{Turn=t,EmpireIndex=e,EmpireGuid=change=="other-empire" && i>=2?99:87,GameId=g,LoadId=l,
                        WorldWidth=12,WorldHeight=6,WorldWrap=true,BridgeVersion="0.6.20",IsAlive=true,
                        SandboxFrame=frames[i],SeatObservationSequence=obs,CapturedAtUtc=At(time)},
                    Economy=new{FixedPointScale=1000,ResearchNet=rate,ResearchNetExact=rate},
                    UnavailableSections=Array.Empty<string>(),
                    Technology=new{QueueObserved=true,QueueViewerEmpireIndex=e,QueueSource=department,
                        ResearchStockSource=department+".CurrentResourceStock",ResearchStockExact=stock,CurrentResearchStock=stock,
                        ResearchNet=rate,ResearchNetExact=rate,CompletedCount=0,
                        QueueConstraints=new[]{new{Parent=keys[0],Child=keys[1]}},
                        Queue=Sequence(i).Select((key,slot)=>new{QueueIndex=slot,DefinitionName=keys[key],EraIndex=2,
                            Cost=100,CostExact=100,InvestedScience=Paid(key),InvestedScienceExact=Paid(key),
                            ExactTurnsRemaining=change=="changed-display" && i==2?9:10}),
                        AllTechnologies=keys.Select((name,key)=>new{DefinitionName=name,EraIndex=2,State="Available",IsInQueue=true,
                            Cost=100,CostExact=100,InvestedScience=Paid(key),InvestedScienceExact=Paid(key)})}});
            }
            var pages=Enumerable.Range(0,4).Select(Player).ToArray();
            var hashes=pages.Select(x=>Digest(x.GetRawText())).ToArray();
            J Sample(int i){
                int rev=i==2?1:0;
                int start=7+6*i;
                if(i==1 && change=="first-overlap")start=10;
                if(i==2 && change=="touching")start=16;
                if(i==2 && change=="late")start=23;
                if(i==2 && change=="straddling")start=22;
                if(i==3 && change=="second-overlap")start=22;
                int[] projected=i<=1?initial:Sequence(i);
                if(i==0 && change=="prior-skew" || i==1 && change=="third-order")projected=final;
                if(i==1 && change=="already-aligned")projected=moved;
                if(i==2 && change=="still-old" || i==3 && change=="last-old")projected=initial;
                if(i==1 && change=="short")projected=initial[..^1];
                if(i==1 && change=="duplicate")projected=[0,1,2,3,3];
                int Index(int n)=>20+n+(i>=2 && change=="reindexed"?100:0);
                int updated=stamps[i];
                if(i==1 && change=="no-first-stamp" || i==3 && change=="no-next-stamp")updated=stamps[i-1];
                if(i==2 && change=="later-stamp")updated++;
                int book=change=="new-book-stamp" && i>=2?32:31;
                return QJson(new{Turn=t,Frame=frames[i],Revision=rev,BeganUtc=At(start),Utc=At(start+1),
                    Version=1,Game=g,Load=change=="other-load" && i==2?"foreign-load":l,One=1000,Tiles=72,
                    Process=change=="new-process" && i>=2?13:12,Token=change=="new-token" && i>=2?"other":"sample",
                    DetailSchema=3,ScienceOfferReadback=1,TechnologyReadback=1,
                    // Keep revisions distinct even in the negative cases where the entire queue is unchanged.
                    Seats=new[]{new{Seat=e,IsAlive=true,Visible=11+i,Research=projected.Select(key=>new{Definition=keys[key],EraIndex=2,
                            Cost=100000,Invested=change=="different-value" && i==1 && key==1?1000:1000*Paid(key)}),
                        Simulation=new{Seat=e,Frame=frames[i]+1,TechnologyReadback=1,
                            Science=new{Updated=updated,Stock=pages[i].At("Technology.ResearchStockExact").GetInt32()*1000,
                                Rate=pages[i].At("Technology.ResearchNetExact").GetInt32()*1000,
                                Rows=Sequence(i).Select(key=>new{Index=Index(key),Definition=keys[key],EraIndex=2,
                                    Cost=100000,Invested=1000*Paid(key)})},
                            TechnologyBook=new{Updated=book,Viewer=change=="wrong-catalog-seat" && i==2?0:e,Completed=0,
                                Rows=keys.Select((name,key)=>new{Index=Index(key),Definition=name,EraIndex=2,State="Available",
                                    Queued=true,Cost=100000,Invested=1000*Paid(key)})}}}}});
            }
            var nativeRows=Enumerable.Range(0,4).Select(Sample).ToArray();
            J Stage(int i)=>QJson(new{Turn=t,Seat=e,Seq=17+2*i,TimestampUtc=At(10+6*i),Stage=i%2==0?"pre_action":"post_accept",
                Disposition=i%2==0?"pre_action":"confirmed",ActionId=Id(i/2),BatchId=Id(i/2),ItemIndex=1,BatchTotal=1,
                ToolName=toolName,ActionType=kind,NativeOrder=native,SandboxFrame=frames[i],Sha256=hashes[i]});
            var stages=Enumerable.Range(0,4).Select(Stage).ToArray();
            if(change=="echoed-clocks"){
                for(int i=0;i<4;i++)stages[i]=QEdit(stages[i],n=>{
                    n["SeatObservationSequence"]=observed[i];n["CapturedAtUtc"]=At(10+6*i);
                    n["Round"]=Round(i/2);n["SubPhaseIndex"]=1;n["PhaseKind"]="Interactive";
                });
            }
            if(change=="half-echo")stages[0]=QEdit(stages[0],n=>n["SeatObservationSequence"]=observed[0]);
            if(change=="other-echo")stages[2]=QEdit(stages[2],n=>{
                n["SeatObservationSequence"]=observed[1];n["CapturedAtUtc"]=At(16);
            });
            if(change=="began-as-capture")stages[1]=QEdit(stages[1],n=>{
                n["SeatObservationSequence"]=observed[1];n["CapturedAtUtc"]=At(13);
            });
            if(change=="rewind-write")stages[0]=QEdit(stages[0],n=>n["TimestampUtc"]=At(9));
            if(change=="reverse-writes")stages[0]=QEdit(stages[0],n=>n["TimestampUtc"]=At(17));
            if(change=="after-order")stages[3]=QEdit(stages[3],n=>n["TimestampUtc"]=At(30));
            if(change=="wrong-index-phase")stages[2]=QEdit(stages[2],n=>n["PhaseKind"]="WakeUp");
            if(change=="wrong-index-round")stages[3]=QEdit(stages[3],n=>n["Round"]=1);
            if(change=="wrong-index-subphase")stages[0]=QEdit(stages[0],n=>n["SubPhaseIndex"]=2);
            if(change=="delayed-write")stages[0]=QEdit(stages[0],n=>n["TimestampUtc"]=At(11));
            J[] cmd=new J[2],toolsHere=new J[2];
            ActionWitness[] edits=new ActionWitness[2];
            for(int j=0;j<2;j++){
                int i=2*j;
                int from=j+3,to=j+1;
                var args=QJson(new{op="move",from,to});
                string token=OrderedState(pages[change=="old-selection" && j==1?0:i],t,e,"")!.Binding;
                var parameters=QJson(new{fromIndex=from.ToString(),toIndex=to.ToString(),expectedQueue=token});
                string item=keys[Sequence(i)[from]];
                int ending=frames[i+1];
                string line=$"Confirmed move_technology in frame {ending}. Observations=1. Requested {item} [{from}] to [{to}]. "+
                    $"Observed at F{frames[i]} [{from}] and F{ending} [{to}].";
                int rate=pages[i+1].At("Technology.ResearchNetExact").GetInt32();
                string body="SUCCESS Queue edits confirmed. Attempted 1/1. Matched replies 1.\n"+line+
                    $"\n- **Live Research Queue (5 tech(s), @{rate}@ Sci/turn | Science department)**:\n"+
                    string.Join("\n",Sequence(i+1).Select((key,k)=>$"  - @[{k}]@ Item (@{keys[key]}@) (@{Paid(key)}/100@ Sci, ETA unavailable)"));
                body=body.Replace('@',(char)96);
                string receipt=Receipt(change=="reused-receipt"?0:j);
                cmd[j]=QJson(new{Turn=t,EmpireIndex=e,Round=Round(j),SubPhaseIndex=1,ActionId=Id(j),ToolCallId=Call(j),
                    SubPhase=change=="wrong-order-subphase" && j==1?1:Round(j),
                    PhaseKind=change=="wrong-order-phase" && j==0?"WakeUp":"Interactive",
                    TimestampUtc=At(change=="late-order" && j==0?19:17+12*j),
                    ReceiptId=receipt,Parameters=parameters,ActionType=kind,OrderType=native,Outcome="Applied",
                    Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                    FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
                J primary=QEdit(cmd[j],n=>{n["OutcomeKind"]=1;n["VerificationMessage"]=line;});
                var side=new{UnavailableSections=Array.Empty<string>(),Selections=new[]{
                    new{ActionId=Id(j),QueueViewerEmpireIndex=e,QueueSource=department,QueueObserved=true}}};
                var before=pages[i].P("Meta");var after=pages[i+1].P("Meta");
                toolsHere[j]=QJson(new{Turn=t,EmpireIndex=e,Round=Round(j),ProviderCallSequence=Issued(j),
                    TimestampUtc=At(change=="late-tool" && j==1?31:18+12*j),
                    ToolName=toolName,ToolCallId=Call(j),ReceiptId=receipt,OrderRows=1,VerifiedActions=1,
                    ArgumentsJson=args.GetRawText(),Succeeded=true,PendingVerification=false,
                    Delivery=new{Schema=1,InputFrame=frames[i],ReturnedFrame=ending,InputObservation=before.I("SeatObservationSequence"),
                        ReturnedObservation=after.I("SeatObservationSequence"),InputCapturedAtUtc=before.S("CapturedAtUtc"),
                        ReturnedCapturedAtUtc=after.S("CapturedAtUtc"),BodyChars=body.Length,
                        BodySha256=change=="wrong-body" && j==1?Digest("other"):Digest(body)},
                    Observation=new{GameId=g,LoadId=l,Turn=t,EmpireIndex=e,InputFrame=frames[i],ReturnedFrame=ending,
                        ActionIds=new[]{Id(j)},Input=side,Returned=side}});
                edits[j]=new ActionWitness(t,e,1,Round(j),ending,kind,native,parameters,args,pages[i],pages[i+1],body,null){Primary=primary};
            }
            var finalTool=QJson(new{Turn=t,EmpireIndex=e,Round=Round(2),ProviderCallSequence=Issued(2),
                TimestampUtc=At(35),ToolName="view_panel",ToolCallId=Call(2),ArgumentsJson=QJson(new{tab="research"}).GetRawText(),
                Delivery=new{Schema=1,InputFrame=47,ReturnedFrame=47,InputObservation=61,ReturnedObservation=61,
                    InputCapturedAtUtc=At(34),ReturnedCapturedAtUtc=At(34)}});
            J[] batch=[..toolsHere,finalTool];
            J RequestEnvelope(int i){
                var messages=new List<J>{QJson(new{role="system",content="Sample"}),QJson(new{role="user",content="Test queue"})};
                for(int j=0;j<i;j++){
                    messages.Add(QJson(new{role="assistant",content=(string?)null,tool_calls=new[]{
                        new{index=0,id=Call(j),type="function",function=new{name=toolName,arguments=toolsHere[j].S("ArgumentsJson")}}}}));
                    messages.Add(QJson(new{role="tool",tool_call_id=Call(j),content=edits[j].Body}));
                }
                return QJson(new{model=RelayModel,stream=false,messages});
            }
            var docs=Enumerable.Range(0,3).Select(RequestEnvelope).ToArray();
            J Provider(int j){
                string raw=docs[j].GetRawText();var tool=batch[j];
                var call=QJson(new{Turn=t,EmpireIndex=e,CallSequence=Issued(j),CallIndexWithinTurn=Round(j),Round=Round(j),
                    SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",TimestampUtc=At(9+12*j),
                    RequestedModel=RelayModel,ServedModel=RelayModel,Attempts=1,TotalElapsedMs=j==0?500m:2999.99m,
                    PromptTokens=11,CompletionTokens=12,FinishReason="tool_calls",Succeeded=true,ParseSucceeded=true,
                    HttpStatusCode=200,WireMatches=true,StreamRequested=false,SseChunkCount=0,OutputCapExceeded=false,
                    RequestSha256=Digest(raw),BudgetCheck=new{Enforced=true,CandidateUtf8Bytes=System.Text.Encoding.UTF8.GetByteCount(raw)},
                    ReturnedToolDigests=new[]{ToolDigest(Call(j),tool.S("ToolName"),tool.S("ArgumentsJson"))}});
                if(j==0 && change!="first-marked")return call;
                return QEdit(call,n=>n["DecisionView"]=new System.Text.Json.Nodes.JsonObject{
                    ["Schema"]=1,["Turn"]=t,["Seat"]=e,["Frame"]=j==0?39:frames[2*j-1],
                    ["SeatObservation"]=j==0?49:observed[2*j-1],["CapturedAtUtc"]=At(j==0?5:4+12*j)});
            }
            var callsHere=Enumerable.Range(0,3).Select(Provider).ToList();
            if(change=="null-source")callsHere[0]=QEdit(callsHere[0],n=>n["DecisionView"]=null);
            if(change=="alias-source")callsHere[0]=QEdit(callsHere[0],n=>n["Decision_View"]=null);
            if(change=="wrong-sender-phase")callsHere[0]=QEdit(callsHere[0],n=>n["SubPhase"]=2);
            if(change=="wrong-clock")callsHere[2]=QEdit(callsHere[2],n=>n["CallIndexWithinTurn"]=7);
            if(change=="wrong-provider-turn")callsHere[2]=QEdit(callsHere[2],n=>n["Turn"]=t+1);
            if(change=="unknown-receiver")callsHere[2]=QEdit(callsHere[2],n=>n.AsObject().Remove("DecisionView"));
            if(change=="unknown-middle")callsHere[1]=QEdit(callsHere[1],n=>n.AsObject().Remove("DecisionView"));
            if(change=="wrong-actor")callsHere[1]=QEdit(callsHere[1],n=>n["DecisionView"]!["Seat"]=2);
            if(change=="other-same-frame")callsHere[1]=QEdit(callsHere[1],n=>{
                n["DecisionView"]!["SeatObservation"]=observed[2];n["DecisionView"]!["CapturedAtUtc"]=At(22);
            });
            if(change=="missing-elapsed")callsHere[0]=QEdit(callsHere[0],n=>n.AsObject().Remove("TotalElapsedMs"));
            if(change=="rounded-overlap")callsHere[1]=QEdit(callsHere[1],n=>n["TotalElapsedMs"]=3000);
            if(change=="excess-precision")callsHere[1]=QEdit(callsHere[1],n=>n["TotalElapsedMs"]=2999.994m);
            if(change=="late-completion")callsHere[0]=QEdit(callsHere[0],n=>n["TimestampUtc"]=At(19));
            if(change=="time-reversal")callsHere[2]=QEdit(callsHere[2],n=>n["TimestampUtc"]=At(20));
            if(change=="wrong-digest")callsHere[2]=QEdit(callsHere[2],n=>n["ReturnedToolDigests"]![0]=Digest("different"));
            if(change=="request-reuse")callsHere[2]=QEdit(callsHere[2],n=>n["RequestSha256"]=callsHere[1].S("RequestSha256"));
            var ledger=cmd.ToList();var index=stages.ToList();
            if(change is "other-seat" or "intervening-order")
                ledger.Insert(1,QJson(new{Turn=t,EmpireIndex=change=="other-seat"?0:e,ActionId="distinct"}));
            if(change is "other-seat" or "intervening-view")
                index.Insert(2,QJson(new{Turn=t,Seat=change=="other-seat"?0:e,Seq=20,ActionId="distinct"}));
            if(change is "other-seat" or "intervening-call")
                callsHere.Insert(1,QJson(new{Turn=t,EmpireIndex=change=="other-seat"?0:e,CallSequence=42}));
            if(change.StartsWith("duplicate-seq-",StringComparison.Ordinal))
                index.Add(QJson(new{Turn=t+1,Seat=0,Seq=stages[change[^1]-'0'].I("Seq"),ActionId="different"}));
            var manifest=QJson(new{GameId=g,LastLoadId=l,Status=change=="running"?"Running":"Paused",
                RedactedConfig=new{PlayerRoundsPerTurn=65}});
            var tr=new Trial(new TransitControl(ledger.ToArray(),batch),callsHere.ToArray(),index.ToArray(),manifest,change=="held");
            tr.referenceToken="sample";
            for(int j=0;j<3;j++){
                var call=callsHere.Single(x=>x.I("CallSequence")==Issued(j));
                if(change!="no-provider" || j!=2)tr.transitProviders.Add(Issued(j));
                tr.mixedChecks.Add(new(Issued(j),e,"RemoteHttp",true,true,true,true,change!="no-passage-"+j));
                if(change!="no-wire-"+j)tr.NoteWireSize(call,docs[j]);
            }
            if(change=="first-marked"){
                var opening=QEdit(pages[0],n=>{
                    n["Meta"]!["SandboxFrame"]=39;n["Meta"]!["SeatObservationSequence"]=49;n["Meta"]!["CapturedAtUtc"]=At(5);
                });
                string seal=Digest(opening.GetRawText());
                tr.openings[(t,e)]=39;tr.signOpeningHashes[(t,e)]=seal;
                tr.RememberDecisionView(opening,seal,true,t,e,39);
            }
            foreach(var sample in nativeRows)
                if(!tr.RegisterSample(sample))throw new InvalidOperationException("Invalid synthetic revision sequence.");
            for(int i=0;i<4;i++){
                int f=frames[i],start=tr.checks.Count;
                var row=nativeRows[i];var player=pages[i];string digest=hashes[i];
                var actor=row.List("Seats").Single();
                tr.RememberDecisionView(player,digest,false,t,e,f);
                if(change=="conflicting-image" && i==0)tr.RememberDecisionView(player,Digest("other"),false,t,e,f);
                tr.RegisterDirect(row,actor.P("Simulation"),player.P("Meta"),digest,t,e,f,1000,"AsOf");
                tr.projectionByView[digest]=actor;
                tr.CompareDetails(player,actor,t,e,f,1000,i!=2);
                tr.RecordDiscrepancies(row,actor,player,"AsOf",digest,start);
                var mark=new Observation(t,e,f,"AsOf",true,i==1?3:0,0,i==1?9:0,0);
                tr.observationProof[digest]=mark;
                tr.queueSampleRanges[mark]=(start,tr.checks.Count);
            }
            for(int j=0;j<2;j++){
                var w=edits[j];var tool=toolsHere[j];var order=cmd[j];var pre=stages[j*2];var post=stages[j*2+1];
                int start=tr.checks.Count;
                foreach(string stage in new[]{"OrderReceipt","OrderReceipt","ExecutionPair","ActionFrames"})
                    tr.CheckValue(stage,t,e,w.Round,w.Frame,kind,"bound","bound");
                tr.RememberAttempt(order,tool,1,0,1,w.Body,null);
                tr.InspectQueueRevision(w,pre,post,0,1);
                var facts=tr.checks.Skip(start).ToArray();
                var proof=tr.DirectResultCore(w,pre,post,facts);
                var child=ScienceChildStep(null,w,order,tool,pre,post,0,1);
                if(change!="no-receiver" || j==0)tr.researchReceivers[tool]=new(Issued(j),Issued(j+1),
                    Round(j+1),1,true,Digest(Call(j)),Digest(tool.S("ReceiptId")));
                tr.NoteQueueRecipient(w,tool,proof,1,facts,child);
                tr.ObserveResearchAction(w,tool,proof,facts);
                tr.RecordOutcome(order,tool,0,start,null,w.Body,proof);
            }
            if(change=="lost-reading")tr.queueReadings.Clear();
            if(change=="no-observation")tr.scienceObservations.Clear();
            if(change=="duplicate-child" && tr.researchEdits.Count>0)tr.researchEdits.Add(tr.researchEdits[0]);
            if(change=="ambiguous")tr.ambiguousQueueKeys.Add((t,e,observed[2]));
            if(change=="lost-attempt")tr.attemptLinks.Remove(cmd[0]);
            if(change=="detached")tr.directTargets.Clear();
            if(change=="forged-match"){
                int i=tr.checks.FindIndex(x=>x.Status=="DifferentQueueItem");
                if(i>=0)tr.checks[i]=tr.checks[i] with{Status="Match"};
            }
            if(change=="misbound"){
                int i=tr.discrepancies.FindIndex(x=>x.Stage=="NativeQueue");
                if(i>=0)tr.discrepancies[i]=tr.discrepancies[i] with{Revision=1};
            }
            return tr;
        }
        var correct=Build("");
        var oldChecks=correct.checks.ToArray();
        string oldTargets=QJson(correct.TargetEvidence()).GetRawText();
        string oldComparison=QJson(correct.QueueCrosscheckReport()).GetRawText();
        var report=QJson(correct.ResearchOrderWindows());
        C(report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 && report.I("HistoricalChanges")==0 &&
            report.I("Windows")==1 && report.List("Rows").ToArray() is [var found] && found.I("Items")==5 &&
            found.List("DefinitionMismatchSlots").Select(x=>x.GetInt32()).SequenceEqual([1,2,3]),"one-window");
        var first=report.List("Rows").FirstOrDefault();
        C(first.At("First.Post").I("Revision")==0 && first.At("Next.Pre").I("Revision")==1 &&
            first.At("First.Post").I("Observation")==53 && first.At("Next.Pre").I("Observation")==58 &&
            first.At("First.Post").I("Frame")==first.At("Next.Pre").I("Frame") &&
            first.P("AfterFirstCaptureTicks").D()==3*TimeSpan.TicksPerSecond,"two-as-of-clocks");
        C(first.P("First").I("Received")==Issued(1) && first.P("Next").I("Issued")==Issued(1) &&
            first.P("Next").I("Received")==Issued(2) && first.P("First").I("From")==3 && first.P("Next").I("To")==2,
            "same-seat-chain");
        C(oldChecks.Count(x=>x.Stage=="NativeQueue" && x.Status=="Mismatch")==3 &&
            oldChecks.Count(x=>x.Stage=="NativeQueue" && x.Status=="DifferentQueueItem")==9 &&
            correct.outcomes.Count==2 && !correct.AlignedReceipt(correct.outcomes[0]) && correct.AlignedReceipt(correct.outcomes[1]) &&
            correct.checks.SequenceEqual(oldChecks) && QJson(correct.TargetEvidence()).GetRawText()==oldTargets &&
            QJson(correct.QueueCrosscheckReport()).GetRawText()==oldComparison &&
            QJson(correct.ResearchOrderWindows()).GetRawText()==report.GetRawText(),"no-score-or-raw-change");
        C(!report.GetRawText().Contains(keys[1],StringComparison.Ordinal) && !report.GetRawText().Contains(Call(0),StringComparison.Ordinal) &&
            !report.GetRawText().Contains(Receipt(0),StringComparison.Ordinal),"aggregate-only");
        C(QJson(Build("other-seat").ResearchOrderWindows()).I("Windows")==1,"other-seat-can-interleave");
        C(first.S("FirstDecision")=="Unmarked" && first.P("DecisionFrame").ValueKind==System.Text.Json.JsonValueKind.Null &&
            first.P("DecisionObservation").ValueKind==System.Text.Json.JsonValueKind.Null &&
            first.S("BothReceiverDecisions")=="SameReturnedActionRead","unknown-first-stays-unknown");
        var known=QJson(Build("first-marked").ResearchOrderWindows()).List("Rows").FirstOrDefault();
        C(known.S("FirstDecision")=="SameRead" && known.I("DecisionFrame")==39 &&
            known.I("DecisionObservation")==49,"first-opening-distinct-from-tool-input");
        foreach(string name in new[]{"echoed-clocks","delayed-write"})
            C(QJson(Build(name).ResearchOrderWindows()).I("Windows")==1,name);
        foreach(string name in new[]{"old-selection","prior-skew","third-order","already-aligned","still-old","last-old",
            "short","duplicate","different-value","first-overlap","touching","late","straddling","second-overlap",
            "same-observation","premature","changed-display","no-first-stamp","later-stamp","no-next-stamp","new-book-stamp",
            "reindexed","wrong-catalog-seat","other-empire","other-load","new-token","new-process","stock","rate",
            "reused-receipt","wrong-body","intervening-call","intervening-view","intervening-order","no-provider",
            "no-receiver","lost-reading","no-observation","duplicate-child","ambiguous","lost-attempt","detached",
            "forged-match","misbound","running","held","half-echo","other-echo","began-as-capture","rewind-write",
            "reverse-writes","after-order","wrong-index-phase","wrong-index-round","wrong-index-subphase",
            "wrong-order-phase","wrong-order-subphase","late-order","late-tool","null-source","alias-source",
            "wrong-sender-phase","wrong-clock","wrong-provider-turn","unknown-receiver","unknown-middle","wrong-actor",
            "other-same-frame","missing-elapsed","rounded-overlap","excess-precision","late-completion","time-reversal",
            "wrong-digest","request-reuse","conflicting-image","duplicate-seq-0","duplicate-seq-1","duplicate-seq-2",
            "duplicate-seq-3","no-passage-0","no-passage-1","no-passage-2","no-wire-0","no-wire-1","no-wire-2"})
            C(QJson(Build(name).ResearchOrderWindows()).I("Windows")==0,name);
    }
}
