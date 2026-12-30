using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void MajorPrefixControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit,
        ActionWitness w,J row,J attack,string prior,string tail)
    {
        void Check(bool passed,string name)=>verify(passed,"MajorPrefix."+name);
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        string Utc(int f)=>DateTimeOffset.UnixEpoch.AddSeconds(f*10).ToString("O");
        const string marker="aaaabbbbccccddddeeeeffff00001111";
        const string receipt="eeeeffff000011112222333344445555";
        const string linked="77776666555544443333222211110000";
        string[] reads=["inspect_definition","map_city","view_panel","map_route","inspect_definition"];
        string[] writes=["army_upkeep","city_queue","attack"];
        string[] old=reads.Concat(writes).Distinct().ToArray(),now=[..old,"battle_command"];
        object[] Menu(string[] entries)=>entries.Select(name=>(object)new{type="function",function=new{name}}).ToArray();

        J Fixture(int count)
        {
            var group=new List<J>();var bodies=new List<string>();
            for(int i=0;i<count+2;i++){
                int k=i-count,start=k==1?49:47,end=k<0?47:start+2;
                string id="item"+i,name=k<0?reads[i%reads.Length]:writes[k];
                string signed="synthetic "+i;
                string? token=k<0?null:k==0?receipt:linked;
                string key=k==1?id+"_0":id;
                group.Add(D(new{Turn=35,EmpireIndex=1,Round=10,ProviderCallSequence=24,
                    ToolName=name,ToolCallId=id,ArgumentsJson="{}",OrderRows=k<0?0:1,
                    VerifiedActions=k<0?0:1,Succeeded=true,PendingVerification=false,
                    ReceiptId=token,IsEndTurnGate=false,ErrorCode="",
                    Delivery=new{Schema=1,BodyChars=signed.Length,BodySha256=Digest(signed),InputFrame=start,ReturnedFrame=end,
                        InputObservation=(start-17)/2,ReturnedObservation=(end-17)/2,
                        InputCapturedAtUtc=Utc(start),ReturnedCapturedAtUtc=Utc(end)},
                    Observation=k<0?null:new{GameId="Game",LoadId="Load",Turn=35,EmpireIndex=1,ActionIds=new[]{key},
                        InputFrame=start,ReturnedFrame=end}}));
                bodies.Add(signed);
            }
            group.Add(edit(attack,n=>n["IsEndTurnGate"]=false));bodies.Add(w.Body+tail);
            J Item(int offset,string kind,string native){
                var x=group[count+offset];string id=x.S("ToolCallId");
                return D(new{Turn=35,EmpireIndex=1,Round=10,SubPhaseIndex=1,ActionType=kind,OrderType=native,
                    ActionId=offset==1?id+"_0":id,ToolCallId=id,ReceiptId=x.S("ReceiptId"),
                    Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
                    PostOrderResponseValue=1,Outcome="Applied",FailureCode="",EngineFailureFlags=Array.Empty<int>()});
            }
            var replies=group.Select((z,i)=>new{role="tool",tool_call_id=z.S("ToolCallId"),name=z.S("ToolName"),content=bodies[i]});
            var parent=new{role="assistant",tool_calls=group.Select(x=>new{id=x.S("ToolCallId"),type="function",
                function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}})};
            var sent=new{tools=Menu(old),messages=new[]{new{role="tool",content="synthetic"+prior}}};
            var next=new{tools=Menu(now),messages=new object[]{parent}.Concat(replies)};
            J Call(bool later)=>D(new{CallSequence=later?25:24,Turn=35,EmpireIndex=1,
                Round=later?11:10,CallIndexWithinTurn=later?11:10,SubPhase=1,SubPhaseIndex=1,PhaseKind="Interactive",
                RequestedModel="test",ServedModel="test",Succeeded=true,ParseSucceeded=true,WireMatches=true,
                StreamRequested=false,SseChunkCount=0,HttpStatusCode=200,CompactionApplied=false,CompactionTruncatedChars=0,
                FinishReason="tool_calls",RequestSha256=Digest(later?"end":"start"),ActiveTools=later?now:old,
                ActiveToolCount=later?now.Length:old.Length,ReturnedToolDigests=later?new[]{Digest("later")}:
                    group.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).ToArray()});
            return D(new{group,rows=new[]{Item(0,"heal_units","OrderHealUnits"),
                Item(1,"enqueue_construction","OrderEnqueueConstructible"),row},sent,next,from=Call(false),to=Call(true)});
        }

        bool Accepted(J sample,string issue="")
        {
            var batch=sample.List("group").ToArray();var ledger=sample.List("rows").ToArray();
            var t=new Trial(new JoinFixture(ledger));
            var from=sample.P("from");var to=sample.P("to");var next=sample.P("next");
            var replies=next.List("messages").Skip(1).ToArray();
            foreach(var x in batch)
                foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"})
                    t.checks.Add(new(stage,35,1,10,x.P("Delivery").I("ReturnedFrame"),x.S("ToolName"),
                        issue==stage?"Mismatch":"Match","",""));
            int n=batch.Length;
            for(int i=0;i<2;i++){
                var order=ledger[i];var x=batch[n-3+i];int a=i==0?47:49,b=a+2;
                string kind=i==0?"heal_units":"enqueue_construction";
                var key=(35,1,order.S("ActionId"));
                string signed=replies[n-3+i].S("content");
                if(issue!="missing-attempt")
                    t.RememberAttempt(order,x,1,0,1,signed,issue=="attempt"?"UnboundBody":null);
                var o=new Outcome(35,1,10,issue=="other-sequence"?22:24,0,kind,x.S("ToolName"),b,
                    "Match","Match","Match",issue=="missing-body"?"NoBodyProof":"FullBody",false,1,1,0,a,null,null);
                if(issue!="missing-ack")t.byAction[key]=issue=="ambiguous"?[o,o]:[o];
                int start=t.checks.Count;
                t.checks.AddRange([new("OrderReceipt",35,1,10,-1,kind,"Match","",""),
                    new("ActionFrames",35,1,10,b,kind,"Match","",""),
                    new("ExecutionPair",35,1,10,b,kind,issue=="execution"?"Mismatch":"Match","",""),
                    new("OrderReceipt",35,1,10,b,kind+".Execution","Match","","")]);
                if(issue!="unindexed")t.queueOrderRanges[o]=(start,t.checks.Count);
            }
            var tool=batch[^1];
            var seen=BoundMajorEnvelope(from,to,[from,to],sample.P("sent"),next,batch,tool,
                [replies[^1]],w.Body,80,t);
            if(seen is not {Battle:"7642",Echo:{Immediate:true,Received:25}} || seen.Echo.Tools!=n)return false;
            t.majorFieldEchoes[tool]=seen;
            t.JoinReader(tool,from,to,[from,to],batch,next);
            t.RememberAttempt(ledger[^1],tool,1,0,1,w.Body,null);
            return t.MajorFieldBound(w,ledger[^1],tool) is {Receiver:25};
        }
        var f=Fixture(5);
        Check(Accepted(f) && Accepted(Fixture(1)) && Accepted(Fixture(6)),"variable-length-prefix");
        int index=0;
        foreach(var issue in new[]{"missing-attempt","attempt","other-sequence","missing-body","missing-ack",
            "ambiguous","execution","unindexed","ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"})
            Check(!Accepted(f,issue),"unbound-"+issue);
        JsonNode N(JsonNode r,int i)=>r["group"]![i]!;
        JsonNode S(JsonNode r,int i)=>r["next"]!["messages"]![i+1]!;
        foreach(var patch in new Action<JsonNode>[]{
            q=>N(q,0)["PendingVerification"]=true,q=>N(q,2)["Succeeded"]=false,q=>N(q,1)["OrderRows"]=1,
            q=>N(q,0)["ReceiptId"]=receipt,q=>N(q,0)["IsEndTurnGate"]=true,
            q=>N(q,2)["Delivery"]!["ReturnedObservation"]=16,
            q=>N(q,2)["Delivery"]!["InputCapturedAtUtc"]=Utc(46),q=>N(q,3)["Delivery"]!["BodyChars"]=0,
            q=>N(q,5)["Delivery"]!["InputFrame"]=48,q=>N(q,6)["Delivery"]!["ReturnedFrame"]=52,
            q=>N(q,5)["VerifiedActions"]=0,q=>N(q,5)["Observation"]!["GameId"]="x",
            q=>N(q,6)["Observation"]!["ActionIds"]![0]="wrong_0",q=>N(q,6)["ReceiptId"]=receipt,
            q=>N(q,7)["Delivery"]!["InputObservation"]=16,q=>N(q,6)["ToolCallId"]=N(q,5)["ToolCallId"]!.DeepClone(),
            q=>S(q,0)["content"]="synthetic 0\n",q=>S(q,2)["content"]="[Superseded T35 E1 F47]",
            q=>S(q,3)["tool_call_id"]="item4",q=>S(q,5)["content"]="another",q=>S(q,6)["name"]="army_upkeep",
            q=>S(q,7)["content"]=w.Body,q=>q["rows"]![0]!["OrderType"]="OrderOther",
            q=>q["rows"]![1]!["ActionType"]="reorder_construction",q=>q["rows"]![1]!["ActionId"]="item6",
            q=>q["rows"]![0]!["Outcome"]="Rejected",q=>q["rows"]![0]!["IsTimeout"]=true,
            q=>q["from"]!["CompactionApplied"]=true,q=>q["to"]!["CompactionTruncatedChars"]=1,
            q=>q["next"]!["messages"]![0]!["tool_calls"]![0]!["function"]!["arguments"]="{ }",
            q=>q["from"]!["ReturnedToolDigests"]![0]=Digest("incorrect"),
            q=>{var dig=q["from"]!["ReturnedToolDigests"]!;var first=dig[0]!.DeepClone();
                dig[0]=dig[1]!.DeepClone();dig[1]=first;}})
            Check(!Accepted(edit(f,patch)),"mutation-"+(++index));

        bool Distinct(bool sameEvent,bool sameReceipt,bool sameBattle)
        {
            var oldOrder=edit(row,q=>{
                q["Turn"]=34;q["ActionId"]="prior";q["ToolCallId"]="prior";
                if(!sameEvent)q["EngagementReceipt"]=marker;
                if(!sameReceipt)q["ReceiptId"]=receipt;
            });
            var tr=new Trial(new JoinFixture([oldOrder,row]));
            tr.RememberAttempt(row,attack,1,0,1,w.Body,null);
            tr.sightings.Add(new(34,1,40,sameBattle?"7642":"7600","5001",2,oldOrder.S("EngagementReceipt"),
                "Confirmation",true,"5002"));
            return tr.MajorFieldBound(w,row,attack)!=null;
        }
        Check(Distinct(false,false,false),"same-armies-fresh-event");
        Check(!Distinct(true,false,false) && !Distinct(false,true,false) && !Distinct(false,false,true),
            "cross-turn-reuse");
    }
}
