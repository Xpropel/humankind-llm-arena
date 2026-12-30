using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void DatedRefusalControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void C(bool ok,string label)=>check(ok,"dated-refusal-feedback."+label);
        var seed=RefusedHistoryFixture();
        // Deliberately construct our control from the two raw, synthetic DTO lists,
        // never by asking DatedRefusalMessage or the new evidence record for text.
        J[] Rows(J view)=>view.P("Diplomacy").List("Demands").OrderBy(x=>x.I("Index")).ToArray();
        var old=Rows(seed.W.Before);var kept=Rows(seed.W.After);
        string Demand(J d)=>"Demand#D"+d.I("Index");
        string Term(J d,int t)=>Demand(d)+"("+d.S("GrievanceType")+", Created=T"+t+", RawStatus="+d.S("Status")+")";
        string[] terms=old.Select(d=>Term(d,d.I("TurnCreated"))).ToArray();
        string list=string.Join("; ",terms);
        string rows=string.Join(", ",kept.Select(d=>Demand(d)+" `Status="+d.S("Status")+"`"));
        string message="Diplomatic action `RefuseDemands` with Empire #2. RefuseDemands confirmed for ["+list+
            "]. Retained rows: "+rows+". Normal proposals remain locked (`OtherHasDemand`). Only Empire #2 can use "+
            "`WithdrawDemands` on its own claim. Native crisis OnGoing → DemandRefused. Current trade flags OnGoingCrisis."+
            " | WarSupport(E2): Mine=`100 -> 100`, Theirs=`100 -> 100`";
        var good=RefusedHistoryFixture(message);
        var (w,row,tool,pre,post)=good;
        bool Exact(ActionWitness witness,J order,J issue,J first,J last)=>
            DatedRefusalDelivered(witness,order,issue,first,last);
        Check[] Score(ActionWitness witness,J order,J issue){
            var t=new Trial(new TransitControl([order],[issue]));
            t.CheckDiplomatic(witness,issue,pre,post,order,witness.ExactReceiver);
            return t.checks.ToArray();
        }
        bool Effect(Check[] data)=>data.Count(x=>x.Stage=="GameEffect" && x.Key==RefusedDemandEvidenceKey && x.Status=="Match")==1;
        bool Reply(Check[] data)=>data.Where(c=>c.Stage=="FeedbackFacts").ToArray() is [var x] &&
            x.Key==DatedRefusalReplyKey && x.Status=="Match" && x.Expected=="exact" && x.Seen=="exact";
        C(terms.Length==5 && kept.Length==5 && old.Select(x=>x.I("TurnCreated")).OrderBy(x=>x)
            .SequenceEqual(new[]{50,50,50,53,53}) && ReadRefusedBundle(w)==null,"historic-only");
        var all=Score(w,row,tool);
        C(Effect(all) && Reply(all) && Exact(w,row,tool,pre,post) && all.All(x=>x.Stage!="RefusalPriceScope"),"concrete");
        var end=Score(w with{Delivery="LastBatch",ExactReceiver=0},row,tool);
        C(Effect(end) && !Reply(end),"last-batch");
        C(!Exact(w with{ExactReceiver=0},row,tool,pre,post),"missing-successor");
        C(!Exact(w with{ExactReceiver=tool.I("ProviderCallSequence")},row,tool,pre,post),"same-call");
        C(!Exact(w with{Delivery="WakeBoundary"},row,tool,pre,post),"wake-boundary");
        C(!Exact(w with{Body=w.Body+"\nUnbound"},row,tool,pre,post),"outside-signature");
        C(!Exact(w with{Primary=edit(w.Primary,n=>n["VerificationMessage"]="different")},row,tool,pre,post),"vm");
        C(!Exact(w,edit(row,n=>n["VerificationMessage"]="different"),tool,pre,post),"row");
        C(!Exact(w,row,tool,edit(pre,n=>n["Seat"]=2),post),"seat");
        C(!Exact(w,row,tool,pre,edit(post,n=>n["Stage"]="post_accept")),"stage");
        C(!Exact(w with{After=edit(w.After,n=>n["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]!.AsArray()
            .Add(new JsonObject{["Action"]="refusedemands",["IsAvailable"]=true,["CanAfford"]=true,["FailureFlags"]="None"}))},
            row,tool,pre,post),"duplicate-button-case");
        C(!Exact(w with{After=edit(w.After,n=>n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["LastRefuserEmpireIndex"]=2)},
            row,tool,pre,post),"wrong-refuser");
        C(!Exact(w with{After=edit(w.After,n=>n["Diplomacy"]!["MajorRelations"]![0]!["TheirWarSupportKnown"]=false)},
            row,tool,pre,post),"unknown-support");
        var dates=old.Select(x=>x.I("TurnCreated")).ToArray();
        int j=Array.FindIndex(dates,x=>x!=dates[0]);
        (dates[0],dates[j])=(dates[j],dates[0]);
        string swapped=string.Join("; ",old.Select((d,i)=>Term(d,dates[i])));
        string[] tampered=[
            message.Replace(list,swapped),message.Replace(list,string.Join("; ",terms.Reverse())),
            message.Replace(list,string.Join("; ",terms.Skip(1))),message.Replace(terms[0],terms[1]),
            message.Replace("Demand#D","Demand#"),message.Replace("Empire #2","Empire #1"),
            message.Replace("UnprovokedAttack","Other"),message.Replace("RawStatus=Valid","RawStatus=Invalid"),
            message.Replace("`Status=Valid`","`Status=Refused`"),message.Replace(rows,rows+", "+rows),
            message.Replace("OtherHasDemand","OwnerHasDemand"),message.Replace("WithdrawDemands","AcceptDemands"),
            message.Replace("OnGoing → DemandRefused","OnGoing → None"),message.Replace("OnGoingCrisis","None"),
            message.Replace("Theirs=`100 -> 100`","Theirs=`100 -> 90`"),message+"\nSUCCESS: extra",
            message+" Prior AcceptDemands quote for 5 terms: 10000 Money.",message+" Treasury unchanged."];
        foreach(var (text,i) in tampered.Select((text,i)=>(text,i))){
            // Both VM copies and Delivery are signed for the alteration.
            var bad=RefusedHistoryFixture(text);
            var rowsBad=Score(bad.W,bad.Row,bad.Tool);
            C(text!=message && Effect(rowsBad) && !Reply(rowsBad) &&
                !Exact(bad.W,bad.Row,bad.Tool,bad.Pre,bad.Post),"resigned-"+i);
        }
        void Deny(string label,Action<JsonNode> change)=>C(!Exact(w,row,edit(tool,change),pre,post),label);
        Deny("hash",n=>n["Delivery"]!["BodySha256"]=Digest("changed"));
        Deny("size",n=>n["Delivery"]!["BodyChars"]=w.Body.Length-1);
        Deny("envelope",n=>n["Delivery"]!["OrderText"]=new JsonObject());
        Deny("other-reading",n=>n["Delivery"]!["Range"]=new JsonObject());
        Deny("clock",n=>n["Delivery"]!["InputObservation"]=69);
        Deny("post-clock",n=>n["Delivery"]!["ReturnedCapturedAtUtc"]=n["Delivery"]!["InputCapturedAtUtc"]!.DeepClone());
        Deny("receipt",n=>n["ReceiptId"]="wrong");
        Deny("pending",n=>n["PendingVerification"]=true);
        Deny("selection",n=>n["Observation"]!["Input"]!["Selections"]![0]!["OtherEmpireIndex"]=0);
        Deny("post-date",n=>n["Observation"]!["Returned"]!["Selections"]![0]!["Demands"]![0]!["TurnCreated"]=59);
        Deny("surrender",n=>n["Observation"]!["Returned"]!["Selections"]![0]!["Terms"]!.AsArray().Add(new JsonObject()));
        Deny("selection-id",n=>n["Observation"]!["ActionIds"]![0]="wrong");
        Deny("null-terms",n=>n["Observation"]!["Input"]!["Selections"]![0]!["Terms"]=null);
        DatedRefusalWindow(C,edit,w,tool);
    }

    static void DatedRefusalWindow(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,ActionWitness w,J tool)
    {
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        J Call(int seq,int round)=>D(new{CallSequence=seq,Turn=w.T,EmpireIndex=w.Seat,SubPhaseIndex=1,
            Round=round,PhaseKind="Interactive",ServedModel="synthetic"});
        var first=Call(52,4);var receiver=Call(54,5);
        var issued=Enumerable.Range(0,6).Select(i=>i==1?tool:D(new{ToolCallId="synthetic-"+i})).ToArray();
        var messages=new List<J>{D(new{role="assistant",tool_calls=issued.Select(t=>new{id=t.S("ToolCallId")})})};
        messages.AddRange(issued.Select((t,i)=>D(new{role="tool",tool_call_id=t.S("ToolCallId"),content=i==1?w.Body:"read"})));
        var next=D(new{messages});
        bool Eligible(J target,J doc,J[] stream)=>ExactOrderResult(first,target,stream,doc,issued,tool,
            doc.List("messages").Where(m=>m.S("tool_call_id")==tool.S("ToolCallId")).ToArray(),w.Body);
        bool TestTarget(J target)=>Eligible(target,next,[first,target]);
        check(TestTarget(receiver),"six-tools");
        check(!TestTarget(Call(54,6)),"skipped-round");
        check(!TestTarget(edit(receiver,n=>n["EmpireIndex"]=0)),"receiver-seat");
        check(!TestTarget(edit(receiver,n=>n["SubPhaseIndex"]=2)),"receiver-phase");
        check(!TestTarget(edit(receiver,n=>n["Turn"]=60)),"receiver-turn");
        check(!Eligible(receiver,next,[first,Call(53,5),receiver]),"other-own-call");
        check(!Eligible(receiver,edit(next,n=>n["messages"]![2]!["content"]=w.Body+"\nextra"),[first,receiver]),"outside-tail");
        check(!Eligible(receiver,edit(next,n=>n["messages"]!.AsArray().RemoveAt(4)),[first,receiver]),"missing-other-tool");
    }
}
