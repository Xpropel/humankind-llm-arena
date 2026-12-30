using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void AddedClaimPriceControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,
        ActionWitness w,J row,J tool,J pre,J post,SimulationWitness left,SimulationWitness right,
        J a,J b,J sent,J received,string tail)
    {
        void Case(bool ok,string label)=>check(ok,"SignedMoneyDetails."+label);
        J View(J x)=>edit(x,n=>{
            n["Meta"]!["KnownFameStandings"]![0]!["IsAlive"]=true;
            n["Economy"]!["MoneyStock"]=768.76f;
            n["Diplomacy"]!["MajorRelations"]![0]!["TheirWarSupportKnown"]=true;
        });
        var input=w with{Before=View(w.Before),After=View(w.After),Primary=edit(w.Primary,n=>{
            n["ValidationStatus"]=null;
            n["ValidationFrame"]=null;
            n["ValidationReadings"]=null;
        })};
        const string detail="Your embassy asks E1 to pay Money (new Demand#3=2000, Demand#4=2000). "+
            "Your treasury read 768.76 at F514 and F517. Acceptance and payment are unconfirmed.";
        string full=w.Body+"\n"+detail;
        J Issue(string text)=>edit(tool,n=>{
            n["Delivery"]!["BodyChars"]=text.Length;
            n["Delivery"]!["BodySha256"]=Digest(text);
        });
        J Next(string text)=>edit(received,n=>n["messages"]![1]!["content"]=text);
        MoneyNoticeWindow? Shape(J issued,J request,string text)=>MoneyNoticeShape(a,b,[a,b],sent,request,
            [issued],issued,[request.List("messages").Last()],text,80,true);
        var added=input with{Body=full};
        var bound=Issue(full);var next=Next(full+tail);
        var batch=ReadMoneyBatch(added);
        Case(batch!=null && PricedClaimBody(added,batch) && !PricedClaimBody(input,batch) &&
            !PricedClaimBody(added,batch with{Previous=[]}) &&
            Shape(bound,next,full) is {Added:412} &&
            DetectMoneyNotice(a,b,[a,b],sent,next,[bound],bound,[next.List("messages").Last()],full,80)==null,
            "two-lines-new-prices-only");
        if(batch==null)return;
        // Resign mutated text. A valid length and SHA do not verify the slot,
        // price, direction, clock, balance, or absence of a settlement claim.
        int counter=0;
        foreach(var text in new[]{
            full.Replace("E1 to pay","E2 to pay"),full.Replace("asks","paid"),
            full.Replace("#3=2000","#0=2000"),full.Replace("#3=2000","#4=2000"),
            full.Replace("#3=2000","#3=2001").Replace("#4=2000","#4=1999"),
            full.Replace("#3=2000, Demand#4=2000","#4=2000, Demand#3=2000"),
            full.Replace(", Demand#4=2000",""),full.Replace("768.76","768.760"),
            full.Replace("768.76","768.77"),full.Replace("F514","F515"),full.Replace("F517","F514"),
            full.Replace("Demand#3 created","Demand#0 created"),full.Replace("unconfirmed","confirmed"),
            full.Replace("\n","\r\n"),full+"\n"+detail,full+"\n",full+" "})
            Case(MoneyBatchReceipt(added with{Body=text,ExactReceiver=166},batch,Issue(text),true)=="UnverifiedMoneyBatch",
                "rehash-"+(++counter));
        Case(MoneyBatchReceipt(added,batch,tool,false)=="UnverifiedMoneyBatch" &&
            Shape(tool,next,full)==null && Shape(tool,next,w.Body)==null &&
            Shape(bound,Next(full+tail+" "),full)==null && Shape(bound,Next(full+tail.Replace("517","514")),full)==null &&
            Shape(bound,Next(full+tail.Replace("grievance","other")),full)==null &&
            Shape(bound,Next(w.Body+tail+"\n"+detail),full)==null,"signed-and-outside-are-distinct");
        foreach(var mutation in new Action<JsonNode>[]{
            n=>n["Economy"]!["MoneyStock"]=768.77f,n=>n["Economy"]!.AsObject().Remove("MoneyStock"),
            n=>n["Economy"]!["MoneyStockRaw"]=768759,n=>n["Meta"]!["KnownFameStandings"]![0]!["IsAlive"]=false,
            n=>n["Diplomacy"]!["MajorRelations"]![0]!["TheirWarSupportKnown"]=false,
            n=>n["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["ExternalSubState"]="PartialyKnown",
            n=>n["Diplomacy"]!["Grievances"]![0]!["TargetEntityGuid"]=9,n=>n["Meta"]!["WorldWidth"]=70})
            Case(!PricedClaimBody(added with{Before=edit(added.Before,mutation)},batch) &&
                !PricedClaimBody(added with{After=edit(added.After,mutation)},batch),"scope-"+(++counter));
        foreach(var key in new[]{"ValidationStatus","ValidationFrame","ValidationReadings"})
            Case(!PricedClaimBody(added with{Primary=edit(added.Primary,q=>q[key]=1)},batch) &&
                !PricedClaimBody(added with{Primary=edit(added.Primary,q=>q.AsObject().Remove(key))},batch),"missing-"+key);
        foreach(string mode in new[]{"priced","no-tail","original","no-source","no-recipient","no-window",
            "hidden","new-alert","invalid","detached","legacy-clock"}){
            bool legacy=mode=="original",direct=mode=="no-tail";
            string text=legacy?w.Body:mode=="invalid"?full.Replace("#3=2000","#3=2001"):full;
            var sample=added with{Body=text,ExactReceiver=direct?166:0};
            if(mode=="hidden")sample=sample with{Before=edit(added.Before,n=>n["Economy"]!.AsObject().Remove("MoneyStock"))};
            var issued=Issue(text);
            if(mode=="new-alert")issued=edit(issued,n=>n["Delivery"]!["TurnAlert"]=new JsonObject());
            var trial=new Trial(new TransitControl([row],[issued]),[a,b],[pre,post]);
            trial.mixedChecks.Add(new(165,2,"Fixture",true,true,true,true,mode!="no-source"));
            trial.mixedChecks.Add(new(166,2,"Fixture",true,true,true,true,mode!="no-recipient"));
            string content=direct?text:mode=="detached"?w.Body+"\n"+tail+detail:
                mode=="legacy-clock"?text+tail.Replace("F517","F514"):text+tail;
            var receiver=Next(content);
            if(direct)Case(ExactOrderResult(a,b,[a,b],receiver,[issued],issued,[receiver.List("messages").Last()],text),
                "no-extra-text");
            if(mode!="no-window" && Shape(issued,receiver,text) is {} notice)
                trial.extraClaimWindows[issued]=notice;
            trial.CheckMoneyBatch(sample,row,issued,pre,post,0,1);
            var status=trial.checks.Single(x=>x.Stage=="FeedbackFacts");
            var result=MoneyBatchTarget(sample,left,right,trial.checks.ToArray());
            bool priced=mode=="priced" || direct;
            Case(result.State=="Match" && (status.Status=="Match")==(priced||legacy) &&
                result.OwnMoneyDemandSlots is {AmountInActionCore:false,PaymentEstablished:false} detailRow &&
                (priced?detailRow.AmountInPlayerDetail==true:detailRow.AmountInPlayerDetail==null) &&
                (detailRow.Feedback=="SignedAddedPricesWithMenuAndExpiry")== (mode=="priced") &&
                (detailRow.Feedback=="FullAddedPrices")==direct &&
                (detailRow.Feedback=="SignedAddedLinksWithMenuAndExpiry")==legacy,"proof-"+mode);
        }
    }
}
