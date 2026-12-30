using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    void PollControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        BeforeDispatchBuyoutControls(check,edit);
        int counter=0;void Test(bool ok)=>check(ok,"132.asof."+(++counter));
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        const string p="PRE-LATE-A",q="POST-LATE-B";
        var sample=Data(new{Game="g",Load="l",DetailSchema=3,Phase="Update",Turn=7,Frame=50,
            PriorityPass=true,TimingReadback=1,Revision=0,Tiles=32,
            BeganUtc="2026-01-02T00:00:01.010Z",Utc="2026-01-02T00:00:01.020Z"});
        Test(PriorityVersion(sample)==1);Test(PriorityVersion(Data(new{DetailSchema=3}))==0);
        Test(PriorityVersion(edit(sample,x=>{x["Revision"]=1;x["PriorityPass"]=false;x["Phase"]="LateUpdate";}))==1);
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
            x=>x["TimingReadback"]=0,x=>x.AsObject().Remove("PriorityPass"),
            x=>x["PriorityPass"]="false",x=>x["PriorityPass"]=null,x=>x["Phase"]="Unknown",
            x=>x["Revision"]=1,x=>x["Revision"]=-1,x=>x["DetailSchema"]=2,
            x=>x["BeganUtc"]=null,x=>x["Utc"]="2026-01-02T00:00:01.003Z"})
            Test(PriorityVersion(edit(sample,mutate))<0);
        J Meta(bool pre)=>Data(new{GameId="g",LoadId="l",EmpireIndex=0,Turn=7,SandboxFrame=pre?47:50,WorldWidth=8,WorldHeight=4,
            CapturedAtUtc=pre?"2026-01-02T00:00:00Z":"2026-01-02T00:00:01Z"});
        int[] Queue(bool pre)=>pre?[31,33,37]:[33,37,31];
        J Actual(bool pre)=>Data(new{Seat=0,Frame=pre?48:51,EconomicReadback=1,Settlements=new[]{
            new{Id=8,Column=1,Row=2,Construction=new{Count=3,Items=Queue(pre).Select(id=>
            new{Id=id,Column=-1,Row=-1,Placed=false,Definition="Item"+id,Shared=false})}}}});
        J View(bool pre)=>Data(new{Meta=Meta(pre),Settlements=new[]{new{SettlementGuid=8,ConstructionQueue=Queue(pre).Select((id,i)=>
            new{QueueIndex=i,ConstructionId=id,DefinitionName="Item"+id,TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1})}}});
        var subject=new SimulationWitness(7,0,50,8,4,1000,Actual(false),"late",sample);
        Test(AfterView(sample,Meta(false),subject,"AfterCapture")!=null);
        foreach(string state in new[]{"AsOf","SamplingOverlap","Ambiguous","NoCaptureClock","NoSampleClock"})
            Test(AfterView(sample,Meta(false),subject,state)==null);
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
            x=>x["Game"]="other",x=>x["Load"]="other",x=>x["Turn"]=1,x=>x["Frame"]=51,
            x=>x["BeganUtc"]="2026-01-02T00:00:01Z",x=>x["BeganUtc"]="2026-01-02T00:00:00.990Z",
            x=>x["Utc"]="2026-01-02T00:00:01.101Z",x=>x["Utc"]="2026-01-02T00:00:01.001Z",
            x=>x["Revision"]=1,x=>x["DetailSchema"]=2,x=>x["Utc"]=null})
            Test(AfterView(edit(sample,mutate),Meta(false),subject,"AfterCapture")==null);
        foreach(Action<JsonNode> mutate in new Action<JsonNode>[]{
            x=>x["GameId"]=null,x=>x["LoadId"]=null,x=>x["EmpireIndex"]=3,x=>x["Turn"]=4,
            x=>x["SandboxFrame"]=1,x=>x["CapturedAtUtc"]=null,x=>x["CapturedAtUtc"]="2026-01-02T00:00:01.015Z"})
            Test(AfterView(sample,edit(Meta(false),mutate),subject,"AfterCapture")==null);
        var one=Data(new{Sha256=p,SandboxFrame=47});var two=Data(new{Sha256=q,SandboxFrame=50});
        var w=new ActionWitness(7,0,1,4,50,"reorder_construction","order",
            Data(new{settlementGuid="8",fromIndex="0",toIndex="2"}),Data(new{}),View(true),View(false),"",null);
        Check Row(string name,string key="")=>new(name,7,0,4,50,key,"Match","","");
        Check[] rs=[Row("ExecutionPair"),Row("OrderReceipt"),Row("OrderReceipt"),Row("ActionFrames"),
            Row("GameEffect","reorder_construction.IndexAndRows")];
        var older=edit(sample,x=>{x["Frame"]=47;x["BeganUtc"]="2026-01-01T23:59:59Z";x["Utc"]="2026-01-01T23:59:59.900Z";});
        int baseCount=delayedQueue.Count;
        try{
            RegisterDirect(older,Actual(true),Meta(true),p,7,0,47,1000,"AsOf");
            RegisterDirect(sample,Actual(false),Meta(false),q,7,0,50,1000,"AfterCapture");
            Test(!directByView.ContainsKey(q) && directByView.ContainsKey(p) && laterByView.ContainsKey(q));
            Test(DirectResult(w,one,two,rs).State=="Unavailable");
            Test(delayedQueue.Count==baseCount+1 && Data(delayedQueue[^1]).S("Comparison")=="Match" &&
                !Data(delayedQueue[^1]).B("DirectCredit"));
            Test(DirectResult(w with{Parameters=edit(w.Parameters,x=>x["toIndex"]="1")},one,two,rs).State=="Unavailable");
            Test(delayedQueue.Count==baseCount+2 && Data(delayedQueue[^1]).S("Comparison")=="Mismatch");
            Test(DirectResult(w,one,two,rs[..3]).State=="Unbound");
            Test(DirectResult(w,one,two,rs[..4]).State=="Unavailable");
            Test(DirectResult(w with{Kind="other"},one,two,rs).State=="Unavailable");
            Test(DirectResult(w with{Frame=49},one,two,rs).State=="Unavailable");
            Test(DirectResult(w,one,two,rs.Append(rs[^1]).ToArray()).State=="Unavailable");
            Test(delayedQueue.Count==baseCount+2 && !directByView.ContainsKey(q));
        }finally{
            laterByView.Remove(q);directByView.Remove(p);delayedQueue.RemoveRange(baseCount,delayedQueue.Count-baseCount);
        }
    }
}
