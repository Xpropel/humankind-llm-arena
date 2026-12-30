using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void CityQueueCoverageControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> change)
    {
        void Test(bool ok,string key)=>verify(ok,"cityQueueCut."+key);
        J Jx(object data)=>JsonSerializer.SerializeToElement(data);
        const string receipt="0123456789abcdef0123456789abcdef";
        DateTimeOffset Tick(int frame,int ticks=0)=>DateTimeOffset.UnixEpoch.AddSeconds(frame).AddTicks(ticks);
        (Trial Trial,TargetAssessment Result) Run(string mode="",string op="remove"){
            bool remove=op=="remove",two=op=="pair",top=op=="top";
            int n=two?2:1,i=n-1;
            string kind=remove?"remove_construction":"enqueue_construction";
            string type=remove?"OrderRemoveConstructionAt":"OrderEnqueueConstructible";
            const string call="fixture";
            string Def(int v)=>v==6?"Offer":"Infrastructure";
            int[] initial=remove?[4,5]:[4],ending=remove?[4]:top?[6,4]:[4,6];
            int first=two?12:18;
            J View(int frame,int[] ids)=>Jx(new{Meta=new{GameId="g",LoadId="l",EmpireIndex=1,EmpireGuid=50,Turn=3,
                WorldWidth=8,WorldHeight=4,WorldWrap=true,SeatObservationSequence=frame,IsAlive=true,BridgeVersion="0.6.20",
                SandboxFrame=frame,CapturedAtUtc=Tick(frame)},Economy=new{FixedPointScale=1000},UnavailableSections=Array.Empty<string>(),
                Settlements=new[]{new{SettlementGuid=15,Status="City",TileIndex=9,Column=1,Row=1,
                ObservedConstructionQueueLength=ids.Length,ConstructionQueue=ids.Select((v,j)=>new{QueueIndex=j,
                    ConstructionId=v,DefinitionName=Def(v),Category="SettlementImprovement",TargetColumn=-1,TargetRow=-1,
                    TargetTileIndex=-1,ProductionCostExact=50,InvestedProductionExact=0})}}});
            J from=View(18,initial),to=View(21,ending);
            if(mode=="empire")to=change(to,x=>x["Meta"]!["EmpireGuid"]=51);
            if(mode=="earlier")to=change(to,x=>x["Meta"]!["CapturedAtUtc"]=Tick(17));
            if(mode=="load")to=change(to,x=>x["Meta"]!["LoadId"]="foreign");
            if(mode=="mask")to=change(to,x=>x["UnavailableSections"]!.AsArray().Add("Settlement"));
            var p=remove?Jx(new{settlementGuid="15",constructionIndex="1",expectedQueue=OrderedState(from,3,1,"15")!.Binding}):
                Jx(new{settlementGuid="15",constructibleName="Offer",atTop=top?"true":"false"});
            var args=remove?Jx(new{cityId="15",op="remove",index=1}):two?
                Jx(new{cityId="15",op="add",items=new[]{new{item="Infrastructure"},new{item="Offer"}}}):
                Jx(new{cityId="15",op,item="Offer"});
            J Action(int j)=>Jx(new{Turn=3,EmpireIndex=1,Round=4,SubPhaseIndex=1,ReceiptId=receipt,ToolCallId=call,
                ActionId=call+"_"+j,ActionType=kind,OrderType=type,Parameters=j==i?p:change(p,z=>z["constructibleName"]="Infrastructure"),
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
                EngineFailureFlags=Array.Empty<string>(),FailureCode="",Outcome="Applied",OutcomeKind=1});
            J[] ledger=Enumerable.Range(0,n).Select(Action).ToArray();
            J Stage(int j,bool start,int f,string sha)=>Jx(new{Turn=3,Seat=1,SandboxFrame=f,Seq=j*2+(start?1:2),
                ActionId=call+"_"+j,BatchId=call+"_0",ItemIndex=j+1,BatchTotal=n,NativeOrder=type,ToolName="city_queue",
                ActionType=kind,Sha256=sha,Stage=start?"pre_action":"post_accept",Disposition=start?"pre_action":"confirmed"});
            string a=Digest(from.GetRawText()),b=Digest(to.GetRawText());
            J pre=Stage(i,true,18,a),post=Stage(i,false,21,b);
            J[] views=two?[Stage(0,true,12,Digest("start")),Stage(0,false,18,mode=="broken"?Digest("other"):a),pre,post]:[pre,post];
            if(mode=="index")views[^1]=post=change(post,x=>x["Seat"]=0);
            string line="City queue edit | city 15 | Infrastructure | row "+(mode=="wrong-id"?4:5)+" | removed from [1] | F18 -> F21";
            string body="SUCCESS Queue edits confirmed. Attempted "+n+"/"+n+". Matched replies "+n+".\n"+
                (two?"Confirmed enqueue_construction in frame 18. Observations=1.\n":"")+
                "Confirmed "+kind+" in frame 21. Observations=1.\n"+(remove && mode!="no-line"?line+"\n":"")+
                string.Join("\n",ending.Select((v,k)=>$"  - `[{k}]` Title (`{Def(v)}`) | `0/50` Ind"));
            J tool=Jx(new{Turn=3,EmpireIndex=1,Round=4,ProviderCallSequence=6,ToolName="city_queue",ReceiptId=receipt,
                ArgumentsJson=args.GetRawText(),ToolCallId=call,OrderRows=n,VerifiedActions=n,Succeeded=true,
                TimestampUtc=Tick(21,mode=="after-tool"?100:2000000),PendingVerification=false,
                Observation=new{Turn=3,EmpireIndex=1,GameId="g",LoadId="l",InputFrame=first,ReturnedFrame=21,
                    ActionIds=Enumerable.Range(0,n).Select(k=>call+"_"+k)},
                Delivery=new{Schema=1,InputFrame=first,InputObservation=first,InputCapturedAtUtc=Tick(first),
                    ReturnedFrame=21,ReturnedObservation=21,ReturnedCapturedAtUtc=Tick(21),
                    BodyChars=body.Length,BodySha256=Digest(mode=="hash"?body+"!":body)}});
            if(mode=="pending")tool=change(tool,x=>x["PendingVerification"]=true);
            if(mode=="receipt")tool=change(tool,x=>x["ReceiptId"]="11111111111111111111111111111111");
            if(mode=="obs")tool=change(tool,x=>x["Delivery"]!["ReturnedObservation"]=22);
            if(mode=="ids")tool=change(tool,x=>x["Observation"]!["ActionIds"]![0]="other_0");
            if(mode=="args")tool=change(tool,x=>x["ArgumentsJson"]="{}");
            var tr=new Trial(new TransitControl(ledger,[tool]),[],views);
            void Sample(int f,bool input,int begin,int end,int rev=0){
                var ids=input?initial:ending;
                J sim=Jx(new{Seat=1,Frame=f+1,EconomicReadback=1,Settlements=new[]{new{Id=15,Column=1,Row=1,
                    Status="City",Construction=new{Count=ids.Length,Items=ids.Select(v=>new{Id=v,Column=-1,Row=-1,
                        Placed=false,Shared=false,Definition=Def(v)})}}}});
                if(!input && mode=="native-seat")sim=change(sim,x=>x["Seat"]=2);
                if(!input && mode=="native-frame")sim=change(sim,x=>x["Frame"]=f);
                if(!input && mode=="wrong-row")sim=change(sim,x=>x["Settlements"]![0]!["Construction"]!["Items"]![0]!["Id"]=5);
                var sample=Jx(new{Version=1,DetailSchema=3,TimingReadback=1,Phase="Update",PriorityPass=rev==0,
                    Game="g",Load="l",Token="synthetic",Process=3,Turn=3,Frame=f,Revision=rev,One=1000,Tiles=32,EconomicReadback=1,
                    BeganUtc=Tick(f,begin),Utc=Tick(f,end),
                    Seats=Enumerable.Range(0,4).Select(j=>new{Seat=j,IsAlive=j<3,Simulation=j==1?sim:(J?)null,Rev=rev})});
                if(!tr.RegisterSample(sample))throw new InvalidDataException("cutoff fixture");
            }
            if(mode!="missing-pre")Sample(18,true,mode=="late-pre"?5:-500,mode=="late-pre"?30:-100);
            if(mode=="aligned")Sample(21,false,-120,0);
            else if(mode=="ambiguous"){Sample(21,false,-300,-150);Sample(21,false,-50,160,1);}
            else if(mode=="overlap")Sample(21,false,-30,40);
            else if(mode!="missing")Sample(21,false,5,mode=="slow"?1000001:mode=="limit"?1000000:110);
            void Keep(int frame,J view,string hash){
                if(tr.ReferenceAt(3,1,frame,Stamp(view.P("Meta"),"CapturedAtUtc"),"SeatObservation",out var q,out var basis))
                    tr.RegisterDirect(q,q.P("Seats")[1].P("Simulation"),view.P("Meta"),hash,3,1,frame,1000,basis);
            }
            Keep(18,from,a);Keep(21,to,b);
            var w=new ActionWitness(3,1,1,4,21,kind,type,p,args,from,to,body,mode=="last"?"LastBatch":null){Primary=ledger[i]};
            tr.CheckValue("OrderReceipt",3,1,4,-1,kind,"1","1");
            tr.CheckValue("OrderReceipt",3,1,4,21,kind+".Execution","1","1");
            tr.CheckValue("ExecutionPair",3,1,4,21,kind,"1",mode=="execution"?"0":"1");
            tr.CheckValue("ActionFrames",3,1,4,21,kind,"1","1");
            tr.CheckQueue(w,pre,post,i,n,call+"_0",n);
            var rows=tr.checks.ToArray();int clocks=tr.timings.Count;
            var result=tr.DirectResult(w,pre,post,rows,ledger[i],tool);
            if(!rows.SequenceEqual(tr.checks) || clocks!=tr.timings.Count)throw new InvalidDataException("mutated cutoff");
            return (tr,result);
        }
        CityQueueGap? Row(string mode,string op="remove"){
            var x=Run(mode,op);
            if(x.Result is not {State:"Unavailable",Evidence:"NoScopedSimulationPair",NativeBefore:null,NativeAfter:null} ||
               x.Trial.cityQueueMissingScope!=1 || x.Trial.cityQueueGaps.Count>1)throw new InvalidDataException("original queue boundary");
            return x.Trial.cityQueueGaps.SingleOrDefault();
        }
        Test(Row("") is {Operation:"remove",ReceiptStatus:"ExactToolBody",Selection:"PrintedRemoval",
            Input:{Clock:"AsOf",Listing:"SameOrderedIdentities",EndMs:-0.01m},
            Result:{Clock:"AfterCapture",Listing:"LaterSameOrderedIdentities",BeginMs:0.0005m,EndMs:0.011m}},"remove");
        Test(Row("","top") is {Operation:"top",Selection:"PrintedBatchEndItem"},"top");
        Test(Row("","add") is {Operation:"add",Selection:"PrintedBatchEndItem"},"append");
        Test(Row("","pair") is {Operation:"add",Count:2,Ordinal:1,Selection:"PrintedBatchEndItem",
            Input.Frame:18,Result.Listing:"NotCompared"},"chain");
        Test(Row("broken","pair")==null,"changedIntermediate");
        Test(Row("missing") is {Result:{Clock:"NoNativeFrame",Listing:"NotCompared"}},"missing");
        Test(Row("missing-pre") is {Input:{Clock:"NoNativeFrame",Listing:"NotCompared"}},"noPrior");
        Test(Row("late-pre") is {Input:{Clock:"AfterCapture",Listing:"NotCompared"}},"neverLateInput");
        Test(Row("overlap") is {Result:{Clock:"SamplingOverlap",Root:"FirstBatchOverlap",Listing:"NotCompared"}},"overlap");
        Test(Row("ambiguous") is {Result:{Clock:"Ambiguous",Root:"LaterRevisionOverlap",Revision:1,Listing:"NotCompared"}},"neverUseEarlier");
        Test(Row("limit")?.Result.Listing=="LaterSameOrderedIdentities","limit");
        Test(Row("slow")?.Result.Listing=="NotCompared","tickPastLimit");
        Test(Row("after-tool")?.Result.Listing=="NotCompared","afterTool");
        Test(Row("wrong-row")?.Result.Listing=="LaterDifferentListing","sameNameWrongId");
        Test(Row("native-seat")?.Result.Listing=="NotCompared","nativeSeat");
        Test(Row("native-frame")?.Result.Listing=="NotCompared","nativeClock");
        Test(Row("last") is {ReceiptStatus:"LastBatch",Selection:"NotVerified"},"lastBatch");
        Test(Row("hash") is {ReceiptStatus:"Unverified",Selection:"NotVerified"},"changedBody");
        Test(Row("wrong-id") is {ReceiptStatus:"ExactToolBody",Selection:"NotVerified"},"signedWrongId");
        Test(Row("no-line") is {ReceiptStatus:"ExactToolBody",Selection:"NotVerified"},"legacyNoDetail");
        foreach(string bad in new[]{"empire","earlier","load","mask","index","pending","receipt","obs","ids","args"})
            Test(Row(bad)==null,"reject."+bad);
        var fail=Run("execution");
        Test(fail.Result.State=="Unbound" && fail.Trial.cityQueueMissingScope==0,"unbound");
        var good=Run("aligned");
        Test(good.Result is {State:"Match",Evidence:"ConstructionRemoved"} &&
            good.Trial.cityQueueGaps.Count==0 && good.Trial.cityQueueMissingScope==0,"exactAsOfUnchanged");
        var original=Run("aligned","pair");
        Test(original.Result is {State:"Match",Evidence:"ConstructionInsertedAtTarget"} &&
            original.Trial.cityQueueMissingScope==0,"addedAsOfUnchanged");
        var report=Jx(Run("").Trial.CityQueueCoverage());
        Test(report.B("DiagnosticOnly") && report.I("NewDirectCredit")==0 && report.I("NewReceiptCredit")==0 &&
            report.I("Candidates")==1 && report.I("Unbound")==0 && report.List("Rows").Count()==1 &&
            !new[]{"fixture","synthetic","Infrastructure","ActionId","TimestampUtc","ReceiptId","BodySha256"}
                .Any(k=>report.GetRawText().Contains(k,StringComparison.Ordinal)),"metadataOnly");
    }
}
