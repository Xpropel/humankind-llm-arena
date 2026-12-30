using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic clock/ID contract and in-memory report. Never opens an archive.
    static void ScienceChildControls(Action<bool,string> check)
    {
        void Case(bool ok,string key)=>check(ok,"scienceChild."+key);
        J Json(object data)=>JsonSerializer.SerializeToElement(data);
        J Edit(J data,Action<JsonNode> change){
            var root=JsonNode.Parse(data.GetRawText())!;change(root);return Parse(root.ToJsonString());
        }
        const string id="call_0",receipt="0000000000000000000000000000000a";
        const string department="Simulation.TechnologyQueue";
        string Clock(int frame)=>DateTimeOffset.UnixEpoch.AddSeconds(frame).ToString("O");
        J View(int frame,string[] names)=>Json(new{
            Meta=new{GameId="G",LoadId="L",Turn=51,EmpireIndex=1,SandboxFrame=frame,SeatObservationSequence=frame+10,
                CapturedAtUtc=Clock(frame),WorldWidth=8,WorldHeight=8},UnavailableSections=Array.Empty<string>(),
            Technology=new{QueueObserved=true,QueueViewerEmpireIndex=1,QueueSource=department,ResearchNetExact=10,
                Queue=names.Select((k,n)=>new{DefinitionName=k,QueueIndex=n,CostExact=100,InvestedScienceExact=0,EraIndex=1}),
                QueueConstraints=Array.Empty<object>(),AllTechnologies=names.Select(k=>new{DefinitionName=k,IsInQueue=true,State="Queued"})}});
        J Build(string op,int count){
            bool move=op=="move";
            string kind=move?"move_technology":"enqueue_technology",order=move?"OrderMoveTechnologyInQueue":"OrderEnqueueTechnology";
            var adds=new[]{"Gamma","Delta"};
            J args=move?Json(new{op,from=1,to=0}):count==1?Json(new{op,tech=adds[0]}):Json(new{op,techs=adds});
            string Child(int n)=>id+"_"+n.ToString(CultureInfo.InvariantCulture);
            int begin=27,end=begin+3*count;
            string[] Names(int n)=>n==0?["Alpha","Beta"]:move?["Beta","Alpha"]:
                op=="top"?["Gamma","Alpha","Beta"]:["Alpha","Beta",..adds.Take(n)];
            J At(int n)=>View(begin+3*n,Names(n));
            object Index(int n,bool post){
                int i=n+(post?1:0);
                return new{Turn=51,Seat=1,ToolName="research_queue",SandboxFrame=begin+3*i,ActionId=Child(n),
                    NativeOrder=order,ActionType=kind,Stage=post?"post_accept":"pre_action",
                    Disposition=post?"confirmed":"pre_action",ItemIndex=n+1,BatchTotal=count,BatchId=Child(0),
                    Seq=2*n+(post?2:1),Sha256=Digest(At(i).GetRawText())};
            }
            var steps=Enumerable.Range(0,count).Select(n=>{
                J parameters=move?Json(new{fromIndex="1",toIndex="0",expectedQueue="R|1:G|1:L|1|51|2|5:Alpha|4:Beta|"}):
                    Json(new{technologyName=adds[n],atTop=op=="top"?"true":"false"});
                var row=Json(new{Turn=51,EmpireIndex=1,Round=7,SubPhaseIndex=1,ActionId=Child(n),ToolCallId=id,ReceiptId=receipt,
                    Parameters=parameters,ActionType=kind,OrderType=order,Outcome="Applied",Succeeded=true,
                    IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                    FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
                J primary=Edit(row,j=>j["OutcomeKind"]=1);
                return new{Before=At(n),After=At(n+1),Pre=Index(n,false),Post=Index(n,true),Order=row,Primary=primary};
            }).ToArray();
            var ids=Enumerable.Range(0,count).Select(Child).ToArray();
            var side=new{UnavailableSections=Array.Empty<string>(),Selections=ids.Select(x=>
                new{ActionId=x,QueueSource=department,QueueViewerEmpireIndex=1,QueueObserved=true})};
            string body="- **Live Research Queue ("+Names(count).Length+" tech(s), @10@ Sci/turn | Science department)**:\n"+
                string.Join("\n",Names(count).Select((k,i)=>"  - @["+i+"]@ Sample (@"+k+"@) (@0/100@ Sci, ETA unavailable)"));
            body=body.Replace('@',(char)96);
            var tool=new{ToolName="research_queue",ToolCallId=id,ReceiptId=receipt,ProviderCallSequence=13,
                Turn=51,Round=7,EmpireIndex=1,ArgumentsJson=args.GetRawText(),OrderRows=count,VerifiedActions=count,
                Succeeded=true,PendingVerification=false,
                Delivery=new{Schema=1,InputFrame=begin,ReturnedFrame=end,InputObservation=begin+10,ReturnedObservation=end+10,
                    InputCapturedAtUtc=Clock(begin),ReturnedCapturedAtUtc=Clock(end),BodySha256=Digest(body),BodyChars=body.Length},
                Observation=new{Turn=51,EmpireIndex=1,GameId="G",LoadId="L",InputFrame=begin,ReturnedFrame=end,
                    ActionIds=ids,Input=side,Returned=side}};
            return Json(new{Tool=tool,Steps=steps,Body=body,Args=args});
        }
        ActionWitness Witness(J block,J step){
            var row=step.P("Order");
            return new ActionWitness(51,1,1,7,step.At("After.Meta").I("SandboxFrame"),row.S("ActionType"),
                row.S("OrderType"),row.P("Parameters"),block.P("Args"),step.P("Before"),step.P("After"),block.S("Body"),null)
                {Primary=step.P("Primary")};
        }
        ScienceChild? Chain(J data){
            var tool=data.P("Tool");var steps=data.List("Steps").ToArray();
            ScienceChild? child=null;
            for(int i=0;i<steps.Length;i++){
                var s=steps[i];
                child=ScienceChildStep(child,Witness(data,s),s.P("Order"),tool,s.P("Pre"),s.P("Post"),i,steps.Length);
            }
            return child;
        }
        var moved=Build("move",1);var batch=Build("add",2);var one=Build("add",1);var top=Build("top",1);
        Case(Chain(moved) is {Slot:0,Id:"call_0_0"},"move");
        Case(Chain(one)!=null && Chain(top)!=null,"oneAddOrTop");
        Case(Chain(batch) is {Slot:1,Id:"call_0_1"},"twoAdds");
        void Bad(J source,string name,Action<JsonNode> change)=>Case(Chain(Edit(source,change))==null,name);
        Bad(moved,"bare",j=>j["Tool"]!["Observation"]!["ActionIds"]![0]=id);
        Bad(moved,"wrongCase",j=>j["Tool"]!["Observation"]!["ActionIds"]![0]="Call_0_0");
        Bad(moved,"wrongKind",j=>j["Tool"]!["ToolName"]="move_army");
        Bad(moved,"wrongSeat",j=>j["Tool"]!["EmpireIndex"]=0);
        Bad(moved,"wrongRound",j=>j["Tool"]!["Round"]=6);
        Bad(moved,"foreignPhase",j=>j["Steps"]![0]!["Order"]!["SubPhaseIndex"]=2);
        Bad(moved,"otherReceipt",j=>j["Steps"]![0]!["Order"]!["ReceiptId"]="other");
        Bad(moved,"staleFrame",j=>j["Tool"]!["Delivery"]!["InputFrame"]=26);
        Bad(moved,"badObservation",j=>j["Tool"]!["Delivery"]!["ReturnedObservation"]=39);
        Bad(moved,"badUtc",j=>j["Tool"]!["Delivery"]!["ReturnedCapturedAtUtc"]=Clock(31));
        Bad(moved,"wrongIndex",j=>j["Steps"]![0]!["Order"]!["Parameters"]!["toIndex"]="2");
        Bad(moved,"otherLoad",j=>j["Steps"]![0]!["Before"]!["Meta"]!["LoadId"]="Y");
        Bad(moved,"foreignChoice",j=>j["Tool"]!["Observation"]!["Input"]!["Selections"]![0]!["QueueViewerEmpireIndex"]=2);
        Bad(moved,"oldProjection",j=>j["Tool"]!["Observation"]!["Returned"]!["Selections"]![0]!["QueueSource"]="AI");
        Bad(moved,"missingSection",j=>j["Steps"]![0]!["After"]!["UnavailableSections"]!.AsArray().Add("Technology"));
        Bad(moved,"pending",j=>j["Tool"]!["PendingVerification"]=true);
        Bad(batch,"missingOrder",j=>j["Steps"]!.AsArray().RemoveAt(0));
        Bad(batch,"missingId",j=>j["Tool"]!["Observation"]!["ActionIds"]!.AsArray().RemoveAt(0));
        Bad(batch,"missingChoice",j=>j["Tool"]!["Observation"]!["Returned"]!["Selections"]!.AsArray().RemoveAt(0));
        Bad(batch,"wrongInput",j=>j["Tool"]!["Observation"]!["Input"]!["Selections"]![0]!["ActionId"]="call_0_1");
        Bad(batch,"badChild",j=>j["Tool"]!["Observation"]!["ActionIds"]![0]="another_0");
        Bad(batch,"duplicate",j=>j["Tool"]!["Observation"]!["ActionIds"]![1]="call_0_0");
        Bad(batch,"nonString",j=>j["Tool"]!["Observation"]!["ActionIds"]![0]=0);
        Bad(batch,"failedFirst",j=>j["Steps"]![0]!["Primary"]!["Succeeded"]=false);
        Bad(batch,"otherTechnology",j=>j["Steps"]![0]!["Order"]!["Parameters"]!["technologyName"]="Delta");
        Bad(batch,"changedHash",j=>j["Steps"]![1]!["Pre"]!["Sha256"]=Digest("different"));
        Bad(batch,"changedMiddleClock",j=>j["Steps"]![1]!["Before"]!["Meta"]!["CapturedAtUtc"]=Clock(31));
        Bad(batch,"rewind",j=>j["Steps"]![1]!["Pre"]!["Seq"]=2);
        Bad(batch,"otherBatch",j=>j["Steps"]![1]!["Pre"]!["BatchId"]="other_0");
        Bad(batch,"incomplete",j=>j["Steps"]![0]!["Post"]!["BatchTotal"]=1);
        Bad(batch,"partial",j=>j["Steps"]![0]!["Post"]!["Disposition"]="submitted_unverified");

        // Enter the real NoteQueueRecipient and serialization branches using
        // synthetic already-scoped native and receiver facts. No scoring mutation.
        bool Heard(J block,string expected,bool immediate=true,bool shifted=false,bool broken=false,bool constrained=false){
            J tool=block.P("Tool");var steps=block.List("Steps").ToArray();var last=steps[^1];
            var w=Witness(block,last);bool move=w.Kind=="move_technology";
            int count=steps.Length,n=w.After.P("Technology").List("Queue").Count();
            var trial=new Trial(new TransitControl([],[]));
            var entry=Chain(block);
            string pre=last.At("Pre.Sha256").Value(),post=last.At("Post.Sha256").Value();
            SimulationWitness Native(int frame){
                J data=Json(new{Seat=1,Frame=frame+1});
                return new(51,1,frame,8,8,1000,data,Digest(data.GetRawText()));
            }
            var a=Native(w.Before.P("Meta").I("SandboxFrame"));var b=Native(w.Frame);
            trial.directByView[pre]=a;trial.directByView[post]=b;
            var proof=new TargetAssessment(constrained?"Constrained":"Match",move?"ExactResearchPosition":"ResearchEnqueued",
                shifted?Digest("other"):pre,post,a.NativeSha256,b.NativeSha256);
            trial.transitProviders.Add(13);trial.transitProviders.Add(15);
            trial.researchReceivers[tool]=new(13,15,8,1,immediate,Digest(id),Digest(receipt));
            trial.queueCrosschecks.Add(new(51,1,w.Frame,0,w.Frame+10,1,post,b.NativeSha256,
                move?"OrderOnly":"ProjectedPrefix",move?n:n-1,n,move?0:n-1,move?2:0,0m,0m,100m,21,20,null));
            if(!move)trial.scienceReceipts.Add(new(51,1,7,w.Frame,count,n,department,"Match",post,
                Digest(w.Body),b.NativeSha256,n-1,0m,n,0m,10m,n,0m));
            var facts=new[]{"SelectedChange","OrderConfirmation","RemainingSlots"}.Select(k=>
                new Check("FeedbackFacts",51,1,7,w.Frame,w.Kind+"."+k,broken?"Mismatch":"Match","yes","yes")).ToArray();
            trial.NoteQueueRecipient(w,tool,proof,count,facts,entry);
            var report=Json(trial.QueueCrosscheckReport());
            return trial.checks.Count==0 && report.B("DiagnosticOnly") && report.I("Receipts")==1 &&
                report.List("Rows").ToArray() is [var row] && row.At("SameViewReceipt.Channel").Value()==expected;
        }
        const string orderChannel="ReorderedQueue",insertChannel="FinalEnqueueQueue";
        Case(Heard(moved,orderChannel),"visibleReorder");
        Case(Heard(one,insertChannel) && Heard(top,insertChannel) && Heard(batch,insertChannel),"visibleTail");
        Case(!Heard(moved,orderChannel,immediate:false),"notImmediate");
        Case(!Heard(moved,orderChannel,shifted:true),"otherView");
        Case(!Heard(moved,orderChannel,broken:true),"badFeedback");
        Case(!Heard(moved,orderChannel,constrained:true),"constraintNotActual");
        Case(!Heard(Edit(moved,j=>j["Tool"]!["Delivery"]!["BodySha256"]=Digest("other")),orderChannel),"badSignature");
        Case(!Heard(Edit(batch,j=>j["Tool"]!["Observation"]!["ActionIds"]![0]="wrong_0"),insertChannel),"brokenBatch");
        var first=moved.List("Steps").Single();var w0=Witness(moved,first);
        J t=moved.P("Tool");
        var match=new TargetAssessment("Match","ExactResearchPosition",first.At("Pre.Sha256").Value(),first.At("Post.Sha256").Value());
        var child=Chain(moved);
        Case(!QueueRecipientId(w0,t,match,1,null) && !QueueRecipientId(w0,t,match,2,child) &&
            !QueueRecipientId(w0,t,match with{Post=Digest("unrelated")},1,child) &&
            !QueueRecipientId(w0,Edit(t,j=>j["ToolCallId"]="another"),match,1,child),"noRebinding");
        var army=w0 with{Kind="move_army",Primary=Json(new{ActionId=id})};
        var armyTool=Json(new{ToolCallId=id,ToolName="move_army"});
        Case(QueueRecipientId(army,armyTool,match,1,null) &&
            !QueueRecipientId(army with{Primary=w0.Primary},armyTool,match,1,child) &&
            !QueueRecipientId(army,armyTool,match,2,null),"bareArmyOnly");
    }
}
