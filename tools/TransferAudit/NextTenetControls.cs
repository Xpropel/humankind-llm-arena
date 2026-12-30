using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void RunPromotionTests(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        const string order="OrderChooseNextTenet",kind="choose_religious_tenet";
        J Frame(bool post){
            int tier=post?1:0;var left=8-tier;
            var local=new{ReligionIndex=3,ReligionStatus="Active",Tier=tier,LeaderEmpireIndex=2,
                AdoptedTenetNames=post?new[]{"poly","law"}:["poly"],FollowersCount=27,ViewerFollowers=16};
            var listed=new{DefinitionName="law",IsAvailable=!post,TierIndex=1,FollowersThreshold=25,
                OwnerReligionIndex=post?3:(int?)null,RemainingTenets=left};
            var opts=new object[]{new{TierIndex=1,CanChoose=post?null:(bool?)true,FailureFlags=post?null:"None",
                FollowersThreshold=25,NumberOfRemainingTenets=left},
                new{TierIndex=2,CanChoose=false,FailureFlags="NotEnoughFollowers",FollowersThreshold=45}};
            return Data(new{Meta=new{EmpireIndex=2,Turn=17,GameId="g",LoadId="l",IsAlive=true,BridgeVersion="0.6.20",
                SandboxFrame=post?37:34,SeatObservationSequence=post?36:35,
                CapturedAtUtc=post?"2026-12-27T10:00:01Z":"2026-12-27T10:00:00Z"},UnavailableSections=Array.Empty<string>(),
                Economy=new{FaithTotalExact=30},Religion=new{CurrentTierIndex=tier,StateReligionIndex=3,
                    KnownReligions=new[]{local},Tenets=new[]{listed},TenetTiers=opts,TenetsExclusive=true,MaxTenetTierIndex=4,
                    NextTierFailureFlags=post?"NotEnoughFollowers":"None",FollowersCount=16,StateReligionTotalFollowersCount=27,
                    StateReligionHolySiteCount=1,StateReligionHolySiteCap=1+tier}});
        }
        var w=new ActionWitness(17,2,1,8,37,kind,order,Data(new{tenetName="law",orderKind=order,expectedTier="1",expectedReligion="3"}),
            Data(new{tenet="law"}),Frame(false),Frame(true),"",null){Primary=Data(new{ActionId="action",ActionType=kind,
                OrderType=order,PostOrderResponseValue=1,Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",
                IsTimeout=false,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()})};
        const string basic="SUCCESS: Adopted Religious Tenet `law` (StateReligionIndex=`3`, Tier=`1`)!";
        const string text=basic+" Tier 0 -> 1. Worldwide followers 27 at choice, threshold 25. F37 followers 16 local, 27 worldwide."+
            " Holy sites 1/1 -> 1/2. Tier 2 requires 45 worldwide followers. Short by 18.";
        var r=ChosenTier(w)??throw new InvalidDataException("Missing next tenet");
        TenetCashControls(check,edit,w);
        check(PromotionText(basic,r)==null && PromotionText(text,r)==true && PromotionText(text+"!",r)==false,"159.ack");
        foreach(string term in new[]{"`law`","`3`","`1`","0 -> 1","27 at choice","25","F37","16 local","27 worldwide",
            "1/1","1/2","Tier 2","45","Short by 18"})
            check(PromotionText(text.Replace(term,"wrong"),r)==false,"159.reply-"+term);
        static JsonNode R(JsonNode n)=>n["Religion"]!;
        static JsonNode C(JsonNode n)=>R(n)["KnownReligions"]![0]!;
        static JsonNode T(JsonNode n)=>R(n)["Tenets"]![0]!;
        static JsonNode G(JsonNode n)=>R(n)["TenetTiers"]![0]!;
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("seq",n=>n["Meta"]!["SeatObservationSequence"]=35),("time",n=>n["Meta"]!["CapturedAtUtc"]="2026-12-27T10:00:00Z"),
            ("id",n=>n["Meta"]!["LoadId"]="l2"),("turn",n=>n["Meta"]!["Turn"]=16),("player",n=>n["Meta"]!["EmpireIndex"]=3),
            ("seed",n=>n["Meta"]!["WorldSeed"]=42),("frame",n=>n["Meta"]!["SandboxFrame"]=34),
            ("faith",n=>R(n)["StateReligionIndex"]=2),("level",n=>R(n)["CurrentTierIndex"]=0),("exclusive",n=>R(n)["TenetsExclusive"]=false),
            ("dead",n=>C(n)["ReligionStatus"]="Inactive"),("leader",n=>C(n)["LeaderEmpireIndex"]=1),
            ("past",n=>C(n)["AdoptedTenetNames"]![0]="other"),("new",n=>C(n)["AdoptedTenetNames"]![1]="other"),
            ("duplicate",n=>C(n)["AdoptedTenetNames"]!.AsArray().Add("law")),("local",n=>R(n)["FollowersCount"]=15),
            ("total",n=>R(n)["StateReligionTotalFollowersCount"]=15),("rate",n=>n["Economy"]!["FaithTotalExact"]=null),
            ("listed",n=>T(n)["IsAvailable"]=true),("owner",n=>T(n)["OwnerReligionIndex"]=2),
            ("left",n=>T(n)["RemainingTenets"]=6),("bar",n=>G(n)["FollowersThreshold"]=26),
            ("repeat",n=>R(n)["Tenets"]!.AsArray().Add(T(n).DeepClone())),("absent",n=>n["UnavailableSections"]!.AsArray().Add("Faith"))})
            check(ChosenTier(w with{After=edit(w.After,change)})==null,"159.after-"+name);
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("first",n=>R(n)["StateReligionIndex"]=-1),("flags",n=>R(n)["NextTierFailureFlags"]="Locked"),
            ("selected",n=>T(n)["OwnerReligionIndex"]=0),("unused",n=>T(n)["IsAvailable"]=false),
            ("undercount",n=>{C(n)["FollowersCount"]=24;R(n)["StateReligionTotalFollowersCount"]=24;}),
            ("unable",n=>G(n)["CanChoose"]=false),("options",n=>G(n)["NumberOfRemainingTenets"]=7),
            ("fork",n=>R(n)["TenetTiers"]!.AsArray().Add(G(n).DeepClone()))})
            check(ChosenTier(w with{Before=edit(w.Before,change)})==null,"159.before-"+name);
        foreach(string k in new[]{"tenetName","expectedTier","expectedReligion","orderKind"})
            check(ChosenTier(w with{Parameters=edit(w.Parameters,n=>n[k]="wrong")})==null,"159.param-"+k);
        check(ChosenTier(w with{Primary=edit(w.Primary,n=>n["Succeeded"]=false)})==null &&
            ChosenTier(w with{Args=edit(w.Args,n=>n["tenet"]="different")})==null,"159.order");
        check(ChosenTier(w with{After=edit(w.After,n=>R(n)["TenetTiers"]![1]!["CanChoose"]=true)}) is {Following:null} noNext &&
            PromotionText(text,noNext)==false && PromotionText(text[..text.IndexOf(" Tier 2",StringComparison.Ordinal)],noNext)==true,"159.no-next");
        check(ChosenTier(w with{After=edit(w.After,n=>R(n)["StateReligionHolySiteCap"]=null)}) is {} noCap &&
            PromotionText(text,noCap)==false && PromotionText(text.Replace(" Holy sites 1/1 -> 1/2.",""),noCap)==true,"159.no-cap");
        SimulationWitness Native(bool post){
            int frame=post?37:34;
            return new(17,2,frame,76,43,1000,Data(new{Frame=frame+1,Seat=2,FaithReadback=1,FaithMeasureReadback=1,
                OwnCreed=new{Owner=2,Index=3,Tier=post?1:0,Selected=post?new[]{"law","poly"}:["poly"]},
                FaithMeasures=new{Owner=2,Index=3,Leads=true,Faith=30000,Worldwide=27000}}),"w");
        }
        var a=Native(false);var b=Native(true);
        check(NextFaithTarget(w,a,b).State=="Match","159.confirm");
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("faith",n=>n["OwnCreed"]!["Index"]=4),("tier",n=>n["OwnCreed"]!["Tier"]=2),("extra",n=>n["OwnCreed"]!["Selected"]!.AsArray().Add("x")),
            ("wrong",n=>n["OwnCreed"]!["Selected"]![0]="other"),("total",n=>n["FaithMeasures"]!["Worldwide"]=26000),
            ("income",n=>n["FaithMeasures"]!["Faith"]=30),("leader",n=>n["FaithMeasures"]!["Leads"]=false)})
            check(NextFaithTarget(w,a,b with{Actual=edit(b.Actual,change)}).State=="Mismatch","159.direct-"+name);
        foreach(var (name,change) in new (string,Action<JsonNode>)[]{
            ("faith",n=>n["FaithReadback"]=0),("measure",n=>n["FaithMeasureReadback"]=0),("owner",n=>n["OwnCreed"]!["Owner"]=0),
            ("value",n=>n["FaithMeasures"]!["Worldwide"]=null),("lead",n=>n["FaithMeasures"]!["Leads"]=null)})
            check(NextFaithTarget(w,a with{Actual=edit(a.Actual,change)},b).State=="Unavailable","159.missing-"+name);
        check(NextFaithTarget(w,a,b with{Turn=18}).State=="Unavailable" &&
            NextFaithTarget(w,a,b with{Scale=1}).State=="Unavailable","159.frames");
    }
}
