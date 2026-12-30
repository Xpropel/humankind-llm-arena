using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void RunAdoptionTests(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        const string action="change_state_religion",order="OrderChangeReligion";
        J Frame(bool after){
            object Row(int id,bool current)=>new{ReligionIndex=id,Name=id==3?"New":"Prior",ReligionStatus="Active",
                Tier=id==3?1:0,ViewerFollowers=id==3?11:0,FollowersCount=id==3?27:0,LeaderEmpireIndex=id==3?2:3,
                ConversionKnown=true,CanBeStateReligion=true,CanConvertTo=!current,
                ConvertFailureFlags=current?"AlreadyStateReligion":"None",AdoptedTenetNames=id==3?new[]{"First","Second"}:["Old"]};
            return Data(new{Meta=new{EmpireIndex=3,Turn=17,GameId="g",LoadId="l",IsAlive=true,BridgeVersion="0.6.20",
                SandboxFrame=after?130:127,SeatObservationSequence=after?86:85,
                CapturedAtUtc=after?"2026-12-27T11:35:49Z":"2026-12-27T11:35:48Z"},UnavailableSections=Array.Empty<string>(),
                Economy=new{FaithTotalExact=after?0:17},Religion=new{StateReligionIndex=after?3:4,CurrentTierIndex=after?1:0,
                    StateReligionName=after?"New":"Prior",FollowersCount=after?11:0,StateReligionTotalFollowersCount=after?27:0,
                    KnownReligions=after?new[]{Row(3,true)}:new[]{Row(3,false),Row(4,true)}}});
        }
        var w=new ActionWitness(17,3,1,17,130,action,order,Data(new{religionIndex="3"}),Data(new{religionId=3}),
            Frame(false),Frame(true),"",null){Primary=Data(new{ActionId="a",ActionType=action,OrderType=order,
                Succeeded=true,PostOrderResponseValue=1,OrderResponse="Valid",PostOrderResponse="Valid",
                IsTimeout=false,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()})};
        var got=AdoptedState(w);check(got!=null && got.KnownCounts && got.Previous.Leads && !got.Current.Leads,"175.accept");
        string old="SUCCESS: Converted State Religion to `religionId=3` (`New`)!";
        string current=old+" State religion 4 -> 3. F130 religion 3, tier 1, followers 11 local and 27 worldwide.";
        string full=current+" Both counts for this religion were the same before adoption.";
        check(AdoptionReceipt(old,got!)==null && AdoptionReceipt(full,got!)==true,"175.basic-full");
        foreach(var (part,change) in new[]{("3`","5`"),("F130","F128"),("New","Newer"),("11","13"),("27","11"),
            ("4 -> 3","3 -> 4"),("tier 1","tier 2"),("Both counts","Some counts"),("local","new")})
            check(AdoptionReceipt(full.Replace(part,change),got!)==false,"175.wrong-"+part);
        check(AdoptionReceipt(old+" trailing",got!)==false && AdoptionReceipt(current,got!)==false,"175.partial");
        JsonNode R(JsonNode x)=>x["Religion"]!;
        JsonNode First(JsonNode x)=>R(x)["KnownReligions"]![0]!;
        foreach(var (tag,change) in new (string,Action<JsonNode>)[]{
            ("eligibility",n=>First(n)["CanConvertTo"]=false),("unknown",n=>First(n)["ConversionKnown"]=null),
            ("flag",n=>First(n)["ConvertFailureFlags"]="Inactive"),("name",n=>First(n)["Name"]="Old"),
            ("eligible",n=>First(n)["CanBeStateReligion"]=false),("dupe",n=>R(n)["KnownReligions"]!.AsArray().Add(First(n).DeepClone())),
            ("same",n=>R(n)["StateReligionIndex"]=3),("turn",n=>n["Meta"]!["Turn"]=18),("wrongseat",n=>n["Meta"]!["EmpireIndex"]=1),
            ("unavailable",n=>n["UnavailableSections"]!.AsArray().Add("Religion")),("time",n=>n["Meta"]!["CapturedAtUtc"]="2030-01-01T00:00:00Z")})
            check(AdoptedState(w with{Before=edit(w.Before,change)})==null,"175.pre-"+tag);
        foreach(var (tag,change) in new (string,Action<JsonNode>)[]{
            ("faith",n=>n["Economy"]!["FaithTotalExact"]=null),("status",n=>First(n)["ReligionStatus"]="Inactive"),
            ("confirm",n=>First(n)["ConvertFailureFlags"]="None"),("unknown",n=>First(n)["CanConvertTo"]=null),
            ("name",n=>R(n)["StateReligionName"]="Other"),("tier",n=>First(n)["Tier"]=2),
            ("tenets",n=>First(n)["AdoptedTenetNames"]![0]="Second"),("local",n=>R(n)["FollowersCount"]=12),
            ("total",n=>First(n)["FollowersCount"]=0),("lead",n=>First(n)["LeaderEmpireIndex"]=null),
            ("frame",n=>n["Meta"]!["SandboxFrame"]=128),("observation",n=>n["Meta"]!["SeatObservationSequence"]=85),
            ("version",n=>n["Meta"]!["BridgeVersion"]="0.6.19"),("seed",n=>n["Meta"]!["WorldSeed"]=4),
            ("load",n=>n["Meta"]!["LoadId"]="q"),("game",n=>n["Meta"]!["GameId"]="m")})
            check(AdoptedState(w with{After=edit(w.After,change)})==null,"175.post-"+tag);
        check(AdoptedState(w with{Before=edit(w.Before,n=>First(n)["ViewerFollowers"]=9)}) is {KnownCounts:false} diff &&
            AdoptionReceipt(current,diff)==true && AdoptionReceipt(full,diff)==false,"175.no-count-claim");
        foreach(var (tag,c) in new[]{("arg",w with{Args=Data(new{religionId=4})}),("more",w with{Args=Data(new{religionId=3,seat=2})}),
            ("text",w with{Args=Data(new{religionId="3"})}),("params",w with{Parameters=Data(new{religionIndex="4"})}),
            ("kind",w with{Kind="choose_religious_tenet"}),("order",w with{Order="OrderCreateFirstReligion"}),
            ("ok",w with{Primary=edit(w.Primary,n=>n["IsTimeout"]=true)}),("ticket",w with{Primary=edit(w.Primary,n=>n["OrderType"]="OrderChooseNextTenet")}),
            ("result",w with{Primary=edit(w.Primary,n=>n["PostOrderResponseValue"]=0)})})
            check(AdoptedState(c)==null,"175.bind-"+tag);
        SimulationWitness Sim(bool after){
            int frame=after?130:127;int id=after?3:4;
            return new(17,3,frame,76,43,1000,Data(new{Seat=3,Frame=frame+1,FaithReadback=1,FaithMeasureReadback=1,
                OwnCreed=new{Owner=3,Index=id,Tier=after?1:0,Selected=after?new[]{"Second","First"}:["Old"]},
                FaithMeasures=new{Owner=3,Index=id,People=13000,Leads=!after,Faith=after?0:17000,Worldwide=after?27000:0}}),"w");
        }
        var a=Sim(false);var b=Sim(true);
        check(AdoptedTarget(w,a,b).State=="Match","175.both");
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("creed",n=>n["OwnCreed"]!["Index"]=4),("tier",n=>n["OwnCreed"]!["Tier"]=2),
            ("tenet",n=>n["OwnCreed"]!["Selected"]![0]="First"),("lead",n=>n["FaithMeasures"]!["Leads"]=true),
            ("world",n=>n["FaithMeasures"]!["Worldwide"]=13000),("rate",n=>n["FaithMeasures"]!["Faith"]=17000),
            ("link",n=>n["FaithMeasures"]!["Index"]=4)})
            check(AdoptedTarget(w,a,b with{Actual=edit(b.Actual,change)}).State=="Mismatch","175.mismatch-"+name);
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("read",n=>n["FaithReadback"]=0),("meter",n=>n["FaithMeasureReadback"]=0),
            ("owner",n=>n["OwnCreed"]!["Owner"]=1),("frame",n=>n["Frame"]=129),
            ("total",n=>n["FaithMeasures"]!["Worldwide"]=null),("lead",n=>n["FaithMeasures"]!["Leads"]=null),
            ("slot",n=>n["FaithMeasures"]!["Owner"]=2)})
            check(AdoptedTarget(w,a with{Actual=edit(a.Actual,change)},b).State=="Unavailable","175.missing-"+name);
        check(AdoptedTarget(w,a,b with{Turn=18}).State=="Unavailable" &&
              AdoptedTarget(w,a,b with{Scale=1}).State=="Unavailable","175.frame-scope");
    }
}
